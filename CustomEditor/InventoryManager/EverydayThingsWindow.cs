#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using ProceduralDungeon.EditorTools;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEngine;

/// <summary>
/// Tools ▸ SimpleMovements ▸ Inventory ▸ Everyday Things. On the first page what stands about in dungeons - a jar, a flask, a sword on a
/// rack: whether players may take it, and what it turns out to be; on the second the everyday things as items: what a loaf of bread
/// weighs, costs and stills. Everything is built in; the first change makes the project's own table (<see cref="GoodsTable"/>).
/// </summary>
public sealed class EverydayThingsWindow : EditorWindow
{
    private const string WindowTitle = "Everyday Things";
    private static readonly string[] pages = { "Lying About", "The Items" };

    [SerializeField] private int page;
    [SerializeField] private string chosenThing = "bottle", chosenGood = "bread";
    [SerializeField] private string search = "";

    private readonly SMListView list = new SMListView(26f);
    private SearchField field;
    private Vector2 scroll;
    private bool wasReady;

    // What is built in, as a table of its own: it is shown with the same fields, but cannot be changed.
    private GoodsTable builtIn;
    private SerializedObject builtInObject, ownObject;

    [MenuItem(SMMenu.Root + "Inventory/Everyday Things", false, SMMenu.Inventory + 2)]
    public static void Open() => Open(null);

    /// <summary>Opens it with one thing chosen ("jar"), or an item ("goods:bread").</summary>
    public static void Open(string id)
    {
        var w = GetWindow<EverydayThingsWindow>(WindowTitle);
        w.minSize = new Vector2(600f, 380f);
        if (!string.IsNullOrEmpty(id))
        {
            bool item = id.StartsWith(Goods.Prefix, StringComparison.Ordinal);
            w.page = item ? 1 : 0;
            w.search = "";
            if (item)
                w.chosenGood = id.Substring(Goods.Prefix.Length);
            else
                w.chosenThing = id;
        }
        w.Show();
    }

    private void OnEnable()
    {
        titleContent = new GUIContent(WindowTitle);
        field = new SearchField();
        builtIn = CreateInstance<GoodsTable>();
        builtIn.hideFlags = HideFlags.HideAndDontSave;
        builtIn.Fill();
        builtInObject = new SerializedObject(builtIn);
        Undo.undoRedoPerformed += Changed;
        _ = ThingPlaces.Ready;   // (found out beside this: it takes a moment)
    }

    private void OnDisable()
    {
        Undo.undoRedoPerformed -= Changed;
        builtInObject?.Dispose();
        ownObject?.Dispose();
        ownObject = null;
        DestroyImmediate(builtIn);
    }

    private void OnProjectChange()
    {
        GameItems.Reload();
        Repaint();
    }

    private void OnInspectorUpdate()
    {
        if (!wasReady && ThingPlaces.Ready)
            Repaint();
    }

    /// <summary>
    /// What is on the models under its own name - a loaf, a herb - and needs no entry in a table is listed too: a project may say that it
    /// is something else.
    /// </summary>
    private void AddWhatIsOnModels()
    {
        if (wasReady || Event.current.type != EventType.Layout || !ThingPlaces.Ready)
            return;
        wasReady = true;
        foreach (string id in ThingPlaces.Ids)
            if (!builtIn.things.Exists(t => Same(t.id, id)))
                builtIn.things.Add(new LooseThing(id, Goods.NameOf(id) ?? id));
        builtInObject.Update();
    }

    /// <summary>What stands about under an id: as the project says, else as built in (null = there is no such thing).</summary>
    private LooseThing ThingOf(string id) => (Own != null ? Own.things.Find(t => t != null && Same(t.id, id)) : null) ?? builtIn.things.Find(t => Same(t.id, id));

    private void Changed()
    {
        Goods.Reload();
        GameItems.Reload();
        changes++;
        Repaint();
    }

    // ------------------------------------------------------------------ the project's table

    private static GoodsTable Own => GoodsTable.Instance;

    private SerializedObject OwnObject
    {
        get
        {
            if (Own == null)
                return ownObject = null;
            if (ownObject == null || ownObject.targetObject != Own)
                ownObject = new SerializedObject(Own);
            return ownObject;
        }
    }

    /// <summary>The project's table, made if there is none yet.</summary>
    internal static GoodsTable Make()
    {
        if (Own != null)
            return Own;
        GoodsTable made = SMAssetsEditor.FindOrCreate<GoodsTable>(SMAssets.Settings, GoodsTable.ResourcesName, null, false);
        GoodsTable.Override(null);
        return made;
    }

    private static int IndexIn(SerializedProperty all, string id)
    {
        for (int i = 0; i < all.arraySize; i++)
            if (string.Equals(all.GetArrayElementAtIndex(i).FindPropertyRelative("id").stringValue, id, StringComparison.OrdinalIgnoreCase))
                return i;
        return -1;
    }

    private bool IsOwn(string id) => Own != null && (page == 0 ? Own.things.Exists(t => t != null && Same(t.id, id)) : Own.goods.Exists(g => g != null && Same(g.id, id)));

    private bool IsBuiltIn(string id) => page == 0 ? IsBuiltInThing(id) : builtIn.goods.Exists(g => Same(g.id, id));

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>Takes a built-in one over into the project's table, to be changed there.</summary>
    private void TakeOver(string id)
    {
        GoodsTable own = Make();
        SMEditorGUI.Change(own, "Change " + id, () =>
        {
            if (page == 0)
                own.things.Add(ThingOf(id).Clone());
            else
                own.goods.Add(Goods.Find(id).Clone());
        });
        Changed();
    }

    private void PutBack(string id)
    {
        SMEditorGUI.Change(Own, "Put Back " + id, () =>
        {
            if (page == 0)
                Own.things.RemoveAll(t => t != null && Same(t.id, id));
            else
                Own.goods.RemoveAll(g => g != null && Same(g.id, id));
        });
        Changed();
    }

    // ------------------------------------------------------------------ the window

    private void OnGUI()
    {
        AddWhatIsOnModels();
        const float side = 232f;
        var left = new Rect(0f, 0f, side, position.height);
        int was = page;
        page = GUI.Toolbar(new Rect(left.x + 6f, 6f, side - 12f, 21f), page, pages);
        if (was != page)
        {
            search = "";
            list.scroll = scroll = Vector2.zero;
            GUI.FocusControl(null);
        }
        search = field.OnGUI(new Rect(left.x + 6f, 32f, side - 12f, 18f), search);
        DrawList(new Rect(0f, 54f, side, position.height - 54f - 30f));
        var under = new Rect(6f, position.height - 25f, side - 12f, 20f);
        if (GUI.Button(under, SMEditorGUI.Text(page == 0 ? "New Thing..." : "New Item...", page == 0
                ? "Something of your own that can stand about: name it in a prefab's Loose Things component."
                : "An everyday thing of your own: bread of another country, a trophy, a keepsake.")))
            TextPopup.Open(under, page == 0 ? "What is it? (Snuffbox, Bird's Nest...)" : "What is the item called? (Rye Bread, Snuffbox...)", MakeOne);
        SMEditorGUI.Paint(new Rect(side, 0f, 1f, position.height), SMEditorGUI.LineColor);

        var right = new Rect(side + 9f, 6f, position.width - side - 17f, position.height - 12f);
        GUILayout.BeginArea(right);
        scroll = EditorGUILayout.BeginScrollView(scroll);
        using (new SMEditorGUI.Column(right.width - 16f))
            DrawChosen(page == 0 ? chosenThing : chosenGood);
        EditorGUILayout.EndScrollView();
        GUILayout.EndArea();
    }

    private void MakeOne(string name)
    {
        string id = new string(name.Trim().ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray()).Trim('_');
        if (id.Length == 0 || (page == 0 ? ThingOf(id) != null : Goods.Find(id) != null))
        {
            EditorUtility.DisplayDialog(WindowTitle, id.Length == 0 ? "The name has no letters." : $"There is already one named \"{name}\".", "OK");
            return;
        }
        GoodsTable own = Make();
        SMEditorGUI.Change(own, "New " + name, () =>
        {
            if (page == 0)
                own.things.Add(new LooseThing(id, name.Trim()));
            else
                own.goods.Add(new Good(id, name.Trim(), GoodKind.Curio, 0.5f, 5f, ""));
        });
        if (page == 0)
            chosenThing = id;
        else
            chosenGood = id;
        search = "";
        Changed();
    }

    // ------------------------------------------------------------------ the list

    private readonly struct Line
    {
        public readonly string Id, Name, Note, Problem;
        public readonly bool On;

        public Line(string id, string name, string note, bool on, string problem = null)
        {
            Id = id;
            Name = name;
            Note = note;
            On = on;
            Problem = problem;
        }
    }

    private List<Line> lines;
    private (int, string, int, bool) linesFor;
    private int changes;

    private List<Line> Lines()
    {
        // (Only between two passes: what a pass shows must stay as it was laid out.)
        var now = (page, search, changes + (Own != null ? EditorUtility.GetDirtyCount(Own) : 0), wasReady);
        if (lines == null || !linesFor.Equals(now) && Event.current.type == EventType.Layout)
        {
            linesFor = now;
            lines = Collect();
        }
        return lines;
    }

    private List<Line> Collect()
    {
        IEnumerable<Line> all = page == 0
            ? AllThings().OrderBy(t => t.name, StringComparer.OrdinalIgnoreCase).Select(t => new Line(t.id, t.name, t.canBeTaken ? "" : "stays", t.canBeTaken, ProblemOf(t)))
            : Goods.All.OrderBy(g => g.kind).ThenBy(g => g.name, StringComparer.OrdinalIgnoreCase).Select(g => new Line(g.id, g.name, Goods.KindName(g.kind), true));
        string[] words = search.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        return all.Where(l => words.All(w => l.Name.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0 || l.Id.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0 || l.Note.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0)).ToList();
    }

    private IEnumerable<LooseThing> AllThings()
    {
        foreach (LooseThing t in builtIn.things)
            yield return ThingOf(t.id);
        if (Own != null)
            foreach (LooseThing t in Own.things)
                if (t != null && !string.IsNullOrWhiteSpace(t.id) && !IsBuiltInThing(t.id))
                    yield return t;
    }

    private bool IsBuiltInThing(string id) => builtIn.things.Exists(t => Same(t.id, id));

    private void DrawList(Rect area)
    {
        List<Line> lines = Lines();
        if (lines.Count == 0)
        {
            GUI.Label(area, "Nothing is called that.", SMEditorGUI.Centred);
            return;
        }
        string chosen = page == 0 ? chosenThing : chosenGood;
        Event e = Event.current;
        if (e.type == EventType.KeyDown && !EditorGUIUtility.editingTextField && (e.keyCode == KeyCode.UpArrow || e.keyCode == KeyCode.DownArrow))
        {
            int at = Mathf.Clamp(lines.FindIndex(l => Same(l.Id, chosen)) + (e.keyCode == KeyCode.UpArrow ? -1 : 1), 0, lines.Count - 1);
            Choose(lines[at].Id);
            list.Reveal(at, area.height);
            e.Use();
        }
        list.Draw(area, lines.Count, (i, r) =>
        {
            Line l = lines[i];
            SMEditorGUI.Paint(r, Same(l.Id, chosen) ? SMEditorGUI.SelectedColor : i % 2 == 1 ? SMEditorGUI.StripeColor : Color.clear);
            var row = new SMEditorGUI.Row(new Rect(r.x + 5f, r.y, r.width - 9f, r.height));
            Rect picture = SMEditorGUI.Middle(row.Left(22f, 6f), 22f);
            if (Event.current.type == EventType.Repaint)
                SMEditorGUI.Icon(picture, PictureOf(l.Id));
            if (IsOwn(l.Id))
                SMEditorGUI.Paint(new Rect(r.x, r.y + 2f, 3f, r.height - 4f), SMEditorGUI.Accent);
            if (l.Problem != null)
                GUI.Label(SMEditorGUI.Middle(row.Right(18f)), SMEditorGUI.Text("", l.Problem, SMEditorGUI.UnityIcon("console.warnicon.sml")));
            else if (l.Note.Length > 0)
                GUI.Label(row.Right(58f), l.Note, SMEditorGUI.MutedRight);
            Color before = GUI.color;
            if (!l.On)
                GUI.color = new Color(before.r, before.g, before.b, before.a * 0.6f);
            GUI.Label(row.rest, l.Name, SMEditorGUI.RowName);
            GUI.color = before;
            if (GUI.Button(r, GUIContent.none, GUIStyle.none))
                Choose(l.Id);
        });
    }

    private void Choose(string id)
    {
        if (page == 0)
            chosenThing = id;
        else
            chosenGood = id;
        scroll = Vector2.zero;
        GUI.FocusControl(null);
        Repaint();
    }

    private Sprite PictureOf(string id)
    {
        if (page == 1)
        {
            Good g = Goods.Find(id);
            return g != null && g.icon != null ? g.icon : GoodsLook.Icon(id);
        }
        return ThingPlaces.Look(id);
    }

    // ------------------------------------------------------------------ what is wrong

    /// <summary>What of the project's table does not work, in sentences.</summary>
    internal static List<string> Problems()
    {
        var all = new List<string>();
        if (Own == null)
            return all;
        foreach (LooseThing t in Own.things)
            if (t != null && ProblemOf(t) is string wrong)
                all.Add($"Everyday Things: {wrong}");
        foreach (IGrouping<string, string> twice in Own.things.Where(t => t != null).Select(t => t.id).Concat(Own.goods.Where(g => g != null).Select(g => Goods.Prefix + g.id)).GroupBy(id => id.ToLowerInvariant()).Where(g => g.Count() > 1))
            all.Add($"Everyday Things: '{twice.Key}' is in the table twice; only the last one counts.");
        return all;
    }

    private static string ProblemOf(LooseThing t)
    {
        if (!t.canBeTaken)
            return null;
        Find unknown = t.finds.Find(f => f != null && f.share > 0f && f.item == null && GameItems.NameOf(null, f.id) == null);
        return unknown == null ? null : string.IsNullOrWhiteSpace(unknown.id) ? $"'{t.name}' may turn out to be nothing: a line of its list has no item." : $"'{t.name}' may turn out to be '{unknown.id}', but there is no such item.";
    }

    // ------------------------------------------------------------------ the chosen one

    private void DrawChosen(string id)
    {
        string name = page == 0 ? ThingOf(id)?.name : Goods.Find(id)?.name;
        if (name == null)
        {
            SMEditorGUI.Explain("Choose something on the left.");
            return;
        }
        bool own = IsOwn(id);
        Rect head = EditorGUILayout.GetControlRect(false, 62f);
        var row = new SMEditorGUI.Row(head);
        Rect picture = row.Left(62f, 10f);
        SMEditorGUI.Paint(picture, SMEditorGUI.GrooveColor);
        if (Event.current.type == EventType.Repaint)
            SMEditorGUI.Icon(new Rect(picture.x + 3f, picture.y + 3f, 56f, 56f), PictureOf(id));
        GUI.Label(new Rect(row.rest.x, head.y + 2f, row.rest.width, 20f), name, SMEditorGUI.Title);
        GUI.Label(new Rect(row.rest.x, head.y + 22f, row.rest.width, 40f), page == 0 ? Where(id) : ItemSentence(Goods.Find(id)), SMEditorGUI.Muted);

        if (own)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                SMEditorGUI.Explain(IsBuiltIn(id) ? "Changed by this project." : "This project's own.");
                GUILayout.FlexibleSpace();
                if (GUILayout.Button(IsBuiltIn(id) ? SMEditorGUI.Text("As Built In", "Takes the changes back.") : SMEditorGUI.Text("Delete", "Takes it out of the project's table."), EditorStyles.miniButton, GUILayout.Width(84f)))
                {
                    PutBack(id);
                    GUIUtility.ExitGUI();
                }
            }
        }
        else if (SMEditorGUI.Note("It is as built in.", MessageType.Info, "Change It", Own == null
                     ? $"Makes the project's own table ({SMAssets.FolderPath(SMAssets.Settings)}/{GoodsTable.ResourcesName}) with this in it."
                     : "Puts it into the project's table, where it can be changed."))
        {
            TakeOver(id);
            GUIUtility.ExitGUI();
        }

        SerializedObject of = own ? OwnObject : builtInObject;
        of.Update();
        SerializedProperty all = of.FindProperty(page == 0 ? "things" : "goods");
        int index = IndexIn(all, id);
        if (index < 0)
            return;
        SerializedProperty p = all.GetArrayElementAtIndex(index);
        using (new EditorGUI.DisabledScope(!own))
        {
            if (page == 0)
                DrawThing(p, id);
            else
                DrawGood(p, id);
        }
        if (own && of.ApplyModifiedProperties())
            Changed();
    }

    private static string Where(string id)
    {
        if (!ThingPlaces.Ready)
            return "Looking where it stands about...";
        IReadOnlyList<string> on = ThingPlaces.Of(id);
        return on.Count == 0
            ? $"On none of the built-in models. Name it \"{id}\" in a prefab's Loose Things component."
            : $"On {on.Count} model{(on.Count == 1 ? "" : "s")}: {string.Join(", ", on.Take(7))}{(on.Count > 7 ? "..." : "")}.";
    }

    private void DrawThing(SerializedProperty p, string id)
    {
        SerializedProperty can = p.FindPropertyRelative("canBeTaken"), finds = p.FindPropertyRelative("finds");
        DungeonFields.Toggle(can, "Players May Take It", "Off = it stays where it is, as decoration.");
        EditorGUILayout.PropertyField(p.FindPropertyRelative("name"), new GUIContent("Name", "Its name in lists of the editor. Players read the name of what it turns out to be."));
        GUILayout.Space(4f);
        GUILayout.Label("What It Turns Out To Be", EditorStyles.boldLabel);
        bool itself = Goods.NameOf(id) != null;
        FindList.Draw(finds, itself ? $"Nothing else: it is the {Goods.NameOf(id)}." : "Nobody has said yet which item it is.");
        if (Arms.TryGetValue(id, out WeaponCategory[] kinds))
            DrawArms(finds, can, id, kinds);
        else if (finds.arraySize == 0 && !itself && can.boolValue)
            SMEditorGUI.Note("As long as it is no item, players cannot take it.", MessageType.Warning);
        if (finds.arraySize > 1)
            SMEditorGUI.Explain("Which one it is comes from the dungeon's seed: all players of a session find the same. They see the name before they take it.");
    }

    // ------------------------------------------------------------------ arms

    /// <summary>Which weapons of a project hang on the racks.</summary>
    private static readonly Dictionary<string, WeaponCategory[]> Arms = new Dictionary<string, WeaponCategory[]>(StringComparer.OrdinalIgnoreCase)
    {
        ["sword"] = new[] { WeaponCategory.Sword, WeaponCategory.Greatsword },
        ["axe"] = new[] { WeaponCategory.Axe },
        ["mace"] = new[] { WeaponCategory.Mace, WeaponCategory.Hammer },
        ["spear"] = new[] { WeaponCategory.Spear },
        ["shield"] = new[] { WeaponCategory.Shield },
        ["pickaxe"] = new[] { WeaponCategory.Tool },
    };

    private void DrawArms(SerializedProperty finds, SerializedProperty can, string id, WeaponCategory[] kinds)
    {
        if (finds.arraySize == 0)
            SMEditorGUI.Explain("Arms on racks and walls are decoration until you say which weapons of your project they are: free weapons change a game.");
        List<WeaponSO> fit = SMEditorGUI.All<WeaponSO>().Where(w => kinds.Contains(w.Category) && (id != "pickaxe" || w.ToolType == ToolType.PickAxe)).ToList();
        using (new EditorGUI.DisabledScope(fit.Count == 0))
        {
            string words = fit.Count == 0 ? "This project has none" : fit.Count == 1 ? $"Use {fit[0].Name}" : $"Use The {fit.Count} Of This Project";
            if (!GUILayout.Button(SMEditorGUI.Text(words, "Puts them into the list, the dearer the rarer, and lets players take them."), GUILayout.Width(200f)))
                return;
        }
        finds.arraySize = fit.Count;
        float cheapest = fit.Min(w => Mathf.Max(1f, w.Price));
        for (int i = 0; i < fit.Count; i++)
        {
            SerializedProperty f = finds.GetArrayElementAtIndex(i);
            f.FindPropertyRelative("item").objectReferenceValue = fit[i];
            f.FindPropertyRelative("id").stringValue = "";
            f.FindPropertyRelative("share").floatValue = Mathf.Max(0.1f, Mathf.Round(cheapest / Mathf.Max(1f, fit[i].Price) * 100f) / 10f);
        }
        can.boolValue = true;
    }

    // ------------------------------------------------------------------ items

    private static string ItemSentence(Good g)
    {
        var does = new List<string>();
        void Add(float much, string what)
        {
            if (much != 0f)
                does.Add($"{what} {(much > 0f ? "+" : "")}{much:0.#}");
        }
        Add(g.food, "food");
        Add(g.drink, "drink");
        Add(g.health, "health");
        Add(g.stamina, "stamina");
        Add(g.warmth, "warmth");
        return $"{Goods.KindName(g.kind)}, {g.weight:0.##} kg, worth {g.price:0.##}" + (does.Count > 0 ? $". Whoever has it: {string.Join(", ", does)}" : "") + $".\nIts id: {Goods.Prefix}{g.id}";
    }

    private void DrawGood(SerializedProperty p, string id)
    {
        SerializedProperty P(string name) => p.FindPropertyRelative(name);
        EditorGUILayout.PropertyField(P("name"));
        EditorGUILayout.PropertyField(P("description"));
        EditorGUILayout.PropertyField(P("kind"));
        DungeonFields.Number(P("weight"), "Weight", "kg");
        DungeonFields.Number(P("price"), "Worth", "");
        EditorGUILayout.PropertyField(P("stack"), new GUIContent("In One Slot", "How many fit in one slot."));
        EditorGUILayout.PropertyField(P("cells"), new GUIContent("Cells", "Cells it takes in a grid inventory (width x height)."));
        GUILayout.Space(4f);
        GUILayout.Label("Eaten Or Drunk", EditorStyles.boldLabel);
        DungeonFields.Number(P("food"), "Stills Hunger", "", "Hunger it stills.", -1000f);
        DungeonFields.Number(P("drink"), "Quenches Thirst", "", "Thirst it quenches.", -1000f);
        DungeonFields.Number(P("health"), "Heals", "", "Health it restores.", -1000f);
        DungeonFields.Number(P("stamina"), "Gives Stamina", "", "Stamina it restores.", -1000f);
        DungeonFields.Number(P("warmth"), "Warms", "", "Warmth it gives (minus = it cools).", -1000f);
        DrawLeaves(P("leaves"));
        // (The field brings the title "Look" with it.)
        EditorGUILayout.PropertyField(P("model"), new GUIContent("Your Own Model", "Lies in the world and is held in the hand. Empty = the built-in one."));
        EditorGUILayout.PropertyField(P("icon"), new GUIContent("Your Own Picture", "Shown in the bag. Empty = a picture of the built-in model."));
        if (GoodsLook.Shape(id) == null && (P("model").objectReferenceValue == null || P("icon").objectReferenceValue == null))
            SMEditorGUI.Note("The game does not know what it looks like: give it a model and a picture.", MessageType.Warning);
    }

    private static void DrawLeaves(SerializedProperty leaves)
    {
        List<Good> all = Goods.All.OrderBy(g => g.name, StringComparer.OrdinalIgnoreCase).ToList();
        var names = new[] { "nothing" }.Concat(all.Select(g => g.name)).ToArray();
        int at = all.FindIndex(g => Same(g.id, leaves.stringValue)) + 1;
        Rect r = EditorGUILayout.GetControlRect();
        EditorGUI.BeginChangeCheck();
        int now = EditorGUI.Popup(EditorGUI.PrefixLabel(r, SMEditorGUI.Text("Leaves Behind", "What is left in the hand afterwards: an empty tankard.")), at, names);
        if (EditorGUI.EndChangeCheck())
            leaves.stringValue = now == 0 ? "" : all[now - 1].id;
    }
}

/// <summary>The project's table of everyday things: what it changes, and the way to the window where they are changed.</summary>
[CustomEditor(typeof(GoodsTable))]
public sealed class GoodsTableEditor : Editor
{
    public override void OnInspectorGUI()
    {
        var table = (GoodsTable)target;
        SMEditorGUI.Explain($"This project changes {Count(table.things.Count, "thing")} that stand about and {Count(table.goods.Count, "item")}; everything else is as built in.");
        if (GoodsTable.Instance != table && SMEditorGUI.Note($"The game does not use this table: it looks for one named {GoodsTable.ResourcesName} in {SMAssets.FolderPath(SMAssets.Settings)}.", MessageType.Warning,
                GoodsTable.Instance != null ? "Show That" : null))
            SMEditorGUI.Show(GoodsTable.Instance);
        if (GUILayout.Button("Open Everyday Things", GUILayout.Height(24f)))
            EverydayThingsWindow.Open();
        GUILayout.Space(4f);
        if (SMEditorGUI.Section("Goods.All", "All Fields", null, false))
        {
            EditorGUI.BeginChangeCheck();
            DrawDefaultInspector();
            if (EditorGUI.EndChangeCheck())
                Goods.Reload();
        }
    }

    private static string Count(int n, string what) => n == 0 ? $"no {what}s" : n == 1 ? $"1 {what}" : $"{n} {what}s";
}
#endif
