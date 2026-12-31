#if UNITY_INCLUDE_TESTS
using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// What the Black Market's tests share: a project of its own (settings that are on, a drop manager, crafting designs with templates), items a
/// table gives, pieces players made, and characters. Everything is taken away again.
/// </summary>
public abstract class BlackMarketBench
{
    protected sealed class Blade : WeaponSO
    {
        public Blade Is(string called, WeaponCategory category, float worth, GameObject body, ToolType tool = ToolType.None, int stack = 1)
        {
            ((Object)this).name = called;
            name = called;
            price = worth;
            prefab = body;
            stackMax = stack;
            maxDurability = durability = 100;
            toolType = tool;
            SetStats(category, 5, 8, 0, 1, 0, WeaponScaling.Strength);
            SetAction(AttackType.Normal, new AttackAction { actionName = "Slash" });
            return this;
        }
    }

    protected sealed class Plate : ArmorSO
    {
        public Plate Is(string called, ArmorSlotType slot, float worth, GameObject body)
        {
            ((Object)this).name = called;
            name = called;
            price = worth;
            prefab = body;
            stackMax = 1;
            maxDurability = durability = 100;
            SetArmorStats(slot, 5, 0, null);
            return this;
        }
    }

    protected sealed class Thing : ItemSO
    {
        public Thing Is(string called, float worth, GameObject body)
        {
            ((Object)this).name = called;
            name = called;
            price = worth;
            prefab = body;
            stackMax = 20;
            return this;
        }
    }

    protected const string Sword = "weapon:Sword", Helmet = "wear:Helmet";

    protected BlackMarketSettings settings;
    protected ItemDropManager manager;
    protected ItemDropTable chest;
    protected CraftRules rules;
    protected GameObject body;
    private readonly List<Object> made = new List<Object>();

    protected T Keep<T>(T o) where T : Object
    {
        made.Add(o);
        return o;
    }

    [SetUp]
    public virtual void Begin()
    {
        ItemDatabase.AddSource(CraftItems.ItemSource);   // (registered before the first scene in Play Mode; tests do it themselves)
        body = Keep(GameObject.CreatePrimitive(PrimitiveType.Cube));
        body.name = "Body";
        // (The crafting designs that are built in, whatever the project has.)
        var crafting = Keep(ScriptableObject.CreateInstance<CraftDatabase>());
        CraftDefaults.Fill(crafting);
        CraftDatabase.Override(crafting);
        rules = crafting.Rules;
        foreach (CraftDesign d in rules.Designs)
            rules.SetTemplate(d.id, d.IsWeaponLike ? (ItemSO)Template(d) : Keep(ScriptableObject.CreateInstance<Plate>()).Is(d.Name + " Template", d.armorSlot, 0, body));
        BlackMarketGoods.Forget();
        manager = Keep(ScriptableObject.CreateInstance<ItemDropManager>());
        chest = Table();
        manager.chestTable = chest;
        ItemDropManager.Override(manager);
        settings = Keep(ScriptableObject.CreateInstance<BlackMarketSettings>());
        settings.enabled = true;
        settings.deliveryMinutes = 0;
        BlackMarketSettings.Override(settings);
        Open();
    }

    private Blade Template(CraftDesign d) => Keep(ScriptableObject.CreateInstance<Blade>()).Is(d.Name + " Template", d.weaponCategory, 0, body, d.toolType);

    [TearDown]
    public virtual void End()
    {
        BlackMarket.UseForTests(null);
        BlackMarketSettings.Override(null);
        BlackMarket.Apply();
        ItemDropManager.Supplier = null;
        ItemDropManager.Override(null);
        CraftDatabase.Override(null);
        BlackMarketGoods.Forget();
        foreach (Object o in made)
            if (o != null)
                Object.DestroyImmediate(o);
        made.Clear();
    }

    /// <summary>A new, empty market.</summary>
    protected BlackMarketBook Open(Func<bool> durable = null, Func<ItemSO, bool> keep = null, int seed = 1)
    {
        var book = new BlackMarketBook(settings.Rules);
        BlackMarket.UseForTests(book, durable, keep, seed);
        return book;
    }

    /// <summary>A table that always gives one of each item.</summary>
    protected ItemDropTable Table(params ItemSO[] items)
    {
        var t = Keep(ScriptableObject.CreateInstance<ItemDropTable>());
        t.rolls = new DropAmount(0, 0);
        foreach (ItemSO i in items)
            t.guaranteed.Add(new ItemDropEntry { item = i });
        return t;
    }

    protected Blade Iron(string name = "Iron Sword", float worth = 50, WeaponCategory category = WeaponCategory.Sword, int stack = 1) =>
        Keep(ScriptableObject.CreateInstance<Blade>()).Is(name, category, worth, body, ToolType.None, stack);

    /// <summary>What a player made after a design: worth its work and 10 of steel, unless said otherwise.</summary>
    protected ItemSO Made(string design = "arming_sword", float quality = 0.5f, string maker = "Ana", float material = 10f)
    {
        CraftDesign d = rules.Design(design);
        Assert.IsNotNull(d, design);
        return Keep(CraftItems.Build(rules, new CraftedItemRecord
        {
            id = Guid.NewGuid().ToString("N"), designId = d.id, name = "Steel " + d.Name, maker = maker, quality = quality, tier = CraftEvaluator.TierName(quality), inspected = true,
            price = (float)(d.price * (0.3 + 1.4 * quality)) + material, durability = 200,
        }));
    }

    /// <summary>Puts a piece into the market as if a player had sold it.</summary>
    protected BlackMarketUnit Sold(ItemSO item, string seller = "ana")
    {
        BlackMarketBook book = BlackMarket.Book;
        CraftedItemRecord r = BlackMarketGoods.MadeBy(item);
        BlackMarketOffer o = book.Offer(new BlackMarketPiece { kind = BlackMarketGoods.KindOf(item), worth = item.Price, work = BlackMarketGoods.WorkIn(item, r), condition = 1f });
        Assert.IsTrue(o.Taken, $"{item.Name}: {o.reason}");
        var u = new BlackMarketUnit { item = ItemDatabase.Id(item), mark = BlackMarketGoods.MarkOf(item), name = item.Name, maker = r.maker, seller = seller };
        book.Buy(o, u);
        return u;
    }

    protected CombatEntity Player(string name = "Ben") => Character(name, CombatEntity.EntityKind.Player);

    protected CombatEntity Character(string name, CombatEntity.EntityKind kind)
    {
        CombatEntity e = Keep(new GameObject(name)).AddComponent<CombatEntity>();
        // (Its components would say what it is; here it is told.)
        typeof(CombatEntity).GetProperty(nameof(CombatEntity.Kind)).SetValue(e, kind);
        return e;
    }
}
#endif
