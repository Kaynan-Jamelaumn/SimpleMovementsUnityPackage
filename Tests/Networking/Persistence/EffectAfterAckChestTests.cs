#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// The chest's durable image and the character's durable record are two stores with no transaction between them. These tests drive the pure <see cref="ChestSettlement"/> exactly as the Unity glue does
    /// (HousingDirector.Chests.cs) against a model of the two durable stores, over seeded random windows (withdraw, deposit, rearrange) and every outcome of the character's commit, and check after EVERY durable write
    /// (= at every crash point) that no stack is in both durable stores. A stack in neither is a loss the design accepts (named in the log); a stack in both would be a duplicate.
    /// </summary>
    public class EffectAfterAckChestTests
    {
        public enum Commit { Committed, NotCommitted, UnknownStored, UnknownNotStored, UnknownUnknowable }

        /// <summary>The two durable stores, the memory, and the window.</summary>
        private sealed class World
        {
            public const int Slots = 6;
            public string[] DurableChest = new string[Slots];
            public HashSet<string> DurableChar = new HashSet<string>();
            public string[] Opened = new string[Slots];
            public string[] Live = new string[Slots];
            public HashSet<string> Inv = new HashSet<string>();
            public HashSet<string> InvAtOpen = new HashSet<string>();
            public readonly List<string> Violations = new List<string>();
            public readonly List<string> Log = new List<string>();
            public int Writes;

            public static World Random(Random r)
            {
                var w = new World();
                for (int i = 0; i < Slots; i++)
                    w.Opened[i] = w.Live[i] = w.DurableChest[i] = "";
                int keys = r.Next(2, 9);
                for (int i = 0; i < keys; i++)
                {
                    string k = "k" + i;
                    int slot = r.Next(0, Slots);
                    if (r.Next(2) == 0 && string.IsNullOrEmpty(w.Opened[slot]))
                        w.Opened[slot] = k;
                    else
                        w.Inv.Add(k);
                }
                // keys that found no slot stay in the inventory; slots hold each key once
                for (int i = 0; i < Slots; i++)
                {
                    w.DurableChest[i] = w.Opened[i] ?? "";
                    w.Live[i] = w.Opened[i] ?? "";
                }
                w.DurableChar = new HashSet<string>(w.Inv);
                w.InvAtOpen = new HashSet<string>(w.Inv);
                return w;
            }

            public void RandomWindow(Random r)
            {
                int ops = r.Next(0, 9);
                for (int i = 0; i < ops; i++)
                {
                    switch (r.Next(4))
                    {
                        case 0: // withdraw
                        {
                            int j = r.Next(Slots);
                            if (!string.IsNullOrEmpty(Live[j])) { Inv.Add(Live[j]); Live[j] = ""; }
                            break;
                        }
                        case 1: // deposit
                        {
                            if (Inv.Count == 0) break;
                            string k = Inv.ElementAt(r.Next(Inv.Count));
                            var free = Enumerable.Range(0, Slots).Where(s => string.IsNullOrEmpty(Live[s])).ToList();
                            if (free.Count == 0) break;
                            Inv.Remove(k);
                            Live[free[r.Next(free.Count)]] = k;
                            break;
                        }
                        case 2: // rearrange inside the window
                        {
                            int a = r.Next(Slots), b = r.Next(Slots);
                            string t = Live[a]; Live[a] = Live[b]; Live[b] = t;
                            break;
                        }
                        default: // an autosave while the window is open: the inventory section is NOT written (the fence), nothing durable changes
                            break;
                    }
                }
            }

            public void Check(string where)
            {
                Writes++;
                foreach (string k in DurableChar)
                    if (DurableChest.Contains(k))
                        Violations.Add($"DUPLICATE of {k} after {where}: chest [{string.Join(",", DurableChest)}] char [{string.Join(",", DurableChar.OrderBy(x => x))}]");
            }

            public int Universe => Opened.Count(x => !string.IsNullOrEmpty(x)) + InvAtOpen.Count;

            public int Present => DurableChest.Count(x => !string.IsNullOrEmpty(x)) + DurableChar.Count;
        }

        public sealed class Faults
        {
            public bool FailFenced, FailFinal, FailWriteBack;
        }

        /// <summary>Closes the window of <paramref name="w"/> the way HousingDirector.Chests.cs does; the durable stores change only through the steps the machine asks for.</summary>
        private static void Close(World w, Commit outcome, Faults f)
        {
            var plan = new ChestSettlement(w.Opened, w.Live) { Mutation = MutantPlan };
            ChestAction a = plan.Begin();
            bool waited = false;
            for (int guard = 0; guard < 12; guard++)
            {
                switch (a)
                {
                    case ChestAction.Nothing:
                        return;
                    case ChestAction.WriteFenced:
                    {
                        bool ok = !f.FailFenced;
                        if (ok)
                        {
                            w.DurableChest = ChestFence.Fenced(w.Opened, w.Live);
                            w.Check("the fenced image was written");
                        }
                        a = plan.WriteDone(ok);
                        break;
                    }
                    case ChestAction.CommitCharacter:
                        switch (outcome)
                        {
                            case Commit.Committed:
                                w.DurableChar = new HashSet<string>(w.Inv);
                                w.Check("the character was committed");
                                a = plan.Decided(ValueMoveEnd.Stored);
                                break;
                            case Commit.NotCommitted:
                                a = plan.Decided(ValueMoveEnd.NotStored);
                                break;
                            case Commit.UnknownStored:
                                w.DurableChar = new HashSet<string>(w.Inv);   // it WAS stored; nobody knows yet
                                w.Check("the character was committed (unknown to the caller)");
                                a = plan.CommitDone(ValueMoveStatus.Unknown);
                                break;
                            default:
                                a = plan.CommitDone(ValueMoveStatus.Unknown);
                                break;
                        }
                        break;
                    case ChestAction.Wait:
                        Assert.IsFalse(waited, "waits once");
                        waited = true;
                        // the session layer decides later (Pump)
                        a = plan.Decided(outcome == Commit.UnknownStored ? ValueMoveEnd.Stored : outcome == Commit.UnknownNotStored ? ValueMoveEnd.NotStored : ValueMoveEnd.Unknowable);
                        break;
                    case ChestAction.WriteFinal:
                    {
                        bool ok = !f.FailFinal;
                        if (ok)
                        {
                            w.DurableChest = (string[])w.Live.Clone();
                            w.Check("the final image was written");
                        }
                        a = plan.WriteDone(ok);
                        break;
                    }
                    case ChestAction.RevertAll:
                        // memory goes back to what it was when the window opened; the durable chest is written back (best effort) when the fenced image was durable
                        w.Inv = new HashSet<string>(w.InvAtOpen);
                        w.Live = (string[])w.Opened.Clone();
                        if (plan.DurableIsFenced && !f.FailWriteBack)
                        {
                            w.DurableChest = (string[])w.Opened.Clone();
                            w.Check("the chest was written back after an undone window");
                        }
                        return;
                    case ChestAction.DoneDepositsLost:
                        // memory follows what is durable: the deposits are given up
                        w.Live = ChestFence.Fenced(w.Opened, w.Live);
                        return;
                    default:
                        return; // Done
                }
            }
            Assert.Fail("the machine did not end");
        }

        /// <summary>One random scenario; returns the violations (empty = safe).</summary>
        private static List<string> Scenario(int seed, Commit outcome, Faults f, bool afterAutosave = true)
        {
            var r = new Random(seed);
            World w = World.Random(r);
            w.RandomWindow(r);
            Close(w, outcome, f);
            if (afterAutosave && outcome != Commit.UnknownUnknowable)
            {
                // the ordinary autosave that follows: the inventory is written again (the fence is gone)
                w.DurableChar = new HashSet<string>(w.Inv);
                w.Check("the next autosave");
            }
            return w.Violations;
        }

        private static IEnumerable<(Commit, Faults)> AllCases()
        {
            foreach (Commit c in Enum.GetValues(typeof(Commit)))
            {
                yield return (c, new Faults());
                yield return (c, new Faults { FailFenced = true });
                yield return (c, new Faults { FailFinal = true });
                yield return (c, new Faults { FailWriteBack = true });
                yield return (c, new Faults { FailFenced = true, FailFinal = true, FailWriteBack = true });
            }
        }

        // ---------------------------------------------------------------- the pure pieces
        [Test]
        public void TheFencedImage_HoldsOnlyWhatTheWindowStillShowsUnchangedInItsSlot()
        {
            string[] opened = { "a", "b", "", "c" };
            string[] live = { "a", "", "x", "c2" };   // b withdrawn, x deposited, c changed (a partial take)
            string[] fenced = ChestFence.Fenced(opened, live);
            CollectionAssert.AreEqual(new[] { "a", "", "", "" }, fenced);
            ChestFence.Delta d = ChestFence.Compare(opened, live);
            Assert.IsTrue(d.Withdrawals);
            Assert.IsTrue(d.Deposits);
        }

        [Test]
        public void TheFencedImage_IsAlwaysASubsetOfTheOpenedImage_AndNeverContainsADeposit()
        {
            var r = new Random(20240601);
            Console.WriteLine("seed 20240601");
            for (int i = 0; i < 5000; i++)
            {
                int n = r.Next(1, 9);
                var opened = Enumerable.Range(0, n).Select(_ => r.Next(3) == 0 ? "" : "s" + r.Next(5)).ToArray();
                var live = Enumerable.Range(0, n).Select(_ => r.Next(3) == 0 ? "" : "s" + r.Next(5)).ToArray();
                string[] fenced = ChestFence.Fenced(opened, live);
                for (int j = 0; j < n; j++)
                {
                    Assert.IsTrue(fenced[j] == "" || fenced[j] == opened[j], "slot " + j + " holds a stack that was not in the chest when it opened");
                    Assert.IsTrue(fenced[j] == "" || live[j] == opened[j], "slot " + j + " holds a stack the window changed");
                }
                // idempotent: an unchanged window fences to itself
                CollectionAssert.AreEqual(opened.Select(x => x ?? "").ToArray(), ChestFence.Fenced(opened, opened));
            }
        }

        [Test]
        public void ADeltaOfNothing_NeedsNoSteps_AndWithdrawalsOnlyNeedOneWrite()
        {
            Assert.AreEqual(ChestAction.Nothing, new ChestSettlement(new[] { "a" }, new[] { "a" }).Begin());
            var w = new ChestSettlement(new[] { "a", "b" }, new[] { "a", "" });
            Assert.AreEqual(ChestAction.WriteFenced, w.Begin());
            Assert.AreEqual(ChestAction.Done, w.WriteDone(true), "no character commit is part of a pure withdrawal: the fenced image IS the final image");
            var failed = new ChestSettlement(new[] { "a", "b" }, new[] { "a", "" });
            failed.Begin();
            Assert.AreEqual(ChestAction.RevertAll, failed.WriteDone(false), "nothing durable changed: the window is undone");
            Assert.IsFalse(failed.DurableIsFenced);
        }

        [Test]
        public void ADeposit_CommitsTheCharacterFirst_ThenWritesTheChest()
        {
            var s = new ChestSettlement(new[] { "" }, new[] { "x" });
            Assert.AreEqual(ChestAction.CommitCharacter, s.Begin());
            Assert.AreEqual(ChestAction.WriteFinal, s.Decided(ValueMoveEnd.Stored));
            Assert.AreEqual(ChestAction.Done, s.WriteDone(true));
        }

        [Test]
        public void AMixedWindow_WritesTheFence_ThenCommits_ThenWritesTheFinalImage()
        {
            var s = new ChestSettlement(new[] { "a", "" }, new[] { "", "x" });
            Assert.AreEqual(ChestAction.WriteFenced, s.Begin());
            Assert.AreEqual(ChestAction.CommitCharacter, s.WriteDone(true));
            Assert.IsTrue(s.DurableIsFenced);
            Assert.AreEqual(ChestAction.Wait, s.CommitDone(ValueMoveStatus.Unknown));
            Assert.AreEqual(ChestAction.WriteFinal, s.Decided(ValueMoveEnd.Stored));
            Assert.AreEqual(ChestAction.Done, s.WriteDone(true));
        }

        [Test]
        public void AnUnknowableCommit_GivesTheDepositsUp_NeverWritesThem()
        {
            var s = new ChestSettlement(new[] { "" }, new[] { "x" });
            s.Begin();
            s.CommitDone(ValueMoveStatus.Unknown);
            Assert.AreEqual(ChestAction.DoneDepositsLost, s.Decided(ValueMoveEnd.Unknowable));
            Assert.AreEqual(ChestAction.DoneDepositsLost, s.Decided(ValueMoveEnd.Stored), "decided once: a later answer changes nothing");
        }

        [Test]
        public void ACommitThatIsNotStored_UndoesTheWindow()
        {
            var s = new ChestSettlement(new[] { "" }, new[] { "x" });
            s.Begin();
            Assert.AreEqual(ChestAction.RevertAll, s.CommitDone(ValueMoveStatus.NotCommitted));
            Assert.AreEqual(ChestAction.RevertAll, s.Decided(ValueMoveEnd.Stored), "too late: it is undone");
        }

        // ---------------------------------------------------------------- crash safety over random windows
        [Test]
        public void EveryCrashPoint_NeverLeavesAStackInBothDurableStores()
        {
            const int baseSeed = 7_000_000;
            Console.WriteLine("chest simulation base seed " + baseSeed);
            int runs = 0;
            foreach ((Commit c, Faults f) in AllCases())
                for (int i = 0; i < 1500; i++)
                {
                    List<string> v = Scenario(baseSeed + i, c, f);
                    runs++;
                    Assert.IsEmpty(v, $"seed {baseSeed + i} outcome {c} faults [{f.FailFenced},{f.FailFinal},{f.FailWriteBack}]: {string.Join(" | ", v)}");
                }
            Console.WriteLine("chest simulation scenarios: " + runs);
        }

        [Test]
        public void WhenEverythingSucceeds_NoStackIsLostOrDuplicated()
        {
            for (int i = 0; i < 3000; i++)
            {
                var r = new Random(9_000_000 + i);
                World w = World.Random(r);
                int universe = w.Universe;
                w.RandomWindow(r);
                Close(w, Commit.Committed, new Faults());
                w.DurableChar = new HashSet<string>(w.Inv);
                w.Check("autosave");
                Assert.IsEmpty(w.Violations, "seed " + (9_000_000 + i));
                Assert.AreEqual(universe, w.Present, "seed " + (9_000_000 + i) + ": every stack is in exactly one durable store");
            }
        }

        [Test]
        public void WhenTheCommitIsNotStored_BothStoresAreExactlyWhatTheyWereBeforeTheWindow()
        {
            for (int i = 0; i < 3000; i++)
            {
                var r = new Random(9_500_000 + i);
                World w = World.Random(r);
                string[] chest0 = (string[])w.DurableChest.Clone();
                var char0 = new HashSet<string>(w.DurableChar);
                w.RandomWindow(r);
                bool hasDeposits = ChestFence.Compare(w.Opened, w.Live).Deposits;
                Close(w, i % 2 == 0 ? Commit.NotCommitted : Commit.UnknownNotStored, new Faults());
                w.DurableChar = new HashSet<string>(w.Inv);   // the autosave after the revert
                Assert.IsEmpty(w.Violations, "seed " + (9_500_000 + i));
                if (!hasDeposits)
                    continue; // a window that only took stacks out has no character commit to refuse: the chest write IS the settlement (the stacks are in the character's inventory)
                CollectionAssert.AreEqual(chest0, w.DurableChest, "seed " + (9_500_000 + i));
                Assert.IsTrue(char0.SetEquals(w.DurableChar), "seed " + (9_500_000 + i));
            }
        }

        // ---------------------------------------------------------------- mutants: the order broken on purpose must be caught
        private static int FirstViolatingSeed(Func<int, (Commit, Faults)?> pick, out string what)
        {
            what = null;
            foreach ((Commit c, Faults f) in AllCases())
                for (int i = 0; i < 1500; i++)
                {
                    List<string> v = Scenario(7_000_000 + i, c, f);
                    if (v.Count > 0)
                    {
                        what = v[0];
                        return 7_000_000 + i;
                    }
                }
            return -1;
        }

        [TestCase(ChestFence.Mutations.FenceIsLive, ChestSettlement.Mutations.None)]
        [TestCase(ChestFence.Mutations.FenceIsOpened, ChestSettlement.Mutations.None)]
        [TestCase(ChestFence.Mutations.None, ChestSettlement.Mutations.ChestBeforeCharacter)]
        [TestCase(ChestFence.Mutations.None, ChestSettlement.Mutations.CharacterBeforeFence)]
        [TestCase(ChestFence.Mutations.None, ChestSettlement.Mutations.UnknownIsStored)]
        public void Mutant_TheOrderBrokenOnPurpose_IsCaught(ChestFence.Mutations fence, ChestSettlement.Mutations plan)
        {
            // the machine reads its mutation through a static knob in this test only
            ChestFence.Mutation = fence;
            MutantPlan = plan;
            try
            {
                int seed = FirstViolatingSeed(null, out string what);
                Assert.GreaterOrEqual(seed, 0, $"the mutant {fence}/{plan} was NOT caught: no scenario found a duplicate");
                Console.WriteLine($"mutant {fence}/{plan} caught at seed {seed}: {what}");
            }
            finally
            {
                ChestFence.Mutation = ChestFence.Mutations.None;
                MutantPlan = ChestSettlement.Mutations.None;
            }
        }

        [Test]
        public void TheRealOrder_IsNotCaught_ByTheSameSearch()
        {
            ChestFence.Mutation = ChestFence.Mutations.None;
            MutantPlan = ChestSettlement.Mutations.None;
            Assert.AreEqual(-1, FirstViolatingSeed(null, out string what), what);
        }

        private static ChestSettlement.Mutations MutantPlan;
    }
}
#endif
