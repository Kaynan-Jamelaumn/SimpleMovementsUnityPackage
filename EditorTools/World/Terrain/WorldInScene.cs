#if UNITY_EDITOR
using System;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

/// <summary>
/// Shows the generated world in the Scene view without Play mode: the very chunks <see cref="EndlessTerrain"/> makes in the game, with
/// their textures, water, trees, objects and grass, around the Scene view's camera. Fly on, and it is generated ahead of you.
/// (Terrain Generator > See The World In The Scene.)
/// <para>Nothing of it is saved with the scene. It goes away before Play mode, before scripts are compiled again and with its scene.
/// There are no portals, mobs, caves, NavMesh or terrain colliders: it is only there to be looked at.</para>
/// </summary>
public static class WorldInScene
{
    private const string Prefs = "SimpleMovements.WorldInScene.";
    /// <summary>Milliseconds of each editor update that go into applying what the worker threads have generated.</summary>
    private const float WorkMs = 18f, ObjectsMs = 12f;
    private const double WorkEvery = 0.012, TellEvery = 0.25, RebuildAfter = 1.0, CheckEvery = 0.4;

    private static TerrainGenerator generator;
    private static EndlessTerrain world;
    private static GameObject root;
    private static readonly Transform[] viewers = new Transform[2];
    private static Vector2 start;
    private static bool lookThere, hooked, looked;
    private static double nextWork, nextTell, nextCheck, rebuildAt = -1.0;
    // The settings the world is made with, and how often they had been touched when that was looked at last.
    private static string madeWith;
    private static long touched;
    private static SceneView moving;

    /// <summary>Raised a few times a second while something changes, for windows that show it.</summary>
    public static event Action Changed;

    // ------------------------------------------------------------------ settings (of this computer)

    /// <summary>How far around the camera there is a world (world units).</summary>
    public static float ViewDistance
    {
        get => EditorPrefs.GetFloat(Prefs + "ViewDistance", 500f);
        set => EditorPrefs.SetFloat(Prefs + "ViewDistance", Mathf.Clamp(value, 50f, 4000f));
    }

    /// <summary>Chunks further away than this are bare ground and water (world units).</summary>
    public static float ObjectDistance
    {
        get => EditorPrefs.GetFloat(Prefs + "ObjectDistance", 300f);
        set => EditorPrefs.SetFloat(Prefs + "ObjectDistance", Mathf.Clamp(value, 0f, 4000f));
    }

    /// <summary>The world goes with the Scene view's camera; otherwise it stays where it was made.</summary>
    public static bool FollowCamera
    {
        get => EditorPrefs.GetBool(Prefs + "FollowCamera", true);
        set => EditorPrefs.SetBool(Prefs + "FollowCamera", value);
    }

    /// <summary>Water, grass and leaves move in the Scene view (it draws all the time then).</summary>
    public static bool Moves
    {
        get => EditorPrefs.GetBool(Prefs + "Moves", true);
        set
        {
            EditorPrefs.SetBool(Prefs + "Moves", value);
            LetMove(IsShown && value);
        }
    }

    /// <summary>The world is made again by itself a moment after a setting of the generator changed.</summary>
    public static bool RebuildsItself
    {
        get => EditorPrefs.GetBool(Prefs + "RebuildsItself", false);
        set => EditorPrefs.SetBool(Prefs + "RebuildsItself", value);
    }

    // ------------------------------------------------------------------ what there is

    public static bool IsShown => root != null;
    /// <summary>Whose world is shown; null when none is.</summary>
    public static TerrainGenerator Generator => IsShown ? generator : null;
    /// <summary>Something is still being generated.</summary>
    public static bool IsBuilding { get; private set; }
    /// <summary>A setting changed since the world was made.</summary>
    public static bool IsOutdated { get; private set; }

    /// <summary>How far it has come, or what there is, in a few words.</summary>
    public static string Status
    {
        get
        {
            if (!IsShown || world == null)
                return "";
            world.Count(out int chunks, out int complete, out int objects);
            int trees = world.PaintedTrees != null ? world.PaintedTrees.Count : 0, tufts = world.GroundCover != null ? world.GroundCover.Tufts : 0;
            string text = IsBuilding ? $"Generating: {complete} of {chunks} chunks" : $"{chunks} chunks";
            if (objects > 0)
                text += $", {objects:N0} objects";
            if (trees > 0)
                text += $", {trees:N0} painted trees";
            if (tufts > 0)
                text += $", {tufts:N0} tufts of grass near the camera";
            return text + ".";
        }
    }

    // ------------------------------------------------------------------ show, make again, remove

    /// <summary>
    /// Generates the world around the place the Scene view looks at, or around <paramref name="at"/> (world x, z). The camera only
    /// moves when it could not see it from where it is, or with <paramref name="at"/>.
    /// </summary>
    public static void Show(TerrainGenerator from, Vector2? at = null)
    {
        if (from == null || Application.isPlaying)
            return;
        Remove();
        SceneView view = SceneView.lastActiveSceneView;
        start = at ?? (view != null ? new Vector2(view.pivot.x, view.pivot.z) : Vector2.zero);
        lookThere = at.HasValue;
        looked = false;
        if (at.HasValue && view != null)
            view.LookAt(new Vector3(start.x, view.pivot.y, start.y), view.rotation, view.size, view.orthographic, true);
        Make(from);
    }

    /// <summary>Generates the shown world again, with the settings as they are now. The camera stays where it is.</summary>
    public static void Rebuild()
    {
        TerrainGenerator from = Generator;
        if (from == null)
            return;
        // (Around the same place, when it does not go with the camera.)
        start = new Vector2(viewers[1].position.x, viewers[1].position.z);
        Remove();
        looked = true;
        Make(from);
    }

    private static void Make(TerrainGenerator from)
    {
        generator = from;
        EndlessTerrain inScene = Object.FindAnyObjectByType<EndlessTerrain>();
        const HideFlags flags = HideFlags.DontSave | HideFlags.NotEditable;
        root = new GameObject("Generated World (only shown, not saved)") { hideFlags = flags };
        Scene scene = from.gameObject.scene;
        if (scene.IsValid() && scene.isLoaded)
            SceneManager.MoveGameObjectToScene(root, scene);
        for (int i = 0; i < viewers.Length; i++)
        {
            viewers[i] = new GameObject(i == 0 ? "Camera" : "Looks At") { hideFlags = flags }.transform;
            viewers[i].SetParent(root.transform, false);
            viewers[i].position = new Vector3(start.x, 0f, start.y);
        }
        from.BeginInEditor(root.transform);
        world = EndlessTerrain.MakeToLookAt(root, from, inScene != null && inScene.shouldUseHDRPShaders);
        world.SetViewers(viewers);

        IsOutdated = false;
        IsBuilding = true;
        touched = CountTouches(from);
        madeWith = SettingsOf(from);
        nextWork = nextTell = nextCheck = 0.0;
        rebuildAt = -1.0;
        if (!hooked)
        {
            hooked = true;
            EditorApplication.update += Work;
            EditorApplication.playModeStateChanged += PlayModeChanges;
            AssemblyReloadEvents.beforeAssemblyReload += Remove;
            EditorSceneManager.sceneClosing += SceneCloses;
            SceneView.duringSceneGui += DrawInScene;
        }
        LetMove(Moves);
        Changed?.Invoke();
    }

    /// <summary>Takes the world out of the scene again, and frees everything it needed.</summary>
    public static void Remove()
    {
        if (hooked)
        {
            hooked = false;
            EditorApplication.update -= Work;
            EditorApplication.playModeStateChanged -= PlayModeChanges;
            AssemblyReloadEvents.beforeAssemblyReload -= Remove;
            EditorSceneManager.sceneClosing -= SceneCloses;
            SceneView.duringSceneGui -= DrawInScene;
        }
        LetMove(false);
        try
        {
            // (Also when somebody deleted the object: the meshes, textures and threads are still there.)
            if (!ReferenceEquals(world, null))
                world.EndLooking();
        }
        finally
        {
            if (!ReferenceEquals(generator, null))
                generator.EndInEditor();
            if (root != null)
                Object.DestroyImmediate(root);
            world = null;
            generator = null;
            madeWith = null;
            root = null;
            IsBuilding = IsOutdated = false;
            rebuildAt = -1.0;
            Array.Clear(viewers, 0, viewers.Length);
        }
        SceneView.RepaintAll();
        Changed?.Invoke();
    }

    /// <summary>
    /// The inspector says that a setting of a generator was changed. Nothing more is generated then until the world is made again: new chunks would
    /// be made with the new settings, right beside those made with the old ones, and rivers would end at their borders.
    /// </summary>
    internal static void SettingsChanged(TerrainGenerator of)
    {
        if (Generator != of || of == null)
            return;
        IsOutdated = true;
        IsBuilding = false;
        of.HoldInEditor();
        if (RebuildsItself)
            rebuildAt = EditorApplication.timeSinceStartup + RebuildAfter;
        Changed?.Invoke();
    }

    /// <summary>
    /// For tools that generate something outside Play mode with the settings as they are now, like the map: they start without anything that was made
    /// with other settings. A world shown with other ones can't go on then. One with the same settings keeps what it has: it is what they need too.
    /// </summary>
    internal static void MakeRoomFor(TerrainGenerator by)
    {
        if (Application.isPlaying)
            return;
        if (IsShown && !IsOutdated)
        {
            if (generator == by && !HasChanged())
                return;
            SettingsChanged(generator);
        }
        VoronoiBiomeGenerator.ClearCache();
        WaterGenerator.ClearCaches();
    }

    /// <summary>Have the settings changed since the world was made? Whoever changed them: another inspector, Undo, pasted values.</summary>
    private static bool HasChanged()
    {
        long now = CountTouches(generator);
        if (now == touched)
            return false;
        touched = now;
        return SettingsOf(generator) != madeWith;
    }

    private static long CountTouches(TerrainGenerator of)
    {
        long count = EditorUtility.GetDirtyCount(of);
        if (of.BiomeDefinitions != null)
            foreach (BiomeInstance instance in of.BiomeDefinitions)
                count = unchecked(count * 31 + (instance != null && instance.BiomePrefab != null ? EditorUtility.GetDirtyCount(instance.BiomePrefab) : 0));
        return count;
    }

    private static string SettingsOf(TerrainGenerator of)
    {
        // (The lowest and the highest point are noted while it generates.)
        var text = new StringBuilder(Heights.Replace(EditorJsonUtility.ToJson(of), "", 2));
        if (of.BiomeDefinitions != null)
            foreach (BiomeInstance instance in of.BiomeDefinitions)
                if (instance != null && instance.BiomePrefab != null)
                    text.Append(EditorJsonUtility.ToJson(instance.BiomePrefab));
        return text.ToString();
    }

    private static readonly Regex Heights = new Regex("\"m(in|ax)Height\":[^,}]*");

    /// <summary>Looks down on the middle of what is generated.</summary>
    public static void LookFromAbove()
    {
        SceneView view = SceneView.lastActiveSceneView;
        if (view == null || !IsShown)
            return;
        var at = new Vector2(view.pivot.x, view.pivot.z);
        if (!TryGround(at, out float height))
        {
            at = start;
            TryGround(at, out height);
        }
        view.in2DMode = false;
        view.LookAt(new Vector3(at.x, height, at.y), Quaternion.Euler(40f, view.rotation.eulerAngles.y, 0f), Mathf.Min(ViewDistance, 500f) * 0.45f, false, false);
    }

    // ------------------------------------------------------------------ while it is shown

    private static void PlayModeChanges(PlayModeStateChange change)
    {
        if (change == PlayModeStateChange.ExitingEditMode)
            Remove();
    }

    private static void SceneCloses(Scene scene, bool removing)
    {
        if (generator == null || generator.gameObject.scene == scene)
            Remove();
    }

    private static void Work()
    {
        double now = EditorApplication.timeSinceStartup;
        if (now < nextWork)
            return;
        nextWork = now + WorkEvery;
        Step(now);
    }

    /// <summary>One step of the work; the Editor asks for one whenever it has time.</summary>
    internal static void Step(double now)
    {
        if (root == null || world == null || generator == null)
        {
            Remove();
            return;
        }
        if (rebuildAt > 0.0 && now >= rebuildAt)
        {
            Rebuild();
            return;
        }
        if (IsOutdated)
            return;
        if (now >= nextCheck)
        {
            nextCheck = now + CheckEvery;
            if (HasChanged())
            {
                SettingsChanged(generator);
                return;
            }
        }

        bool worked;
        int tufts;
        try
        {
            MoveViewers();
            world.maxViewDst = ViewDistance;
            world.ObjectsWithin = ObjectDistance;
            tufts = Tufts;
            worked = generator.WorkOnce(WorkMs, ObjectsMs, int.MaxValue);
            world.LookAround();
        }
        catch (Exception)
        {
            // Once is enough: it would fail again at every update.
            Remove();
            throw;
        }

        world.Count(out int chunks, out int complete, out _);
        bool building = worked || complete < chunks || generator.PendingMainThreadWork > 0 || generator.PendingWorkerJobs > 0
            || (world.GroundCover != null && world.GroundCover.Planting > 0);
        bool changed = worked || building != IsBuilding || tufts != Tufts;
        IsBuilding = building;
        if (!looked)
            Look();
        if (changed)
            SceneView.RepaintAll();
        if (changed && (now >= nextTell || !building))
        {
            nextTell = now + TellEvery;
            Changed?.Invoke();
        }
    }

    /// <summary>The world that is shown, for tests.</summary>
    internal static EndlessTerrain World => world;

    private static int Tufts => world.GroundCover != null ? world.GroundCover.Tufts : 0;

    /// <summary>The world is around the camera and, when that looks from far above, around what it looks at.</summary>
    private static void MoveViewers()
    {
        SceneView view = SceneView.lastActiveSceneView;
        if (!looked || !FollowCamera || view == null || view.camera == null)
            return;
        Vector3 eye = view.camera.transform.position, ahead = view.pivot - eye;
        Vector2 way = Vector2.ClampMagnitude(new Vector2(ahead.x, ahead.z), ViewDistance * 0.5f);
        viewers[0].position = eye;
        viewers[1].position = new Vector3(eye.x + way.x, 0f, eye.z + way.y);
    }

    /// <summary>Once the ground at the start is there: moves the camera above it if it would not see anything from where it is.</summary>
    private static void Look()
    {
        if (!TryGround(start, out float height))
            return;
        looked = true;
        SceneView view = SceneView.lastActiveSceneView;
        if (view == null || view.camera == null)
            return;
        Vector3 eye = view.camera.transform.position;
        float under = TryGround(new Vector2(eye.x, eye.z), out float below) ? below : height;
        bool sees = eye.y > under + 2f && eye.y < under + ViewDistance && Vector2.Distance(new Vector2(eye.x, eye.z), start) < ViewDistance;
        if (lookThere || !sees)
            LookFromAbove();
    }

    /// <summary>Height of the ground, or of the water on it. False where no chunk is there yet.</summary>
    private static bool TryGround(Vector2 at, out float height)
    {
        if (!LoadedTerrain.TryGetHeight(at.x, at.y, out height))
            return false;
        if (LoadedTerrain.WaterAt(at.x, at.y, out float surface) != WaterBodyType.None)
            height = Mathf.Max(height, surface);
        return true;
    }

    /// <summary>Has the Scene view draw all the time, and leaves it as it was afterwards.</summary>
    private static void LetMove(bool on)
    {
        if (moving != null)
            moving.sceneViewState.alwaysRefresh = false;
        moving = null;
        SceneView view = SceneView.lastActiveSceneView;
        if (!on || view == null || view.sceneViewState.alwaysRefresh)
            return;
        moving = view;
        view.sceneViewState.alwaysRefresh = true;
    }

    private static void DrawInScene(SceneView view)
    {
        Handles.BeginGUI();
        // (Above the strip of tools that Unity shows along the lower edge.)
        GUILayout.BeginArea(new Rect(10f, view.cameraViewport.height - 122f, 330f, 78f), EditorStyles.helpBox);
        GUILayout.Label("Generated world - only shown, not saved", EditorStyles.miniBoldLabel);
        if (IsOutdated)
            GUILayout.Label("Settings changed: press Rebuild to see them.", EditorStyles.miniBoldLabel);
        else
            GUILayout.Label(Status, EditorStyles.wordWrappedMiniLabel);
        GUILayout.BeginHorizontal();
        // (Not from in here: the Scene view is being drawn.)
        if (GUILayout.Button(new GUIContent("Rebuild", "Generates it again with the settings as they are now."), EditorStyles.miniButton))
            EditorApplication.delayCall += Rebuild;
        if (GUILayout.Button(new GUIContent("From Above", "Looks down on it."), EditorStyles.miniButton))
            LookFromAbove();
        if (GUILayout.Button(new GUIContent("Remove", "Takes it out of the scene again."), EditorStyles.miniButton))
            EditorApplication.delayCall += Remove;
        GUILayout.EndHorizontal();
        GUILayout.EndArea();
        Handles.EndGUI();
    }
}
#endif
