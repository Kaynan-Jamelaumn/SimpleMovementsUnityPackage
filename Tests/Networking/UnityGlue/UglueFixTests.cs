#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using GameNet.Diagnostics;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// Tests of the pure pieces added by the verification fixes (task ugluefix): the two-party exchange with an exact undo (<see cref="ValueMove.RunExchange"/>), the per-character value-move budget, the circuit breaker
    /// and the fail-fast of value moves, the escrow check of the guard, and the pickup resolution that follows units used while the pickup was unknown. The repro tests of the verifiers stay in UglueVerify*Tests.
    /// </summary>
    public class UglueFixTests
    {
        private SessionRig rig;
        private FlakyDatabase flaky;
        private SessionManager server;
        private CharacterRecord a, b;
        private LiveCharacter sa, sb;

        [SetUp]
        public void SetUp()
        {
            rig = new SessionRig();
            flaky = new FlakyDatabase(rig.Inner);
            server = new SessionManager(flaky, "srv", rig.Clock, rig.Options);
            a = rig.NewChar("Aria", 10);
            b = rig.NewChar("Bryn", 10);
            sa = server.Open(rig.Account.Id, a.Id, RealmIds.City).Session;
            sb = server.Open(rig.Account.Id, b.Id, RealmIds.City).Session;
        }

        [TearDown]
        public void TearDown() => rig.Dispose();

        private static IList<SessionManager.Part> Two(LiveCharacter x, int xi, LiveCharacter y, int yi) =>
            new[] { new SessionManager.Part { Session = x, Sections = SessionRig.Inv(xi) }, new SessionManager.Part { Session = y, Sections = SessionRig.Inv(yi) } };

        // ------------------------------------------------------------------ RunExchange
        [Test]
        public void Exchange_Committed_IsDone_AndNothingIsUndone()
        {
            int undone = 0;
            ValueMoveEnd? late = null;
            ExchangeFlow f = ValueMove.RunExchange(server, Two(sa, 7, sb, 13), () => undone++, e => late = e);
            Assert.AreEqual(ExchangeFlow.Done, f);
            Assert.AreEqual(0, undone);
            Assert.IsNull(late);
            Assert.AreEqual(7, rig.Stored(a));
            Assert.AreEqual(13, rig.Stored(b));
        }

        [Test]
        public void Exchange_Refused_UndoesExactlyOnce_AndIsUndone()
        {
            flaky.Decide = op => op == "SaveMany" ? FlakyDatabase.Fault.Before : FlakyDatabase.Fault.None;
            int undone = 0;
            ExchangeFlow f = ValueMove.RunExchange(server, Two(sa, 7, sb, 13), () => undone++, null);
            Assert.AreEqual(ExchangeFlow.Undone, f);
            Assert.AreEqual(1, undone);
            Assert.AreEqual(10, rig.Stored(a));
        }

        [Test]
        public void Exchange_Unknown_ThatWasStored_LeavesMemoryAlone_AndTheLateCallbackSaysStored()
        {
            flaky.Decide = op => op == "SaveMany" ? FlakyDatabase.Fault.After : FlakyDatabase.Fault.None;   // stored, the answer is lost
            int undone = 0;
            var ends = new List<ValueMoveEnd>();
            ExchangeFlow f = ValueMove.RunExchange(server, Two(sa, 7, sb, 13), () => undone++, ends.Add);
            flaky.Decide = null;
            Assert.AreEqual(ExchangeFlow.Pending, f);
            Assert.AreEqual(0, undone, "an unknown answer must NOT put anybody back to the stored record");
            Assert.AreEqual(0, ends.Count);
            Assert.AreEqual(7, rig.Stored(a), "it WAS stored");
            server.Pump();
            CollectionAssert.AreEqual(new[] { ValueMoveEnd.Stored }, ends);
            Assert.AreEqual(0, undone, "found stored: the exchange stands");
            server.Pump();
            Assert.AreEqual(1, ends.Count, "once");
        }

        [Test]
        public void Exchange_Unknown_ThatWasNotStored_IsUndoneExactlyOnce_WhenTheSessionLayerFindsOut()
        {
            var lost = new LostDatabase(rig.Inner);
            var x = new SessionManager(lost, "srv-2", rig.Clock, rig.Options);
            CharacterRecord c = rig.NewChar("Cleo"), d = rig.NewChar("Dara");
            LiveCharacter sc = x.Open(rig.Account.Id, c.Id, RealmIds.City).Session, sd = x.Open(rig.Account.Id, d.Id, RealmIds.City).Session;
            lost.Armed = true;
            int undone = 0;
            var ends = new List<ValueMoveEnd>();
            ExchangeFlow f = ValueMove.RunExchange(x, Two(sc, 7, sd, 13), () => undone++, ends.Add);
            Assert.AreEqual(ExchangeFlow.Pending, f);
            Assert.AreEqual(0, undone);
            x.Pump();
            Assert.AreEqual(1, undone, "found NOT stored: exactly the exchange is undone");
            CollectionAssert.AreEqual(new[] { ValueMoveEnd.NotStored }, ends);
            for (int i = 0; i < 4; i++)
            {
                rig.Clock.Advance(3_000);
                x.Pump();
            }
            Assert.AreEqual(1, undone);
            Assert.AreEqual(10, rig.Stored(c));
        }

        private sealed class LostDatabase : DelegatingDatabase
        {
            public bool Armed;

            public LostDatabase(ICharacterDatabase inner) : base(inner) { }

            public override DbResult<List<long>> SaveMany(IReadOnlyList<SaveItem> items, long nowMs, long ttlMs)
            {
                bool fence = items.All(i => i.Set == null || i.Set.Sections.Count == 0);
                if (!fence && Armed)
                {
                    Armed = false;
                    throw new DbUnavailableException("the request was lost", null, true);
                }
                return base.SaveMany(items, nowMs, ttlMs);
            }
        }

        // ------------------------------------------------------------------ the budget
        [Test]
        public void Budget_AllowsABurst_ThenAFewPerSecond_PerCharacter()
        {
            long now = 1_000;
            var budget = new ValueMoveBudget(() => now);
            int allowed = 0;
            for (int i = 0; i < 40; i++)
                if (budget.TryStart(1))
                    allowed++;
            Assert.AreEqual((int)ValueMoveBudget.Burst, allowed, "a hostile client's 40 requests in one instant");
            Assert.IsTrue(budget.TryStart(2), "another character has its own budget");
            now += 1_000;
            allowed = 0;
            for (int i = 0; i < 40; i++)
                if (budget.TryStart(1))
                    allowed++;
            Assert.AreEqual((int)ValueMoveBudget.PerSecond, allowed, "after one second only the refill is back");
        }

        [Test]
        public void WriteBudget_IsSmallerThanTheMoveBudget_AndRefillsSlowly()
        {
            long now = 1_000;
            var budget = new ValueMoveBudget(() => now, ValueMoveBudget.WriteBurst, ValueMoveBudget.WritePerSecond);
            int allowed = 0;
            for (int i = 0; i < 40; i++)
                if (budget.TryStart(7))
                    allowed++;
            Assert.AreEqual((int)ValueMoveBudget.WriteBurst, allowed, "40 chest closes in one instant cost at most the burst of whole-world writes");
            Assert.Less(ValueMoveBudget.WriteBurst, ValueMoveBudget.Burst);
            now += 1_000;
            allowed = 0;
            for (int i = 0; i < 40; i++)
                if (budget.TryStart(7))
                    allowed++;
            Assert.AreEqual((int)ValueMoveBudget.WritePerSecond, allowed, "one second later one more write is allowed");
        }

        [Test]
        public void Budget_RemembersABoundedNumberOfCharacters()
        {
            long now = 1;
            var budget = new ValueMoveBudget(() => now);
            for (long i = 0; i < ValueMoveBudget.MaxOwners * 3; i++)
            {
                budget.TryStart(i);
                now++;
            }
            Assert.LessOrEqual(budget.Owners, ValueMoveBudget.MaxOwners);
        }

        // ------------------------------------------------------------------ the guard, the breaker and the fail-fast
        private sealed class HangingDatabase : DelegatingDatabase
        {
            public volatile bool Hang;
            public readonly ManualResetEventSlim Gate = new ManualResetEventSlim(false);
            public int Entered;

            public HangingDatabase(ICharacterDatabase inner) : base(inner) { }

            public override DbResult<List<long>> SaveMany(IReadOnlyList<SaveItem> items, long nowMs, long ttlMs)
            {
                if (Hang)
                {
                    Interlocked.Increment(ref Entered);
                    Gate.Wait(20_000);
                }
                return base.SaveMany(items, nowMs, ttlMs);
            }
        }

        private static void WaitUntil(Func<bool> cond, int ms = 5_000)
        {
            var sw = Stopwatch.StartNew();
            while (!cond() && sw.ElapsedMilliseconds < ms)
                Thread.Sleep(5);
        }

        [Test]
        public void PooledExecutor_ReportsWhetherABlockingThreadIsFree()
        {
            using (var pool = new PooledSessionExecutor(2, 1))
            {
                Assert.IsTrue(pool.HasFreeBlockingThread);
                var gate = new ManualResetEventSlim(false);
                var started = new ManualResetEventSlim(false);
                pool.ScheduleBlocking(() => { started.Set(); gate.Wait(5_000); });
                Assert.IsTrue(started.Wait(5_000));
                Assert.IsFalse(pool.HasFreeBlockingThread, "the only blocking thread is busy");
                gate.Set();
                WaitUntil(() => pool.HasFreeBlockingThread);
                Assert.IsTrue(pool.HasFreeBlockingThread);
            }
            Assert.IsTrue(InlineSessionExecutor.Instance.HasFreeBlockingThread);
            Assert.IsTrue(new ManualSessionExecutor().HasFreeBlockingThread);
        }

        [Test]
        public void ConsecutiveDeadlineMisses_OpenTheBreaker_ThenEveryValueMoveIsRefusedAtOnce_AndTheGuardSaysSo()
        {
            using (var pool = new PooledSessionExecutor(2, 4))
            {
                var hang = new HangingDatabase(rig.Inner);
                var options = new PersistenceOptions { ValueMoveBreakerMisses = 3, ValueMoveBreakerMs = 60_000 };
                var srv = new SessionManager(hang, "srv", rig.Clock, options, null, pool);
                var sessions = new List<LiveCharacter>();
                for (int i = 0; i < 5; i++)
                    sessions.Add(srv.Open(rig.Account.Id, rig.NewChar("P" + i).Id, RealmIds.City).Session);
                try
                {
                    hang.Hang = true;
                    for (int i = 0; i < 3; i++)
                    {
                        ValueMoveOutcome o = srv.CommitValueMove(new[] { new SessionManager.Part { Session = sessions[i], Sections = SessionRig.Inv(7) } }, 80);
                        Assert.AreEqual(ValueMoveStatus.Unknown, o.Status, "miss " + i);
                    }
                    Assert.IsTrue(srv.ValueMoveBreakerOpen, "three misses in a row");
                    Assert.IsNotNull(ValueMoveGuard.Check(srv, sessions[4]), "the guard of a perfectly settled character says the database is slow");
                    var sw = Stopwatch.StartNew();
                    ValueMoveOutcome refused = srv.CommitValueMove(new[] { new SessionManager.Part { Session = sessions[4], Sections = SessionRig.Inv(7) } }, 1_000);
                    sw.Stop();
                    Assert.AreEqual(ValueMoveStatus.NotCommitted, refused.Status);
                    Assert.Less(sw.ElapsedMilliseconds, 100, "refused at once, not after the deadline");
                    Assert.AreEqual("10", rig.Inner.GetCharacter(sessions[4].CharacterId).Section("inv"), "nothing was done for it");
                    // monotonic time passes: the breaker closes
                    rig.Clock.Advance(61_000);
                    Assert.IsFalse(srv.ValueMoveBreakerOpen);
                }
                finally
                {
                    hang.Gate.Set();
                    foreach (LiveCharacter s in sessions)
                        srv.Flush(s, 5_000);
                    srv.Pump();
                }
            }
        }

        [Test]
        public void AnsweredValueMoves_ResetTheMissCount()
        {
            using (var pool = new PooledSessionExecutor(2, 4))
            {
                var hang = new HangingDatabase(rig.Inner);
                var options = new PersistenceOptions { ValueMoveBreakerMisses = 2, ValueMoveBreakerMs = 60_000 };
                var srv = new SessionManager(hang, "srv", rig.Clock, options, null, pool);
                LiveCharacter s0 = srv.Open(rig.Account.Id, rig.NewChar("Q0").Id, RealmIds.City).Session;
                LiveCharacter s1 = srv.Open(rig.Account.Id, rig.NewChar("Q1").Id, RealmIds.City).Session;
                LiveCharacter s2 = srv.Open(rig.Account.Id, rig.NewChar("Q2").Id, RealmIds.City).Session;
                try
                {
                    hang.Hang = true;
                    Assert.AreEqual(ValueMoveStatus.Unknown, srv.CommitValueMove(new[] { new SessionManager.Part { Session = s0, Sections = SessionRig.Inv(7) } }, 80).Status);
                    hang.Gate.Set();                                  // the database answers again
                    hang.Hang = false;
                    srv.Flush(s0, 5_000);
                    srv.Pump();
                    Assert.AreEqual(ValueMoveStatus.Committed, srv.CommitValueMove(new[] { new SessionManager.Part { Session = s1, Sections = SessionRig.Inv(7) } }, 2_000).Status);
                    hang.Gate.Reset();
                    hang.Hang = true;
                    Assert.AreEqual(ValueMoveStatus.Unknown, srv.CommitValueMove(new[] { new SessionManager.Part { Session = s2, Sections = SessionRig.Inv(7) } }, 80).Status);
                    Assert.IsFalse(srv.ValueMoveBreakerOpen, "one miss after an answered move: the count started again");
                }
                finally
                {
                    hang.Gate.Set();
                    srv.Flush(s0, 5_000);
                    srv.Flush(s1, 5_000);
                    srv.Flush(s2, 5_000);
                    srv.Pump();
                }
            }
        }

        // ------------------------------------------------------------------ the pickup resolution
        [Test]
        public void Pickup_NotStored_AfterSomeUnitsWereUsed_TakesThemOutOfTheWorldToo()
        {
            var res = new PickupReservations();
            PickupTicket t = res.TryReserve("w", 5, 1, 5, 0);
            Assert.IsTrue(t.Whole);
            PickupResolution r = res.Resolve(t, ReservationEnd.NotStored, unitsStillHeld: 3);   // 2 of the 5 units were drunk meanwhile
            Assert.IsTrue(r.Applied);
            Assert.AreEqual(2, r.RemoveFromWorld, "the used units must not come back to the ground");
            Assert.AreEqual(3, r.Released);
            Assert.IsFalse(r.DestroyWorldItem);
            Assert.IsFalse(res.Resolve(t, ReservationEnd.NotStored, 3).Applied, "once");
        }

        [Test]
        public void Pickup_NotStored_WhenEverythingWasUsed_DestroysTheWholeWorldItem()
        {
            var res = new PickupReservations();
            PickupTicket t = res.TryReserve("w", 4, 1, 4, 0);
            PickupResolution r = res.Resolve(t, ReservationEnd.NotStored, 0);
            Assert.AreEqual(4, r.RemoveFromWorld);
            Assert.IsTrue(r.DestroyWorldItem);
            Assert.AreEqual(0, r.Released);
        }

        [Test]
        public void Pickup_NotStored_WithEveryUnitStillThere_ReleasesAll_AsBefore()
        {
            var res = new PickupReservations();
            PickupTicket t = res.TryReserve("w", 4, 1, 4, 0);
            PickupResolution r = res.Resolve(t, ReservationEnd.NotStored);
            Assert.AreEqual((0, 4, false), (r.RemoveFromWorld, r.Released, r.DestroyWorldItem));
        }

        [Test]
        public void Pickup_Unknowable_ConsumesOnlyTheTicketsUnits()
        {
            var res = new PickupReservations();
            PickupTicket t = res.TryReserve("w", 10, 1, 3, 0);
            PickupResolution r = res.Resolve(t, ReservationEnd.Unknowable);
            Assert.AreEqual(3, r.RemoveFromWorld, "a sweep must not destroy the 7 units that were never part of the move");
            Assert.IsFalse(r.DestroyWorldItem);
        }

        // ------------------------------------------------------------------ the console scrubber (spot checks next to the verifier's tests)
        [Test]
        public void Scrub_AuthorizationSchemes_AreFollowedToTheToken_WithoutSwallowingTheRest()
        {
            string s = ConsoleLine.Scrub("a (Authorization: Bearer abc.def.ghi) status=401 token=zzz");
            StringAssert.DoesNotContain("abc.def.ghi", s);
            StringAssert.DoesNotContain("zzz", s);
            StringAssert.Contains("status=401", s);
            string basic = ConsoleLine.Scrub("authorization=Basic dXNlcjpwdw== ok");
            StringAssert.DoesNotContain("dXNlcjpwdw", basic);
            StringAssert.Contains("ok", basic);
            Assert.AreEqual("plain text without a secret", ConsoleLine.Scrub("plain text without a secret"));
            Assert.IsTrue(ConsoleLine.IsSecretKey("DB_PWD"));
            Assert.IsTrue(ConsoleLine.IsSecretKey("psw"));
        }
    }
}
#endif
