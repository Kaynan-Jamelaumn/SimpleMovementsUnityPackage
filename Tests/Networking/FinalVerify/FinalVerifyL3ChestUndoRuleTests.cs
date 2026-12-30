#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System.Collections.Generic;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    // FINAL VERIFY, LENS 3 (value fix): the pure rule that decides how a refused / not-stored chest window is undone on the character's side (ChestUndo). The real HousingDirector code needs Unity; this is the rule it uses.
    public class Verify_L3ChestUndoRule
    {
        private static Dictionary<string, int> Counts(params (string item, int n)[] stacks)
        {
            var d = new Dictionary<string, int>();
            foreach (var s in stacks) d[s.item] = (d.TryGetValue(s.item, out int c) ? c : 0) + s.n;
            return d;
        }

        private static List<KeyValuePair<string, int>> Stacks(params (string item, int n)[] stacks)
        {
            var l = new List<KeyValuePair<string, int>>();
            foreach (var s in stacks) l.Add(new KeyValuePair<string, int>(s.item, s.n));
            return l;
        }

        [Test]
        public void Verify_ASwapOfTwoStacksOfTheSameItem_IsProvenExact_SoThePictureIsUsed()
        {
            // withdraw the pristine sword, deposit the worn one: per item nothing changed, and the picture is the exact undo (the per-item count could not tell the swords apart)
            Assert.IsTrue(ChestUndo.BagIsWhatTheWindowMade(Counts(("sword", 1)), Counts(("sword", 1)), Stacks(("sword", 1)), Stacks(("sword", 1))));
            Assert.AreEqual(0, ChestUndo.Net(Stacks(("sword", 1)), Stacks(("sword", 1))).Count, "the per-item net is zero: it cannot undo this window, the picture must");
        }

        [Test]
        public void Verify_AWithdrawal_IsProvenExactWhenTheBagGainedExactlyIt()
        {
            Assert.IsTrue(ChestUndo.BagIsWhatTheWindowMade(Counts(("herb", 2)), Counts(("herb", 7)), Stacks(("herb", 10)), Stacks(("herb", 5))));
            Assert.AreEqual(5, ChestUndo.Net(Stacks(("herb", 10)), Stacks(("herb", 5)))["herb"]);
        }

        [Test]
        public void Verify_ADepositAndAWithdrawalOfDifferentItems_AreBothAccounted()
        {
            Assert.IsTrue(ChestUndo.BagIsWhatTheWindowMade(Counts(("a", 3)), Counts(("b", 4)), Stacks(("b", 4)), Stacks(("a", 3))));
        }

        [Test]
        public void Verify_ADrunkPotionMeanwhile_IsNotExact_SoThePictureIsNotUsed()
        {
            // the bag held 2 potions, the window moved nothing of them, one was drunk: the picture would resurrect it (a duplicate)
            Assert.IsFalse(ChestUndo.BagIsWhatTheWindowMade(Counts(("potion", 2), ("sword", 1)), Counts(("potion", 1)), Stacks(("sword", 1)), Stacks(("sword", 1))));
            // ... and an item received meanwhile (crafted, looted) would be destroyed by the picture
            Assert.IsFalse(ChestUndo.BagIsWhatTheWindowMade(Counts(("sword", 1)), Counts(("sword", 1), ("gem", 1)), Stacks(("sword", 1)), Stacks(("sword", 1))));
        }

        [Test]
        public void Verify_ACountThatIsMissingOrNegative_IsNeverExact()
        {
            Assert.IsFalse(ChestUndo.BagIsWhatTheWindowMade(null, Counts(), Stacks(), Stacks()));
            Assert.IsFalse(ChestUndo.BagIsWhatTheWindowMade(Counts(), null, Stacks(), Stacks()));
            // more left the bag into the chest than the bag ever held: impossible, never "exact"
            Assert.IsFalse(ChestUndo.BagIsWhatTheWindowMade(Counts(("a", 1)), Counts(), Stacks(), Stacks(("a", 5))));
        }

        [Test]
        public void Verify_EmptyKeysAndEmptyStacks_AreIgnored()
        {
            Assert.IsTrue(ChestUndo.BagIsWhatTheWindowMade(Counts(), Counts(), Stacks(("", 3), ("x", 0)), Stacks(("x", -2))));
        }
    }
}
#endif
