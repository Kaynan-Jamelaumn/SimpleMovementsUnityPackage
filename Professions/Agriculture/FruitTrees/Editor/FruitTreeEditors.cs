#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// The tools of the fruit trees and berry bushes: trees made by the Low Poly Tree Generator get their growth rules
/// (<see cref="FruitTree"/>) by themselves; the menu gives them to trees that have none yet, makes the fruit items (the
/// item, its model with its Item Pickable, its picture) and shows the settings.
/// </summary>
[InitializeOnLoad]
public static class FruitTreeEditors
{
    private const string Menu = SMMenu.Agriculture + "Fruit Trees/";
    /// <summary>Where new fruit items go, inside Resources/SimpleMovements.</summary>
    public const string ItemFolder = SMAssets.AgricultureItems + "/Fruit";

    static FruitTreeEditors() => LowPolyTreeGenerator.FruitTreeMade += LetGrow;

    /// <summary>Gives a tree or bush its growth rules, if its fruit are some that grow. True when it had none.</summary>
    public static bool Prepare(GameObject tree)
    {
        if (tree == null || !tree.TryGetComponent(out LowPolyTreeFruit fruit) || tree.GetComponent<FruitTree>() != null || FruitTreeSettings.Instance.CropOf(fruit.Kind) == null)
            return false;
        tree.AddComponent<FruitTree>();
        return true;
    }

    private static void LetGrow(GameObject tree) => Prepare(tree);

    // ------------------------------------------------------------------ the menu

    [MenuItem(Menu + "Let Selected Trees Bear Fruit", false, SMMenu.Order.Agriculture + 60)]
    private static void PrepareMenu()
    {
        int made = 0, had = 0;
        foreach (Object selected in Selection.objects)
            foreach (GameObject tree in TreesIn(selected))
            {
                if (tree.GetComponent<FruitTree>() != null)
                {
                    had++;
                    continue;
                }
                if (AssetDatabase.Contains(tree))
                {
                    string path = AssetDatabase.GetAssetPath(tree);
                    GameObject root = PrefabUtility.LoadPrefabContents(path);
                    try
                    {
                        if (Prepare(root))
                        {
                            PrefabUtility.SaveAsPrefabAsset(root, path);
                            made++;
                        }
                    }
                    finally
                    {
                        PrefabUtility.UnloadPrefabContents(root);
                    }
                }
                else if (FruitTreeSettings.Instance.CropOf(tree.GetComponent<LowPolyTreeFruit>().Kind) != null)
                {
                    Undo.AddComponent<FruitTree>(tree);
                    made++;
                }
            }
        AssetDatabase.SaveAssets();
        EditorUtility.DisplayDialog("Fruit Trees", made > 0 ? $"{made} tree(s) and bush(es) bear fruit now." + (had > 0 ? $" {had} already did." : "")
            : had > 0 ? "They already bear fruit." : "Select fruit trees or berry bushes of the Low Poly Tree Generator (or their folder): they have a Low Poly Tree Fruit.", "OK");
    }

    /// <summary>The fruit trees of a selected object: itself, a prefab, or every prefab of a folder.</summary>
    private static IEnumerable<GameObject> TreesIn(Object selected)
    {
        if (selected is GameObject go)
        {
            foreach (LowPolyTreeFruit f in go.GetComponentsInChildren<LowPolyTreeFruit>(true))
                if (!AssetDatabase.Contains(go) || f.gameObject == go)
                    yield return f.gameObject;
            yield break;
        }
        string folder = AssetDatabase.GetAssetPath(selected);
        if (!AssetDatabase.IsValidFolder(folder))
            yield break;
        foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { folder }))
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid));
            if (prefab != null && prefab.GetComponent<LowPolyTreeFruit>() != null)
                yield return prefab;
        }
    }

    [MenuItem(Menu + "Make Fruit Items", false, SMMenu.Order.Agriculture + 61)]
    private static void ItemsMenu()
    {
        FruitTreeSettings settings = ProjectSettings();
        int made = MakeItems(settings);
        EditorUtility.DisplayDialog("Fruit Trees", made > 0
            ? $"{made} fruit item(s) made in {SMAssets.FolderPath(ItemFolder)} and entered in the Fruit Tree Settings: each with its model, which can be picked up from the ground, and its picture."
            : "Every fruit already has its item (see the Fruit Tree Settings).", "OK");
        SMEditorGUI.Show(settings);
    }

    [MenuItem(Menu + "Settings", false, SMMenu.Order.Agriculture + 62)]
    private static void SettingsMenu() => SMEditorGUI.Show(ProjectSettings());

    [MenuItem(SMMenu.Databases + "Fruit Tree Settings", false, SMMenu.Order.Databases + 65)]
    private static void MakeSettingsMenu() => SMEditorGUI.Show(ProjectSettings());

    /// <summary>The project's Fruit Tree Settings; made, with every fruit in them, when there are none.</summary>
    public static FruitTreeSettings ProjectSettings()
    {
        FruitTreeSettings found = SMAssetsEditor.Find<FruitTreeSettings>(SMAssets.Settings, FruitTreeSettings.ResourcesName);
        if (found == null)
            found = SMAssetsEditor.FindOrCreate<FruitTreeSettings>(SMAssets.Settings, FruitTreeSettings.ResourcesName, s => s.AddMissing(), false);
        FruitTreeSettings.Override(null);
        return found;
    }

    // ------------------------------------------------------------------ the items

    /// <summary>Makes the items the settings do not have yet. Returns how many.</summary>
    public static int MakeItems(FruitTreeSettings settings)
    {
        int made = 0;
        Undo.RecordObject(settings, "Make Fruit Items");
        settings.AddMissing();
        try
        {
            foreach (FruitEntry entry in settings.fruits)
            {
                if (entry?.crop == null || entry.crop.fruit == TreeFruit.None)
                    continue;
                entry.items ??= new List<ItemSO>();
                int looks = Mathf.Max(1, LowPolyFruitBuilder.Varieties(entry.crop.fruit));
                while (entry.items.Count < looks)
                    entry.items.Add(null);
                for (int variety = 0; variety < looks; variety++)
                {
                    FruitItemData data = FruitItems.Data(entry.crop.fruit, variety);
                    if (entry.items[variety] != null || data == null || data.variety != variety)
                        continue;
                    EditorUtility.DisplayProgressBar("Fruit Trees", data.name, made / (float)FruitItems.All.Count);
                    entry.items[variety] = MakeItem(data);
                    made++;
                }
            }
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }
        EditorUtility.SetDirty(settings);
        AssetDatabase.SaveAssets();
        return made;
    }

    /// <summary>A fruit's item with its model and its picture, as assets (those that are there are made anew, and keep their references).</summary>
    public static FruitItemSO MakeItem(FruitItemData data)
    {
        string name = SMAssetsEditor.CleanFileName(data.name);
        string folder = SMAssetsEditor.Folder(ItemFolder);
        string path = $"{folder}/{name}.asset";
        FruitItemSO item = AssetDatabase.LoadAssetAtPath<FruitItemSO>(path);
        bool isNew = item == null;
        if (isNew)
            item = ScriptableObject.CreateInstance<FruitItemSO>();
        item.Setup(data, MakePicture(data, name), null);
        ((Object)item).name = name;
        if (isNew)
            AssetDatabase.CreateAsset(item, path);
        GameObject model = MakeModel(data, name, item);
        item.Setup(data, item.Icon, model);
        ((Object)item).name = name;
        EditorUtility.SetDirty(item);
        return item;
    }

    private static Sprite MakePicture(FruitItemData data, string name)
    {
        const int side = 256;
        string path = $"{SMAssetsEditor.Folder(ItemFolder + "/Icons")}/{name}.png";
        var texture = new Texture2D(side, side, TextureFormat.RGBA32, false);
        texture.SetPixels32(FruitIcon.Paint(data.fruit, data.variety, side));
        File.WriteAllBytes(path, texture.EncodeToPNG());
        Object.DestroyImmediate(texture);
        AssetDatabase.ImportAsset(path);
        if (AssetImporter.GetAtPath(path) is TextureImporter importer && importer.textureType != TextureImporterType.Sprite)
        {
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.SaveAndReimport();
        }
        return AssetDatabase.LoadAssetAtPath<Sprite>(path);
    }

    /// <summary>The fruit on its own: what lies on the ground, what a hand holds.</summary>
    private static GameObject MakeModel(FruitItemData data, string name, ItemSO item)
    {
        string folder = SMAssetsEditor.Folder(ItemFolder + "/Models");
        var shape = new LowPolyFruitMesh();
        LowPolyFruitBuilder.BuildItem(shape, data.fruit, data.variety);
        string meshPath = $"{folder}/{name} Mesh.asset", path = $"{folder}/{name}.prefab";
        Mesh mesh = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
        bool isNew = mesh == null;
        if (isNew)
            mesh = new Mesh();
        LowPolyTreeFactory.FillFruitMesh(mesh, shape);
        mesh.name = name;
        if (isNew)
            AssetDatabase.CreateAsset(mesh, meshPath);
        else
            EditorUtility.SetDirty(mesh);
        GameObject old = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        GameObject go = old != null ? PrefabUtility.LoadPrefabContents(path) : new GameObject(name);
        try
        {
            Get<MeshFilter>(go).sharedMesh = mesh;
            Get<MeshRenderer>(go).sharedMaterials = LowPolyTreeLookMaker.FruitMaterials();
            BoxCollider box = Get<BoxCollider>(go);
            box.center = mesh.bounds.center;
            box.size = Vector3.Max(mesh.bounds.size, Vector3.one * 0.05f);
            ItemPickable pick = Get<ItemPickable>(go);
            pick.itemScriptableObject = item;
            pick.quantity = 1;
            pick.spinInWorld = false;
            return PrefabUtility.SaveAsPrefabAsset(go, path);
        }
        finally
        {
            if (old != null)
                PrefabUtility.UnloadPrefabContents(go);
            else
                Object.DestroyImmediate(go);
        }
    }

    private static T Get<T>(GameObject go) where T : Component
    {
        // (Not '??': in the Editor a missing component is a null that '??' does not see.)
        T c = go.GetComponent<T>();
        return c != null ? c : go.AddComponent<T>();
    }
}

/// <summary>A fruit tree: what it bears and how, and in Play Mode how its fruit are and what makes them ripen at once.</summary>
[CustomEditor(typeof(FruitTree))]
[CanEditMultipleObjects]
public class FruitTreeEditor : Editor
{
    private static readonly string[] StageNames = { "empty", "in flower", "green", "colouring", "ripe", "overripe", "on the ground" };
    private static readonly Color[] StageColours =
    {
        new Color(0.5f, 0.5f, 0.5f), new Color(0.95f, 0.72f, 0.82f), new Color(0.45f, 0.72f, 0.32f), new Color(0.93f, 0.66f, 0.2f), new Color(0.86f, 0.24f, 0.2f),
        new Color(0.6f, 0.2f, 0.24f), new Color(0.5f, 0.36f, 0.22f),
    };

    public override void OnInspectorGUI()
    {
        var tree = (FruitTree)target;
        if (targets.Length == 1)
            About(tree);
        serializedObject.Update();
        EditorGUILayout.PropertyField(serializedObject.FindProperty("canBePicked"));
        EditorGUILayout.PropertyField(serializedObject.FindProperty("growthSpeed"));
        SerializedProperty own = serializedObject.FindProperty("ownCrop");
        EditorGUILayout.PropertyField(own, SMEditorGUI.Text("A Life Of Its Own", own.tooltip));
        if (own.boolValue && !own.hasMultipleDifferentValues)
            EditorGUILayout.PropertyField(serializedObject.FindProperty("crop"), true);
        EditorGUILayout.PropertyField(serializedObject.FindProperty("number"));
        EditorGUILayout.PropertyField(serializedObject.FindProperty("onPicked"));
        serializedObject.ApplyModifiedProperties();
        if (targets.Length == 1 && Application.isPlaying && tree.isActiveAndEnabled)
            Now(tree);
    }

    private static void About(FruitTree tree)
    {
        FruitCrop crop = tree.Crop;
        if (crop == null)
        {
            SMEditorGUI.Note("Its Low Poly Tree Fruit bears nothing that grows on trees or bushes: this does nothing here.", MessageType.Warning);
            return;
        }
        float speed = Mathf.Max(0.01f, FruitTreeSettings.Instance.Rules.Speed);
        SMEditorGUI.Explain($"<b>{FruitItems.NameOf(tree.Kind, tree.Variety)}</b> on {tree.Count} spots. A picked spot has ripe fruit again after " +
                            $"{crop.RegrowDays / speed:0.#} game days, which hang for {(crop.ripeDays + crop.overripeDays) / speed:0.#}." +
                            (FruitTreeSettings.Instance.followSeasons && !crop.allYear ? " It follows the seasons." : ""));
        if (tree.GetComponent<LowPolyTreeFruit>() is LowPolyTreeFruit f && f.Count == 0)
            SMEditorGUI.Note("It has no spots for fruit: make it again with the Low Poly Tree Generator.", MessageType.Warning);
        if (GUILayout.Button(SMEditorGUI.Text("Settings of All Fruit Trees", "How fast fruit grow, the seasons, reach, and the items.")))
            SMEditorGUI.Show(FruitTreeEditors.ProjectSettings());
        EditorGUILayout.Space(4f);
    }

    private void Now(FruitTree tree)
    {
        EditorGUILayout.Space(6f);
        EditorGUILayout.LabelField("Right Now", EditorStyles.boldLabel);
        var count = new int[StageNames.Length];
        for (int i = 0; i < tree.Count; i++)
            count[(int)tree.StateOf(i).Stage]++;
        for (int s = 0; s < count.Length; s++)
            if (count[s] > 0)
                SMEditorGUI.Bar(EditorGUILayout.GetControlRect(false, 18f), count[s] / (float)Mathf.Max(1, tree.Count), $"{count[s]} {StageNames[s]}", StageColours[s]);
        using (new EditorGUI.DisabledScope(!GameNet.NetAuthority.IsServer))
        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button(SMEditorGUI.Text("6 Hours Later", "Moves the farm clock forward (for every field and tree).")))
                FarmClock.Skip(6.0);
            if (GUILayout.Button(SMEditorGUI.Text("A Day Later", "Moves the farm clock forward (for every field and tree).")))
                FarmClock.Skip(24.0);
            if (GUILayout.Button(SMEditorGUI.Text("Untouched Again", "As if nobody had ever picked or shaken this tree.")))
                FruitBook.Forget(tree.Place);
        }
        Repaint();
    }
}

/// <summary>The Fruit Tree Settings: the default inspector with its checks, and what is missing at the top.</summary>
[CustomEditor(typeof(FruitTreeSettings))]
public class FruitTreeSettingsEditor : Editor
{
    private readonly List<string> problems = new List<string>();

    public override void OnInspectorGUI()
    {
        var settings = (FruitTreeSettings)target;
        if (Event.current.type == EventType.Layout)
        {
            problems.Clear();
            settings.Validate(problems);
        }
        foreach (string p in problems)
            SMEditorGUI.Note(p, MessageType.Warning);
        int missing = FruitCrops.Defaults().Count(c => settings.fruits == null || !settings.fruits.Exists(e => e?.crop != null && e.crop.fruit == c.fruit));
        if (missing > 0 && SMEditorGUI.Note($"{missing} fruit are not in the list: they grow as they are built in.", MessageType.Info, "Add Them", "Puts every fruit into the list, to change it."))
            SMEditorGUI.Change(settings, "Add Fruit", settings.AddMissing);
        int without = settings.fruits?.Sum(e => e?.crop == null || e.crop.fruit == TreeFruit.None ? 0
            : Enumerable.Range(0, Mathf.Max(1, LowPolyFruitBuilder.Varieties(e.crop.fruit))).Count(v => settings.ItemOf(e.crop.fruit, v) == null)) ?? 0;
        if (without > 0 && SMEditorGUI.Note($"{without} fruit have no item of their own: the game makes them.", MessageType.Info, "Make Items", "Makes the item, its model and its picture of each, to change them."))
            FruitTreeEditors.MakeItems(settings);
        EditorGUI.BeginChangeCheck();
        DrawDefaultInspector();
        if (EditorGUI.EndChangeCheck())
            settings.MarkChanged();
    }
}
#endif
