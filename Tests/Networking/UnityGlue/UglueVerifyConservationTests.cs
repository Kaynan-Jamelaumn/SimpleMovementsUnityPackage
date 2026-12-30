#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// ADVERSARIAL conservation simulations (UglueVerify*). A tiny world of three characters, a ground, and a station (a durable file in the real game: CraftStation/AlchemyStation save their workshop to
    /// Application.persistentDataPath, see Professions/Crafting/Runtime/CraftStation.cs:1980 and Professions/Alchemy/Runtime/AlchemyStation.cs:1150) is driven by seeded random actions over the REAL <see cref="SessionManager"/> with a
    /// flaky database (failures before the commit, answers lost after it). The ORACLE is conservation: nothing is created or destroyed by a flow, so
    ///   (live)   at quiescence sum(memory) + ground + station == everything ever created, and
    ///   (crash)  at every instant the DURABLE view (the records + the station's file) never holds more than was ever created (a crash then would duplicate).
    /// The guarded flows are modelled exactly as the Unity glue runs them (ValueMove.Run with release/revert; a trade = guard, exchange in memory, CommitValueMove of both, and on anything but Committed
    /// RevertToStored = PlayerPersistence.cs:508-528 + RevertRoutine :617-644, which reads Session.SavedSection). The unguarded flows are modelled as the game code runs them today (no commit):
    ///   Heist  = Combat/Abilities/Powers/TricksterEffects.cs:253-279 (RemoveItems from the victim, AddItem to the thief),
    ///   Station= Professions/Crafting/Runtime/CraftStation.cs (ingredients out of the bag into the workshop, the workshop file written at EndTending),
    ///   Loot   = any creation (carcass, ore, harvest): AddItem with no commit.
    /// The first run of each variant with only the guarded flows is the CONTROL: it must pass, so a failure elsewhere is the flow's, not the oracle's.
    /// <para>
    /// FIXED (task ugluefix): the model now runs the flows the way the corrected glue runs them. A trade AND a heist are ONE two-character commit through <see cref="ValueMove.RunExchange"/> (the pure helper
    /// PlayerPersistence.TradeDone / the theft use) with an EXACT undo (the units that moved, never "back to the stored record") and a decision for an UNKNOWN answer that waits for the session layer; a station is
    /// a durable store ordered like a chest (take out: the station is written first, then the character; put in: the character first, then the station). The flawed models are kept as
    /// <see cref="Legacy"/> modes and the MUTATION tests at the bottom assert that the oracle still catches every one of them (so the fixed model cannot pass because the oracle went blind).
    /// </para>
    /// </summary>
    public class UglueVerifyConservationTests
    {
        [Flags]
        public enum Flows { Guarded = 0, Loot = 1, Heist = 2, Station = 4 }

        /// <summary>Which model of the value-moving flows runs: the corrected one (what the glue does now) or the flawed shipped one (kept so the mutation tests can prove the oracle catches it).</summary>
        public enum Legacy
        {
            /// <summary>The corrected flows.</summary>
            None = 0,
            /// <summary>TradeDone as it was: anything but Committed (an UNKNOWN answer too) puts both characters back to Session.SavedSection at once.</summary>
            TradeRevertsToStored = 1,
            /// <summary>A heist and a station as they were: plain memory changes with no commit and no ordering against the character record.</summary>
            UnorderedFlows = 2,
        }

        private sealed class World : IDisposable
        {
            public readonly SessionRig Rig = new SessionRig();
            public readonly FlakyDatabase Flaky;
            public readonly SessionManager Server;
            public readonly CharacterRecord[] Rec = new CharacterRecord[3];
            public readonly LiveCharacter[] Ses = new LiveCharacter[3];
            public readonly int[] Mem = new int[3];
            public int Ground, StationMem, StationDisk, Reserved, Undecided;
            public long Created;
            public readonly Random Rng;
            public readonly StringBuilder Log = new StringBuilder();
            public Legacy Mode;
            private bool TradeRevertsToStored => (Mode & Legacy.TradeRevertsToStored) != 0;
            private bool Unordered => (Mode & Legacy.UnorderedFlows) != 0;

            public World(int seed, double failure)
            {
                Rng = new Random(seed);
                Flaky = new FlakyDatabase(Rig.Inner);
                Server = new SessionManager(Flaky, "srv", Rig.Clock, Rig.Options);
                for (int i = 0; i < 3; i++)
                {
                    Rec[i] = Rig.NewChar("C" + i, 10);
                    Ses[i] = Server.Open(Rig.Account.Id, Rec[i].Id, RealmIds.City).Session;
                    Mem[i] = 10;
                    Created += 10;
                }
                Flaky.Decide = op =>
                {
                    if (op != "SaveMany" && op != "Save")
                        return FlakyDatabase.Fault.None;
                    double p = Rng.NextDouble();
                    return p < failure ? FlakyDatabase.Fault.Before : p < failure * 1.4 ? FlakyDatabase.Fault.After : FlakyDatabase.Fault.None;
                };
            }

            public int Stored(int i) => Rig.Stored(Rec[i]);
            public int DurableTotal => Stored(0) + Stored(1) + Stored(2) + StationDisk;
            public long LiveTotal => Mem[0] + Mem[1] + Mem[2] + Ground + StationMem;

            private static IList<SessionManager.Part> One(LiveCharacter s, int items) => new[] { new SessionManager.Part { Session = s, Sections = SessionRig.Inv(items) } };

            public void Dispose() => Rig.Dispose();

            // ------------------------------------------------ the guarded flows (as the Unity glue runs them)
            private sealed class Mv { public bool Counted, Done; }

            private void Move(int who, int escrow, Action release, Action revert)
            {
                var mv = new Mv();
                ValueMoveResult r = ValueMove.Run(Server, One(Ses[who], Mem[who]), escrow,
                    () => { mv.Done = true; if (mv.Counted) Undecided--; release(); },
                    () => { mv.Done = true; if (mv.Counted) Undecided--; revert(); });
                if (r.IsPending && !mv.Done)
                {
                    mv.Counted = true;
                    Undecided++;
                }
            }

            public void Drop(int who, int n)
            {
                if (ValueMoveGuard.Check(Server, Ses[who]) != null) return;            // GuardValueMove
                n = Math.Min(n, Mem[who]);
                if (n <= 0) return;
                Mem[who] -= n;                                                            // in escrow: out of the bag, not on the ground
                Move(who, n, () => Ground += n, () => Mem[who] += n);                   // spawn after the ack / PutBack
            }

            public void Pickup(int who, int n)
            {
                if (ValueMoveGuard.Check(Server, Ses[who]) != null) return;
                n = Math.Min(n, Ground - Reserved);
                if (n <= 0) return;
                Reserved += n;                                                            // PickupReservations
                Mem[who] += n;
                Move(who, n, () => { Ground -= n; Reserved -= n; }, () => { Mem[who] -= n; Reserved -= n; });
            }

            /// <summary>NetTrading.Exchange: GuardTrade (guard + Settle for both), the exchange in memory, then ONE commit of both (<see cref="ValueMove.RunExchange"/>) with an exact undo.</summary>
            public void Trade(int a, int b, int n)
            {
                if (ValueMoveGuard.Check(Server, Ses[a], Ses[b]) != null) return;
                if (!Server.Settle(Ses[a], out _) || !Server.Settle(Ses[b], out _)) return;
                n = Math.Min(n, Mem[a]);
                if (n <= 0) return;
                Exchange(a, b, n);
            }

            /// <summary>The theft of TricksterEffects.StealItemEffect, corrected: both characters are guarded and settled, the item changes hands in memory, ONE commit of both, an exact undo, and the thief is told
            /// only after the acknowledgement. Legacy.UnorderedFlows: the plain memory change with no commit.</summary>
            public void Heist(int thief, int victim)
            {
                if (thief == victim || Mem[victim] <= 0) return;
                if (Unordered) { Mem[victim]--; Mem[thief]++; return; }
                if (ValueMoveGuard.Check(Server, Ses[thief], Ses[victim]) != null) return;
                if (!Server.Settle(Ses[thief], out _) || !Server.Settle(Ses[victim], out _)) return;
                Exchange(victim, thief, 1);
            }

            private void Exchange(int from, int to, int n)
            {
                Mem[from] -= n; Mem[to] += n;
                var parts = new[]
                {
                    new SessionManager.Part { Session = Ses[from], Sections = SessionRig.Inv(Mem[from]) },
                    new SessionManager.Part { Session = Ses[to], Sections = SessionRig.Inv(Mem[to]) },
                };
                if (TradeRevertsToStored)
                {
                    ValueMoveOutcome o = Server.CommitValueMove(parts);
                    if (o.IsCommitted) return;
                    // as shipped: ANY outcome but Committed (an UNKNOWN one too) puts both characters back to the stored record at once
                    RevertToStored(from);
                    RevertToStored(to);
                    return;
                }
                bool settledLate = false;
                ExchangeFlow flow = ValueMove.RunExchange(Server, parts,
                    undo: () => { Mem[from] += n; Mem[to] -= n; },       // exactly this exchange, nothing else
                    late: end => { if (!settledLate) { settledLate = true; Undecided--; } });
                if (flow == ExchangeFlow.Pending)
                    Undecided++;
            }

            /// <summary>PlayerPersistence.RevertToStored: the inventory goes back to what the database holds (Session.SavedSection), whatever happened to it since.</summary>
            private void RevertToStored(int who) => Mem[who] = int.Parse(Ses[who].SavedSection("inv"), CultureInfo.InvariantCulture);

            public void Autosave(int who) => Server.Save(Ses[who], SessionRig.Inv(Mem[who]));

            // ------------------------------------------------ the flows that have no commit today
            public void Loot(int who) { Mem[who]++; Created++; }
            /// <summary>Putting an ingredient into the station. Corrected: the character is committed FIRST, then the station is written (a crash between loses the ingredient, never duplicates it).</summary>
            public void StationPut(int who)
            {
                if (Mem[who] <= 0) return;
                if (Unordered) { Mem[who]--; StationMem++; return; }
                if (ValueMoveGuard.Check(Server, Ses[who]) != null) return;
                Mem[who]--;                                                                  // in escrow
                Move(who, 1, () => { StationMem++; StationDisk = StationMem; }, () => Mem[who]++);
            }

            /// <summary>Taking a piece out of the station. Corrected: the station is written FIRST (the piece is gone from the file), then the character is committed; a refused commit puts the piece back.</summary>
            public void StationTake(int who)
            {
                if (StationMem <= 0) return;
                if (Unordered) { StationMem--; Mem[who]++; return; }
                if (ValueMoveGuard.Check(Server, Ses[who]) != null) return;
                StationMem--; StationDisk = StationMem;                                    // the station file first
                Mem[who]++;
                Move(who, 1, () => { }, () => { Mem[who]--; StationMem++; StationDisk = StationMem; });
            }

            public void StationSave() => StationDisk = StationMem;

            public void Settle()
            {
                Flaky.Decide = null;                    // the database is back: every unknown move is decided
                for (int i = 0; i < 40; i++)
                {
                    Rig.Clock.Advance(3_000);
                    Server.Pump();
                    if (Undecided == 0 && ValueMoveGuard.Check(Server, Ses[0], Ses[1], Ses[2]) == null)
                        break;
                }
            }
        }

        private static string Run(Flows flows, int seed, bool checkCrash, bool checkLive, out string kind, Legacy mode = Legacy.None)
        {
            kind = null;
            using (var w = new World(seed, 0.18) { Mode = mode })
            {
                for (int step = 0; step < 140; step++)
                {
                    int who = w.Rng.Next(3), other = (who + 1 + w.Rng.Next(2)) % 3;
                    int pick = w.Rng.Next(100);
                    string action;
                    if (pick < 14) { w.Drop(who, 1 + w.Rng.Next(3)); action = "drop"; }
                    else if (pick < 28) { w.Pickup(who, 1 + w.Rng.Next(3)); action = "pickup"; }
                    else if (pick < 46) { w.Trade(who, other, 1 + w.Rng.Next(3)); action = "trade"; }
                    else if (pick < 66) { w.Autosave(who); action = "autosave"; }
                    else if (pick < 72) { w.Server.Pump(); action = "pump"; }
                    else if ((flows & Flows.Loot) != 0 && pick < 78) { w.Loot(who); action = "loot"; }
                    else if ((flows & Flows.Heist) != 0 && pick < 84) { w.Heist(who, other); action = "heist"; }
                    else if ((flows & Flows.Station) != 0 && pick < 88) { w.StationPut(who); action = "station-put"; }
                    else if ((flows & Flows.Station) != 0 && pick < 92) { w.StationTake(who); action = "station-take"; }
                    else if ((flows & Flows.Station) != 0 && pick < 96) { w.StationSave(); action = "station-save(EndTending)"; }
                    else { w.Rig.Clock.Advance(500); action = "tick"; }
                    w.Rig.Clock.Advance(100);
                    w.Log.AppendLine($"  step {step}: {action} -> mem [{w.Mem[0]},{w.Mem[1]},{w.Mem[2]}] ground {w.Ground} station {w.StationMem}/{w.StationDisk} stored [{w.Stored(0)},{w.Stored(1)},{w.Stored(2)}]");
                    if (checkCrash && w.DurableTotal > w.Created)
                    {
                        kind = "crash-duplication";
                        return $"seed {seed}: a crash right after step {step} ({action}) would leave {w.DurableTotal} items in the durable stores, only {w.Created} were ever created\n" + w.Log;
                    }
                }
                w.Settle();
                if (checkLive && w.LiveTotal != w.Created)
                {
                    kind = w.LiveTotal > w.Created ? "live-duplication" : "live-loss";
                    return $"seed {seed}: at quiescence memory+ground+station = {w.LiveTotal}, created {w.Created} ({kind})\n" + w.Log;
                }
                if (checkCrash && w.DurableTotal > w.Created)
                {
                    kind = "crash-duplication";
                    return $"seed {seed}: after settling the durable stores hold {w.DurableTotal}, created {w.Created}\n" + w.Log;
                }
            }
            return null;
        }

        private static void Campaign(Flows flows, bool crash, bool live, int seeds, int firstSeed, Legacy mode = Legacy.None, bool expectViolations = false)
        {
            int bad = 0;
            string first = null;
            var kinds = new Dictionary<string, int>();
            var firstOfKind = new Dictionary<string, string>();
            for (int s = firstSeed; s < firstSeed + seeds; s++)
            {
                string problem = Run(flows, s, crash, live, out string kind, mode);
                if (problem == null) continue;
                bad++;
                if (first == null) first = problem;
                kinds[kind] = kinds.TryGetValue(kind, out int n) ? n + 1 : 1;
                if (!firstOfKind.ContainsKey(kind)) firstOfKind[kind] = problem;
            }
            string summary = $"flows={flows} crashOracle={crash} liveOracle={live} legacy={mode}: {bad} of {seeds} seeds (first seed {firstSeed}) violated conservation: " + string.Join(", ", kinds);
            TestContext.Out.WriteLine(summary);
            foreach (KeyValuePair<string, string> kv in firstOfKind)
            {
                string[] lines = kv.Value.Split('\n');
                TestContext.Out.WriteLine("---- first " + kv.Key + ": " + lines[0]);
                TestContext.Out.WriteLine(string.Join("\n", lines.Length > 40 ? string.Join("\n", lines, lines.Length - 30, 30) : string.Join("\n", lines)));
            }
            if (expectViolations)
                Assert.Greater(bad, 0, "MUTATION: the flawed model must still be caught by the oracle, else the oracle went blind: " + summary);
            else
                Assert.AreEqual(0, bad, summary + "\n" + (first != null ? first.Split('\n')[0] : ""));
        }

        /// <summary>Reproduces one seed and prints its whole action log: UGV_SEED=910011 UGV_FLOWS=0 dotnet test --filter Verify_Explicit_DumpSeed (flows: 0 guarded, 1 loot, 2 heist, 4 station; UGV_LEGACY: 1 = TradeDone reverts to stored, 2 = unordered heist and station).</summary>
        [Test, Explicit]
        public void Verify_Explicit_DumpSeed()
        {
            int seed = int.Parse(Environment.GetEnvironmentVariable("UGV_SEED") ?? "910000", CultureInfo.InvariantCulture);
            var flows = (Flows)int.Parse(Environment.GetEnvironmentVariable("UGV_FLOWS") ?? "0", CultureInfo.InvariantCulture);
            var mode = (Legacy)int.Parse(Environment.GetEnvironmentVariable("UGV_LEGACY") ?? "0", CultureInfo.InvariantCulture);
            string problem = Run(flows, seed, checkCrash: true, checkLive: true, out string kind, mode);
            TestContext.Out.WriteLine(problem ?? "seed " + seed + " conserves everything");
        }

        // ------------------------------------------------------------------------------------------------ VF-trade: TradeDone treats an UNKNOWN commit like a refused one
        // PlayerPersistence.TradeDone (Networking/Runtime/Persistence/PlayerPersistence.cs:522-527): `if (o.IsCommitted) return true;` otherwise RevertToStored for BOTH and announce nothing. For Unknown the database
        // may well have STORED the trade (the answer was lost): memory goes back to "before" while the record says "after"; the comment says the next autosave repairs it, but RevertRoutine ends with
        // `dirtyAt = -1f; // nothing differs from what is stored` (no save is scheduled), the repair waits for the periodic autosave (30 s), and in that window (a) any other write of ONE of the two characters
        // (a drop, a pickup, a sale) makes the two records disagree and (b) any later refused trade of either does RevertToStored to the stale "after" state of that ONE side. Both duplicate or destroy items.
        [Test]
        public void Verify_TradeDone_UnknownThatWasStored_ThenOtherWrites_DuplicatesOrDestroysItems()
        {
            Campaign(Flows.Guarded, crash: true, live: true, seeds: 300, firstSeed: 910_000, Legacy.None);
        }

        // ------------------------------------------------------------------------------------------------ CONTROL: only the guarded flows. Must pass (else the oracle or a guarded flow is wrong).
        [Test]
        public void Verify_Control_GuardedFlowsOnly_ConserveEverything_Live_And_AtEveryCrashPoint()
        {
            Campaign(Flows.Guarded, crash: true, live: true, seeds: 300, firstSeed: 910_000);
        }

        // ------------------------------------------------------------------------------------------------ VF-live: RevertToStored is a time machine
        // A trade whose commit is not acknowledged puts BOTH characters back to Session.SavedSection: everything that changed since the last successful write is undone, including flows that already
        // released their effect elsewhere (a creation, a theft, an ingredient in a station).
        [Test]
        public void Verify_Live_CreationThenAFailedTrade_LosesTheCreatedItem()
        {
            Campaign(Flows.Loot, crash: false, live: true, seeds: 300, firstSeed: 920_000);
        }

        [Test]
        public void Verify_Live_AHeistThenAFailedTrade_DuplicatesTheStolenItem()
        {
            Campaign(Flows.Heist, crash: false, live: true, seeds: 300, firstSeed: 930_000);
        }

        [Test]
        public void Verify_Live_AStationDepositThenAFailedTrade_DuplicatesTheIngredient()
        {
            Campaign(Flows.Station, crash: false, live: true, seeds: 300, firstSeed: 940_000);
        }

        // ------------------------------------------------------------------------------------------------ VF-crash: two stores with no ordering
        [Test]
        public void Verify_CrashWindow_AHeistIsTwoUnorderedCharacterWrites()
        {
            Campaign(Flows.Heist, crash: true, live: false, seeds: 300, firstSeed: 950_000);
        }

        [Test]
        public void Verify_CrashWindow_AStationFileAndACharacterRecordAreTwoUnorderedWrites()
        {
            Campaign(Flows.Station, crash: true, live: false, seeds: 300, firstSeed: 960_000);
        }

        // ------------------------------------------------------------------------------------------------ MUTATIONS: the flawed models must still be caught (the oracle has not gone blind)
        [Test]
        public void Verify_Mutation_LegacyTradeDone_RevertsUnknownToStored_IsStillCaught()
        {
            Campaign(Flows.Guarded, crash: true, live: true, seeds: 300, firstSeed: 910_000, Legacy.TradeRevertsToStored, expectViolations: true);
        }

        [Test]
        public void Verify_Mutation_LegacyRevertToStored_UndoesOtherFlows_IsStillCaught()
        {
            Campaign(Flows.Loot | Flows.Heist | Flows.Station, crash: false, live: true, seeds: 300, firstSeed: 930_000, Legacy.TradeRevertsToStored | Legacy.UnorderedFlows, expectViolations: true);
        }

        [Test]
        public void Verify_Mutation_UnorderedHeistAndStation_AreStillCaughtAtCrashPoints()
        {
            Campaign(Flows.Heist | Flows.Station, crash: true, live: false, seeds: 300, firstSeed: 950_000, Legacy.UnorderedFlows, expectViolations: true);
        }

        // ------------------------------------------------------------------------------------------------ the scripted minimal cases (what the campaigns find, in 6 lines each)
        [Test]
        public void Verify_Scripted_HeistThenFailedTrade_RevertToStoredDuplicates()
        {
            using (var w = new World(1, 0.0))
            {
                w.Flaky.Decide = null;
                w.Heist(thief: 0, victim: 1);                               // victim 9 / thief 11 in memory, BOTH stored in one commit
                Assert.AreEqual(9, w.Stored(1));
                Assert.AreEqual(11, w.Stored(0));
                w.Flaky.Decide = op => op == "SaveMany" ? FlakyDatabase.Fault.Before : FlakyDatabase.Fault.None;   // the database refuses the trade's commit
                w.Trade(1, 2, 1);                                           // victim trades with a friend: not stored -> exactly that trade is undone
                w.Settle();
                Assert.AreEqual(w.Created, w.LiveTotal, $"memory [{w.Mem[0]},{w.Mem[1]},{w.Mem[2]}]: only the refused trade may be undone, never the theft");
                Assert.AreEqual(9, w.Mem[1]);
                Assert.AreEqual(11, w.Mem[0]);
            }
        }

        [Test]
        public void Verify_Scripted_Mutation_LegacyHeistThenFailedTrade_RevertToStoredStillDuplicates()
        {
            using (var w = new World(1, 0.0) { Mode = Legacy.TradeRevertsToStored | Legacy.UnorderedFlows })
            {
                w.Flaky.Decide = null;
                w.Heist(thief: 0, victim: 1);                               // plain memory change: victim 9 / thief 11, nothing stored yet
                Assert.AreEqual(10, w.Stored(1));
                w.Flaky.Decide = op => op == "SaveMany" ? FlakyDatabase.Fault.Before : FlakyDatabase.Fault.None;
                w.Trade(1, 2, 1);
                w.Settle();
                Assert.AreNotEqual(w.Created, w.LiveTotal, "the flawed model duplicates: the oracle must see it");
            }
        }

        [Test]
        public void Verify_Scripted_Mutation_LegacyHeist_ThiefIsSavedFirst_StillDuplicatesAtACrash()
        {
            using (var w = new World(1, 0.0) { Mode = Legacy.UnorderedFlows })
            {
                w.Flaky.Decide = null;
                w.Heist(thief: 0, victim: 1);
                w.Autosave(0);
                Assert.Greater(w.DurableTotal, w.Created);
            }
        }

        [Test]
        public void Verify_Scripted_Heist_ThiefIsSavedFirst_ACrashDuplicates()
        {
            using (var w = new World(1, 0.0))
            {
                w.Flaky.Decide = null;
                w.Heist(thief: 0, victim: 1);
                w.Autosave(0);                                              // the thief's autosave lands first (2 s after the change, like the victim's, but they are separate writes)
                Assert.LessOrEqual(w.DurableTotal, w.Created, $"a crash now leaves stored [{w.Stored(0)},{w.Stored(1)},{w.Stored(2)}]: the stolen item is in both records");
            }
        }

        [Test]
        public void Verify_Scripted_Control_ATwoPartyCommit_IsAtomic()
        {
            // what a fix looks like: the heist as ONE commit of both characters (the way TradeDone stores a trade): no crash instant can duplicate
            using (var w = new World(1, 0.0))
            {
                w.Flaky.Decide = null;
                w.Heist(thief: 0, victim: 1);
                ValueMoveOutcome o = w.Server.CommitValueMove(new[]
                {
                    new SessionManager.Part { Session = w.Ses[0], Sections = SessionRig.Inv(w.Mem[0]) },
                    new SessionManager.Part { Session = w.Ses[1], Sections = SessionRig.Inv(w.Mem[1]) },
                });
                Assert.IsTrue(o.IsCommitted);
                Assert.LessOrEqual(w.DurableTotal, w.Created);
                Assert.AreEqual(w.Created, w.Stored(0) + w.Stored(1) + w.Stored(2));
            }
        }
    }
}
#endif
