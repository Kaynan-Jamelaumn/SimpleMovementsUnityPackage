#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GameNet;
using SimpleMovements.Validation;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>One thing the player market needs: there or not, in a sentence, with what puts it right.</summary>
internal sealed class PlayerMarketCheck
{
    public bool ok, onlyANote;
    /// <summary>Nothing is missing, it is only good to know: it is not counted, and stands nowhere but on the page.</summary>
    public bool goodToKnow;
    public string text, button, tooltip;
    public Action fix;
    public Object show;
    /// <summary>The button opens this list under the line: each with what a click on it shows.</summary>
    public List<(string text, Object show)> list;
}

/// <summary>
/// Looks whether everything is there that a market between players needs: an Item Database that knows the project's items, a clerk, money that is kept.
/// Silent while it is off. Shown in the Player Market window and in the Project Validator.
/// </summary>
[InitializeOnLoad]
internal static class PlayerMarketChecks
{
    private static List<PlayerMarketCheck> known = new List<PlayerMarketCheck>();
    private static double until;
    // (The items of the project, by their ids: looked for again when something in the project changed.)
    private static string[] items;

    static PlayerMarketChecks()
    {
        EditorApplication.projectChanged += () =>
        {
            items = null;
            Again();
        };
        // (Ctrl+Z while the game runs: the running market follows the settings again.)
        Undo.undoRedoPerformed += () =>
        {
            Again();
            if (Application.isPlaying && PlayerMarket.IsOn)
                PlayerMarket.Apply();
        };
        ProjectValidator.ValidateProject += (checks, issues) =>
        {
            if ((checks & (ValidationChecks.ProjectAssets | ValidationChecks.GameSetup)) == 0)
                return;
            foreach (PlayerMarketCheck c in Look(false))
            {
                if (c.ok)
                    continue;
                // (What only may be missing - a clerk, who can stand in a scene that is not open - is not put there by Fix All.)
                bool fix = c.fix != null && c.show == null;
                var issue = new ValidationIssue(c.onlyANote ? IssueSeverity.Info : IssueSeverity.Warning, "Player Market", c.text + (fix && c.onlyANote ? " (Items ▸ Player Market... has a button for it.)" : ""), c.show != null ? c.show : PlayerMarketSettings.Instance);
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
    public static IReadOnlyList<PlayerMarketCheck> Now
    {
        get
        {
            if (Event.current != null && Event.current.type == EventType.Layout && EditorApplication.timeSinceStartup >= until)
            {
                known = Look(true);
                until = EditorApplication.timeSinceStartup + 1.0;
            }
            return known;
        }
    }

    public static void Again() => until = 0;

    /// <summary>Looks at everything. <paramref name="page"/>: also at what is only good to know.</summary>
    public static List<PlayerMarketCheck> Look(bool page)
    {
        var list = new List<PlayerMarketCheck>();
        if (!PlayerMarket.IsOn)
            return list;
        void Add(bool ok, string text, string button = null, string tooltip = null, Action fix = null, bool onlyANote = false, Object show = null) =>
            list.Add(new PlayerMarketCheck { ok = ok, text = text, button = button, tooltip = tooltip, fix = fix, onlyANote = onlyANote, show = show });

        Add(true, "It is turned on, and the game finds its settings.");

        ItemDatabase db = SMAssets.Load<ItemDatabase>(SMAssets.Databases, ItemDatabase.ResourcesName);
        items ??= AssetDatabase.FindAssets("t:ItemSO").Distinct().ToArray();
        List<string> missing = Missing(db);
        const string where = "(Setup ▸ Create Settings and Databases ▸ Item Database).";
        if (items.Length == 0)
            Add(true, "Your project has no items of its own yet. What the game makes by itself can be sold: bars, herbs, forged things.");
        else if (db == null)
            Add(false, $"There is no Item Database yet: nobody can sell the items of your project ({items.Length:#,0}), only what the game makes by itself.", "Create", "Makes one that knows every item of the project " + where, BuildItemDatabase);
        else if (missing.Count > 0)
            Add(false, missing.Count == 1 ? $"1 item is not in the Item Database, so nobody can sell it: {missing[0]}." : $"{missing.Count:#,0} items are not in the Item Database, so nobody can sell them: {PlayerMarketPage.Names(missing)}.",
                "Add Them", "Puts every item of the project into the Item Database " + where, BuildItemDatabase);
        else
            Add(true, $"The Item Database knows all items of your project ({items.Length:#,0}).");

        PlayerMarketClerk clerk = UnityVersionCompat.FindObjectsByType<PlayerMarketClerk>(FindObjectsInactive.Exclude).FirstOrDefault();
        if (clerk != null)
            Add(true, $"The clerk: {(clerk.Npc != null ? clerk.Npc.DisplayName : clerk.name)}, in the scene {clerk.gameObject.scene.name}.", "Show", null, null, false, clerk.gameObject);
        else
            Add(false, "There is no market clerk in the open scenes. Players sell, buy and order at one." + (Application.isPlaying ? " (One made while the game runs is gone when it stops: make it before you press Play.)" : ""), "Create Clerk", "Makes one where you look in the Scene view, on the ground (in the City scene when it is open). Or select an NPC and use Characters ▸ NPCs ▸ Create Market Clerk.",
                () => PlayerMarketMenus.CreateClerk(null), true);

        CurrencyDefinition money = PlayerMarketSettings.Instance.Money;
        if (money.IsItemBacked)
            Add(true, $"Everything is paid in {money.DisplayName}, which players carry in their bags.");
        else if (money.KeepBetweenSessions)
            Add(true, $"Everything is paid in {money.DisplayName}, and purses are kept between sessions.");
        else
            Add(false, $"{money.DisplayName} is not kept between sessions: everybody would come back with new money. In a network session the player market does not deal in it.", "Keep It", "Turns on Keep Between Sessions in the currency.", () => KeepMoney(money));

        if (!page)
            return list;
        void Know(string text, string button = null, string tooltip = null, Object show = null, List<(string, Object)> more = null) =>
            list.Add(new PlayerMarketCheck { text = text, button = button, tooltip = tooltip, onlyANote = true, goodToKnow = true, show = show, list = more });
        if (!PersistenceSettings.IsConfigured)
            Know(money.IsItemBacked ? $"When the game ends, bags are lost, and the {money.DisplayName} in them; the player market is kept. Only a character database keeps bags."
                : "When the game ends, bags are lost; purses and the player market are kept. Only a character database keeps bags.");
        else if (!PersistenceSettings.Instance.allowUnorderedFlows)
            Know("On a server with accounts players cannot craft, brew or farm anything to sell: Allow Unordered Flows is off in the Persistence Settings (a crash between two files could double an item). The player market itself works.", "Show", null, PersistenceSettings.Instance);

        List<(Merchant who, List<ItemSO> what)> rivals = Rivals();
        List<string> theirs = rivals.SelectMany(r => r.what).Distinct().Select(i => i.Name).ToList();
        if (theirs.Count > 0)
            Know($"Your merchants sell {(theirs.Count == 1 ? "a thing" : $"{theirs.Count:#,0} things")} that players gather or make: {PlayerMarketPage.Names(theirs)}. While they do, hardly anybody will sell {(theirs.Count == 1 ? "it" : "these")} here.",
                "Show", "Lists who sells what.", null, rivals.Select(r => ($"{r.who.ShopName}: {string.Join(", ", r.what.Select(i => i.Name))}", (Object)r.who.gameObject)).ToList());
        return list;
    }

    // ------------------------------------------------------------------ items

    /// <summary>The items of the project that the database does not name. Only ids are compared, and their files are named: nothing is loaded for it.</summary>
    private static List<string> Missing(ItemDatabase db)
    {
        var named = new HashSet<string>(db != null ? db.items.Where(e => e.item != null).Select(e => e.id) : Enumerable.Empty<string>());
        return items.Where(id => !named.Contains(id)).Select(id => Path.GetFileNameWithoutExtension(AssetDatabase.GUIDToAssetPath(id))).ToList();
    }

    private static void BuildItemDatabase()
    {
        Object[] selected = Selection.objects;
        GameNet.EditorTools.NetworkSetupMenu.BuildItemDatabase();
        Selection.objects = selected;   // (it selects the database; whoever pressed a button here wants to stay here)
        if (ItemDatabase.Instance == null)
            ItemDatabase.Override(SMAssets.Load<ItemDatabase>(SMAssets.Databases, ItemDatabase.ResourcesName));
        PlayerMarketCatalogue.Forget();
    }

    /// <summary>
    /// The merchants of the open scenes that stock what players gather or make: materials, food and potions (by the Item Type), and what a crafting design is
    /// modelled on.
    /// </summary>
    private static List<(Merchant who, List<ItemSO> what)> Rivals()
    {
        CraftRules rules = CraftDatabase.Instance.Rules;
        var models = new HashSet<ItemSO>(rules.Designs.Select(rules.TemplateOf).Where(t => t != null));
        bool OfPlayers(ItemSO i) => i.ItemType == ItemType.Material || i.ItemType == ItemType.Food || i.ItemType == ItemType.Potion || models.Contains(i);
        return UnityVersionCompat.FindObjectsByType<Merchant>(FindObjectsInactive.Exclude)
            .Select(m => (who: m, what: m.AllEntries().Where(e => e != null && e.item != null && OfPlayers(e.item)).Select(e => e.item).Distinct().ToList()))
            .Where(r => r.what.Count > 0).OrderBy(r => r.who.ShopName).ToList();
    }

    // ------------------------------------------------------------------ money

    private static void KeepMoney(CurrencyDefinition money)
    {
        var so = new SerializedObject(money);
        so.FindProperty("keepBetweenSessions").boolValue = true;
        so.ApplyModifiedProperties();
        AssetDatabase.SaveAssets();
    }
}
#endif
