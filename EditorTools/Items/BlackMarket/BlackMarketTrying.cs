#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// To see the Black Market work without forging for half an hour (buttons of its window, only while the game runs, where the rules run): a finished
/// piece in the player's bag, its sale, its delivery, and a chest that asks for it. Each does what the game itself does, and says what came of it.
/// </summary>
internal static class BlackMarketTrying
{
    private static CombatEntity Me => AnimalDirector.LocalPlayer();

    private static (string, MessageType) No(string why) => (why, MessageType.Warning);

    // ------------------------------------------------------------------ a piece

    /// <summary>Puts a piece that loot asks for into the player's bag.</summary>
    public static (string, MessageType) GiveAPiece()
    {
        CombatEntity me = Me;
        InventoryManager bag = me != null ? InventoryManager.For(me) : null;
        if (bag == null || !bag.IsAuthoritative)
            return No("There is no player of this machine with a bag here (on a client only the server can do it).");
        CraftDesign d = Wanted(BlackMarket.Book);
        if (d == null)
            return No("Loot asks for nothing a player could make of metal or wood: put plain weapons or armour into a drop table (page Settings, Is Everything There?).");
        ItemSO made = Make(d, MakerOf(me));
        if (made == null)
            return No($"'{d.Name}' could not be made.");
        if (bag.AddItem(made, 1) > 0)
            return No("Your bag is full.");
        return ($"{made.Name} is in your bag. Sell it to the dealer (or press Sell It For Me).", MessageType.Info);
    }

    /// <summary>A design loot asks for, that the dealer would take: one that is wanted most, of parts that are bars or blanks.</summary>
    private static CraftDesign Wanted(BlackMarketBook b)
    {
        CraftRules rules = CraftDatabase.Instance.Rules;
        bool Simple(CraftDesign d) => d.kind != CraftDesignKind.Jewelry && d.components.Any(c => c != null && !c.supply && (c.kind == CraftPieceKind.Metal || c.kind == CraftPieceKind.Wood)) &&
                                      (!d.IsWeaponLike || rules.TemplateOf(d) is WeaponSO w && WeaponSO.IsUsable(w.NormalAction));
        foreach (KeyValuePair<string, int> line in b.Sought().OrderByDescending(l => b.Level(l.Key, l.Value)).ThenByDescending(l => l.Value))
        {
            List<CraftDesign> fit = BlackMarketGoods.DesignsOf(line.Key).Where(d => Simple(d) && BlackMarketRules.GradeOf(d.price) >= line.Value).ToList();
            if (fit.Count > 0)
                return fit[UnityEngine.Random.Range(0, fit.Count)];
        }
        return null;
    }

    private static string MakerOf(CombatEntity me)
    {
        string name = PartySystem.NameOf(me);
        return string.IsNullOrWhiteSpace(name) ? "You" : name;
    }

    /// <summary>A finished piece out of thin air: steel and ash, decent work. The numbers are the design's own.</summary>
    private static ItemSO Make(CraftDesign d, string maker)
    {
        CraftRules rules = CraftDatabase.Instance.Rules;
        float quality = UnityEngine.Random.Range(0.45f, 0.85f);
        var r = new CraftedItemRecord
        {
            id = Guid.NewGuid().ToString("N"), designId = d.id, name = "Steel " + (d.Name.Length > 1 ? char.ToLowerInvariant(d.Name[0]) + d.Name.Substring(1) : d.Name), maker = maker, utc = DateTime.UtcNow.Ticks,
            quality = quality, tier = CraftEvaluator.TierName(quality), material = "steel", inspected = true, weight = 1.5f, price = d.price * (0.3f + 1.4f * quality) + 10f, durability = Mathf.Max(1, d.durability),
            damageMin = d.damageMin, damageMax = d.damageMax, critChance = d.critChance, critMultiplier = d.critMultiplier, knockback = d.knockback, toolDamage = d.toolDamage, defense = d.defense, magicDefense = d.magicDefense,
        };
        foreach (CraftComponentSpec c in d.components)
        {
            if (c == null || c.supply || c.kind != CraftPieceKind.Metal && c.kind != CraftPieceKind.Wood)
                continue;
            double length = Math.Max(20f, (c.shape.lengthMin + c.shape.lengthMax) * 0.5f);
            double width = c.shape.profile.Count > 0 ? Math.Max(4f, c.shape.profile.Max(p => p.width)) : 30, thickness = c.shape.profile.Count > 0 ? Math.Max(2f, c.shape.profile.Max(p => p.thickness)) : 6;
            CraftPiece part = c.kind == CraftPieceKind.Metal ? CraftDefaults.Bar(rules, length, width, thickness, ("iron", 0.994), ("carbon", 0.006)) : CraftDefaults.WoodBlank(rules, "ash", length, width, thickness);
            if (part == null)
                continue;
            part.intentDesign = d.id;
            part.intentRole = c.role;
            for (int i = 0; i < Mathf.Max(1, c.count); i++)
                r.componentJson.Add(JsonUtility.ToJson(part));
        }
        ItemSO item = CraftItems.Build(rules, r);
        CraftItems.Keep(item);
        return item;
    }

    // ------------------------------------------------------------------ the rest

    /// <summary>Sells the dearest piece in the player's bag, exactly as the dealer's window does.</summary>
    public static (string, MessageType) SellOne()
    {
        CombatEntity me = Me;
        if (me == null)
            return No("There is no player of this machine here.");
        BlackMarketAnswer a = BlackMarketService.Answer(me, new BlackMarketQuestion());
        BlackMarketBagRow row = a.bag.FirstOrDefault(r => r.price > 0);
        if (row == null)
            return No(a.closed.Length > 0 ? a.closed : a.bag.Count > 0 ? $"He takes none of it: {a.bag[0].name} - {a.bag[0].reason}" : "You carry nothing made by a player.");
        a = BlackMarketService.Answer(me, new BlackMarketQuestion { sell = row.item, area = row.area, index = row.index, price = row.price, click = Guid.NewGuid().ToString("N") });
        return ($"{row.name}: {a.message}", a.sold ? MessageType.Info : MessageType.Warning);
    }

    public static (string, MessageType) DeliverNow()
    {
        int n = BlackMarket.Book != null ? BlackMarket.Book.Stock.Count : 0;
        BlackMarket.DeliverNow();
        return n > 0 ? ($"{n} piece{(n == 1 ? "" : "s")} can be found now.", MessageType.Info) : No("Nothing was sold to him yet.");
    }

    /// <summary>
    /// Rolls the chests' table until it asks for something that waits - or the first other table that does, when that one never will - and drops
    /// that roll before the player. The market is asked once, as by one chest.
    /// </summary>
    public static (string, MessageType) OpenAChest()
    {
        CombatEntity me = Me;
        BlackMarketBook b = BlackMarket.Book;
        if (me == null || b == null)
            return No("There is no player of this machine here.");
        if ((BlackMarketSettings.Instance.askedBy & BlackMarketSources.Chests) == 0)
            return No("Chests do not ask in this project (page Settings, Who Asks).");
        ItemDropManager m = ItemDropManager.Instance;
        List<ItemDropTable> tables = m.AllTables().Where(BlackMarket.MayAsk).OrderByDescending(t => t == m.chestTable).ToList();
        if (tables.Count == 0)
            return No("The Item Drop Manager has no table for chests.");
        int tries = b.Stock.Any(b.IsThere) ? 2000 : 1;
        LootDrop drop = default;
        List<ItemStack> items = null;
        bool found = false;
        foreach (ItemDropTable t in tables)
        {
            int tiers = Deepest(t) + 1;
            for (int i = 0; i < tries && !found; i++)
            {
                var rolled = new List<ItemDropTable>();
                List<ItemStack> roll = ItemDropManager.Roll(t, i % tiers, 1f, null, rolled);
                found = Asks(b, t, roll, rolled, out float chance);
                if (found || items == null)
                    (drop, items) = (new LootDrop(t, i % tiers, chance, null, me, rolled), roll);
            }
            if (found)
                break;
        }
        ItemDropManager.Supplier?.Supply(drop, items);
        ItemDropManager.Spawn(drop.table, items, me.Position + me.transform.forward * 1.5f, me.gameObject);
        ItemStack his = items.Find(s => s.from != null);
        if (his.item != null)
            return ($"{his.item.Name} came out of '{drop.table.Name}', made by a player.", MessageType.Info);
        string own = $"'{drop.table.Name}' gave what stands in it";
        if (b.Stock.Count == 0)
            return (own + (b.Save.lost.Count > 0 ? ": what was sold is unknown on this machine (see the Console)." : ": nobody has sold anything yet."), MessageType.Info);
        if (tries == 1)
            return (own + ": what was sold is still on its way (Into The Loot Now).", MessageType.Info);
        if (found)
            return (own + " this time (Half And Half): try again.", MessageType.Info);
        return No($"{own}. None of your tables asks for what waits: {BlackMarket.Words(b.Stock[0].kind, b.Stock[0].grade)}.");
    }

    /// <summary>Does a roll ask for a piece that waits? One that may come on top is made certain by <paramref name="chance"/>.</summary>
    private static bool Asks(BlackMarketBook b, ItemDropTable t, List<ItemStack> roll, List<ItemDropTable> rolled, out float chance)
    {
        chance = 1f;
        foreach (ItemDropTable one in rolled)
        {
            GearGroups gear = one.playersGear & BlackMarketSettings.Instance.buys;
            if (one.playersChance <= 0f || !b.Stock.Any(u => b.IsThere(u) && (BlackMarketGoods.GroupOf(u.kind) & gear) != 0))
                continue;
            chance = 1f / one.playersChance;
            return true;
        }
        return roll.Exists(s => BlackMarket.MakersOf(t, s.item) != LootMakers.ServerMade && BlackMarket.Asks(s.item, out string kind, out double worth, out _) &&
                                b.Find(kind, BlackMarketRules.GradeOf(worth), u => true) != null);
    }

    /// <summary>The highest tier at which something in a table begins to drop.</summary>
    private static int Deepest(ItemDropTable t, int depth = 0)
    {
        int most = 2;
        if (t == null || depth > 8)
            return most;
        foreach (ItemDropEntry e in t.guaranteed.Concat(t.pool))
            most = Mathf.Max(most, e != null ? e.minTier : 0);
        foreach (ItemDropGroup g in t.groups)
            if (g?.table != null)
                most = Mathf.Max(most, Mathf.Max(g.minTier, Deepest(g.table, depth + 1)));
        return most;
    }
}
#endif
