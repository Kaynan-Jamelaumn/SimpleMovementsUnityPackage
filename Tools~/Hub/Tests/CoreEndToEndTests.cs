using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using GameNet.Cluster;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Hub.Tests
{
    /// <summary>
    /// END TO END on REAL providers over REAL sockets: a scriptable node (the real secure client, minted node secret, the real link codecs) against a hub core with a real database behind the pool, once per provider (the local-file database, SQLite and, when
    /// <c>SM_TEST_POSTGRES</c> names an empty test database, PostgreSQL). Nothing in these tests is mocked except the redirect saga's coordinator, which belongs to the next task: a test plays its one database step (redeem).
    /// </summary>
    [TestFixture(RigDb.LocalFile)]
    [TestFixture(RigDb.Sqlite)]
    [TestFixture(RigDb.Postgres)]
    public class CoreEndToEndTests
    {
        private readonly RigDb kind;

        public CoreEndToEndTests(RigDb kind)
        {
            this.kind = kind;
        }

        private HubRig Start(Action<HubRigOptions> tune = null)
        {
            var o = new HubRigOptions { Db = kind };
            tune?.Invoke(o);
            return HubRig.Start(o);
        }

        private static void Redeem(HubRig rig, TransferBegun tb, string destNodeId)
        {
            NodeSession dest = rig.Session(destNodeId);
            DbResult<RedeemGrant> r = rig.RawDb.RedeemTransfer(tb.TransferId, RedirectSecret.Hash(tb.TransferId, tb.Secret), new HostRef(destNodeId, dest.Generation, tb.DestRealm), "binding-" + tb.TransferId, rig.Clock.NowMs, dest.Incarnation, 1);
            Assert.IsTrue(r.IsOk, r.ToString());
        }

        private static long VersionOf(LinkResponse r)
        {
            Assert.IsNotNull(r, "no response");
            Assert.AreEqual(RpcOutcome.Executed, r.Outcome, TestNode.Describe(r));
            Assert.AreEqual(DbStatus.Ok, r.Status, TestNode.Describe(r));
            return ((RpcSaveResult)r.Body).Version;
        }

        private static string Section(LinkCharacter c, string name) => c.Sections.FirstOrDefault(s => s.Name == name)?.Data;

        // ====================================================================== the whole life of a character
        [Test]
        public void RegisterGrantAcquireSaveRenewTransferAcceptRelease_OnTheRealDatabase()
        {
            using (HubRig rig = Start())
            {
                TestNode a = rig.ConnectedNode("city-1");
                TestNode b = rig.ConnectedNode("city-2");
                Assert.Greater(a.Generation, 0UL, "the hub gave the process a generation");
                Assert.AreNotEqual(a.Welcome.NodeSessionId, b.Welcome.NodeSessionId);
                AccountRecord acct = rig.NewAccount();
                CharacterRecord hero = rig.NewCharacter(acct);

                // enter: the account front's grant, then the lease
                LinkGrant ga = rig.Enter(a, acct, hero);
                CharacterRecord rec = rig.RawDb.GetCharacter(hero.Id);
                Assert.AreEqual(LeaseState.Active, rec.Lease.State);
                Assert.AreEqual("city-1", rec.Lease.Host.ServerId);
                Assert.AreEqual((long)a.Generation, rec.Lease.Host.Generation, "the lease is the link's identity, not anything the node wrote");
                Assert.AreEqual(rig.Core.Context.Pseudonyms.For("city-1", acct.Id), ga.Character.Pseudonym);

                // five saves: the version counts up by one, the last text wins
                LinkToken token = TestNode.TokenOf(ga);
                long version = ga.Character.Version;
                for (int i = 0; i < 5; i++)
                {
                    long next = VersionOf(a.Call(new RpcSave(token, version, Seed.Set("profile", "{\"save\":" + i + "}"))));
                    Assert.AreEqual(version + 1, next);
                    version = next;
                }
                rec = rig.RawDb.GetCharacter(hero.Id);
                Assert.AreEqual(version, rec.Version);
                Assert.AreEqual("{\"save\":4}", rec.Section("profile"));

                // renew: the hub's own time
                LinkResponse renew = a.Call(new RpcRenewLease(token));
                Assert.AreEqual(DbStatus.Ok, renew.Status, TestNode.Describe(renew));
                uint remaining = ((RpcRenewResult)renew.Body).LeaseRemainingMs;
                Assert.Greater(remaining, 0u);
                Assert.LessOrEqual(remaining, rig.Core.Context.Timing.LeaseMs);

                // hand-off to the other city: the hub picks the ticket and the secret, the answer carries neither
                LinkResponse begin = a.Call(new RpcBeginTransfer(token, version, Seed.Set("profile", "{\"final\":1}"), "city-2", "", LinkRole.None));
                Assert.AreEqual(DbStatus.Ok, begin.Status, TestNode.Describe(begin));
                var begun = (RpcBeginTransferResult)begin.Body;
                TransferBegun tb = rig.Services.Transfers.Last();
                Assert.AreEqual(begun.TransferId, tb.TransferId);
                Assert.AreEqual(32, tb.Secret.Length);
                Assert.AreEqual("city-2", tb.DestNodeId);
                Assert.AreEqual(7002, tb.DestPort, "the address is the allow-list's");
                rec = rig.RawDb.GetCharacter(hero.Id);
                Assert.AreEqual(LeaseState.InTransit, rec.Lease.State);
                Assert.AreEqual(version + 1, rec.Version, "the final state of the hand-off is one more version");
                TransferInfo ticket = rig.RawDb.GetTransfer(tb.TransferId);
                Assert.AreEqual("city-2", ticket.ToServer);
                Assert.AreEqual((long)b.Generation, ticket.ToGeneration);
                Assert.AreEqual(RedirectSecret.Hash(tb.TransferId, tb.Secret), ticket.SecretHash);

                // the source cannot write any more
                LinkResponse stale = a.Call(new RpcSave(token, version + 1, Seed.Set("profile", "{\"too\":\"late\"}")));
                Assert.AreNotEqual(DbStatus.Ok, stale.Status, TestNode.Describe(stale));
                Assert.AreEqual("{\"final\":1}", rig.RawDb.GetCharacter(hero.Id).Section("profile"));

                // not redeemed yet: the destination cannot take it
                LinkResponse early = b.Call(new RpcAcceptTransfer(hero.Id, tb.TransferId));
                Assert.AreNotEqual(DbStatus.Ok, early.Status, TestNode.Describe(early));
                // redeemed (the saga's coordinator): the destination takes it
                Redeem(rig, tb, "city-2");
                LinkGrant gb = TestNode.GrantOf(b.Call(new RpcAcceptTransfer(hero.Id, tb.TransferId)));
                Assert.AreEqual("city-2", gb.Character.Lease.Host.ServerId);
                Assert.Greater(gb.Character.Epoch, ga.Character.Epoch, "a new epoch: everything the source holds is void");
                Assert.AreEqual("{\"final\":1}", Section(gb.Character, "profile"), "the destination loads exactly the final state");
                Assert.AreEqual(version + 1, gb.Character.Version);

                // the destination plays, then releases with a last save
                LinkToken tokenB = TestNode.TokenOf(gb);
                long vb = gb.Character.Version;
                for (int i = 0; i < 3; i++)
                    vb = VersionOf(b.Call(new RpcSave(tokenB, vb, Seed.Set("profile", "{\"b\":" + i + "}"))));
                Assert.AreEqual(DbStatus.Ok, b.Call(new RpcRenewLease(tokenB)).Status);
                LinkResponse release = b.Call(new RpcRelease(tokenB, vb, Seed.Set("profile", "{\"done\":1}")));
                Assert.AreEqual(DbStatus.Ok, release.Status, TestNode.Describe(release));
                rec = rig.RawDb.GetCharacter(hero.Id);
                Assert.AreNotEqual(LeaseState.Active, rec.Lease == null ? LeaseState.None : rec.Lease.State, "released");
                Assert.AreEqual("{\"done\":1}", rec.Section("profile"));
                Assert.AreEqual(vb + 1, rec.Version);

                // nobody holds it now: the old tokens are void, whoever presents them
                Assert.AreNotEqual(DbStatus.Ok, a.Call(new RpcSave(token, rec.Version, Seed.Set())).Status);
                Assert.AreNotEqual(DbStatus.Ok, b.Call(new RpcSave(tokenB, rec.Version, Seed.Set())).Status);
                Assert.AreEqual(rec.Version, rig.RawDb.GetCharacter(hero.Id).Version);

                // the audit tells the story, and the hub raised no alarm
                List<string> kinds = rig.RawDb.ReadAudit(1000, hero.Id).Select(x => x.Kind).ToList();
                CollectionAssert.IsSupersetOf(kinds, new[] { AuditKinds.LeaseGranted, AuditKinds.TransferBegun, AuditKinds.TransferAccepted, AuditKinds.LeaseReleased });
                Assert.AreEqual(0, rig.Metrics.SumOf(HubMetricNames.Alarms), "an honest life raises no alarm: " + rig.Log.All());
                Assert.AreEqual(0, rig.Checked.UnknownNames + rig.Checked.UnknownLabels + rig.Checked.KindMismatches + rig.Checked.MalformedNames);
            }
        }

        // ====================================================================== a hub process that dies and comes back
        [Test]
        public void WhatWasAcknowledgedSurvivesAHubProcessRestart_TheNodeResumes_AndARepeatedSaveIsNotAppliedTwice()
        {
            using (HubRig rig = Start())
            {
                TestNode a = rig.ConnectedNode("city-1");
                AccountRecord acct = rig.NewAccount();
                CharacterRecord hero = rig.NewCharacter(acct);
                LinkGrant g = rig.Enter(a, acct, hero);
                LinkToken token = TestNode.TokenOf(g);
                long version = g.Character.Version;
                for (int i = 0; i < 10; i++)
                    version = VersionOf(a.Call(new RpcSave(token, version, Seed.Set("profile", "{\"i\":" + i + "}"))));
                SaveSet pending = Seed.Set("profile", "{\"pending\":1}", "pending-nonce");
                ulong pendingId = a.Request(new RpcSave(token, version, pending));
                long applied = VersionOf(a.WaitResponse(pendingId));
                Assert.AreEqual(version + 1, applied);

                rig.RestartHub(reopenDatabase: true);
                Assert.IsNotNull(a.Wait<LinkShutdown>(m => m.Reason == ShutdownReason.HubStopping), "the node is told the hub is stopping: it keeps its state and reconnects, it does not exit");
                Assert.IsTrue(Wait.Until(() => !a.IsConnected), "the old hub closed the link");

                // the database is exactly what was acknowledged
                CharacterRecord rec = rig.RawDb.GetCharacter(hero.Id);
                Assert.AreEqual(applied, rec.Version);
                Assert.AreEqual("{\"pending\":1}", rec.Section("profile"));
                Assert.AreEqual(LeaseState.Active, rec.Lease.State);

                // the node comes back as the same process: the new hub knows it from the database
                ConnectResult c = a.Connect();
                Assert.IsTrue(c.Connected, c.Outcome + " " + c.Detail);
                Assert.IsTrue(c.Welcome.Resumed, "the same incarnation and generation is a flap, not a new process");
                Assert.AreEqual(a.Generation, c.Welcome.Generation);
                rig.WaitGate("city-1");

                // the new hub has no memory of the request: it says so, and an honest node READS before it repeats anything
                LinkResolved res = a.ResolveAndWait(pendingId, RpcOp.Save);
                Assert.IsNotNull(res);
                Assert.AreEqual(ResolveState.Unknown, res.State);
                LinkResponse header = a.Call(new RpcGetCharacterHeader(hero.Id));
                Assert.AreEqual(DbStatus.Ok, header.Status, TestNode.Describe(header));
                LinkCharacter h = ((RpcHeaderResult)header.Body).Header;
                Assert.AreEqual("pending-nonce", h.LastNonce, "the header tells the node its last save applied");
                Assert.AreEqual(applied, h.Version);

                // a node that repeats anyway (same save, same nonce, the version it knew) cannot apply it twice: the version has moved on, so the database answers Conflict, and the character's last nonce is how the node tells "my write applied" from "somebody else wrote"
                LinkResponse again = a.Call(new RpcSave(token, version, pending));
                Assert.AreEqual(RpcOutcome.Executed, again.Outcome, TestNode.Describe(again));
                Assert.AreEqual(DbStatus.Conflict, again.Status, TestNode.Describe(again));
                Assert.AreEqual(applied, rig.RawDb.GetCharacter(hero.Id).Version, "and nothing was written twice");
                Assert.AreEqual("{\"pending\":1}", rig.RawDb.GetCharacter(hero.Id).Section("profile"));

                // the lease is still its own: the next save continues the sequence
                Assert.AreEqual(applied + 1, VersionOf(a.Call(new RpcSave(token, applied, Seed.Set("profile", "{\"next\":1}")))));
            }
        }

        // ====================================================================== links that break at the worst moment
        private static void Reconnect(HubRig rig, TestNode node)
        {
            string last = "";
            for (int i = 0; i < 100; i++)
            {
                ConnectResult r = node.Connect();
                if (r.Connected)
                {
                    Assert.IsTrue(r.Welcome.Resumed, "the same incarnation and generation: a flap");
                    rig.WaitGate(node.NodeId);
                    return;
                }
                last = r.Outcome + " " + r.Detail;
                Thread.Sleep(20);
            }
            Assert.Fail("the node could not reconnect: " + last);
        }

        [Test]
        public void ALinkThatBreaksAroundEverySave_NeverLosesOrDoublesOne_WhetherTheNodeResolvesOrRepeatsBlindly()
        {
            using (HubRig rig = Start(o => o.WrapDb = db => new TestDatabase(db)))
            {
                TestNode a = rig.ConnectedNode("city-1");
                AccountRecord acct = rig.NewAccount();
                CharacterRecord hero = rig.NewCharacter(acct);
                LinkGrant g = rig.Enter(a, acct, hero);
                LinkToken token = TestNode.TokenOf(g);
                long start = g.Character.Version;
                long version = start;
                rig.TestDb.Hook = m =>
                {
                    if (m == "Save")
                        Thread.Sleep(4); // the hub is in the middle of a save when the link breaks
                };
                const int Saves = 30;
                int viaResolve = 0, notExecuted = 0, repeatedBlind = 0, adopted = 0, answered = 0;
                ulong heartbeat = 1; // counts up from 1 on every link
                for (int i = 0; i < Saves; i++)
                {
                    string text = "{\"i\":" + i + "}";
                    string nonce = "flap" + i;
                    SaveSet set = Seed.Set("profile", text, nonce);
                    // where the link breaks: 0 = it does not; 1 = BEFORE the request (it goes into a dead link); 2 = right AFTER the hub executed it, the answer never seen; 3 = the same, one heartbeat later
                    int boundary = i % 4;
                    bool resolve = (i / 4) % 2 == 0; // every boundary meets both kinds of node, in turn
                    ulong id;
                    LinkResponse r = null;
                    if (boundary == 0)
                    {
                        id = a.Request(new RpcSave(token, version, set));
                        r = a.WaitResponse(id, 8000);
                    }
                    else if (boundary == 1)
                    {
                        a.CloseAfterSends(1);
                        a.SendHeartbeat(heartbeat++); // the link closes right after this heartbeat
                        id = a.Request(new RpcSave(token, version, set)); // into a dead link: the hub never hears of it
                    }
                    else
                    {
                        a.Drop = true; // whatever the hub answers is thrown away
                        id = a.Request(new RpcSave(token, version, set));
                        if (boundary == 3)
                            a.SendHeartbeat(heartbeat++);
                        long before = version;
                        Assert.IsTrue(Wait.Until(() => rig.RawDb.GetCharacter(hero.Id).Version > before, 8000), "the hub executed the save");
                        a.Disconnect(); // the answer is lost with the link
                        a.Drop = false;
                    }
                    long next = 0;
                    if (r != null)
                    {
                        answered++;
                        next = VersionOf(r);
                    }
                    else
                    {
                        Assert.IsTrue(Wait.Until(() => !a.IsConnected, 5000), "no answer and the link is still up");
                        Reconnect(rig, a);
                        heartbeat = 1;
                        if (resolve)
                        {
                            for (int attempt = 0; next == 0 && attempt < 100; attempt++)
                            {
                                LinkResolved res = a.ResolveAndWait(id, RpcOp.Save, 3000);
                                if (res == null)
                                {
                                    Reconnect(rig, a);
                                    heartbeat = 1;
                                    continue;
                                }
                                switch (res.State)
                                {
                                    case ResolveState.Executed:
                                        viaResolve++;
                                        next = VersionOf(res.Result);
                                        break;
                                    case ResolveState.NotExecuted:
                                        notExecuted++;
                                        next = VersionOf(a.Call(new RpcSave(token, version, set))); // it never ran and never will: decide again, with a NEW id
                                        break;
                                    case ResolveState.InFlight:
                                        Thread.Sleep(10);
                                        break;
                                    default:
                                        Assert.Fail("the hub did not restart, yet it says " + res.State);
                                        break;
                                }
                            }
                        }
                        else
                        {
                            repeatedBlind++;
                            LinkResponse again = a.Call(new RpcSave(token, version, set)); // the same save and nonce under a new id, without asking
                            if (again.Status == DbStatus.Conflict)
                            {
                                // the version moved on: the first copy applied. The character's last nonce says so (the node's "conflict adoption")
                                LinkCharacter h = ((RpcHeaderResult)a.Call(new RpcGetCharacterHeader(hero.Id)).Body).Header;
                                Assert.AreEqual(nonce, h.LastNonce, "a Conflict after a lost answer means the first copy applied: the stored last nonce is its nonce");
                                Assert.AreEqual(version + 1, h.Version);
                                adopted++;
                                next = h.Version;
                            }
                            else
                                next = VersionOf(again); // the first copy never reached the hub (or was discarded with its link): this one is the save
                        }
                    }
                    Assert.AreEqual(version + 1, next, "save " + i + " must count exactly once");
                    version = next;
                    Assert.AreEqual(version, rig.RawDb.GetCharacter(hero.Id).Version, "the database agrees after save " + i);
                    a.AckedUpTo = a.NextRequestId - 1;
                }
                rig.TestDb.Hook = null;
                CharacterRecord rec = rig.RawDb.GetCharacter(hero.Id);
                Assert.AreEqual(start + Saves, rec.Version, "every save applied exactly once");
                Assert.AreEqual("{\"i\":" + (Saves - 1) + "}", rec.Section("profile"));
                Assert.AreEqual(LeaseState.Active, rec.Lease.State);
                Assert.AreEqual("city-1", rec.Lease.Host.ServerId);
                TestContext.Out.WriteLine("flap loop: answered=" + answered + " resolvedExecuted=" + viaResolve + " resolvedNotExecuted=" + notExecuted + " repeatedBlind=" + repeatedBlind + " adoptedByNonce=" + adopted);
                Assert.Greater(viaResolve + notExecuted + repeatedBlind, Saves / 3, "the test really broke links");
                Assert.GreaterOrEqual(viaResolve, 6, "answers that the hub executed and the node never saw were found again by Resolve");
                Assert.GreaterOrEqual(adopted, 4, "and a node that repeated blindly was told Conflict and adopted its write by the stored nonce");
                Assert.AreEqual(0, rig.Metrics.SumOf(HubMetricNames.Alarms), "a flap is not an alarm: " + rig.Log.All());
            }
        }

        // ====================================================================== many at once
        [Test]
        public void ManyNodesAndCharactersAtOnce_EveryCharacterKeepsItsOwnOrder_NothingIsLostOrCrossed()
        {
            const int PerNode = 8;
            const int SavesEach = 20;
            string[] nodeIds = { "city-1", "city-2", "rogue-1" };
            using (HubRig rig = Start())
            {
                var characters = new List<Tuple<TestNode, CharacterRecord, LinkGrant>>();
                foreach (string id in nodeIds)
                {
                    TestNode n = rig.ConnectedNode(id);
                    for (int c = 0; c < PerNode; c++)
                    {
                        CharacterRecord hero = rig.NewCharacter(rig.NewAccount());
                        AccountRecord owner = rig.RawDb.GetAccount(hero.AccountId);
                        characters.Add(Tuple.Create(n, hero, rig.Enter(n, owner, hero, 100 + c)));
                    }
                }
                var errors = new ConcurrentQueue<string>();
                var threads = characters.Select(ch => new Thread(() =>
                {
                    try
                    {
                        long v = ch.Item3.Character.Version;
                        LinkToken token = TestNode.TokenOf(ch.Item3);
                        for (int i = 0; i < SavesEach; i++)
                        {
                            LinkResponse r = ch.Item1.Call(new RpcSave(token, v, Seed.Set("profile", "{\"i\":" + i + ",\"who\":\"" + ch.Item2.Id + "\"}")), 30_000, 30_000);
                            if (r == null || r.Outcome != RpcOutcome.Executed || r.Status != DbStatus.Ok)
                            {
                                errors.Enqueue(ch.Item2.Id + " save " + i + ": " + TestNode.Describe(r));
                                return;
                            }
                            long nv = ((RpcSaveResult)r.Body).Version;
                            if (nv != v + 1)
                            {
                                errors.Enqueue(ch.Item2.Id + " save " + i + ": version " + nv + " after " + v);
                                return;
                            }
                            v = nv;
                        }
                    }
                    catch (Exception e)
                    {
                        errors.Enqueue(e.ToString());
                    }
                }) { IsBackground = true }).ToList();
                var clock = Stopwatch.StartNew();
                foreach (Thread t in threads)
                    t.Start();
                foreach (Thread t in threads)
                    Assert.IsTrue(t.Join(120_000), "a worker is stuck");
                clock.Stop();
                Assert.IsEmpty(errors.ToArray(), string.Join("\n", errors) + "\nbreaker open: " + rig.Core.Database.Breaker.IsOpen + "\nlog:\n" + rig.Log.All() + "\nmetrics:\n" + rig.Metrics.Dump());
                foreach (Tuple<TestNode, CharacterRecord, LinkGrant> ch in characters)
                {
                    CharacterRecord rec = rig.RawDb.GetCharacter(ch.Item2.Id);
                    Assert.AreEqual(ch.Item3.Character.Version + SavesEach, rec.Version, ch.Item2.Id);
                    Assert.AreEqual("{\"i\":" + (SavesEach - 1) + ",\"who\":\"" + ch.Item2.Id + "\"}", rec.Section("profile"), "a character holds its OWN last save");
                }
                int total = characters.Count * SavesEach;
                TestContext.Out.WriteLine("MEASURE " + kind + ": " + total + " saves from " + nodeIds.Length + " nodes x " + PerNode + " characters in " + clock.ElapsedMilliseconds + " ms = " + (total * 1000L / Math.Max(1, clock.ElapsedMilliseconds)) + " saves/s (4-core shared container, .NET 8 JIT, tests in the same process)");
                Assert.AreEqual(0, rig.Metrics.SumOf(HubMetricNames.Alarms), rig.Log.All());
                Assert.AreEqual(0, rig.Core.Database.QueueDepth);
            }
        }
    }

    /// <summary>The end-to-end tests whose result does not depend on the provider (one run, on the local-file database: the fastest), but does depend on real time and real sockets.</summary>
    [TestFixture]
    public class CoreEndToEndWireTests
    {
        private static LinkGrant EnterHero(HubRig rig, TestNode node, out CharacterRecord hero, long connKey = 1)
        {
            AccountRecord acct = rig.NewAccount();
            hero = rig.NewCharacter(acct);
            return rig.Enter(node, acct, hero, connKey);
        }

        [Test]
        public void ASupersedingLink_ClosesTheOldOneFirst_AndWhatWasQueuedOnItNeverRuns()
        {
            using (HubRig rig = HubRig.Start(new HubRigOptions { WrapDb = db => new TestDatabase(db) }))
            {
                TestNode old = rig.ConnectedNode("city-1");
                LinkGrant g = EnterHero(rig, old, out CharacterRecord hero);
                LinkToken token = TestNode.TokenOf(g);
                long v = g.Character.Version;
                int saves = 0;
                rig.TestDb.Hook = m =>
                {
                    if (m == "Save" && Interlocked.Increment(ref saves) == 1)
                        Thread.Sleep(600); // the first save is running when the node's new link arrives
                };
                ulong running = old.Request(new RpcSave(token, v, Seed.Set("profile", "{\"n\":1}", "run1")));
                Assert.IsTrue(Wait.Until(() => rig.TestDb.Count("Save") == 1), "the first save started");
                ulong queued1 = old.Request(new RpcSave(token, v + 1, Seed.Set("profile", "{\"n\":2}", "run2")));
                ulong queued2 = old.Request(new RpcSave(token, v + 2, Seed.Set("profile", "{\"n\":3}", "run3")));
                Assert.IsTrue(Wait.Until(() => rig.Core.Database.QueueDepth >= 2), "two saves wait behind it in the character's lane");

                // the same process opens a new link (a flap seen from the node: it never noticed the old one die). Same incarnation, same generation, the request ids carry on
                ConnectResult c = old.Connect();
                Assert.IsTrue(c.Connected, c.Outcome + " " + c.Detail);
                Assert.IsTrue(c.Welcome.Resumed);
                Assert.IsTrue(old.WaitClosed(), "the hub closed the superseded link");
                rig.WaitGate("city-1");
                TestNode fresh = old; // one scriptable node, two links: the node object follows the newest

                // what ran is answered; what was queued behind it never will run, and the hub says so
                LinkResolved r1 = null;
                Assert.IsTrue(Wait.Until(() =>
                {
                    r1 = fresh.ResolveAndWait(running, RpcOp.Save, 3000);
                    return r1 != null && r1.State == ResolveState.Executed;
                }, 10_000), "the running save finished and is answered");
                Assert.AreEqual(DbStatus.Ok, r1.Result.Status);
                Assert.AreEqual(ResolveState.NotExecuted, fresh.ResolveAndWait(queued1, RpcOp.Save).State, "queued, never started: discarded and tombstoned");
                Assert.AreEqual(ResolveState.NotExecuted, fresh.ResolveAndWait(queued2, RpcOp.Save).State);
                rig.TestDb.Hook = null;
                Assert.AreEqual(1, rig.TestDb.Count("Save"), "the database saw ONE save: the two that were queued never ran");
                CharacterRecord rec = rig.RawDb.GetCharacter(hero.Id);
                Assert.AreEqual(v + 1, rec.Version);
                Assert.AreEqual("{\"n\":1}", rec.Section("profile"));

                // and the new link carries on from the right version
                Assert.AreEqual(v + 2, ((RpcSaveResult)fresh.Call(new RpcSave(token, v + 1, Seed.Set("profile", "{\"n\":2}", "run2b"))).Body).Version);
            }
        }

        [Test]
        public void AFloodOfRequestsOverTheWire_LeavesEveryHubTableBounded_AndTheHubStillServesItsNeighbours()
        {
            using (HubRig rig = HubRig.Start())
            {
                TestNode victim = rig.ConnectedNode("city-1");
                LinkGrant g = EnterHero(rig, victim, out CharacterRecord hero);
                TestNode flooder = rig.ConnectedNode("rogue-1");
                long seen = 0;
                flooder.Record = false;
                flooder.Tap = m =>
                {
                    if (m is LinkResponse)
                        Interlocked.Increment(ref seen);
                };
                long memoryBefore = GC.GetTotalMemory(true); // true: a full collection first
                const int Flood = 30_000;
                var random = new Random(1234);
                var bytes = new byte[16];
                for (int i = 0; i < Flood; i++)
                {
                    random.NextBytes(bytes);
                    string id = GameNet.Security.Hex.Encode(bytes);
                    ulong rid = flooder.Request(i % 2 == 0 ? (RpcBody)new RpcGetCharacterHeader(id) : new RpcRenewLease(new LinkToken(id, "city", 1)), 5000, null, flooder.NextRequestId > 64 ? flooder.NextRequestId - 64 : 0);
                    if (i % 500 == 0)
                    {
                        long target = i - 1000;
                        Assert.IsTrue(Wait.Until(() => Interlocked.Read(ref seen) >= target, 30_000), "the hub fell behind by more than a thousand answers at request " + i);
                    }
                }
                Assert.IsTrue(Wait.Until(() => Interlocked.Read(ref seen) >= Flood, 60_000), "every request was answered: " + Interlocked.Read(ref seen));
                Assert.IsTrue(Wait.Until(() => rig.Core.Database.QueueDepth == 0, 30_000));
                Assert.LessOrEqual(rig.Core.Registry.LedgerEntryTotal(), 400, "the ledger keeps only what the node has not acknowledged");
                Assert.LessOrEqual(rig.Core.Grants.Outstanding, 5);
                long grew = GC.GetTotalMemory(true) - memoryBefore;
                TestContext.Out.WriteLine("MEASURE flood: " + Flood + " requests, managed memory grew by " + grew / 1024 + " KiB, ledger entries " + rig.Core.Registry.LedgerEntryTotal());
                Assert.Less(grew, 24L * 1024 * 1024, "the hub's memory did not follow the number of requests");
                Assert.IsFalse(rig.Core.Registry.IsFrozen("rogue-1"), "refusals are not strikes");
                // the neighbour is served as before
                Assert.AreEqual(g.Character.Version + 1, ((RpcSaveResult)victim.Call(new RpcSave(TestNode.TokenOf(g), g.Character.Version, Seed.Set())).Body).Version);
            }
        }

        [Test]
        public void ANodeThatStopsReading_IsCutOffWhenItsQueueIsFull_AndNeverStallsAWorkerOrANeighbour_AndTheHubsMemoryStaysBounded()
        {
            // The repeated-output budget (F08) would stop this flood of big answers long before a queue fills: it is lifted here, because the test is about the transport's bound on a node that does not read.
            using (HubRig rig = HubRig.Start(new HubRigOptions { TuneConfig = c => { c.Limits.RepeatOutputBytesPerSecondPerNode = 1L << 50; c.Limits.RepeatOutputBurstBytesPerNode = 1L << 50; } }))
            {
                TestNode good = rig.ConnectedNode("city-1");
                LinkGrant g = EnterHero(rig, good, out CharacterRecord hero);
                LinkToken token = TestNode.TokenOf(g);
                TestNode slow = rig.ConnectedNode("rogue-1");
                // a character with a big section: every REPEAT of its AcquireLease (the lease it already holds) is answered with the whole record, about 200 KB
                AccountRecord acct = rig.NewAccount();
                CharacterRecord big = rig.NewCharacter(acct, null, new Dictionary<string, string> { { "profile", new string('x', 200_000) } });
                rig.Enter(slow, acct, big, 5);
                slow.Record = false;
                slow.StallReceive(); // it reads one message and never again: the hub's answers pile up towards it
                long memoryBefore = GC.GetTotalMemory(true);
                var stop = new ManualResetEventSlim(false);
                long sent = 0;
                var flood = new Thread(() =>
                {
                    try
                    {
                        for (int i = 0; i < 2_000 && !stop.IsSet; i++)
                        {
                            ulong ack = slow.NextRequestId > 8 ? slow.NextRequestId - 8 : 0;
                            slow.Request(new RpcAcquireLease(big.Id, RealmIds.City), 5000, null, ack);
                            Interlocked.Increment(ref sent);
                            if (i % 50 == 49)
                                Thread.Sleep(5);
                        }
                    }
                    catch (Exception)
                    {
                        // the link was closed under it: that is allowed
                    }
                }) { IsBackground = true };
                flood.Start();
                long worst = 0;
                long version = g.Character.Version;
                var clock = Stopwatch.StartNew();
                for (int i = 0; i < 150; i++)
                {
                    long t0 = clock.ElapsedMilliseconds;
                    LinkResponse r = good.Call(new RpcSave(token, version, Seed.Set("profile", "{\"i\":" + i + "}")), 30_000, 30_000);
                    worst = Math.Max(worst, clock.ElapsedMilliseconds - t0);
                    Assert.IsNotNull(r, "the neighbour got no answer while a node stopped reading");
                    Assert.AreEqual(DbStatus.Ok, r.Status, Seed.Describe(r));
                    version = ((RpcSaveResult)r.Body).Version;
                }
                Assert.IsTrue(Wait.Until(() => rig.Metrics.Counter_("sm_hub_link_closed_total{reason=\"send_queue_full\"}") >= 1, 30_000), "the hub cut the link of a node that does not read when the bounded send queue overflowed");
                Assert.IsNull(rig.Session("rogue-1"), "the cut node has no session any more");
                stop.Set();
                Assert.IsTrue(flood.Join(30_000), "the flooding thread ended");
                TestContext.Out.WriteLine("MEASURE slow reader: " + Interlocked.Read(ref sent) + " big requests sent to a node that stopped reading; its link was cut when its queue overflowed; the neighbour's 150 saves took at most " + worst + " ms each (4-core shared container, .NET 8 JIT)");
                Assert.Less(worst, 2000, "a node that does not read must not slow anybody else down");
                long grew = GC.GetTotalMemory(true) - memoryBefore;
                Assert.Less(grew, 64L * 1024 * 1024, "what the hub keeps for a node that does not read is bounded: " + grew / 1024 + " KiB");
                Assert.AreEqual(version, rig.RawDb.GetCharacter(hero.Id).Version);
                Assert.IsTrue(Wait.Until(() => rig.Core.Database.QueueDepth == 0, 30_000), "nothing of the cut node is left queued");
                slow.ResumeReceive();
            }
        }

        [Test]
        public void WhileTheDatabaseIsDown_TheBreakerFailsFastOverTheWire_AndTheFirstProbeAfterItsPauseClosesIt()
        {
            using (HubRig rig = HubRig.Start(new HubRigOptions
            {
                WrapDb = db => new TestDatabase(db),
                TuneConfig = c =>
                {
                    c.Limits.BreakerFailures = 3;
                    c.Limits.BreakerOpenMs = 300;
                    c.Limits.BreakerJitterMs = 0;
                },
            }))
            {
                TestNode a = rig.ConnectedNode("city-1");
                LinkGrant g = EnterHero(rig, a, out CharacterRecord hero);
                LinkToken token = TestNode.TokenOf(g);
                long v = g.Character.Version;
                rig.TestDb.Hook = m =>
                {
                    if (m == "Save")
                        throw new DbUnavailableException("down");
                };
                for (int i = 0; i < 3; i++)
                    Assert.AreEqual(DbStatus.Unavailable, a.Call(new RpcSave(token, v, Seed.Set())).Status);
                Assert.IsTrue(rig.Core.Database.Breaker.IsOpen, "three failures open it");
                Assert.AreEqual(1, rig.Metrics.GaugeValue(HubMetricNames.DbBreakerOpen));
                int calls = rig.TestDb.Count("Save");
                for (int i = 0; i < 20; i++)
                    Assert.AreEqual(DbStatus.Unavailable, a.Call(new RpcSave(token, v, Seed.Set())).Status);
                Assert.AreEqual(calls, rig.TestDb.Count("Save"), "while it is open the database is not asked at all");
                rig.TestDb.Hook = null;
                Thread.Sleep(450);
                long next = ((RpcSaveResult)a.Call(new RpcSave(token, v, Seed.Set("profile", "{\"back\":1}"))).Body).Version;
                Assert.AreEqual(v + 1, next, "the probe got through and the save applied once");
                Assert.IsFalse(rig.Core.Database.Breaker.IsOpen);
                Assert.AreEqual(0, rig.Metrics.GaugeValue(HubMetricNames.DbBreakerOpen));
                Assert.AreEqual(v + 1, rig.RawDb.GetCharacter(hero.Id).Version, "the failed saves wrote nothing");
            }
        }

        [Test]
        public void ARequestWhoseDeadlinePassedInTheQueue_NeverReachesTheDatabase_AndItsIdIsTombstoned()
        {
            using (HubRig rig = HubRig.Start(new HubRigOptions { WrapDb = db => new TestDatabase(db) }))
            {
                TestNode a = rig.ConnectedNode("city-1");
                LinkGrant g = EnterHero(rig, a, out CharacterRecord hero);
                LinkToken token = TestNode.TokenOf(g);
                long v = g.Character.Version;
                int saves = 0;
                rig.TestDb.Hook = m =>
                {
                    if (m == "Save" && Interlocked.Increment(ref saves) == 1)
                        Thread.Sleep(500);
                };
                ulong slow = a.Request(new RpcSave(token, v, Seed.Set("profile", "{\"slow\":1}", "slow")), 5000);
                Assert.IsTrue(Wait.Until(() => rig.TestDb.Count("Save") == 1));
                ulong hurried = a.Request(new RpcSave(token, v + 1, Seed.Set("profile", "{\"hurried\":1}", "hurried")), 100);
                LinkResponse expired = a.WaitResponse(hurried, 8000);
                Assert.IsNotNull(expired);
                Assert.AreEqual(RpcOutcome.Expired, expired.Outcome, "a deadline measured from the hub's arrival time, passed while it waited its turn");
                Assert.AreEqual(v + 1, VersionOf(a.WaitResponse(slow, 8000)));
                Assert.AreEqual(1, rig.TestDb.Count("Save"), "the database never saw the expired request");
                Assert.AreEqual(ResolveState.NotExecuted, a.ResolveAndWait(hurried, RpcOp.Save).State, "and it never will");
                Assert.AreEqual(v + 1, rig.RawDb.GetCharacter(hero.Id).Version);
                Assert.AreEqual("{\"slow\":1}", rig.RawDb.GetCharacter(hero.Id).Section("profile"));
            }
        }

        private static long VersionOf(LinkResponse r)
        {
            Assert.IsNotNull(r, "no response");
            Assert.AreEqual(RpcOutcome.Executed, r.Outcome, TestNode.Describe(r));
            Assert.AreEqual(DbStatus.Ok, r.Status, TestNode.Describe(r));
            return ((RpcSaveResult)r.Body).Version;
        }
    }
}
