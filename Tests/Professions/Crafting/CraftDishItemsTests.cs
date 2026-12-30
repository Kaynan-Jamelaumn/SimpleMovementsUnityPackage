#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace CraftingSystem.Tests
{
    /// <summary>
    /// Edit Mode tests of dishes as items and of what the kitchen takes from the bag: the same dish is the same item (its id the
    /// hash of its definition), it sates what its definition says and keeps as long; its definition is exported and imported only
    /// when it matches its id; a raw sausage goes back on the fire and a cooked dish does not; a farm crop's own value is read as
    /// the kitchen's (rotten as spoiled, overripe as turning); and the built-in creatures' parts go on the hearth, into broth or onto
    /// the butcher's bench as the Harvest Database calls them. The heat, the hearth and the bench themselves are tested outside Unity
    /// in <c>CraftKitchenTests</c>. Uses an Item Database made for the test and the built-in creatures.
    /// </summary>
    public class CraftDishItemsTests
    {
        private readonly List<Object> created = new List<Object>();
        private ItemDatabase savedDatabase;
        private ItemDatabase db;
        private HarvestDatabase builtIn;

        [SetUp]
        public void SetUp()
        {
            savedDatabase = ItemDatabase.Instance;
            db = Asset<ItemDatabase>();
            ItemDatabase.Override(db);
            ItemDatabase.AddSource(CraftDishItems.ItemSource); // registered before the first scene in Play Mode; tests do it themselves
            CraftDishItems.ClearCaches();
            HarvestItems.ClearCaches();
            builtIn = Asset<HarvestDatabase>();
            HarvestDatabase.Override(builtIn);
        }

        [TearDown]
        public void TearDown()
        {
            CraftDishItems.ClearCaches();
            HarvestDatabase.Override(null);
            HarvestItems.ClearCaches();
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

        private static CraftDish Dish(CraftDishForm form = CraftDishForm.Piece, CraftDishMethod method = CraftDishMethod.Seared, float food = 30f, bool parasites = false)
        {
            var d = new CraftDish
            {
                form = form, method = method, name = "Seared venison backstrap", description = "Browned in a hot pan, pink inside.",
                icon = "deer_backstrap", food = food, weight = 0.25f, value = 4f, shelfMinutes = 600f, parasites = parasites, meat = "venison",
            };
            d.ingredients.Add("deer_backstrap");
            return d;
        }

        private ProduceFoodSO Crop(string id, string displayName)
        {
            var crop = Asset<ProduceFoodSO>();
            var so = new SerializedObject(crop);
            so.FindProperty("name").stringValue = displayName;
            so.FindProperty("weight").floatValue = 0.2f;
            so.FindProperty("price").floatValue = 1f;
            so.ApplyModifiedPropertiesWithoutUndo();
            db.Register(id, crop);
            return crop;
        }

        // ------------------------------------------------------------------ dishes as items
        [Test]
        public void TheSameDish_IsTheSameItem_ThatSatesAndKeepsAsItsDefinitionSays()
        {
            ItemSO made = CraftDishItems.Make(Dish());
            Assert.IsInstanceOf<CookedFoodSO>(made);
            string id = ItemDatabase.Id(made);
            Assert.IsTrue(CraftDish.IsId(id), id);
            Assert.AreEqual(CraftDish.Prefix.Length + CraftDish.HashChars, id.Length);
            Assert.AreEqual(CraftDishItems.DishOf(made).Id, id, "its id is the hash of its definition");
            Assert.AreSame(made, CraftDishItems.Make(Dish()), "two steaks cooked alike: the same item, so they stack");
            Assert.AreSame(made, ItemDatabase.Item(id));
            Assert.AreNotSame(made, CraftDishItems.Make(Dish(food: 31f)), "a dish that sates more is another item");
            Assert.AreEqual("Seared venison backstrap", made.Name);
            Assert.AreEqual(0.25f, made.Weight, 1e-5f);
            Assert.AreEqual(4f, made.Price, 1e-4f);
            Assert.AreEqual(20, made.StackMax);
            Assert.AreEqual(600.0, ((CookedFoodSO)made).ShelfLifeMinutes, 1e-9);
            ConsumableEffect food = ((ConsumableSO)made).Effects.Find(e => e != null && e.effectType == ConsumableEffectType.Food);
            Assert.IsNotNull(food);
            Assert.AreEqual(30f, food.amount, 1e-4f);
            Assert.AreEqual(10, CraftDishItems.Make(Dish(CraftDishForm.Stew, CraftDishMethod.Stewed)).StackMax, "bowls of stew stack by ten");
        }

        [Test]
        public void ItsDefinition_IsExported_AndImportedOnlyWhenItMatchesItsId()
        {
            ItemSO made = CraftDishItems.Make(Dish());
            string id = ItemDatabase.Id(made);
            string definition = ItemDatabase.ExportRuntime(id);
            Assert.AreEqual(CraftDishItems.DishOf(made).Encode(), definition);
            CraftDish more = Dish(food: 60f);
            more.Normalise();
            Assert.IsNull(ItemDatabase.ImportRuntime(id, more.Encode()), "a definition that does not hash to the id is refused");
            Assert.IsNull(ItemDatabase.ImportRuntime(CraftDish.Prefix + new string('0', CraftDish.HashChars), "not a dish"));
            CraftDishItems.ClearCaches();
            ItemSO back = ItemDatabase.ImportRuntime(id, definition);
            Assert.IsNotNull(back);
            Assert.AreEqual(id, ItemDatabase.Id(back));
            Assert.AreEqual(30f, ((ConsumableSO)back).Effects.Find(e => e != null && e.effectType == ConsumableEffectType.Food).amount, 1e-4f);
        }

        [Test]
        public void ARawSausageSaysSo_AndUndercookedCarrierFleshWarnsOfTrichinosis()
        {
            ItemSO sausage = CraftDishItems.Make(Dish(CraftDishForm.Sausage, CraftDishMethod.Fresh, parasites: true));
            var lines = new List<string>();
            sausage.AppendTooltip(lines);
            Assert.IsTrue(lines.Exists(l => l.Contains("raw: cook it first")), string.Join("\n", lines));
            Assert.IsTrue(lines.Exists(l => l.Contains("trichinosis")), string.Join("\n", lines));
            Assert.IsTrue(lines.Exists(l => l.Contains("Keeps about")), string.Join("\n", lines));
        }

        // ------------------------------------------------------------------ what the kitchen takes
        [Test]
        public void ARawSausageGoesBackOnTheFire_ACookedDishDoesNot()
        {
            ItemSO sausage = CraftDishItems.Make(Dish(CraftDishForm.Sausage, CraftDishMethod.Fresh, parasites: true));
            Assert.IsTrue(CraftStation.KitchenIngredient(sausage, out CraftKitchenIngredient ing, out CraftFoodProfile p, out string why), why);
            Assert.AreEqual(CraftFoodKind.Sausage, p.kind);
            Assert.AreEqual("sausage", ing.part);
            Assert.IsTrue(ing.carrier && p.parasites, "a carrier's flesh in it stays a carrier's");
            Assert.AreEqual(30.0, ing.food, 1e-4);
            ItemSO steak = CraftDishItems.Make(Dish());
            Assert.IsFalse(CraftStation.KitchenIngredient(steak, out _, out _, out why));
            StringAssert.Contains("cooked already", why);
        }

        [Test]
        public void ACropsOwnValue_IsReadAsTheKitchens_RottenAsSpoiledAndOverripeAsTurning()
        {
            ProduceFoodSO carrot = Crop("carrot", "Carrot");
            int ripe = AgriItemCode.Produce(0.8f, 0.5f, ProduceStage.Ripe, false);
            Assert.IsTrue(HarvestItemCode.TryDecode(CraftStation.KitchenCode(carrot, ripe), out double q, out HarvestMarks marks));
            Assert.AreEqual(0.8, q, 0.02);
            Assert.AreEqual(HarvestMarks.None, marks);
            HarvestItemCode.TryDecode(CraftStation.KitchenCode(carrot, AgriItemCode.Produce(0.8f, 0.5f, ProduceStage.Overripe, false)), out _, out marks);
            Assert.AreEqual(HarvestMarks.Spoiling, marks & HarvestMarks.Spoiling);
            HarvestItemCode.TryDecode(CraftStation.KitchenCode(carrot, AgriItemCode.Produce(0.8f, 0.5f, ProduceStage.Rotten, false)), out _, out marks);
            Assert.AreEqual(HarvestMarks.Spoiled, marks & HarvestMarks.Spoiled);
            Assert.AreEqual(0, CraftStation.KitchenCode(carrot, 0), "a bought crop has no value: an unknown piece");
            Assert.AreEqual(12345, CraftStation.KitchenCode(CraftDishItems.Make(Dish()), 12345), "anything else is read as it is");
            Assert.IsTrue(CraftStation.KitchenIngredient(carrot, out CraftKitchenIngredient ing, out CraftFoodProfile p, out string why), why);
            Assert.AreEqual("carrot", ing.part);
            Assert.IsNotNull(p);
        }

        [Test]
        public void TheBuiltInCreaturesParts_GoOnTheHearth_IntoBroth_OrOntoTheBench_AsTheHarvestDatabaseCallsThem()
        {
            HarvestAnatomyData bear = HarvestDatabase.Instance.Anatomy("bear");
            Assert.IsNotNull(bear);
            ItemSO haunch = HarvestItems.ItemFor(bear, bear.Material("haunch"));
            Assert.IsTrue(CraftStation.KitchenIngredient(haunch, out CraftKitchenIngredient ing, out CraftFoodProfile p, out string why), why);
            Assert.AreEqual(CraftFoodKind.Meat, p.kind);
            Assert.AreEqual(ItemDatabase.Id(haunch), ing.itemId);
            Assert.Greater(ing.lifeMinutes, 0.0, "fresh meat spoils: the dish knows how long its ingredient kept");
            ItemSO guts = HarvestItems.ItemFor(bear, bear.Material("intestines"));
            Assert.IsTrue(CraftStation.IsCasing(guts));
            Assert.IsFalse(CraftStation.KitchenIngredient(guts, out _, out _, out why), "intestines are not food");
            StringAssert.Contains("casings", why);
            Assert.IsTrue(CraftStation.KitchenIngredient(guts, out _, out _, out why, casing: true), why);
            ItemSO stomach = HarvestItems.ItemFor(bear, bear.Material("stomach"));
            Assert.IsFalse(CraftStation.IsCasing(stomach));
            Assert.IsFalse(CraftStation.KitchenIngredient(stomach, out _, out _, out _, casing: true));
        }
    }
}
#endif
