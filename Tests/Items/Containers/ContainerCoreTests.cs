#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace ContainerSystem.Tests
{
    /// <summary>
    /// Edit Mode tests of the container core: the definition text (one spelling, strict reading, the id as its hash), packing by the
    /// rules (kinds, size, weight, room, containers inside containers), merging stacks without mixing their units' values, taking out
    /// and putting back what found no room, and the spoiling clock (nothing stops spoiling by being packed, nothing ages twice).
    /// Plain rules: no scene, no assets.
    /// </summary>
    public class ContainerCoreTests
    {
        private static ContainerRules Sack() => new ContainerRules { Slots = 4, MaxLoadMg = 10_000_000, Kinds = ContainerKinds.Everything, MaxLevels = 2 };

        private static ContainerItemFacts Item(string id, int count, long unitMg = 100_000, int stackMax = 20, bool perUnit = false, ContainerKinds kind = ContainerKinds.Materials,
            int w = 1, int h = 1, int levels = 0, long priceMilli = 1000) =>
            new ContainerItemFacts { ItemId = id, Count = count, UnitMg = unitMg, UnitPriceMilli = priceMilli, StackMax = stackMax, PerUnitValues = perUnit, Kind = kind, GridWidth = w, GridHeight = h, Levels = levels };

        private static ContainerContents Empty(string baseId = "sack-guid") => new ContainerContents { BaseId = baseId };

        private static ContainerContents Put(ContainerContents c, ContainerItemFacts f, IReadOnlyList<int> values = null, ContainerRules rules = null)
        {
            ContainerChange r = ContainerPacking.Put(c, rules ?? Sack(), f, values);
            Assert.IsTrue(r.Ok, r.Reason);
            return r.Contents;
        }

        // ------------------------------------------------------------------ the definition
        [Test]
        public void Encode_ThenDecode_GivesTheSameContentsAndTheSameId()
        {
            ContainerContents c = Put(Put(Empty(), Item("rope", 3)), Item("harvest:deer/haunch", 2, perUnit: true, kind: ContainerKinds.Food), new[] { 1234, -5 });
            c.AgedAt = 1_700_000_000;
            string text = c.Encode();
            Assert.IsTrue(ContainerContents.TryDecode(text, out ContainerContents back, out string problem), problem);
            Assert.AreEqual(text, back.Encode());
            Assert.AreEqual(c.Id(), back.Id());
            Assert.AreEqual(2, back.Entries.Count);
            CollectionAssert.AreEqual(new[] { 1234, -5 }, back.Entries[1].Values);
            Assert.AreEqual(1_700_000_000, back.AgedAt);
        }

        [Test]
        public void Id_IsTheHashOfTheText_AndChangesWithAnyContent()
        {
            ContainerContents a = Put(Empty(), Item("rope", 3));
            ContainerContents b = Put(Empty(), Item("rope", 4));
            ContainerContents a2 = Put(Empty(), Item("rope", 3));
            Assert.AreEqual(a.Id(), a2.Id(), "the same contents are the same item on every machine");
            Assert.AreNotEqual(a.Id(), b.Id());
            Assert.IsTrue(ContainerContents.IsContainerId(a.Id()));
            Assert.AreEqual(ContainerLimits.IdPrefix.Length + 32, a.Id().Length);
            Assert.LessOrEqual(a.Id().Length, ContainerLimits.MaxIdLength, "the id must travel where any item id goes");
            Assert.AreEqual(a.Id(), ContainerContents.IdOf(a.Encode()));
        }

        [Test]
        public void Ids_WithOddCharacters_AreEscapedOnce_AndReadBack()
        {
            string odd = "weird id;with spaces\nand %percent é";
            ContainerContents c = Put(Empty("base with space"), Item(odd.Substring(0, Math.Min(odd.Length, 60)), 1));
            string text = c.Encode();
            Assert.IsFalse(text.Contains("with spaces"), "spaces would break the line format");
            Assert.IsTrue(ContainerContents.TryDecode(text, out ContainerContents back, out string problem), problem);
            Assert.AreEqual(c.Entries[0].ItemId, back.Entries[0].ItemId);
            Assert.AreEqual("base with space", back.BaseId);
        }

        [Test]
        public void Decode_RefusesEverythingThatIsNotExactlyACanonicalDefinition()
        {
            string good = Put(Empty(), Item("rope", 3)).Encode();
            Assert.IsTrue(ContainerContents.TryDecode(good, out _, out _));
            string[] bad =
            {
                null, "", "SMBOX 2\nbase x\naged 0\ne rope 1 1 1 -",
                good + "\n",                                    // trailing line
                good.Replace("aged 0", "aged 00"),              // another spelling of the same number
                good.Replace("aged 0", "aged -1"),
                good.Replace("e rope 3", "e rope 0"),           // no units
                good.Replace("e rope 3", "e rope -3"),
                good.Replace("e rope 3", "e rope 3 "),          // extra field
                good.Replace("base sack-guid", "base "),        // no base
                good.Replace("base sack-guid", "base sack%2Dguid"), // escaped where it need not be
                good.Replace("base sack-guid", "base sack%2dguid"), // lower-case escape
                good.Replace("base sack-guid", "base " + ContainerContents.IdOf("x")), // a container as the base
                "SMBOX 1\nbase sack-guid\naged 0",              // empty contents have no definition
                good.Replace(" -", " 1,,2"),
                good.Replace(" -", " +1"),
            };
            foreach (string t in bad)
                Assert.IsFalse(ContainerContents.TryDecode(t, out _, out _), "accepted: " + (t ?? "(null)").Replace("\n", "\\n"));
        }

        [Test]
        public void Decode_RefusesDefinitionsOverTheLimits()
        {
            var c = Empty();
            for (int i = 0; i <= ContainerLimits.MaxEntries; i++)
                c.Entries.Add(new ContainerEntry { ItemId = "i" + i, Count = 1 });
            Assert.IsFalse(ContainerContents.TryDecode(c.Encode(), out _, out string why));
            StringAssert.Contains("too many", why);

            var v = Empty();
            v.Entries.Add(new ContainerEntry { ItemId = "x", Count = 1, Values = Enumerable.Range(0, ContainerLimits.MaxValuesPerEntry + 1).ToList() });
            Assert.IsFalse(ContainerContents.TryDecode(v.Encode(), out _, out _));

            var longId = Empty();
            longId.Entries.Add(new ContainerEntry { ItemId = new string('a', ContainerLimits.MaxIdLength + 1), Count = 1 });
            Assert.IsFalse(ContainerContents.TryDecode(longId.Encode(), out _, out _));
        }

        [Test]
        public void Decode_SurvivesRandomGarbage()
        {
            var rnd = new Random(1234);
            string good = Put(Put(Empty(), Item("rope", 3)), Item("arrow", 9, kind: ContainerKinds.Ammunition), new[] { 1, 2 }).Encode();
            for (int i = 0; i < 2000; i++)
            {
                char[] t = good.ToCharArray();
                int edits = 1 + rnd.Next(4);
                for (int k = 0; k < edits; k++)
                    t[rnd.Next(t.Length)] = (char)rnd.Next(0, 128);
                string s = new string(t);
                if (ContainerContents.TryDecode(s, out ContainerContents back, out _))
                    Assert.AreEqual(s, back.Encode(), "whatever is accepted is canonical");
            }
        }

        // ------------------------------------------------------------------ packing rules
        [Test]
        public void Kinds_Size_AndWeight_AreEnforced()
        {
            var quiver = new ContainerRules { Slots = 2, Kinds = ContainerKinds.Ammunition, MaxItemWidth = 1, MaxItemHeight = 3, MaxLevels = 1 };
            Assert.IsTrue(ContainerPacking.Put(Empty(), quiver, Item("arrow", 20, kind: ContainerKinds.Ammunition, w: 1, h: 3), null).Ok);
            Assert.IsTrue(ContainerPacking.Put(Empty(), quiver, Item("bolt", 20, kind: ContainerKinds.Ammunition, w: 3, h: 1), null).Ok, "turned sideways it fits");
            StringAssert.Contains("does not go", ContainerPacking.Put(Empty(), quiver, Item("bread", 1, kind: ContainerKinds.Food), null).Reason);
            StringAssert.Contains("too big", ContainerPacking.Put(Empty(), quiver, Item("javelin", 1, kind: ContainerKinds.Ammunition, w: 1, h: 4), null).Reason);

            var purse = new ContainerRules { Slots = 8, MaxLoadMg = 500_000 };
            Assert.IsTrue(ContainerPacking.Put(Empty(), purse, Item("coin", 50, unitMg: 10_000), null).Ok); // 0.5 kg exactly
            StringAssert.Contains("too heavy", ContainerPacking.Put(Empty(), purse, Item("coin", 51, unitMg: 10_000), null).Reason);
            ContainerContents half = Put(Empty(), Item("coin", 30, unitMg: 10_000), rules: purse);
            StringAssert.Contains("too heavy", ContainerPacking.Put(half, purse, Item("ring", 1, unitMg: 300_000, stackMax: 1), null).Reason, "what is in it counts");
        }

        [Test]
        public void Room_CountsStacks_AndARefusedPutChangesNothing()
        {
            var two = new ContainerRules { Slots = 2 };
            ContainerContents c = Put(Put(Empty(), Item("a", 1, stackMax: 1), rules: two), Item("b", 1, stackMax: 1), rules: two);
            string before = c.Encode();
            ContainerChange r = ContainerPacking.Put(c, two, Item("c", 1, stackMax: 1), null);
            Assert.IsFalse(r.Ok);
            StringAssert.Contains("no room", r.Reason);
            Assert.AreEqual(before, c.Encode(), "the contents given are never changed");
        }

        [Test]
        public void Containers_InsideContainers_AreBoundedByLevels()
        {
            var pouch = new ContainerRules { Slots = 4, MaxLevels = 1 };
            var backpack = new ContainerRules { Slots = 8, MaxLevels = 2 };
            var chestBox = new ContainerRules { Slots = 8, MaxLevels = 3 };
            StringAssert.Contains("does not take other containers", ContainerPacking.Put(Empty(), pouch, Item("pouch", 1, stackMax: 1, levels: 1), null).Reason);
            Assert.IsTrue(ContainerPacking.Put(Empty(), backpack, Item("pouch", 1, stackMax: 1, levels: 1), null).Ok, "a flat pouch goes in a backpack");
            StringAssert.Contains("inside one another", ContainerPacking.Put(Empty(), backpack, Item("bag-with-pouch", 1, stackMax: 1, levels: 2), null).Reason);
            Assert.IsTrue(ContainerPacking.Put(Empty(), chestBox, Item("bag-with-pouch", 1, stackMax: 1, levels: 2), null).Ok);
            var silly = new ContainerRules { Slots = 8, MaxLevels = 99 };
            StringAssert.Contains("inside one another", ContainerPacking.Put(Empty(), silly, Item("deep", 1, stackMax: 1, levels: 3), null).Reason, "never deeper than the hard limit");
        }

        [Test]
        public void Levels_AreOneAboveTheDeepestPackedContainer()
        {
            ContainerContents flat = Put(Empty(), Item("rope", 2));
            Assert.AreEqual(1, ContainerPacking.Levels(flat, id => 0));
            ContainerContents withPouch = Put(flat, Item("pouch", 1, stackMax: 1, levels: 1));
            Assert.AreEqual(2, ContainerPacking.Levels(withPouch, id => id == "pouch" ? 1 : 0));
        }

        // ------------------------------------------------------------------ stacks and their values
        [Test]
        public void PlainStacks_MergeUpToTheirLimit_ThenStartNewStacks()
        {
            ContainerContents c = Put(Empty(), Item("arrow", 15, stackMax: 20));
            c = Put(c, Item("arrow", 10, stackMax: 20));
            Assert.AreEqual(2, c.Entries.Count);
            Assert.AreEqual(20, c.Entries[0].Count);
            Assert.AreEqual(5, c.Entries[1].Count);
            Assert.AreEqual(25, c.UnitCount);
        }

        [Test]
        public void UnitsWithValues_MergeSideBySide_OnlyWhenEveryUnitHasOne()
        {
            ContainerContents c = Put(Empty(), Item("harvest:deer/liver", 2, perUnit: true, kind: ContainerKinds.Food), new[] { 11, 12 });
            c = Put(c, Item("harvest:deer/liver", 3, perUnit: true, kind: ContainerKinds.Food), new[] { 21, 22, 23 });
            Assert.AreEqual(1, c.Entries.Count);
            CollectionAssert.AreEqual(new[] { 11, 12, 21, 22, 23 }, c.Entries[0].Values);
            // a stack of a tool whose values are its uses never merges with one that has none
            ContainerContents t = Put(Empty(), Item("pick", 1, stackMax: 5), new[] { 40 });
            t = Put(t, Item("pick", 1, stackMax: 5));
            Assert.AreEqual(2, t.Entries.Count);
            CollectionAssert.AreEqual(new[] { 40 }, t.Entries[0].Values);
            Assert.AreEqual(0, t.Entries[1].Values.Count);
        }

        [Test]
        public void ValuesSplitAcrossNewStacks_KeepEachUnitsOwnValue()
        {
            var values = Enumerable.Range(100, 25).ToArray();
            ContainerContents c = Put(Empty(), Item("harvest:boar/fat", 25, stackMax: 10, perUnit: true, kind: ContainerKinds.Food), values);
            Assert.AreEqual(3, c.Entries.Count);
            CollectionAssert.AreEqual(values, c.Entries.SelectMany(e => e.Values).ToArray(), "no value lost, duplicated or reordered");
            Assert.IsTrue(c.Entries.All(e => e.Values.Count == e.Count));
        }

        // ------------------------------------------------------------------ taking out
        [Test]
        public void Take_RemovesTheWholeStack_AndPutBack_KeepsTheValuesTheInventoryDidNotUse()
        {
            ContainerContents c = Put(Put(Empty(), Item("rope", 3)), Item("harvest:deer/haunch", 4, perUnit: true, kind: ContainerKinds.Food), new[] { 1, 2, 3, 4 });
            ContainerChange t = ContainerPacking.Take(c, 1);
            Assert.IsTrue(t.Ok);
            Assert.AreEqual(1, t.Contents.Entries.Count);
            Assert.AreEqual(4, t.Taken.Count);
            // the inventory placed 1 unit (it hands values out from the end: it used 4); 3 found no room and go back with 1, 2, 3
            ContainerContents back = ContainerPacking.PutBack(t.Contents, 1, t.Taken, 3);
            Assert.AreEqual(2, back.Entries.Count);
            Assert.AreEqual(3, back.Entries[1].Count);
            CollectionAssert.AreEqual(new[] { 1, 2, 3 }, back.Entries[1].Values);
            Assert.IsFalse(ContainerPacking.Take(c, 5).Ok);
            Assert.IsFalse(ContainerPacking.Take(c, -1).Ok);
        }

        [Test]
        public void PutBack_WithFewerValuesThanUnits_KeepsWhatThePlacedUnitsDidNotUse()
        {
            // three tools, one value (the unit in use): the first placed unit takes it
            var taken = new ContainerEntry { ItemId = "pick", Count = 3, UnitMg = 1, UnitPriceMilli = 1 };
            taken.Values.Add(7);
            ContainerContents none = Empty();
            ContainerContents afterOne = ContainerPacking.PutBack(none, 0, taken, 2);
            Assert.AreEqual(2, afterOne.Entries[0].Count);
            CollectionAssert.IsEmpty(afterOne.Entries[0].Values);
            ContainerContents nonePlaced = ContainerPacking.PutBack(none, 0, taken, 3);
            Assert.AreEqual(3, nonePlaced.Entries[0].Count);
            CollectionAssert.AreEqual(new[] { 7 }, nonePlaced.Entries[0].Values);
            Assert.AreSame(none, ContainerPacking.PutBack(none, 0, taken, 0), "nothing left: nothing changes");
        }

        [Test]
        public void PutMost_TakesWhatTheWeightLeftAllows_AndTheRestStaysOut()
        {
            // room for 10 000 000 mg: five units of 3 000 000 mg would weigh 15 000 000, three weigh 9 000 000
            ContainerChange r = ContainerPacking.PutMost(Empty(), Sack(), Item("ingot", 5, unitMg: 3_000_000), n => null);
            Assert.IsTrue(r.Ok, r.Reason);
            Assert.AreEqual(3, r.Placed);
            Assert.AreEqual(3, r.Contents.UnitCount);
            Assert.AreEqual(9_000_000, r.Contents.ContentsMg);
        }

        [Test]
        public void PutMost_FillsTheOpenStack_WhenNoSlotIsLeft()
        {
            var one = new ContainerRules { Slots = 1, Kinds = ContainerKinds.Everything, MaxLevels = 2 };
            ContainerContents c = Put(Empty(), Item("arrow", 7, stackMax: 10), rules: one);
            ContainerChange r = ContainerPacking.PutMost(c, one, Item("arrow", 5, stackMax: 10), n => null);
            Assert.IsTrue(r.Ok, r.Reason);
            Assert.AreEqual(3, r.Placed, "the stack inside had room for three");
            Assert.AreEqual(1, r.Contents.Entries.Count);
            Assert.AreEqual(10, r.Contents.Entries[0].Count);
            Assert.AreEqual(7, c.Entries[0].Count, "what it was given is not changed");
        }

        [Test]
        public void MaxUnits_CountsEveryUnit_AndPutMostStopsThere()
        {
            var quiver = new ContainerRules { Slots = 2, MaxUnits = 24, Kinds = ContainerKinds.Ammunition, MaxLevels = 1 };
            ContainerChange first = ContainerPacking.PutMost(Empty(), quiver, Item("arrow", 40, stackMax: 50, kind: ContainerKinds.Ammunition), n => null);
            Assert.IsTrue(first.Ok, first.Reason);
            Assert.AreEqual(24, first.Placed);
            ContainerChange more = ContainerPacking.Put(first.Contents, quiver, Item("bolt", 1, kind: ContainerKinds.Ammunition), null);
            Assert.IsFalse(more.Ok, "full by count even with a stack free");
            StringAssert.Contains("no room", more.Reason);
        }

        [Test]
        public void PutMost_WithValues_PacksTheValuesOfTheUnitsThatWent()
        {
            int[] stackValues = { 10, 20, 30, 40, 50 };
            var asked = new List<int>();
            IReadOnlyList<int> ValuesFor(int n)
            {
                asked.Add(n);
                return stackValues.Skip(stackValues.Length - n).ToArray(); // the units that leave a stack: the last ones
            }
            ContainerChange r = ContainerPacking.PutMost(Empty(), Sack(), Item("haunch", 5, unitMg: 4_000_000, perUnit: true, kind: ContainerKinds.Food), ValuesFor);
            Assert.IsTrue(r.Ok, r.Reason);
            Assert.AreEqual(2, r.Placed);
            CollectionAssert.AreEqual(new[] { 40, 50 }, r.Contents.Entries[0].Values);
            Assert.Contains(5, asked, "the whole stack is tried first");
        }

        [Test]
        public void PutMost_WhenNotEvenOneFits_RefusesWithTheReason_AndOtherRulesStillRefuseFirst()
        {
            ContainerChange heavy = ContainerPacking.PutMost(Empty(), Sack(), Item("anvil", 3, unitMg: 11_000_000), n => null);
            Assert.IsFalse(heavy.Ok);
            StringAssert.Contains("heavy", heavy.Reason);
            var ammoOnly = new ContainerRules { Slots = 2, Kinds = ContainerKinds.Ammunition, MaxLevels = 1 };
            ContainerChange kind = ContainerPacking.PutMost(Empty(), ammoOnly, Item("rope", 3), n => null);
            Assert.IsFalse(kind.Ok);
            StringAssert.Contains("does not go", kind.Reason);
            ContainerChange whole = ContainerPacking.PutMost(Empty(), Sack(), Item("rope", 3), n => null);
            Assert.AreEqual(3, whole.Placed, "all of it when all of it fits");
        }

        [Test]
        public void WeightAndValue_AddUp()
        {
            ContainerContents c = Put(Put(Empty(), Item("rope", 3, unitMg: 250_000, priceMilli: 2500)), Item("coin", 10, unitMg: 10_000, priceMilli: 1000));
            Assert.AreEqual(3 * 250_000 + 10 * 10_000, c.ContentsMg);
            Assert.AreEqual(3 * 2500 + 10 * 1000, c.ContentsPriceMilli);
        }

        // ------------------------------------------------------------------ spoiling
        private sealed class MeatAger : IContainerAger
        {
            public readonly List<double> Calls = new List<double>();
            public bool Spoils(string itemId) => itemId.StartsWith("harvest:", StringComparison.Ordinal);

            public bool Age(string itemId, List<int> values, int count, double seconds)
            {
                Calls.Add(seconds);
                while (values.Count < count) values.Add(0);
                for (int i = 0; i < values.Count; i++) values[i] += (int)seconds;
                return seconds > 0;
            }
        }

        [Test]
        public void TheClock_StartsWithTheFirstSpoilingThing_AndStopsWhenNoneIsLeft()
        {
            var ager = new MeatAger();
            ContainerContents rope = ContainerPacking.AgeTo(Put(Empty(), Item("rope", 1)), 1000, ager);
            Assert.AreEqual(0, rope.AgedAt, "rope does not spoil: no clock, so the same rope packed at any time is the same item");
            ContainerContents meat = ContainerPacking.AgeTo(Put(rope, Item("harvest:deer/haunch", 1, perUnit: true, kind: ContainerKinds.Food), new[] { 0 }), 1000, ager);
            Assert.AreEqual(1000, meat.AgedAt);
            Assert.AreEqual(0, ager.Calls.Count, "nothing aged yet: it went in now");
            ContainerChange taken = ContainerPacking.Take(meat, 1);
            Assert.AreEqual(0, ContainerPacking.AgeTo(taken.Contents, 5000, ager).AgedAt);
        }

        [Test]
        public void PackedFood_AgesByTheWholeTimeAway_Once()
        {
            var ager = new MeatAger();
            ContainerContents c = ContainerPacking.AgeTo(Put(Empty(), Item("harvest:deer/haunch", 2, perUnit: true, kind: ContainerKinds.Food), new[] { 0, 0 }), 1000, ager);
            ContainerContents later = ContainerPacking.AgeTo(c, 1000 + 7 * 24 * 3600, ager);
            CollectionAssert.AreEqual(new[] { 7 * 24 * 3600, 7 * 24 * 3600 }, later.Entries[0].Values, "a week in a sack is a week");
            Assert.AreEqual(1000 + 7 * 24 * 3600, later.AgedAt);
            ContainerContents again = ContainerPacking.AgeTo(later, 1000 + 7 * 24 * 3600, ager);
            CollectionAssert.AreEqual(later.Entries[0].Values, again.Entries[0].Values, "the same moment never ages twice");
            ContainerContents backwards = ContainerPacking.AgeTo(later, 500, ager);
            Assert.AreEqual(later.AgedAt, backwards.AgedAt, "a clock that went back ages nothing and keeps the mark");
            CollectionAssert.AreEqual(later.Entries[0].Values, backwards.Entries[0].Values);
        }

        [Test]
        public void AgeTo_NeverChangesWhatItWasGiven()
        {
            var ager = new MeatAger();
            ContainerContents c = ContainerPacking.AgeTo(Put(Empty(), Item("harvest:deer/haunch", 1, perUnit: true, kind: ContainerKinds.Food), new[] { 5 }), 10, ager);
            string before = c.Encode();
            ContainerPacking.AgeTo(c, 99999, ager);
            Assert.AreEqual(before, c.Encode());
        }
    }
}
#endif
