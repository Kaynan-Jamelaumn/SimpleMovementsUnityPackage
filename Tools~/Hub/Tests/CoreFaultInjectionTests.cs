using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using GameNet.Cluster;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Hub.Tests
{
    /// <summary>
    /// FAULT INJECTION AT EVERY MESSAGE BOUNDARY. A character's working life is a fixed script of requests (save, save, renew, save, release). For every request, and for each of the three moments around it, the node's link is cut there: BEFORE the request is sent, right AFTER it
    /// is sent (before any answer is seen: the hub may not have started it, may be running it or may have finished it), and AFTER its answer arrived. The node then comes back as the same process on a new link and does what an honest node does: it asks the hub what became of
    /// the request it is not sure about (<c>Resolve</c>), takes the stored answer or decides again with a NEW id, and carries on. Whatever the cut, the database must end exactly where the uninterrupted life ends: every write applied once, none lost, none twice, the lease ended once,
    /// and the hub must not have raised an alarm for something an honest flap does.
    /// </summary>
    [TestFixture]
    public class CoreFaultInjectionTests
    {
        private enum Moment
        {
            BeforeSend,
            AfterSendBeforeAnswer,
            AfterAnswer,
        }

        private const int LifeLength = 5;

        private static RpcBody Step(int i, LinkToken token, long version)
        {
            switch (i)
            {
                case 0: return new RpcSave(token, version, Seed.Set("profile", "{\"a\":1}", "life-a"));
                case 1: return new RpcSave(token, version, Seed.Set("profile", "{\"b\":1}", "life-b"));
                case 2: return new RpcRenewLease(token);
                case 3: return new RpcSave(token, version, Seed.Set("profile", "{\"c\":1}", "life-c"));
                default: return new RpcRelease(token, version, Seed.Set("profile", "{\"final\":1}", "life-final"));
            }
        }

        private static long VersionAfter(LinkResponse r, long before)
        {
            Assert.IsNotNull(r, "no answer");
            Assert.AreEqual(RpcOutcome.Executed, r.Outcome, Seed.Describe(r));
            Assert.AreEqual(DbStatus.Ok, r.Status, Seed.Describe(r));
            if (r.Body is RpcSaveResult s)
                return s.Version;
            return r.Op == RpcOp.Release ? before + 1 : before; // a release with a last save is one more version; a renewal changes none
        }

        private static FakeNode CutAndReconnect(UnitHub hub, FakeNode node)
        {
            hub.Core.Handler.OnLinkClosed(node.Link, LinkCloseReason.PeerClosed); // the link ends: what had not started is discarded and tombstoned BEFORE the next link is served
            return FakeNode.Connect(hub, "city-1", after: node); // the same process, a new link
        }

        private static LinkResponse Recover(FakeNode node, ulong id, RpcBody body)
        {
            for (int attempt = 0; attempt < 200; attempt++)
            {
                LinkResolved res = node.ResolveAndWait(id, body.Op, 5000);
                Assert.IsNotNull(res, "the hub did not answer a resolve");
                switch (res.State)
                {
                    case ResolveState.Executed:
                        return res.Result;
                    case ResolveState.NotExecuted:
                        return node.Call(body); // it never ran and now never will: decide again, under a NEW id
                    case ResolveState.InFlight:
                        Thread.Sleep(2);
                        break;
                    default:
                        Assert.Fail("the hub did not restart, yet it says " + res.State);
                        break;
                }
            }
            Assert.Fail("the request is still in flight after a long time");
            return null;
        }

        private static void Life(int faultAt, Moment moment)
        {
            string what = "cut at request " + faultAt + " " + moment;
            using (UnitHub hub = UnitHub.Create(wrapDb: true))
            {
                hub.StartWorkers();
                var jitter = new Random(faultAt * 31 + (int)moment);
                hub.TestDb.Hook = m =>
                {
                    int ms;
                    lock (jitter)
                        ms = jitter.Next(0, 3);
                    if (ms > 0 && (m == "Save" || m == "RenewLease" || m == "Release"))
                        Thread.Sleep(ms); // so that "right after the send" finds the request queued, running or finished, in turn
                };
                FakeNode node = FakeNode.Connect(hub, "city-1");
                AccountRecord acct = Seed.Account(hub.RawDb);
                CharacterRecord hero = Seed.Character(hub.RawDb, acct);
                LinkGrant grant = Seed.Enter(hub, node, acct, hero);
                LinkToken token = Seed.Token(grant);
                long start = grant.Character.Version;
                long epoch = grant.Character.Epoch;
                long version = start;

                for (int i = 0; i < LifeLength; i++)
                {
                    RpcBody body = Step(i, token, version);
                    LinkResponse result;
                    if (i != faultAt)
                        result = node.Call(body);
                    else if (moment == Moment.BeforeSend)
                    {
                        node = CutAndReconnect(hub, node);
                        result = node.Call(body);
                    }
                    else
                    {
                        ulong id = node.Send(body);
                        if (moment == Moment.AfterAnswer)
                        {
                            result = node.WaitResponse(id);
                            Assert.IsNotNull(result, what);
                            node = CutAndReconnect(hub, node);
                            // the stored answer is still there for a node that wants it again (nothing was acknowledged)
                            Assert.AreEqual(ResolveState.Executed, node.ResolveAndWait(id, body.Op).State, what);
                        }
                        else
                        {
                            node = CutAndReconnect(hub, node);
                            result = Recover(node, id, body);
                        }
                    }
                    version = VersionAfter(result, version);
                }

                CharacterRecord rec = hub.RawDb.GetCharacter(hero.Id);
                Assert.AreEqual(start + 4, rec.Version, what + ": three saves and the release's last save, each exactly once");
                Assert.AreEqual(version, rec.Version, what);
                Assert.AreEqual("{\"final\":1}", rec.Section("profile"), what);
                Assert.AreEqual(epoch, rec.Epoch, what + ": one authority the whole time");
                Assert.IsTrue(rec.Lease == null || rec.Lease.State == LeaseState.None, what + ": released");
                Assert.AreEqual(3, hub.TestDbCalls("Save"), what + ": the database ran each save once, whatever happened to the link");
                Assert.AreEqual(1, hub.TestDbCalls("Release"), what);
                Assert.That(hub.TestDbCalls("RenewLease"), Is.InRange(1, 2), what + ": a renewal is idempotent: running twice is allowed, never needed more");
                Assert.AreEqual(1, hub.Services.Count("CharacterReleased"), what + ": the enter service heard of the release once");
                Assert.AreEqual(0, hub.Metrics.SumOf(HubMetricNames.Alarms), what + ": an honest flap is not an alarm: " + hub.Log.All());
                Assert.AreEqual(0, hub.Core.Database.QueueDepth, what);
                Assert.AreEqual(0, hub.Checked.UnknownNames + hub.Checked.UnknownLabels + hub.Checked.KindMismatches + hub.Checked.MalformedNames, what);
            }
        }

        [Test]
        public void TheUninterruptedLife_IsTheReference()
        {
            Life(-1, Moment.BeforeSend); // no cut at all (-1 is no request)
        }

        [Test]
        public void ALinkCutBeforeARequestIsSent_LosesNothingAndRepeatsNothing([Range(0, LifeLength - 1)] int request)
        {
            Life(request, Moment.BeforeSend);
        }

        [Test]
        public void ALinkCutRightAfterARequestIsSent_BeforeItsAnswer_LosesNothingAndRepeatsNothing([Range(0, LifeLength - 1)] int request)
        {
            for (int round = 0; round < 6; round++) // the hub is a few milliseconds behind or ahead of the cut: several rounds meet queued, running and finished
                Life(request, Moment.AfterSendBeforeAnswer);
        }

        [Test]
        public void ALinkCutRightAfterAnAnswer_LosesNothingAndRepeatsNothing([Range(0, LifeLength - 1)] int request)
        {
            Life(request, Moment.AfterAnswer);
        }

        /// <summary>The hub itself is cut off from a node that keeps a request in flight while a SECOND cut follows the first: the node comes back twice. The ledger of its incarnation survives both.</summary>
        [Test]
        public void ALinkThatIsCutTwiceInARow_AroundTheSameRequest_StillAnswersItOnce()
        {
            using (UnitHub hub = UnitHub.Create(wrapDb: true))
            {
                hub.StartWorkers();
                var gate = new ManualResetEventSlim(false);
                var started = new ManualResetEventSlim(false);
                hub.TestDb.Hook = m =>
                {
                    if (m == "Save")
                    {
                        started.Set();
                        gate.Wait(20_000);
                    }
                };
                FakeNode node = FakeNode.Connect(hub, "city-1");
                AccountRecord acct = Seed.Account(hub.RawDb);
                CharacterRecord hero = Seed.Character(hub.RawDb, acct);
                LinkGrant grant = Seed.Enter(hub, node, acct, hero);
                LinkToken token = Seed.Token(grant);
                long v = grant.Character.Version;
                ulong id = node.Send(new RpcSave(token, v, Seed.Set("profile", "{\"slow\":1}", "slow")));
                Assert.IsTrue(started.Wait(5000), "the save started and is held inside the database call");
                node = CutAndReconnect(hub, node); // first cut: the request runs on
                Assert.AreEqual(ResolveState.InFlight, node.ResolveAndWait(id, RpcOp.Save).State);
                node = CutAndReconnect(hub, node); // second cut
                Assert.AreEqual(ResolveState.InFlight, node.ResolveAndWait(id, RpcOp.Save).State);
                gate.Set();
                LinkResponse answer = node.WaitResponse(id);
                Assert.IsNotNull(answer, "its answer went to the node's CURRENT link, the same process");
                Assert.AreEqual(v + 1, ((RpcSaveResult)answer.Body).Version);
                Assert.AreEqual(ResolveState.Executed, node.ResolveAndWait(id, RpcOp.Save).State);
                Assert.AreEqual(1, hub.TestDbCalls("Save"));
                Assert.AreEqual(v + 1, hub.RawDb.GetCharacter(hero.Id).Version);
            }
        }
    }
}
