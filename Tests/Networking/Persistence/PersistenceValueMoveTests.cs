#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// EFFECT-AFTER-ACK (DESIGN2 3.5, finding DS-05): nothing outside the character record is released before the commit that removed the value from its source record is acknowledged.
    /// A tiny world (a ground, a record per character) lets each test check where every item is.
    /// </summary>
    public class ValueMoveTests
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

        private static IList<SessionManager.Part> One(LiveCharacter s, int items) => new[] { new SessionManager.Part { Session = s, Sections = SessionRig.Inv(items) } };

        private static IList<SessionManager.Part> Two(LiveCharacter x, int xi, LiveCharacter y, int yi) =>
            new[] { new SessionManager.Part { Session = x, Sections = SessionRig.Inv(xi) }, new SessionManager.Part { Session = y, Sections = SessionRig.Inv(yi) } };

        // ---------------------------------------------------------------- a committed move
        [Test]
        public void ADrop_SpawnsTheItem_OnlyAfterTheCommitIsStored()
        {
            int ground = 0, reverts = 0;
            int storedWhenReleased = -1;
            ValueMoveResult r = ValueMove.Run(server, One(sa, 7), 3,
                release: () => { storedWhenReleased = rig.Stored(a); ground += 3; },
                revert: () => reverts++);
            Assert.IsTrue(r.IsCommitted, r.Commit.ToString());
            Assert.AreEqual(7, storedWhenReleased, "when the effect was released the removal was already stored");
            Assert.AreEqual(3, ground);
            Assert.AreEqual(0, reverts);
            Assert.AreEqual(7 + ground, 10);
            Assert.IsNull(r.Barrier);
        }

        [Test]
        public void ATradeWithTwoCharacters_IsOneCommit_AndAnnouncesAfterIt()
        {
            string announced = null;
            ValueMoveResult r = ValueMove.Run(server, Two(sa, 7, sb, 13), 3, () => announced = rig.Stored(a) + "/" + rig.Stored(b), () => announced = "reverted");
            Assert.IsTrue(r.IsCommitted);
            Assert.AreEqual("7/13", announced, "the announcement saw both records already stored");
            Assert.AreEqual(2, rig.Inner.GetCharacter(a.Id).Version);
            Assert.AreEqual(2, rig.Inner.GetCharacter(b.Id).Version);
        }

        // ---------------------------------------------------------------- a move that is certainly not stored
        [TestCase(FlakyDatabase.Fault.Before)]
        public void WhenTheDatabaseFailsBeforeExecuting_TheMoveIsReverted_AndNothingIsAnnounced(FlakyDatabase.Fault fault)
        {
            flaky.Decide = op => op == "SaveMany" ? fault : FlakyDatabase.Fault.None;
            int releases = 0, reverts = 0;
            ValueMoveResult r = ValueMove.Run(server, Two(sa, 7, sb, 13), 3, () => releases++, () => reverts++);
            Assert.AreEqual(ValueMoveStatus.NotCommitted, r.Status);
            Assert.AreEqual(0, releases);
            Assert.AreEqual(1, reverts);
            Assert.AreEqual(10, rig.Stored(a));
            Assert.AreEqual(10, rig.Stored(b));
            Assert.IsFalse(sa.HasUnsettledTrade || sb.HasUnsettledTrade, "the move is not waiting to be retried: the caller reverted it, so it must never be stored later");
            Assert.AreEqual(SessionState.Active, sa.State);
            flaky.Decide = null;
            Assert.IsTrue(server.Save(sa, SessionRig.Inv(10)).IsOk, "and the characters go on");
            Assert.AreEqual(0, server.Stats.GroupsFailed);
            server.Pump();
            Assert.AreEqual(10, rig.Stored(a));
        }

        private sealed class StatusMoveDatabase : DelegatingDatabase
        {
            public DbStatus? Force;
            public int Index = -1;

            public StatusMoveDatabase(ICharacterDatabase inner) : base(inner) { }

            public override DbResult<List<long>> SaveMany(IReadOnlyList<SaveItem> items, long nowMs, long ttlMs)
            {
                if (Force.HasValue)
                    return DbResult<List<long>>.Fail(Force.Value, "forced", Index);
                return base.SaveMany(items, nowMs, ttlMs);
            }
        }

        [TestCase(DbStatus.Throttled)]
        [TestCase(DbStatus.Denied)]
        [TestCase(DbStatus.TooLarge)]
        [TestCase(DbStatus.PolicyViolation)]
        public void ARefusalThatSaysNothingAboutTheCharacters_RevertsTheMove_AndLosesNobody(DbStatus status)
        {
            var forced = new StatusMoveDatabase(rig.Inner) { Force = status };
            var x = new SessionManager(forced, "srv-2", rig.Clock, rig.Options);
            LiveCharacter s1 = x.Open(rig.Account.Id, rig.NewChar("Cleo").Id, RealmIds.City).Session;
            LiveCharacter s2 = x.Open(rig.Account.Id, rig.NewChar("Dara").Id, RealmIds.City).Session;
            int releases = 0, reverts = 0;
            ValueMoveResult r = ValueMove.Run(x, Two(s1, 7, s2, 13), 3, () => releases++, () => reverts++);
            Assert.AreEqual(ValueMoveStatus.NotCommitted, r.Status);
            Assert.AreEqual(status, r.Commit.Db);
            Assert.AreEqual(0, releases);
            Assert.AreEqual(1, reverts);
            Assert.AreEqual(SessionState.Active, s1.State);
            Assert.AreEqual(SessionState.Active, s2.State);
        }

        [Test]
        public void AnOversizedSection_IsRefusedByTheDatabase_AndTheMoveIsReverted()
        {
            var big = new[] { new SessionManager.Part { Session = sa, Sections = new Dictionary<string, string> { { "inv", new string('x', SectionPolicy.DefaultMaxSectionBytes + 10) } } } };
            int releases = 0, reverts = 0;
            ValueMoveResult r = ValueMove.Run(server, big, 1, () => releases++, () => reverts++);
            Assert.AreEqual(ValueMoveStatus.NotCommitted, r.Status);
            Assert.AreEqual(DbStatus.TooLarge, r.Commit.Db);
            Assert.AreEqual((0, 1), (releases, reverts));
            Assert.AreEqual(10, rig.Stored(a), "no partial write");
            Assert.AreEqual(SessionState.Active, sa.State);
        }

        [Test]
        public void AMoveWhoseCharacterWasTakenElsewhere_IsRefused_AndTheCharactersAreLost_SoTheyReload()
        {
            rig.Clock.Advance(rig.Options.LeaseTtlMs + 1);
            var other = new SessionManager(rig.Inner, "srv-2", rig.Clock, rig.Options);
            Assert.IsTrue(other.Open(rig.Account.Id, b.Id, RealmIds.City).IsOk);
            int releases = 0, reverts = 0;
            ValueMoveResult r = ValueMove.Run(server, Two(sa, 7, sb, 13), 3, () => releases++, () => reverts++);
            Assert.AreEqual(ValueMoveStatus.NotCommitted, r.Status);
            Assert.AreEqual((0, 1), (releases, reverts));
            Assert.AreEqual(SessionState.Lost, sb.State);
            Assert.AreEqual(SessionState.Lost, sa.State, "aria's half of a move that never happened must not survive either");
            Assert.AreEqual(10, rig.Stored(a));
            Assert.AreEqual(10, rig.Stored(b));
        }

        [Test]
        public void AVersionConflict_IsRefused_NotRetriedForEver()
        {
            Assert.IsTrue(rig.Inner.Save(sa.Token, sa.Version, SaveSet.Of("intruder", SessionRig.Inv(4)), rig.Clock.NowMs, 45_000).IsOk);   // two writers
            int releases = 0, reverts = 0;
            ValueMoveResult r = ValueMove.Run(server, One(sa, 7), 3, () => releases++, () => reverts++);
            Assert.AreEqual(ValueMoveStatus.NotCommitted, r.Status);
            Assert.AreEqual((0, 1), (releases, reverts));
            Assert.AreEqual(4, rig.Stored(a), "the intruder's value stands, the move wrote nothing");
        }

        // ---------------------------------------------------------------- a move whose answer is missing
        [Test]
        public void AnUnansweredMove_ThatWasStored_StaysInEscrow_ThenReleasesExactlyOnce()
        {
            flaky.Decide = op => op == "SaveMany" ? FlakyDatabase.Fault.After : FlakyDatabase.Fault.None;
            int releases = 0, reverts = 0;
            ValueMoveResult r = ValueMove.Run(server, Two(sa, 7, sb, 13), 3, () => releases++, () => reverts++);
            flaky.Decide = null;
            Assert.AreEqual(ValueMoveStatus.Unknown, r.Status);
            Assert.IsNotNull(r.Barrier);
            Assert.IsTrue(r.Barrier.IsWaiting);
            Assert.AreEqual(3, r.Barrier.Escrowed);
            Assert.AreEqual((0, 0), (releases, reverts), "neither: the value is in escrow");
            Assert.AreEqual(7, rig.Stored(a), "it WAS stored, the caller just does not know");
            Assert.AreEqual(ValueMoveGuard.Saving, ValueMoveGuard.Check(server, sa), "no further value move of these characters meanwhile");
            Assert.AreEqual(ValueMoveGuard.Saving, ValueMoveGuard.Check(server, sb));
            server.Pump();
            Assert.AreEqual((1, 0), (releases, reverts), "found stored: the effect is released");
            Assert.IsTrue(r.Barrier.WasReleased);
            server.Pump();
            server.Pump();
            Assert.AreEqual((1, 0), (releases, reverts), "once");
            Assert.IsNull(ValueMoveGuard.Check(server, sa, sb));
            Assert.AreEqual(2, rig.Inner.GetCharacter(a.Id).Version, "the move was written once");
        }

        [Test]
        public void AnUnansweredMove_ThatWasNotStored_IsRevertedExactlyOnce_AndNeverSentAgain()
        {
            var lost = new LostMoveDatabase(rig.Inner);
            var x = new SessionManager(lost, "srv-2", rig.Clock, rig.Options);
            CharacterRecord c = rig.NewChar("Cleo"), d = rig.NewChar("Dara");
            LiveCharacter sc = x.Open(rig.Account.Id, c.Id, RealmIds.City).Session, sd = x.Open(rig.Account.Id, d.Id, RealmIds.City).Session;
            lost.Armed = true;
            int releases = 0, reverts = 0;
            ValueMoveResult r = ValueMove.Run(x, Two(sc, 7, sd, 13), 3, () => releases++, () => reverts++);
            Assert.AreEqual(ValueMoveStatus.Unknown, r.Status);
            Assert.AreEqual((0, 0), (releases, reverts));
            x.Pump();
            Assert.AreEqual((0, 1), (releases, reverts), "found NOT stored: the caller reverts");
            Assert.IsTrue(r.Barrier.WasReverted);
            Assert.AreEqual(1, lost.Executed + lost.Lost, "the commit was sent once");
            Assert.AreEqual(0, lost.Executed, "and never executed");
            for (int i = 0; i < 5; i++)
            {
                rig.Clock.Advance(3_000);
                x.Pump();
            }
            Assert.AreEqual(0, lost.Executed, "a reverted move is never sent again: it would store what the caller undid");
            Assert.AreEqual(1, lost.Fences, "it was made final once: ONE fence for both characters, never repeated");
            Assert.AreEqual(10, rig.Stored(c));
            Assert.AreEqual(10, rig.Stored(d));
            Assert.AreEqual(SessionState.Active, sc.State);
            Assert.IsTrue(x.Save(sc, SessionRig.Inv(10)).IsOk);
        }

        private sealed class LostMoveDatabase : DelegatingDatabase
        {
            public bool Armed;
            /// <summary>The commits of the MOVE: lost, and executed (a move that was found not stored must never be executed after that).</summary>
            public int Lost, Executed;
            /// <summary>The FENCE writes (no sections, at the base version) that make "not stored" final: one commit for the whole move, not a resend of it.</summary>
            public int Fences;

            public LostMoveDatabase(ICharacterDatabase inner) : base(inner) { }

            public override DbResult<List<long>> SaveMany(IReadOnlyList<SaveItem> items, long nowMs, long ttlMs)
            {
                bool fence = items.All(i => i.Set == null || i.Set.Sections.Count == 0);
                if (fence)
                {
                    Fences++;
                    return base.SaveMany(items, nowMs, ttlMs);
                }
                if (Armed)
                {
                    Armed = false;
                    Lost++;
                    throw new DbUnavailableException("the request was lost", null, true);   // unknown, and it never executed
                }
                Executed++;
                return base.SaveMany(items, nowMs, ttlMs);
            }
        }

        [Test]
        public void AnUnknownMove_WhileTheDatabaseIsDown_KeepsWaiting_AndSettlesWhenItIsBack()
        {
            flaky.Decide = op => op == "SaveMany" ? FlakyDatabase.Fault.After : FlakyDatabase.Fault.None;
            int releases = 0, reverts = 0;
            ValueMoveResult r = ValueMove.Run(server, Two(sa, 7, sb, 13), 3, () => releases++, () => reverts++);
            flaky.Decide = null;
            flaky.Down = true;
            for (int i = 0; i < 4; i++)
            {
                rig.Clock.Advance(rig.Options.BackoffMaxMs);
                server.Pump();
            }
            Assert.AreEqual((0, 0), (releases, reverts), "the database cannot be asked: the value stays in escrow");
            Assert.IsNotNull(ValueMoveGuard.Check(server, sa));
            Assert.IsTrue(sa.HasUnsettledTrade);
            flaky.Down = false;
            rig.Clock.Advance(rig.Options.BackoffMaxMs);
            server.Pump();
            Assert.AreEqual((1, 0), (releases, reverts));
        }

        [Test]
        public void WhenSettled_CallsAtOnce_ForAMoveThatWasDecidedAlready()
        {
            flaky.Decide = op => op == "SaveMany" ? FlakyDatabase.Fault.After : FlakyDatabase.Fault.None;
            ValueMoveOutcome o = server.CommitValueMove(Two(sa, 7, sb, 13));
            flaky.Decide = null;
            Assert.AreEqual(ValueMoveStatus.Unknown, o.Status);
            var events = new List<(string, ValueMoveEnd)>();
            server.ValueMoveSettled += (id, end) => events.Add((id, end));
            server.Pump();
            CollectionAssert.AreEqual(new[] { (o.MoveId, ValueMoveEnd.Stored) }, events);
            ValueMoveEnd? late = null;
            server.WhenSettled(o.MoveId, end => late = end);
            Assert.AreEqual(ValueMoveEnd.Stored, late, "a continuation registered after the decision runs at once");
            server.WhenSettled("never-heard-of", end => Assert.Fail("an unknown id must wait, not run"));
        }

        [Test]
        public void AMoveThatWasStored_ButWhoseCharacterWasTakenSince_IsStillReleased()
        {
            flaky.Decide = op => op == "SaveMany" ? FlakyDatabase.Fault.After : FlakyDatabase.Fault.None;
            int releases = 0, reverts = 0, unknowables = 0;
            ValueMoveResult r = ValueMove.Run(server, Two(sa, 7, sb, 13), 3, () => releases++, () => reverts++, 0, () => unknowables++);
            flaky.Decide = null;
            Assert.AreEqual(ValueMoveStatus.Unknown, r.Status);
            rig.Clock.Advance(rig.Options.LeaseTtlMs + 1);                                  // this server stalled: the characters can be taken
            var other = new SessionManager(rig.Inner, "srv-2", rig.Clock, rig.Options);
            Assert.IsTrue(other.Open(rig.Account.Id, a.Id, RealmIds.City).IsOk);
            Assert.IsTrue(other.Open(rig.Account.Id, b.Id, RealmIds.City).IsOk);           // opening does not write: the move's nonce is still the last write
            server.Pump();
            Assert.AreEqual((1, 0, 0), (releases, reverts, unknowables), "the nonce proves it is stored: the effect is released although the characters are lost");
            Assert.AreEqual(SessionState.Lost, sa.State);
            Assert.AreEqual(SessionState.Lost, sb.State);
        }

        [Test]
        public void AMoveWhoseOutcomeCanNeverBeKnown_TakesTheSafeDirection_NeitherReleasedNorReverted()
        {
            flaky.Decide = op => op == "SaveMany" ? FlakyDatabase.Fault.After : FlakyDatabase.Fault.None;
            int releases = 0, reverts = 0, unknowables = 0;
            ValueMoveResult r = ValueMove.Run(server, One(sa, 7), 3, () => releases++, () => reverts++, 0, () => unknowables++);
            flaky.Decide = null;
            Assert.AreEqual(ValueMoveStatus.Unknown, r.Status);
            rig.Clock.Advance(rig.Options.LeaseTtlMs + 1);
            var other = new SessionManager(rig.Inner, "srv-2", rig.Clock, rig.Options);
            LiveCharacter taken = other.Open(rig.Account.Id, a.Id, RealmIds.City).Session;
            Assert.IsTrue(other.Save(taken, SessionRig.Inv(5)).IsOk, "the new holder writes: the move's nonce is gone, and whether it was ever stored cannot be told");
            server.Pump();
            Assert.AreEqual((0, 0, 1), (releases, reverts, unknowables), "a drop must not spawn and a pickup must not give the item back: the caller's own 'unknowable' action decides");
            Assert.IsTrue(r.Barrier.WasUnknowable);
            Assert.AreEqual(SessionState.Lost, sa.State);
        }

        [Test]
        public void AMoveThatWasNotStored_ButWhoseCharacterWasTakenSince_IsReverted()
        {
            var lost = new LostMoveDatabase(rig.Inner) { Armed = true };
            var x = new SessionManager(lost, "srv-2", rig.Clock, rig.Options);
            CharacterRecord c = rig.NewChar("Cleo");
            LiveCharacter sc = x.Open(rig.Account.Id, c.Id, RealmIds.City).Session;
            int releases = 0, reverts = 0, unknowables = 0;
            ValueMoveResult r = ValueMove.Run(x, One(sc, 7), 3, () => releases++, () => reverts++, 0, () => unknowables++);
            Assert.AreEqual(ValueMoveStatus.Unknown, r.Status);
            rig.Clock.Advance(rig.Options.LeaseTtlMs + 1);
            var other = new SessionManager(rig.Inner, "srv-3", rig.Clock, rig.Options);
            Assert.IsTrue(other.Open(rig.Account.Id, c.Id, RealmIds.City).IsOk);   // takes the character: nobody wrote it, so its version is still the one the move was sent from
            x.Pump();
            Assert.AreEqual((0, 1, 0), (releases, reverts, unknowables), "the version never moved: the move was certainly not stored");
            Assert.AreEqual(10, rig.Stored(c));
        }

        [Test]
        public void ASettledEventThatThrows_DoesNotStopTheBarrier()
        {
            flaky.Decide = op => op == "SaveMany" ? FlakyDatabase.Fault.After : FlakyDatabase.Fault.None;
            int releases = 0;
            ValueMoveResult r = ValueMove.Run(server, One(sa, 7), 3, () => releases++, () => { });
            flaky.Decide = null;
            server.ValueMoveSettled += (id, stored) => throw new InvalidOperationException("a bad handler");
            server.Pump();
            Assert.AreEqual(1, releases);
            Assert.AreEqual(1, server.Stats.EventFaults);
        }

        // ---------------------------------------------------------------- a drop and a pickup, as the game does them
        [Test]
        public void APickup_ReservesTheWorldItem_CommitsTheInventory_ThenDestroys()
        {
            // the ground holds 3 items; the character holds 7: 10 in the world
            int ground = 3;
            int groundReserved = ground; ground = 0;                 // 1. reserve the world item
            ValueMoveResult r = ValueMove.Run(server, One(sa, 7 + groundReserved), groundReserved,
                release: () => { /* 3. destroy it: it is in the inventory now */ },
                revert: () => ground += groundReserved);             // the reservation is given back
            Assert.IsTrue(r.IsCommitted);
            Assert.AreEqual(0, ground);
            Assert.AreEqual(10, rig.Stored(a));
        }

        private static long WorldTotal(SessionRig rig, CharacterRecord c, int ground) => rig.Stored(c) + ground;

        /// <summary>A pickup whose commit is slow (the answer comes after the deadline) on a pool. Returns the world's item count right after the commit landed (10 is right).</summary>
        private static long PickupWithASlowCommit(SessionMutations mutations)
        {
            using (var local = new SessionRig())
            using (var pool = new PooledSessionExecutor(2, 2))
            {
                var gate = new ManualResetEventSlim(false);
                var spy = new SpyDatabase(local.Inner);
                spy.Before = op => { if (op == "SaveMany") gate.Wait(10_000); };
                var x = new SessionManager(spy, "srv", local.Clock, local.Options, null, pool) { Mutations = mutations };
                CharacterRecord c = local.NewChar("Cleo", 7);
                LiveCharacter s = x.Open(local.Account.Id, c.Id, RealmIds.City).Session;
                int ground = 3;
                int reserved = ground; ground = 0;                                      // reserve the world item
                ValueMoveResult r = ValueMove.Run(x, One(s, 10), reserved, () => { }, () => ground += reserved, 100);   // inventory add, hard deadline 100 ms
                gate.Set();                                                             // the answer was just late: the commit lands
                SpinWait.SpinUntil(() => local.Stored(c) == 10, 10_000);
                SpinWait.SpinUntil(() => { x.Pump(); return x.Flush(s, 10_000).IsOk; }, 10_000);
                return WorldTotal(local, c, ground);
            }
        }

        [Test]
        public void ATimedOutPickup_StaysInEscrow_SoTheItemExistsOnce()
        {
            Assert.AreEqual(10, PickupWithASlowCommit(SessionMutations.None));
        }

        [Test]
        public void Mutant_ATimeoutReportedAsNotCommitted_IsCaught_ItDuplicatesThePickedUpItem()
        {
            Assert.AreEqual(13, PickupWithASlowCommit(SessionMutations.TimeoutIsNotCommitted),
                "the mutant tells the caller 'not committed', which puts the item back on the ground while the late commit also put it in the inventory: three items exist twice (the test above expects 10)");
        }

        // ---------------------------------------------------------------- the hard deadline on a pool
        [Test]
        public void WithAPool_TheCommitReturnsAtTheDeadline_Unknown_ThenSettlesWhenTheAnswerArrives()
        {
            using (var pool = new PooledSessionExecutor(2, 2))
            {
                var gate = new ManualResetEventSlim(false);
                var spy = new SpyDatabase(rig.Inner);
                spy.Before = op => { if (op == "SaveMany") gate.Wait(10_000); };
                var x = new SessionManager(spy, "srv-2", rig.Clock, rig.Options, null, pool);
                LiveCharacter s1 = x.Open(rig.Account.Id, rig.NewChar("Cleo").Id, RealmIds.City).Session;
                LiveCharacter s2 = x.Open(rig.Account.Id, rig.NewChar("Dara").Id, RealmIds.City).Session;
                int releases = 0, reverts = 0;
                var clock = System.Diagnostics.Stopwatch.StartNew();
                ValueMoveResult r = ValueMove.Run(x, Two(s1, 7, s2, 13), 3, () => releases++, () => reverts++, 150);
                long took = clock.ElapsedMilliseconds;
                Assert.AreEqual(ValueMoveStatus.Unknown, r.Status);
                Assert.GreaterOrEqual(took, 140, "it waited for the deadline");
                Assert.Less(took, 5_000, "and not longer (a hard deadline, not the database's timeout)");
                Assert.AreEqual((0, 0), (releases, reverts));
                gate.Set();
                SpinWait.SpinUntil(() => spy.Count("SaveMany") == 1 && s1.Version == 2, 10_000);
                Assert.IsTrue(SpinWait.SpinUntil(() => { x.Pump(); return releases == 1; }, 10_000), "the late answer released the effect");
                Assert.AreEqual(0, reverts);
                Assert.AreEqual(7, rig.Stored(rig.Inner.GetCharacter(s1.CharacterId)));
            }
        }

        [Test]
        public void WithAPool_AFailureAfterTheDeadline_RevertsExactlyOnce()
        {
            using (var pool = new PooledSessionExecutor(2, 2))
            {
                var gate = new ManualResetEventSlim(false);
                var flaky2 = new FlakyDatabase(rig.Inner);
                flaky2.Decide = op => op == "SaveMany" ? FlakyDatabase.Fault.Before : FlakyDatabase.Fault.None;
                var spy = new SpyDatabase(flaky2);
                spy.Before = op => { if (op == "SaveMany") gate.Wait(10_000); };
                var x = new SessionManager(spy, "srv-2", rig.Clock, rig.Options, null, pool);
                LiveCharacter s1 = x.Open(rig.Account.Id, rig.NewChar("Cleo").Id, RealmIds.City).Session;
                int releases = 0, reverts = 0;
                ValueMoveResult r = ValueMove.Run(x, One(s1, 7), 3, () => releases++, () => reverts++, 100);
                Assert.AreEqual(ValueMoveStatus.Unknown, r.Status, "the answer is late, so for the caller it is unknown");
                gate.Set();
                Assert.IsTrue(SpinWait.SpinUntil(() => { x.Pump(); return reverts == 1; }, 10_000), "the failure that came later reverted it");
                Assert.AreEqual(0, releases);
                Thread.Sleep(30);
                x.Pump();
                Assert.AreEqual(1, reverts);
                Assert.AreEqual(SessionState.Active, s1.State);
            }
        }

        [Test]
        public void ACommitThatDidNotEvenStartByTheDeadline_IsCancelled_NotUnknown()
        {
            using (var pool = new PooledSessionExecutor(2, 1))
            {
                // the single blocking thread is busy with another long job: the move cannot start in time and is cancelled
                var gate = new ManualResetEventSlim(false);
                pool.ScheduleBlocking(() => gate.Wait(10_000));
                var spy = new SpyDatabase(rig.Inner);
                var x = new SessionManager(spy, "srv-2", rig.Clock, rig.Options, null, pool);
                LiveCharacter s1 = x.Open(rig.Account.Id, rig.NewChar("Cleo").Id, RealmIds.City).Session;
                ValueMoveOutcome o = x.CommitValueMove(One(s1, 7), 100);
                Assert.AreEqual(ValueMoveStatus.NotCommitted, o.Status, "known not to have run");
                gate.Set();
                Thread.Sleep(50);
                Assert.AreEqual(0, spy.Count("SaveMany"), "and it never runs afterwards");
            }
        }

        // ---------------------------------------------------------------- the barrier and the guard
        [Test]
        public void ACommitBarrier_RunsExactlyOneAction_ExactlyOnce_WhateverTheOrder()
        {
            int releases = 0, reverts = 0;
            var barrier = new CommitBarrier("m1", 5, () => releases++, () => reverts++);
            Assert.IsTrue(barrier.IsWaiting);
            Assert.IsTrue(barrier.Decide(true));
            Assert.IsFalse(barrier.Decide(true));
            Assert.IsFalse(barrier.Decide(false), "a contradicting answer is never acted on");
            Assert.AreEqual((1, 0), (releases, reverts));
            Assert.AreEqual(1, barrier.Contradictions);
            Assert.IsTrue(barrier.WasReleased);
            Assert.Throws<ArgumentNullException>(() => new CommitBarrier("x", 1, null, () => { }));
        }

        [Test]
        public void ACommitBarrier_DecidedFromManyThreads_StillRunsOneAction()
        {
            for (int round = 0; round < 200; round++)
            {
                int releases = 0, reverts = 0;
                var barrier = new CommitBarrier("m", 1, () => Interlocked.Increment(ref releases), () => Interlocked.Increment(ref reverts));
                var go = new ManualResetEventSlim(false);
                var threads = Enumerable.Range(0, 6).Select(i => new Thread(() => { go.Wait(); barrier.Decide(i % 2 == 0); })).ToList();
                threads.ForEach(t => t.Start());
                go.Set();
                threads.ForEach(t => t.Join());
                Assert.AreEqual(1, releases + reverts, "round " + round);
            }
        }

        [Test]
        public void TheGuard_RefusesAnythingThatIsNotAHealthyActiveSession()
        {
            Assert.IsNull(ValueMoveGuard.Check(server, sa), "a healthy session may move value");
            Assert.IsNotNull(ValueMoveGuard.Check(null, sa));
            Assert.IsNotNull(ValueMoveGuard.Check(server, (LiveCharacter)null));
            // doubtful authority
            var wall = new ManualClock();
            var mono = new ManualMonotonicClock();
            var y = new SessionManager(rig.Inner, "srv-3", wall, rig.Options, mono);
            LiveCharacter sc = y.Open(rig.Account.Id, rig.NewChar("Cleo").Id, RealmIds.City).Session;
            mono.Advance(rig.Options.EffectiveFreezeThresholdMs + 1);
            StringAssert.Contains("Reconnecting", ValueMoveGuard.Check(y, sc));
            // a write whose answer is unknown
            flaky.Decide = op => op == "Save" ? FlakyDatabase.Fault.After : FlakyDatabase.Fault.None;
            server.Save(sb, SessionRig.Inv(11));
            flaky.Decide = null;
            Assert.AreEqual(ValueMoveGuard.Saving, ValueMoveGuard.Check(server, sb), "a pending nonce");
            Assert.IsNull(ValueMoveGuard.Check(server, sa));
            // closing and lost
            server.Close(sa, null);
            Assert.IsNotNull(ValueMoveGuard.Check(server, sa));
            rig.Inner.RegisterHost("srv", rig.Clock.NowMs);
            server.Save(sb, SessionRig.Inv(12));
            StringAssert.Contains("no longer", ValueMoveGuard.Check(server, sb));
            Assert.AreEqual(ValueMoveGuard.Saving, ValueMoveGuard.Saving);
        }

        [Test]
        public void TheGuard_ReportsTheFirstRefusalAmongSeveralCharacters()
        {
            Assert.IsNull(ValueMoveGuard.Check(server, sa, sb));
            server.Close(sb, null);
            Assert.IsNotNull(ValueMoveGuard.Check(server, sa, sb));
        }

        [Test]
        public void ACommitOfNobody_OrOfTheSameCharacterTwice_IsRefused()
        {
            Assert.AreEqual(ValueMoveStatus.NotCommitted, server.CommitValueMove(null).Status);
            Assert.AreEqual(ValueMoveStatus.NotCommitted, server.CommitValueMove(new SessionManager.Part[0]).Status);
            Assert.AreEqual(ValueMoveStatus.NotCommitted, server.CommitValueMove(Two(sa, 1, sa, 2)).Status);
            Assert.Throws<ArgumentNullException>(() => ValueMove.Run(null, One(sa, 1), 1, () => { }, () => { }));
            Assert.Throws<ArgumentNullException>(() => ValueMove.Run(server, One(sa, 1), 1, null, () => { }));
            Assert.AreEqual(10, rig.Stored(a));
        }

        [Test]
        public void AMoveOnAParkedOrLostCharacter_IsNotCommitted()
        {
            var y = new SessionManager(rig.Inner, "dungeon-1", rig.Clock, rig.Options);
            server.BeginTransfer(sa, RealmIds.Dungeon("1"), SessionRig.Inv(10), "dungeon-1");
            server.Close(sa, null);
            ValueMoveOutcome o = server.CommitValueMove(One(sa, 5));
            Assert.AreEqual(ValueMoveStatus.NotCommitted, o.Status);
            Assert.AreEqual(DbStatus.Frozen, o.Db);
            Assert.AreEqual(10, rig.Stored(a), "from the Begin commit to despawn the source is inert");
        }

        // ---------------------------------------------------------------- the books
        [Test]
        public void TheConservationLedger_AddsUpRecordsSinksAndEscrow()
        {
            var ledger = new ConservationLedger();
            ledger.AddToSink("ground", 3);
            ledger.AddToSink("vendor", 2);
            ledger.HoldInEscrow("m1", 4);
            ledger.HoldInEscrow("m1", 1);
            Assert.AreEqual(5, ledger.TotalInSinks);
            Assert.AreEqual(5, ledger.TotalInEscrow);
            Assert.AreEqual(1, ledger.EscrowCount);
            Assert.AreEqual(5, ledger.TakeFromEscrow("m1"));
            Assert.AreEqual(0, ledger.TakeFromEscrow("m1"));
            Assert.Throws<InvalidOperationException>(() => ledger.AddToSink("ground", -4));
            Assert.AreEqual(3, ledger.Sink("ground"), "a refused withdrawal changed nothing");
        }
    }
}
#endif
