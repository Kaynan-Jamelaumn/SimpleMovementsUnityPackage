#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// ADVERSARIAL simulation of the pickup rules (ItemPickupHandler.PickUpWithCommit) over the PURE classes PickupReservations + PendingMoves, with <see cref="ConservationLedger"/> as the oracle.
    /// The glue's order is replayed exactly: Begin (pending key) -> Reserve (the whole stack or nothing) -> add to the bag -> Shrink when the bag took less -> commit -> Stored: take the units off the ground /
    /// NotStored: un-reserve and take the units out of the bag again (RemoveItems by item, ItemPickupHandler.cs:116-118) / Unknowable: consume them off the ground / Unknown: wait for a later decision; a ticket nobody
    /// decided for ten minutes is consumed (ValueMoves.SweepReservations; the closure consumes the WHOLE stack, ItemPickupHandler.cs:85). Several players compete for ONE ground stack, answers arrive late, in any order, or never.
    /// Invariant: units are never duplicated (bags + ground - units held by a reservation (counted in both) &lt;= what exists) and, while no unknowable or expired outcome happened, exactly conserved. Seeds are printed.
    /// </summary>
    public class UglueVerifyPickupSimTests
    {
        private sealed class Pending
        {
            public PickupTicket Ticket;
            public int Player, Taken;
            public string Key;
        }

        private static string Simulate(int seed, bool useWhilePending, out bool sawLossOut)
        {
            bool sawLoss = false;
            sawLossOut = false;
            var rng = new Random(seed);
            var res = new PickupReservations();
            var pend = new PendingMoves();
            var ledger = new ConservationLedger();
            const int players = 4;
            long now = 1;
            int[] room = { 100, 4, 2, 100 };
            int ground = 0;
            long created = 0;
            var waiting = new List<Pending>();

            void Spawn(int n) { ledger.AddToSink("ground", n); ground += n; created += n; }
            Spawn(7);

            void Apply(Pending p, ReservationEnd end)
            {
                PickupResolution r = end != ReservationEnd.NotStored ? res.Resolve(p.Ticket, end) : PickupResolution.None;
                pend.End(p.Player, p.Key);
                if (end != ReservationEnd.NotStored)
                {
                    // the release / unknowable closure: ApplyTaken(onGround, RemoveFromWorld)
                    if (r.RemoveFromWorld > 0)
                    {
                        ledger.AddToSink("ground", -r.RemoveFromWorld);
                        ground -= r.RemoveFromWorld;
                    }
                    if (end == ReservationEnd.Unknowable) sawLoss = true;
                }
                else
                {
                    // the revert closure (ItemPickupHandler.PickUpWithCommit): the units that are still in the bag go back (RemoveItems(item, taken)); units that were USED meanwhile cannot come back from the bag, so they leave the
                    // world as well (Resolve(NotStored, unitsStillHeld)). A ticket the sweep already decided is not undone at all: the world side is consumed, the units stay in the bag (and are stored by the next save).
                    string bag = "bag" + p.Player;
                    int back = (int)Math.Min(ledger.Sink(bag), p.Taken);
                    PickupResolution undo = res.Resolve(p.Ticket, ReservationEnd.NotStored, back);
                    if (undo.Applied)
                    {
                        if (back > 0) ledger.AddToSink(bag, -back);
                        if (undo.RemoveFromWorld > 0) { ledger.AddToSink("ground", -undo.RemoveFromWorld); ground -= undo.RemoveFromWorld; }
                    }
                }
            }

            for (int step = 0; step < 400; step++)
            {
                int pick = rng.Next(100);
                if (pick < 45)
                {
                    int who = rng.Next(players);
                    const string key = "pickup:w";
                    if (ground <= 0 || !pend.TryBegin(who, key, now)) continue;
                    PickupTicket t = res.TryReserve("w", ground, who, ground, now);
                    if (t != null && t.Amount < ground) { res.Resolve(t, ReservationEnd.NotStored); t = null; }
                    if (t == null) { pend.End(who, key); continue; }
                    int onGround = ground;
                    int taken = Math.Min(onGround, room[who] - (int)ledger.Sink("bag" + who));
                    if (taken <= 0) { res.Resolve(t, ReservationEnd.NotStored); pend.End(who, key); continue; }
                    ledger.AddToSink("bag" + who, taken);
                    if (taken < onGround) res.Shrink(t, taken);
                    var p = new Pending { Ticket = t, Player = who, Taken = taken, Key = key };
                    int outcome = rng.Next(100);
                    if (outcome < 55) Apply(p, ReservationEnd.Stored);
                    else if (outcome < 75) Apply(p, ReservationEnd.NotStored);
                    else waiting.Add(p);                                    // unknown: decided later (or never)
                }
                else if (pick < 75 && waiting.Count > 0)
                {
                    Pending p = waiting[rng.Next(waiting.Count)];
                    waiting.Remove(p);
                    int d = rng.Next(100);
                    Apply(p, d < 50 ? ReservationEnd.Stored : d < 85 ? ReservationEnd.NotStored : ReservationEnd.Unknowable);
                }
                else if (pick < 85)
                {
                    now += 11 * 60 * 1000;                                  // time passes: the sweep consumes tickets nobody decided
                    pend.Expire(now, 10 * 60 * 1000);
                    foreach (PickupTicket t in res.Expired(now, 10 * 60 * 1000))
                    {
                        PickupResolution swept = res.Resolve(t, ReservationEnd.Unknowable);
                        if (swept.RemoveFromWorld > 0)                                          // only what the ticket holds is consumed (ValueMoves.SweepReservations hands the closure the resolution)
                        {
                            int gone = Math.Min(ground, swept.RemoveFromWorld);
                            ledger.AddToSink("ground", -gone);
                            ground -= gone;
                        }
                        sawLoss = true;
                    }
                }
                else if (pick < 92)
                {
                    if (res.Reserved("w") == 0) Spawn(1 + rng.Next(5));     // a drop lands on the ground
                }
                else
                {
                    int who = rng.Next(players);
                    int have = (int)ledger.Sink("bag" + who);
                    bool hasPending = waiting.Exists(w => w.Player == who);
                    if (have > 0 && (useWhilePending || !hasPending))
                    {
                        int use = 1 + rng.Next(have);                       // a consumable is drunk: destroyed on purpose
                        ledger.AddToSink("bag" + who, -use);
                        created -= use;
                    }
                }
                now += 50;

                long live = ledger.TotalInSinks - res.Reserved("w");        // units held by a reservation are in the bag AND still on the ground
                if (live > created)
                    return Done(out sawLossOut, sawLoss, $"seed {seed} step {step}: bags + ground - reserved = {live} > {created} that exist: DUPLICATION");
            }
            foreach (Pending p in new List<Pending>(waiting)) Apply(p, ReservationEnd.Stored);   // the database answers everything that was owed
            if (ledger.TotalInSinks > created) return Done(out sawLossOut, sawLoss, $"seed {seed}: after settling bags + ground = {ledger.TotalInSinks} > {created}: DUPLICATION");
            if (!sawLoss && ledger.TotalInSinks != created) return Done(out sawLossOut, sawLoss, $"seed {seed}: no unknowable or expired outcome happened but bags + ground = {ledger.TotalInSinks} != {created}: LOSS");
            return Done(out sawLossOut, sawLoss, null);
        }

        private static string Done(out bool sawLossOut, bool sawLoss, string message)
        {
            sawLossOut = sawLoss;
            return message;
        }

        private static void Campaign(int first, int count, bool useWhilePending)
        {
            var bad = new List<string>();
            int lossRuns = 0;
            for (int seed = first; seed < first + count; seed++)
            {
                string problem = Simulate(seed, useWhilePending, out bool sawLoss);
                if (sawLoss) lossRuns++;
                if (problem != null) bad.Add(problem);
            }
            string summary = $"seeds {first}..{first + count - 1} useWhilePending={useWhilePending}: {bad.Count} violations ({lossRuns} runs had an unknowable or expired outcome, loss allowed there)";
            TestContext.Out.WriteLine(summary);
            foreach (string b in bad.GetRange(0, Math.Min(3, bad.Count))) TestContext.Out.WriteLine(b);
            Assert.AreEqual(0, bad.Count, summary + "\n" + (bad.Count > 0 ? bad[0] : ""));
        }

        // The rules themselves (reservation, pending key, exactly-once resolution, expiry) under competition and late answers: must hold.
        [Test]
        public void Verify_Pickups_NeverDuplicate_AndAreExactlyConservedWithoutUnknowableOutcomes()
        {
            Campaign(5_100_000, 800, useWhilePending: false);
        }

        // The acknowledged residual risk (UA report, "risks"): units of an UNKNOWN pickup that the player uses before the answer, when the answer is NOT STORED. The ground item is released again
        // (ItemPickupHandler.cs:112-118 un-reserves it; RemoveItems(item, taken) finds fewer units than were taken) and the units that were already used exist twice. Nothing in the glue stops a player from
        // using or crafting with items while a value move is in escrow (the guard only gates value moves).
        [Test]
        public void Verify_Pickups_UnitsUsedWhileThePickupIsUnknown_AreDuplicatedWhenItIsNotStored()
        {
            Campaign(5_200_000, 800, useWhilePending: true);
        }
    }
}
#endif
