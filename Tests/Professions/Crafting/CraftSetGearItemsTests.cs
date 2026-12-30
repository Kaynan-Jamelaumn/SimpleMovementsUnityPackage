#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace CraftingSystem.Tests
{
    /// <summary>
    /// Edit Mode tests of gear with jewels fixed on it as items: the same work is the same item (its id the hash of its
    /// definition), a copy of the gear that weighs and is worth the gear and its jewels and adds each jewel's effects as strong
    /// as it is held; its definition is exported and imported only when it matches its id; a place the gear does not have is
    /// refused; rings, amulets and trinkets are not gear, trinkets are jewels; and what the gear is made of is read from it.
    /// Uses an Item Database made for the test.
    /// </summary>
    public class CraftSetGearItemsTests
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
            ItemDatabase.AddSource(CraftSetGearItems.ItemSource); // registered before the first scene in Play Mode; tests do it themselves
            CraftSetGearItems.ClearCaches();
        }

        [TearDown]
        public void TearDown()
        {
            CraftSetGearItems.ClearCaches();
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

        private WeaponSO Weapon(string id, string displayName, WeaponCategory category = WeaponCategory.None, float weight = 1.2f, float price = 40f)
        {
            var w = Asset<WeaponSO>();
            var so = new SerializedObject(w);
            so.FindProperty("name").stringValue = displayName;
            so.FindProperty("weight").floatValue = weight;
            so.FindProperty("price").floatValue = price;
            so.FindProperty("weaponCategory").intValue = (int)category;
            so.ApplyModifiedPropertiesWithoutUndo();
            db.Register(id, w);
            return w;
        }

        private ArmorSO Armor(string id, string displayName, ArmorSlotType slot, float defense = 0f, float weight = 0.1f, float price = 20f)
        {
            var a = Asset<ArmorSO>();
            var so = new SerializedObject(a);
            so.FindProperty("name").stringValue = displayName;
            so.FindProperty("weight").floatValue = weight;
            so.FindProperty("price").floatValue = price;
            so.FindProperty("armorSlotType").intValue = (int)slot;
            so.FindProperty("defenseValue").floatValue = defense;
            so.ApplyModifiedPropertiesWithoutUndo();
            db.Register(id, a);
            return a;
        }

        private static CraftSetGear Def(string gear, string jewel, string site, double fix = 1, double harm = 0) => new CraftSetGear
        {
            baseId = gear,
            jewels = { new CraftFixedJewel { jewelId = jewel, site = site, method = CraftGearMethod.Rivet, fix = fix, harm = harm } },
        };

        [Test]
        public void WeaponsAndArmour_AreGear_RingsAmuletsAndTrinkets_AreNot_AndTrinketsAreJewels()
        {
            Assert.IsTrue(CraftSetGearItems.IsGear(Weapon("sword", "Iron sword"), out CraftGearKind k) && k == CraftGearKind.Weapon);
            Assert.IsTrue(CraftSetGearItems.IsGear(Armor("helm", "Iron helm", ArmorSlotType.Helmet), out k) && k == CraftGearKind.Helmet);
            Assert.IsFalse(CraftSetGearItems.IsGear(Armor("ring", "Gold ring", ArmorSlotType.Ring), out _));
            Assert.IsFalse(CraftSetGearItems.IsGear(Armor("amulet", "Amulet", ArmorSlotType.Amulet), out _));
            ArmorSO brooch = Armor("brooch", "Gold brooch with a ruby", ArmorSlotType.Trinket);
            Assert.IsFalse(CraftSetGearItems.IsGear(brooch, out _));
            Assert.IsTrue(CraftSetGearItems.IsJewel(brooch));
            Assert.IsFalse(CraftSetGearItems.IsJewel(Armor("ring2", "Silver ring", ArmorSlotType.Ring)));
        }

        [Test]
        public void TheSameWork_IsTheSameItem_ACopyOfTheGear_ThatWeighsAndIsWorthItsJewelsToo()
        {
            WeaponSO sword = Weapon("sword", "Iron sword", weight: 1.2f, price: 40f);
            Armor("brooch", "Gold brooch with a ruby", ArmorSlotType.Trinket, weight: 0.05f, price: 30f);
            ItemSO made = CraftSetGearItems.Make(Def("sword", "brooch", "pommel"));
            Assert.IsInstanceOf<SetWeaponSO>(made);
            string id = ItemDatabase.Id(made);
            Assert.IsTrue(CraftSetGear.IsSetId(id), id);
            Assert.AreEqual(Def("sword", "brooch", "pommel").Id(), id, "its id is the hash of its definition");
            Assert.AreSame(made, CraftSetGearItems.Make(Def("sword", "brooch", "pommel")), "the same work: the same object");
            Assert.AreSame(made, ItemDatabase.Item(id));
            Assert.AreEqual("Iron sword, set with a ruby", made.Name);
            Assert.AreEqual(1.25f, made.Weight, 1e-5f);
            Assert.AreEqual(70f, made.Price, 1e-4f);
            Assert.AreEqual(1, made.StackMax, "each piece of set gear is one");
            Assert.AreSame(sword, ((ISetGear)made).Parts.Base);
        }

        [Test]
        public void AJewelsEffects_AreAdded_AsStrongAsItIsHeldAndWhole()
        {
            Weapon("sword", "Iron sword");
            Armor("charm", "Lucky charm", ArmorSlotType.Trinket, defense: 10f);
            var def = Def("sword", "charm", "guard", fix: 0.6, harm: 0.25);
            ItemSO made = CraftSetGearItems.Make(def);
            var effects = new List<EquipmentEffect>();
            made.CollectEquipEffects(effects);
            ScaledEquipmentEffect scaled = effects.Find(e => e is ScaledEquipmentEffect) as ScaledEquipmentEffect;
            Assert.IsNotNull(scaled, "the jewel's own effects come with it");
            Assert.AreEqual((float)def.jewels[0].Strength, scaled.Factor, 1e-6f);
            Assert.AreEqual((0.5 + 0.5 * 0.6) * (1 - 0.25), def.jewels[0].Strength, 1e-9);
            var lines = new List<string>();
            made.AppendTooltip(lines);
            Assert.IsTrue(lines.Exists(l => l.Contains("Lucky charm") && l.Contains("on the guard") && l.Contains("riveted")), string.Join("\n", lines));
        }

        [Test]
        public void ItsDefinition_IsExported_AndImportedOnlyWhenItMatchesItsId()
        {
            Weapon("sword", "Iron sword");
            Armor("brooch", "Gold brooch with a ruby", ArmorSlotType.Trinket);
            ItemSO made = CraftSetGearItems.Make(Def("sword", "brooch", "pommel"));
            string id = ItemDatabase.Id(made);
            string definition = ItemDatabase.ExportRuntime(id);
            Assert.AreEqual(Def("sword", "brooch", "pommel").Encode(), definition);
            string forged = Def("sword", "brooch", "pommel", fix: 0.5).Encode();
            Assert.IsNull(ItemDatabase.ImportRuntime(id, forged), "a definition that does not hash to the id is refused");
            CraftSetGearItems.ClearCaches();
            ItemSO back = ItemDatabase.ImportRuntime(id, definition);
            Assert.IsNotNull(back);
            Assert.AreEqual(id, ItemDatabase.Id(back));
            var into = new List<string>();
            ItemDatabase.RuntimeReferences(id, into);
            CollectionAssert.AreEqual(new[] { "sword", "brooch" }, into, "it names its gear and its jewels");
        }

        [Test]
        public void APlaceTheGearDoesNotHave_OrAJewelThatIsNot_IsRefused()
        {
            Weapon("sword", "Iron sword");
            Armor("helm", "Iron helm", ArmorSlotType.Helmet);
            Armor("brooch", "Gold brooch with a ruby", ArmorSlotType.Trinket);
            Assert.IsNull(CraftSetGearItems.Make(Def("sword", "brooch", "brow")), "a sword has no brow");
            Assert.IsNull(CraftSetGearItems.Make(Def("sword", "helm", "pommel")), "a helmet is not a jewel");
            Assert.IsNull(CraftSetGearItems.Make(Def("nothing", "brooch", "pommel")), "unknown gear");
            Assert.IsNotNull(CraftSetGearItems.Make(Def("helm", "brooch", "brow")));
        }

        [Test]
        public void ASecondJewel_GoesOnTheSameGear_AsItWas()
        {
            Weapon("sword", "Iron sword");
            Armor("brooch", "Gold brooch with a ruby", ArmorSlotType.Trinket);
            Armor("charm", "Gem charm with an opal", ArmorSlotType.Trinket);
            ItemSO once = CraftSetGearItems.Make(Def("sword", "brooch", "pommel"));
            CraftSetGear more = CraftSetGearItems.DefinitionFor(once);
            Assert.AreEqual("sword", more.baseId, "the gear as it was, not the set gear");
            Assert.IsTrue(more.Taken("pommel"));
            more.jewels.Add(new CraftFixedJewel { jewelId = "charm", site = "guard", method = CraftGearMethod.Rivet, fix = 0.9 });
            ItemSO twice = CraftSetGearItems.Make(more);
            Assert.IsNotNull(twice);
            Assert.AreEqual("Iron sword, set with a ruby and an opal", twice.Name);
        }

        [Test]
        public void WhatTheGearIsMadeOf_IsReadFromIt()
        {
            Assert.AreEqual(CraftGearMaterial.Metal, CraftSetGearItems.MaterialOf(Weapon("sword", "Iron sword")));
            Assert.AreEqual(CraftGearMaterial.Wood, CraftSetGearItems.MaterialOf(Weapon("bow", "Hunting bow", WeaponCategory.Bow)));
            Assert.AreEqual(CraftGearMaterial.Leather, CraftSetGearItems.MaterialOf(Armor("jerkin", "Leather jerkin", ArmorSlotType.Chestplate)));
            Assert.AreEqual(CraftGearMaterial.Leather, CraftSetGearItems.MaterialOf(Armor("cloak", "Traveller's cloak", ArmorSlotType.Cloak)));
            Assert.AreEqual(CraftGearMaterial.Metal, CraftSetGearItems.MaterialOf(Armor("plate", "Steel breastplate", ArmorSlotType.Chestplate)));
            Assert.AreEqual(CraftGearMaterial.Wood, CraftSetGearItems.MaterialOf(Armor("shield", "Oak shield", ArmorSlotType.Shield)));
        }
    }
}
#endif
