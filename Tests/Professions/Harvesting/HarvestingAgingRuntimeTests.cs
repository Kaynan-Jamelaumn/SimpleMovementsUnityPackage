#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace HarvestingSystem.Tests
{
    /// <summary>
    /// Edit Mode tests of the Unity side of spoilage, on the built-in creatures: which items spoil and how long they keep, the
    /// kept variant of an item (its own item, made from its id), the values a piece is harvested with, aging a stack through its
    /// item asset, a character coming back after being away, and a Preserving Storage treating what lies in a chest and the
    /// menus that make one. The rules themselves (how a piece loses freshness, what treating does) are tested in
    /// <see cref="HarvestingFreshnessTests"/>; a pass of the service over a running scene is not covered here (Edit Mode runs no
    /// OnEnable, so no storage or bag is registered).
    /// </summary>
    public class HarvestingAgingRuntimeTests
    {
        private HarvestDatabase builtIn;

        [SetUp]
        public void UseBuiltInCreatures()
        {
            ClearCaches();
            builtIn = ScriptableObject.CreateInstance<HarvestDatabase>();
            HarvestDatabase.Override(builtIn);
        }

        [TearDown]
        public void Restore()
        {
            HarvestDatabase.Override(null);
            Object.DestroyImmediate(builtIn);
            ClearCaches();
        }

        private static void ClearCaches()
        {
            HarvestItems.ClearCaches();
            HarvestBodyParts.ClearCaches();
            HarvestArt.ClearCaches();
        }

        private static ItemSO Haunch(out HarvestAnatomyData bear)
        {
            bear = HarvestDefaults.Anatomy("bear");
            return HarvestItems.ItemFor(bear, bear.Material("haunch"));
        }

        // ------------------------------------------------------------------ items
        [Test]
        public void OnlyWhatSpoilsIsAgedAndAKeptPieceKeepsLonger()
        {
            HarvestSettings s = HarvestDatabase.Instance.Settings;
            HarvestTreatment salted = s.Treatment("salted");
            Assert.IsNotNull(salted);
            int kept = 0;
            foreach (HarvestAnatomyData a in HarvestDatabase.Instance.Anatomies)
            foreach (HarvestMaterial m in a.materials)
            {
                ItemSO item = HarvestItems.ItemFor(a, m);
                string id = HarvestItems.IdOf(a.id, m.id);
                Assert.AreEqual(m.spoilMinutes > 0f, HarvestAging.Spoils(item), $"{id}: only a material that spoils is aged");
                ItemSO keptItem = HarvestItems.Treated(item, "salted");
                bool canKeep = m.spoilMinutes > 0f && salted.Applies(m.kind);
                Assert.AreEqual(canKeep, keptItem != null, $"{id}: salt keeps what spoils and what it works on");
                if (!canKeep)
                    continue;
                double life = HarvestAging.LifeMinutes(item);
                Assert.Greater(life, 0.0, id);
                Assert.AreEqual(life * salted.shelfLife, HarvestAging.LifeMinutes(keptItem), life * 1e-6, $"{id}: a kept piece keeps the treatment's times longer");
                kept++;
            }
            Assert.Greater(kept, 0, "salt keeps some of the creatures' pieces");
        }

        [Test]
        public void AKeptPieceIsItsOwnItemMadeFromItsId()
        {
            ItemSO haunch = Haunch(out HarvestAnatomyData bear);
            ItemSO salted = HarvestItems.Treated(haunch, "salted");
            Assert.IsNotNull(salted);
            string id = ((IRuntimeItem)salted).RuntimeId;
            Assert.AreEqual(HarvestItems.IdOf(bear.id, "haunch", "salted"), id);
            Assert.AreEqual("harvest:bear/haunch~salted", id);
            Assert.AreSame(salted, HarvestItems.Resolve(id), "every machine makes the same item from the id");
            Assert.AreSame(salted, HarvestItems.Treated(haunch, "salted"), "one item per id");
            Assert.AreNotSame(haunch, salted, "kept and fresh pieces never share a stack");
            Assert.AreEqual("salted", HarvestItems.TreatmentOf(salted));
            Assert.AreEqual("", HarvestItems.TreatmentOf(haunch));
            Assert.IsTrue(HarvestItems.KeepsQuality(salted), "a kept piece keeps its own value too");
            Assert.AreEqual(((IHarvestedItem)haunch).MaterialId, ((IHarvestedItem)salted).MaterialId);

            Assert.IsNull(HarvestItems.Resolve("harvest:bear/haunch~no_such_treatment"));
            Assert.IsNull(HarvestItems.Treated(haunch, ""));
            ItemSO plainItem = ScriptableObject.CreateInstance<MaterialSO>();
            Assert.IsNull(HarvestItems.Treated(plainItem, "salted"), "a plain item cannot be kept");
            Object.DestroyImmediate(plainItem);
            HarvestMaterial neverSpoils = bear.materials.FirstOrDefault(m => m.spoilMinutes <= 0f);
            if (neverSpoils != null)
                Assert.IsNull(HarvestItems.Resolve(HarvestItems.IdOf(bear.id, neverSpoils.id, "salted")), "what never spoils has nothing to keep");
        }

        [Test]
        public void AKeptPieceIsPricedAndWeighedByItsTreatment()
        {
            ItemSO haunch = Haunch(out _);
            HarvestTreatment smoked = HarvestDatabase.Instance.Settings.Treatment("smoked");
            ItemSO kept = HarvestItems.Treated(haunch, "smoked");
            Assert.IsNotNull(kept);
            Assert.AreEqual(haunch.Weight * smoked.weight, kept.Weight, 0.001f);
            Assert.AreEqual(haunch.Price * smoked.value, kept.Price, 0.01f);
            StringAssert.Contains(smoked.displayName, kept.Name, "the treatment is in the name");
            ItemSO embalmed = HarvestItems.Treated(haunch, "embalmed");
            Assert.IsNotNull(embalmed);
            Assert.IsFalse(embalmed is HarvestedFoodSO, "embalming leaves nothing to eat");
        }

        // ------------------------------------------------------------------ values
        [Test]
        public void PiecesTakenFromACarcassStartWithItsFreshness()
        {
            ItemSO haunch = Haunch(out HarvestAnatomyData bear);
            List<int> codes = HarvestItems.Codes(haunch, 3, 0.8, HarvestMarks.None, 0.5);
            Assert.AreEqual(3, codes.Count);
            foreach (int c in codes)
            {
                Assert.IsTrue(HarvestItemCode.IsAged(c), "a piece that spoils keeps its freshness");
                Assert.AreEqual(30, HarvestItemCode.LevelOf(c), "half fresh");
            }

            HarvestMaterial never = bear.materials.FirstOrDefault(m => m.spoilMinutes <= 0f);
            Assert.IsNotNull(never, "the bear has parts that do not spoil");
            List<int> plain = HarvestItems.Codes(HarvestItems.ItemFor(bear, never), 2, 0.83, HarvestMarks.Cracked, 0.2);
            Assert.IsFalse(HarvestItemCode.IsAged(plain[0]), "a piece that never spoils keeps the plain value");
            Assert.AreEqual(0.83, HarvestItemCode.QualityOf(plain[0]), 0.002);

            builtIn.Settings.spoilInInventory = false;
            Assert.IsFalse(HarvestItemCode.IsAged(HarvestItems.Codes(haunch, 1, 0.8, HarvestMarks.None, 0.5)[0]),
                "with spoiling left to the carcass a piece is plain");
        }

        [Test]
        public void AgingAStackChangesItsPiecesAndMakesTheMissingOnes()
        {
            ItemSO haunch = Haunch(out HarvestAnatomyData bear);
            double life = HarvestAging.LifeMinutes(haunch);
            var codes = new List<int>(); // three pieces that were never given a value of their own
            HarvestAgeResult r = HarvestAging.Age(haunch, codes, 3, life * 0.5, 1L);
            Assert.AreEqual(3, codes.Count, "a value is made for each piece");
            Assert.AreEqual(3, r.pieces);
            foreach (int c in codes)
            {
                Assert.IsTrue(HarvestItemCode.IsAged(c));
                Assert.Less(HarvestItemCode.LevelOf(c), HarvestItemCode.Steps, "half the piece's life went by");
                Assert.Greater(HarvestItemCode.LevelOf(c), 0);
            }

            HarvestAging.Age(haunch, codes, 3, life * 5.0, 2L);
            foreach (int c in codes)
            {
                Assert.AreEqual(0, HarvestItemCode.LevelOf(c), "long past its life");
                Assert.IsTrue(HarvestItemCode.TryDecode(c, out _, out HarvestMarks marks));
                Assert.AreEqual(HarvestMarks.Spoiled, marks & HarvestMarks.Spoiled, "it has spoiled");
            }

            // What never spoils is left alone, and so is everything when the settings keep spoiling to the carcass.
            HarvestMaterial never = bear.materials.First(m => m.spoilMinutes <= 0f);
            ItemSO tooth = HarvestItems.ItemFor(bear, never);
            var plain = new List<int> { HarvestItemCode.Encode(0.7, HarvestMarks.None) };
            int before = plain[0];
            HarvestAgeResult none = HarvestAging.Age(tooth, plain, 1, 1e6, 3L);
            Assert.AreEqual(0, none.pieces);
            Assert.AreEqual(before, plain[0]);

            builtIn.Settings.spoilInInventory = false;
            var fresh = new List<int> { HarvestItemCode.EncodeAged(0.8, HarvestMarks.None, HarvestItemCode.Steps) };
            before = fresh[0];
            Assert.AreEqual(0, HarvestAging.Age(haunch, fresh, 1, life * 5.0, 4L).pieces);
            Assert.AreEqual(before, fresh[0]);
        }

        [Test]
        public void ACharacterComingBackIsCaughtUpByTheShareOfTheTimeAway()
        {
            ItemSO haunch = Haunch(out _);
            double life = HarvestAging.LifeMinutes(haunch);
            double awaySeconds = life * 3.0 * 60.0;
            HarvestSettings s = HarvestDatabase.Instance.Settings;
            var aging = (IItemTimeAging)haunch;

            s.offlineSpoilShare = 0f;
            var codes = new List<int> { HarvestItemCode.EncodeAged(0.8, HarvestMarks.None, HarvestItemCode.Steps) };
            Assert.IsFalse(aging.AgeAway(codes, 1, awaySeconds), "a share of 0: nothing spoils while away");
            Assert.AreEqual(HarvestItemCode.Steps, HarvestItemCode.LevelOf(codes[0]));

            s.offlineSpoilShare = 1f;
            s.offlineSpoilMaxHours = 100000f;
            Assert.IsFalse(aging.AgeAway(codes, 1, 0.0), "no time away");
            Assert.IsTrue(aging.AgeAway(codes, 1, awaySeconds));
            Assert.AreEqual(0, HarvestItemCode.LevelOf(codes[0]), "away for three lifetimes of the piece: it has spoiled");
        }

        // ------------------------------------------------------------------ a preserving storage
        private static Storage MakeChest(GameObject go, int slots)
        {
            Storage st = go.AddComponent<Storage>();
            st.size = slots;
            for (int i = 0; i < slots; i++)
                st.items.Add(new StorageItem(0, null));
            return st;
        }

        private static void Put(Storage st, int slot, ItemSO item, IList<int> codes)
        {
            st.items[slot].itemScriptableObject = item;
            st.items[slot].currentStack = codes.Count;
            st.items[slot].durabilities = new List<int>(codes);
        }

        private static int Count(Storage st, ItemSO item) => st.items.Where(i => i.itemScriptableObject == item).Sum(i => i.currentStack);

        private static List<int> Pieces(int count, int level) =>
            Enumerable.Repeat(HarvestItemCode.EncodeAged(0.8, HarvestMarks.None, level), count).ToList();

        [Test]
        public void ASaltingBarrelKeepsAWholeStackWhereItLies()
        {
            ItemSO haunch = Haunch(out _);
            ItemSO salted = HarvestItems.Treated(haunch, "salted");
            HarvestSettings s = HarvestDatabase.Instance.Settings;
            HarvestTreatment t = s.Treatment("salted");
            var go = new GameObject("Barrel");
            try
            {
                Storage st = MakeChest(go, 1); // no free slot: a whole stack becomes the kept item where it lies
                PreservingStorage keeper = go.AddComponent<PreservingStorage>();
                keeper.Configure("salted", 1f, 8, 1f);
                Put(st, 0, haunch, Pieces(3, 40));

                Assert.AreEqual(0, keeper.Process(s, t.processMinutes * 0.01), "a sliver of a run treats nothing yet");
                Assert.AreSame(haunch, st.items[0].itemScriptableObject);

                Assert.AreEqual(3, keeper.Process(s, t.processMinutes), "a run treats up to its batch");
                Assert.AreSame(salted, st.items[0].itemScriptableObject);
                Assert.AreEqual(3, st.items[0].currentStack);
                Assert.AreEqual(3, st.items[0].durabilities.Count);
                foreach (int c in st.items[0].durabilities)
                {
                    Assert.IsTrue(HarvestItemCode.TryDecodeAged(c, out double quality, out _, out int level));
                    Assert.AreEqual(40, level, "a kept piece is as fresh as it was");
                    Assert.AreEqual(0.8 * t.quality, quality, 0.02, "what the treatment costs");
                }

                Assert.AreEqual(0, keeper.Process(s, t.processMinutes), "nothing left to treat");
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void ABatchOfTwoMovesTwoPiecesToAFreeSlot()
        {
            ItemSO haunch = Haunch(out _);
            ItemSO salted = HarvestItems.Treated(haunch, "salted");
            HarvestSettings s = HarvestDatabase.Instance.Settings;
            HarvestTreatment t = s.Treatment("salted");
            var go = new GameObject("Barrel");
            try
            {
                Storage st = MakeChest(go, 4);
                PreservingStorage keeper = go.AddComponent<PreservingStorage>();
                keeper.Configure("salted", 1f, 2, 1f);
                Put(st, 0, haunch, Pieces(5, 60));

                Assert.AreEqual(2, keeper.Process(s, t.processMinutes), "a batch of two");
                Assert.AreEqual(3, Count(st, haunch));
                Assert.AreEqual(2, Count(st, salted));
                Assert.AreEqual(3, st.items[0].durabilities.Count, "the values follow the pieces");
                Assert.AreSame(haunch, st.items[0].itemScriptableObject);
                int keptValues = st.items.Where(i => i.itemScriptableObject == salted).Sum(i => i.durabilities.Count);
                Assert.AreEqual(2, keptValues);

                Assert.AreEqual(2, keeper.Process(s, t.processMinutes), "the next run");
                Assert.AreEqual(1, Count(st, haunch));
                Assert.AreEqual(4, Count(st, salted));
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void PiecesTooFarGoneStayAsTheyAre()
        {
            ItemSO haunch = Haunch(out _);
            ItemSO salted = HarvestItems.Treated(haunch, "salted");
            HarvestSettings s = HarvestDatabase.Instance.Settings;
            HarvestTreatment t = s.Treatment("salted");
            var go = new GameObject("Barrel");
            try
            {
                Storage st = MakeChest(go, 4);
                PreservingStorage keeper = go.AddComponent<PreservingStorage>();
                keeper.Configure("salted", 1f, 8, 1f);

                Put(st, 0, haunch, Pieces(3, 3)); // too far gone: below the treatment's minimum freshness
                Assert.AreEqual(0, keeper.Process(s, t.processMinutes));
                Assert.AreEqual(3, Count(st, haunch));
                Assert.AreEqual(0, Count(st, salted));

                // A stack of two fresh and two old pieces: only the fresh ones are kept, and they move out.
                var mixed = Pieces(2, 3);
                mixed.AddRange(Pieces(2, 60));
                Put(st, 0, haunch, mixed);
                Assert.AreEqual(2, keeper.Process(s, t.processMinutes));
                Assert.AreEqual(2, Count(st, haunch));
                Assert.AreEqual(2, Count(st, salted));
                foreach (int c in st.items[0].durabilities)
                    Assert.AreEqual(3, HarvestItemCode.LevelOf(c), "the old pieces stayed");
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void AChestWithoutRoomKeepsNothingItWouldHaveToMove()
        {
            ItemSO haunch = Haunch(out _);
            ItemSO salted = HarvestItems.Treated(haunch, "salted");
            HarvestSettings s = HarvestDatabase.Instance.Settings;
            HarvestTreatment t = s.Treatment("salted");
            var go = new GameObject("Barrel");
            try
            {
                Storage st = MakeChest(go, 1);
                PreservingStorage keeper = go.AddComponent<PreservingStorage>();
                keeper.Configure("salted", 1f, 2, 1f);
                Put(st, 0, haunch, Pieces(5, 60));
                Assert.AreEqual(0, keeper.Process(s, t.processMinutes), "two of five would have to move, and there is no free slot");
                Assert.AreEqual(5, Count(st, haunch));
                Assert.AreEqual(0, Count(st, salted));
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void ABarrelLeavesOtherItemsAndOtherTreatmentsAlone()
        {
            ItemSO haunch = Haunch(out _);
            ItemSO smokedHaunch = HarvestItems.Treated(haunch, "smoked");
            ItemSO plain = ScriptableObject.CreateInstance<MaterialSO>();
            HarvestSettings s = HarvestDatabase.Instance.Settings;
            var go = new GameObject("Barrel");
            try
            {
                Storage st = MakeChest(go, 3);
                PreservingStorage keeper = go.AddComponent<PreservingStorage>();
                keeper.Configure("salted", 1f, 8, 1f);
                Put(st, 0, plain, new List<int>());
                st.items[0].currentStack = 3;
                Put(st, 1, smokedHaunch, Pieces(2, 60));
                Assert.AreEqual(0, keeper.Process(s, 1000.0));
                Assert.AreSame(plain, st.items[0].itemScriptableObject);
                Assert.AreEqual(3, st.items[0].currentStack);
                Assert.AreSame(smokedHaunch, st.items[1].itemScriptableObject, "an already kept piece is not treated again");

                keeper.Configure("no_such_treatment", 0.2f, 8, 1f);
                Assert.IsNull(keeper.TreatmentIn(s));
                Assert.AreEqual(0, keeper.Process(s, 1000.0), "a place that names no known treatment only slows spoiling");
                Assert.AreEqual(0.2, keeper.SpoilFactor, 1e-6);
            }
            finally
            {
                Object.DestroyImmediate(go);
                Object.DestroyImmediate(plain);
            }
        }

        // ------------------------------------------------------------------ the editor's presets
        [Test]
        public void EveryPresetKeepsSomethingOrSlowsSpoiling()
        {
            HarvestSettings s = HarvestDatabase.Instance.Settings;
            Assert.Greater(PreservingStorageTools.Presets.Length, 0);
            foreach (PreservingStorageTools.Preset p in PreservingStorageTools.Presets)
            {
                Assert.Greater(p.Slots, 0, p.Label);
                Assert.Greater(p.Batch, 0, p.Label);
                if (string.IsNullOrEmpty(p.Treatment))
                    Assert.Less(p.Spoil, 1f, $"{p.Label} does nothing");
                else
                    Assert.IsNotNull(s.Treatment(p.Treatment), $"{p.Label}: the settings have the treatment '{p.Treatment}'");
            }
        }

        [Test]
        public void CreatingAPresetMakesAChestThatKeepsAndMakingAChestPreservingIsIdempotent()
        {
            PreservingStorageTools.Preset preset = PreservingStorageTools.Presets[0];
            PreservingStorage keeper = PreservingStorageTools.Create(preset);
            try
            {
                Assert.IsNotNull(keeper);
                Storage st = keeper.GetComponent<Storage>();
                Assert.IsNotNull(st, "it is a chest");
                Assert.AreEqual(preset.Slots, st.size);
                Assert.AreEqual(preset.Treatment, keeper.Treatment);
                Assert.AreEqual(preset.Batch, keeper.BatchSize);
                Assert.IsNotNull(keeper.GetComponent<BoxCollider>(), "the player can aim at it");
                Assert.IsNotNull(PreservingStorageTools.Describe(keeper, HarvestDatabase.Instance.Settings));
            }
            finally
            {
                if (keeper != null)
                    Object.DestroyImmediate(keeper.gameObject);
            }

            var go = new GameObject("Plain chest");
            try
            {
                go.AddComponent<Storage>();
                StringAssert.Contains("now keep", PreservingStorageTools.MakePreserving(go));
                Assert.IsNotNull(go.GetComponent<PreservingStorage>());
                StringAssert.Contains("already", PreservingStorageTools.MakePreserving(go));
                Assert.AreEqual(1, go.GetComponents<PreservingStorage>().Length);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }

            var empty = new GameObject("Not a chest");
            try
            {
                StringAssert.Contains("no Storage", PreservingStorageTools.MakePreserving(empty));
            }
            finally
            {
                Object.DestroyImmediate(empty);
            }
        }
    }
}
#endif
