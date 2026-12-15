using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using GameNet.Cluster;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Hub.Tests
{
    /// <summary>
    /// The exactly-once RPC executor (CLUSTER_SPEC E2/E3, DESIGN2 3.7): duplicates, resolve, acknowledgements, the memory bounds, deadlines, lanes and barriers, fairness, links that close, the database breaker. Deterministic: fake nodes, a manual hub clock,
    /// a real in-memory provider behind a wrapper that can block, delay and fail calls.
    /// </summary>
    [TestFixture]
    public class CoreExactlyOnceTests
    {
        private UnitHub hub;
        private FakeNode city;
        private AccountRecord acct;
        private CharacterRecord hero;

        private void Start(Action<HubConfig> tune = null, Func<IHubDatabase, TestDatabase> wrap = null)
        {
            hub = UnitHub.Create(tune, wrapDb: wrap == null, wrap: wrap);
            hub.StartWorkers();
            city = FakeNode.Connect(hub, "city-1");
            acct = Seed.Account(hub.RawDb);
            hero = Seed.Character(hub.RawDb, acct);
        }

        [TearDown]
        public void TearDown() => hub?.Dispose();

        private static LinkToken T(string id, long epoch = 1) => new LinkToken(id, "city", epoch);

        // ====================================================================== duplicates and resolve
        [Test]
        public void ADuplicateRequest_ExecutesOnce_AndGetsTheStoredAnswer_NotAConflict()
        {
            Start();
            LinkGrant g = Seed.Enter(hub, city, acct, hero);
            var body = new RpcSave(Seed.Token(g), g.Character.Version, Seed.Set("profile", "{\"once\":1}"));
            ulong id = city.Send(body);
            LinkResponse first = city.WaitResponse(id);
            Assert.AreEqual(DbStatus.Ok, first.Status);
            city.Send(body, id: id); // the node never saw the answer and asks again with the SAME id
            Assert.IsTrue(Wait.Until(() => city.ResponsesFor(id).Count >= 2));
            LinkResponse second = city.ResponsesFor(id)[1];
            Assert.AreEqual(DbStatus.Ok, second.Status, "the stored answer, not a Conflict from a second execution");
            Assert.AreEqual(((RpcSaveResult)first.Body).Version, ((RpcSaveResult)second.Body).Version);
            Assert.AreEqual(1, hub.TestDbCalls("Save"), "the database was asked once");
            Assert.AreEqual(g.Character.Version + 1, hub.RawDb.GetCharacter(hero.Id).Version, "applied once");
            Assert.AreEqual(1, hub.Core.Database.Stats.Duplicates);
            Assert.AreEqual(1, hub.Metrics.Counter_("sm_hub_rpc_total{op=\"save\",result=\"duplicate\"}"));
        }

        [Test]
        public void ADuplicateWhileItRuns_IsAnsweredInFlight_AndStillExecutesOnce()
        {
            Start();
            LinkGrant g = Seed.Enter(hub, city, acct, hero);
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
            var body = new RpcSave(Seed.Token(g), g.Character.Version, Seed.Set());
            ulong id = city.Send(body);
            Assert.IsTrue(started.Wait(5_000));
            city.Send(body, id: id);
            Assert.IsTrue(Wait.Until(() => city.ResponsesFor(id).Any(r => r.Outcome == RpcOutcome.InFlight)), "the duplicate is told: it is running");
            LinkResolved asked = city.ResolveAndWait(id, RpcOp.Save);
            Assert.AreEqual(ResolveState.InFlight, asked.State);
            gate.Set();
            Assert.IsTrue(Wait.Until(() => city.ResponsesFor(id).Any(r => r.Outcome == RpcOutcome.Executed)));
            Assert.AreEqual(1, city.ResponsesFor(id).Count(r => r.Outcome == RpcOutcome.Executed), "one execution, one answer");
            Assert.AreEqual(1, hub.TestDbCalls("Save"));
        }

        [Test]
        public void Resolve_OfAnExecutedRequest_ReturnsTheStoredResult()
        {
            Start();
            LinkGrant g = Seed.Enter(hub, city, acct, hero);
            ulong id = city.Send(new RpcSave(Seed.Token(g), g.Character.Version, Seed.Set()));
            LinkResponse r = city.WaitResponse(id);
            LinkResolved resolved = city.ResolveAndWait(id, RpcOp.Save);
            Assert.AreEqual(ResolveState.Executed, resolved.State);
            Assert.AreEqual(DbStatus.Ok, resolved.Result.Status);
            Assert.AreEqual(((RpcSaveResult)r.Body).Version, ((RpcSaveResult)resolved.Result.Body).Version, "the same result the node never saw");
        }

        [Test]
        public void Resolve_OfAnUnseenId_IsNotExecuted_AndTheRequestNeverRunsIfItArrivesLater()
        {
            Start();
            LinkGrant g = Seed.Enter(hub, city, acct, hero);
            LinkResolved r = city.ResolveAndWait(500, RpcOp.Save);
            Assert.AreEqual(ResolveState.NotExecuted, r.State);
            city.Send(new RpcSave(Seed.Token(g), g.Character.Version, Seed.Set()), id: 500); // the request that was "lost" turns up after all
            LinkResponse late = city.WaitResponse(500);
            Assert.AreEqual(RpcOutcome.NotExecuted, late.Outcome, "it was resolved as 'never ran': it never will");
            Assert.AreEqual(0, hub.TestDbCalls("Save"));
            Assert.AreEqual(g.Character.Version, hub.RawDb.GetCharacter(hero.Id).Version);
        }

        [Test]
        public void AnAcknowledgedId_IsAReplay_NeverExecuted_AndTheAcknowledgementFreesTheResults()
        {
            Start();
            LinkGrant g = Seed.Enter(hub, city, acct, hero);
            for (int i = 0; i < 5; i++)
                Assert.AreEqual(DbStatus.Ok, city.Call(new RpcRenewLease(Seed.Token(g))).Status);
            int before = hub.TestDbCalls("RenewLease");
            int held = city.Session.Ledger.Count;
            Assert.GreaterOrEqual(held, 6, "the results are remembered until acknowledged");
            ulong next = city.Send(new RpcRenewLease(Seed.Token(g)), ackedUpTo: city.NextRequestId - 1);
            city.WaitResponse(next);
            Assert.Less(city.Session.Ledger.Count, held, "the acknowledgement freed the memory");
            ulong old = 3;
            city.Send(new RpcRenewLease(Seed.Token(g)), id: old);
            LinkResponse r = city.WaitResponse(old);
            Assert.IsTrue(city.ResponsesFor(old).Any(x => x.Outcome == RpcOutcome.Refused && x.Refuse == RefuseReason.Invalid), "an id the node has acknowledged is refused as a replay");
            Assert.AreEqual(before + 1, hub.TestDbCalls("RenewLease"), "and never ran again");
            Assert.AreEqual(1, hub.Core.Database.Stats.Replays);
            Assert.IsNotNull(r);
        }

        [Test]
        public void TheDedupeBound_AnswersBusy_NeverGrowsMemory_AndAnAckMakesRoom_AndABusyIdMayBeSentAgain()
        {
            Start(c => c.Limits.MaxDedupeEntriesPerNode = 50);
            var dummy = T(new string('c', 32));
            for (int i = 0; i < 200; i++)
                city.Send(new RpcRenewLease(dummy));
            Assert.IsTrue(Wait.Until(() => city.Link.Messages<LinkResponse>().Count >= 200));
            IReadOnlyList<LinkResponse> all = city.Link.Messages<LinkResponse>();
            Assert.AreEqual(50, all.Count(r => r.Outcome == RpcOutcome.Executed), "the table holds 50");
            Assert.AreEqual(150, all.Count(r => r.Outcome == RpcOutcome.Busy), "the rest are told to back off: nothing ran, nothing was remembered");
            Assert.LessOrEqual(city.Session.Ledger.Count, 50);
            Assert.AreEqual(150, hub.Metrics.Counter_("sm_hub_rpc_total{op=\"renewlease\",result=\"busy\"}"));
            Assert.AreEqual(50, hub.TestDbCalls("RenewLease"));
            ulong fresh = city.Send(new RpcRenewLease(dummy), ackedUpTo: 50); // id 201, acknowledging 1..50
            Assert.AreEqual(RpcOutcome.Executed, city.WaitResponse(fresh).Outcome, "the acknowledgement made room");
            city.Send(new RpcRenewLease(dummy), id: 51, ackedUpTo: 50);
            Assert.IsTrue(Wait.Until(() => city.ResponsesFor(51).Any(r => r.Outcome == RpcOutcome.Executed)), "a request that was told Busy may be sent again later");
        }

        [Test]
        public void TheDedupeMemory_IsFreedByAnAckOnAHeartbeat()
        {
            Start();
            var dummy = T(new string('c', 32));
            for (int i = 0; i < 20; i++)
                city.Call(new RpcRenewLease(dummy));
            Assert.AreEqual(20, hub.Core.Registry.LedgerEntryTotal());
            city.Heartbeat(1, ackedUpTo: 20);
            Assert.AreEqual(0, hub.Core.Registry.LedgerEntryTotal());
            hub.Core.RunHousekeepingOnce();
            Assert.AreEqual(0, hub.Metrics.GaugeValue("sm_hub_dedupe_entries"));
        }

        [Test]
        public void TheDedupeMemory_AgesOutAfterTwoLeaseTimes_EvenIfTheNodeNeverAcknowledges()
        {
            Start();
            var dummy = T(new string('c', 32));
            for (int i = 0; i < 10; i++)
                city.Call(new RpcRenewLease(dummy));
            hub.Time.Advance(2L * hub.Core.Context.Timing.LeaseMs - 1);
            Assert.AreEqual(0, hub.Core.Registry.PruneLedgers(hub.Core.Context.Timing.DedupeRetentionMs));
            hub.Time.Advance(2);
            Assert.AreEqual(10, hub.Core.Registry.PruneLedgers(hub.Core.Context.Timing.DedupeRetentionMs), "kept until acked or 2 x T_lease");
            Assert.AreEqual(0, hub.Core.Registry.LedgerEntryTotal());
            city.Send(new RpcRenewLease(dummy), id: 4);
            Assert.IsTrue(Wait.Until(() => city.ResponsesFor(4).Any(r => r.Outcome == RpcOutcome.Refused)), "an id that aged out is a replay: refused, never run again");
        }

        // ====================================================================== deadlines
        [Test]
        public void ADeadlineThatPassedBeforeTheRequestStarted_DropsIt_TombstonedAndCounted()
        {
            Start();
            LinkGrant g = Seed.Enter(hub, city, acct, hero);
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
            ulong first = city.Send(new RpcSave(Seed.Token(g), g.Character.Version, Seed.Set("profile", "{\"a\":1}")), deadlineMs: 5_000);
            Assert.IsTrue(started.Wait(5_000));
            var second = new RpcSave(Seed.Token(g), g.Character.Version + 1, Seed.Set("profile", "{\"b\":2}"));
            ulong late = city.Send(second, deadlineMs: 100); // queued behind the first in the character's lane
            hub.Time.Advance(500);                            // the hub's clock: 500 ms pass while the first is still in the database
            gate.Set();
            Assert.AreEqual(DbStatus.Ok, city.WaitResponse(first).Status);
            LinkResponse r = city.WaitResponse(late);
            Assert.AreEqual(RpcOutcome.Expired, r.Outcome, "how long the hub may still START it: it ran out");
            Assert.AreEqual(1, hub.TestDbCalls("Save"), "the expired request never reached the database");
            Assert.AreEqual(1, hub.Metrics.Counter_("sm_hub_expired_total"));
            Assert.AreEqual(1, hub.Core.Database.Stats.Expired);
            Assert.AreEqual(ResolveState.NotExecuted, city.ResolveAndWait(late, RpcOp.Save).State, "tombstoned: it never will");
            city.Send(second, id: late, deadlineMs: 60_000); // a duplicate cannot revive it
            Assert.IsTrue(Wait.Until(() => city.ResponsesFor(late).Count >= 2));
            Assert.AreEqual(RpcOutcome.Expired, city.ResponsesFor(late)[1].Outcome);
            Assert.AreEqual(1, hub.TestDbCalls("Save"));
            Assert.AreEqual("{\"a\":1}", hub.RawDb.GetCharacter(hero.Id).Section("profile"));
        }

        // ====================================================================== lanes
        private sealed class LaneProbe : TestDatabase
        {
            private readonly ConcurrentDictionary<string, int> active = new ConcurrentDictionary<string, int>();
            private int global;
            private int peak;
            public int Violations;

            public LaneProbe(IHubDatabase inner) : base(inner)
            {
            }

            public int Peak => Volatile.Read(ref peak);

            private void Begin(string key)
            {
                if (active.AddOrUpdate(key, 1, (k, v) => v + 1) != 1)
                    Interlocked.Increment(ref Violations);
                int g = Interlocked.Increment(ref global);
                int p;
                while (g > (p = Volatile.Read(ref peak)) && Interlocked.CompareExchange(ref peak, g, p) != p)
                {
                }
            }

            private void End(string key)
            {
                Interlocked.Decrement(ref global);
                active.AddOrUpdate(key, 0, (k, v) => v - 1);
            }

            public override DbResult<long> Save(LeaseToken token, long expectedVersion, SaveSet set, long nowMs, long ttlMs)
            {
                Enter("Save", nowMs);
                Begin(token.CharacterId);
                try
                {
                    Thread.Sleep(2);
                    return Inner.Save(token, expectedVersion, set, nowMs, ttlMs);
                }
                finally
                {
                    End(token.CharacterId);
                }
            }

            public override DbResult<List<long>> SaveMany(IReadOnlyList<SaveItem> items, long nowMs, long ttlMs)
            {
                Enter("SaveMany", nowMs);
                string[] keys = items.Select(i => i.Token.CharacterId).OrderBy(k => k, StringComparer.Ordinal).ToArray();
                foreach (string k in keys)
                    Begin(k);
                try
                {
                    Thread.Sleep(2);
                    return Inner.SaveMany(items, nowMs, ttlMs);
                }
                finally
                {
                    foreach (string k in keys)
                        End(k);
                }
            }
        }

        [Test]
        public void ARequestsOfOneCharacter_RunStrictlyOneAtATimeInSendOrder_WhileOtherCharactersRunInParallel()
        {
            LaneProbe probe = null;
            Start(wrap: db => probe = new LaneProbe(db));
            const int characters = 8, perCharacter = 30;
            var chars = new List<CharacterRecord>();
            var grants = new List<LinkGrant>();
            var owners = new List<AccountRecord>();
            for (int i = 0; i < characters; i++)
            {
                AccountRecord a = Seed.Account(hub.RawDb);
                CharacterRecord c = Seed.Character(hub.RawDb, a);
                owners.Add(a);
                chars.Add(c);
                grants.Add(Seed.Enter(hub, city, a, c));
            }
            // pipelined: no waiting for an answer. The expected versions chain, so ANY reordering inside a lane is a Conflict.
            var ids = new List<ulong>();
            for (int k = 0; k < perCharacter; k++)
                for (int i = 0; i < characters; i++)
                    ids.Add(city.Send(new RpcSave(Seed.Token(grants[i]), grants[i].Character.Version + k, Seed.Set("profile", "{\"k\":" + k + "}"))));
            Assert.IsTrue(Wait.Until(() => ids.All(id => city.ResponsesFor(id).Count > 0), 60_000), "every request is answered");
            foreach (ulong id in ids)
                Assert.AreEqual(DbStatus.Ok, city.ResponsesFor(id)[0].Status, "request " + id + " ran out of order: " + Seed.Describe(city.ResponsesFor(id)[0]));
            for (int i = 0; i < characters; i++)
                Assert.AreEqual(grants[i].Character.Version + perCharacter, hub.RawDb.GetCharacter(chars[i].Id).Version);
            Assert.AreEqual(0, probe.Violations, "two requests of one character were never in the database at once");
            Assert.GreaterOrEqual(probe.Peak, 2, "different characters did run in parallel");
        }

        [Test]
        public void ATrade_IsABarrier_NoRequestOfEitherCharacterRunsInBetween()
        {
            LaneProbe probe = null;
            Start(wrap: db => probe = new LaneProbe(db));
            AccountRecord a2 = Seed.Account(hub.RawDb);
            CharacterRecord hero2 = Seed.Character(hub.RawDb, a2);
            LinkGrant g1 = Seed.Enter(hub, city, acct, hero);
            LinkGrant g2 = Seed.Enter(hub, city, a2, hero2);
            long v1 = g1.Character.Version, v2 = g2.Character.Version;
            var ids = new List<ulong>();
            for (int round = 0; round < 15; round++)
            {
                ids.Add(city.Send(new RpcSave(Seed.Token(g1), v1, Seed.Set())));
                ids.Add(city.Send(new RpcSave(Seed.Token(g2), v2, Seed.Set())));
                ids.Add(city.Send(new RpcSaveMany(new[] { new LinkSaveItem(Seed.Token(g1), v1 + 1, Seed.Set()), new LinkSaveItem(Seed.Token(g2), v2 + 1, Seed.Set()) })));
                ids.Add(city.Send(new RpcSave(Seed.Token(g1), v1 + 2, Seed.Set())));
                v1 += 3;
                v2 += 2;
            }
            Assert.IsTrue(Wait.Until(() => ids.All(id => city.ResponsesFor(id).Count > 0), 60_000));
            foreach (ulong id in ids)
                Assert.AreEqual(DbStatus.Ok, city.ResponsesFor(id)[0].Status, "id " + id + ": " + Seed.Describe(city.ResponsesFor(id)[0]));
            Assert.AreEqual(0, probe.Violations);
            Assert.AreEqual(v1, hub.RawDb.GetCharacter(hero.Id).Version);
            Assert.AreEqual(v2, hub.RawDb.GetCharacter(hero2.Id).Version);
        }

        // ====================================================================== fairness and bounds
        [Test]
        public void ANodeThatFloods_CannotStarveAnother()
        {
            Start(c => c.Limits.Workers = 1);
            FakeNode quiet = FakeNode.Connect(hub, "city-2");
            hub.TestDb.Hook = m =>
            {
                if (m == "RenewLease")
                    Thread.Sleep(10);
            };
            var dummy = T(new string('c', 32));
            for (int i = 0; i < 60; i++)
                city.Send(new RpcRenewLease(dummy));
            Wait.Until(() => city.Link.Messages<LinkResponse>().Count >= 1);
            ulong mine = quiet.Send(new RpcRenewLease(dummy));
            Assert.IsNotNull(quiet.WaitResponse(mine, 20_000));
            int floodDone = city.Link.Messages<LinkResponse>().Count;
            Assert.LessOrEqual(floodDone, 8, "one worker, sixty queued requests of the flooder: the quiet node was served after a few, not after all (" + floodDone + ")");
            Assert.IsTrue(Wait.Until(() => city.Link.Messages<LinkResponse>().Count >= 60, 30_000));
        }

        [Test]
        public void ThePerLinkBound_AnswersBusy_AndABusyIdIsForgotten_SoItMayBeSentAgain()
        {
            Start(c => c.Limits.MaxOutstandingRequestsPerLink = 5);
            var gate = new ManualResetEventSlim(false);
            hub.TestDb.Hook = m =>
            {
                if (m == "RenewLease")
                    gate.Wait(20_000);
            };
            var dummy = T(new string('c', 32));
            var ids = Enumerable.Range(0, 8).Select(_ => city.Send(new RpcRenewLease(dummy))).ToList();
            Assert.IsTrue(Wait.Until(() => city.Link.Messages<LinkResponse>().Count(r => r.Outcome == RpcOutcome.Busy) == 3));
            Assert.AreEqual(3, city.Link.Messages<LinkResponse>().Count(r => r.Outcome == RpcOutcome.Busy), "five accepted, three told to wait");
            gate.Set();
            Assert.IsTrue(Wait.Until(() => city.Link.Messages<LinkResponse>().Count(r => r.Outcome == RpcOutcome.Executed) == 5));
            hub.TestDb.Hook = null;
            ulong busyId = ids[7];
            city.Send(new RpcRenewLease(dummy), id: busyId);
            Assert.IsTrue(Wait.Until(() => city.ResponsesFor(busyId).Any(r => r.Outcome == RpcOutcome.Executed)), "forgotten after Busy: it runs when sent again");
        }

        [Test]
        public void ANodeThatInventsManyIdsLanesAndCharacters_GrowsNothing()
        {
            Start();
            // 20,000 requests with a distinct id, a distinct character and a distinct lane each, acknowledged as it goes, and 200,000 resolves of ids it never sent
            for (int i = 1; i <= 20_000; i++)
            {
                var tok = T(i.ToString("x32"));
                ulong id = city.Send(new RpcRenewLease(tok), ackedUpTo: city.NextRequestId > 64 ? city.NextRequestId - 64 : 0);
                if (i % 100 == 0)
                    city.WaitResponse(id, 30_000);
            }
            Assert.IsTrue(Wait.Until(() => hub.Core.Database.QueueDepth == 0, 60_000));
            for (ulong r = 1_000_000; r < 1_200_000; r++)
                city.Resolve(r, RpcOp.Save);
            Assert.LessOrEqual(city.Session.Ledger.Count, 64 + 100, "executed and acknowledged: the table stays small");
            Assert.LessOrEqual(city.Session.Ledger.Tombstones, hub.Core.Context.Limits.MaxTombstonesPerNode, "tombstones are bounded");
            Assert.LessOrEqual(city.Session.Ledger.AgeQueueLength, 4 * hub.Core.Context.Limits.MaxTombstonesPerNode + 400);
            Assert.AreEqual(0, hub.Core.Database.QueueDepth);
        }

        // ====================================================================== links that close
        [Test]
        public void AClosedLink_DiscardsAndTombstonesWhatHadNotStarted_BeforeTheNextLinkIsServed_AndTheRunningOneIsAnsweredOnTheNewLink()
        {
            Start();
            LinkGrant g = Seed.Enter(hub, city, acct, hero);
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
            long v = g.Character.Version;
            ulong running = city.Send(new RpcSave(Seed.Token(g), v, Seed.Set("profile", "{\"r\":1}")));
            Assert.IsTrue(started.Wait(5_000));
            var queuedBody = new RpcSave(Seed.Token(g), v + 1, Seed.Set("profile", "{\"q\":2}"));
            ulong q1 = city.Send(queuedBody);
            ulong q2 = city.Send(new RpcSave(Seed.Token(g), v + 2, Seed.Set("profile", "{\"q\":3}")));

            hub.Core.Handler.OnLinkClosed(city.Link, LinkCloseReason.PeerClosed); // the link ends ...
            Assert.AreEqual(2, city.Session.Ledger.Tombstones, "... and by the time that callback returns the queued requests are tombstoned (the transport finishes it BEFORE admitting the newcomer)");
            Assert.AreEqual(2, hub.Core.Database.Stats.Discarded);

            FakeNode again = FakeNode.Connect(hub, "city-1", after: city); // the same process on a new link
            Assert.IsTrue(again.Session.Resumed);
            Assert.AreEqual(ResolveState.NotExecuted, again.ResolveAndWait(q1, RpcOp.Save).State, "it never ran and now never will: the node may decide again");
            again.Send(queuedBody, id: q1);
            Assert.AreEqual(RpcOutcome.NotExecuted, again.WaitResponse(q1).Outcome);
            gate.Set();
            LinkResponse r = again.WaitResponse(running);
            Assert.IsNotNull(r, "the request that was already running finished, and its answer went to the node's NEW link");
            Assert.AreEqual(DbStatus.Ok, r.Status);
            Assert.AreEqual(ResolveState.Executed, again.ResolveAndWait(running, RpcOp.Save).State);
            Assert.AreEqual(1, hub.TestDbCalls("Save"), "of the three, only the running one ever reached the database");
            Assert.AreEqual(v + 1, hub.RawDb.GetCharacter(hero.Id).Version);
            Assert.AreEqual(ResolveState.NotExecuted, again.ResolveAndWait(q2, RpcOp.Save).State);
        }

        [Test]
        public void AnAnswerIsNeverHandedToALaterIncarnation_WhoseRequestIdsStartAtOneAgain()
        {
            Start(c => c.RequireProvenDeath = false);
            LinkGrant g = Seed.Enter(hub, city, acct, hero);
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
            ulong running = city.Send(new RpcSave(Seed.Token(g), g.Character.Version, Seed.Set()));
            Assert.IsTrue(started.Wait(5_000));
            hub.Core.Handler.OnLinkClosed(city.Link, LinkCloseReason.PeerClosed);
            FakeNode replacement = FakeNode.Connect(hub, "city-1"); // a NEW PROCESS of the same node id: another incarnation, another generation
            Assert.AreNotEqual(city.Session.Incarnation, replacement.Session.Incarnation);
            gate.Set();
            Assert.IsTrue(Wait.Until(() => hub.Core.Database.Stats.Executed >= 2, 10_000));
            Thread.Sleep(200);
            Assert.AreEqual(0, replacement.Link.Messages<LinkResponse>().Count, "the old process's answer must not reach the new process: it would match a request of its own that has the same id (" + running + ")");
        }

        // ====================================================================== the database breaker
        [Test]
        public void WhileTheDatabaseIsDown_TheBreakerFailsFast_AndAProbeClosesItAgain()
        {
            Start();
            var dummy = T(new string('c', 32));
            hub.TestDb.Hook = m =>
            {
                if (m == "RenewLease")
                    throw new DbUnavailableException("down");
            };
            for (int i = 0; i < hub.Core.Context.Limits.BreakerFailures; i++)
                Assert.AreEqual(DbStatus.Unavailable, city.Call(new RpcRenewLease(dummy)).Status);
            Assert.AreEqual(5, hub.TestDbCalls("RenewLease"));
            Assert.IsTrue(hub.Core.Database.Breaker.IsOpen);
            Assert.AreEqual(1, hub.Metrics.GaugeValue("sm_hub_db_breaker_open"));
            for (int i = 0; i < 20; i++)
                Assert.AreEqual(DbStatus.Unavailable, city.Call(new RpcRenewLease(dummy)).Status);
            Assert.AreEqual(5, hub.TestDbCalls("RenewLease"), "an open breaker never sends a call to the database: nothing queues behind a dead connection");
            // it is still down when the cool-down ends: the probe fails and it opens again
            hub.Time.Advance(hub.Core.Context.Limits.BreakerOpenMs + hub.Core.Context.Limits.BreakerJitterMs + 1);
            Assert.AreEqual(DbStatus.Unavailable, city.Call(new RpcRenewLease(dummy)).Status);
            Assert.AreEqual(6, hub.TestDbCalls("RenewLease"), "exactly one probe");
            Assert.AreEqual(DbStatus.Unavailable, city.Call(new RpcRenewLease(dummy)).Status);
            Assert.AreEqual(6, hub.TestDbCalls("RenewLease"), "and open again");
            // the database recovers
            hub.TestDb.Hook = null;
            hub.Time.Advance(hub.Core.Context.Limits.BreakerOpenMs + hub.Core.Context.Limits.BreakerJitterMs + 1);
            Assert.AreNotEqual(DbStatus.Unavailable, city.Call(new RpcRenewLease(dummy)).Status, "the probe got through");
            Assert.IsFalse(hub.Core.Database.Breaker.IsOpen);
            Assert.AreEqual(0, hub.Metrics.GaugeValue("sm_hub_db_breaker_open"));
            Assert.AreNotEqual(DbStatus.Unavailable, city.Call(new RpcRenewLease(dummy)).Status);
            Assert.AreEqual(8, hub.TestDbCalls("RenewLease"));
        }

        [Test]
        public void AThrottledOrRejectedDatabase_IsNotAnOutage_TheBreakerStaysClosed()
        {
            Start();
            var dummy = T(new string('c', 32));
            Exception toThrow = new DbThrottledException("shedding");
            hub.TestDb.Hook = m =>
            {
                if (m == "RenewLease")
                    throw toThrow;
            };
            for (int i = 0; i < 12; i++)
                Assert.AreEqual(DbStatus.Throttled, city.Call(new RpcRenewLease(dummy)).Status, "non-terminal: back off and try again");
            toThrow = new DbRejectedException("a text no provider stores");
            for (int i = 0; i < 12; i++)
                Assert.AreEqual(DbStatus.Invalid, city.Call(new RpcRenewLease(dummy)).Status);
            Assert.IsFalse(hub.Core.Database.Breaker.IsOpen, "the connection is healthy: one poisoned call must not stop everybody");
            Assert.AreEqual(24, hub.TestDbCalls("RenewLease"));
        }

        [Test]
        public void ADatabaseThatThrowsSomethingUnexpected_IsAFaultNotAnAnswer_AndTheWorkerSurvives()
        {
            Start();
            var dummy = T(new string('c', 32));
            hub.TestDb.Hook = m =>
            {
                if (m == "RenewLease")
                    throw new InvalidOperationException("a bug in a provider");
            };
            Assert.AreEqual(DbStatus.Unavailable, city.Call(new RpcRenewLease(dummy)).Status);
            Assert.GreaterOrEqual(hub.Metrics.Counter_("sm_hub_alarms_total{kind=\"op_fault\"}"), 1);
            hub.TestDb.Hook = null;
            Assert.AreNotEqual(DbStatus.Unavailable, city.Call(new RpcRenewLease(dummy)).Status, "the worker that caught it is still serving");
        }
    }
}
