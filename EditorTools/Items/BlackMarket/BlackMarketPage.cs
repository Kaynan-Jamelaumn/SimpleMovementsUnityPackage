#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// The Black Market's switch and settings, drawn the same wherever one looks for them: in its window, in the Item Drop Manager and in the inspector
/// of the settings; and the part of a drop table's inspector about players' work.
/// </summary>
[InitializeOnLoad]
internal static class BlackMarketPage
{
    private static readonly LootMakers[] makersOfAll = { LootMakers.PlayersFirst, LootMakers.HalfAndHalf, LootMakers.OnlyPlayers, LootMakers.ServerMade };
    private static readonly GUIContent[] makersOfAllNames = { new GUIContent("Players First"), new GUIContent("Half And Half"), new GUIContent("Only Players"), new GUIContent("Only In Some Tables") };
    private static readonly LootMakers[] makersOfOne = { LootMakers.AsInTheSettings, LootMakers.ServerMade, LootMakers.PlayersFirst, LootMakers.HalfAndHalf, LootMakers.OnlyPlayers };
    private static readonly GUIContent[] makersOfOneNames = { new GUIContent("As In The Settings"), new GUIContent("Server-Made"), new GUIContent("Players First"), new GUIContent("Half And Half"), new GUIContent("Only Players") };

    private static readonly (string name, BlackMarketSources flag, string tip)[] sources =
    {
        ("Chests", BlackMarketSources.Chests, "Dungeon chests, and what your own scripts drop with a looter."), ("Bosses", BlackMarketSources.Bosses, ""), ("Elites", BlackMarketSources.Elites, ""),
        ("Mobs", BlackMarketSources.Mobs, "Ordinary mobs that a player killed."), ("Urns And Barrels", BlackMarketSources.Breakables, "And crates, and everything else that breaks."),
    };
    private static readonly (string name, GearGroups flag, string tip)[] groups =
    {
        ("Weapons", GearGroups.Weapons, ""), ("Tools", GearGroups.Tools, "Pickaxes, hatchets, scythes."), ("Armour", GearGroups.Armour, "Everything worn, from helmets to boots, cloaks and belts too."), ("Shields", GearGroups.Shields, ""),
        ("Jewellery", GearGroups.Jewellery, "Rings, amulets, trinkets. Those in your tables nearly always have a power: they stay, and a player's one comes with them."),
    };

    private static readonly Dictionary<ItemDropTable, (int stamp, double at, BlackMarketTableView view)> views = new Dictionary<ItemDropTable, (int, double, BlackMarketTableView)>();
    private static SerializedObject settings;
    private static Action later;

    static BlackMarketPage()
    {
        LootEditors.PlayersBringLoot = () => BlackMarket.IsOn;
        LootEditors.InManager = m =>
        {
            if (SMEditorGUI.Section("DropManager.BlackMarket", "Black Market", BlackMarket.IsOn ? "on" : "off", true, "Weapons and armour that players made and sold come out of chests and mobs, as in Albion Online."))
                Draw(false);
        };
        LootEditors.InTable = DrawTable;
    }

    // ------------------------------------------------------------------ the whole page

    /// <summary>The switch, what is missing, and the settings. <paramref name="whole"/>: with everything (else the part one needs beside the drop tables, and a way to the window).</summary>
    public static void Draw(bool whole)
    {
        BlackMarketSettings s = BlackMarketSettings.Instance;
        bool on = s != null && s.enabled;
        Switch(s, on);
        if (on)
        {
            Checks(whole);
            if (settings == null || settings.targetObject != s)
                settings = new SerializedObject(s);
            settings.Update();
            if (whole)
                Settings(s);
            else
            {
                Makers(s);
                GUILayout.Space(2f);
                if (GUILayout.Button(SMEditorGUI.Text("Dealer, Prices, And What Happens Now...", "Opens the Black Market window.")))
                    BlackMarketEditorWindow.Open();
            }
            if (settings.ApplyModifiedProperties())
            {
                BlackMarketChecks.Again();
                if (Application.isPlaying)
                    BlackMarket.Apply();
            }
        }
        if (later == null || Event.current.type == EventType.Layout)
            return;
        Action now = later;
        later = null;
        now();
        BlackMarketChecks.Again();
        views.Clear();
        GUIUtility.ExitGUI();
    }

    private static void Switch(BlackMarketSettings s, bool on)
    {
        using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
        {
            var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect(false, 24f));
            if (GUI.Button(SMEditorGUI.Middle(row.Right(96f), 22f), on ? "Turn Off" : "Turn On"))
                later = () => TurnOn(!on);
            SMEditorGUI.Paint(SMEditorGUI.Middle(row.Left(10f, 6f), 10f), on ? SMEditorGUI.Good : new Color(0.5f, 0.5f, 0.5f, 0.6f));
            GUI.Label(row.rest, on ? "The Black Market is ON" : "The Black Market is OFF", SMEditorGUI.Title);
            SMEditorGUI.Explain(on
                ? "A chest or a mob that would give plain weapons or armour asks first whether a player has sold one. A dealer buys what players make, and pays more for what loot asks for."
                : "Every drop table gives what stands in it. Turned on, weapons and armour in chests and on mobs can be pieces that players made and sold to a dealer, who pays by supply and demand - as in Albion Online." +
                  (s != null ? " What he holds from before is kept until then." : ""));
        }
    }

    /// <summary>The switch. Turning it on makes the settings when the project has none.</summary>
    public static BlackMarketSettings TurnOn(bool on)
    {
        BlackMarketSettings s = BlackMarketSettings.Instance;
        if (s == null)
        {
            if (!on)
                return null;
            s = SMAssetsEditor.FindOrCreate<BlackMarketSettings>(SMAssets.Settings, BlackMarketSettings.ResourcesName, null, false);
            BlackMarketSettings.Override(null);
        }
        SMEditorGUI.Change(s, on ? "Turn the Black Market on" : "Turn the Black Market off", () => s.enabled = on);
        AssetDatabase.SaveAssets();
        if (Application.isPlaying)
            BlackMarket.Apply();
        return s;
    }

    private static void Checks(bool all)
    {
        IReadOnlyList<BlackMarketCheck> list = BlackMarketChecks.Now;
        int missing = list.Count(c => !c.ok);
        if (all && !SMEditorGUI.Section("BlackMarket.Checks", "Is Everything There?", missing == 0 ? "yes" : $"{missing} thing{(missing == 1 ? "" : "s")} to look at"))
            return;
        foreach (BlackMarketCheck c in list)
        {
            // (Beside the drop tables only what is wrong; the window shows all of it.)
            if (c.ok && !all || c.onlyANote && !all)
                continue;
            Line(c);
        }
    }

    private static void Line(BlackMarketCheck c)
    {
        using (new EditorGUILayout.HorizontalScope())
        {
            Rect mark = GUILayoutUtility.GetRect(14f, 18f, GUILayout.Width(14f));
            SMEditorGUI.Paint(new Rect(mark.x + 2f, mark.y + 5f, 8f, 8f), c.ok ? SMEditorGUI.Good : c.onlyANote ? SMEditorGUI.Accent : SMEditorGUI.Warn);
            GUILayout.Label(c.text, SMEditorGUI.Wrapped, GUILayout.ExpandWidth(true));
            if (c.button != null && GUILayout.Button(new GUIContent(c.button, c.tooltip), EditorStyles.miniButton, GUILayout.ExpandWidth(false), GUILayout.MinHeight(19f)))
            {
                if (c.show != null)
                    SMEditorGUI.Show(c.show);
                else
                    later = c.fix;
            }
        }
    }

    // ------------------------------------------------------------------ the settings

    private static SerializedProperty Field(string name) => settings.FindProperty(name);

    private static GUIContent Name(string label, SerializedProperty p) => new GUIContent(label, SMEditorGUI.TooltipOf(p));

    private static void Settings(BlackMarketSettings s)
    {
        if (SMEditorGUI.Section("BlackMarket.Loot", "Loot"))
        {
            Makers(s);
            Flags("Who Asks", "askedBy", sources.Select(x => (x.name, (int)x.flag, x.tip)).ToArray());
            ServerMade(s);
            EditorGUILayout.PropertyField(Field("tellWho"), Name("Tell Who Made It", Field("tellWho")));
        }
        if (SMEditorGUI.Section("BlackMarket.Dealer", "The Dealer"))
        {
            Flags("He Buys", "buys", groups.Select(x => (x.name, (int)x.flag, x.tip)).ToArray());
            Quality();
            SerializedProperty pays = Field("pays");
            Percent(Name("He Pays (%)", pays), pays, 5);
            SMEditorGUI.Explain(Example(s));
            SerializedProperty limited = Field("limitedPurse");
            EditorGUILayout.PropertyField(limited, Name("His Purse Can Run Dry", limited));
            if (limited.boolValue)
                using (new EditorGUI.IndentLevelScope())
                {
                    EditorGUILayout.PropertyField(Field("purseStart"), Name("In It At First", Field("purseStart")));
                    EditorGUILayout.PropertyField(Field("pursePerHour"), Name("Comes In Per Hour", Field("pursePerHour")));
                    EditorGUILayout.PropertyField(Field("purseMost"), Name("At Most", Field("purseMost")));
                }
        }
        if (SMEditorGUI.Section("BlackMarket.Tables", "Your Drop Tables", null, true, "What each of them has that players can make, and who makes it."))
            Tables();
        if (SMEditorGUI.Section("BlackMarket.Fine", "Fine Tuning", null, false))
        {
            EditorGUILayout.PropertyField(Field("pricesMove"), Name("Prices Move", Field("pricesMove")));
            EditorGUILayout.PropertyField(Field("deliveryMinutes"), Name("Into The Loot After (minutes)", Field("deliveryMinutes")));
            EditorGUILayout.PropertyField(Field("currency"), Name("Currency", Field("currency")));
        }
    }

    /// <summary>A part (0-1) as whole percent. It is only changed when it is moved.</summary>
    private static void Percent(GUIContent label, SerializedProperty p, int least)
    {
        int was = Mathf.RoundToInt(p.floatValue * 100f), now = EditorGUILayout.IntSlider(label, was, least, 100);
        if (now != was)
            p.floatValue = now / 100f;
    }

    private static void Makers(BlackMarketSettings s)
    {
        SerializedProperty p = Field("loot");
        int at = Math.Max(0, Array.IndexOf(makersOfAll, (LootMakers)p.intValue));
        p.intValue = (int)makersOfAll[EditorGUILayout.Popup(Name("Who Makes The Loot", p), at, makersOfAllNames)];
        SMEditorGUI.Explain(InWords((LootMakers)p.intValue));
    }

    private static string InWords(LootMakers m)
    {
        switch (m)
        {
            case LootMakers.OnlyPlayers:
                return $"As in Albion Online: only players make them. A thing stops dropping by itself once players have sold {BlackMarketRules.HandedOver} of its kind; from then on it is found only when somebody has sold one. (Sets, items with powers, and what players cannot make drop as before.)";
            case LootMakers.HalfAndHalf: return "Every other time a player's piece when somebody has sold one; the rest of the time what stands in the table.";
            case LootMakers.ServerMade: return "Every table gives what stands in it, except those that say something else for themselves.";
            default: return "A player's piece when somebody has sold one, else what stands in the table. Nobody ever finds less than without the market.";
        }
    }

    private static void Flags(string label, string field, (string name, int flag, string tip)[] all)
    {
        SerializedProperty p = Field(field);
        EditorGUILayout.LabelField(Name(label, p));
        int c = SMEditorGUI.Chips(all.Select(x => x.name).ToList(), i => (p.intValue & all[i].flag) != 0, i => all[i].tip, null, 14f);
        if (c >= 0)
            p.intValue ^= all[c].flag;
    }

    private static void ServerMade(BlackMarketSettings s)
    {
        EditorGUILayout.LabelField(Name("Never Swapped", Field("serverMade")));
        List<ItemSO> listed = s.serverMade.Where(i => i != null).ToList();
        int c = SMEditorGUI.Chosen(listed.Select(i => i.Name).ToList(), "+ Item", out Rect at, "only sets and items with powers", null, 14f);
        if (c >= 0)
            later = () => SMEditorGUI.Change(s, "Let it be swapped", () => s.serverMade.Remove(listed[c]));
        else if (c == -2)
            ItemPicker.Open(at, s.serverMade.Contains, (i, on) =>
            {
                SMEditorGUI.Change(s, on ? "Never swap it" : "Let it be swapped", () =>
                {
                    s.serverMade.Remove(i);
                    if (on)
                        s.serverMade.Add(i);
                });
                views.Clear();
                BlackMarketChecks.Again();
            });
    }

    private static void Quality()
    {
        SerializedProperty p = Field("leastQuality");
        int at = 0;
        for (int i = 0; i < BlackMarketGoods.Qualities.Length; i++)
            if (p.floatValue >= BlackMarketGoods.Qualities[i].from - 1e-4f)
                at = i;
        var names = BlackMarketGoods.Qualities.Select((q, i) => new GUIContent(i == 0 ? "Anything" : BlackMarketGoods.InWords(q.word))).ToArray();
        int now = EditorGUILayout.Popup(Name("Nothing Worse Than", p), at, names);
        if (now != at)
            p.floatValue = BlackMarketGoods.Qualities[now].from;
    }

    /// <summary>"A sword worth 150 g: 46 g when he has plenty, 88 g usually, 140 g when much is wanted."</summary>
    private static string Example(BlackMarketSettings s)
    {
        BlackMarketRules r = s.Rules;
        CurrencyDefinition c = s.Money;
        var piece = new BlackMarketPiece { worth = 150, work = 140, condition = 1f };
        int g = BlackMarketRules.GradeOf(150);
        return $"For a sword worth {c.Format(150)}: {c.Format(r.Pay(piece, g, BlackMarketRules.Lowest))} when he has plenty, {c.Format(r.Pay(piece, g, 1))} usually, {c.Format(r.Pay(piece, g, BlackMarketRules.Highest))} when much is wanted. " +
               $"(A merchant pays {c.Format(60)}. What a piece is made of he always pays like a merchant.)";
    }

    // ------------------------------------------------------------------ drop tables

    private static BlackMarketTableView ViewOf(ItemDropTable t)
    {
        int stamp = unchecked(DropSimulation.Stamp(t) * 31 + (int)t.makers + EditorUtility.GetDirtyCount(t) * 7 + (BlackMarketSettings.Instance != null ? EditorUtility.GetDirtyCount(BlackMarketSettings.Instance) : 0));
        // (Looked at again when it is a second old: the tables inside it and the items count too.)
        if (Event.current.type == EventType.Layout && (!views.TryGetValue(t, out var known) || known.stamp != stamp || EditorApplication.timeSinceStartup - known.at > 1d))
            views[t] = (stamp, EditorApplication.timeSinceStartup, new BlackMarketTableView(t));
        return views.TryGetValue(t, out var view) ? view.view : new BlackMarketTableView(t);
    }

    private static void Tables()
    {
        List<ItemDropTable> all = ItemDropManager.Instance.AllTables();
        if (all.Count == 0)
            SMEditorGUI.Explain("The Item Drop Manager has none yet.");
        foreach (ItemDropTable t in all)
        {
            BlackMarketTableView v = ViewOf(t);
            var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect(false, 20f));
            LootMakers was = t.makers;
            int at = Math.Max(0, Array.IndexOf(makersOfOne, was));
            int now = EditorGUI.Popup(SMEditorGUI.Middle(row.Right(Mathf.Min(140f, row.rest.width * 0.4f))), at, makersOfOneNames);
            if (now != at)
                later = () => SMEditorGUI.Change(t, "Who makes its gear", () => t.makers = makersOfOne[now]);
            if (GUI.Button(row.Left(Mathf.Min(150f, row.rest.width * 0.5f)), SMEditorGUI.Text(t.Name, "Shows it in the Inspector."), SMEditorGUI.RowName))
                SMEditorGUI.Show(t);
            string says = Says(t, v);
            GUI.Label(row.rest, SMEditorGUI.Text(says, says), SMEditorGUI.MutedLine);
        }
    }

    private static string Says(ItemDropTable t, BlackMarketTableView v)
    {
        if (!BlackMarket.MayAsk(t))
            return "does not ask (Who Asks)";
        string on = t.playersChance > 0f ? $", {SMEditorGUI.Percent(t.playersChance)} one on top" : "";
        if (v.gear.Count == 0)
            return "no weapons or armour" + on;
        return $"{v.instead.Count + v.with.Count} of {v.gear.Count} can be a player's{on}";
    }

    /// <summary>The part of a drop table's own inspector.</summary>
    private static void DrawTable(ItemDropTable t, SerializedObject so)
    {
        bool on = BlackMarket.IsOn;
        if (!SMEditorGUI.Section("Drops.Players", "Made By Players", on ? Says(t, ViewOf(t)) : "the Black Market is off", on, "What of this table can be a piece a player made and sold (the Black Market)."))
            return;
        if (!on)
        {
            if (SMEditorGUI.Note("Off: this table gives what stands in it. With the Black Market on, its plain weapons and armour can be pieces that players made and sold.", MessageType.Info, "Black Market...", "Opens its window."))
                BlackMarketEditorWindow.Open();
            return;
        }
        SerializedProperty makers = so.FindProperty("makers"), chance = so.FindProperty("playersChance"), gear = so.FindProperty("playersGear");
        int at = Math.Max(0, Array.IndexOf(makersOfOne, (LootMakers)makers.intValue));
        makers.intValue = (int)makersOfOne[EditorGUILayout.Popup(new GUIContent("Who Makes Its Gear", makers.tooltip), at, makersOfOneNames)];
        var rule = (LootMakers)makers.intValue;
        SMEditorGUI.Explain(rule == LootMakers.ServerMade ? "Always what stands in the table." :
            rule == LootMakers.AsInTheSettings ? $"Now: {makersOfAllNames[Math.Max(0, Array.IndexOf(makersOfAll, BlackMarketSettings.Instance.loot))].text}. {InWords(BlackMarketSettings.Instance.loot)}" : InWords(rule));
        if (!BlackMarket.MayAsk(t))
            SMEditorGUI.Note("What drops this table does not ask for players' pieces: see Who Asks in the Black Market's settings.", MessageType.Info);
        BlackMarketTableView v = ViewOf(t);
        if (v.instead.Count > 0)
            SMEditorGUI.Explain("A player's piece can come instead of: " + Names(v.instead) + ".");
        if (v.with.Count > 0)
            SMEditorGUI.Explain("It can come together with: " + Names(v.with) + " (they have a power of their own, so they stay).");
        if (v.gear.Count > v.instead.Count + v.with.Count && rule != LootMakers.ServerMade)
            SMEditorGUI.Explain("Always the table's own: " + Names(v.gear.Except(v.instead).Except(v.with).ToList()) + " (sets, powers, traits, what players cannot make, or listed as Never Swapped).");

        Percent(new GUIContent("One Thing More (%)", chance.tooltip), chance, 0);
        if (chance.floatValue <= 0f)
            return;
        int c = SMEditorGUI.Chips(groups.Select(x => x.name).ToList(), i => (gear.intValue & (int)groups[i].flag) != 0, i => groups[i].tip, null, 14f);
        if (c >= 0)
            gear.intValue ^= (int)groups[c].flag;
    }

    private static string Names(IReadOnlyList<ItemSO> items) => string.Join(", ", items.Take(8).Select(i => i.Name)) + (items.Count > 8 ? $" and {items.Count - 8} more" : "");
}
#endif
