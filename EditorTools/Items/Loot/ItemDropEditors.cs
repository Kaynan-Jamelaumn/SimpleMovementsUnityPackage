#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>"1 - 3" on one line.</summary>
[CustomPropertyDrawer(typeof(DropAmount))]
public class DropAmountDrawer : PropertyDrawer
{
    public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
    {
        EditorGUI.BeginProperty(position, label, property);
        Rect r = EditorGUI.PrefixLabel(position, label);
        float w = (r.width - 20f) * 0.5f;
        int indent = EditorGUI.indentLevel;
        EditorGUI.indentLevel = 0;
        SerializedProperty min = property.FindPropertyRelative("min"), max = property.FindPropertyRelative("max");
        min.intValue = Mathf.Max(0, EditorGUI.IntField(new Rect(r.x, r.y, w, r.height), min.intValue));
        EditorGUI.LabelField(new Rect(r.x + w + 4f, r.y, 12f, r.height), "-");
        max.intValue = Mathf.Max(min.intValue, EditorGUI.IntField(new Rect(r.x + w + 20f, r.y, w, r.height), max.intValue));
        EditorGUI.indentLevel = indent;
        EditorGUI.EndProperty();
    }
}

/// <summary>
/// Drop table inspector: what comes out of the table at a tier (rolled a few thousand times), the items that always drop and
/// those that drop by chance as rows with their icon, share, amount and tiers. Items, folders of items and other tables are
/// dropped on it, or picked from a list.
/// </summary>
[CustomEditor(typeof(ItemDropTable))]
public class ItemDropTableEditor : Editor
{
    /// <summary>From this width on a row is one line; below it two.</summary>
    private const float OneLine = 540f;
    private static int tier;

    private static readonly (string name, float weight)[] HowOften =
    {
        ("Very often", 8f), ("Often", 4f), ("Now and then", 2f), ("Rarely", 1f), ("Very rarely", 0.25f), ("Hardly ever", 0.05f),
    };

    private SerializedProperty displayName, notes, guaranteed, rolls, extraRolls, nothing, unique, pool, groups;
    private DropSimulation result;
    private int stamp;
    private List<ItemStack> once;
    private System.Random dice;
    private List<(Object asset, string how)> uses;
    private bool usesInPrefabs;
    private readonly List<string> errors = new List<string>(), warnings = new List<string>();
    /// <summary>Changes to the lists: made when everything is drawn.</summary>
    private System.Action later;

    private ItemDropTable Table => (ItemDropTable)target;

    private void OnEnable()
    {
        if (target == null)
            return;
        displayName = serializedObject.FindProperty("displayName");
        notes = serializedObject.FindProperty("notes");
        guaranteed = serializedObject.FindProperty("guaranteed");
        rolls = serializedObject.FindProperty("rolls");
        extraRolls = serializedObject.FindProperty("extraRollsPerTier");
        nothing = serializedObject.FindProperty("nothingChance");
        unique = serializedObject.FindProperty("uniquePicks");
        pool = serializedObject.FindProperty("pool");
        groups = serializedObject.FindProperty("groups");
    }

    public override void OnInspectorGUI()
    {
        serializedObject.Update();
        if (Event.current.type == EventType.Layout)
            Simulate();
        EditorGUILayout.PropertyField(displayName, new GUIContent("Name", displayName.tooltip));
        EditorGUILayout.PropertyField(notes);
        DrawProblems();
        DrawResult();
        DrawAlways();
        DrawPool();
        LootEditors.InTable?.Invoke(Table, serializedObject);
        DrawUses();
        serializedObject.ApplyModifiedProperties();
        if (later == null)
            return;
        System.Action now = later;
        later = null;
        now();
        Repaint();
    }

    private void Simulate()
    {
        int s = DropSimulation.Stamp(Table);
        if (result != null && s == stamp && result.tier == tier)
            return;
        stamp = s;
        result = new DropSimulation(Table, tier);
    }

    // ------------------------------------------------------------------ problems

    private void DrawProblems()
    {
        ItemDropTable t = Table;
        errors.Clear();
        warnings.Clear();
        t.Validate(errors, warnings);

        int holes = t.guaranteed.Count(d => d?.item == null) + t.pool.Count(d => d?.item == null) + t.groups.Count(g => g?.table == null);
        if (holes > 0 && SMEditorGUI.Note($"{holes} row{(holes == 1 ? " has" : "s have")} nothing in {(holes == 1 ? "it" : "them")}.", MessageType.Warning, "Remove", "Takes the empty rows out."))
            later = () => SMEditorGUI.Change(t, "Remove empty rows", () => RemoveHoles(t));
        if (t.groups.Exists(g => g?.table == t) && SMEditorGUI.Note("The table rolls itself as one of its groups: it would never end.", MessageType.Error, "Remove", "Takes that group out."))
            later = () => SMEditorGUI.Change(t, "Remove group", () => t.groups.RemoveAll(g => g?.table == t));
        ItemSO[] bodiless = t.guaranteed.Concat(t.pool).Where(d => d?.item != null && d.item.Prefab == null).Select(d => d.item).Distinct().ToArray();
        if (bodiless.Length > 0 && SMEditorGUI.Note($"{string.Join(", ", bodiless.Take(4).Select(i => i.Name))}{(bodiless.Length > 4 ? $" and {bodiless.Length - 4} more" : "")} cannot drop: without a prefab an item cannot lie in the world.",
                MessageType.Error, "Show", "Selects the items, to give them a prefab."))
            Selection.objects = bodiless.Cast<Object>().ToArray();

        ItemDropManager m = ItemDropManager.Instance;
        if (!AssetDatabase.Contains(m) || m.AllTables().Contains(t))
            return;
        if (SMEditorGUI.Note("The Item Drop Manager does not list this table yet. (It works all the same where it is assigned.)", MessageType.Info, "Add To It", "Then the manager shows it, and what it drops, with the others."))
            SMEditorGUI.Change(m, "Register drop table", () => m.tables.Add(t));
    }

    private static void RemoveHoles(ItemDropTable t)
    {
        t.guaranteed.RemoveAll(d => d?.item == null);
        t.pool.RemoveAll(d => d?.item == null);
        t.groups.RemoveAll(g => g?.table == null);
    }

    // ------------------------------------------------------------------ what comes out

    private void DrawResult()
    {
        bool open = SMEditorGUI.Section("Drops.Result", "What Comes Out", $"at tier {tier}", true, "Found by rolling the table 3000 times.");
        if (!open)
            return;
        using (new EditorGUILayout.HorizontalScope())
        {
            tier = EditorGUILayout.IntSlider(new GUIContent("Looked At For Tier", "The tier of the chest or mob: deeper floors, elites and bosses have higher ones. The shares below are those at this tier."), tier, 0, 10);
            if (GUILayout.Button(new GUIContent("Drop Once", "Rolls the table once, as one chest would."), GUILayout.Width(80f)))
            {
                once = new List<ItemStack>();
                ItemDropManager m = ItemDropManager.Instance;
                Table.Roll(tier, dice ??= new System.Random(), once, m.dropChanceMultiplier, m.quantityMultiplier);
            }
        }
        if (once != null)
            DrawOnce();
        if (result == null || result.lines.Count == 0)
        {
            SMEditorGUI.Explain(!Table.IsEmpty ? "Nothing at this tier." : LootEditors.GivesNothing(Table) ? "Nothing yet: add items below." : $"{SMEditorGUI.Percent(Table.playersChance)} a piece a player made, nothing else.");
            return;
        }
        SMEditorGUI.Explain($"On average {result.kinds:0.#} different thing{(Mathf.Approximately(result.kinds, 1f) ? "" : "s")}{(result.worth > 0f ? $", worth {result.worth:0.#}" : "")}; {SMEditorGUI.Percent(result.empty)} of the drops are empty. How often each item is in one:");
        const int few = 8;
        bool all = result.lines.Count <= few + 1 || SMEditorGUI.IsOpen("Drops.Result.All", false);
        for (int i = 0; i < (all ? result.lines.Count : few); i++)
        {
            DropSimulation.Line l = result.lines[i];
            var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect(false, 18f));
            SMEditorGUI.Icon(row.Left(18f), l.item.Icon);
            GUI.Label(row.Right(74f), l.least == l.most ? $"× {l.least}" : $"× {l.least}-{l.most}", SMEditorGUI.MutedLine);
            SMEditorGUI.Bar(SMEditorGUI.Middle(row.Right(Mathf.Clamp(SMEditorGUI.Width * 0.34f, 70f, 220f)), 14f), l.share, SMEditorGUI.Percent(l.share), SMEditorGUI.Good,
                $"In {SMEditorGUI.Percent(l.share)} of the drops, then {l.average:0.##} on average.");
            GUI.Label(row.rest, l.item.Name, SMEditorGUI.RowName);
        }
        if (result.lines.Count > few + 1 && GUILayout.Button(all ? "Show less" : $"Show {result.lines.Count - few} more", EditorStyles.miniButton))
            SMEditorGUI.SetOpen("Drops.Result.All", !all);
    }

    private void DrawOnce()
    {
        Rect r = EditorGUILayout.GetControlRect(false, 40f);
        SMEditorGUI.Paint(r, SMEditorGUI.GrooveColor);
        if (once.Count == 0)
        {
            GUI.Label(r, "Nothing this time.", SMEditorGUI.Centred);
            return;
        }
        var row = new SMEditorGUI.Row(new Rect(r.x + 4f, r.y + 4f, r.width - 8f, 32f));
        foreach (ItemStack s in once)
        {
            if (row.rest.width < 32f)
                break;
            Rect at = row.Left(32f, 6f);
            SMEditorGUI.Icon(at, s.item.Icon);
            GUI.Label(at, SMEditorGUI.Text("", $"{s.item.Name} × {s.quantity}"));
            if (s.quantity > 1)
                GUI.Label(new Rect(at.x, at.y + 17f, at.width, 16f), s.quantity.ToString(), EditorStyles.whiteMiniLabel);
        }
    }

    // ------------------------------------------------------------------ the rows

    private void DrawAlways()
    {
        if (!SMEditorGUI.Section("Drops.Always", "Always", Count(guaranteed.arraySize, "item"), true, "What drops every time (each with its own chance)."))
            return;
        if (guaranteed.arraySize > 0)
            Heads(false);
        for (int i = 0; i < guaranteed.arraySize; i++)
            Row(guaranteed, i, false, false, 0f);
        AddLine(false);
    }

    private void DrawPool()
    {
        if (!SMEditorGUI.Section("Drops.Pool", "By Chance", Count(pool.arraySize, "item") + (groups.arraySize > 0 ? $", {Count(groups.arraySize, "table")}" : ""), true, "What is drawn from each time; rarer things less often."))
            return;
        EditorGUILayout.PropertyField(rolls, new GUIContent("How Many Draws", rolls.tooltip));
        EditorGUILayout.PropertyField(extraRolls, new GUIContent("More Per Tier", extraRolls.tooltip));
        EditorGUILayout.PropertyField(nothing, new GUIContent("Empty Draws", nothing.tooltip));
        EditorGUILayout.PropertyField(unique, new GUIContent("No Repeats", unique.tooltip));
        GUILayout.Space(2f);

        float total = 0f;
        foreach (ItemDropEntry d in Table.pool)
            total += d != null && d.AllowedAt(tier) ? Mathf.Max(0f, d.weight) : 0f;
        foreach (ItemDropGroup g in Table.groups)
            total += g != null && g.AllowedAt(tier) ? Mathf.Max(0f, g.weight) : 0f;
        if (pool.arraySize + groups.arraySize > 0)
            Heads(true);
        for (int i = 0; i < pool.arraySize; i++)
            Row(pool, i, true, false, total);
        for (int i = 0; i < groups.arraySize; i++)
            Row(groups, i, true, true, total);
        AddLine(true);
    }

    private static string Count(int n, string what) => n == 1 ? $"1 {what}" : $"{n} {what}s";

    private struct Cells
    {
        public Rect icon, thing, weight, bar, from, to, more, first, last, chance, cross;
    }

    private static bool Narrow => SMEditorGUI.Width < OneLine;

    private static Cells Cut(Rect r, bool byChance)
    {
        var c = new Cells();
        var row = new SMEditorGUI.Row(new Rect(r.x + 3f, r.y + 1f, r.width - 4f, r.height - 2f));
        c.icon = row.Left(Narrow ? 38f : 22f, 5f);
        c.cross = row.Right(18f, 3f);
        if (!Narrow)
        {
            c.chance = row.Right(46f, 10f);
            c.last = row.Right(28f, 9f);
            c.first = row.Right(28f, 12f);
            c.more = row.Right(34f, 14f);
            c.to = row.Right(34f, 9f);
            c.from = row.Right(34f, 14f);
            if (byChance)
            {
                c.bar = row.Right(76f);
                c.weight = row.Right(42f, 8f);
            }
            c.thing = row.rest;
            return c;
        }
        var upper = new SMEditorGUI.Row(new Rect(row.rest.x, row.rest.y, row.rest.width, 19f));
        c.cross.height = 19f;
        if (byChance)
        {
            c.bar = upper.Right(Mathf.Clamp(upper.rest.width * 0.26f, 54f, 90f));
            c.weight = upper.Right(36f);
        }
        c.thing = upper.rest;
        // (The second line: amounts, tiers and chance, the chance at the right end.)
        var lower = new SMEditorGUI.Row(new Rect(row.rest.x + 11f, row.rest.y + 21f, row.rest.width + 10f, 19f));
        c.chance = lower.Right(44f, 8f);
        float unit = Mathf.Clamp((lower.rest.width - 9f - 13f - 56f - 9f) / 5f, 20f, 40f);
        c.from = lower.Left(unit, 9f);
        c.to = lower.Left(unit, 13f);
        c.more = lower.Left(unit, 56f);
        c.first = lower.Left(unit, 9f);
        c.last = lower.Left(unit);
        return c;
    }

    /// <summary>What the columns are.</summary>
    private static void Heads(bool byChance)
    {
        if (Narrow)
            return;
        Cells c = Cut(EditorGUILayout.GetControlRect(false, 16f), byChance);
        GUI.Label(c.thing, "Item", SMEditorGUI.MutedLine);
        if (byChance)
            GUI.Label(new Rect(c.weight.x, c.weight.y, c.bar.xMax - c.weight.x, c.weight.height), SMEditorGUI.Text("How often", WeightTip), SMEditorGUI.MutedLine);
        GUI.Label(new Rect(c.from.x, c.from.y, c.to.xMax - c.from.x + 8f, c.from.height), SMEditorGUI.Text("How many", AmountTip), SMEditorGUI.MutedLine);
        GUI.Label(new Rect(c.more.x - 4f, c.more.y, c.more.width + 12f, c.more.height), SMEditorGUI.Text("+ / tier", MoreTip), SMEditorGUI.MutedLine);
        GUI.Label(new Rect(c.first.x, c.first.y, c.last.xMax - c.first.x, c.first.height), SMEditorGUI.Text("Tiers", TierTip), SMEditorGUI.MutedLine);
        GUI.Label(c.chance, SMEditorGUI.Text("Chance", ChanceTip), SMEditorGUI.MutedLine);
    }

    private const string WeightTip = "How often it is drawn compared to the others: 2 is drawn twice as often as 1.";
    private const string AmountTip = "How many drop: the least and the most.";
    private const string MoreTip = "That many more for each tier above its first (0.5 = one more every two tiers).";
    private const string TierTip = "The tiers of chest or mob it drops from: the first and the last (∞ = no last one).";
    private const string ChanceTip = "Once it is drawn, how likely it really drops.";

    private void Row(SerializedProperty list, int i, bool byChance, bool group, float total)
    {
        Rect r = EditorGUILayout.GetControlRect(false, Narrow ? 43f : 24f);
        SerializedProperty e = list.GetArrayElementAtIndex(i), thing = e.FindPropertyRelative(group ? "table" : "item");
        SMEditorGUI.Paint(r, i % 2 == 0 ? SMEditorGUI.StripeColor : Color.clear);
        Cells c = Cut(r, byChance);
        var item = group ? null : thing.objectReferenceValue as ItemSO;
        SerializedProperty first = e.FindPropertyRelative("minTier"), last = e.FindPropertyRelative("maxTier");
        bool now = thing.objectReferenceValue != null && tier >= first.intValue && (last.intValue < 0 || tier <= last.intValue);
        bool blocked = item != null && ItemDropManager.Instance.IsBlocked(item);
        Color before = GUI.color;
        if (!now || blocked)
            GUI.color = new Color(before.r, before.g, before.b, before.a * 0.55f);

        Rect icon = SMEditorGUI.Middle(c.icon, Mathf.Min(c.icon.width, c.icon.height));
        if (group)
        {
            SMEditorGUI.Icons(icon, IconsOf(thing.objectReferenceValue as ItemDropTable));
            GUI.Label(icon, SMEditorGUI.Text("", "Another table: when it is drawn, it is rolled."), GUIStyle.none);
        }
        else
        {
            SMEditorGUI.Icon(icon, item != null ? item.Icon : null);
        }
        EditorGUI.ObjectField(SMEditorGUI.Middle(c.thing), thing, group ? typeof(ItemDropTable) : typeof(ItemSO), GUIContent.none);
        if (blocked)
            GUI.Label(c.thing, SMEditorGUI.Text("", "The Item Drop Manager says it is never dropped."));

        if (byChance)
        {
            SerializedProperty weight = e.FindPropertyRelative("weight");
            SMEditorGUI.Number(c.weight, weight, WeightTip);
            float share = now && !blocked && total > 0f ? Mathf.Max(0f, weight.floatValue) / total : 0f;
            string often = item != null && result != null && share > 0f ? $"\nIn {SMEditorGUI.Percent(result.ShareOf(item))} of the drops at tier {tier}." : "";
            Rect bar = SMEditorGUI.Middle(c.bar, 15f);
            SMEditorGUI.Bar(bar, share, now ? SMEditorGUI.Percent(share) : "not now", null, $"Of the draws at tier {tier}.{often}\nClick to choose it in words.");
            if (GUI.Button(bar, GUIContent.none, GUIStyle.none))
                WordsFor(bar, weight.floatValue, weight.propertyPath);
        }
        if (!group)
        {
            SerializedProperty least = e.FindPropertyRelative("quantity.min"), most = e.FindPropertyRelative("quantity.max");
            EditorGUI.BeginChangeCheck();
            SMEditorGUI.Whole(c.from, least, 0, AmountTip);
            if (EditorGUI.EndChangeCheck())
                most.intValue = Mathf.Max(least.intValue, most.intValue);
            EditorGUI.BeginChangeCheck();
            SMEditorGUI.Whole(c.to, most, 0, AmountTip);
            if (EditorGUI.EndChangeCheck())
                least.intValue = Mathf.Min(least.intValue, most.intValue);
            SMEditorGUI.Number(c.more, e.FindPropertyRelative("quantityPerTier"), MoreTip);
            SMEditorGUI.Part(c.chance, e.FindPropertyRelative("chance"), ChanceTip);
            SMEditorGUI.Before(c.from, "×");
            SMEditorGUI.Before(c.to, "-");
            SMEditorGUI.Before(c.more, "+");
        }
        SMEditorGUI.Whole(c.first, first, 0, TierTip);
        SMEditorGUI.Last(c.last, last, first.intValue, TierTip);
        SMEditorGUI.Before(c.last, "-");
        if (Narrow && !group)
            GUI.Label(new Rect(c.more.xMax + 1f, c.more.y, 28f, c.more.height), SMEditorGUI.Text("/tier", MoreTip), SMEditorGUI.MutedLine);
        if (Narrow)
            GUI.Label(new Rect(c.first.x - 28f, c.first.y, 27f, c.first.height), SMEditorGUI.Text("tiers", TierTip), SMEditorGUI.MutedLine);
        GUI.color = before;
        if (GUI.Button(c.cross, SMEditorGUI.Text("×", "Take it out."), SMEditorGUI.Cross))
        {
            int at = i;
            ItemDropTable t = Table;
            bool always = !byChance;
            later = () => SMEditorGUI.Change(t, "Remove drop", () =>
            {
                if (group) t.groups.RemoveAt(at);
                else (always ? t.guaranteed : t.pool).RemoveAt(at);
            });
        }
    }

    private static readonly List<Sprite> sprites = new List<Sprite>();

    /// <summary>The icons of the first things in a table.</summary>
    private static List<Sprite> IconsOf(ItemDropTable t)
    {
        sprites.Clear();
        if (t == null)
            return sprites;
        for (int i = 0; i < t.pool.Count + t.guaranteed.Count && sprites.Count < 4; i++)
        {
            ItemSO item = (i < t.pool.Count ? t.pool[i] : t.guaranteed[i - t.pool.Count])?.item;
            if (item != null && item.Icon != null)
                sprites.Add(item.Icon);
        }
        return sprites;
    }

    private void WordsFor(Rect under, float now, string path)
    {
        var menu = new GenericMenu();
        foreach ((string name, float weight) in HowOften)
        {
            float w = weight;
            menu.AddItem(new GUIContent($"{name} ({weight:0.##})"), Mathf.Approximately(now, weight), () =>
            {
                serializedObject.Update();
                SerializedProperty p = serializedObject.FindProperty(path);
                if (p != null)
                    p.floatValue = w;
                serializedObject.ApplyModifiedProperties();
            });
        }
        menu.DropDown(under);
    }

    // ------------------------------------------------------------------ adding

    private void AddLine(bool byChance)
    {
        ItemDropTable t = Table;
        List<Object> dropped = SMEditorGUI.DropZone<Object>(byChance ? "Drop items, folders of items or other drop tables here" : "Drop items or folders of items here", 30f,
            o => o is ItemSO || (byChance && o is ItemDropTable && o != t), "t:ItemSO t:ItemDropTable");
        if (dropped != null)
            later = () => Add(t, dropped, byChance);
        using (new EditorGUILayout.HorizontalScope())
        {
            Rect at = GUILayoutUtility.GetRect(new GUIContent("Add Items..."), GUI.skin.button);
            if (GUI.Button(at, new GUIContent("Add Items...", "A list of every item of the project, with a search field.")))
                ItemPicker.Open(at, i => In(t, byChance, i), (i, on) =>
                {
                    SMEditorGUI.Change(t, on ? "Add drop" : "Remove drop", () => Set(byChance ? t.pool : t.guaranteed, i, on));
                    Repaint();
                });
            if (!byChance)
                return;
            Rect tables = GUILayoutUtility.GetRect(new GUIContent("Add A Table..."), GUI.skin.button);
            if (GUI.Button(tables, new GUIContent("Add A Table...", "Another drop table, rolled whenever it is drawn: things that several tables share (\"common materials\").")))
                TablesMenu(tables, "Add a table", other => t.groups.Add(new ItemDropGroup { table = other }), other => other != t && !t.groups.Exists(g => g?.table == other));
            Rect tools = GUILayoutUtility.GetRect(new GUIContent("Tools"), EditorStyles.popup, GUILayout.Width(64f));
            if (EditorGUI.DropdownButton(tools, new GUIContent("Tools", "Fill, balance, sort and copy."), FocusType.Passive))
                ToolsMenu(tools);
        }
    }

    private static bool In(ItemDropTable t, bool byChance, ItemSO i) => (byChance ? t.pool : t.guaranteed).Exists(d => d != null && d.item == i);

    private static void Set(List<ItemDropEntry> list, ItemSO item, bool on)
    {
        if (!on)
            list.RemoveAll(d => d != null && d.item == item);
        else if (!list.Exists(d => d != null && d.item == item))
            list.Add(new ItemDropEntry { item = item });
    }

    private static void Add(ItemDropTable t, List<Object> things, bool byChance) => SMEditorGUI.Change(t, "Add drops", () =>
    {
        foreach (Object o in things)
        {
            if (o is ItemSO item)
                Set(byChance ? t.pool : t.guaranteed, item, true);
            else if (byChance && o is ItemDropTable other && other != t && !t.groups.Exists(g => g?.table == other))
                t.groups.Add(new ItemDropGroup { table = other });
        }
    });

    private void TablesMenu(Rect under, string what, System.Action<ItemDropTable> use, System.Func<ItemDropTable, bool> shows)
    {
        ItemDropTable t = Table;
        var menu = new GenericMenu();
        foreach (ItemDropTable other in SMEditorGUI.All<ItemDropTable>())
        {
            ItemDropTable o = other;
            if (shows(o))
                menu.AddItem(new GUIContent(o.Name.Replace('/', '-')), false, () => SMEditorGUI.Change(t, what, () => use(o)));
        }
        if (menu.GetItemCount() == 0)
            menu.AddDisabledItem(new GUIContent("There is no other drop table"));
        menu.DropDown(under);
    }

    private void ToolsMenu(Rect under)
    {
        ItemDropTable t = Table;
        var menu = new GenericMenu();
        void Tool(string name, System.Action does) => menu.AddItem(new GUIContent(name), false, () => { SMEditorGUI.Change(t, name.Substring(name.LastIndexOf('/') + 1), does); Repaint(); });
        List<ItemSO> all = SMEditorGUI.All<ItemSO>();
        foreach (IGrouping<ItemType, ItemSO> kind in all.GroupBy(i => i.ItemType).OrderBy(k => ItemPicker.Kind(k.Key)))
        {
            List<ItemSO> items = kind.ToList();
            Tool($"Add every item of a kind/{ItemPicker.Kind(kind.Key)} ({items.Count})", () => items.ForEach(i => Set(t.pool, i, true)));
        }
        foreach (ItemDropTable other in SMEditorGUI.All<ItemDropTable>().Where(o => o != t))
        {
            ItemDropTable o = other;
            Tool($"Copy the rows of/{o.Name.Replace('/', '-')}", () => CopyRows(o, t));
        }
        menu.AddSeparator("");
        Tool("Balance/The dearer the rarer (by price)", () => ByPrice(t));
        Tool("Balance/All equally often", () =>
        {
            t.pool.ForEach(d => d.weight = 1f);
            t.groups.ForEach(g => g.weight = 1f);
        });
        Tool("Sort/The most frequent first", () => t.pool.Sort((a, b) => b.weight.CompareTo(a.weight)));
        Tool("Sort/By name", () => t.pool.Sort((a, b) => string.Compare(NameOf(a), NameOf(b), System.StringComparison.OrdinalIgnoreCase)));
        Tool("Sort/By kind", () => t.pool.Sort((a, b) => KindOf(a) != KindOf(b) ? KindOf(a).CompareTo(KindOf(b)) : string.Compare(NameOf(a), NameOf(b), System.StringComparison.OrdinalIgnoreCase)));
        Tool("Sort/By tier", () => t.pool.Sort((a, b) => a.minTier.CompareTo(b.minTier)));
        Tool("Sort/By price", () => t.pool.Sort((a, b) => PriceOf(a).CompareTo(PriceOf(b))));
        menu.AddSeparator("");
        Tool("Take everything out", () =>
        {
            t.pool.Clear();
            t.groups.Clear();
        });
        menu.DropDown(under);
    }

    private static string NameOf(ItemDropEntry d) => d?.item != null ? d.item.Name : "";
    private static int KindOf(ItemDropEntry d) => d?.item != null ? (int)d.item.ItemType : -1;
    private static float PriceOf(ItemDropEntry d) => d?.item != null ? d.item.Price : 0f;

    private static void CopyRows(ItemDropTable from, ItemDropTable to)
    {
        ItemDropEntry Copy(ItemDropEntry d) => new ItemDropEntry { item = d.item, weight = d.weight, chance = d.chance, quantity = d.quantity, quantityPerTier = d.quantityPerTier, minTier = d.minTier, maxTier = d.maxTier };
        foreach (ItemDropEntry d in from.guaranteed.Where(d => d?.item != null && !to.guaranteed.Exists(o => o?.item == d.item)))
            to.guaranteed.Add(Copy(d));
        foreach (ItemDropEntry d in from.pool.Where(d => d?.item != null && !to.pool.Exists(o => o?.item == d.item)))
            to.pool.Add(Copy(d));
        foreach (ItemDropGroup g in from.groups.Where(g => g?.table != null && g.table != to && !to.groups.Exists(o => o?.table == g.table)))
            to.groups.Add(new ItemDropGroup { table = g.table, weight = g.weight, minTier = g.minTier, maxTier = g.maxTier });
    }

    /// <summary>What costs twice as much as the middle one is drawn a little more than half as often.</summary>
    private static void ByPrice(ItemDropTable t)
    {
        List<float> prices = t.pool.Select(PriceOf).Where(p => p > 0f).OrderBy(p => p).ToList();
        if (prices.Count == 0)
            return;
        float middle = prices[prices.Count / 2];
        foreach (ItemDropEntry d in t.pool)
        {
            float price = PriceOf(d);
            if (price > 0f)
                d.weight = Mathf.Clamp(Round(2f * Mathf.Pow(middle / price, 0.8f)), 0.02f, 20f);
        }
    }

    /// <summary>To two digits that count.</summary>
    private static float Round(float v)
    {
        float step = Mathf.Pow(10f, Mathf.Floor(Mathf.Log10(Mathf.Max(v, 0.0001f))) - 1f);
        return Mathf.Round(v / step) * step;
    }

    // ------------------------------------------------------------------ who uses it

    private void DrawUses()
    {
        bool open = SMEditorGUI.Section("Drops.Uses", "Who Drops This", uses != null ? Count(uses.Count, "place") : null, false, "Chests, props, mobs and other tables that use it.");
        if (!open)
            return;
        uses ??= DropSimulation.UsesOf(Table, false);
        if (uses.Count == 0)
            SMEditorGUI.Explain("Nothing in the project's tables. Put it in a dungeon's loot or prop table, in the Item Drop Manager, or on a mob's Item Drop On Death.");
        foreach ((Object asset, string how) in uses)
        {
            var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect(false, 18f));
            EditorGUI.ObjectField(row.Left(Mathf.Min(200f, row.rest.width * 0.5f)), asset, typeof(Object), false);
            GUI.Label(row.rest, how, SMEditorGUI.MutedLine);
        }
        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("Look Again", EditorStyles.miniButton))
                uses = DropSimulation.UsesOf(Table, usesInPrefabs);
            if (!usesInPrefabs && GUILayout.Button(new GUIContent("Look In Prefabs Too", "Mobs, chests and breakables that name it. Takes a while in a large project."), EditorStyles.miniButton))
                uses = DropSimulation.UsesOf(Table, usesInPrefabs = true);
        }
    }
}

/// <summary>
/// Item Drop Manager inspector: which table chests, breakables, mobs, elites and bosses drop from, every table of the game, and
/// where an item can come from.
/// </summary>
[CustomEditor(typeof(ItemDropManager))]
public class ItemDropManagerEditor : Editor
{
    private string search = "";
    private readonly UnityEditor.IMGUI.Controls.SearchField field = new UnityEditor.IMGUI.Controls.SearchField();
    private readonly SMListView list = new SMListView(22f);
    private readonly List<(ItemSO item, string from)> items = new List<(ItemSO, string)>(), shown = new List<(ItemSO, string)>();
    private int stamp;
    private string filtered;
    private System.Action later;

    private ItemDropManager Manager => (ItemDropManager)target;

    public override void OnInspectorGUI()
    {
        ItemDropManager m = Manager;
        serializedObject.Update();
        SMEditorGUI.Explain("Everything that drops items asks here. A dungeon's loot and props, a chest, an urn or a mob may name a table of its own; all others use the ones below.");

        if (SMEditorGUI.Section("DropManager.Who", "Who Drops What"))
        {
            Default("chestTable", "Chests", "Chest Drops", "Chests stay empty.");
            Default("breakableTable", "Urns, Barrels, Crates", "Breakable Drops", "They break and give nothing.");
            Default("mobTable", "Mobs", "Mob Drops", "Mobs drop only what they carry themselves.");
            Default("eliteTable", "Elites", "Elite Drops", m.mobTable != null ? $"The mobs' table, {Higher(m.eliteTierBonus)}." : "Nothing of their own.");
            Default("bossTable", "Bosses", "Boss Drops", m.eliteTable != null || m.mobTable != null ? $"The {(m.eliteTable != null ? "elites'" : "mobs'")} table, {Higher(m.bossTierBonus)}." : "Nothing of their own.");
            Fields("dropFromEveryMob", "onlyPlayerKills");
        }

        LootEditors.InManager?.Invoke(m);
        DrawTables(m);
        DrawItems(m);

        if (SMEditorGUI.Section("DropManager.Much", "How Much", null, false))
            Fields("dropChanceMultiplier", "quantityMultiplier", "eliteTierBonus", "bossTierBonus", "eliteChanceMultiplier");
        if (SMEditorGUI.Section("DropManager.World", "In The World", null, false))
            Fields("spreadRadius", "dropHeight", "logDrops");
        serializedObject.ApplyModifiedProperties();
        if (later == null)
            return;
        System.Action now = later;
        later = null;
        now();
        Repaint();
    }

    private static string Higher(int tiers) => tiers == 1 ? "1 tier higher" : $"{tiers} tiers higher";

    private void Fields(params string[] names)
    {
        foreach (string n in names)
            EditorGUILayout.PropertyField(serializedObject.FindProperty(n));
    }

    private void Default(string property, string who, string newName, string without)
    {
        SerializedProperty p = serializedObject.FindProperty(property);
        SMEditorGUI.AssetField(p, new GUIContent(who, p.tooltip), () => ItemDropMenu.CreateTable(null, newName, false), "Makes a new, empty table for them.");
        var t = p.objectReferenceValue as ItemDropTable;
        using (new EditorGUILayout.HorizontalScope())
        {
            GUILayout.Space(EditorGUIUtility.labelWidth + 2f);
            SMEditorGUI.Explain(t != null ? DropSimulation.Describe(t) : without);
        }
    }

    private void DrawTables(ItemDropManager m)
    {
        List<ItemDropTable> all = m.AllTables();
        if (!SMEditorGUI.Section("DropManager.Tables", "Every Drop Table", $"{all.Count}"))
            return;
        foreach (ItemDropTable t in all)
        {
            Rect r = EditorGUILayout.GetControlRect(false, 20f);
            var row = new SMEditorGUI.Row(r);
            if (GUI.Button(SMEditorGUI.Middle(row.Right(46f)), "Open", EditorStyles.miniButton))
                SMEditorGUI.Show(t);
            GUI.Label(row.Left(Mathf.Min(170f, row.rest.width * 0.45f)), t.Name, SMEditorGUI.RowName);
            GUI.Label(row.rest, DropSimulation.Describe(t), SMEditorGUI.MutedLine);
        }
        List<ItemDropTable> dropped = SMEditorGUI.DropZone<ItemDropTable>("Drop tables, or folders with tables, here", 26f);
        if (dropped != null)
            later = () => SMEditorGUI.Change(m, "Add drop tables", () => m.tables.AddRange(dropped.Where(t => !m.tables.Contains(t))));
        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("New Drop Table"))
                later = () => ItemDropMenu.CreateTable(m);
            if (GUILayout.Button(new GUIContent("Find All In The Project", "Lists every drop table asset, and forgets those that are gone.")))
                later = () => SMEditorGUI.Change(m, "Find drop tables", () =>
                {
                    m.tables.RemoveAll(t => t == null);
                    m.tables.AddRange(SMEditorGUI.All<ItemDropTable>().Where(t => !m.tables.Contains(t)));
                });
        }
    }

    private void DrawItems(ItemDropManager m)
    {
        if (!SMEditorGUI.Section("DropManager.Items", "Where An Item Comes From", items.Count > 0 ? $"{items.Count} items" : null))
            return;
        if (Event.current.type == EventType.Layout)
            Gather(m);
        if (items.Count == 0)
        {
            SMEditorGUI.Explain("Nothing yet: add items to the drop tables.");
            DrawBlocked(m);
            return;
        }
        search = field.OnGUI(EditorGUILayout.GetControlRect(false, 18f), search);
        Rect area = GUILayoutUtility.GetRect(10f, Mathf.Clamp(shown.Count * list.rowHeight, 22f, 264f), GUILayout.ExpandWidth(true));
        list.Draw(area, shown.Count, (i, r) =>
        {
            (ItemSO item, string from) = shown[i];
            bool blocked = m.IsBlocked(item);
            SMEditorGUI.Paint(r, i % 2 == 0 ? SMEditorGUI.StripeColor : Color.clear);
            var row = new SMEditorGUI.Row(new Rect(r.x + 2f, r.y, r.width - 4f, r.height));
            SMEditorGUI.Icon(SMEditorGUI.Middle(row.Left(20f), 20f), item.Icon);
            bool drops = GUI.Toggle(SMEditorGUI.Middle(row.Right(56f)), !blocked, SMEditorGUI.Text("drops", "Off = no table may drop it (a quest item, one that is not finished)."), EditorStyles.miniButton);
            if (drops == blocked)
                later = () => SMEditorGUI.Change(m, blocked ? "Let it drop" : "Never drop it", () =>
                {
                    if (blocked) m.blockedItems.Remove(item);
                    else m.blockedItems.Add(item);
                });
            if (GUI.Button(row.Left(Mathf.Min(150f, row.rest.width * 0.45f)), SMEditorGUI.Text(item.Name, "Shows it in the Project window."), SMEditorGUI.RowName))
                EditorGUIUtility.PingObject(item);
            GUI.Label(row.rest, SMEditorGUI.Text(from, from), SMEditorGUI.MutedLine);
        });
        DrawBlocked(m);
    }

    private void DrawBlocked(ItemDropManager m)
    {
        GUILayout.Space(4f);
        EditorGUILayout.LabelField(new GUIContent("Never Dropped", "Items no table may drop: quest items, items that are not finished."), EditorStyles.boldLabel);
        List<ItemSO> blocked = m.blockedItems.Where(i => i != null).ToList();
        int c = SMEditorGUI.Chosen(blocked.Select(i => i.Name).ToList(), "+ Item", out Rect at, "none");
        if (c >= 0)
            later = () => SMEditorGUI.Change(m, "Let it drop", () => m.blockedItems.Remove(blocked[c]));
        else if (c == -2)
            ItemPicker.Open(at, m.blockedItems.Contains, (i, on) =>
            {
                SMEditorGUI.Change(m, on ? "Never drop it" : "Let it drop", () =>
                {
                    m.blockedItems.Remove(i);
                    if (on)
                        m.blockedItems.Add(i);
                });
                Repaint();
            });
    }

    private void Gather(ItemDropManager m)
    {
        int now = 17;
        List<ItemDropTable> tables = m.AllTables();
        foreach (ItemDropTable t in tables)
            now = unchecked(now * 31 + DropSimulation.Stamp(t));
        if (now != stamp)
        {
            stamp = now;
            filtered = null;
            var from = new Dictionary<ItemSO, List<string>>();
            var set = new HashSet<ItemSO>();
            foreach (ItemDropTable t in tables)
            {
                set.Clear();
                t.CollectItems(set);
                foreach (ItemSO i in set)
                {
                    if (!from.TryGetValue(i, out List<string> names))
                        from[i] = names = new List<string>();
                    names.Add(t.Name);
                }
            }
            items.Clear();
            items.AddRange(from.OrderBy(k => k.Key.Name).Select(k => (k.Key, string.Join(", ", k.Value))));
        }
        if (filtered == search)
            return;
        filtered = search;
        shown.Clear();
        shown.AddRange(items.Where(i => string.IsNullOrEmpty(search) || i.item.Name.IndexOf(search, System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                                        i.from.IndexOf(search, System.StringComparison.OrdinalIgnoreCase) >= 0));
    }
}

public static class ItemDropMenu
{
    [MenuItem(SMMenu.Items + "Create Item Drop Manager", false, SMMenu.Order.Items + 42)]
    public static void CreateManager()
    {
        if (SMAssetsEditor.Find<ItemDropManager>(SMAssets.ItemDrops, ItemDropManager.ResourcesName) != null)
        {
            SMAssetsEditor.FindOrCreate<ItemDropManager>(SMAssets.ItemDrops, ItemDropManager.ResourcesName);
            ItemDropManager.Override(null);   // (It may have been made since the game looked for one.)
            return;
        }
        ItemDropManager m = SMAssetsEditor.FindOrCreate<ItemDropManager>(SMAssets.ItemDrops, ItemDropManager.ResourcesName);
        // A starting point: chest and breakable tables to fill.
        m.chestTable = CreateTable(m, "Chest Drops", false);
        m.breakableTable = CreateTable(m, "Breakable Drops", false);
        if (m.breakableTable != null)
        {
            m.breakableTable.rolls = new DropAmount(1, 1);
            m.breakableTable.nothingChance = 0.5f;
            m.breakableTable.extraRollsPerTier = 0.2f;
            EditorUtility.SetDirty(m.breakableTable);
        }
        ItemDropManager.Override(m);
        EditorUtility.SetDirty(m);
        AssetDatabase.SaveAssets();
        Selection.activeObject = m;
        Debug.Log($"[Item Drops] Created the Item Drop Manager at {AssetDatabase.GetAssetPath(m)} with empty Chest and Breakable tables (in {SMAssets.FolderPath(SMAssets.DropTables)}): add items to them.", m);
    }

    [MenuItem(SMMenu.Items + "Open Item Drop Manager", false, SMMenu.Order.Items + 43)]
    private static void Open()
    {
        var m = SMAssetsEditor.Find<ItemDropManager>(SMAssets.ItemDrops, ItemDropManager.ResourcesName);
        if (m == null) CreateManager();
        else Selection.activeObject = m;
    }

    /// <summary>Creates a drop table next to the manager (registered in it).</summary>
    public static ItemDropTable CreateTable(ItemDropManager m, string name = "New Drop Table", bool select = true)
    {
        var t = ScriptableObject.CreateInstance<ItemDropTable>();
        t.displayName = name;
        AssetDatabase.CreateAsset(t, SMAssetsEditor.UniquePath(SMAssets.DropTables, name + ".asset"));
        if (m != null && AssetDatabase.Contains(m))
        {
            Undo.RecordObject(m, "Create drop table");
            m.tables.Add(t);
            EditorUtility.SetDirty(m);
        }
        AssetDatabase.SaveAssets();
        if (select) Selection.activeObject = t;
        return t;
    }
}
#endif
