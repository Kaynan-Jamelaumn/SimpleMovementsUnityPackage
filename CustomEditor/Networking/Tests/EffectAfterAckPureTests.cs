#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>Unit tests of the pure bookkeeping behind EFFECT-AFTER-ACK at the gameplay call sites: pickup reservations and double-click suppression.</summary>
    public class EffectAfterAckReservationTests
    {
        private PickupReservations book;

        [SetUp]
        public void SetUp() => book = new PickupReservations();

        [Test]
        public void TwoPlayersInOneFrame_OnlyTheFirstGetsTheItem()
        {
            PickupTicket a = book.TryReserve("ore", 5, owner: 1, wanted: 5, nowMs: 0);
            PickupTicket b = book.TryReserve("ore", 5, owner: 2, wanted: 5, nowMs: 0);
            Assert.IsNotNull(a);
            Assert.IsTrue(a.Whole);
            Assert.AreEqual(5, a.Amount);
            Assert.IsNull(b, "the units are reserved: nobody else can take them");
            Assert.AreEqual(5, book.Reserved("ore"));
        }

        [Test]
        public void ADoubleClick_OfTheSamePlayer_IsRefused()
        {
            Assert.IsNotNull(book.TryReserve("ore", 5, 1, 2, 0));
            Assert.IsNull(book.TryReserve("ore", 5, 1, 2, 0), "one ticket per owner and item");
            Assert.AreEqual(2, book.Reserved("ore"));
        }

        [Test]
        public void APartialReservation_LeavesTheRestForSomeoneElse_ButNotForTheSameUnits()
        {
            PickupTicket a = book.TryReserve("ore", 5, 1, 3, 0);
            Assert.AreEqual(3, a.Amount);
            Assert.IsFalse(a.Whole);
            PickupTicket b = book.TryReserve("ore", 5, 2, 5, 0);
            Assert.AreEqual(2, b.Amount, "only what is free");
            Assert.IsNull(book.TryReserve("ore", 5, 3, 1, 0), "nothing is free any more");
        }

        [Test]
        public void ResolveStored_RemovesTheUnitsFromTheWorld_AndTheItemWhenItWasWhole()
        {
            PickupTicket a = book.TryReserve("ore", 5, 1, 5, 0);
            PickupResolution r = book.Resolve(a, ReservationEnd.Stored);
            Assert.IsTrue(r.Applied);
            Assert.AreEqual(5, r.RemoveFromWorld);
            Assert.IsTrue(r.DestroyWorldItem);
            Assert.AreEqual(0, book.Reserved("ore"));
            Assert.AreEqual(0, book.Count);
        }

        [Test]
        public void ResolveNotStored_GivesTheUnitsBack_SoTheItemCanBeTakenAgain()
        {
            PickupTicket a = book.TryReserve("ore", 5, 1, 5, 0);
            PickupResolution r = book.Resolve(a, ReservationEnd.NotStored);
            Assert.AreEqual((0, false, 5), (r.RemoveFromWorld, r.DestroyWorldItem, r.Released));
            Assert.IsNotNull(book.TryReserve("ore", 5, 2, 5, 0));
        }

        [Test]
        public void ResolveUnknowable_ConsumesTheUnits_NeverReleasesThem()
        {
            PickupTicket a = book.TryReserve("ore", 5, 1, 5, 0);
            PickupResolution r = book.Resolve(a, ReservationEnd.Unknowable);
            Assert.AreEqual(5, r.RemoveFromWorld);
            Assert.AreEqual(0, r.Released);
        }

        [Test]
        public void ATicketIsDecidedExactlyOnce()
        {
            PickupTicket a = book.TryReserve("ore", 5, 1, 5, 0);
            Assert.IsTrue(book.Resolve(a, ReservationEnd.Stored).Applied);
            Assert.IsFalse(book.Resolve(a, ReservationEnd.NotStored).Applied, "a contradicting second answer is ignored");
            Assert.IsFalse(book.Resolve(a, ReservationEnd.Stored).Applied);
            Assert.AreEqual(ReservationState.Stored, a.State);
        }

        [Test]
        public void ShrinkingATicket_FreesTheDifference_AndTheItemIsNotWholeAnyMore()
        {
            PickupTicket a = book.TryReserve("ore", 5, 1, 5, 0);
            Assert.IsTrue(book.Shrink(a, 2));
            Assert.AreEqual(2, book.Reserved("ore"));
            Assert.IsFalse(a.Whole);
            Assert.IsFalse(book.Shrink(a, 0));
            Assert.IsFalse(book.Shrink(a, 3), "it cannot grow");
            PickupResolution r = book.Resolve(a, ReservationEnd.Stored);
            Assert.AreEqual((2, false), (r.RemoveFromWorld, r.DestroyWorldItem));
        }

        [Test]
        public void TicketsThatWereNeverDecided_AreHandedBackOldestOnly()
        {
            book.TryReserve("a", 1, 1, 1, nowMs: 0);
            book.TryReserve("b", 1, 1, 1, nowMs: 9_000);
            List<PickupTicket> old = book.Expired(nowMs: 10_000, maxAgeMs: 5_000);
            Assert.AreEqual(new[] { "a" }, old.Select(t => t.Item).ToArray());
        }

        [Test]
        public void BadArguments_AreRefused_AndTheTableIsBounded()
        {
            Assert.IsNull(book.TryReserve(null, 5, 1, 1, 0));
            Assert.IsNull(book.TryReserve("", 5, 1, 1, 0));
            Assert.IsNull(book.TryReserve("x", 0, 1, 1, 0));
            Assert.IsNull(book.TryReserve("x", 5, 1, 0, 0));
            Assert.IsNull(book.TryReserve("x", 5, 1, -3, 0));
            for (int i = 0; i < PickupReservations.MaxTickets; i++)
                Assert.IsNotNull(book.TryReserve("item" + i, 1, i, 1, 0));
            Assert.IsNull(book.TryReserve("one-more", 1, 99999, 1, 0), "a hostile client cannot grow the table without bound");
        }

        [Test]
        public void Mutant_IgnoringWhatOthersHold_IsCaught()
        {
            book.Mutation = PickupReservations.Mutations.IgnoreReserved;
            PickupTicket a = book.TryReserve("ore", 5, 1, 5, 0);
            PickupTicket b = book.TryReserve("ore", 5, 2, 5, 0);
            Assert.IsNotNull(a);
            Assert.IsNotNull(b, "with the mutation both reserve the same units: the checks above would fail");
            Assert.AreEqual(10, book.Reserved("ore"));
        }
    }

    public class EffectAfterAckPendingMovesTests
    {
        [Test]
        public void TheSameMove_CannotBeginTwice_UntilItEnds()
        {
            var p = new PendingMoves();
            Assert.IsTrue(p.TryBegin(1, "drop:bag3", 0));
            Assert.IsFalse(p.TryBegin(1, "drop:bag3", 1), "a double click");
            Assert.IsTrue(p.TryBegin(1, "drop:bag4", 1), "another slot is another move");
            Assert.IsTrue(p.TryBegin(2, "drop:bag3", 1), "another player is another move");
            Assert.IsTrue(p.End(1, "drop:bag3"));
            Assert.IsFalse(p.End(1, "drop:bag3"), "ends once");
            Assert.IsTrue(p.TryBegin(1, "drop:bag3", 2));
        }

        [Test]
        public void TheTableIsBounded_PerOwner_AndInTotal()
        {
            var p = new PendingMoves();
            for (int i = 0; i < PendingMoves.MaxPerOwner; i++)
                Assert.IsTrue(p.TryBegin(1, "k" + i, 0));
            Assert.IsFalse(p.TryBegin(1, "one-more", 0));
            Assert.AreEqual(PendingMoves.MaxPerOwner, p.PendingOf(1));
            Assert.IsFalse(p.TryBegin(1, null, 0));
        }

        [Test]
        public void StuckMoves_AreReaped()
        {
            var p = new PendingMoves();
            p.TryBegin(1, "old", 0);
            p.TryBegin(1, "young", 9_000);
            List<(long owner, string key)> gone = p.Expire(10_000, 5_000);
            Assert.AreEqual(1, gone.Count);
            Assert.AreEqual("old", gone[0].key);
            Assert.IsFalse(p.IsPending(1, "old"));
            Assert.IsTrue(p.IsPending(1, "young"));
        }

        [Test]
        public void Mutant_NeverSuppressing_IsCaught()
        {
            var p = new PendingMoves { Mutation = PendingMoves.Mutations.NeverSuppress };
            Assert.IsTrue(p.TryBegin(1, "k", 0));
            Assert.IsTrue(p.TryBegin(1, "k", 0), "with the mutation a double click is not refused");
        }

        [Test]
        public void Mutant_EndForgettingTheWholeOwner_IsCaught()
        {
            var p = new PendingMoves { Mutation = PendingMoves.Mutations.EndForgetsOwner };
            p.TryBegin(1, "a", 0);
            p.TryBegin(1, "b", 0);
            p.End(1, "a");
            Assert.IsFalse(p.IsPending(1, "b"), "with the mutation the end of one move forgot the other");
        }
    }
}
#endif
