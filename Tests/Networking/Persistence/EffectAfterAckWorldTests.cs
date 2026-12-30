#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// A small world on the REAL session layer (SessionManager, ValueMove, the fence, escrow, Pump) over an in-memory database that fails on purpose: three players with items and coins, items lying on the ground,
    /// a vendor with a stock of items and a till. The flows are the ones the Unity glue runs (GroundDropBatch, ItemPickUpHandler.PickUpWithCommit, MerchantTransactions.Execute), written with the same pure
    /// classes (PendingMoves, PickupReservations) and the same order: remove in memory, commit, release / revert / unknowable. Seeded random interleavings of
    /// {drop, pickup, buy, sell, a double click, a second player, disconnect + reconnect, pump, a commit that is acked / refused / lost / answered late} check CONSERVATION at every quiet point: the items and the
    /// coins in the records, on the ground, on the vendor's shelf and in its till always add up to what the world started with (no duplication, no loss).
    /// </summary>
    public class EffectAfterAckWorldTests
    {
        private enum Fault { None, Before, After, Lost }

        [Flags]
        public enum Flow
        {
            None = 0,
            /// <summary>A drop spawns its ground item BEFORE the commit.</summary>
            DropReleaseBeforeCommit = 1,
            /// <summary>A pickup destroys the world item BEFORE the commit.</summary>
            PickupDestroyBeforeCommit = 2,
            /// <summary>A refused purchase does not put the units back on the shelf.</summary>
            BuyRevertForgetsStock = 4,
            /// <summary>A sale puts the items on the shelf BEFORE the commit.</summary>
            SaleStocksBeforeCommit = 8,
            /// <summary>An unknown outcome is treated as acknowledged (released at once).</summary>
            UnknownIsReleased = 16,
            /// <summary>A pickup of a reserved item is allowed (no reservation).</summary>
            PickupWithoutReservation = 32,
        }

        /// <summary>A database whose next value-move commit can fail before executing, after executing (stored, answer lost) or be lost (not executed, answer lost). Fences pass through.</summary>
        private sealed class FaultyDb : DelegatingDatabase
        {
            public Fault Next;
            public FaultyDb(ICharacterDatabase inner) : base(inner) { }

            public override DbResult<List<long>> SaveMany(IReadOnlyList<SaveItem> items, long nowMs, long ttlMs)
            {
                bool fence = items.All(i => i.Set == null || i.Set.Sections.Count == 0);
                if (!fence && Next != Fault.None)
                {
                    Fault f = Next;
                    Next = Fault.None;
                    switch (f)
                    {
                        case Fault.Before:
                            throw new DbUnavailableException("injected: before the commit");
                        case Fault.After:
                            base.SaveMany(items, nowMs, ttlMs);
                            throw new DbUnavailableException("injected: after the commit", null, true);
                        default:
                            throw new DbUnavailableException("injected: the request was lost", null, true);
                    }
                }
                return base.SaveMany(items, nowMs, ttlMs);
            }
        }

        private sealed class Player
        {
            public int Id;
            public CharacterRecord Rec;
            public LiveCharacter S;
            public int Items, Coins, Gen;
            public bool Connected;
        }

        private sealed class Game
        {
            public readonly SessionRig Rig = new SessionRig();
            public readonly FaultyDb Db;
            public readonly SessionManager Server;
            public readonly Player[] P;
            public readonly Dictionary<string, int> Ground = new Dictionary<string, int>();
            public int Stock;
            public long Till;
            public readonly PickupReservations Res = new PickupReservations();
            public readonly PendingMoves Pending = new PendingMoves();
            public readonly Random R;
            public readonly Flow Mut;
            public readonly List<string> Trace = new List<string>();
            public readonly List<string> Violations = new List<string>();
            public readonly int InitItems, InitCoins;
            public int Barriers, Refusals, Released, Reverted, UnknowableCalls;
            /// <summary>A scripted test forces the outcome of the next commit.</summary>
            public Fault? Forced;
            private int nextGround = 100;
            private const int Price = 3;

            public Game(int seed, Flow mutation)
            {
                R = new Random(seed);
                Mut = mutation;
                Db = new FaultyDb(Rig.Inner);
                Server = new SessionManager(Db, "srv", Rig.Clock, Rig.Options);
                P = new Player[3];
                for (int i = 0; i < P.Length; i++)
                {
                    var p = new Player { Id = i + 1, Items = 6, Coins = 50 };
                    p.Rec = Rig.Inner.CreateCharacter(Rig.Account.Id, "P" + i, Seed(p), 0, Rig.Clock.NowMs).Value;
                    p.S = Server.Open(Rig.Account.Id, p.Rec.Id, RealmIds.City).Session;
                    p.Connected = true;
                    P[i] = p;
                }
                Ground["g1"] = 4;
                Ground["g2"] = 1;
                Stock = 8;
                Till = 1000;
                InitItems = P.Sum(p => p.Items) + Ground.Values.Sum() + Stock;
                InitCoins = (int)(P.Sum(p => p.Coins) + Till);
                Pending.Mutation = PendingMoves.Mutations.None;
                if ((mutation & Flow.PickupWithoutReservation) != 0)
                    Res.Mutation = PickupReservations.Mutations.IgnoreReserved | PickupReservations.Mutations.AllowSecondTicket;
            }

            private static Dictionary<string, string> Seed(Player p) => new Dictionary<string, string> { { "inv", p.Items.ToString(CultureInfo.InvariantCulture) }, { "coin", p.Coins.ToString(CultureInfo.InvariantCulture) }, { "card", "p" + p.Id } };

            private static Dictionary<string, string> Sec(Player p) => new Dictionary<string, string> { { "inv", p.Items.ToString(CultureInfo.InvariantCulture) }, { "coin", p.Coins.ToString(CultureInfo.InvariantCulture) } };

            private IList<SessionManager.Part> Parts(Player p) => new[] { new SessionManager.Part { Session = p.S, Sections = Sec(p) } };

            public int StoredItems(Player p) => int.Parse(Rig.Inner.GetCharacter(p.Rec.Id).Section("inv"), CultureInfo.InvariantCulture);

            public int StoredCoins(Player p) => int.Parse(Rig.Inner.GetCharacter(p.Rec.Id).Section("coin"), CultureInfo.InvariantCulture);

            private long Now => Rig.Clock.NowMs;

            private Fault PickFault()
            {
                int x = R.Next(100);
                return x < 55 ? Fault.None : x < 65 ? Fault.Before : x < 80 ? Fault.After : Fault.Lost;
            }

            private void Say(string text) => Trace.Add(text);

            private bool Guard(Player p)
            {
                if (!p.Connected)
                    return false;
                if (ValueMoveGuard.Check(Server, p.S) != null)
                {
                    Refusals++;
                    Say($"P{p.Id} refused (saving)");
                    return false;
                }
                return true;
            }

            /// <summary>Runs the commit the way the glue does (ValueMoves.Commit): the three actions end the pending move first.</summary>
            private void Commit(Player p, string key, long escrow, Action release, Action revert, Action unknowable)
            {
                int gen = p.Gen;
                Db.Next = Forced ?? PickFault();
                Forced = null;
                Say($"P{p.Id} {key} fault={Db.Next}");
                ValueMoveResult r = ValueMove.Run(Server, Parts(p), escrow,
                    release: () => { Released++; Pending.End(p.Id, key); release(); },
                    revert: () => { Reverted++; Pending.End(p.Id, key); revert(); },
                    unknowable: () => { UnknowableCalls++; Pending.End(p.Id, key); unknowable?.Invoke(); });
                Db.Next = Fault.None;
                if (r.Status == ValueMoveStatus.Unknown)
                {
                    Barriers++;
                    if ((Mut & Flow.UnknownIsReleased) != 0)
                        release(); // wrong on purpose: the effect before the answer
                }
            }

            // ---------------------------------------------------------------- the flows
            public void Drop(Player p, int n, string key = "drop:0")
            {
                if (!Guard(p) || p.Items <= 0)
                    return;
                if (!Pending.TryBegin(p.Id, key, Now))
                {
                    Say($"P{p.Id} {key} suppressed (double click)");
                    return;
                }
                n = Math.Min(n, p.Items);
                int gen = p.Gen;
                string world = "g" + nextGround++;
                if ((Mut & Flow.DropReleaseBeforeCommit) != 0)
                    Ground[world] = n; // wrong on purpose: the item appears before the commit is acknowledged
                p.Items -= n; // the item left the inventory in memory
                Commit(p, key, n,
                    release: () =>
                    {
                        if ((Mut & Flow.DropReleaseBeforeCommit) == 0)
                            Ground[world] = n;
                    },
                    revert: () =>
                    {
                        if ((Mut & Flow.DropReleaseBeforeCommit) != 0)
                            return; // (wrong on purpose) the ground item is left where it is
                        if (p.Gen == gen)
                            p.Items += n; // the inventory goes back (a player that reconnected since reloaded from the record: nothing to do)
                    },
                    unknowable: null);
            }

            public void Pickup(Player p, string item)
            {
                if (!Guard(p) || !Ground.TryGetValue(item, out int onGround) || onGround <= 0)
                    return;
                string key = "pickup:" + item;
                if (!Pending.TryBegin(p.Id, key, Now))
                {
                    Say($"P{p.Id} {key} suppressed (double click)");
                    return;
                }
                PickupTicket t = Res.TryReserve(item, onGround, p.Id, onGround, Now);
                if (t == null)
                {
                    Pending.End(p.Id, key);
                    Say($"P{p.Id} {key} not reserved (someone holds it)");
                    return;
                }
                int gen = p.Gen;
                int amount = t.Amount;
                p.Items += amount; // added in memory
                if ((Mut & Flow.PickupDestroyBeforeCommit) != 0)
                {
                    Ground[item] = Ground[item] - amount; // wrong on purpose
                    if (Ground[item] <= 0)
                        Ground.Remove(item);
                }
                void Take(PickupResolution rz)
                {
                    if ((Mut & Flow.PickupDestroyBeforeCommit) != 0)
                        return;
                    if (rz.RemoveFromWorld > 0 && Ground.ContainsKey(item))
                    {
                        Ground[item] -= rz.RemoveFromWorld;
                        if (Ground[item] <= 0)
                            Ground.Remove(item);
                    }
                }
                Commit(p, key, amount,
                    release: () => Take(Res.Resolve(t, ReservationEnd.Stored)),
                    revert: () =>
                    {
                        Res.Resolve(t, ReservationEnd.NotStored);
                        if ((Mut & Flow.PickupDestroyBeforeCommit) != 0)
                            return; // (wrong on purpose) it stays destroyed
                        if (p.Gen == gen)
                            p.Items -= amount;
                    },
                    unknowable: () => Take(Res.Resolve(t, ReservationEnd.Unknowable)));
            }

            public void Sell(Player p, int n)
            {
                string key = "merchant:v";
                if (!Guard(p) || p.Items <= 0)
                    return;
                if (!Pending.TryBegin(p.Id, key, Now))
                    return;
                n = Math.Min(n, p.Items);
                int pay = n * Price;
                int gen = p.Gen;
                if ((Mut & Flow.SaleStocksBeforeCommit) != 0)
                {
                    Stock += n; // wrong on purpose
                    Till -= pay;
                }
                p.Items -= n;
                p.Coins += pay;
                Commit(p, key, n,
                    release: () =>
                    {
                        if ((Mut & Flow.SaleStocksBeforeCommit) == 0)
                        {
                            Stock += n;
                            Till -= pay;
                        }
                    },
                    revert: () =>
                    {
                        if ((Mut & Flow.SaleStocksBeforeCommit) != 0)
                            return;
                        if (p.Gen == gen)
                        {
                            p.Items += n;
                            p.Coins -= pay;
                        }
                    },
                    unknowable: null);
            }

            public void Buy(Player p, int n)
            {
                string key = "merchant:v";
                if (!Guard(p))
                    return;
                n = Math.Min(n, Stock);
                if (n <= 0 || p.Coins < n * Price)
                    return;
                if (!Pending.TryBegin(p.Id, key, Now))
                    return;
                int pay = n * Price;
                int gen = p.Gen;
                Stock -= n; // the shelf is reserved at once
                p.Coins -= pay;
                p.Items += n;
                Commit(p, key, n,
                    release: () => Till += pay,
                    revert: () =>
                    {
                        if ((Mut & Flow.BuyRevertForgetsStock) == 0)
                            Stock += n;
                        if (p.Gen == gen)
                        {
                            p.Coins += pay;
                            p.Items -= n;
                        }
                    },
                    unknowable: () => Till += pay);
            }

            public void Disconnect(Player p)
            {
                if (!p.Connected)
                    return;
                SaveOutcome o = Server.Close(p.S, Sec(p));
                p.Connected = false;
                p.Gen++;
                Say($"P{p.Id} disconnected ({o.Status})");
            }

            public void Reconnect(Player p)
            {
                if (p.Connected)
                    return;
                OpenResult o = Server.Open(Rig.Account.Id, p.Rec.Id, RealmIds.City);
                if (!o.IsOk)
                {
                    Say($"P{p.Id} could not reconnect ({o.Status})");
                    return;
                }
                p.S = o.Session;
                p.Items = StoredItems(p);
                p.Coins = StoredCoins(p);
                p.Connected = true;
                p.Gen++;
                Say($"P{p.Id} reconnected with {p.Items} items {p.Coins} coins");
            }

            public void Autosave(Player p)
            {
                if (!p.Connected)
                    return;
                Server.Save(p.S, Sec(p));
            }

            public void Pump()
            {
                Rig.Clock.Advance(R.Next(100, 6_000));
                Server.Pump();
            }

            /// <summary>Everything pending is decided (the database is healthy again) and the world must add up.</summary>
            public void Quiesce(string where)
            {
                Db.Next = Fault.None;
                for (int i = 0; i < 12; i++)
                {
                    Rig.Clock.Advance(Rig.Options.BackoffMaxMs);
                    Server.Pump();
                }
                foreach (Player p in P)
                {
                    if (!p.Connected)
                        continue;
                    SaveOutcome o = Server.Save(p.S, Sec(p));
                    if (!o.IsOk)
                    {
                        Violations.Add($"{where}: P{p.Id} could not be saved after quiescing ({o.Status} {o.Message})");
                        return;
                    }
                }
                Server.Pump();
                long items = P.Sum(p => StoredItems(p)) + Ground.Values.Sum() + Stock;
                long coins = P.Sum(p => StoredCoins(p)) + Till;
                if (items != InitItems)
                    Violations.Add($"{where}: ITEMS {(items > InitItems ? "DUPLICATED" : "LOST")}: stored {P.Sum(p => StoredItems(p))} + ground {Ground.Values.Sum()} + shelf {Stock} = {items}, the world started with {InitItems}");
                if (coins != InitCoins)
                    Violations.Add($"{where}: COINS {(coins > InitCoins ? "DUPLICATED" : "LOST")}: {coins} vs {InitCoins}");
                if (Res.Count != 0)
                    Violations.Add($"{where}: {Res.Count} pickup reservation(s) left open after everything was decided");
                if (Pending.Count != 0)
                    Violations.Add($"{where}: {Pending.Count} pending move(s) left open after everything was decided");
                foreach (Player p in P)
                    if (p.Connected && (p.Items != StoredItems(p) || p.Coins != StoredCoins(p)))
                        Violations.Add($"{where}: P{p.Id} memory ({p.Items}/{p.Coins}) differs from the record ({StoredItems(p)}/{StoredCoins(p)}) after saving");
            }

            public void Step()
            {
                Player p = P[R.Next(P.Length)];
                switch (R.Next(14))
                {
                    case 0:
                    case 1:
                        Drop(p, R.Next(1, 4));
                        break;
                    case 2:
                        Drop(p, 1);
                        Drop(p, 1); // a double click: the same move twice
                        break;
                    case 3:
                    case 4:
                        Pickup(p, Ground.Count == 0 ? "none" : Ground.Keys.ElementAt(R.Next(Ground.Count)));
                        break;
                    case 5:
                    {
                        string item = Ground.Count == 0 ? "none" : Ground.Keys.ElementAt(R.Next(Ground.Count));
                        Pickup(p, item);
                        Pickup(P[(Array.IndexOf(P, p) + 1) % P.Length], item); // a second player in the same frame
                        break;
                    }
                    case 6:
                        Sell(p, R.Next(1, 4));
                        break;
                    case 7:
                        Buy(p, R.Next(1, 4));
                        break;
                    case 8:
                        Disconnect(p);
                        break;
                    case 9:
                        Reconnect(p);
                        break;
                    case 10:
                        Pump();
                        break;
                    case 11:
                        Autosave(p);
                        break;
                    case 12:
                        Pump();
                        Pump();
                        break;
                    default:
                        Autosave(p);
                        Pump();
                        break;
                }
            }
        }

        private static (int seed, Game game) Run(int seed, Flow mutation, int steps = 45)
        {
            var g = new Game(seed, mutation);
            try
            {
                for (int i = 0; i < steps; i++)
                {
                    g.Step();
                    if (i % 11 == 10)
                    {
                        g.Quiesce($"after step {i}");
                        if (g.Violations.Count > 0)
                            break;
                        foreach (Player p in g.P)
                            g.Reconnect(p);
                    }
                }
                if (g.Violations.Count == 0)
                {
                    foreach (Player p in g.P)
                        g.Reconnect(p);
                    g.Quiesce("at the end");
                }
            }
            finally
            {
                g.Rig.Dispose();
            }
            return (seed, g);
        }

        private static string Describe(Game g) => string.Join("\n", g.Violations) + "\n--- trace\n" + string.Join("\n", g.Trace.Skip(Math.Max(0, g.Trace.Count - 40)));

        // ---------------------------------------------------------------- the real flows
        [Test]
        public void TheRealFlows_ConserveEveryItemAndEveryCoin_OverSeededInterleavings()
        {
            const int baseSeed = 31_000;
            const int seeds = 400;
            Console.WriteLine($"world simulation: seeds {baseSeed}..{baseSeed + seeds - 1}");
            int barriers = 0, refusals = 0;
            for (int i = 0; i < seeds; i++)
            {
                (int seed, Game g) = Run(baseSeed + i, Flow.None);
                barriers += g.Barriers;
                refusals += g.Refusals;
                Assert.IsEmpty(g.Violations, $"seed {seed}:\n{Describe(g)}");
            }
            Console.WriteLine($"unknown outcomes decided by the pump: {barriers}, moves refused while another was unsettled: {refusals}");
            Assert.Greater(barriers, 50, "the simulation must actually reach the unknown-outcome paths");
        }

        // ---------------------------------------------------------------- adversarial, scripted
        [Test]
        public void ADropWhoseAnswerIsLost_DoesNotSpawn_UntilTheSessionLayerFindsItStored()
        {
            var g = new Game(1, Flow.None);
            try
            {
                Player p = g.P[0];
                g.Db.Next = Fault.After;
                int before = g.Ground.Count;
                // run the drop by hand with a forced fault
                string key = "drop:0";
                Assert.IsTrue(g.Pending.TryBegin(p.Id, key, 0));
                p.Items -= 2;
                bool spawned = false;
                ValueMoveResult r = ValueMove.Run(g.Server, new[] { new SessionManager.Part { Session = p.S, Sections = new Dictionary<string, string> { { "inv", p.Items.ToString(CultureInfo.InvariantCulture) }, { "coin", "50" } } } }, 2,
                    () => { spawned = true; g.Pending.End(p.Id, key); }, () => { p.Items += 2; g.Pending.End(p.Id, key); });
                g.Db.Next = Fault.None;
                Assert.AreEqual(ValueMoveStatus.Unknown, r.Status);
                Assert.IsFalse(spawned, "nothing on the ground before the answer");
                Assert.IsTrue(g.Pending.IsPending(p.Id, key), "the same slot cannot be dropped again meanwhile");
                Assert.IsFalse(g.Pending.TryBegin(p.Id, key, 1));
                Assert.IsNotNull(ValueMoveGuard.Check(g.Server, p.S), "and the character moves no more value until it is settled");
                g.Server.Pump();
                Assert.IsTrue(spawned, "found stored: released exactly once");
                Assert.IsFalse(g.Pending.IsPending(p.Id, key));
                Assert.AreEqual(before, g.Ground.Count);
            }
            finally { g.Rig.Dispose(); }
        }

        [Test]
        public void TwoPlayersPickingTheSameItemInOneFrame_OnlyOneGetsIt_EvenWhileTheFirstCommitIsUnknown()
        {
            var g = new Game(2, Flow.None);
            try
            {
                g.Forced = Fault.After; // the first pickup's answer is lost
                g.Pickup(g.P[0], "g1");
                g.Pickup(g.P[1], "g1");
                Assert.AreEqual(10, g.P[0].Items, "the first has it");
                Assert.AreEqual(6, g.P[1].Items, "the second does not");
                Assert.AreEqual(4, g.Ground["g1"], "the world item is still there (reserved) until the commit is decided");
                g.Quiesce("scripted");
                Assert.IsEmpty(g.Violations, Describe(g));
                Assert.IsFalse(g.Ground.ContainsKey("g1"), "destroyed only after the acknowledgement");
            }
            finally { g.Rig.Dispose(); }
        }

        [Test]
        public void APickupWhoseCommitIsRefused_LeavesTheItemOnTheGround_AndTakesItOutOfTheInventory()
        {
            var g = new Game(3, Flow.None);
            try
            {
                var p = g.P[0];
                g.Forced = Fault.Before;
                g.Pickup(p, "g1");
                Assert.AreEqual(6, p.Items, "the inventory went back");
                Assert.AreEqual(4, g.Ground["g1"], "the item lies there again");
                Assert.AreEqual(0, g.Res.Count, "and its reservation is gone: anyone can take it");
                g.Pickup(g.P[1], "g1");
                Assert.AreEqual(10, g.P[1].Items, "the next player takes it");
                g.Quiesce("scripted");
                Assert.IsEmpty(g.Violations, Describe(g));
            }
            finally { g.Rig.Dispose(); }
        }

        [Test]
        public void APlayerWhoReconnectsWhileAMoveIsUnknown_IsNotTouchedByTheLateDecision()
        {
            var g = new Game(4, Flow.None);
            try
            {
                Player p = g.P[0];
                g.Forced = Fault.Lost;           // the commit is lost: not stored, answer missing
                g.Drop(p, 2);
                Assert.IsNotNull(ValueMoveGuard.Check(g.Server, p.S), "the move is in escrow");
                g.Disconnect(p);
                g.Reconnect(p);
                Assert.IsTrue(p.Connected, "the session layer lets the character come back");
                Assert.AreEqual(6, p.Items, "from the record: the drop was not stored");
                g.Quiesce("after the decision");
                Console.WriteLine($"decisions after the reconnect: released {g.Released}, reverted {g.Reverted}, unknowable {g.UnknowableCalls}");
                Assert.AreEqual(0, g.Released, "a drop that was not stored is never spawned");
                Assert.AreEqual(1, g.Reverted + g.UnknowableCalls, "the late decision does arrive, once");
                // The late revert runs although the player came back in another session: the glue's closures hold the OLD player object (destroyed with the disconnect), so they find nothing to change.
                Assert.IsEmpty(g.Violations, Describe(g));
            }
            finally { g.Rig.Dispose(); }
        }

        // ---------------------------------------------------------------- mutants
        [TestCase(Flow.DropReleaseBeforeCommit)]
        [TestCase(Flow.PickupDestroyBeforeCommit)]
        [TestCase(Flow.BuyRevertForgetsStock)]
        [TestCase(Flow.SaleStocksBeforeCommit)]
        [TestCase(Flow.UnknownIsReleased)]
        [TestCase(Flow.PickupWithoutReservation)]
        public void Mutant_TheFlowBrokenOnPurpose_IsCaughtByConservation(Flow mutation)
        {
            for (int seed = 31_000; seed < 31_000 + 600; seed++)
            {
                (int _, Game g) = Run(seed, mutation);
                if (g.Violations.Count > 0)
                {
                    Console.WriteLine($"mutant {mutation} caught at seed {seed}: {g.Violations[0]}");
                    return;
                }
            }
            Assert.Fail($"the mutant {mutation} was NOT caught by 600 seeds");
        }
    }
}
#endif
