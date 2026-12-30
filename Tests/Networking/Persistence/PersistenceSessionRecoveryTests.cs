#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// What the session layer does when an answer is lost (the call may or may not have happened) and the premises of a confirmation, each as the adversarial case that found it: a replayed grant proves nothing about the
    /// lease, an unanswered abort or logout may have happened, a capture taken before a value move must not be written while the move is in escrow.
    /// </summary>
    public class SessionRecoveryTests
    {
        private SessionRig rig;
        private FlakyDatabase flaky;
        private SessionManager server;
        private CharacterRecord ch;

        [SetUp]
        public void SetUp()
        {
            rig = new SessionRig();
            flaky = new FlakyDatabase(rig.Inner);
            server = new SessionManager(flaky, "srv-1", rig.Clock, rig.Options);
            ch = rig.NewChar("Hero");
        }

        [TearDown]
        public void TearDown() => rig.Dispose();

        private LiveCharacter Open(SessionManager on = null) => (on ?? server).Open(rig.Account.Id, ch.Id, RealmIds.City).Session;

        // ---------------------------------------------------------------- a replayed grant proves nothing
        [Test]
        public void ARepeatedAccept_IsAReplay_AndTheLeaseItReturnsIsNotTrusted_UntilARenewalProvesIt()
        {
            var source = new SessionManager(rig.Inner, "city-1", rig.Clock, rig.Options);
            var destFlaky = new FlakyDatabase(rig.Inner);
            var spy = new SpyDatabase(destFlaky);
            var dest = new SessionManager(spy, "dungeon-1", rig.Clock, rig.Options);
            LiveCharacter s = source.Open(rig.Account.Id, ch.Id, RealmIds.City).Session;
            TransferOutcome begin = source.BeginTransfer(s, RealmIds.Dungeon("7"), SessionRig.Inv(9), "dungeon-1");
            destFlaky.Decide = op => op == "AcceptTransfer" ? FlakyDatabase.Fault.After : FlakyDatabase.Fault.None;
            Assert.AreEqual(DbStatus.Unavailable, dest.Accept(rig.Account.Id, ch.Id, begin.Ticket.TransferId, RealmIds.Dungeon("7")).Status, "the accept happened, the answer was lost");
            destFlaky.Decide = null;
            rig.Clock.Advance(rig.Options.LeaseTtlMs * 9 / 10);   // the lease granted by the accept is almost over
            int renewals = spy.Count("RenewLease");
            OpenResult again = dest.Accept(rig.Account.Id, ch.Id, begin.Ticket.TransferId, RealmIds.Dungeon("7"));
            Assert.IsTrue(again.IsOk, again.Message);
            Assert.AreEqual(renewals + 1, spy.Count("RenewLease"), "the replayed grant is proven by a renewal sent right after it");
            Assert.IsFalse(dest.IsAuthorityDoubtful(again.Session));
            CharacterRecord row = rig.Inner.GetCharacter(ch.Id);
            Assert.Greater(row.Lease.ExpiresMs, rig.Clock.NowMs + rig.Options.LeaseTtlMs / 2, "so the lease really was extended: the node's belief is true");
        }

        [Test]
        public void AnAcceptWhoseProofCannotBeMade_LeavesTheSessionDoubtful_UntilARenewalWorks()
        {
            var source = new SessionManager(rig.Inner, "city-1", rig.Clock, rig.Options);
            var destFlaky = new FlakyDatabase(rig.Inner);
            var dest = new SessionManager(destFlaky, "dungeon-1", rig.Clock, rig.Options);
            LiveCharacter s = source.Open(rig.Account.Id, ch.Id, RealmIds.City).Session;
            TransferOutcome begin = source.BeginTransfer(s, RealmIds.Dungeon("7"), SessionRig.Inv(9), "dungeon-1");
            destFlaky.Decide = op => op == "RenewLease" ? FlakyDatabase.Fault.Before : FlakyDatabase.Fault.None;
            OpenResult r = dest.Accept(rig.Account.Id, ch.Id, begin.Ticket.TransferId, RealmIds.Dungeon("7"));
            Assert.IsTrue(r.IsOk, "the character is taken");
            Assert.IsTrue(dest.IsAuthorityDoubtful(r.Session), "but its authority is not proven yet: the player must not run");
            destFlaky.Decide = null;
            rig.Clock.Advance(rig.Options.RetryIntervalMs + 1);
            dest.Pump();
            Assert.IsFalse(dest.IsAuthorityDoubtful(r.Session), "the next pump renews it");
        }

        // ---------------------------------------------------------------- an unanswered abort
        [Test]
        public void AnAbortWhoseAnswerWasLost_IsFoundDone_NotRefusedAsFenced()
        {
            LiveCharacter s = Open();
            TransferOutcome begin = server.BeginTransfer(s, RealmIds.Dungeon("7"), SessionRig.Inv(9), "dungeon-1");
            long epoch = s.Token.Epoch;
            flaky.Decide = op => op == "AbortTransfer" ? FlakyDatabase.Fault.After : FlakyDatabase.Fault.None;
            Assert.AreEqual(DbStatus.Unavailable, server.AbortTransfer(s).Status);
            Assert.AreEqual(SessionState.InTransit, s.State, "the session does not know");
            flaky.Decide = null;
            int aborts = flaky.Calls;
            TransferOutcome second = server.AbortTransfer(s);
            Assert.IsTrue(second.IsOk, second.Status + " " + second.Message);
            Assert.AreEqual(SessionState.Active, s.State);
            Assert.AreEqual(epoch + 1, s.Token.Epoch, "the epoch the abort made is adopted");
            Assert.IsTrue(server.Save(s, SessionRig.Inv(8)).IsOk);
            Assert.AreEqual(8, rig.Stored(ch));
        }

        [Test]
        public void AnAbortThatNeverHappened_IsSentAgain()
        {
            LiveCharacter s = Open();
            server.BeginTransfer(s, RealmIds.Dungeon("7"), SessionRig.Inv(9), "dungeon-1");
            flaky.Decide = op => op == "AbortTransfer" ? FlakyDatabase.Fault.After : FlakyDatabase.Fault.None;
            flaky.Decide = op => op == "AbortTransfer" ? FlakyDatabase.Fault.Before : FlakyDatabase.Fault.None;
            Assert.AreEqual(DbStatus.Unavailable, server.AbortTransfer(s).Status);
            flaky.Decide = null;
            Assert.IsTrue(server.AbortTransfer(s).IsOk);
            Assert.AreEqual(SessionState.Active, s.State);
        }

        // ---------------------------------------------------------------- an unanswered logout
        [Test]
        public void ALogoutWhoseReleaseWasStoredButNotAnswered_EndsAsClosed_NotAsLost()
        {
            LiveCharacter s = Open();
            var lost = new List<LiveCharacter>();
            server.SessionLost += lost.Add;
            flaky.Decide = op => op == "Release" ? FlakyDatabase.Fault.After : FlakyDatabase.Fault.None;
            Assert.AreEqual(DbStatus.Unavailable, server.Close(s, SessionRig.Inv(5)).Status);
            Assert.AreEqual(5, rig.Stored(ch), "it was stored and the lease released");
            flaky.Decide = null;
            rig.Clock.Advance(rig.Options.RetryIntervalMs + 1);
            server.Pump();
            Assert.AreEqual(SessionState.Closed, s.State, "found stored: the logout is done");
            Assert.AreEqual(0, lost.Count, "a normal logout is not reported as a lost session");
            Assert.IsNull(server.Find(ch.Id));
            Assert.AreEqual(5, rig.Stored(ch));
        }

        [Test]
        public void ALogoutWhoseReleaseWasStored_ThenTheCharacterWasPlayedElsewhere_IsLost_NotClosed()
        {
            LiveCharacter s = Open();
            flaky.Decide = op => op == "Release" ? FlakyDatabase.Fault.After : FlakyDatabase.Fault.None;
            Assert.AreEqual(DbStatus.Unavailable, server.Close(s, SessionRig.Inv(5)).Status);
            flaky.Decide = null;
            var other = new SessionManager(rig.Inner, "srv-2", rig.Clock, rig.Options);
            LiveCharacter taken = other.Open(rig.Account.Id, ch.Id, RealmIds.City).Session;
            Assert.IsTrue(other.Save(taken, SessionRig.Inv(6)).IsOk);
            rig.Clock.Advance(rig.Options.RetryIntervalMs + 1);
            server.Pump();
            Assert.AreEqual(SessionState.Lost, s.State, "somebody else holds and has written the character: not this logout's to claim");
            Assert.AreEqual(6, rig.Stored(ch));
        }

        // ---------------------------------------------------------------- an unanswered hand-off freezes the player
        [Test]
        public void WhileAHandOffIsUnanswered_TheAuthorityIsDoubtful_AndTheGameFreezesThePlayer()
        {
            LiveCharacter s = Open();
            flaky.Decide = op => op == "BeginTransfer" ? FlakyDatabase.Fault.After : FlakyDatabase.Fault.None;
            Assert.AreEqual(DbStatus.Unavailable, server.BeginTransfer(s, RealmIds.Dungeon("7"), SessionRig.Inv(9), "dungeon-1").Status);
            flaky.Decide = null;
            Assert.AreEqual(SessionState.Active, s.State);
            Assert.IsTrue(server.IsAuthorityDoubtful(s), "the character may already be frozen at the database and the ticket redeemable: the player must not go on");
            Assert.IsNotNull(ValueMoveGuard.Check(server, s));
            Assert.IsTrue(server.Settle(s, out string why) == false || s.State == SessionState.InTransit, why);
            Assert.AreEqual(SessionState.InTransit, s.State, "settling found the hand-off stored");
            Assert.IsFalse(server.IsAuthorityDoubtful(s), "an in-transit session is not 'playing'");
        }

        // ---------------------------------------------------------------- confirmations from the right moment
        [Test]
        public void AnAdoptedWrite_ConfirmsFromWhenItWasSent_NotFromWhenItWasFound()
        {
            var wall = new ManualClock();
            var mono = new ManualMonotonicClock();
            var abandon = new AbandonedWriteDatabase(rig.Inner);
            var x = new SessionManager(abandon, "city-1", wall, rig.Options, mono);
            LiveCharacter s = x.Open(rig.Account.Id, ch.Id, RealmIds.City).Session;
            abandon.Armed = true;
            long sentAt = mono.NowMs;
            Assert.AreEqual(DbStatus.Unavailable, x.Save(s, SessionRig.Inv(11)).Status);
            mono.Advance(10_000);   // time passes before it is noticed that the write landed
            Assert.IsTrue(x.Save(s, SessionRig.Inv(11)).IsOk, "(the same capture: nothing more to send)");
            Assert.AreEqual(sentAt, s.ConfirmedMs, "a read proves nothing about how long the lease lives: the late write extended it no earlier than it was SENT");
        }

        [Test]
        public void Mutant_NoConflictAdoption_IsCaught_TheLateWriteWedgesTheSession()
        {
            var abandon = new AbandonedWriteDatabase(rig.Inner);
            var x = new SessionManager(abandon, "city-1", rig.Clock, rig.Options) { Mutations = SessionMutations.NoConflictAdoption };
            LiveCharacter s = x.Open(rig.Account.Id, ch.Id, RealmIds.City).Session;
            abandon.Armed = true;
            x.Save(s, SessionRig.Inv(11));
            SaveOutcome second = x.Save(s, SessionRig.Inv(12));
            Assert.IsFalse(second.IsOk, "without adoption the conflict is not explained and the save fails (E5 asserts the real code succeeds)");
            Assert.AreEqual(SessionState.Lost, s.State, "and the session is declared lost: two writers");
        }

        // ---------------------------------------------------------------- escrow: no capture is written while a value move may have to be reverted
        private static IList<SessionManager.Part> One(LiveCharacter s, int items) => new[] { new SessionManager.Part { Session = s, Sections = SessionRig.Inv(items) } };

        [Test]
        public void WhileAMoveIsInEscrow_NoCaptureIsWritten_ThenWritesResume()
        {
            LiveCharacter s = Open();
            flaky.Decide = op => op == "SaveMany" ? FlakyDatabase.Fault.After : FlakyDatabase.Fault.None;
            int reverts = 0;
            ValueMoveResult r = ValueMove.Run(server, One(s, 7), 3, () => { }, () => reverts++);
            flaky.Decide = null;
            Assert.AreEqual(ValueMoveStatus.Unknown, r.Status);
            int saves = flaky.Calls;
            SaveOutcome refused = server.Save(s, SessionRig.Inv(7));   // an autosave captured with the move's effect in it
            Assert.IsFalse(refused.IsOk, "refused while the move's end is not known and acted on");
            Assert.IsFalse(refused.Wrote);
            Assert.IsFalse(server.Settle(s, out _));
            server.Pump();   // the move is found stored, released; the escrow ends
            Assert.IsTrue(r.Barrier.WasReleased);
            Assert.IsTrue(server.Save(s, SessionRig.Inv(7)).IsOk, "writes resume");
            Assert.AreEqual(7, rig.Stored(ch));
        }

        [Test]
        public void APickupThatWasNotStored_IsNotTurnedIntoADuplicate_ByAnAutosaveWhileInEscrow()
        {
            var lost = new LostMoveDb(rig.Inner);
            var x = new SessionManager(lost, "srv-2", rig.Clock, rig.Options);
            CharacterRecord c = rig.NewChar("Cleo", 7);
            LiveCharacter s = x.Open(rig.Account.Id, c.Id, RealmIds.City).Session;
            int ground = 3;
            int reserved = ground; ground = 0;                 // the world item is reserved
            lost.Armed = true;                                  // the commit's request is lost (never executes), the caller is told "unknown"
            ValueMoveResult r = ValueMove.Run(x, One(s, 10), reserved, () => { }, () => ground += reserved);
            Assert.AreEqual(ValueMoveStatus.Unknown, r.Status);
            // an autosave tick captured the inventory WITH the picked-up item (memory has it): it must not be stored
            SaveOutcome autosave = x.Save(s, SessionRig.Inv(10));
            Assert.IsFalse(autosave.Wrote, "the escrow refuses captures");
            Assert.AreEqual(7, rig.Stored(c));
            x.Pump();   // found not stored: the reservation goes back to the ground
            Assert.IsTrue(r.Barrier.WasReverted);
            Assert.AreEqual(3, ground);
            Assert.AreEqual(7, rig.Stored(c), "and the inventory does not hold the item: it exists once");
        }

        private sealed class LostMoveDb : DelegatingDatabase
        {
            public bool Armed;

            public LostMoveDb(ICharacterDatabase inner) : base(inner) { }

            public override DbResult<List<long>> SaveMany(IReadOnlyList<SaveItem> items, long nowMs, long ttlMs)
            {
                if (Armed)
                {
                    Armed = false;
                    throw new DbUnavailableException("lost", null, true);
                }
                return base.SaveMany(items, nowMs, ttlMs);
            }
        }

        [Test]
        public void ALogoutWhileAMoveIsInEscrow_WritesNoCapture_TheCharacterIsReleasedAsLastStored()
        {
            var lost = new LostMoveDb(rig.Inner);
            var x = new SessionManager(lost, "srv-2", rig.Clock, rig.Options);
            CharacterRecord c = rig.NewChar("Cleo", 7);
            LiveCharacter s = x.Open(rig.Account.Id, c.Id, RealmIds.City).Session;
            lost.Armed = true;
            int ground = 3, reserved = 3; ground = 0;
            ValueMoveResult r = ValueMove.Run(x, One(s, 10), reserved, () => { }, () => ground += reserved);
            Assert.AreEqual(ValueMoveStatus.Unknown, r.Status);
            SaveOutcome closed = x.Close(s, SessionRig.Inv(10));   // the player quit: the final capture holds the pickup
            for (int i = 0; i < 6 && s.State != SessionState.Closed; i++)
            {
                rig.Clock.Advance(rig.Options.RetryIntervalMs * 2 + 1);
                x.Pump();
            }
            Assert.AreEqual(SessionState.Closed, s.State, closed.Message);
            Assert.AreEqual(7, rig.Stored(c), "the final capture was not written: the reverted pickup left the item on the ground, so it must not be in the inventory too");
            Assert.AreEqual(3, ground);
            Assert.IsNull(rig.Inner.GetCharacter(c.Id).Lease);
        }

        [Test]
        public void ABeginTransfer_WhileAMoveIsInEscrow_IsRefused()
        {
            LiveCharacter s = Open();
            flaky.Decide = op => op == "SaveMany" ? FlakyDatabase.Fault.After : FlakyDatabase.Fault.None;
            ValueMove.Run(server, One(s, 7), 3, () => { }, () => { });
            flaky.Decide = null;
            TransferOutcome t = server.BeginTransfer(s, RealmIds.World, SessionRig.Inv(7));
            Assert.IsFalse(t.IsOk);
            Assert.AreEqual(SessionState.Active, s.State);
        }

        // ---------------------------------------------------------------- the unexpected stays contained
        [Test]
        public void ATradeSettledAfterTheDestinationLostTheCharacter_ReportsStored_WhenTheNonceIsStillThere()
        {
            CharacterRecord other = rig.NewChar("Bryn");
            LiveCharacter sa = Open();
            LiveCharacter sb = server.Open(rig.Account.Id, other.Id, RealmIds.City).Session;
            flaky.Decide = op => op == "SaveMany" ? FlakyDatabase.Fault.After : FlakyDatabase.Fault.None;
            ValueMoveOutcome o = server.CommitValueMove(new[]
            {
                new SessionManager.Part { Session = sa, Sections = SessionRig.Inv(7) },
                new SessionManager.Part { Session = sb, Sections = SessionRig.Inv(13) },
            });
            flaky.Decide = null;
            Assert.AreEqual(ValueMoveStatus.Unknown, o.Status);
            var ends = new List<ValueMoveEnd>();
            server.ValueMoveSettled += (id, end) => ends.Add(end);
            server.Pump();
            CollectionAssert.AreEqual(new[] { ValueMoveEnd.Stored }, ends);
            Assert.AreEqual(7, rig.Stored(ch));
            Assert.AreEqual(13, rig.Stored(other));
        }
    }
}
#endif
