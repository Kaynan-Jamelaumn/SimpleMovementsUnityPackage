#if UNITY_EDITOR
using System.Linq;
using SimpleMovements.Validation;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// Menus of the Preserving Storage (Professions ▸ Harvesting ▸ Create Preserving Storage): a salting barrel, a
/// smokehouse, a drying rack, a brine crock, a cooking pot, an embalming vat, a cold cellar and a freezer, each a chest (a
/// Storage) with its Preserving Storage already set up and a placeholder model to replace with your own art; and a menu that
/// turns the selected chests into preserving ones. The numbers of the presets are starting points - tune them in the
/// Inspector (and the treatments themselves in the Harvest Settings).
/// </summary>
public static class PreservingStorageTools
{

    /// <summary>One kind of place that keeps food: its name, how it keeps (a treatment, or only slower spoiling), its size and slots.</summary>
    public readonly struct Preset
    {
        public readonly string Label;
        public readonly string Treatment;
        public readonly float Spoil;
        public readonly int Batch;
        public readonly float Speed;
        public readonly int Slots;
        public readonly PrimitiveType Shape;
        public readonly Vector3 Size;

        public Preset(string label, string treatment, float spoil, int batch, float speed, int slots, PrimitiveType shape, Vector3 size)
        {
            Label = label;
            Treatment = treatment;
            Spoil = spoil;
            Batch = batch;
            Speed = speed;
            Slots = slots;
            Shape = shape;
            Size = size;
        }
    }

    /// <summary>The presets (starting points, not measurements: a designer tunes them).</summary>
    public static readonly Preset[] Presets =
    {
        new Preset("Salting Barrel", "salted", 1f, 8, 1f, 12, PrimitiveType.Cylinder, new Vector3(0.8f, 1f, 0.8f)),
        new Preset("Smokehouse", "smoked", 1f, 16, 1f, 24, PrimitiveType.Cube, new Vector3(2f, 2.4f, 2f)),
        new Preset("Drying Rack", "dried", 1f, 8, 1f, 12, PrimitiveType.Cube, new Vector3(1.6f, 1.8f, 0.5f)),
        new Preset("Brine Crock", "pickled", 1f, 6, 1f, 8, PrimitiveType.Cylinder, new Vector3(0.6f, 0.6f, 0.6f)),
        new Preset("Cooking Pot", "cooked", 1f, 4, 1f, 6, PrimitiveType.Cylinder, new Vector3(0.7f, 0.5f, 0.7f)),
        new Preset("Embalming Vat", "embalmed", 1f, 6, 1f, 8, PrimitiveType.Cylinder, new Vector3(0.9f, 0.9f, 0.9f)),
        new Preset("Cold Cellar", "", 0.2f, 8, 1f, 24, PrimitiveType.Cube, new Vector3(2f, 1.2f, 1.5f)),
        new Preset("Freezer", "", 0f, 8, 1f, 16, PrimitiveType.Cube, new Vector3(1.2f, 1f, 0.8f)),
    };

    [MenuItem(SMMenu.Harvesting + "Create Preserving Storage/Salting Barrel", false, SMMenu.Order.Harvesting + 20)] private static void SaltingBarrel() => Create(Presets[0]);
    [MenuItem(SMMenu.Harvesting + "Create Preserving Storage/Smokehouse", false, SMMenu.Order.Harvesting + 21)] private static void Smokehouse() => Create(Presets[1]);
    [MenuItem(SMMenu.Harvesting + "Create Preserving Storage/Drying Rack", false, SMMenu.Order.Harvesting + 22)] private static void DryingRack() => Create(Presets[2]);
    [MenuItem(SMMenu.Harvesting + "Create Preserving Storage/Brine Crock", false, SMMenu.Order.Harvesting + 23)] private static void BrineCrock() => Create(Presets[3]);
    [MenuItem(SMMenu.Harvesting + "Create Preserving Storage/Cooking Pot", false, SMMenu.Order.Harvesting + 24)] private static void CookingPot() => Create(Presets[4]);
    [MenuItem(SMMenu.Harvesting + "Create Preserving Storage/Embalming Vat", false, SMMenu.Order.Harvesting + 25)] private static void EmbalmingVat() => Create(Presets[5]);
    [MenuItem(SMMenu.Harvesting + "Create Preserving Storage/Cold Cellar (slows spoiling)", false, SMMenu.Order.Harvesting + 26)] private static void ColdCellar() => Create(Presets[6]);
    [MenuItem(SMMenu.Harvesting + "Create Preserving Storage/Freezer (stops spoiling)", false, SMMenu.Order.Harvesting + 27)] private static void Freezer() => Create(Presets[7]);

    [MenuItem(SMMenu.Harvesting + "Make Selected Chest Preserving", false, SMMenu.Order.Harvesting + 1)]
    private static void MakeSelectedMenu()
    {
        var report = new System.Text.StringBuilder();
        foreach (GameObject go in Selection.gameObjects)
            report.AppendLine(MakePreserving(go));
        if (report.Length == 0)
            report.Append("Select chests (objects with a Storage) in the scene, or their prefabs in the Project window, first.");
        EditorUtility.DisplayDialog("Harvesting", report.ToString().TrimEnd(), "OK");
    }

    [MenuItem(SMMenu.Harvesting + "Make Selected Chest Preserving", true)]
    private static bool MakeSelectedValidate() => Selection.gameObjects.Length > 0;

    // ------------------------------------------------------------------ making one
    /// <summary>
    /// A new preserving place at the Scene view's pivot: a chest of the preset's size and slots (a placeholder cube or cylinder
    /// and a box to interact with) with a Storage and a Preserving Storage set up. Undoable; it is selected.
    /// </summary>
    public static PreservingStorage Create(Preset preset)
    {
        Vector3 at = SceneView.lastActiveSceneView != null ? SceneView.lastActiveSceneView.pivot : Vector3.zero;
        var root = new GameObject(preset.Label);
        Undo.RegisterCreatedObjectUndo(root, "Create " + preset.Label);
        root.transform.position = at;

        var box = root.AddComponent<BoxCollider>();
        box.center = new Vector3(0f, preset.Size.y * 0.5f, 0f);
        box.size = preset.Size;

        GameObject model = GameObject.CreatePrimitive(preset.Shape);
        model.name = "Model (placeholder)";
        Collider c = model.GetComponent<Collider>();
        if (c != null)
            Object.DestroyImmediate(c);
        model.transform.SetParent(root.transform, false);
        model.transform.localPosition = box.center;
        // A Unity cylinder is two metres tall: half the height gives the size asked for.
        model.transform.localScale = preset.Shape == PrimitiveType.Cylinder ? new Vector3(preset.Size.x, preset.Size.y * 0.5f, preset.Size.z) : preset.Size;

        Storage storage = root.AddComponent<Storage>();
        storage.name = preset.Label;
        storage.size = preset.Slots;
        PreservingStorage keeper = root.AddComponent<PreservingStorage>();
        Apply(keeper, preset);

        Selection.activeGameObject = root;
        Debug.Log($"[Harvesting] Created a {preset.Label.ToLowerInvariant()}: " + Describe(keeper, HarvestDatabase.Instance.Settings) +
                  " Replace the placeholder model with your own art; press Play, open it like any chest and put harvested pieces in.", root);
        return keeper;
    }

    /// <summary>Sets the Preserving Storage up as <paramref name="preset"/> says (through the serialized fields, so it is undoable and saved).</summary>
    public static void Apply(PreservingStorage keeper, Preset preset)
    {
        if (keeper == null)
            return;
        var so = new SerializedObject(keeper);
        so.FindProperty("treatment").stringValue = preset.Treatment ?? "";
        so.FindProperty("spoilFactor").floatValue = preset.Spoil;
        so.FindProperty("batchSize").intValue = preset.Batch;
        so.FindProperty("speed").floatValue = preset.Speed;
        so.ApplyModifiedProperties();
    }

    /// <summary>
    /// Adds a Preserving Storage (a salting barrel's set-up) to the chests of <paramref name="go"/>: a scene object or a prefab
    /// asset. Returns what was done, in words.
    /// </summary>
    public static string MakePreserving(GameObject go)
    {
        if (go == null)
            return "";
        string path = AssetDatabase.GetAssetPath(go);
        if (!string.IsNullOrEmpty(path))
        {
            string result = "";
            ValidationUtility.EditPrefab(path, root =>
            {
                result = AddTo(root, false, out bool changed);
                return changed;
            });
            return result;
        }
        return AddTo(go, true, out _);
    }

    private static string AddTo(GameObject root, bool undo, out bool changed)
    {
        changed = false;
        Storage[] chests = root.GetComponentsInChildren<Storage>(true);
        if (chests.Length == 0)
            return $"{root.name}: it has no Storage (a chest); add one first (a Preserving Storage needs it).";
        int added = 0;
        foreach (Storage chest in chests)
        {
            if (chest.GetComponent<PreservingStorage>() != null)
                continue;
            PreservingStorage keeper = undo ? Undo.AddComponent<PreservingStorage>(chest.gameObject) : chest.gameObject.AddComponent<PreservingStorage>();
            Apply(keeper, Presets[0]);
            added++;
            changed = true;
        }
        return added > 0
            ? $"{root.name}: {added} chest(s) now keep food (a salting barrel's set-up; change it in the Preserving Storage)."
            : $"{root.name}: its chest(s) already keep food.";
    }

    // ------------------------------------------------------------------ words
    /// <summary>What a Preserving Storage does under <paramref name="s"/>, in a sentence or two.</summary>
    public static string Describe(PreservingStorage keeper, HarvestSettings s)
    {
        if (keeper == null)
            return "";
        HarvestTreatment t = keeper.TreatmentIn(s);
        string slows = keeper.SpoilFactor >= 0.999 ? "" : keeper.SpoilFactor <= 0.0 ? " What is inside does not spoil." : $" What is inside spoils at {keeper.SpoilFactor:0.##} of the open-air speed.";
        if (t == null)
            return string.IsNullOrWhiteSpace(keeper.Treatment)
                ? "It treats nothing." + (slows.Length > 0 ? slows : " (Set a Spoil Factor below 1 to slow spoiling, or name a Treatment.)")
                : $"The Harvest Settings have no treatment '{keeper.Treatment}': it treats nothing.{slows}";
        string kinds = t.kinds != null && t.kinds.Count > 0 ? string.Join(", ", t.kinds.Select(k => k.ToString().ToLowerInvariant())) : "nothing";
        string run = t.processMinutes <= 0f ? "at once" : $"in {t.processMinutes:0.##} min of real time";
        return $"{t.displayName}: it works on {kinds}; up to {keeper.BatchSize} piece(s) {run}; kept pieces keep about {t.shelfLife:0.##} times longer.{slows}";
    }
}

/// <summary>The Preserving Storage's Inspector: what it does under the project's settings, and a preset menu.</summary>
[CustomEditor(typeof(PreservingStorage))]
[CanEditMultipleObjects]
public class PreservingStorageEditor : Editor
{
    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();
        var keeper = (PreservingStorage)target;
        if (targets.Length == 1)
        {
            HarvestSettings s = HarvestDatabase.Instance.Settings;
            bool unknown = !string.IsNullOrWhiteSpace(keeper.Treatment) && keeper.TreatmentIn(s) == null;
            EditorGUILayout.HelpBox(PreservingStorageTools.Describe(keeper, s), unknown ? MessageType.Warning : MessageType.Info);
            Storage st = keeper.Storage;
            if (st != null && st.size <= 0 && (st.items == null || st.items.Count == 0))
                EditorGUILayout.HelpBox("Its Storage has Size 0: nothing can be put in. Give it slots.", MessageType.Warning);
            if (!s.spoilInInventory)
                EditorGUILayout.HelpBox("Harvest Settings ▸ Spoil In Inventory is off: nothing spoils or is treated outside a carcass.", MessageType.Warning);
        }

        EditorGUILayout.Space(4f);
        Rect r = EditorGUILayout.GetControlRect();
        if (EditorGUI.DropdownButton(r, new GUIContent("Apply Preset"), FocusType.Passive))
        {
            var menu = new GenericMenu();
            foreach (PreservingStorageTools.Preset p in PreservingStorageTools.Presets)
            {
                PreservingStorageTools.Preset preset = p;
                menu.AddItem(new GUIContent(preset.Label), false, () =>
                {
                    foreach (Object o in targets)
                        PreservingStorageTools.Apply((PreservingStorage)o, preset);
                });
            }
            menu.DropDown(r);
        }
    }
}
#endif
