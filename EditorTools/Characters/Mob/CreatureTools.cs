#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

/// <summary>
/// Characters ▸ Mobs ▸ Creatures: the draw style of the creature collection, a line-up of all of them in the open scene, and a
/// check that relinks what lost its mesh, its hit shape or its animation (it also runs by itself after the models are imported
/// and says nothing when all is well).
/// </summary>
public static class CreatureTools
{
    private const string Menu = SMMenu.Mobs + "Creatures/";
    private const string StyleMenu = Menu + "Draw Style/";
    private const int First = SMMenu.Order.Mobs + 40;
    private const string OutlinePass = "SRPDefaultUnlit";

    // ------------------------------------------------------------------ draw style
    [MenuItem(StyleMenu + "Faceted", false, First)]
    private static void Faceted() => SetProjectStyle(CreatureDrawStyle.Faceted);

    [MenuItem(StyleMenu + "Faceted", true)]
    private static bool FacetedMark() => Mark(StyleMenu + "Faceted", CreatureDrawStyle.Faceted);

    [MenuItem(StyleMenu + "Inked", false, First + 1)]
    private static void Inked() => SetProjectStyle(CreatureDrawStyle.Inked);

    [MenuItem(StyleMenu + "Inked", true)]
    private static bool InkedMark() => Mark(StyleMenu + "Inked", CreatureDrawStyle.Inked);

    [MenuItem(StyleMenu + "Dark Ink", false, First + 2)]
    private static void DarkInk() => SetProjectStyle(CreatureDrawStyle.DarkInk);

    [MenuItem(StyleMenu + "Dark Ink", true)]
    private static bool DarkInkMark() => Mark(StyleMenu + "Dark Ink", CreatureDrawStyle.DarkInk);

    private static bool Mark(string item, CreatureDrawStyle style)
    {
        UnityEditor.Menu.SetChecked(item, CreatureStyles.ProjectStyle == style);
        return CreatureStyles.Shared != null;
    }

    /// <summary>
    /// Draws every creature of the project in <paramref name="style"/> from now on (their shared material becomes a copy of the
    /// style's). Creatures with a style of their own (<see cref="CreatureLook.OwnStyle"/>) keep it.
    /// </summary>
    public static void SetProjectStyle(CreatureDrawStyle style)
    {
        Material shared = CreatureStyles.Shared, look = CreatureStyles.MaterialOf(style);
        if (shared == null || look == null)
        {
            Debug.LogError("[Creatures] The creature materials are missing (Characters/Mob/Creatures/Resources/SimpleMovementsCreatures).");
            return;
        }
        Undo.RecordObject(shared, "Creature Draw Style");
        shared.shader = look.shader;
        shared.CopyPropertiesFromMaterial(look);
        shared.shaderKeywords = look.shaderKeywords;
        shared.SetShaderPassEnabled(OutlinePass, look.GetShaderPassEnabled(OutlinePass));
        EditorUtility.SetDirty(shared);
        AssetDatabase.SaveAssetIfDirty(shared);
        SceneView.RepaintAll();
    }

    // ------------------------------------------------------------------ a line-up
    [MenuItem(Menu + "Place All In The Scene", false, First + 20)]
    private static void PlaceAll()
    {
        List<GameObject> prefabs = Prefabs().OrderBy(p => Length(p)).ToList();
        if (prefabs.Count == 0)
            return;
        var row = new GameObject("Creatures");
        Undo.RegisterCreatedObjectUndo(row, "Place Creatures");
        SceneView view = SceneView.lastActiveSceneView;
        if (view != null)
        {
            Vector3 at = view.pivot;
            if (Physics.Raycast(at + Vector3.up * 200f, Vector3.down, out RaycastHit ground, 1000f)) at = ground.point;
            row.transform.position = at;
        }
        // Rows of six, the small ones in front, each with room for its length.
        float z = 0f;
        for (int i = 0; i < prefabs.Count; i += 6)
        {
            List<GameObject> line = prefabs.Skip(i).Take(6).ToList();
            float gap = line.Max(Length) * 0.85f + 0.4f;
            for (int k = 0; k < line.Count; k++)
            {
                var one = (GameObject)PrefabUtility.InstantiatePrefab(line[k], row.transform);
                one.transform.localPosition = new Vector3((k - (line.Count - 1) * 0.5f) * gap, 0f, z);
                one.transform.localRotation = Quaternion.Euler(0f, 145f, 0f);
            }
            z += line.Max(Length) + 1f;
        }
        Selection.activeGameObject = row;
        if (view != null) view.FrameSelected();
    }

    private static float Length(GameObject prefab)
    {
        LODGroup group = prefab.GetComponentInChildren<LODGroup>(true);
        return group != null ? group.size : 1f;
    }

    // ------------------------------------------------------------------ files
    /// <summary>The folder of the creature collection ("Assets/.../Characters/Mob/Creatures"), or null.</summary>
    public static string Folder
    {
        get
        {
            string material = CreatureStyles.Shared != null ? AssetDatabase.GetAssetPath(CreatureStyles.Shared) : "";
            int cut = material.IndexOf("/Resources/", StringComparison.Ordinal);
            return cut > 0 ? material.Substring(0, cut) : null;
        }
    }

    private static IEnumerable<string> PrefabPaths()
    {
        string folder = Folder;
        return folder == null || !AssetDatabase.IsValidFolder(folder + "/Prefabs") ? Enumerable.Empty<string>()
            : AssetDatabase.FindAssets("t:Prefab", new[] { folder + "/Prefabs" }).Select(AssetDatabase.GUIDToAssetPath).OrderBy(p => p, StringComparer.Ordinal);
    }

    /// <summary>The prefab of every creature.</summary>
    public static List<GameObject> Prefabs() =>
        PrefabPaths().Select(AssetDatabase.LoadAssetAtPath<GameObject>).Where(p => p != null && p.GetComponentInChildren<CreatureLook>(true) != null).ToList();

    // ------------------------------------------------------------------ check and repair
    [MenuItem(Menu + "Check And Repair", false, First + 21)]
    private static void CheckMenu()
    {
        var log = new List<string>();
        int found = Prefabs().Count, repaired = Repair(log);
        string text = found == 0 ? "No creature prefabs were found."
            : repaired == 0 && log.Count == 0 ? $"All {found} creatures are complete." : string.Join("\n", log.Take(20)) + (log.Count > 20 ? $"\n... and {log.Count - 20} more" : "");
        if (found == 0 || InjurySettings.Instance.enabled)
        {
            EditorUtility.DisplayDialog("Creatures", text, "OK");
            return;
        }
        // Hits still find the part they land on, and it is still what is harvested; but nothing breaks, bleeds or comes off.
        if (EditorUtility.DisplayDialog("Creatures", text + "\n\nThe injury system is off, so their wings, legs and tails are never broken or cut off. " +
                "Turning it on gives the player injuries too (Injury Settings says to whom it applies).", "Turn it on", "Leave it off"))
        {
            InjurySettings settings = InjuryEditorTools.CreateSettings(false);
            Undo.RecordObject(settings, "Turn Injuries On");
            settings.enabled = true;
            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssetIfDirty(settings);
            Selection.activeObject = settings;
        }
    }

    /// <summary>
    /// Relinks what a creature prefab or its animator lost, by name: its meshes, its hit shapes, the models of its limbs, its
    /// animations; and puts it on a layer characters are on in this project. Returns how many files were changed;
    /// <paramref name="log"/> says what was done and what could not be.
    /// </summary>
    public static int Repair(List<string> log)
    {
        int changed = 0;
        string folder = Folder;
        if (folder == null)
            return 0;
        foreach (string path in PrefabPaths().ToList())
        {
            GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (asset == null || (!Broken(asset) && LayerFor(asset) < 0))
                continue;
            GameObject root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                if (RepairPrefab(root, folder, log))
                {
                    PrefabUtility.SaveAsPrefabAsset(root, path);
                    changed++;
                }
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }
        foreach (GameObject prefab in Prefabs())
        {
            string model = ModelName(prefab);
            var animator = prefab.GetComponentInChildren<Animator>(true);
            if (model != null && animator != null && animator.runtimeAnimatorController is AnimatorController controller && RepairAnimator(controller, $"{folder}/Models/{model}.fbx", log))
                changed++;
        }
        if (changed > 0)
            AssetDatabase.SaveAssets();
        return changed;
    }

    private static bool Broken(GameObject prefab) =>
        prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true).Any(r => r.sharedMesh == null || r.sharedMaterial == null) ||
        prefab.GetComponentsInChildren<MeshCollider>(true).Any(c => c.sharedMesh == null) ||
        prefab.GetComponentsInChildren<Animator>(true).Any(a => a.runtimeAnimatorController == null) ||
        prefab.GetComponentsInChildren<CreatureBody>(true).Any(b => b.Limbs.Any(l => l.model == null));

    /// <summary>The layer characters are on in this project (Combat Settings ▸ Character Layers) when the prefab's is not one of them, else -1.</summary>
    private static int LayerFor(GameObject prefab)
    {
        int layers = CombatSettings.Instance.characterLayers.value;
        if (layers == 0 || (layers & (1 << prefab.layer)) != 0)
            return -1;
        int layer = 0;
        while ((layers & (1 << layer)) == 0) layer++;
        return layer;
    }

    /// <summary>The name of its model file: what stands before "_LOD0" in the names of its meshes.</summary>
    private static string ModelName(GameObject root) =>
        root.GetComponentsInChildren<SkinnedMeshRenderer>(true).Select(r => r.name).Where(n => n.Contains("_LOD")).Select(n => n.Substring(0, n.IndexOf("_LOD", StringComparison.Ordinal))).FirstOrDefault();

    private static Dictionary<string, T> Inside<T>(string path) where T : UnityEngine.Object
    {
        var found = new Dictionary<string, T>(StringComparer.Ordinal);
        foreach (T o in AssetDatabase.LoadAllAssetsAtPath(path).OfType<T>())
            if (!o.name.StartsWith("__preview__", StringComparison.Ordinal)) found[o.name] = o;
        return found;
    }

    private static bool RepairPrefab(GameObject root, string folder, List<string> log)
    {
        string model = ModelName(root);
        if (model == null)
            return false;
        bool changed = false;
        Dictionary<string, Mesh> meshes = Inside<Mesh>($"{folder}/Models/{model}.fbx"), parts = Inside<Mesh>($"{folder}/Models/{model}_Parts.fbx");

        T Find<T>(Dictionary<string, T> from, string name, string what) where T : UnityEngine.Object
        {
            if (from.TryGetValue(name, out T o))
            {
                log.Add($"{root.name}: {what} linked again.");
                changed = true;
                return o;
            }
            log.Add($"{root.name}: {what} is missing and its model has none of that name.");
            return null;
        }

        foreach (SkinnedMeshRenderer r in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (r.sharedMesh == null) r.sharedMesh = Find(meshes, r.name, $"the mesh {r.name}");
            if (r.sharedMaterial == null)
            {
                r.sharedMaterial = CreatureStyles.Shared;
                changed = true;
            }
        }
        foreach (MeshCollider c in root.GetComponentsInChildren<MeshCollider>(true))
            if (c.sharedMesh == null) c.sharedMesh = Find(parts, c.name, $"the hit shape {c.name}");
        foreach (CreatureBody body in root.GetComponentsInChildren<CreatureBody>(true))
            foreach (CreatureBody.Limb limb in body.Limbs)
                if (limb.model == null) body.SetLimbModel(limb.part, Find(parts, "Limb_" + limb.part, $"the model of its {limb.part}"));
        foreach (Animator a in root.GetComponentsInChildren<Animator>(true))
            if (a.runtimeAnimatorController == null)
            {
                a.runtimeAnimatorController = AssetDatabase.LoadAssetAtPath<AnimatorController>($"{folder}/Animators/{root.name}.controller");
                changed |= a.runtimeAnimatorController != null;
                log.Add($"{root.name}: its animator controller {(a.runtimeAnimatorController != null ? "linked again" : "is missing")}.");
            }
        int layer = LayerFor(root);
        if (layer >= 0)
        {
            // Hits and the AI only look at the layers characters are on.
            foreach (Collider c in root.GetComponentsInChildren<Collider>(true)) c.gameObject.layer = layer;
            root.layer = layer;
            log.Add($"{root.name}: put on the layer characters are on ({LayerMask.LayerToName(layer)}).");
            changed = true;
        }
        return changed;
    }

    /// <summary>What each place of the walking blend tree plays (the state itself plays the clip of its name).</summary>
    private static readonly string[] Steps = { "Idle", "Walk", "Run", "WalkBack", "WalkBack", "StrafeLeft", "StrafeLeft", "StrafeRight", "StrafeRight" };

    private static bool RepairAnimator(AnimatorController controller, string modelPath, List<string> log)
    {
        Dictionary<string, AnimationClip> clips = null;
        bool changed = false;
        AnimationClip Clip(string name)
        {
            clips ??= Inside<AnimationClip>(modelPath);
            if (!clips.TryGetValue(name, out AnimationClip clip))
            {
                log.Add($"{controller.name}: the animation {name} is missing.");
                return null;
            }
            log.Add($"{controller.name}: the animation {name} linked again.");
            changed = true;
            return clip;
        }
        foreach (AnimatorControllerLayer layer in controller.layers)
            foreach (ChildAnimatorState child in layer.stateMachine.states)
            {
                AnimatorState state = child.state;
                if (state == null || state.name == "Still")
                    continue;
                if (state.motion is BlendTree tree)
                {
                    ChildMotion[] steps = tree.children;
                    bool any = false;
                    for (int i = 0; i < steps.Length && i < Steps.Length; i++)
                        if (steps[i].motion == null)
                        {
                            steps[i].motion = Clip(Steps[i]);
                            any |= steps[i].motion != null;
                        }
                    if (any) tree.children = steps;
                }
                else if (state.motion == null)
                    state.motion = Clip(state.name == "Dodge" ? "StrafeRight" : state.name);
            }
        if (changed) EditorUtility.SetDirty(controller);
        return changed;
    }

    /// <summary>After the models are imported: anything that did not find its part of them is linked again, once.</summary>
    private sealed class AfterImport : AssetPostprocessor
    {
        private static bool waiting;

        private static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            if (waiting || !imported.Any(p => p.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase) && Path.GetDirectoryName(p).Replace('\\', '/').EndsWith("Mob/Creatures/Models", StringComparison.Ordinal)))
                return;
            waiting = true;
            EditorApplication.delayCall += () =>
            {
                waiting = false;
                var log = new List<string>();
                int repaired = Repair(log);
                if (repaired > 0 || log.Count > 0)
                    Debug.Log($"[Creatures] {repaired} file(s) relinked after the import:\n" + string.Join("\n", log));
            };
        }
    }
}

/// <summary>Shows what a creature is drawn with while the game plays.</summary>
[CustomEditor(typeof(CreatureLod)), CanEditMultipleObjects]
public class CreatureLodEditor : Editor
{
    public override bool RequiresConstantRepaint() => Application.isPlaying;

    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();
        if (!Application.isPlaying)
            return;
        EditorGUILayout.Space();
        foreach (UnityEngine.Object t in targets)
        {
            var lod = (CreatureLod)t;
            string level = lod.Level < 0 ? "too far away to be drawn" : $"level {lod.Level}, {lod.Triangles:N0} triangles";
            EditorGUILayout.HelpBox($"{lod.transform.root.name}: {level}. {(lod.IsHidden ? "Hidden from the camera." : $"{lod.SeenShare:P0} of it was seen lately.")}", MessageType.None);
        }
    }
}

/// <summary>Saves a creature's special attack as an asset, to edit all of it.</summary>
[CustomEditor(typeof(CreatureSpecialAttack))]
public class CreatureSpecialAttackEditor : Editor
{
    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();
        var attack = (CreatureSpecialAttack)target;
        if (Application.isPlaying || attack.Kind == CreatureSpecial.None || serializedObject.FindProperty("asset").objectReferenceValue != null)
            return;
        EditorGUILayout.Space();
        EditorGUILayout.BeginHorizontal(EditorStyles.helpBox);
        EditorGUILayout.LabelField("Made from these numbers when the game starts. As an asset its shape, effects, animation and AI hints can be edited, " +
                                   "and players can be allowed to absorb it.", EditorStyles.wordWrappedMiniLabel);
        if (GUILayout.Button("Make It An Asset", GUILayout.Width(118), GUILayout.MinHeight(30)))
        {
            serializedObject.ApplyModifiedProperties();
            MakeAsset(attack);
            GUIUtility.ExitGUI();
        }
        EditorGUILayout.EndHorizontal();
    }

    /// <summary>Saves the attack in the folder of its mob type and uses it from there.</summary>
    public static AbilityDefinition MakeAsset(CreatureSpecialAttack attack)
    {
        Mob mob = attack.GetComponent<Mob>();
        string type = mob != null && !string.IsNullOrEmpty(mob.type) ? mob.type : attack.name;
        AbilityDefinition d = attack.Make();
        string path = AssetDatabase.GenerateUniqueAssetPath($"{SMAssetsEditor.MobFolder(type)}/{type} {d.name}.asset");
        AssetDatabase.CreateAsset(d, path);
        d.SetId(AssetDatabase.AssetPathToGUID(path));
        EditorUtility.SetDirty(d);
        var so = new SerializedObject(attack);
        so.FindProperty("asset").objectReferenceValue = d;
        so.ApplyModifiedProperties();
        AssetDatabase.SaveAssets();
        EditorGUIUtility.PingObject(d);
        return d;
    }
}
#endif
