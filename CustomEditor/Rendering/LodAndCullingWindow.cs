#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Tools ▸ SimpleMovements ▸ Scene ▸ LOD and Occlusion Culling.
///
/// LOD tab
/// - Unity Mesh LOD (Unity 6.2 and newer): turns "Generate Mesh LODs" on or off for the
///   selected models, or builds Mesh LODs into selected mesh assets. The levels live
///   inside the mesh and each renderer picks one; no extra objects.
/// - LOD Group (any Unity version, any mesh): simplifies every mesh of the selection with
///   <see cref="MeshLodBuilder"/>, saves the new meshes under Assets/Generated/LODs and
///   builds a LOD Group whose LOD0 is the original renderers. Works on scene objects,
///   objects in Prefab Mode and prefab assets selected in the Project window. Running it
///   again rebuilds the generated levels in place; a LOD Group made by hand is never changed.
///
/// Occlusion tab
/// - GPU occlusion culling (URP, recommended): shows and switches the GPU Resident Drawer
///   and its occlusion culling on every URP asset the project uses. No baking.
/// - Baked occlusion culling (older; Unity marks it deprecated from 6000.7): occluder and
///   occludee flags for the selection, the bake settings, Bake, Cancel and Clear.
/// - Dungeons built at runtime are culled by DungeonOcclusionCuller on their own.
/// </summary>
public sealed class LodAndCullingWindow : EditorWindow
{
    public const string GeneratedFolder = "Assets/Generated/LODs";
    const string LodSuffix = "_LOD";
    const string Prefs = "SimpleMovements.LodCulling.";
    const string UndoBuild = "Build LOD Group";
    const string UndoRemove = "Remove Generated LODs";

    // Defaults: three levels, each keeping half the triangles of the level before; LOD0 down to 50% of the screen
    // height, each next level at half the previous height, hidden below 1%.
    [SerializeField] int tab;
    [SerializeField] int levels = 3;
    [SerializeField] float keepPerLevel = 0.5f;
    [SerializeField] float maxErrorPercent = 2f;
    [SerializeField] float firstHeightPercent = 50f;
    [SerializeField] float heightFactor = 0.5f;
    [SerializeField] float cullPercent = 1f;
    [SerializeField] bool lockBorders;
    [SerializeField] bool weldDuplicates = true;
    [SerializeField] bool crossFade;
    [SerializeField] string report = "";

    Vector2 scroll;
    Vector2 reportScroll;

    static readonly string[] Tabs = { "LOD", "Occlusion Culling" };

    [MenuItem(SMMenu.Root + "Scene/LOD and Occlusion Culling...", false, SMMenu.Scene + 30)]
    public static void Open()
    {
        var window = GetWindow<LodAndCullingWindow>();
        window.titleContent = new GUIContent("LOD & Culling");
        window.minSize = new Vector2(380f, 440f);
        window.Show();
    }

    void OnEnable()
    {
        levels = EditorPrefs.GetInt(Prefs + "Levels", levels);
        keepPerLevel = EditorPrefs.GetFloat(Prefs + "KeepPerLevel", keepPerLevel);
        maxErrorPercent = EditorPrefs.GetFloat(Prefs + "MaxErrorPercent", maxErrorPercent);
        firstHeightPercent = EditorPrefs.GetFloat(Prefs + "FirstHeightPercent", firstHeightPercent);
        heightFactor = EditorPrefs.GetFloat(Prefs + "HeightFactor", heightFactor);
        cullPercent = EditorPrefs.GetFloat(Prefs + "CullPercent", cullPercent);
        lockBorders = EditorPrefs.GetBool(Prefs + "LockBorders", lockBorders);
        weldDuplicates = EditorPrefs.GetBool(Prefs + "Weld", weldDuplicates);
        crossFade = EditorPrefs.GetBool(Prefs + "CrossFade", crossFade);
    }

    void SavePrefs()
    {
        EditorPrefs.SetInt(Prefs + "Levels", levels);
        EditorPrefs.SetFloat(Prefs + "KeepPerLevel", keepPerLevel);
        EditorPrefs.SetFloat(Prefs + "MaxErrorPercent", maxErrorPercent);
        EditorPrefs.SetFloat(Prefs + "FirstHeightPercent", firstHeightPercent);
        EditorPrefs.SetFloat(Prefs + "HeightFactor", heightFactor);
        EditorPrefs.SetFloat(Prefs + "CullPercent", cullPercent);
        EditorPrefs.SetBool(Prefs + "LockBorders", lockBorders);
        EditorPrefs.SetBool(Prefs + "Weld", weldDuplicates);
        EditorPrefs.SetBool(Prefs + "CrossFade", crossFade);
    }

    void OnSelectionChange() => Repaint();

    void OnGUI()
    {
        tab = GUILayout.Toolbar(tab, Tabs);
        EditorGUILayout.Space(4f);
        scroll = EditorGUILayout.BeginScrollView(scroll);
        if (tab == 0) DrawLodTab();
        else DrawOcclusionTab();
        EditorGUILayout.EndScrollView();

        if (!string.IsNullOrEmpty(report))
        {
            EditorGUILayout.Space(4f);
            EditorGUILayout.LabelField("Last result", EditorStyles.boldLabel);
            reportScroll = EditorGUILayout.BeginScrollView(reportScroll, GUILayout.MinHeight(70f), GUILayout.MaxHeight(180f));
            EditorGUILayout.SelectableLabel(report, EditorStyles.wordWrappedLabel, GUILayout.ExpandHeight(true));
            EditorGUILayout.EndScrollView();
            if (GUILayout.Button("Clear Result", GUILayout.Width(110f))) report = "";
        }
    }

    // ================================================================== LOD tab

    void DrawLodTab()
    {
        EditorGUILayout.HelpBox(
            "Two ways to get levels of detail. Unity's Mesh LOD (Unity 6.2 and newer) stores the levels inside " +
            "the mesh and picks one per renderer, with no extra objects. A LOD Group works in every Unity " +
            "version and with every mesh, including meshes made in code.", MessageType.None);

        DrawMeshLodSection();
        EditorGUILayout.Space(8f);
        DrawLodGroupSection();
    }

    void DrawMeshLodSection()
    {
        EditorGUILayout.LabelField("Unity Mesh LOD (built in)", EditorStyles.boldLabel);
        if (!MeshLodApi.ImporterAvailable && !MeshLodApi.MeshAvailable)
        {
            EditorGUILayout.HelpBox("Not in this Unity version (it needs Unity 6.2 or newer). Use the LOD Group below.", MessageType.Info);
            return;
        }

        List<ModelImporter> models = SelectedModels();
        List<Mesh> meshes = SelectedMeshAssets();
        EditorGUILayout.LabelField("Select model files (FBX, OBJ...) or folders in the Project window.", EditorStyles.wordWrappedMiniLabel);

        using (new EditorGUI.DisabledScope(!MeshLodApi.ImporterAvailable || models.Count == 0))
        {
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Turn On for " + Plural(models.Count, "Model")))
                SetMeshLods(models, true);
            if (GUILayout.Button("Turn Off for " + Plural(models.Count, "Model")))
                SetMeshLods(models, false);
            EditorGUILayout.EndHorizontal();
        }
        using (new EditorGUI.DisabledScope(!MeshLodApi.MeshAvailable || meshes.Count == 0))
        {
            if (GUILayout.Button("Build Mesh LODs into " + Plural(meshes.Count, "Mesh Asset")))
                BuildMeshLodsIntoAssets(meshes);
        }
    }

    void DrawLodGroupSection()
    {
        EditorGUILayout.LabelField("LOD Group (any Unity version)", EditorStyles.boldLabel);

        EditorGUI.BeginChangeCheck();
        levels = EditorGUILayout.IntSlider(new GUIContent("Levels", "LOD0 (the original) plus the simplified levels."), levels, 2, LodPlan.MaxLevels);
        keepPerLevel = EditorGUILayout.Slider(new GUIContent("Keep per level", "Fraction of the triangles each level keeps of the level before it."), keepPerLevel, 0.2f, 0.8f);
        maxErrorPercent = EditorGUILayout.Slider(new GUIContent("Max shape error (%)", "A level stops simplifying before its shape moves more than this, as a percent of the object's size. 0 = no limit."), maxErrorPercent, 0f, 10f);
        firstHeightPercent = EditorGUILayout.Slider(new GUIContent("LOD0 down to screen height (%)", "Below this share of the screen height the first simplified level takes over."), firstHeightPercent, 5f, 90f);
        heightFactor = EditorGUILayout.Slider(new GUIContent("Next level at (x previous)", "Each next level takes over at this fraction of the previous level's screen height."), heightFactor, 0.2f, 0.8f);
        cullPercent = EditorGUILayout.Slider(new GUIContent("Hide below screen height (%)", "The object disappears below this share of the screen height. 0 = never."), cullPercent, 0f, 10f);
        lockBorders = EditorGUILayout.Toggle(new GUIContent("Keep open borders", "For meshes that must meet other meshes without gaps (terrain pieces, walls)."), lockBorders);
        weldDuplicates = EditorGUILayout.Toggle(new GUIContent("Merge identical vertices", "Exporters often split vertices that did not need splitting, which would lock them in place."), weldDuplicates);
        crossFade = EditorGUILayout.Toggle(new GUIContent("Cross-fade levels", "Blends levels instead of popping. In URP also turn on LOD Cross Fade in the URP asset."), crossFade);
        if (EditorGUI.EndChangeCheck()) SavePrefs();

        EditorGUILayout.LabelField(PlanText(), EditorStyles.wordWrappedMiniLabel);

        List<GameObject> roots = TopmostSelected();
        EditorGUILayout.LabelField(roots.Count == 0
                ? "Select objects in the scene, in Prefab Mode, or prefabs in the Project window."
                : "Selected: " + Plural(roots.Count, "object") + ".",
            EditorStyles.wordWrappedMiniLabel);

        using (new EditorGUI.DisabledScope(roots.Count == 0 || EditorApplication.isPlayingOrWillChangePlaymode))
        {
            if (GUILayout.Button("Build LOD Group on Selection", GUILayout.Height(26f)))
                Run(roots, UndoBuild, BuildOn);
            if (GUILayout.Button("Remove Generated LODs from Selection"))
                Run(roots, UndoRemove, RemoveFrom);
        }
        if (EditorApplication.isPlayingOrWillChangePlaymode)
            EditorGUILayout.HelpBox("Leave Play Mode to build or remove LODs.", MessageType.Info);
    }

    string PlanText()
    {
        float[] heights = LodPlan.TransitionHeights(levels, firstHeightPercent / 100f, heightFactor, cullPercent / 100f);
        var sb = new StringBuilder("Triangles kept: ");
        for (int i = 0; i < levels; i++)
        {
            if (i > 0) sb.Append(", ");
            sb.Append(Mathf.RoundToInt(LodPlan.KeepRatio(i, keepPerLevel) * 100f)).Append('%');
        }
        sb.Append(".  Switch at screen height: ");
        for (int i = 0; i < heights.Length; i++)
        {
            if (i > 0) sb.Append(", ");
            sb.Append((heights[i] * 100f).ToString("0.#", CultureInfo.InvariantCulture)).Append('%');
        }
        sb.Append(heights[heights.Length - 1] <= 0f ? " (never hidden)." : " (hidden below the last).");
        return sb.ToString();
    }

    // ------------------------------------------------------------------ running over the selection

    delegate bool TargetAction(GameObject root, bool undo, Session session);

    /// <summary>State shared by one Build or Remove over the selection.</summary>
    sealed class Session
    {
        public readonly StringBuilder Log = new StringBuilder();
        public readonly Dictionary<Mesh, MeshLodBuilder.Prepared> Prepared = new Dictionary<Mesh, MeshLodBuilder.Prepared>(ReferenceComparer<Mesh>.Instance);
        public readonly Dictionary<Mesh, Mesh[]> Levels = new Dictionary<Mesh, Mesh[]>(ReferenceComparer<Mesh>.Instance);
        public readonly HashSet<Mesh> Reported = new HashSet<Mesh>(ReferenceComparer<Mesh>.Instance);
        public bool AssetsChanged;
    }

    void Run(List<GameObject> roots, string undoName, TargetAction action)
    {
        var session = new Session();
        Undo.IncrementCurrentGroup();
        int undoGroup = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName(undoName);
        try
        {
            for (int i = 0; i < roots.Count; i++)
            {
                GameObject go = roots[i];
                if (go == null) continue;
                if (EditorUtility.DisplayCancelableProgressBar(undoName, go.name, i / (float)Math.Max(1, roots.Count)))
                {
                    session.Log.AppendLine("Stopped before " + go.name + ".");
                    break;
                }
                if (EditorUtility.IsPersistent(go)) RunOnPrefabAsset(go, action, session);
                else if (action(go, true, session) && go.scene.IsValid()) EditorSceneManager.MarkSceneDirty(go.scene);
            }
        }
        catch (Exception e)
        {
            session.Log.AppendLine("Failed: " + e.Message);
            Debug.LogException(e);
        }
        finally
        {
            EditorUtility.ClearProgressBar();
            Undo.CollapseUndoOperations(undoGroup);
            if (session.AssetsChanged) AssetDatabase.SaveAssets();
        }
        report = session.Log.Length > 0 ? session.Log.ToString().TrimEnd() : "Nothing to do.";
        Repaint();
    }

    static void RunOnPrefabAsset(GameObject asset, TargetAction action, Session session)
    {
        string path = AssetDatabase.GetAssetPath(asset);
        PrefabAssetType type = PrefabUtility.GetPrefabAssetType(asset);
        if (type == PrefabAssetType.Model)
        {
            session.Log.AppendLine("• " + asset.name + ": a model file cannot hold a LOD Group. Use Unity Mesh LOD above, or make a prefab of it first.");
            return;
        }
        if (type != PrefabAssetType.Regular && type != PrefabAssetType.Variant)
        {
            session.Log.AppendLine("• " + asset.name + ": not a prefab.");
            return;
        }

        GameObject contents = PrefabUtility.LoadPrefabContents(path);
        try
        {
            GameObject target = contents;
            if (asset.transform.parent != null)
            {
                string relative = AnimationUtility.CalculateTransformPath(asset.transform, asset.transform.root);
                Transform found = contents.transform.Find(relative);
                if (found == null)
                {
                    session.Log.AppendLine("• " + asset.name + ": could not find it inside " + path + ".");
                    return;
                }
                target = found.gameObject;
            }
            if (action(target, false, session))
            {
                PrefabUtility.SaveAsPrefabAsset(contents, path);
                session.AssetsChanged = true;
            }
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }
    }

    // ------------------------------------------------------------------ build

    bool BuildOn(GameObject root, bool undo, Session session)
    {
        LODGroup group = root.GetComponent<LODGroup>();
        if (group != null && !IsGeneratedGroup(group))
        {
            session.Log.AppendLine("• " + root.name + ": already has a LOD Group made by hand; left as it is.");
            return false;
        }

        var originals = new List<Renderer>();
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
        {
            if (!(r is MeshRenderer) && !(r is SkinnedMeshRenderer)) continue;
            if (IsGenerated(r) || OwnedByOtherGroup(r, root) || MeshOf(r) == null) continue;
            originals.Add(r);
        }
        if (originals.Count == 0)
        {
            session.Log.AppendLine("• " + root.name + ": no mesh renderers of its own (renderers under another LOD Group are skipped).");
            return false;
        }

        // Generated meshes of a previous build, by renderer and level, so scene-only meshes reuse their asset.
        var previous = new Dictionary<(Renderer, int), Mesh>();
        foreach (Renderer r in originals)
            foreach (Transform child in r.transform)
                if (child.TryGetComponent(out Renderer old) && IsGenerated(old) && TryLevelOf(child.name, out int level))
                    previous[(r, level)] = MeshOf(old);

        int removed = CountGenerated(root);
        string blocked = RemoveGeneratedChildren(root, undo);
        if (blocked != null)
        {
            session.Log.AppendLine("• " + root.name + ": " + blocked);
            return false;
        }

        var perLevel = new List<Renderer>[levels];
        for (int l = 0; l < levels; l++) perLevel[l] = new List<Renderer>();
        perLevel[0].AddRange(originals);

        int created = 0;
        foreach (Renderer original in originals)
        {
            Mesh source = MeshOf(original);
            Mesh[] meshes = LevelMeshes(source, session, previous, original);
            Renderer last = original;
            Mesh lastMesh = source;
            for (int l = 1; l < levels; l++)
            {
                Mesh mesh = meshes[l];
                if (mesh != null && mesh != lastMesh)
                {
                    last = CreateLodRenderer(original, mesh, l, undo);
                    lastMesh = mesh;
                    created++;
                }
                perLevel[l].Add(last);
            }
        }

        if (created == 0)
        {
            // Nothing could be simplified: a LOD Group would only repeat the originals.
            bool groupRemoved = group != null && DestroyGroup(group, undo);
            session.Log.AppendLine("• " + root.name + ": no level could be simplified within the error limit, so no LOD Group was made" +
                                   (groupRemoved ? " (the old generated one was removed)." : "."));
            return removed > 0 || groupRemoved;
        }

        if (group == null) group = undo ? Undo.AddComponent<LODGroup>(root) : root.AddComponent<LODGroup>();
        else if (undo) Undo.RecordObject(group, UndoBuild);

        float[] heights = LodPlan.TransitionHeights(levels, firstHeightPercent / 100f, heightFactor, cullPercent / 100f);
        var lods = new LOD[levels];
        for (int l = 0; l < levels; l++) lods[l] = new LOD(heights[l], perLevel[l].ToArray());
        group.fadeMode = crossFade ? LODFadeMode.CrossFade : LODFadeMode.None;
        group.animateCrossFading = crossFade;
        group.SetLODs(lods);
        group.RecalculateBounds();
        if (!undo) EditorUtility.SetDirty(group);

        session.Log.AppendLine("• " + root.name + ": LOD Group with " + levels + " levels over " + Plural(originals.Count, "renderer") + ".");
        return true;
    }

    /// <summary>The saved LOD mesh of every level of <paramref name="source"/>; null where a level could not be made.</summary>
    Mesh[] LevelMeshes(Mesh source, Session session, Dictionary<(Renderer, int), Mesh> previous, Renderer owner)
    {
        if (session.Levels.TryGetValue(source, out Mesh[] known) && known.Length >= levels) return known;

        var meshes = new Mesh[levels];
        meshes[0] = source;
        if (!session.Prepared.TryGetValue(source, out MeshLodBuilder.Prepared prepared))
        {
            prepared = MeshLodBuilder.Prepare(source, weldDuplicates);
            session.Prepared[source] = prepared;
        }
        if (prepared.Problem != null)
        {
            if (session.Reported.Add(source)) session.Log.AppendLine("  - " + prepared.Problem + " The original is used at every level.");
            session.Levels[source] = meshes;
            return meshes;
        }

        var line = new StringBuilder("  - ").Append(source.name).Append(": ").Append(prepared.SourceTriangles.ToString("N0", CultureInfo.InvariantCulture));
        int lastTriangles = prepared.SourceTriangles;
        for (int l = 1; l < levels; l++)
        {
            float wanted = LodPlan.KeepRatio(l, keepPerLevel);
            MeshLodBuilder.Outcome outcome = prepared.Simplify(new MeshLodBuilder.Settings
            {
                KeepRatio = wanted,
                MaxError = maxErrorPercent / 100f,
                LockBorders = lockBorders,
                WeldDuplicates = weldDuplicates,
            });
            if (!outcome.Succeeded)
            {
                line.Append(" → (").Append(outcome.Problem).Append(')');
                meshes[l] = meshes[l - 1];
                continue;
            }
            if (outcome.Triangles >= lastTriangles)
            {
                // The error limit allowed no further simplification: reuse the level before.
                DestroyImmediate(outcome.Mesh);
                meshes[l] = meshes[l - 1];
                line.Append(" → same");
                continue;
            }
            previous.TryGetValue((owner, l), out Mesh reuse);
            meshes[l] = SaveMesh(outcome.Mesh, source, l, reuse);
            session.AssetsChanged = true;
            lastTriangles = outcome.Triangles;
            line.Append(" → ").Append(outcome.Triangles.ToString("N0", CultureInfo.InvariantCulture));
            if (outcome.KeptFraction > wanted + 0.05f) line.Append(" (error limit)");
        }
        line.Append(" triangles");
        if (prepared.WeldedVertices > 0)
            line.Append(" (").Append(prepared.WeldedVertices.ToString("N0", CultureInfo.InvariantCulture)).Append(" identical vertices merged)");
        if (session.Reported.Add(source)) session.Log.AppendLine(line.ToString() + ".");
        session.Levels[source] = meshes;
        return meshes;
    }

    static Renderer CreateLodRenderer(Renderer original, Mesh mesh, int level, bool undo)
    {
        var go = new GameObject(original.name + LodSuffix + level);
        if (undo) Undo.RegisterCreatedObjectUndo(go, UndoBuild);
        go.transform.SetParent(original.transform, false);
        go.layer = original.gameObject.layer;
        GameObjectUtility.SetStaticEditorFlags(go, GameObjectUtility.GetStaticEditorFlags(original.gameObject));

        Renderer created;
        if (original is SkinnedMeshRenderer skinned)
        {
            var copy = go.AddComponent<SkinnedMeshRenderer>();
            copy.sharedMesh = mesh;
            copy.bones = skinned.bones;
            copy.rootBone = skinned.rootBone;
            copy.quality = skinned.quality;
            copy.updateWhenOffscreen = skinned.updateWhenOffscreen;
            copy.skinnedMotionVectors = skinned.skinnedMotionVectors;
            copy.localBounds = skinned.localBounds;
            int shapes = Mathf.Min(mesh.blendShapeCount, skinned.sharedMesh != null ? skinned.sharedMesh.blendShapeCount : 0);
            for (int i = 0; i < shapes; i++) copy.SetBlendShapeWeight(i, skinned.GetBlendShapeWeight(i));
            created = copy;
        }
        else
        {
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            created = go.AddComponent<MeshRenderer>();
        }

        created.sharedMaterials = original.sharedMaterials;
        created.shadowCastingMode = original.shadowCastingMode;
        created.receiveShadows = original.receiveShadows;
        created.staticShadowCaster = original.staticShadowCaster;
        created.lightProbeUsage = original.lightProbeUsage;
        created.reflectionProbeUsage = original.reflectionProbeUsage;
        created.probeAnchor = original.probeAnchor;
        created.motionVectorGenerationMode = original.motionVectorGenerationMode;
        created.renderingLayerMask = original.renderingLayerMask;
        created.rendererPriority = original.rendererPriority;
        created.sortingLayerID = original.sortingLayerID;
        created.sortingOrder = original.sortingOrder;
        created.enabled = original.enabled;
        return created;
    }

    static Mesh SaveMesh(Mesh mesh, Mesh source, int level, Mesh reuse)
    {
        mesh.Optimize();
        EnsureFolder(GeneratedFolder);

        string path = null;
        if (reuse != null)
        {
            string reusePath = AssetDatabase.GetAssetPath(reuse);
            if (reusePath.StartsWith(GeneratedFolder + "/", StringComparison.Ordinal)) path = reusePath;
        }
        if (path == null)
        {
            string key = AssetDatabase.TryGetGUIDAndLocalFileIdentifier(source, out string guid, out long localId) && !string.IsNullOrEmpty(guid)
                ? guid.Substring(0, Math.Min(8, guid.Length)) + "_" + localId.ToString(CultureInfo.InvariantCulture)
                : null;
            path = GeneratedFolder + "/" + LodPlan.AssetFileName(source.name, key ?? "scene", level) + ".asset";
            if (key == null) path = AssetDatabase.GenerateUniqueAssetPath(path);
        }

        var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (existing != null)
        {
            EditorUtility.CopySerialized(mesh, existing);
            existing.name = Path.GetFileNameWithoutExtension(path);
            EditorUtility.SetDirty(existing);
            DestroyImmediate(mesh);
            return existing;
        }
        if (AssetDatabase.LoadMainAssetAtPath(path) != null) path = AssetDatabase.GenerateUniqueAssetPath(path);
        mesh.name = Path.GetFileNameWithoutExtension(path);
        AssetDatabase.CreateAsset(mesh, path);
        return mesh;
    }

    // ------------------------------------------------------------------ remove

    bool RemoveFrom(GameObject root, bool undo, Session session)
    {
        LODGroup group = root.GetComponent<LODGroup>();
        if (group != null && !IsGeneratedGroup(group))
        {
            session.Log.AppendLine("• " + root.name + ": its LOD Group was made by hand; left as it is.");
            return false;
        }

        int before = CountGenerated(root);
        string blocked = RemoveGeneratedChildren(root, undo);
        if (blocked != null)
        {
            session.Log.AppendLine("• " + root.name + ": " + blocked);
            return false;
        }
        bool changed = before > 0;
        bool groupRemoved = false;
        if (group != null)
        {
            if (DestroyGroup(group, undo)) changed = groupRemoved = true;
            else session.Log.AppendLine("• " + root.name + ": its LOD Group comes from its prefab; remove it in the prefab.");
        }
        session.Log.AppendLine("• " + root.name + (changed
            ? ": removed " + Plural(before, "generated level object") + (groupRemoved ? " and the LOD Group." : ".")
            : ": nothing generated here."));
        return changed;
    }

    /// <summary>Destroys a LOD Group unless it comes from a prefab (then it must be removed in the prefab).</summary>
    static bool DestroyGroup(LODGroup group, bool undo)
    {
        if (PrefabUtility.IsPartOfPrefabInstance(group) && !IsAddedComponent(group)) return false;
        if (undo) Undo.DestroyObjectImmediate(group);
        else DestroyImmediate(group);
        return true;
    }

    static int CountGenerated(GameObject root)
    {
        int count = 0;
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            if (IsGenerated(r)) count++;
        return count;
    }

    /// <summary>Destroys the generated level objects under <paramref name="root"/>. Returns why it could not, or null.</summary>
    static string RemoveGeneratedChildren(GameObject root, bool undo)
    {
        var doomed = new List<GameObject>();
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            if (IsGenerated(r)) doomed.Add(r.gameObject);

        foreach (GameObject go in doomed)
            if (PrefabUtility.IsPartOfPrefabInstance(go) && !PrefabUtility.IsAddedGameObjectOverride(go))
                return "its generated levels come from its prefab; select the prefab asset (or open it in Prefab Mode) to rebuild or remove them.";

        foreach (GameObject go in doomed)
        {
            if (go == null) continue;
            if (undo) Undo.DestroyObjectImmediate(go);
            else DestroyImmediate(go);
        }
        return null;
    }

    static bool IsAddedComponent(Component component)
    {
        GameObject instanceRoot = PrefabUtility.GetOutermostPrefabInstanceRoot(component);
        if (instanceRoot == null) return true;
        foreach (var added in PrefabUtility.GetAddedComponents(instanceRoot))
            if (added.instanceComponent == component) return true;
        return false;
    }

    // ------------------------------------------------------------------ what counts as generated

    /// <summary>
    /// A renderer this window made: a child named "..._LOD&lt;n&gt;" that draws a mesh saved under
    /// <see cref="GeneratedFolder"/>. Both must hold, so hand-made "_LOD1" objects are never touched.
    /// </summary>
    static bool IsGenerated(Renderer r)
    {
        if (r == null || r.transform.parent == null) return false;
        if (!TryLevelOf(r.name, out _)) return false;
        Mesh mesh = MeshOf(r);
        if (mesh == null) return false;
        return AssetDatabase.GetAssetPath(mesh).StartsWith(GeneratedFolder + "/", StringComparison.Ordinal);
    }

    /// <summary>Reads n from a name ending in "_LOD&lt;n&gt;" (n of 1 or more).</summary>
    static bool TryLevelOf(string name, out int level)
    {
        level = 0;
        int at = name.LastIndexOf(LodSuffix, StringComparison.Ordinal);
        if (at <= 0 || at + LodSuffix.Length >= name.Length) return false;
        return int.TryParse(name.Substring(at + LodSuffix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out level) && level >= 1;
    }

    /// <summary>
    /// A LOD Group this window made: at least one renderer past LOD0 is generated, and every other
    /// renderer past LOD0 is also in LOD0. An empty group counts too (there is nothing to lose).
    /// </summary>
    static bool IsGeneratedGroup(LODGroup group)
    {
        LOD[] lods = group.GetLODs();
        if (lods.Length == 0) return true;
        var first = new HashSet<Renderer>(ReferenceComparer<Renderer>.Instance);
        if (lods[0].renderers != null)
            foreach (Renderer r in lods[0].renderers)
                if (r != null) first.Add(r);

        bool anyGenerated = false;
        for (int l = 1; l < lods.Length; l++)
        {
            if (lods[l].renderers == null) continue;
            foreach (Renderer r in lods[l].renderers)
            {
                if (r == null) continue;
                if (IsGenerated(r)) anyGenerated = true;
                else if (!first.Contains(r)) return false;
            }
        }
        return anyGenerated;
    }

    static bool OwnedByOtherGroup(Renderer r, GameObject root)
    {
        for (Transform t = r.transform; t != null && t != root.transform; t = t.parent)
            if (t.TryGetComponent(out LODGroup _)) return true;
        return false;
    }

    static Mesh MeshOf(Renderer r)
    {
        if (r is SkinnedMeshRenderer skinned) return skinned.sharedMesh;
        return r.TryGetComponent(out MeshFilter filter) ? filter.sharedMesh : null;
    }

    // ------------------------------------------------------------------ Unity Mesh LOD

    void SetMeshLods(List<ModelImporter> models, bool on)
    {
        if (models.Count > 20 && !EditorUtility.DisplayDialog("Unity Mesh LOD",
                (on ? "Turn on" : "Turn off") + " Mesh LOD and reimport " + models.Count + " models? This can take a while.", "Reimport", "Cancel"))
            return;

        var log = new StringBuilder();
        int changed = 0;
        try
        {
            for (int i = 0; i < models.Count; i++)
            {
                ModelImporter importer = models[i];
                EditorUtility.DisplayProgressBar("Unity Mesh LOD", importer.assetPath, i / (float)models.Count);
                if (on && importer.keepQuads)
                {
                    log.AppendLine("• " + importer.assetPath + ": uses Keep Quads, which Mesh LOD does not support.");
                    continue;
                }
                if (MeshLodApi.GetGenerate(importer) == on) continue;
                MeshLodApi.SetGenerate(importer, on);
                importer.SaveAndReimport();
                changed++;
            }
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }
        log.Insert(0, (on ? "Mesh LOD turned on for " : "Mesh LOD turned off for ") + Plural(changed, "model") + "." + Environment.NewLine);
        report = log.ToString().TrimEnd();
    }

    void BuildMeshLodsIntoAssets(List<Mesh> meshes)
    {
        var log = new StringBuilder();
        int built = 0;
        foreach (Mesh mesh in meshes)
        {
            try
            {
                Undo.RecordObject(mesh, "Build Mesh LODs");
                MeshLodApi.Generate(mesh);
                EditorUtility.SetDirty(mesh);
                built++;
                log.AppendLine("• " + mesh.name + ": " + MeshLodApi.LodCount(mesh) + " Mesh LOD levels.");
            }
            catch (Exception e)
            {
                Exception inner = e is TargetInvocationException tie && tie.InnerException != null ? tie.InnerException : e;
                log.AppendLine("• " + mesh.name + ": " + inner.Message);
            }
        }
        if (built > 0) AssetDatabase.SaveAssets();
        report = log.Length > 0 ? log.ToString().TrimEnd() : "Nothing to do.";
    }

    /// <summary>Unity's Mesh LOD API (Unity 6.2+), reached by reflection so this file compiles on older versions too.</summary>
    static class MeshLodApi
    {
        static readonly PropertyInfo GenerateProperty =
            typeof(ModelImporter).GetProperty("generateMeshLods", BindingFlags.Public | BindingFlags.Instance);
        static readonly PropertyInfo LodCountProperty =
            typeof(Mesh).GetProperty("lodCount", BindingFlags.Public | BindingFlags.Instance);
        static readonly MethodInfo GenerateMethod = FindGenerate();

        public static bool ImporterAvailable => GenerateProperty != null && GenerateProperty.CanRead && GenerateProperty.CanWrite;
        public static bool MeshAvailable => GenerateMethod != null;

        public static bool GetGenerate(ModelImporter importer) => ImporterAvailable && (bool)GenerateProperty.GetValue(importer);
        public static void SetGenerate(ModelImporter importer, bool on) => GenerateProperty.SetValue(importer, on);
        public static void Generate(Mesh mesh) => GenerateMethod.Invoke(null, new object[] { mesh, -1 });

        public static int LodCount(Mesh mesh)
        {
            if (LodCountProperty == null || mesh == null) return 1;
            object value = LodCountProperty.GetValue(mesh);
            return value is int count ? count : 1;
        }

        static MethodInfo FindGenerate()
        {
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                string name = assembly.GetName().Name;
                if (!name.StartsWith("UnityEditor", StringComparison.Ordinal)) continue;
                Type type = assembly.GetType("UnityEditor.MeshLodUtility", false);
                if (type == null) continue;
                return type.GetMethod("GenerateMeshLods", BindingFlags.Public | BindingFlags.Static, null,
                    new[] { typeof(Mesh), typeof(int) }, null);
            }
            return null;
        }
    }

    static List<ModelImporter> SelectedModels()
    {
        var result = new List<ModelImporter>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (string guid in Selection.assetGUIDs)
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (string.IsNullOrEmpty(path)) continue;
            if (AssetDatabase.IsValidFolder(path))
            {
                foreach (string inner in AssetDatabase.FindAssets("t:Model", new[] { path }))
                    AddModel(AssetDatabase.GUIDToAssetPath(inner), result, seen);
            }
            else
            {
                AddModel(path, result, seen);
            }
        }
        return result;
    }

    static void AddModel(string path, List<ModelImporter> result, HashSet<string> seen)
    {
        if (!seen.Add(path)) return;
        if (AssetImporter.GetAtPath(path) is ModelImporter importer) result.Add(importer);
    }

    /// <summary>Selected mesh assets that are not part of a model file (a model's meshes are rebuilt by its importer).</summary>
    static List<Mesh> SelectedMeshAssets()
    {
        var result = new List<Mesh>();
        foreach (UnityEngine.Object obj in Selection.objects)
        {
            if (!(obj is Mesh mesh) || !EditorUtility.IsPersistent(mesh)) continue;
            string path = AssetDatabase.GetAssetPath(mesh);
            if (AssetImporter.GetAtPath(path) is ModelImporter) continue;
            result.Add(mesh);
        }
        return result;
    }

    // ================================================================== Occlusion tab

    void DrawOcclusionTab()
    {
        DrawGpuOcclusionSection();
        EditorGUILayout.Space(8f);
        DrawBakedOcclusionSection();
        EditorGUILayout.Space(8f);
        EditorGUILayout.LabelField("Generated dungeons", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox(
            "Dungeons built at runtime hide what their walls block on their own (DungeonOcclusionCuller, added by " +
            "DungeonBuilder). It needs no baking and works with either method above. Players can turn it off with " +
            "Settings ▸ Graphics ▸ Occlusion Culling.", MessageType.None);
    }

    void DrawGpuOcclusionSection()
    {
        EditorGUILayout.LabelField("GPU occlusion culling (URP, recommended)", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox(
            "Unity 6 and newer can hide objects behind other objects on the GPU, with no baking, for still and moving " +
            "objects alike. It needs the GPU Resident Drawer, the Forward+ or Deferred+ rendering path, and " +
            "'BatchRendererGroup Variants' set to 'Keep All' (Project Settings ▸ Graphics). It runs on platforms " +
            "with compute shaders (not WebGL or OpenGL ES).", MessageType.None);

        List<RenderPipelineAsset> assets = PipelineAssets();
        if (assets.Count == 0)
        {
            EditorGUILayout.HelpBox("No render pipeline asset is set (Project Settings ▸ Graphics and ▸ Quality).", MessageType.Warning);
            return;
        }

        bool anySupported = false;
        foreach (RenderPipelineAsset asset in assets)
        {
            var gpu = new GpuOcclusion(asset);
            anySupported |= gpu.Supported;
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.ObjectField("Pipeline asset", asset, typeof(RenderPipelineAsset), false);
            if (!gpu.Supported)
            {
                EditorGUILayout.LabelField("This pipeline has no GPU Resident Drawer setting (needs URP in Unity 6 or newer).", EditorStyles.wordWrappedMiniLabel);
            }
            else
            {
                EditorGUILayout.LabelField("GPU Resident Drawer", gpu.DrawerMode);
                EditorGUILayout.LabelField("GPU occlusion culling", gpu.OcclusionOn ? "On" : "Off");
                EditorGUILayout.LabelField("Rendering path", gpu.RenderingPaths);
                if (!gpu.PathSupportsDrawer)
                    EditorGUILayout.LabelField("The GPU Resident Drawer only runs with Forward+ or Deferred+ (set it on the Renderer asset).", EditorStyles.wordWrappedMiniLabel);
            }
            EditorGUILayout.EndVertical();
        }

        string brg = BrgStrippingMode();
        if (brg != null)
        {
            EditorGUILayout.LabelField("BatchRendererGroup Variants", brg);
            if (brg != "KeepAll")
                EditorGUILayout.HelpBox("Set Project Settings ▸ Graphics ▸ BatchRendererGroup Variants to 'Keep All', or builds strip the shaders the GPU Resident Drawer needs.", MessageType.Warning);
        }

        using (new EditorGUI.DisabledScope(!anySupported))
        {
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Turn On for All")) SetGpuOcclusion(assets, true);
            if (GUILayout.Button("Turn Off for All")) SetGpuOcclusion(assets, false);
            EditorGUILayout.EndHorizontal();
        }
        if (GUILayout.Button("Open Graphics Settings")) SettingsService.OpenProjectSettings("Project/Graphics");
    }

    void SetGpuOcclusion(List<RenderPipelineAsset> assets, bool on)
    {
        var log = new StringBuilder();
        foreach (RenderPipelineAsset asset in assets)
        {
            var gpu = new GpuOcclusion(asset);
            if (!gpu.Supported) continue;
            Undo.RecordObject(asset, on ? "Turn On GPU Occlusion" : "Turn Off GPU Occlusion");
            string problem = gpu.Set(on);
            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssetIfDirty(asset);
            log.AppendLine("• " + asset.name + ": " + (problem ?? (on ? "GPU Resident Drawer and GPU occlusion culling on." : "GPU occlusion culling off.")));
            if (on && !gpu.PathSupportsDrawer)
                log.AppendLine("  The renderer is not Forward+ or Deferred+, so the drawer stays inactive until it is.");
        }
        report = log.Length > 0 ? log.ToString().TrimEnd() : "No URP asset with these settings.";
    }

    /// <summary>The URP asset's GPU Resident Drawer settings, by name through reflection (no URP assembly reference).</summary>
    sealed class GpuOcclusion
    {
        readonly RenderPipelineAsset asset;
        readonly PropertyInfo mode;
        readonly PropertyInfo occlusion;

        public GpuOcclusion(RenderPipelineAsset asset)
        {
            this.asset = asset;
            Type type = asset.GetType();
            mode = type.GetProperty("gpuResidentDrawerMode", BindingFlags.Public | BindingFlags.Instance);
            occlusion = type.GetProperty("gpuResidentDrawerEnableOcclusionCullingInCameras", BindingFlags.Public | BindingFlags.Instance);
        }

        public bool Supported => mode != null && mode.CanRead && mode.CanWrite && mode.PropertyType.IsEnum
                                 && occlusion != null && occlusion.CanRead && occlusion.CanWrite && occlusion.PropertyType == typeof(bool);

        public string DrawerMode => Supported ? mode.GetValue(asset).ToString() : "-";
        public bool OcclusionOn => Supported && (bool)occlusion.GetValue(asset);

        /// <summary>Turns the drawer (instanced drawing) and its occlusion culling on, or only the occlusion culling off. Returns a problem or null.</summary>
        public string Set(bool on)
        {
            if (on)
            {
                object instanced;
                try { instanced = Enum.Parse(mode.PropertyType, "InstancedDrawing"); }
                catch (ArgumentException) { return "this URP version has no 'InstancedDrawing' mode."; }
                mode.SetValue(asset, instanced);
            }
            occlusion.SetValue(asset, on);
            return null;
        }

        /// <summary>The rendering path of every renderer of this asset ("ForwardPlus", "Forward"...).</summary>
        public string RenderingPaths
        {
            get
            {
                var names = new List<string>();
                foreach (UnityEngine.Object data in RendererData())
                {
                    PropertyInfo property = data.GetType().GetProperty("renderingMode", BindingFlags.Public | BindingFlags.Instance);
                    names.Add(property != null && property.CanRead ? property.GetValue(data).ToString() : data.GetType().Name);
                }
                return names.Count == 0 ? "-" : string.Join(", ", names);
            }
        }

        /// <summary>True when every renderer that reports a path uses Forward+ or Deferred+.</summary>
        public bool PathSupportsDrawer
        {
            get
            {
                foreach (UnityEngine.Object data in RendererData())
                {
                    PropertyInfo property = data.GetType().GetProperty("renderingMode", BindingFlags.Public | BindingFlags.Instance);
                    if (property == null || !property.CanRead) continue;
                    string path = property.GetValue(data).ToString();
                    if (path != "ForwardPlus" && path != "DeferredPlus") return false;
                }
                return true;
            }
        }

        IEnumerable<UnityEngine.Object> RendererData()
        {
            var so = new SerializedObject(asset);
            SerializedProperty list = so.FindProperty("m_RendererDataList");
            if (list == null || !list.isArray) yield break;
            for (int i = 0; i < list.arraySize; i++)
            {
                UnityEngine.Object data = list.GetArrayElementAtIndex(i).objectReferenceValue;
                if (data != null) yield return data;
            }
        }
    }

    static List<RenderPipelineAsset> PipelineAssets()
    {
        var result = new List<RenderPipelineAsset>();
        var seen = new HashSet<RenderPipelineAsset>(ReferenceComparer<RenderPipelineAsset>.Instance);
        void Add(RenderPipelineAsset asset)
        {
            if (asset != null && seen.Add(asset)) result.Add(asset);
        }
        Add(GraphicsSettings.defaultRenderPipeline);
        int count = QualitySettings.names.Length;
        for (int i = 0; i < count; i++) Add(QualitySettings.GetRenderPipelineAssetAt(i));
        return result;
    }

    /// <summary>Project Settings ▸ Graphics ▸ BatchRendererGroup Variants, or null when this Unity version has no such setting.</summary>
    static string BrgStrippingMode()
    {
        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (!assembly.GetName().Name.StartsWith("UnityEditor", StringComparison.Ordinal)) continue;
            Type type = assembly.GetType("UnityEditor.Rendering.EditorGraphicsSettings", false);
            PropertyInfo property = type?.GetProperty("batchRendererGroupShaderStrippingMode", BindingFlags.Public | BindingFlags.Static);
            if (property != null && property.CanRead) return property.GetValue(null)?.ToString();
        }
        return null;
    }

    // ------------------------------------------------------------------ baked occlusion

#pragma warning disable CS0618 // Baked occlusion is deprecated from Unity 6000.7; it still works and is kept for older projects.
    // Numeric values, so the deprecated enum names are not needed: OccluderStatic = 2, OccludeeStatic = 16.
    const StaticEditorFlags OccluderFlag = (StaticEditorFlags)2;
    const StaticEditorFlags OccludeeFlag = (StaticEditorFlags)16;

    void DrawBakedOcclusionSection()
    {
        EditorGUILayout.LabelField("Baked occlusion culling (older method)", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox(
            "Bakes what can be seen from where for objects that never move. Unity marks it deprecated from 6000.7 in " +
            "favour of GPU occlusion culling; use it only where GPU occlusion cannot run. Mark big solid objects " +
            "(walls, rocks, buildings) as occluders, then bake. Each camera also needs Occlusion Culling on " +
            "(the game's Graphics ▸ Occlusion Culling setting does that for the main camera).", MessageType.None);

        List<GameObject> roots = TopmostSelected(sceneOnly: true);
        using (new EditorGUI.DisabledScope(roots.Count == 0))
        {
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button(new GUIContent("Occluder + Occludee", "Hides others and can be hidden: walls, floors, rocks.")))
                SetOcclusionFlags(roots, OccluderFlag | OccludeeFlag);
            if (GUILayout.Button(new GUIContent("Occludee Only", "Can be hidden but hides nothing: small props, glass.")))
                SetOcclusionFlags(roots, OccludeeFlag);
            if (GUILayout.Button("Clear Flags"))
                SetOcclusionFlags(roots, 0);
            EditorGUILayout.EndHorizontal();
        }
        EditorGUILayout.LabelField(roots.Count == 0 ? "Select scene objects to set their flags (children included)." : "Applies to the selected objects and their children with renderers.", EditorStyles.wordWrappedMiniLabel);

        EditorGUI.BeginChangeCheck();
        float occluder = EditorGUILayout.FloatField(new GUIContent("Smallest occluder (m)", "Objects smaller than this hide nothing."), StaticOcclusionCulling.smallestOccluder);
        float hole = EditorGUILayout.FloatField(new GUIContent("Smallest hole (m)", "Gaps smaller than this count as closed."), StaticOcclusionCulling.smallestHole);
        float backface = EditorGUILayout.Slider(new GUIContent("Backface threshold (%)", "Lower values drop data from inside closed meshes."), StaticOcclusionCulling.backfaceThreshold, 5f, 100f);
        if (EditorGUI.EndChangeCheck())
        {
            StaticOcclusionCulling.smallestOccluder = Mathf.Max(0.01f, occluder);
            StaticOcclusionCulling.smallestHole = Mathf.Max(0.001f, hole);
            StaticOcclusionCulling.backfaceThreshold = backface;
        }

        bool running = StaticOcclusionCulling.isRunning;
        EditorGUILayout.LabelField("Baked data", running ? "Baking..." : StaticOcclusionCulling.umbraDataSize > 0
            ? EditorUtility.FormatBytes(StaticOcclusionCulling.umbraDataSize) : "None");
        EditorGUILayout.BeginHorizontal();
        using (new EditorGUI.DisabledScope(running || EditorApplication.isPlayingOrWillChangePlaymode))
        {
            if (GUILayout.Button("Bake"))
                report = StaticOcclusionCulling.GenerateInBackground() ? "Occlusion bake started for the open scenes." : "The occlusion bake could not start (see the Console).";
            if (GUILayout.Button("Clear"))
            {
                StaticOcclusionCulling.Clear();
                report = "Baked occlusion data cleared.";
            }
        }
        using (new EditorGUI.DisabledScope(!running))
        {
            if (GUILayout.Button("Cancel")) StaticOcclusionCulling.Cancel();
        }
        EditorGUILayout.EndHorizontal();
        if (running) Repaint();
    }

    void SetOcclusionFlags(List<GameObject> roots, StaticEditorFlags flags)
    {
        Undo.IncrementCurrentGroup();
        int undoGroup = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("Set Occlusion Flags");
        int changed = 0;
        var dirty = new HashSet<string>(StringComparer.Ordinal);
        foreach (GameObject root in roots)
        {
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            {
                GameObject go = r.gameObject;
                StaticEditorFlags old = GameObjectUtility.GetStaticEditorFlags(go);
                StaticEditorFlags next = (old & ~(OccluderFlag | OccludeeFlag)) | flags;
                if (next == old) continue;
                Undo.RecordObject(go, "Set Occlusion Flags");
                GameObjectUtility.SetStaticEditorFlags(go, next);
                changed++;
                if (go.scene.IsValid() && dirty.Add(go.scene.path)) EditorSceneManager.MarkSceneDirty(go.scene);
            }
        }
        Undo.CollapseUndoOperations(undoGroup);
        report = "Occlusion flags changed on " + Plural(changed, "object") + ".";
    }
#pragma warning restore CS0618

    // ================================================================== helpers

    /// <summary>The selected GameObjects whose parents are not selected too.</summary>
    static List<GameObject> TopmostSelected(bool sceneOnly = false)
    {
        GameObject[] selected = Selection.gameObjects;
        var set = new HashSet<Transform>(ReferenceComparer<Transform>.Instance);
        foreach (GameObject go in selected) set.Add(go.transform);
        var result = new List<GameObject>();
        foreach (GameObject go in selected)
        {
            if (sceneOnly && EditorUtility.IsPersistent(go)) continue;
            bool nested = false;
            for (Transform p = go.transform.parent; p != null; p = p.parent)
            {
                if (set.Contains(p))
                {
                    nested = true;
                    break;
                }
            }
            if (!nested) result.Add(go);
        }
        return result;
    }

    static void EnsureFolder(string folder)
    {
        if (AssetDatabase.IsValidFolder(folder)) return;
        string parent = Path.GetDirectoryName(folder)?.Replace('\\', '/');
        if (!string.IsNullOrEmpty(parent) && !AssetDatabase.IsValidFolder(parent)) EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
    }

    static string Plural(int count, string noun) =>
        count.ToString("N0", CultureInfo.InvariantCulture) + " " + noun + (count == 1 ? "" : "s");
}
#endif
