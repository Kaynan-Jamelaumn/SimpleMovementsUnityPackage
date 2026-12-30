#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ContainerSystem.Tests
{
    /// <summary>
    /// Edit Mode tests of containers as items: an empty bag is its own asset and a packed one a runtime item whose id is the hash of what
    /// it holds (the same contents: the same object), weighing the bag and its contents; its definition is exported and imported only
    /// when it matches its id; a bag inside a bag is named before the bag that holds it; the rules come from the empty bag; and the world
    /// file's scan finds container ids only where a whole id stands. Uses an Item Database made for the test.
    /// </summary>
    public class ContainerItemsTests
    {
        private readonly List<Object> created = new List<Object>();
        private ItemDatabase savedDatabase;
        private ItemDatabase db;

        [SetUp]
        public void SetUp()
        {
            savedDatabase = ItemDatabase.Instance;
            db = Asset<ItemDatabase>();
            ItemDatabase.Override(db);
            ItemDatabase.AddSource(ContainerItems.ItemSource); // registered before the first scene in Play Mode; tests do it themselves
            ContainerItems.ClearCaches();
        }

        [TearDown]
        public void TearDown()
        {
            ContainerItems.ClearCaches();
            ItemDatabase.Override(savedDatabase);
            foreach (Object o in created)
                if (o != null)
                    Object.DestroyImmediate(o);
            created.Clear();
        }

        private T Asset<T>() where T : ScriptableObject
        {
            var asset = ScriptableObject.CreateInstance<T>();
            created.Add(asset);
            return asset;
        }

        private ContainerSO Bag(string id, int slots = 4, bool takesContainers = true, float weight = 0.5f, int maxItems = 0, float maxLoad = 0f)
        {
            var bag = Asset<ContainerSO>();
            var so = new SerializedObject(bag);
            so.FindProperty("name").stringValue = id;
            so.FindProperty("weight").floatValue = weight;
            so.FindProperty("slots").intValue = slots;
            so.FindProperty("takesContainers").boolValue = takesContainers;
            so.FindProperty("maxItems").intValue = maxItems;
            so.FindProperty("maxLoad").floatValue = maxLoad;
            so.ApplyModifiedPropertiesWithoutUndo();
            db.Register(id, bag);
            return bag;
        }

        private MaterialSO Material(string id, float weight = 0.25f, int stackMax = 20)
        {
            var item = Asset<MaterialSO>();
            var so = new SerializedObject(item);
            so.FindProperty("name").stringValue = id;
            so.FindProperty("weight").floatValue = weight;
            so.FindProperty("stackMax").intValue = stackMax;
            so.ApplyModifiedPropertiesWithoutUndo();
            db.Register(id, item);
            return item;
        }

        private static ContainerContents With(ContainerSO bag, ItemSO item, int count)
        {
            ContainerChange r = ContainerPacking.Put(new ContainerContents(), bag.Rules, ContainerItems.Facts(item, count), null);
            Assert.IsTrue(r.Ok, r.Reason);
            return r.Contents;
        }

        [Test]
        public void AnEmptyBag_IsItsAsset_AndAPackedOne_ARuntimeItemThatWeighsWhatItHolds()
        {
            ContainerSO pouch = Bag("pouch", weight: 0.5f);
            MaterialSO rope = Material("rope", 0.25f);
            Assert.AreSame(pouch, ContainerItems.Make(pouch, new ContainerContents()));

            ContainerSO packed = ContainerItems.Make(pouch, With(pouch, rope, 3));
            Assert.IsNotNull(packed);
            Assert.AreNotSame(pouch, packed);
            Assert.IsTrue(packed.IsPacked);
            Assert.AreSame(pouch, packed.EmptyItem);
            StringAssert.StartsWith(ContainerLimits.IdPrefix, packed.RuntimeId);
            Assert.AreEqual(packed.RuntimeId, ItemDatabase.Id(packed), "a packed bag is named by its contents, not by the asset it was copied from");
            Assert.AreSame(packed, ItemDatabase.Item(packed.RuntimeId));
            Assert.AreEqual(0.5f + 3 * 0.25f, packed.Weight, 1e-4f);
            Assert.IsFalse(packed.CanBeSold, "merchants buy empty bags only");
            Assert.AreEqual(1, packed.StackMax);
            Assert.IsFalse(pouch.IsPacked, "the asset itself never changes");
            Assert.AreEqual(0.5f, pouch.Weight, 1e-6f);
        }

        [Test]
        public void TheSameContents_AreTheSameItem()
        {
            ContainerSO pouch = Bag("pouch");
            MaterialSO rope = Material("rope");
            ContainerSO a = ContainerItems.Make(pouch, With(pouch, rope, 2));
            ContainerSO b = ContainerItems.Make(pouch, With(pouch, rope, 2));
            ContainerSO c = ContainerItems.Make(pouch, With(pouch, rope, 3));
            Assert.AreSame(a, b);
            Assert.AreNotEqual(a.RuntimeId, c.RuntimeId);
        }

        [Test]
        public void ADefinition_IsImportedOnlyWhenItMatchesItsId()
        {
            ContainerSO pouch = Bag("pouch");
            MaterialSO rope = Material("rope");
            ContainerSO packed = ContainerItems.Make(pouch, With(pouch, rope, 2));
            string id = packed.RuntimeId;
            string definition = ItemDatabase.ExportRuntime(id);
            Assert.IsFalse(string.IsNullOrEmpty(definition));

            ContainerItems.ClearCaches(); // as on a machine that never saw it
            string forged = definition.Replace(" rope 2 ", " rope 9 ");
            Assert.AreNotEqual(definition, forged, "the test must change the contents");
            Assert.IsNull(ItemDatabase.ImportRuntime(id, forged), "contents that do not hash to the id are refused");

            var back = ItemDatabase.ImportRuntime(id, definition) as ContainerSO;
            Assert.IsNotNull(back);
            Assert.AreEqual(id, back.RuntimeId);
            Assert.AreEqual(2, back.Contents.UnitCount);
            Assert.AreSame(pouch, back.EmptyItem);
        }

        [Test]
        public void ABagInABag_IsNamedBeforeTheBagThatHoldsIt()
        {
            ContainerSO pouch = Bag("pouch", takesContainers: false);
            ContainerSO pack = Bag("backpack", slots: 8);
            MaterialSO rope = Material("rope");
            ContainerSO full = ContainerItems.Make(pouch, With(pouch, rope, 3));
            ContainerSO outer = ContainerItems.Make(pack, With(pack, full, 1));
            Assert.AreEqual(1, full.Levels);
            Assert.AreEqual(2, outer.Levels);
            CollectionAssert.AreEqual(new[] { full.RuntimeId, outer.RuntimeId }, ItemDatabase.RuntimeClosure(new[] { outer.RuntimeId }),
                                      "loading in this order never meets a bag whose contents are unknown");

            ContainerChange refused = ContainerPacking.Put(new ContainerContents(), pouch.Rules, ContainerItems.Facts(outer, 1), null);
            Assert.IsFalse(refused.Ok, "a pouch takes no containers");
        }

        [Test]
        public void TheRules_ComeFromTheEmptyBag()
        {
            ContainerSO quiver = Bag("quiver", slots: 2, takesContainers: false, maxItems: 24, maxLoad: 3f);
            MaterialSO rope = Material("rope");
            ContainerRules empty = quiver.Rules;
            Assert.AreEqual(2, empty.Slots);
            Assert.AreEqual(24, empty.MaxUnits);
            Assert.AreEqual(3_000_000, empty.MaxLoadMg);
            Assert.AreEqual(1, empty.MaxLevels);
            ContainerSO packed = ContainerItems.Make(quiver, With(quiver, rope, 1));
            Assert.AreEqual(24, packed.Rules.MaxUnits, "a packed copy follows its empty bag");
        }

        [Test]
        public void Kinds_FollowTheItemsTypes()
        {
            Assert.AreEqual(ContainerKinds.Other, ContainerItems.KindOf(Bag("pouch")));
            Assert.AreEqual(ContainerKinds.Materials, ContainerItems.KindOf(Material("rope")));
            Assert.AreEqual(ContainerKinds.Ammunition, ContainerItems.KindOf(Asset<AmmoSO>()));
            Assert.AreEqual(ContainerKinds.None, ContainerItems.KindOf(null));
        }

        [Test]
        public void TheWorldScan_FindsWholeContainerIdsOnly()
        {
            string id = ContainerLimits.IdPrefix + "0123456789abcdef0123456789abcdef";
            string text = "{\"a\":\"" + id + "\",\"b\":\"x" + id + "\",\"c\":\"" + id + "0\",\"d\":\"" + id.ToUpperInvariant() + "\"}";
            var found = new List<string>();
            ContainerItems.ScanIds(text, found);
            CollectionAssert.AreEqual(new[] { id }, found);
        }
    }
}
#endif
