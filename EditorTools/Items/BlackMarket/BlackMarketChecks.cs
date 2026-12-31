#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using SimpleMovements.Validation;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>What of a drop table a player's piece can take the place of, and what not.</summary>
internal sealed class BlackMarketTableView
{
    /// <summary>Items a player's piece may come instead of, items it may come with, weapons and armour altogether, and those nobody gave a price.</summary>
    public readonly List<ItemSO> instead = new List<ItemSO>(), with = new List<ItemSO>(), gear = new List<ItemSO>(), unpriced = new List<ItemSO>();

    public BlackMarketTableView(ItemDropTable t)
    {
        var items = new HashSet<ItemSO>();
        t.CollectItems(items);
        foreach (ItemSO i in items.OrderBy(i => i.Name))
        {
            if (BlackMarketGoods.KindOf(i) != null)
                gear.Add(i);
            if (BlackMarket.MakersOf(t, i) == LootMakers.ServerMade || !BlackMarket.Asks(i, out _, out _, out bool onTop))
                continue;
            (onTop ? with : instead).Add(i);
            if (BlackMarketGoods.Rolled(i, out _, out _, out bool priced) && !priced)
                unpriced.Add(i);
        }
    }

    public bool CanAsk => instead.Count + with.Count > 0;
}

/// <summary>One thing the Black Market needs: there or not, in a sentence, with what puts it right.</summary>
internal sealed class BlackMarketCheck
{
    public bool ok, onlyANote;
    public string text, button, tooltip;
    public Action fix;
    public Object show;
}

/// <summary>
/// Looks whether everything is there that a Black Market needs: something in the drop tables that players can make, a dealer, a workshop, attacks
/// for crafted weapons, and accounts that may craft. Silent while it is off. Shown in the Black Market window and in the Project Validator.
/// </summary>
[InitializeOnLoad]
internal static class BlackMarketChecks
{
    private static List<BlackMarketCheck> known = new List<BlackMarketCheck>();
    private static double until;

    static BlackMarketChecks()
    {
        ProjectValidator.ValidateProject += (checks, issues) =>
        {
            if ((checks & (ValidationChecks.ProjectAssets | ValidationChecks.GameSetup)) == 0)
                return;
            foreach (BlackMarketCheck c in Look())
            {
                if (c.ok)
                    continue;
                // (What only may be missing - a dealer, who can stand in a scene that is not open - is not put there by Fix All.)
                bool fix = c.fix != null && c.show == null;
                var issue = new ValidationIssue(c.onlyANote ? IssueSeverity.Info : IssueSeverity.Warning, "Black Market", c.text + (fix && c.onlyANote ? " (Items ▸ Black Market... has a button for it.)" : ""), c.show != null ? c.show : BlackMarketSettings.Instance);
                if (fix && !c.onlyANote)
                    issue.WithFix(c.button, () =>
                    {
                        c.fix();
                        return true;
                    });
                issues.Add(issue);
            }
        };
    }

    /// <summary>What is there and what is missing; looked at again when it is a second old (only in a layout pass: a window counts what it draws).</summary>
    public static IReadOnlyList<BlackMarketCheck> Now
    {
        get
        {
            if (Event.current != null && Event.current.type == EventType.Layout && EditorApplication.timeSinceStartup >= until)
            {
                known = Look();
                until = EditorApplication.timeSinceStartup + 1.0;
            }
            return known;
        }
    }

    public static void Again() => until = 0;

    public static List<BlackMarketCheck> Look()
    {
        var list = new List<BlackMarketCheck>();
        if (!BlackMarket.IsOn)
            return list;
        void Add(bool ok, string text, string button = null, string tooltip = null, Action fix = null, bool onlyANote = false, Object show = null) =>
            list.Add(new BlackMarketCheck { ok = ok, text = text, button = button, tooltip = tooltip, fix = fix, onlyANote = onlyANote, show = show });

        BlackMarketSettings s = BlackMarketSettings.Instance;
        ItemDropManager m = ItemDropManager.Instance;
        List<ItemDropTable> tables = m.AllTables().Where(BlackMarket.MayAsk).ToList();
        var kinds = new List<string>();
        var unpriced = new List<ItemSO>();
        bool any = false, kept = false, notBought = false;
        foreach (ItemDropTable t in tables)
        {
            var view = new BlackMarketTableView(t);
            any |= (BlackMarket.OnTop(t) & s.buys) != 0;
            unpriced.AddRange(view.unpriced.Except(unpriced));
            foreach (ItemSO i in view.gear)
            {
                kept |= BlackMarket.Asks(i, out _, out _, out _);   // (it could be swapped, but its table gives its own)
                notBought |= i.CanBeSold && !BlackMarketGoods.IsSpecial(i) && BlackMarketGoods.Rolled(i, out string of, out _, out _) && (BlackMarketGoods.GroupOf(of) & s.buys) == 0;
            }
            foreach (ItemSO i in view.instead.Concat(view.with))
                if (BlackMarket.Asks(i, out string kind, out _, out _) && !kinds.Contains(kind))
                    kinds.Add(kind);
        }
        string names = string.Join(", ", kinds.Select(BlackMarketGoods.NameOf).Take(5)) + (kinds.Count > 5 ? $" and {kinds.Count - 5} more" : "");
        if (s.askedBy == BlackMarketSources.None)
            Add(false, "Nobody asks: choose chests or mobs under Who Asks.", "Let Chests And Mobs Ask", "Chests, bosses, elites and mobs.",
                () => SMEditorGUI.Change(s, "Who asks", () => s.askedBy = BlackMarketSources.Chests | BlackMarketSources.Bosses | BlackMarketSources.Elites | BlackMarketSources.Mobs));
        else if (kinds.Count > 0)
            Add(true, $"Loot can ask for {names}{(any ? ", and for a player's piece on top" : "")}.");
        else if (any)
            Add(true, "Some drop tables give a player's piece on top.");
        else if (!AssetDatabase.Contains(m))
            Add(false, "There is no Item Drop Manager yet: chests and mobs have no drop tables to ask with.", "Create", "Makes one, with a table for chests and one for urns and barrels.", ItemDropMenu.CreateManager);
        else if (m.chestTable == null)
            Add(false, "Chests have no drop table: nothing asks for what players make.", "New Table", "Makes a table for all chests that have none of their own, which gives a player's piece now and then.", () =>
            {
                ItemDropTable t = ItemDropMenu.CreateTable(m, "Chest Drops", false);
                SMEditorGUI.Change(m, "Table for chests", () => m.chestTable = t);
                GiveOnTop(t);
            });
        else
        {
            string why = "Nothing in your drop tables is something players could make instead: they hold no plain weapons or armour.";
            if (kept)
                why = "Your drop tables hold plain weapons and armour, but they always give their own: " + (s.loot == LootMakers.ServerMade ? "Who Makes The Loot is Only In Some Tables." : "they are Server-Made (Your Drop Tables).");
            else if (notBought)
                why = "Your drop tables hold plain weapons and armour, but of kinds the dealer does not buy (He Buys): loot does not ask for those.";
            else if (m.AllTables().Any(t => !BlackMarket.MayAsk(t) && new BlackMarketTableView(t).CanAsk))
                why = "What players could make stands only in the tables of those who do not ask (Who Asks).";
            Add(false, why, "Let Chests Give Some", $"'{m.chestTable.Name}' gives a player's piece on top, one time in four. (Or put plain weapons and armour into it.)", () => GiveOnTop(m.chestTable));
        }

        const BlackMarketSources fallen = BlackMarketSources.Mobs | BlackMarketSources.Elites | BlackMarketSources.Bosses;
        if ((s.askedBy & fallen) != 0 && m.mobTable == null && m.eliteTable == null && m.bossTable == null && AssetDatabase.Contains(m))
            Add(false, "Mobs have no drop table in the Item Drop Manager: only those with a table of their own ask.", "New Table For Mobs", "Makes a table that every mob without one of its own drops from.",
                () => SMEditorGUI.Change(m, "Table for mobs", () => m.mobTable = ItemDropMenu.CreateTable(m, "Mob Drops", false)), true);

        BlackMarketDealer dealer = UnityVersionCompat.FindObjectsByType<BlackMarketDealer>(FindObjectsInactive.Exclude).FirstOrDefault();
        if (dealer != null)
            Add(true, $"The dealer: {(dealer.Npc != null ? dealer.Npc.DisplayName : dealer.name)}, in the scene {dealer.gameObject.scene.name}.", "Show", null, null, false, dealer);
        else
            Add(false, "There is no dealer in the open scenes. Players sell to him what they made.", "Create Dealer", "Makes one where you look in the Scene view, on the ground (in the City scene when it is open). Or select an NPC and use Characters ▸ NPCs ▸ Create Black Market Dealer.",
                () => BlackMarketMenus.CreateDealer(null), true);

        if (UnityVersionCompat.FindObjectsByType<CraftStation>(FindObjectsInactive.Exclude).Length > 0)
            Add(true, "There is a workshop to make things at.");
        else
            Add(false, "There is no workshop in the open scenes. What players sell they make at one.", "Create Smithy", "Forge, anvil, quench tank and grinder, where you look in the Scene view. More kinds: Professions ▸ Crafting ▸ Create Station.",
                () => CraftingEditorTools.CreateStation(CraftingEditorTools.StationPreset.Smithy), true);

        CraftRules rules = CraftDatabase.Instance.Rules;
        int unarmed = rules.Designs.Count(d => d.IsWeaponLike && !(rules.TemplateOf(d) is WeaponSO w && WeaponSO.IsUsable(w.NormalAction)));
        if (unarmed > 0)
            Add(false, $"{unarmed} kinds of crafted weapons have no attacks yet: the dealer does not take those, for nobody could fight with them.", "Create Design Templates", "Gives every crafting design a weapon with the moves of its kind (Professions ▸ Crafting ▸ Create Design Templates).", () =>
            {
                CraftingEditorTools.CreateDesignTemplates(CraftingEditorTools.ProjectDatabase(false), false);
                BlackMarketGoods.Forget();
            });

        if (GameNet.PersistenceSettings.IsConfigured && !GameNet.PersistenceSettings.Instance.allowUnorderedFlows)
            Add(false, "On a server with accounts nobody can forge anything: Allow Unordered Flows is off in the Persistence Settings (a crash between two files could double an item). There the market stays closed, and every table gives what stands in it.",
                "Show", null, null, true, GameNet.PersistenceSettings.Instance);

        if (unpriced.Count > 0)
            Add(false, $"{unpriced.Count} thing{(unpriced.Count == 1 ? "" : "s")} in your tables ha{(unpriced.Count == 1 ? "s" : "ve")} no price: {string.Join(", ", unpriced.Take(4).Select(i => i.Name))}{(unpriced.Count > 4 ? "..." : "")}. What players make is measured by it; now they count as middling ones.",
                "Show", null, null, true, unpriced[0]);
        return list;
    }

    private static void GiveOnTop(ItemDropTable t) => SMEditorGUI.Change(t, "A player's piece on top", () =>
    {
        t.playersChance = 0.25f;
        t.playersGear = GearGroups.All;
    });
}
#endif
