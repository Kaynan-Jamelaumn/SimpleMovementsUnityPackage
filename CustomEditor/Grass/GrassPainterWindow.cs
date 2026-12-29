#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

/// <summary>
/// Tools ▸ SimpleMovements ▸ Scene ▸ Grass Painter.
/// <para>On top: the <see cref="GrassField"/> that is worked on and its kinds of grass. Drop the prefabs of tufts there: each
/// becomes a <see cref="GrassType"/> with its levels of detail and a material that looks like the prefab's own.</para>
/// - Paint: a brush in the Scene view that plants, erases, sizes and colours tufts, or puts them back on the ground.
/// - Fill: a whole Terrain at once, by its texture layers, heights and slopes.
/// - Convert: finds the grass the scene already has (Terrain details, Terrain trees, placed prefabs) and turns it into
///   painted fields, every tuft in the same place.
/// - Numbers: what a camera draws of all that, and what it would be without the culling and the levels of detail.
/// </summary>
public sealed class GrassPainterWindow : EditorWindow
{
    /// <summary>A kind of grass in the list, and how much of it is painted.</summary>
    [Serializable]
    private sealed class Choice
    {
        public GrassType type;
        public bool on = true;
        public float share = 1f;
    }

    private const string Prefs = "SimpleMovements.GrassPainter";
    private static readonly string[] Tabs = { "Paint", "Fill", "Convert", "Numbers" };
    private static readonly string[] Modes = { "Paint", "Erase", "Size", "Colour", "Ground" };

    [SerializeField] private GrassField field;
    [SerializeField] private List<Choice> choices = new List<Choice>();
    [SerializeField] private GrassPaintSettings settings = new GrassPaintSettings();
    [SerializeField] private int tab;
    [SerializeField] private string report = "";
    // Fill
    [SerializeField] private Terrain terrain;
    [SerializeField] private List<bool> layers = new List<bool>();
    [SerializeField] private bool byHeight;
    [SerializeField] private Vector2 heights = new Vector2(0f, 100f);

    private readonly GrassSceneBrush brush = new GrassSceneBrush();
    private bool painting;
    private Vector2 scroll, kindScroll, reportScroll;
    private List<GrassSource> sources;
    private GrassOriginals originals;
    // Numbers
    private bool gameCamera;
    private GrassRenderer.Numbers numbers;
    private bool measured, waiting;
    private double asked;

    [MenuItem(SMMenu.Root + "Scene/Grass Painter...", false, SMMenu.Scene + 32)]
    public static void Open() => Open(null);

    /// <summary>Opens the window for a field (null: the one it finds in the scene).</summary>
    public static void Open(GrassField on)
    {
        var window = GetWindow<GrassPainterWindow>();
        window.titleContent = new GUIContent("Grass Painter");
        window.minSize = new Vector2(360f, 520f);
        if (on != null) window.SetField(on);
        window.Show();
    }

    private void OnEnable()
    {
        string kept = EditorPrefs.GetString(Prefs, "");
        if (kept.Length > 0) JsonUtility.FromJsonOverwrite(kept, settings);
        SceneView.duringSceneGui += OnScene;
        Undo.undoRedoPerformed += Repaint; // the count of tufts
        if (field == null) SetField(FindField());
    }

    private void OnDisable()
    {
        SetPainting(false);
        SceneView.duringSceneGui -= OnScene;
        Undo.undoRedoPerformed -= Repaint;
        EditorPrefs.SetString(Prefs, JsonUtility.ToJson(settings));
    }

    private void OnHierarchyChange()
    {
        if (field == null) SetField(FindField());
        Repaint();
    }

    private static GrassField FindField()
    {
        if (Selection.activeGameObject != null && Selection.activeGameObject.GetComponentInParent<GrassField>() is GrassField chosen && chosen != null) return chosen;
        foreach (GrassField f in UnityVersionCompat.FindObjectsByType<GrassField>(FindObjectsInactive.Exclude)) return f;
        return null;
    }

    private void SetField(GrassField to)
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
        else DrawNumbers();
        EditorGUILayout.EndScrollView();
        if (tab != 0) SetPainting(false);

        if (string.IsNullOrEmpty(report)) return;
        EditorGUILayout.Space(4f);
        EditorGUILayout.LabelField("Last result", EditorStyles.boldLabel);
        reportScroll = EditorGUILayout.BeginScrollView(reportScroll, GUILayout.Height(ResultHeight(position.height)));
        EditorGUILayout.SelectableLabel(report, EditorStyles.wordWrappedLabel, GUILayout.ExpandHeight(true));
        EditorGUILayout.EndScrollView();
        if (GUILayout.Button("Clear Result", GUILayout.Width(110f))) report = "";
    }

    private void DrawField()
    {
        if (!(GraphicsSettings.currentRenderPipeline != null && GraphicsSettings.currentRenderPipeline.GetType().Name.StartsWith("Universal", StringComparison.Ordinal)))
            EditorGUILayout.HelpBox("The package's grass is drawn by the Universal Render Pipeline (URP). This project does not use it now.", MessageType.Warning);

        EditorGUILayout.BeginHorizontal();
        var chosen = (GrassField)EditorGUILayout.ObjectField(new GUIContent("Grass Field", "What is painted. A scene can have several."), field, typeof(GrassField), true);
        if (!ReferenceEquals(chosen, field)) SetField(chosen);
        if (GUILayout.Button(new GUIContent("New", "An empty field: on the scene's Terrain when it has one."), GUILayout.Width(44f))) SetField(MakeField());
        EditorGUILayout.EndHorizontal();

        if (field != null && field.Data != null)
        {
            int count = field.Data.Count;
            EditorGUILayout.LabelField(" ", count.ToString("N0") + " tufts, " + Size(count), EditorStyles.miniLabel);
        }
        if (field != null && !field.isActiveAndEnabled) EditorGUILayout.HelpBox("This field is switched off: nothing of it is drawn.", MessageType.Info);
        DrawKinds();
    }

    private static string Size(long tufts) => (tufts * 16f / (1024f * 1024f)).ToString("0.0") + " MB";

    private GrassField MakeField()
    {
        Terrain on = terrain != null ? terrain : Terrain.activeTerrain;
        return GrassEditSession.CreateField(on != null ? on.gameObject.scene : SceneManager.GetActiveScene(), GrassEditSession.FieldOf(on) == null ? on : null);
    }

    /// <summary>The field, made when there is none yet; its data too.</summary>
    private GrassField NeedField()
    {
        if (field == null) SetField(MakeField());
        if (field.Data == null)
        {
            Undo.RecordObject(field, "New Grass Data");
            field.Data = GrassEditSession.CreateData(field.gameObject.scene.name);
            EditorUtility.SetDirty(field);
        }
        return field;
    }

    // ------------------------------------------------------------------ room for everything (the Tree Painter's window too)

    /// <summary>The height of one kind in the list.</summary>
    internal const float Row = 28f;

    /// <summary>The height of the list of kinds. It scrolls when it is longer than a third of the window: the tabs and brushes
    /// below it must stay in view, however many kinds there are.</summary>
    internal static float ListHeight(int kinds, float window) => Mathf.Min(kinds * Row, Mathf.Max(3.5f * Row, Mathf.Round(window / 3f)));

    /// <summary>The height of the last result, which scrolls too.</summary>
    internal static float ResultHeight(float window) => Mathf.Clamp(Mathf.Round(window * 0.15f), 60f, 180f);

    // ------------------------------------------------------------------ kinds of grass

    private void DrawKinds()
    {
        // The list follows the field: kinds it does not know yet (chosen before there was a field) stay too.
        if (field != null && field.Data != null)
            foreach (GrassType type in field.Data.Types)
                if (type != null && !choices.Exists(c => ReferenceEquals(c.type, type))) choices.Add(new Choice { type = type });
        choices.RemoveAll(c => c.type == null);

        if (choices.Count > 0)
        {
            kindScroll = EditorGUILayout.BeginScrollView(kindScroll, GUILayout.Height(ListHeight(choices.Count, position.height)));
            for (int i = 0; i < choices.Count; i++)
            {
                Choice c = choices[i];
                EditorGUILayout.BeginHorizontal();
                c.on = EditorGUILayout.Toggle(c.on, GUILayout.Width(16f));
                Rect icon = GUILayoutUtility.GetRect(Row, Row, GUILayout.Width(Row));
                Texture preview = Preview(c.type);
                if (preview != null) GUI.DrawTexture(icon, preview, ScaleMode.ScaleToFit);
                if (GUILayout.Button(new GUIContent(c.type.name, "Show its settings: material, distances, sizes."), EditorStyles.label, GUILayout.MinWidth(80f))) Selection.activeObject = c.type;
                using (new EditorGUI.DisabledScope(!c.on))
                    c.share = EditorGUILayout.Slider(c.share, 0f, 1f, GUILayout.MinWidth(110f));
                EditorGUILayout.EndHorizontal();
            }
            EditorGUILayout.EndScrollView();
        }

        Rect drop = GUILayoutUtility.GetRect(0f, 30f, GUILayout.ExpandWidth(true));
        GUI.Box(drop, choices.Count == 0 ? "Drop the prefabs of your tufts here" : "Drop more prefabs of tufts here", EditorStyles.helpBox);
        TakeDrop(drop);
    }

    internal static Texture Preview(GrassType type)
    {
        GameObject source = GrassTypeBuilder.SourceOf(type);
        Texture preview = source != null ? AssetPreview.GetAssetPreview(source) : null;
        return preview != null ? preview : AssetPreview.GetMiniThumbnail(type);
    }

    private void TakeDrop(Rect area)
    {
        Event e = Event.current;
        if ((e.type != EventType.DragUpdated && e.type != EventType.DragPerform) || !area.Contains(e.mousePosition)) return;
        bool any = false;
        foreach (Object o in DragAndDrop.objectReferences) any |= o is GameObject || o is GrassType;
        if (!any) return;
        DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
        bool now = e.type == EventType.DragPerform;
        e.Use();
        if (!now) return;
        DragAndDrop.AcceptDrag();
        AddKinds(DragAndDrop.objectReferences);
        GUIUtility.ExitGUI(); // assets were made: this event's layout is gone
    }

    private void AddKinds(IEnumerable<Object> dropped)
    {
        var log = new StringBuilder();
        int before = choices.Count;
        GrassField to = null;
        foreach (Object o in dropped)
        {
            GrassType type = o as GrassType;
            if (type == null && o is GameObject prefab) type = GrassTypeBuilder.FindOrMake(prefab, 1f, log);
            if (type == null) continue;
            to = to != null ? to : NeedField();
            GrassEditSession.Use(to.Data, type);
            if (!choices.Exists(c => ReferenceEquals(c.type, type))) choices.Add(new Choice { type = type });
        }
        AssetDatabase.SaveAssets();
        // New ones are at the end of the list: show them.
        if (choices.Count > before) kindScroll.y = choices.Count * Row - ListHeight(choices.Count, position.height);
        if (log.Length > 0) report = log.ToString().TrimEnd();
    }

    /// <summary>The kinds that are switched on, as the planter takes them.</summary>
    private List<GrassSeed> Seeds()
    {
        var seeds = new List<GrassSeed>();
        foreach (Choice c in choices)
            if (c.on && c.share > 0f && c.type != null && field != null && field.Data != null)
                seeds.Add(new GrassSeed
                {
                    Type = GrassEditSession.Use(field.Data, c.type), Weight = c.share, HeightMin = c.type.heightRange.x, HeightMax = c.type.heightRange.y,
                    WidthMin = c.type.widthRange.x, WidthMax = c.type.widthRange.y
                });
        return seeds;
    }

    private bool AnyKind => choices.Exists(c => c.on && c.share > 0f && c.type != null);

    // ================================================================== Paint

    private void DrawPaint()
    {
        bool can = !EditorApplication.isPlayingOrWillChangePlaymode;
        settings.mode = (GrassPaintSettings.Mode)GUILayout.Toolbar((int)settings.mode, Modes);
        EditorGUILayout.Space(4f);
        settings.radius = EditorGUILayout.Slider(new GUIContent("Brush Radius", "Metres. Keys: [ and ]."), settings.radius, 0.2f, 60f);
        settings.softness = EditorGUILayout.Slider(new GUIContent("Soft Edge", "0: as strong at the edge as in the middle."), settings.softness, 0f, 1f);
        switch (settings.mode)
        {
            case GrassPaintSettings.Mode.Paint:
                DrawDensity();
                DrawGround();
                settings.oneSurface = EditorGUILayout.Toggle(new GUIContent("Only One Surface", "A stroke stays on the Terrain or collider it begins on: no grass on the roofs beside it."), settings.oneSurface);
                break;
            case GrassPaintSettings.Mode.Erase:
                DrawStrength("How many tufts go. Less than 1 thins the grass out.");
                settings.onlyChosen = EditorGUILayout.Toggle(new GUIContent("Only Chosen Kinds", "Leaves the kinds that are switched off above."), settings.onlyChosen);
                break;
            case GrassPaintSettings.Mode.Size:
                settings.height = EditorGUILayout.Slider(new GUIContent("Height", "1 = as modelled."), settings.height, 0.1f, 3.5f);
                settings.width = EditorGUILayout.Slider(new GUIContent("Width", "1 = as modelled."), settings.width, 0.1f, 3.5f);
                DrawStrength("How far one pass goes towards these sizes.");
                settings.onlyChosen = EditorGUILayout.Toggle(new GUIContent("Only Chosen Kinds", "Leaves the kinds that are switched off above."), settings.onlyChosen);
                break;
            case GrassPaintSettings.Mode.Colour:
                settings.colour = EditorGUILayout.ColorField(new GUIContent("Tint", "Multiplies the colours of the material. White: as they are."), settings.colour, true, false, false);
                settings.brightness = EditorGUILayout.Slider(new GUIContent("Brightness", "1 = as it is."), settings.brightness, 0.2f, 1.9f);
                DrawStrength("How far one pass goes towards this colour.");
                settings.onlyChosen = EditorGUILayout.Toggle(new GUIContent("Only Chosen Kinds", "Leaves the kinds that are switched off above."), settings.onlyChosen);
                break;
            case GrassPaintSettings.Mode.Ground:
                EditorGUILayout.LabelField("Puts tufts back on the ground after the Terrain was changed.", EditorStyles.wordWrappedMiniLabel);
                settings.onlyChosen = false;
                using (new EditorGUI.DisabledScope(!can || field == null || field.Data == null))
                    if (GUILayout.Button("Put the Whole Field on the Ground"))
                        Do(() => GrassFiller.Settle(field, out bool _).ToString("N0") + " tufts moved.");
                break;
        }

        EditorGUILayout.Space(6f);
        using (new EditorGUI.DisabledScope(!can || (settings.mode == GrassPaintSettings.Mode.Paint ? !AnyKind : field == null)))
        {
            bool on = GUILayout.Toggle(painting, painting ? "Painting in the Scene View (Esc stops)" : "Start Painting", "Button", GUILayout.Height(30f));
            if (on != painting) SetPainting(on);
        }
        if (!can) EditorGUILayout.HelpBox("Leave Play Mode to paint.", MessageType.Info);
        else if (settings.mode == GrassPaintSettings.Mode.Paint && !AnyKind) EditorGUILayout.HelpBox("Drop the prefab of a tuft above and switch it on.", MessageType.Info);
        else
            EditorGUILayout.LabelField("Hold the left button in the Scene view. Shift erases every kind, Ctrl (Cmd) only the chosen ones, [ and ] change the size. "
                + "The ground needs a collider; a Terrain has one.", EditorStyles.wordWrappedMiniLabel);
    }

    private void DrawDensity()
    {
        settings.density = EditorGUILayout.Slider(new GUIContent("Density", "Tufts per square metre, all chosen kinds together. Painting over the same ground again adds none."), settings.density, 0.1f, 40f);
        settings.patchiness = EditorGUILayout.Slider(new GUIContent("Patches", "Leaves softer, barer patches in between. 0: even."), settings.patchiness, 0f, 1f);
        if (settings.patchiness > 0f)
            settings.patchSize = EditorGUILayout.Slider(new GUIContent("Patch Size", "Metres."), settings.patchSize, 1f, 40f);
    }

    private void DrawGround()
    {
        settings.maxSlope = EditorGUILayout.Slider(new GUIContent("Steepest Slope", "Degrees."), settings.maxSlope, 5f, 89f);
        settings.headroom = EditorGUILayout.Slider(new GUIContent("Free Height", "Metres above the ground that must be free of colliders: no grass in houses, on roads or under rocks. 0: do not look."), settings.headroom, 0f, 20f);
    }

    private void DrawStrength(string tip) => settings.strength = EditorGUILayout.Slider(new GUIContent("Strength", tip), settings.strength, 0.02f, 1f);

    private void SetPainting(bool on)
    {
        if (on == painting) return;
        if (on) NeedField();
        painting = on;
        brush.End();
        GroundAreaHandles.HideTransformTool(typeof(GrassPainterWindow), on);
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
        if (e.type == EventType.Used) Repaint(); // the count of tufts
    }

    // ================================================================== Fill

    private void DrawFill()
    {
        if (terrain == null) terrain = field != null && field.GetComponentInParent<Terrain>() is Terrain own && own != null ? own : Terrain.activeTerrain;
        terrain = (Terrain)EditorGUILayout.ObjectField("Terrain", terrain, typeof(Terrain), true);
        TerrainData data = terrain != null ? terrain.terrainData : null;
        if (data == null)
        {
            EditorGUILayout.HelpBox("Choose a Terrain. On other ground use the brush: it can be made as large as 60 m.", MessageType.Info);
            return;
        }

        TerrainLayer[] painted = data.terrainLayers;
        while (layers.Count < painted.Length) layers.Add(false);
        bool any = false;
        if (painted.Length > 0)
        {
            EditorGUILayout.LabelField(new GUIContent("Where These Textures Are", "None switched on: everywhere. Where a texture fades out, so does the grass."), EditorStyles.boldLabel);
            for (int i = 0; i < painted.Length; i++)
            {
                layers[i] = EditorGUILayout.ToggleLeft(painted[i] != null ? painted[i].name : "(no layer)", layers[i]);
                any |= layers[i];
            }
        }
        EditorGUILayout.Space(4f);
        DrawDensity();
        DrawGround();
        byHeight = EditorGUILayout.Toggle(new GUIContent("Between Heights", "World heights, metres."), byHeight);
        if (byHeight) heights = EditorGUILayout.Vector2Field(" ", heights);

        long most = (long)((double)data.size.x * data.size.z * settings.density);
        EditorGUILayout.LabelField("At most " + most.ToString("N0") + " tufts (" + Size(most) + ") if all of it were covered.", EditorStyles.wordWrappedMiniLabel);
        using (new EditorGUI.DisabledScope(!AnyKind || EditorApplication.isPlayingOrWillChangePlaymode))
        {
            if (GUILayout.Button("Fill the Terrain", GUILayout.Height(26f)))
                Do(() =>
                {
                    GrassField to = NeedField();
                    var area = new GrassFiller.Area { Terrain = terrain, Layers = any ? layers.ToArray() : null };
                    if (byHeight)
                    {
                        area.Lowest = Mathf.Min(heights.x, heights.y);
                        area.Highest = Mathf.Max(heights.x, heights.y);
                    }
                    int count = GrassFiller.Fill(to, area, settings, Seeds(), out bool stopped);
                    return count.ToString("N0") + " tufts planted." + (stopped ? " Stopped before the end." : "");
                });
        }
        using (new EditorGUI.DisabledScope(!AnyKind || field == null || field.Data == null || EditorApplication.isPlayingOrWillChangePlaymode))
        {
            if (GUILayout.Button("Take the Chosen Kinds out of the Field"))
                Do(() =>
                {
                    var kinds = new HashSet<int>();
                    foreach (GrassSeed seed in Seeds()) kinds.Add(seed.Type);
                    return GrassFiller.Clear(field, kinds, out bool _).ToString("N0") + " tufts taken out. Undo brings them back.";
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
        EditorGUILayout.LabelField("Turns the grass this scene has already into painted grass: every tuft in the same place and of the same size, with a material "
            + "that looks like the old one. The prefabs stay as they are, and Undo brings the old grass back.", EditorStyles.wordWrappedMiniLabel);
        using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
        {
            if (GUILayout.Button("Look for Grass in the Open Scenes", GUILayout.Height(24f)))
                Do(() =>
                {
                    EditorUtility.DisplayProgressBar("Grass Painter", "Looking for grass...", 0.5f);
                    try
                    {
                        sources = GrassConverter.Find();
                    }
                    finally
                    {
                        EditorUtility.ClearProgressBar();
                    }
                    return sources.Count > 0 ? "" : "No grass found: no mesh details or tufts as trees on a Terrain, and no tufts placed as objects.";
                });
        }
        if (sources == null || sources.Count == 0)
        {
            DrawHidden();
            return;
        }

        bool any = false, objects = false;
        foreach (GrassSource s in sources)
        {
            if (s.Tuft == null) continue;
            EditorGUILayout.BeginHorizontal();
            s.Use = EditorGUILayout.Toggle(s.Use, GUILayout.Width(16f));
            string where = s.Is == GrassSource.Form.Objects ? "placed objects" : s.Terrain != null ? (s.Is == GrassSource.Form.Trees ? "trees of " : "details of ") + s.Terrain.name : "gone";
            if (GUILayout.Button(new GUIContent(s.Tuft.name + ": " + s.Count.ToString("N0") + " (" + where + ")"), EditorStyles.label)) EditorGUIUtility.PingObject(s.Tuft);
            EditorGUILayout.EndHorizontal();
            string note = !s.IsTuft ? "No tuft of blades: it would be drawn as modelled at every distance. " + s.Note : s.Note;
            if (note.Length > 0) EditorGUILayout.LabelField(note, EditorStyles.wordWrappedMiniLabel);
            any |= s.Use;
            objects |= s.Use && s.Is == GrassSource.Form.Objects;
        }
        if (objects)
            originals = (GrassOriginals)EditorGUILayout.EnumPopup(new GUIContent("Placed Objects Then", "Switched off they stay in the scene file; deleted they are gone (Undo brings them back)."), originals);

        using (new EditorGUI.DisabledScope(!any || EditorApplication.isPlayingOrWillChangePlaymode))
        {
            if (GUILayout.Button("Convert", GUILayout.Height(28f)) && MayConvert())
                Do(() =>
                {
                    string done = GrassConverter.Convert(sources, field != null && field.GetComponentInParent<Terrain>() == null ? field : null, originals);
                    sources = null;
                    if (field == null) SetField(FindField());
                    return done;
                });
        }
        DrawHidden();
    }

    private bool MayConvert() => !GrassConverter.ChangesTerrains(sources) || EditorUtility.DisplayDialog("Convert Grass",
        "A Terrain keeps other details or trees, so its grass cannot simply be hidden: the converted kinds are taken off the Terrain (a change to its Terrain Data asset). Undo brings them back.",
        "Convert", "Cancel");

    /// <summary>Terrains whose own details are hidden: a way back.</summary>
    private void DrawHidden()
    {
        foreach (Terrain t in Terrain.activeTerrains)
        {
            if (t == null || t.terrainData == null || t.detailObjectDensity > 0f || t.terrainData.detailPrototypes.Length == 0) continue;
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField(t.name + ": its own details are hidden.", EditorStyles.wordWrappedMiniLabel);
            if (GUILayout.Button("Show", GUILayout.Width(50f)))
            {
                Undo.RecordObject(t, "Show Terrain Details");
                t.detailObjectDensity = 1f;
                EditorUtility.SetDirty(t);
                EditorSceneManager.MarkSceneDirty(t.gameObject.scene);
            }
            EditorGUILayout.EndHorizontal();
        }
    }

    // ================================================================== Numbers

    private void OnInspectorUpdate()
    {
        if (tab != 3 || waiting && EditorApplication.timeSinceStartup - asked < 3.0 || EditorApplication.timeSinceStartup - asked < 0.4) return;
        Camera cam = Looking();
        asked = EditorApplication.timeSinceStartup;
        waiting = GrassRenderer.Measure(cam, n =>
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
        if (GrassRenderer.OnGraphicsCard == false)
            EditorGUILayout.HelpBox("This device has no compute shaders: whole cells of 8 x 8 m are drawn, without looking at single tufts. There are no numbers for that.", MessageType.Info);
        if (!measured)
        {
            EditorGUILayout.LabelField(gameCamera ? "Show the Game view to see its numbers." : "Move the Scene view to see its numbers.", EditorStyles.wordWrappedMiniLabel);
            return;
        }
        Line("Tufts painted", numbers.Painted, "In all fields this camera draws.");
        Line("In cells in view", numbers.LookedAt, "The graphics card looks at these one by one.");
        Line("Tufts drawn", numbers.Drawn, "What is left without the ones outside the picture, behind something, or thinned out far away.");
        Line("Triangles drawn", numbers.Triangles, "With the levels of detail.");
        Line("Tufts that cast shadows", numbers.Shadows, "Every shadow cascade that sees one draws it again.");
        EditorGUILayout.Space(4f);
        Line("Triangles without all this", numbers.OriginalTriangles, "Every tuft in the same cells with its original mesh.");
        if (numbers.Triangles > 0) EditorGUILayout.LabelField(" ", (numbers.OriginalTriangles / (float)numbers.Triangles).ToString("0.#") + " times as many", EditorStyles.boldLabel);
        if (!gameCamera && !EditorApplication.isPlaying)
            EditorGUILayout.LabelField("Grass behind houses and hills is only left out in Play Mode and in the game's own cameras.", EditorStyles.wordWrappedMiniLabel);
    }

    private static void Line(string label, long value, string tip) => EditorGUILayout.LabelField(new GUIContent(label, tip), new GUIContent(value.ToString("N0")));
}
#endif
