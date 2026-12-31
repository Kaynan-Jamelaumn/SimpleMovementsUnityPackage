#if UNITY_INCLUDE_TESTS
using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// Edit Mode tests of the drop tables and the Item Drop Manager: a table with everything in it (always, by chance, amounts, tiers,
/// another table) rolled with a fixed seed gives exactly what it gave before anything could supply loot, and a supplier
/// (<see cref="ILootSupplier"/>) only ever changes what a player's drop puts into the world - never a roll by itself, never a drop
/// nobody made, and never by failing.
/// </summary>
public class ItemDropTests
{
    private sealed class Thing : ItemSO
    {
        public Thing Is(string called, int stack = 1, GameObject body = null)
        {
            ((Object)this).name = called;
            name = called;
            stackMax = stack;
            prefab = body;
            return this;
        }
    }

    private readonly List<Object> made = new List<Object>();

    private T Keep<T>(T o) where T : Object
    {
        made.Add(o);
        return o;
    }

    private Thing Item(string name, int stack = 1, GameObject body = null) => Keep(ScriptableObject.CreateInstance<Thing>()).Is(name, stack, body);

    private static ItemDropEntry Entry(ItemSO item, float weight = 1f, float chance = 1f, int min = 1, int max = 1, float perTier = 0f, int first = 0, int last = -1) =>
        new ItemDropEntry { item = item, weight = weight, chance = chance, quantity = new DropAmount(min, max), quantityPerTier = perTier, minTier = first, maxTier = last };

    [SetUp]
    public void Begin()
    {
        ItemDropManager.Override(Keep(ScriptableObject.CreateInstance<ItemDropManager>()));
    }

    [TearDown]
    public void End()
    {
        ItemDropManager.Supplier = null;
        ItemDropManager.Override(null);
        foreach (Object o in made)
            if (o != null)
                Object.DestroyImmediate(o);
        made.Clear();
    }

    /// <summary>A table with one of everything.</summary>
    private ItemDropTable Table()
    {
        var relics = Keep(ScriptableObject.CreateInstance<ItemDropTable>());
        relics.rolls = new DropAmount(1, 2);
        relics.nothingChance = 0.25f;
        relics.pool.Add(Entry(Item("Ring")));
        relics.pool.Add(Entry(Item("Amulet"), 0.5f, first: 1));
        var t = Keep(ScriptableObject.CreateInstance<ItemDropTable>());
        t.rolls = new DropAmount(2, 4);
        t.nothingChance = 0.1f;
        ItemSO herb = Item("Herb", 5);
        t.guaranteed.Add(Entry(Item("Coin", 50), min: 1, max: 5));
        t.guaranteed.Add(Entry(Item("Torch"), chance: 0.5f, first: 1));
        t.guaranteed.Add(Entry(herb, chance: 0.3f));
        t.pool.Add(Entry(Item("Sword")));
        t.pool.Add(Entry(herb, 3f, min: 1, max: 4, perTier: 1f));
        t.pool.Add(Entry(Item("Gem"), 0.5f, first: 2));
        t.pool.Add(Entry(Item("Rope"), 2f, last: 1));
        t.groups.Add(new ItemDropGroup { table = relics, weight = 1.5f });
        return t;
    }

    private static string Text(IEnumerable<ItemStack> items) => string.Join(" ", items.Select(s => $"{s.item.Name}:{s.quantity}"));

    [Test]
    public void ARollIsWhatItAlwaysWas()
    {
        ItemDropTable t = Table();
        var rng = new System.Random(12345);
        var got = new List<string>();
        for (int tier = 0; tier < 4; tier++)
            for (int i = 0; i < 4; i++)
                got.Add(Text(ItemDropManager.Roll(t, tier, 1f, rng)));
        for (int i = 0; i < 2000; i++)
            ItemDropManager.Roll(t, i % 5, i % 3 == 0 ? 1.5f : 1f, rng);
        got.Add(rng.Next(1000000).ToString());   // (as many numbers were drawn as before)
        CollectionAssert.AreEqual(new[]
        {
            "Coin:1 Herb:2 Rope:1",
            "Coin:4 Herb:4 Rope:1 Sword:1",
            "Coin:3 Herb:2 Ring:1 Rope:1",
            "Coin:1 Sword:1 Herb:3 Rope:1",
            "Coin:1 Torch:1 Herb:4 Sword:1 Rope:1",
            "Coin:2 Torch:1 Sword:1 Herb:4 Amulet:1 Ring:1",
            "Coin:1 Torch:1 Herb:4 Amulet:1 Rope:1 Sword:1",
            "Coin:4 Torch:1 Rope:1 Amulet:1",
            "Coin:4 Amulet:1 Ring:1 Herb:6 Sword:1 Gem:1",
            "Coin:2 Herb:5 Sword:1 Gem:1 Amulet:1 Ring:1",
            "Coin:1 Herb:5 Sword:1",
            "Coin:1 Torch:1 Gem:1 Ring:1 Sword:1 Herb:3",
            "Coin:3 Torch:1 Herb:7 Sword:1 Ring:1 Amulet:1",
            "Coin:4 Amulet:1 Ring:1 Gem:1 Herb:7 Sword:1",
            "Coin:4 Sword:1 Amulet:1 Herb:7",
            "Coin:5 Herb:5 Amulet:1 Ring:1 Sword:1 Gem:1",
            "325069",
        }, got);
    }

    // ------------------------------------------------------------------ a supplier

    private sealed class Supplier : ILootSupplier
    {
        public Action<LootDrop, List<ItemStack>> supply;
        public Func<ItemStack, ItemStack> returned = s => default;
        public int asked, back;

        public void Supply(in LootDrop drop, List<ItemStack> items)
        {
            asked++;
            supply?.Invoke(drop, items);
        }

        public ItemStack Returned(in ItemStack stack)
        {
            back++;
            return returned(stack);
        }
    }

    private GameObject Body(string name)
    {
        GameObject go = Keep(GameObject.CreatePrimitive(PrimitiveType.Cube));
        go.name = name;
        return go;
    }

    private CombatEntity Someone() => Keep(new GameObject("Someone")).AddComponent<CombatEntity>();

    /// <summary>A table that always gives one of an item.</summary>
    private ItemDropTable Always(params ItemSO[] items)
    {
        var t = Keep(ScriptableObject.CreateInstance<ItemDropTable>());
        t.rolls = new DropAmount(0, 0);
        foreach (ItemSO i in items)
            t.guaranteed.Add(Entry(i));
        return t;
    }

    /// <summary>Drops a table and tells what lies there then (and takes it away).</summary>
    private List<ItemPickable> Dropped(ItemDropTable t, CombatEntity looter)
    {
        var before = new HashSet<ItemPickable>(UnityVersionCompat.FindObjectsByType<ItemPickable>(FindObjectsInactive.Exclude));
        int n = ItemDropManager.Drop(t, 0, Vector3.zero, null, 1f, looter);
        List<ItemPickable> lies = UnityVersionCompat.FindObjectsByType<ItemPickable>(FindObjectsInactive.Exclude).Where(p => !before.Contains(p)).ToList();
        foreach (ItemPickable p in lies)
            made.Add(p.gameObject);
        Assert.AreEqual(n, lies.Count, "so many things were dropped");
        return lies;
    }

    [Test]
    public void OnlyADropSomebodyCausedAsksTheSupplier()
    {
        Thing iron = Item("Iron Sword", 1, Body("Iron"));
        ItemDropTable t = Always(iron);
        var s = new Supplier();
        ItemDropManager.Supplier = s;
        ItemDropManager.Roll(t, 0);
        Dropped(t, null);
        ItemDropManager.Spawn(null, new[] { new ItemStack(iron, 1) }, Vector3.zero, null);
        Assert.AreEqual(0, s.asked, "a roll, a drop of nobody's, a crafter's overflow");
        Dropped(t, Someone());
        Assert.AreEqual(1, s.asked);
        ItemDropManager.Supplier = null;
        Assert.AreEqual(1, Dropped(t, Someone()).Count, "and without one the table gives what stands in it");
    }

    [Test]
    public void TheSupplierHearsWhichTablesWereRolled_AndHowMuchLikelierEverythingWas()
    {
        Thing iron = Item("Iron Sword", 1, Body("Iron"));
        ItemDropTable outer = Always(), inner = Always(iron), never = Always(iron);
        outer.rolls = new DropAmount(1, 1);
        outer.nothingChance = 0f;
        outer.groups.Add(new ItemDropGroup { table = inner });
        outer.groups.Add(new ItemDropGroup { table = never, minTier = 5 });
        ItemDropManager.Instance.dropChanceMultiplier = 2f;
        var rolled = new List<ItemDropTable>();
        float chance = 0f;
        ItemDropManager.Supplier = new Supplier
        {
            supply = (drop, items) =>
            {
                rolled.AddRange(drop.rolled);
                chance = drop.chance;
            },
        };
        Assert.AreEqual(1, Dropped(outer, Someone()).Count);
        CollectionAssert.AreEqual(new[] { outer, inner }, rolled);
        Assert.AreEqual(2f, chance, 1e-4f, "the manager's Drop Chance counts for what a supplier adds too");
        CollectionAssert.AreEqual(new[] { outer }, new LootDrop(outer, 0, 1f, null, null).rolled, "whoever does not say so means the table alone");
    }

    [Test]
    public void ASuppliedPieceLiesThereWithItsWear()
    {
        Thing iron = Item("Iron Sword", 1, Body("Iron")), hers = Item("Ana's Sword", 1, Body("Ana"));
        ItemDropManager.Supplier = new Supplier { supply = (drop, items) => items[0] = new ItemStack(hers, 1) { values = new List<int> { 77 }, from = "unit 1" } };
        List<ItemPickable> lies = Dropped(Always(iron), Someone());
        Assert.AreEqual(1, lies.Count);
        Assert.AreSame(hers, lies[0].itemScriptableObject);
        CollectionAssert.AreEqual(new[] { 77 }, lies[0].DurabilityList);
    }

    [Test]
    public void WhatCannotLieInTheWorldGoesBack_AndTheTablesOwnThingDrops()
    {
        Thing iron = Item("Iron Sword", 1, Body("Iron")), ghost = Item("Without A Body");
        var s = new Supplier
        {
            supply = (drop, items) => items[0] = new ItemStack(ghost, 1) { from = "unit 1" },
            returned = stack => new ItemStack(iron, 1),
        };
        ItemDropManager.Supplier = s;
        List<ItemPickable> lies = Dropped(Always(iron), Someone());
        Assert.AreEqual(1, s.back, "it was given back");
        Assert.AreEqual(1, lies.Count);
        Assert.AreSame(iron, lies[0].itemScriptableObject);
    }

    [Test]
    public void WhoMakesAnItem_IsWhatItsOwnTableSays()
    {
        ItemSO sword = Item("Sword"), crown = Item("Crown"), both = Item("In Both");
        ItemDropTable outer = Always(sword, both), relics = Always(crown, both);
        outer.groups.Add(new ItemDropGroup { table = relics });
        Assert.AreEqual(LootMakers.AsInTheSettings, outer.MakersOf(sword));
        outer.makers = LootMakers.OnlyPlayers;
        Assert.AreEqual(LootMakers.OnlyPlayers, outer.MakersOf(sword));
        Assert.AreEqual(LootMakers.OnlyPlayers, outer.MakersOf(crown), "a table inside it that says nothing");
        relics.makers = LootMakers.ServerMade;
        Assert.AreEqual(LootMakers.ServerMade, outer.MakersOf(crown), "one that says so itself");
        Assert.AreEqual(LootMakers.ServerMade, outer.MakersOf(both), "protected in one of them is protected");
        Assert.AreEqual(LootMakers.OnlyPlayers, outer.MakersOf(sword));
        relics.groups.Add(new ItemDropGroup { table = outer });
        Assert.AreEqual(LootMakers.ServerMade, outer.MakersOf(crown), "tables that roll each other end all the same");
    }

    [Test]
    public void ATableWithOnlyAPlayersPieceInIt_HasNothingOfItsOwn()
    {
        var t = Keep(ScriptableObject.CreateInstance<ItemDropTable>());
        var errors = new List<string>();
        var warnings = new List<string>();
        t.Validate(errors, warnings);
        StringAssert.Contains("never drops anything", warnings.Single());
        warnings.Clear();
        t.playersChance = 0.3f;
        t.Validate(errors, warnings);
        Assert.IsTrue(t.IsEmpty, "without the Black Market nothing comes out of it");
        StringAssert.Contains("Black Market", warnings.Single());
        t.guaranteed.Add(Entry(Item("Coin", 1, Body("Coin"))));
        warnings.Clear();
        t.Validate(errors, warnings);
        Assert.IsFalse(t.IsEmpty);
        Assert.AreEqual(0, errors.Count + warnings.Count);
    }
}
#endif
