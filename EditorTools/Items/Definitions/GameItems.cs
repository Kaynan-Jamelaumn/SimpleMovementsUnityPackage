#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ProceduralDungeon;
using ProceduralDungeon.EditorTools;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// The items the game makes by itself, by their ids: everyday things, herbs and ingredients, brews, fruit, raw materials,
/// written sheets, coins - with their names, groups and pictures, for lists and menus of the editor.
/// </summary>
internal static class GameItems
{
    internal sealed class Entry
    {
        public string Id, Name, Group;
        /// <summary>An item of the project (null = one the game makes).</summary>
        public ItemSO Item;
        /// <summary>No item, but something that may turn out to be one or the other: a jar.</summary>
        public bool IsThing;
    }

    private static List<Entry> all;
    private static readonly Dictionary<string, Sprite> pictures = new Dictionary<string, Sprite>();

    /// <summary>Every one of them, group by group; the project's own items come first.</summary>
    public static IReadOnlyList<Entry> All
    {
        get
        {
            if (all != null)
                return all;
            all = new List<Entry>();
            foreach (ItemSO i in SMEditorGUI.All<ItemSO>().OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase))
                all.Add(new Entry { Item = i, Id = "", Name = i.Name, Group = "Your Items" });
            foreach (Good g in Goods.All)
                Add(g.id, g.name, "Everyday Things");
            foreach (AlchemyDefaults.IngredientPreset p in AlchemyDefaults.Ingredients())
                Add(AlchemyItems.IngredientPrefix + p.id, p.name, p.kind == MaterialKind.Herb ? "Herbs" : "Ingredients");
            foreach (AlchemyOutcome o in AlchemyDatabase.Instance.Rules.Outcomes)
                if (o != null && o.producesItems)
                    for (int t = 0; t < Mathf.Max(1, o.tiers.Count); t++)
                        Add($"{AlchemyItems.PotionPrefix}{o.id}#{t}", o.TierName(t), "Brews");
            foreach (PlantSpeciesData p in AgricultureDatabase.Instance.AllSpecies)
                Add(AgriIds.Produce(p.id), p.Produce.name, "Fruit And Vegetables");
            foreach (PlantSpeciesData p in AgricultureDatabase.Instance.AllSpecies)
                Add(AgriIds.Seed(p.id), Goods.NameOf(AgriIds.Seed(p.id)) ?? p.id + " Seeds", "Farming");
            foreach (string id in AgriDefaults.Tools().Select(t => AgriIds.Tool(t.id)).Concat(AgriDefaults.Instruments().Select(t => AgriIds.Instrument(t.id))).Concat(AgriDefaults.Containers().Select(t => AgriIds.Container(t.id))))
                Add(id, Goods.NameOf(id), "Farming");
            AddStock();
            foreach (BookRecipe r in WrittenBooks.Kinds)
                Add(WrittenBooks.Prefix + r.Kind, ObjectNames.NicifyVariableName(r.Kind), "Writings");
            foreach (string metal in new[] { "gold", "silver", "copper" })
                Add(Goods.MoneyPrefix + metal, Goods.MoneyName(Goods.MoneyPrefix + metal, 2), "Coins");
            return all;
        }
    }

    /// <summary>What stands about and may turn out to be this or that: a jar, a bottle, a flask.</summary>
    public static IEnumerable<Entry> Things => Goods.Things.OrderBy(t => t.name, StringComparer.OrdinalIgnoreCase).Select(t => new Entry { Id = t.id, Name = t.name, Group = "This Or That", IsThing = true });

    private static void Add(string id, string name, string group)
    {
        if (!string.IsNullOrEmpty(name))
            all.Add(new Entry { Id = id, Name = name, Group = group });
    }

    private static void AddStock()
    {
        CraftRules rules = null;
        try
        {
            rules = CraftDatabase.Instance != null ? CraftDatabase.Instance.Rules : null;
        }
        catch (Exception)
        {
            // (It says itself what is wrong with it.)
        }
        if (rules == null)
            return;
        const string prefix = "craftstock:";
        foreach (var m in CraftDefaults.StockMetals())
            Add($"{prefix}{CraftStockKind.Metal}:{m.name}", m.name + " Bar", "Raw Materials");
        foreach (CraftOreDefinition o in rules.Ores)
            Add($"{prefix}{CraftStockKind.Ore}:{o.id}", o.Name, "Raw Materials");
        foreach (CraftGemDefinition g in rules.Gems)
            Add($"{prefix}{CraftStockKind.Gem}:{g.id}", $"{g.Name} (rough)", "Raw Materials");
        foreach (CraftHideDefinition h in rules.Hides)
            Add($"{prefix}{CraftStockKind.Hide}:{h.id}", h.textile ? h.Name : $"{h.Name} (hide)", "Cloth And Hides");
        foreach (CraftWoodDefinition w in rules.Woods)
            Add($"{prefix}{CraftStockKind.Wood}:{w.id}", $"{w.Name} (wood)", "Raw Materials");
        foreach (CraftFuel f in rules.Fuels)
            Add($"{prefix}{CraftStockKind.Fuel}:{f.id}", f.Name, "Raw Materials");
        foreach (CraftSupplyDefinition s in rules.Supplies)
            Add($"{prefix}{CraftStockKind.Supply}:{s.id}", s.Name, "Craft Supplies");
    }

    // What was made to be shown in the editor goes before scripts are loaded anew: nothing would know of it any more.
    [InitializeOnLoadMethod]
    private static void CleanUp() => AssemblyReloadEvents.beforeAssemblyReload += () =>
    {
        ThingPlaces.Forget();
        Goods.Forget();
        GoodsLook.Forget();
    };

    /// <summary>Looks at everything again (items were made or taken away).</summary>
    public static void Reload()
    {
        all = null;
        pictures.Clear();
    }

    /// <summary>The picture of an item (null = it has none).</summary>
    public static Sprite Picture(ItemSO item, string id)
    {
        if (item != null)
            return item.Icon;
        if (string.IsNullOrWhiteSpace(id))
            return null;
        if (pictures.TryGetValue(id, out Sprite known) && known != null)
            return known;
        Sprite s = null;
        if (Goods.IsMoney(id))
            s = ThingPlaces.Picture(id.Substring(Goods.MoneyPrefix.Length) + "_coins");
        else if (id.StartsWith(WrittenBooks.Prefix, StringComparison.Ordinal))
            s = ThingPlaces.Picture("scroll");
        else
        {
            ItemSO made = Goods.Item(id);
            s = made != null ? made.Icon : null;
        }
        return s != null ? pictures[id] = s : null;
    }

    /// <summary>What a find is called (null = there is no such item).</summary>
    public static string NameOf(ItemSO item, string id)
    {
        if (item != null)
            return item.Name;
        // (A kind of written sheet: which one it is comes out when somebody finds it.)
        if (id != null && id.StartsWith(WrittenBooks.Prefix, StringComparison.Ordinal) && WrittenBooks.Kind(id.Substring(WrittenBooks.Prefix.Length)) != null)
            return ObjectNames.NicifyVariableName(id.Substring(WrittenBooks.Prefix.Length));
        return Goods.NameOf(id);
    }
}

/// <summary>
/// A small window to choose an item in: the project's own and all that the game makes, with a picture, a search field and a filter
/// by group.
/// </summary>
internal sealed class GameItemPicker : PopupWindowContent
{
    private readonly Func<GameItems.Entry, bool> isIn;
    private readonly Action<GameItems.Entry> chosen;
    private readonly bool one;
    private readonly List<GameItems.Entry> all, shown = new List<GameItems.Entry>();
    private readonly SMListView list = new SMListView(26f);
    private readonly SearchField field = new SearchField();
    private readonly string[] groups;
    private string search = "", filtered;
    private int group, filteredGroup = -1;

    private static string lastGroup = "";

    /// <summary>
    /// Opens it under a button. <paramref name="chosen"/> is called for every item that is clicked; those <paramref name="isIn"/> says yes
    /// to are ticked. With <paramref name="one"/> the first click closes it. <paramref name="things"/>: what may turn out to be this or
    /// that (a jar) is there to choose too.
    /// </summary>
    public static void Open(Rect under, Func<GameItems.Entry, bool> isIn, Action<GameItems.Entry> chosen, bool one = false, bool things = false) =>
        PopupWindow.Show(under, new GameItemPicker(isIn, chosen, one, things));

    private GameItemPicker(Func<GameItems.Entry, bool> isIn, Action<GameItems.Entry> chosen, bool one, bool things)
    {
        all = things ? GameItems.Things.Concat(GameItems.All).ToList() : GameItems.All.ToList();
        this.isIn = isIn;
        this.chosen = chosen;
        this.one = one;
        groups = new[] { "Everything" }.Concat(all.Select(e => e.Group).Distinct()).ToArray();
        group = Mathf.Max(0, Array.IndexOf(groups, lastGroup));
    }

    public override Vector2 GetWindowSize() => new Vector2(360f, 440f);

    public override void OnOpen() => field.SetFocus();

    public override void OnGUI(Rect rect)
    {
        var row = new SMEditorGUI.Row(new Rect(rect.x + 6f, rect.y + 6f, rect.width - 12f, 20f));
        group = EditorGUI.Popup(row.Right(130f), group, groups);
        lastGroup = groups[group];
        search = field.OnGUI(SMEditorGUI.Middle(row.rest), search);
        if (filtered != search || filteredGroup != group)
            Filter();
        var area = new Rect(rect.x + 4f, rect.y + 32f, rect.width - 8f, rect.height - 56f);
        if (shown.Count == 0)
            GUI.Label(area, "No item is called that.", SMEditorGUI.Centred);
        else
            list.Draw(area, shown.Count, Draw);
        GUI.Label(new Rect(rect.x + 6f, rect.yMax - 21f, rect.width - 12f, 18f), $"{shown.Count} item{(shown.Count == 1 ? "" : "s")}: {(one ? "click one" : "click to add")}", SMEditorGUI.MutedLine);
        Event e = Event.current;
        if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape)
            editorWindow.Close();
        if (e.type == EventType.MouseMove)
            editorWindow.Repaint();
    }

    private void Draw(int i, Rect r)
    {
        GameItems.Entry e = shown[i];
        bool on = isIn != null && isIn(e);
        SMEditorGUI.Paint(r, on ? SMEditorGUI.SelectedColor : i % 2 == 1 ? SMEditorGUI.StripeColor : Color.clear);
        var row = new SMEditorGUI.Row(new Rect(r.x + 3f, r.y, r.width - 6f, r.height));
        Rect picture = SMEditorGUI.Middle(row.Left(22f), 22f);
        if (Event.current.type == EventType.Repaint)
            SMEditorGUI.Icon(picture, e.IsThing ? ThingPlaces.Look(e.Id) : GameItems.Picture(e.Item, e.Id));
        GUI.Label(row.Right(110f), e.Group, SMEditorGUI.MutedRight);
        GUI.Label(row.rest, SMEditorGUI.Text((on ? "✓ " : "") + e.Name, e.Item != null ? e.Item.Description : e.Id), SMEditorGUI.RowName);
        if (!GUI.Button(r, GUIContent.none, GUIStyle.none))
            return;
        chosen(e);
        if (one)
            editorWindow.Close();
    }

    private void Filter()
    {
        filtered = search;
        filteredGroup = group;
        shown.Clear();
        string[] words = search.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        foreach (GameItems.Entry e in all)
            if ((group == 0 || e.Group == groups[group]) && words.All(w => e.Name.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0 || e.Id.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0))
                shown.Add(e);
        list.scroll = Vector2.zero;
    }
}

/// <summary>On which built-in models a thing stands about, and what it looks like there. Found out once, beside the editor's work.</summary>
internal static class ThingPlaces
{
    private sealed class Known
    {
        public readonly Dictionary<string, List<string>> Models = new Dictionary<string, List<string>>();
        public readonly Dictionary<string, PropMesh> Shapes = new Dictionary<string, PropMesh>();
    }

    private static Task<Known> looking;
    private static readonly Dictionary<string, Sprite> pictures = new Dictionary<string, Sprite>();

    private static Known All
    {
        get
        {
            if (looking == null)
            {
                looking = Task.Run(Look);
                EditorApplication.update += Watch;
            }
            return looking.IsCompleted && !looking.IsFaulted ? looking.Result : null;
        }
    }

    /// <summary>Once it is found out, lists that show it are drawn again.</summary>
    private static void Watch()
    {
        if (!looking.IsCompleted)
            return;
        EditorApplication.update -= Watch;
        if (looking.IsFaulted)
            Debug.LogException(looking.Exception);
        PropPictures.Tell();
    }

    /// <summary>Is it found out? (Ask again a moment later when it is not.)</summary>
    public static bool Ready => All != null;

    /// <summary>Waits until it is (tests).</summary>
    public static void Wait()
    {
        _ = All;
        looking.Wait();
    }

    private static Known Look()
    {
        var k = new Known();
        foreach (PropModels.Model m in PropModels.All)
            for (int v = 0; v < m.Versions; v++)
            {
                PropDesign d = m.Design(PropPalette.Of(DungeonType.Classic), v, m.Sized ? 4.5f : 0f);
                foreach (PropThing t in d.Things)
                {
                    if (!k.Models.TryGetValue(t.Id, out List<string> on))
                    {
                        k.Models[t.Id] = on = new List<string>();
                        k.Shapes[t.Id] = d.Mesh.Only(t.Piece);
                    }
                    if (!on.Contains(m.Name))
                        on.Add(m.Name);
                }
            }
        return k;
    }

    /// <summary>Destroys the pictures.</summary>
    internal static void Forget()
    {
        foreach (Sprite s in pictures.Values)
            if (s != null)
            {
                Texture picture = s.texture;
                Object.DestroyImmediate(s);
                Object.DestroyImmediate(picture);
            }
        pictures.Clear();
    }

    /// <summary>The ids of everything that is on a model (empty: not known yet).</summary>
    public static IEnumerable<string> Ids => All != null ? All.Models.Keys : Enumerable.Empty<string>();

    /// <summary>The names of the models it is on (empty: on none, or it is not known yet).</summary>
    public static IReadOnlyList<string> Of(string thing) => All != null && All.Models.TryGetValue(thing, out List<string> on) ? on : (IReadOnlyList<string>)Array.Empty<string>();

    /// <summary>The best picture of a thing: of the item it is, else as it stands there, else of what it may turn out to be (null = none yet).</summary>
    public static Sprite Look(string thing)
    {
        if (string.IsNullOrEmpty(thing))
            return null;
        Sprite s = GoodsLook.Icon(thing);
        if (s == null)
            s = Picture(thing);
        if (s != null)
            return s;
        LooseThing t = Goods.Thing(thing);
        return t != null && t.finds.Count > 0 ? GameItems.Picture(t.finds[0].item, t.finds[0].id) : Goods.NameOf(thing) != null ? GameItems.Picture(null, thing) : null;
    }

    /// <summary>A picture of it as it stands there (null = it is not known yet, or on no model).</summary>
    public static Sprite Picture(string thing)
    {
        if (string.IsNullOrEmpty(thing))
            return null;
        if (pictures.TryGetValue(thing, out Sprite s) && s != null)
            return s;
        if (All == null || !All.Shapes.TryGetValue(thing, out PropMesh shape))
            return null;
        return pictures[thing] = PropIcon.Of(shape, thing, 64, GoodsLook.Turn(shape));
    }
}

/// <summary>Draws a list of finds: what a thing may turn out to be, each with its picture, its name and how often it is that one.</summary>
internal static class FindList
{
    /// <summary>
    /// Draws and changes a list of <see cref="Find"/>s. <paramref name="none"/> is said when it is empty. <paramref name="things"/>: one of
    /// them may also be a thing that turns out to be this or that (a jar).
    /// </summary>
    public static void Draw(SerializedProperty finds, string none, string add = "Add An Item...", bool things = false)
    {
        float sum = 0f;
        for (int i = 0; i < finds.arraySize; i++)
            sum += Mathf.Max(0f, finds.GetArrayElementAtIndex(i).FindPropertyRelative("share").floatValue);
        if (finds.arraySize == 0)
            SMEditorGUI.Explain(none);
        int gone = -1;
        for (int i = 0; i < finds.arraySize; i++)
        {
            SerializedProperty f = finds.GetArrayElementAtIndex(i), share = f.FindPropertyRelative("share"), item = f.FindPropertyRelative("item"), id = f.FindPropertyRelative("id");
            var own = item.objectReferenceValue as ItemSO;
            LooseThing thing = things && own == null ? Goods.Thing(id.stringValue) : null;
            string name = thing != null ? thing.name : GameItems.NameOf(own, id.stringValue);
            Rect r = EditorGUILayout.GetControlRect(false, 28f);
            SMEditorGUI.Paint(r, i % 2 == 0 ? SMEditorGUI.StripeColor : Color.clear);
            var row = new SMEditorGUI.Row(r);
            Rect picture = SMEditorGUI.Middle(row.Left(26f, 6f), 26f);
            if (Event.current.type == EventType.Repaint)
                SMEditorGUI.Icon(picture, thing != null ? ThingPlaces.Look(thing.id) : GameItems.Picture(own, id.stringValue));
            if (GUI.Button(SMEditorGUI.Middle(row.Right(18f, 2f)), SMEditorGUI.Text("×", "Take it out"), SMEditorGUI.Cross))
                gone = i;
            Rect number = row.Right(42f, 6f), bar = row.Right(row.rest.width > 230f ? 74f : 46f, 6f);
            float now = Mathf.Max(0f, share.floatValue);
            SMEditorGUI.Bar(SMEditorGUI.Middle(bar, 15f), sum > 0f ? now / sum : 0f, sum > 0f && now > 0f ? SMEditorGUI.Percent(now / sum) : "never", null, "How often it is this one.");
            SMEditorGUI.Number(number, share, "How often, compared with the others. 0 = never.");
            Color before = GUI.color;
            if (name == null)
                GUI.color = SMEditorGUI.Bad;
            string said = name ?? (string.IsNullOrWhiteSpace(id.stringValue) ? "no item chosen" : $"there is no item '{id.stringValue}'");
            if (GUI.Button(row.rest, SMEditorGUI.Text(said, own != null ? "Click to choose another." : id.stringValue + "\nClick to choose another."), SMEditorGUI.RowName))
                Choose(row.rest, finds.serializedObject, f.propertyPath, things);
            GUI.color = before;
        }
        if (gone >= 0)
            finds.DeleteArrayElementAtIndex(gone);
        Rect at = EditorGUILayout.GetControlRect(false, 21f);
        var line = new SMEditorGUI.Row(at);
        Rect button = line.Left(Mathf.Min(130f, at.width * 0.5f), 6f);
        SerializedObject of = finds.serializedObject;
        string path = finds.propertyPath;
        if (GUI.Button(button, SMEditorGUI.Text(add, "An item of your project, or one that the game makes: bread, a herb, a brew, coins...")))
            GameItemPicker.Open(button, e => IsIn(of, path, e), e => Put(of, path, e), false, things);
        GUI.Label(line.rest, "or drop items here", SMEditorGUI.DropStyle);
        List<ItemSO> dropped = SMEditorGUI.Dropped<ItemSO>(line.rest);
        if (dropped == null)
            return;
        of.ApplyModifiedProperties();
        foreach (ItemSO i in dropped)
            if (!IsIn(of, path, new GameItems.Entry { Item = i }))
                Put(of, path, new GameItems.Entry { Item = i, Id = "" });
    }

    /// <summary>One single find: a line with its picture and its name, to click for another.</summary>
    public static void One(SerializedProperty find)
    {
        var own = find.FindPropertyRelative("item").objectReferenceValue as ItemSO;
        string id = find.FindPropertyRelative("id").stringValue, name = GameItems.NameOf(own, id);
        var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect(false, 28f));
        SMEditorGUI.Paint(row.rest, SMEditorGUI.StripeColor);
        Rect picture = SMEditorGUI.Middle(row.Left(26f, 6f), 26f);
        if (Event.current.type == EventType.Repaint)
            SMEditorGUI.Icon(picture, GameItems.Picture(own, id));
        Rect button = SMEditorGUI.Middle(row.rest, 20f);
        if (EditorGUI.DropdownButton(button, SMEditorGUI.Text(name ?? (string.IsNullOrWhiteSpace(id) ? "Choose an item..." : $"There is no item '{id}'"), "What one gets: an item of your project, or one the game makes."), FocusType.Keyboard))
            Choose(button, find.serializedObject, find.propertyPath, false);
    }

    private static void Choose(Rect under, SerializedObject of, string path, bool things) => GameItemPicker.Open(under, null, e =>
    {
        of.Update();
        Set(of.FindProperty(path), e);
        of.ApplyModifiedProperties();
    }, true, things);

    private static void Set(SerializedProperty find, GameItems.Entry e)
    {
        find.FindPropertyRelative("item").objectReferenceValue = e.Item;
        find.FindPropertyRelative("id").stringValue = IdOf(e);
    }

    /// <summary>(A jar is a thing that may hold this or that; the clay jar itself is the item of that name.)</summary>
    internal static string IdOf(GameItems.Entry e) => e.Item != null ? "" : !e.IsThing && e.Id.IndexOf(':') < 0 && Goods.Thing(e.Id) != null ? Goods.Prefix + e.Id : e.Id;

    private static int IndexOf(SerializedProperty finds, GameItems.Entry e)
    {
        for (int i = 0; i < finds.arraySize; i++)
        {
            SerializedProperty f = finds.GetArrayElementAtIndex(i);
            Object own = f.FindPropertyRelative("item").objectReferenceValue;
            if (e.Item != null ? own == e.Item : own == null && f.FindPropertyRelative("id").stringValue == IdOf(e))
                return i;
        }
        return -1;
    }

    private static bool IsIn(SerializedObject of, string path, GameItems.Entry e)
    {
        of.Update();
        return IndexOf(of.FindProperty(path), e) >= 0;
    }

    /// <summary>Adds an item with an ordinary share, or takes it out again.</summary>
    private static void Put(SerializedObject of, string path, GameItems.Entry e)
    {
        of.Update();
        SerializedProperty finds = of.FindProperty(path);
        int at = IndexOf(finds, e);
        if (at >= 0)
            finds.DeleteArrayElementAtIndex(at);
        else
        {
            float sum = 0f;
            for (int i = 0; i < finds.arraySize; i++)
                sum += Mathf.Max(0f, finds.GetArrayElementAtIndex(i).FindPropertyRelative("share").floatValue);
            float usual = finds.arraySize > 0 && sum > 0f ? Mathf.Max(0.1f, Mathf.Round(sum / finds.arraySize * 10f) / 10f) : 1f;
            finds.arraySize++;
            SerializedProperty f = finds.GetArrayElementAtIndex(finds.arraySize - 1);
            Set(f, e);
            f.FindPropertyRelative("share").floatValue = usual;
        }
        of.ApplyModifiedProperties();
    }
}
#endif
