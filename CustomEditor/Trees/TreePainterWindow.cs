#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

/// <summary>
/// Tools ▸ SimpleMovements ▸ Scene ▸ Tree Painter.
/// <para>On top: the <see cref="TreeField"/> that is worked on and its kinds of trees. Drop the prefabs or models of trees
/// there: each becomes a <see cref="TreeKind"/> with levels of detail, wind, falling leaves, the prefab's colliders and
/// materials that look like its own.</para>
/// - Paint: a brush in the Scene view that plants, erases, sizes and colours trees, or puts them back on the ground.
/// - Fill: a whole Terrain at once, by its texture layers, heights and slopes.
/// - Convert: finds the trees the scene already has (Terrain trees, placed prefabs) and turns them into painted ones, every
///   tree in the same place with the same colliders.
/// - Wind: how the chosen kinds move, or that they do not.
/// - Numbers: what a camera draws of all that, and what it would be without the culling and the levels of detail.
/// </summary>
public sealed class TreePainterWindow : EditorWindow
{
    /// <summary>A kind of tree in the list, and how much of it is painted.</summary>
    [Serializable]
    private sealed class Choice
    {
        public TreeKind kind;
        public bool on = true;
        public float share = 1f;
    }

    private const string Prefs = "SimpleMovements.TreePainter";
    private static readonly string[] Tabs = { "Paint", "Fill", "Convert", "Wind", "Numbers" };
    private static readonly string[] Modes = { "Paint", "Single", "Erase", "Size", "Colour", "Ground" };

    [SerializeField] private TreeField field;
    [SerializeField] private List<Choice> choices = new List<Choice>();
    [SerializeField] private TreePaintSettings settings = new TreePaintSettings();
    [SerializeField] private int tab;
    [SerializeField] private string report = "";
    // Fill
    [SerializeField] private Terrain terrain;
    [SerializeField] private List<bool> layers = new List<bool>();
    [SerializeField] private bool byHeight;
    [SerializeField] private Vector2 heights = new Vector2(0f, 100f);

    private readonly TreeSceneBrush brush = new TreeSceneBrush();
    private bool painting;
    private Vector2 scroll, kindScroll, reportScroll;
    private List<FoundTrees> found;
    private string staying = "";
    private GrassOriginals originals;
    // Numbers
    private bool gameCamera;
    private TreeRenderer.Numbers numbers;
    private bool measured, waiting;
    private double asked;
    // Wind
    private SerializedObject wind;
    private readonly List<TreeKind> windOf = new List<TreeKind>(), chosen = new List<TreeKind>();

    [MenuItem(SMMenu.Root + "Scene/Tree Painter...", false, SMMenu.Scene + 33)]
    public static void Open() => Open(null);

    /// <summary>Opens the window for a field (null: the one it finds in the scene).</summary>
    public static void Open(TreeField on)
    {
        var window = GetWindow<TreePainterWindow>();
        window.titleContent = new GUIContent("Tree Painter");
        window.minSize = new Vector2(380f, 520f);
        if (on != null) window.SetField(on);
        window.Show();
    }

    private void OnEnable()
    {
        string kept = EditorPrefs.GetString(Prefs, "");
        if (kept.Length > 0) JsonUtility.FromJsonOverwrite(kept, settings);
        SceneView.duringSceneGui += OnScene;
        Undo.undoRedoPerformed += Repaint; // the count of trees
        if (field == null) SetField(FindField());
    }

    private void OnDisable()
    {
        SetPainting(false);
        SceneView.duringSceneGui -= OnScene;
        Undo.undoRedoPerformed -= Repaint;
        EditorPrefs.SetString(Prefs, JsonUtility.ToJson(settings));
        wind?.Dispose();
        wind = null;
    }

    private void OnHierarchyChange()
    {
        if (field == null) SetField(FindField());
        Repaint();
    }

    private static TreeField FindField()
    {
        if (Selection.activeGameObject != null && Selection.activeGameObject.GetComponentInParent<TreeField>() is TreeField chosen && chosen != null) return chosen;
        foreach (TreeField f in UnityVersionCompat.FindObjectsByType<TreeField>(FindObjectsInactive.Exclude)) return f;
        return null;
    }

    private void SetField(TreeField to)
    {
        if (!ReferenceEquals(to, field)) SetPainting(false);
        field = to;
        Repaint();
    }

    // ================================================================== the window

    private void OnGUI()
    {
        DrawField();
        EditorGUILayout.Space(2f);
        tab = GUILayout.Toolbar(tab, Tabs);
        EditorGUILayout.Space(4f);
        scroll = EditorGUILayout.BeginScrollView(scroll);
        if (tab == 0) DrawPaint();
        else if (tab == 1) DrawFill();
        else if (tab == 2) DrawConvert();
        else if (tab == 3) DrawWind();
        else DrawNumbers();
        EditorGUILayout.EndScrollView();
        if (tab != 0) SetPainting(false);

        if (string.IsNullOrEmpty(report)) return;
        EditorGUILayout.Space(4f);
        EditorGUILayout.LabelField("Last result", EditorStyles.boldLabel);
        reportScroll = EditorGUILayout.BeginScrollView(reportScroll, GUILayout.Height(GrassPainterWindow.ResultHeight(position.height)));
        EditorGUILayout.SelectableLabel(report, EditorStyles.wordWrappedLabel, GUILayout.ExpandHeight(true));
        EditorGUILayout.EndScrollView();
        EditorGUILayout.BeginHorizontal();
        if (GUILayout.Button("Copy Result", GUILayout.Width(110f))) EditorGUIUtility.systemCopyBuffer = report;
        if (GUILayout.Button("Clear Result", GUILayout.Width(110f))) report = "";
        EditorGUILayout.EndHorizontal();
    }

    private void DrawField()
    {
        if (!(GraphicsSettings.currentRenderPipeline != null && GraphicsSettings.currentRenderPipeline.GetType().Name.StartsWith("Universal", StringComparison.Ordinal)))
            EditorGUILayout.HelpBox("The package's trees are drawn by the Universal Render Pipeline (URP). This project does not use it now.", MessageType.Warning);

        EditorGUILayout.BeginHorizontal();
        var chosen = (TreeField)EditorGUILayout.ObjectField(new GUIContent("Tree Field", "What is painted. A scene can have several."), field, typeof(TreeField), true);
        if (!ReferenceEquals(chosen, field)) SetField(chosen);
        if (GUILayout.Button(new GUIContent("New", "An empty field: on the scene's Terrain when it has one."), GUILayout.Width(44f))) SetField(MakeField());
        EditorGUILayout.EndHorizontal();

        if (field != null && !field.isActiveAndEnabled) EditorGUILayout.HelpBox("This field is switched off: nothing of it is drawn.", MessageType.Info);
        DrawKinds();
    }

    private TreeField MakeField()
    {
        Terrain on = terrain != null ? terrain : Terrain.activeTerrain;
        return TreeEditSession.CreateField(on != null ? on.gameObject.scene : SceneManager.GetActiveScene(), TreeEditSession.FieldOf(on) == null ? on : null);
    }

    /// <summary>The field, made when there is none yet; its data too.</summary>
    private TreeField NeedField()
    {
        if (field == null) SetField(MakeField());
        if (field.Data == null)
        {
            Undo.RecordObject(field, "New Tree Data");
            field.Data = TreeEditSession.CreateData(field.gameObject.scene.name);
            EditorUtility.SetDirty(field);
        }
        return field;
    }

    // ------------------------------------------------------------------ kinds of trees

    private void DrawKinds()
    {
        // The list follows the field: kinds it does not know yet (chosen before there was a field) stay too.
        if (field != null && field.Data != null)
            foreach (TreeKind kind in field.Data.Kinds)
                if (kind != null && !choices.Exists(c => ReferenceEquals(c.kind, kind))) choices.Add(new Choice { kind = kind });
        choices.RemoveAll(c => c.kind == null);

        if (choices.Count > 0 || field != null && field.Data != null) DrawCount();
        if (choices.Count > 0)
        {
            kindScroll = EditorGUILayout.BeginScrollView(kindScroll, GUILayout.Height(GrassPainterWindow.ListHeight(choices.Count, position.height)));
            for (int i = 0; i < choices.Count; i++)
            {
                Choice c = choices[i];
                EditorGUILayout.BeginHorizontal();
                c.on = EditorGUILayout.Toggle(c.on, GUILayout.Width(16f));
                Rect icon = GUILayoutUtility.GetRect(GrassPainterWindow.Row, GrassPainterWindow.Row, GUILayout.Width(GrassPainterWindow.Row));
                Texture preview = Preview(c.kind);
                if (preview != null) GUI.DrawTexture(icon, preview, ScaleMode.ScaleToFit);
                if (GUILayout.Button(new GUIContent(c.kind.name, "Show its settings: wind, leaves, colliders, distances, sizes."), EditorStyles.label, GUILayout.MinWidth(80f))) Selection.activeObject = c.kind;
                using (new EditorGUI.DisabledScope(!c.on))
                    c.share = EditorGUILayout.Slider(c.share, 0f, 1f, GUILayout.MinWidth(110f));
                EditorGUILayout.EndHorizontal();
            }
            EditorGUILayout.EndScrollView();
        }

        Rect drop = GUILayoutUtility.GetRect(0f, 30f, GUILayout.ExpandWidth(true));
        GUI.Box(drop, choices.Count == 0 ? "Drop the prefabs or models of your trees here" : "Drop more prefabs or models of trees here", EditorStyles.helpBox);
        TakeDrop(drop);
        int old = 0;
        foreach (Choice c in choices) old += TreeKindBuilder.IsOld(c.kind) ? 1 : 0;
        if (old > 0) EditorGUILayout.HelpBox(old + " of these trees were converted by an earlier version of the painter, with worse colours and trunks. Press Build All of These Again.", MessageType.Warning);
        if (choices.Count > 0 && GUILayout.Button(new GUIContent("Build All of These Again",
            "For trees that do not look like their prefabs: measures the colours of the prefabs again and builds the shapes and levels of detail anew. Painted trees and settings stay; changes you made to the converted materials are lost."))
            && EditorUtility.DisplayDialog("Tree Painter", "Build the " + choices.Count + " kinds in this list again from their prefabs?\n\nPainted trees and settings stay. Changes you made to the converted materials are lost.", "Build Again", "Cancel"))
            Do(BuildAgain);
    }

    /// <summary>How much is painted, how many kinds are switched on, and a way to switch all of them.</summary>
    private void DrawCount()
    {
        int on = 0;
        foreach (Choice c in choices) on += c.on ? 1 : 0;
        string trees = field != null && field.Data != null ? field.Data.Trees.Count.ToString("N0") + " trees" : "";
        EditorGUILayout.BeginHorizontal();
        EditorGUILayout.LabelField(trees + (choices.Count > 1 ? (trees.Length > 0 ? ", " : "") + on + " of " + choices.Count + " kinds on" : ""), EditorStyles.miniLabel);
        if (choices.Count > 1)
        {
            if (GUILayout.Button(new GUIContent("All", "Switches every kind on."), GUILayout.Width(48f))) SwitchAll(true);
            if (GUILayout.Button(new GUIContent("None", "Switches every kind off. Then tick the ones you want."), GUILayout.Width(48f))) SwitchAll(false);
        }
        EditorGUILayout.EndHorizontal();
    }

    private void SwitchAll(bool on)
    {
        foreach (Choice c in choices) c.on = on;
    }

    private string BuildAgain()
    {
        var log = new StringBuilder();
        TreeKindBuilder.RebuildAll(choices.ConvertAll(c => c.kind), log);
        return log.ToString().TrimEnd();
    }

    internal static Texture Preview(TreeKind kind)
    {
        GameObject source = TreeKindBuilder.AssetOf(kind);
        Texture preview = source != null ? AssetPreview.GetAssetPreview(source) : null;
        return preview != null ? preview : AssetPreview.GetMiniThumbnail(kind);
    }

    private void TakeDrop(Rect area)
    {
        Event e = Event.current;
        if ((e.type != EventType.DragUpdated && e.type != EventType.DragPerform) || !area.Contains(e.mousePosition)) return;
        bool any = false;
        foreach (Object o in DragAndDrop.objectReferences) any |= o is GameObject || o is TreeKind;
        if (!any) return;
        DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
        bool now = e.type == EventType.DragPerform;
        e.Use();
        if (!now) return;
        DragAndDrop.AcceptDrag();
        AddKinds(DragAndDrop.objectReferences);
        GUIUtility.ExitGUI(); // assets were made: this event's layout is gone
    }

    private void AddKinds(IReadOnlyList<Object> dropped)
    {
        var log = new StringBuilder();
        int before = choices.Count;
        TreeField to = null;
        try
        {
            for (int i = 0; i < dropped.Count; i++)
            {
                Object o = dropped[i];
                TreeKind kind = o as TreeKind;
                if (kind == null && o is GameObject prefab)
                {
                    EditorUtility.DisplayProgressBar("Tree Painter", prefab.name + ": building its levels of detail", i / (float)dropped.Count);
                    kind = TreeKindBuilder.FindOrMake(prefab, log);
                }
                if (kind == null) continue;
                to = to != null ? to : NeedField();
                TreeEditSession.Use(to.Data, kind);
                if (!choices.Exists(c => ReferenceEquals(c.kind, kind))) choices.Add(new Choice { kind = kind });
            }
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }
        AssetDatabase.SaveAssets();
        // New ones are at the end of the list: show them.
        if (choices.Count > before) kindScroll.y = choices.Count * GrassPainterWindow.Row - GrassPainterWindow.ListHeight(choices.Count, position.height);
        if (log.Length > 0) report = log.ToString().TrimEnd();
    }

    /// <summary>The kinds that are switched on, as the planter takes them.</summary>
    private List<TreeSeed> Seeds()
    {
        var seeds = new List<TreeSeed>();
        foreach (Choice c in choices)
            if (c.on && c.share > 0f && c.kind != null && field != null && field.Data != null)
                seeds.Add(new TreeSeed { Kind = TreeEditSession.Use(field.Data, c.kind), Weight = c.share, SizeMin = c.kind.sizeRange.x, SizeMax = c.kind.sizeRange.y });
        return seeds;
    }

    private bool AnyKind => choices.Exists(c => c.on && c.share > 0f && c.kind != null);

    // ================================================================== Paint

    private void DrawPaint()
    {
        bool can = !EditorApplication.isPlayingOrWillChangePlaymode, plants = settings.mode == TreePaintSettings.Mode.Paint || settings.mode == TreePaintSettings.Mode.Single;
        settings.mode = (TreePaintSettings.Mode)GUILayout.Toolbar((int)settings.mode, Modes);
        EditorGUILayout.Space(4f);
        if (settings.mode != TreePaintSettings.Mode.Single)
        {
            settings.radius = EditorGUILayout.Slider(new GUIContent("Brush Radius", "Metres. Keys: [ and ]."), settings.radius, 0.5f, 150f);
            settings.softness = EditorGUILayout.Slider(new GUIContent("Soft Edge", "0: as strong at the edge as in the middle."), settings.softness, 0f, 1f);
        }
        switch (settings.mode)
        {
            case TreePaintSettings.Mode.Paint:
                DrawSpacing();
                DrawStand();
                DrawGround();
                settings.oneSurface = EditorGUILayout.Toggle(new GUIContent("Only One Surface", "A stroke stays on the Terrain or collider it begins on: no trees on the roofs beside it."), settings.oneSurface);
                break;
            case TreePaintSettings.Mode.Single:
                EditorGUILayout.LabelField("Every click plants one tree right there, one of the chosen kinds.", EditorStyles.wordWrappedMiniLabel);
                DrawStand();
                break;
            case TreePaintSettings.Mode.Erase:
                DrawStrength("How many trees go. Less than 1 thins the wood out.");
                DrawOnly();
                break;
            case TreePaintSettings.Mode.Size:
                DrawSizes("Gives every tree under the brush a height and a width of its own between these.");
                if (!settings.randomSize) settings.size = EditorGUILayout.Slider(new GUIContent("Size", "1 = as modelled."), settings.size, 0.1f, 5f);
                DrawStrength("How far one pass goes towards this size.");
                DrawOnly();
                break;
            case TreePaintSettings.Mode.Colour:
                settings.colour = EditorGUILayout.ColorField(new GUIContent("Leaves", "The colour the leaves get; light and dark places stay. Wood keeps its colour."), settings.colour, true, false, false);
                settings.much = EditorGUILayout.Slider(new GUIContent("How Much", "0 takes the paint off again, 1 covers the leaves' own colour."), settings.much, 0f, 1f);
                DrawStrength("How far one pass goes towards this colour.");
                DrawOnly();
                break;
            case TreePaintSettings.Mode.Ground:
                EditorGUILayout.LabelField("Puts trees back on the ground after the Terrain was changed.", EditorStyles.wordWrappedMiniLabel);
                settings.sink = EditorGUILayout.Slider(new GUIContent("Into The Ground", "Metres its foot goes into the ground, for a tree of size 1: no gap on a slope."), settings.sink, 0f, 2f);
                settings.onlyChosen = false;
                using (new EditorGUI.DisabledScope(!can || field == null || field.Data == null))
                    if (GUILayout.Button("Put the Whole Field on the Ground"))
                        Do(() => TreeFiller.Settle(field, settings.sink).ToString("N0") + " trees moved.");
                break;
        }

        EditorGUILayout.Space(6f);
        using (new EditorGUI.DisabledScope(!can || (plants ? !AnyKind : field == null)))
        {
            bool on = GUILayout.Toggle(painting, painting ? "Painting in the Scene View (Esc stops)" : "Start Painting", "Button", GUILayout.Height(30f));
            if (on != painting) SetPainting(on);
        }
        if (!can) EditorGUILayout.HelpBox("Leave Play Mode to paint.", MessageType.Info);
        else if (plants && !AnyKind) EditorGUILayout.HelpBox("Drop the prefab of a tree above and switch it on.", MessageType.Info);
        else
            EditorGUILayout.LabelField("Hold the left button in the Scene view. Shift erases every kind, Ctrl (Cmd) only the chosen ones, [ and ] change the size. "
                + "The ground needs a collider; a Terrain has one.", EditorStyles.wordWrappedMiniLabel);
    }

    private void DrawOnly() => settings.onlyChosen = EditorGUILayout.Toggle(new GUIContent("Only Chosen Kinds", "Leaves the kinds that are switched off above."), settings.onlyChosen);

    private void DrawSpacing()
    {
        settings.spacing = EditorGUILayout.Slider(new GUIContent("Spacing", "Metres between trees, all chosen kinds together. Painting over the same ground again adds none."), settings.spacing, 0.5f, 40f);
        settings.patchiness = EditorGUILayout.Slider(new GUIContent("Clearings", "0: trees everywhere, 1: groves with clearings between them."), settings.patchiness, 0f, 1f);
        if (settings.patchiness > 0f)
            settings.patchSize = EditorGUILayout.Slider(new GUIContent("Grove Size", "Metres."), settings.patchSize, 5f, 200f);
    }

    /// <summary>Heights and widths by chance, each between a least and a most.</summary>
    private void DrawSizes(string tip)
    {
        settings.randomSize = EditorGUILayout.Toggle(new GUIContent("Random Height and Width", tip), settings.randomSize);
        if (!settings.randomSize) return;
        settings.tall = DrawRange("Height (min, max)", settings.tall);
        settings.wide = DrawRange("Width (min, max)", settings.wide);
    }

    private static Vector2 DrawRange(string label, Vector2 range)
    {
        const float least = 0.1f, most = 3f;
        static float Tidy(float v) => Mathf.Round(Mathf.Clamp(v, least, most) * 100f) / 100f;
        float low = range.x, high = range.y;
        EditorGUILayout.BeginHorizontal();
        EditorGUILayout.PrefixLabel(new GUIContent(label, "1 = as modelled, 0.5 = half, 2 = twice."));
        // The one that is changed takes the other along.
        low = Tidy(EditorGUILayout.DelayedFloatField(low, GUILayout.Width(44f)));
        high = Mathf.Max(low, Tidy(high));
        EditorGUILayout.MinMaxSlider(ref low, ref high, least, most);
        high = Tidy(EditorGUILayout.DelayedFloatField(high, GUILayout.Width(44f)));
        EditorGUILayout.EndHorizontal();
        return new Vector2(Mathf.Min(Tidy(low), high), high);
    }

    private void DrawStand()
    {
        DrawSizes("Every new tree gets a height and a width by chance, each between a least and a most. Off: each kind's own Size Range, height and width together.");
        settings.lean = EditorGUILayout.Slider(new GUIContent("Crooked", "Degrees a tree may stand off from upright."), settings.lean, 0f, 20f);
        settings.followSlope = EditorGUILayout.Slider(new GUIContent("Follow The Slope", "0: trees grow straight up, 1: at right angles to the ground."), settings.followSlope, 0f, 1f);
        settings.sink = EditorGUILayout.Slider(new GUIContent("Into The Ground", "Metres its foot goes into the ground, for a tree of size 1: no gap on a slope."), settings.sink, 0f, 2f);
    }

    private void DrawGround()
    {
        settings.maxSlope = EditorGUILayout.Slider(new GUIContent("Steepest Slope", "Degrees."), settings.maxSlope, 5f, 89f);
        settings.headroom = EditorGUILayout.Slider(new GUIContent("Free Height", "Metres above the ground that must be free of colliders: no trees in houses, on roads or under rocks. 0: do not look."), settings.headroom, 0f, 30f);
    }

    private void DrawStrength(string tip) => settings.strength = EditorGUILayout.Slider(new GUIContent("Strength", tip), settings.strength, 0.02f, 1f);

    private void SetPainting(bool on)
    {
        if (on == painting) return;
        if (on) NeedField();
        painting = on;
        brush.End();
        GroundAreaHandles.HideTransformTool(typeof(TreePainterWindow), on);
        SceneView.RepaintAll();
        Repaint();
    }

    private void OnScene(SceneView view)
    {
        if (!painting) return;
        if (field == null || field.Data == null || EditorApplication.isPlayingOrWillChangePlaymode)
        {
            SetPainting(false);
            return;
        }
        Event e = Event.current;
        if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape)
        {
            e.Use();
            SetPainting(false);
            return;
        }
        if (brush.OnScene(view, field, settings, Seeds())) Repaint();
        if (e.type == EventType.Used) Repaint(); // the count of trees
    }

    // ================================================================== Fill

    private void DrawFill()
    {
        if (terrain == null) terrain = field != null && field.GetComponentInParent<Terrain>() is Terrain own && own != null ? own : Terrain.activeTerrain;
        terrain = (Terrain)EditorGUILayout.ObjectField("Terrain", terrain, typeof(Terrain), true);
        TerrainData data = terrain != null ? terrain.terrainData : null;
        if (data == null)
        {
            EditorGUILayout.HelpBox("Choose a Terrain. On other ground use the brush: it can be made as large as 150 m.", MessageType.Info);
            return;
        }

        TerrainLayer[] painted = data.terrainLayers;
        while (layers.Count < painted.Length) layers.Add(false);
        bool any = false;
        if (painted.Length > 0)
        {
            EditorGUILayout.LabelField(new GUIContent("Where These Textures Are", "None switched on: everywhere. Where a texture fades out, so does the wood."), EditorStyles.boldLabel);
            for (int i = 0; i < painted.Length; i++)
            {
                layers[i] = EditorGUILayout.ToggleLeft(painted[i] != null ? painted[i].name : "(no layer)", layers[i]);
                any |= layers[i];
            }
        }
        EditorGUILayout.Space(4f);
        DrawSpacing();
        DrawStand();
        DrawGround();
        byHeight = EditorGUILayout.Toggle(new GUIContent("Between Heights", "World heights, metres."), byHeight);
        if (byHeight) heights = EditorGUILayout.Vector2Field(" ", heights);

        long most = (long)((double)data.size.x * data.size.z / (settings.spacing * settings.spacing));
        EditorGUILayout.LabelField("At most about " + most.ToString("N0") + " trees if all of it were covered.", EditorStyles.wordWrappedMiniLabel);
        if (most > 100000) EditorGUILayout.HelpBox("That is a lot of trees, each with colliders. A wider spacing looks as dense from below.", MessageType.Warning);
        using (new EditorGUI.DisabledScope(!AnyKind || EditorApplication.isPlayingOrWillChangePlaymode))
        {
            if (GUILayout.Button("Fill the Terrain", GUILayout.Height(26f)))
                Do(() =>
                {
                    TreeField to = NeedField();
                    var area = new GrassFiller.Area { Terrain = terrain, Layers = any ? layers.ToArray() : null };
                    if (byHeight)
                    {
                        area.Lowest = Mathf.Min(heights.x, heights.y);
                        area.Highest = Mathf.Max(heights.x, heights.y);
                    }
                    int count = TreeFiller.Fill(to, area, settings, Seeds(), out bool stopped);
                    return count.ToString("N0") + " trees planted." + (stopped ? " Stopped before the end." : "");
                });
        }
        using (new EditorGUI.DisabledScope(!AnyKind || field == null || field.Data == null || EditorApplication.isPlayingOrWillChangePlaymode))
        {
            if (GUILayout.Button("Take the Chosen Kinds out of the Field"))
                Do(() =>
                {
                    var kinds = new HashSet<int>();
                    foreach (TreeSeed seed in Seeds()) kinds.Add(seed.Kind);
                    return TreeFiller.Clear(field, kinds).ToString("N0") + " trees taken out. Undo brings them back.";
                });
        }
    }

    private void Do(Func<string> work)
    {
        try
        {
            report = work();
        }
        catch (Exception e)
        {
            report = "Failed: " + e.Message;
            Debug.LogException(e);
        }
        SceneView.RepaintAll();
        GUIUtility.ExitGUI(); // the work showed a progress bar: this event's layout is gone
    }

    // ================================================================== Convert

    private void DrawConvert()
    {
        EditorGUILayout.LabelField("Turns the trees this scene has already into painted ones: every tree in the same place, as large and turned the same way, with its "
            + "colliders and materials that look like the old ones. The prefabs stay as they are, and Undo brings the old trees back.", EditorStyles.wordWrappedMiniLabel);
        using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
        {
            if (GUILayout.Button("Look for Trees in the Open Scenes", GUILayout.Height(24f))) Do(() => Look(false));
            using (new EditorGUI.DisabledScope(Selection.gameObjects.Length == 0))
                if (GUILayout.Button(new GUIContent("Take the Selected Objects", "For trees whose names do not say that they are trees."))) Do(() => Look(true));
        }
        if (found == null || found.Count == 0) return;

        bool any = false, objects = false;
        foreach (FoundTrees trees in found)
        {
            if (trees.Tree == null) continue;
            EditorGUILayout.BeginHorizontal();
            trees.Use = EditorGUILayout.Toggle(trees.Use, GUILayout.Width(16f));
            string where = trees.Objects != null ? "placed objects" : trees.Terrain != null ? "trees of " + trees.Terrain.name : "gone";
            if (GUILayout.Button(new GUIContent(trees.Name + ": " + trees.Count.ToString("N0") + " (" + where + ")"), EditorStyles.label)) EditorGUIUtility.PingObject(trees.Tree);
            EditorGUILayout.EndHorizontal();
            if (trees.Note.Length > 0) EditorGUILayout.LabelField(trees.Note, EditorStyles.wordWrappedMiniLabel);
            any |= trees.Use;
            objects |= trees.Use && trees.Objects != null;
        }
        if (staying.Length > 0) EditorGUILayout.HelpBox(staying, MessageType.Info);
        if (objects)
            originals = (GrassOriginals)EditorGUILayout.EnumPopup(new GUIContent("Placed Objects Then", "Switched off they stay in the scene file; deleted they are gone (Undo brings them back)."), originals);

        using (new EditorGUI.DisabledScope(!any || EditorApplication.isPlayingOrWillChangePlaymode))
        {
            if (GUILayout.Button("Convert", GUILayout.Height(28f)) && MayConvert())
                Do(() =>
                {
                    string done = TreeConverter.Convert(found, field != null && field.GetComponentInParent<Terrain>() == null ? field : null, originals);
                    found = null;
                    if (field == null) SetField(FindField());
                    return done;
                });
        }
    }

    private string Look(bool selected)
    {
        EditorUtility.DisplayProgressBar("Tree Painter", "Looking for trees...", 0.5f);
        try
        {
            found = selected ? TreeConverter.FindSelected(Selection.gameObjects, out staying) : TreeConverter.Find(out staying);
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }
        if (found.Count > 0) return "";
        return (selected ? "Nothing selected can be converted." : "No trees found: none on a Terrain, and no object with the name of a tree. Select them and press \"Take the Selected Objects\".")
            + (staying.Length > 0 ? " " + staying : "");
    }

    private bool MayConvert() => !found.Exists(t => t.Use && t.Terrain != null) || EditorUtility.DisplayDialog("Convert Trees",
        "The converted trees are taken off the Terrain (a change to its Terrain Data asset). Undo brings them back.", "Convert", "Cancel");

    // ================================================================== Wind

    private void DrawWind()
    {
        chosen.Clear();
        foreach (Choice c in choices)
            if (c.on && c.kind != null) chosen.Add(c.kind);
        if (chosen.Count == 0)
        {
            EditorGUILayout.HelpBox("Switch on the kinds above whose movement you want to set.", MessageType.Info);
            return;
        }
        bool same = wind != null && windOf.Count == chosen.Count;
        for (int i = 0; same && i < chosen.Count; i++) same = ReferenceEquals(windOf[i], chosen[i]);
        if (!same)
        {
            wind?.Dispose();
            windOf.Clear();
            windOf.AddRange(chosen);
            wind = new SerializedObject(windOf.ToArray());
        }
        wind.UpdateIfRequiredOrScript();
        EditorGUILayout.LabelField(chosen.Count == 1 ? "How " + chosen[0].name + " moves, the painted ones too." : "How the " + chosen.Count + " kinds switched on above move, the painted trees too.",
            EditorStyles.wordWrappedMiniLabel);
        SerializedProperty movement = wind.FindProperty(nameof(TreeKind.movement));
        EditorGUILayout.PropertyField(movement, new GUIContent("Movement", "How the leaves move in the wind, or None: the tree stands still."));
        bool several = movement.hasMultipleDifferentValues;
        var now = (TreeMovement)movement.intValue;
        EditorGUILayout.LabelField(several ? "They move in different ways now. Choosing one sets it for all of them." : About(now), EditorStyles.wordWrappedMiniLabel);
        using (new EditorGUI.DisabledScope(!several && now == TreeMovement.None))
            EditorGUILayout.PropertyField(wind.FindProperty(nameof(TreeKind.windFactor)), new GUIContent("How Much", "1 = as each kind is set, 0 = not at all, 3 = three times as far."));
        using (new EditorGUI.DisabledScope(!several && now >= TreeMovement.BranchesOnly))
            EditorGUILayout.PropertyField(wind.FindProperty(nameof(TreeKind.flutterSpeed)), new GUIContent("Leaf Speed", "How quickly the leaves move. 5 = the start value."));
        if (wind.ApplyModifiedProperties()) SceneView.RepaintAll();
        EditorGUILayout.Space(4f);
        EditorGUILayout.LabelField("How hard the wind blows, and which way, is set on the Tree Field, for the whole scene. Click a kind in the list for its trunk, branches and leaves one by one.",
            EditorStyles.wordWrappedMiniLabel);
        if (field != null && GUILayout.Button("Show the Tree Field")) Selection.activeObject = field.gameObject;
    }

    private static string About(TreeMovement movement)
    {
        switch (movement)
        {
            case TreeMovement.Flutter: return "Every leaf shakes by itself.";
            case TreeMovement.Shimmer: return "A quick, fine tremble that comes and goes, like an aspen's.";
            case TreeMovement.Waves: return "The gusts run through the crown as waves. Its pace is that of the gusts (Gust Speed on the Tree Field).";
            case TreeMovement.Hanging: return "Leaves swing slowly to and fro, like a willow's.";
            case TreeMovement.Swirl: return "Leaves go round in small circles.";
            case TreeMovement.BranchesOnly: return "Trunk and branches move, the leaves only with them.";
            default: return "Stands still in any wind. (Somebody who runs into it still shakes it: Shakes, in its settings.)";
        }
    }

    // ================================================================== Numbers

    private void OnInspectorUpdate()
    {
        if (tab != 4 || waiting && EditorApplication.timeSinceStartup - asked < 3.0 || EditorApplication.timeSinceStartup - asked < 0.4) return;
        Camera cam = Looking();
        asked = EditorApplication.timeSinceStartup;
        waiting = TreeRenderer.Measure(cam, n =>
        {
            numbers = n;
            measured = true;
            waiting = false;
            Repaint();
        });
        if (!waiting) Repaint();
    }

    private Camera Looking() => gameCamera ? Camera.main : SceneView.lastActiveSceneView != null ? SceneView.lastActiveSceneView.camera : null;

    private void DrawNumbers()
    {
        int which = GUILayout.Toolbar(gameCamera ? 1 : 0, new[] { "Scene View", "Main Camera" });
        if (which == 1 != gameCamera)
        {
            gameCamera = which == 1;
            measured = false;
        }
        if (TreeRenderer.OnGraphicsCard == false)
            EditorGUILayout.HelpBox("This device has no compute shaders: trees behind houses and hills are drawn too. There are no numbers for that.", MessageType.Info);
        if (!measured)
        {
            EditorGUILayout.LabelField(gameCamera ? "Show the Game view to see its numbers." : "Move the Scene view to see its numbers.", EditorStyles.wordWrappedMiniLabel);
            return;
        }
        Line("Trees painted", numbers.Painted, "In all fields this camera draws.");
        Line("In the picture", numbers.InView, "Not outside the view and not beyond their distance.");
        Line("Trees drawn", numbers.Drawn, "What is left without the ones behind something. One that fades from one level of detail to the next counts twice.");
        Line("Triangles drawn", numbers.Triangles, "With the levels of detail.");
        Line("Draw calls", numbers.DrawCalls, "One per kind, level of detail and material, however many trees there are.");
        Line("Trees that cast shadows", numbers.Shadows, "Every shadow cascade that sees one draws it again.");
        Line("Triangles for shadows", numbers.ShadowTriangles, "In one shadow cascade.");
        EditorGUILayout.Space(4f);
        Line("Triangles without all this", numbers.OriginalTriangles, "Every tree in the picture with its original model.");
        if (numbers.Triangles > 0) EditorGUILayout.LabelField(" ", (numbers.OriginalTriangles / (float)numbers.Triangles).ToString("0.#") + " times as many", EditorStyles.boldLabel);
        if (!gameCamera && !EditorApplication.isPlaying)
            EditorGUILayout.LabelField("Trees behind houses and hills are only left out in Play Mode and in the game's own cameras. Leaves only fall in Play Mode.", EditorStyles.wordWrappedMiniLabel);
    }

    private static void Line(string label, long value, string tip) => EditorGUILayout.LabelField(new GUIContent(label, tip), new GUIContent(value.ToString("N0")));
}
#endif
