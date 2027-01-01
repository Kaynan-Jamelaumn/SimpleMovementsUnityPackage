#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// The low poly tree tools' Create Showcase Scene: a new scene with every generated tree laid out in rows (one species
/// per row, the small ones in front) on a ground plane, and a camera to fly round them and click them
/// (<see cref="LowPolyTreeShowcase"/>) - the quickest way to look the trees over and try their colliders. The scene is
/// left unsaved: save it where you like, or close it.
/// </summary>
public static class LowPolyTreeShowcaseScene
{
    [MenuItem(LowPolyTreeEditorSetup.Menu + "Showcase Scene/Comic Trees", false, LowPolyTreeEditorSetup.MenuPriority + 5)]
    public static void CreateComic() => CreateInLook(TreeLook.Comic);

    [MenuItem(LowPolyTreeEditorSetup.Menu + "Showcase Scene/Anime Trees", false, LowPolyTreeEditorSetup.MenuPriority + 6)]
    public static void CreateAnime() => CreateInLook(TreeLook.Anime);

    /// <summary>The same scene with the trees' copies in another look.</summary>
    private static void CreateInLook(TreeLook look)
    {
        string folder = LowPolyTreeGenerator.LastFolder;
        List<GameObject> prefabs = FindTrees(folder, look);
        if (prefabs.Count == 0)
            EditorUtility.DisplayDialog("Low poly trees", $"There are no {look} trees in {folder} yet: select trees (or their folder) and use Make {look} Copies of Selected Trees.", "OK");
        else if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            Create(prefabs);
    }

    [MenuItem(LowPolyTreeEditorSetup.Menu + "Create Showcase Scene", false, LowPolyTreeEditorSetup.MenuPriority + 2)]
    public static void CreateFromMenu()
    {
        string folder = LowPolyTreeGenerator.LastFolder;
        List<GameObject> prefabs = FindTrees(folder);
        if (prefabs.Count == 0)
        {
            if (!EditorUtility.DisplayDialog("Low poly trees",
                    "There are no tree prefabs in " + folder + " yet. Generate the default set (" + LowPolyTreeCatalog.DefaultCount +
                    " prefabs) there first?", "Generate", "Cancel"))
                return;
            prefabs = LowPolyTreeGenerator.Generate(new LowPolyTreeGenerator.Options { Folder = folder }).Prefabs;
        }
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            return;
        Create(prefabs);
    }

    /// <summary>Opens a new scene showing <paramref name="prefabs"/> (the open scene is replaced).</summary>
    public static Scene Create(IList<GameObject> prefabs)
    {
        Scene scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
        var root = new GameObject("Low Poly Trees");
        Bounds area = Place(prefabs, root.transform);

        GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
        ground.name = "Ground";
        ground.transform.position = new Vector3(area.center.x, 0f, area.center.z);
        // A plane is 10 m across; leave a margin round the trees.
        ground.transform.localScale = new Vector3(area.size.x / 10f + 4f, 1f, area.size.z / 10f + 4f);
        var groundMaterial = new Material(LowPolyTreeFactory.LitShader()) { name = "Showcase Ground" };
        foreach (string property in new[] { "_BaseColor", "_Color" })
            if (groundMaterial.HasProperty(property))
                groundMaterial.SetColor(property, new Color(0.45f, 0.58f, 0.32f));
        ground.GetComponent<MeshRenderer>().sharedMaterial = groundMaterial;

        Camera camera = Camera.main;
        if (camera == null)
        {
            var go = new GameObject("Main Camera") { tag = "MainCamera" };
            camera = go.AddComponent<Camera>();
        }
        // In front of the first row, looking along the rows.
        camera.transform.position = new Vector3(area.center.x, 7f, area.min.z - 16f);
        camera.transform.LookAt(new Vector3(area.center.x, 2.5f, area.min.z + 12f));
        camera.farClipPlane = Mathf.Max(camera.farClipPlane, area.size.magnitude * 2f + 100f);
        if (camera.GetComponent<LowPolyTreeShowcase>() == null)
            camera.gameObject.AddComponent<LowPolyTreeShowcase>();

        Selection.activeGameObject = camera.gameObject;
        return scene;
    }

    /// <summary>
    /// Puts an instance of every prefab under <paramref name="parent"/>, in rows along x: one row per species, the
    /// smallest species in front (towards -z) so the tall ones behind stay in view, each tree as wide as its mesh plus
    /// <paramref name="gap"/> (less between small plants: a gap of about half their height). Returns the box the trees
    /// take up.
    /// </summary>
    public static Bounds Place(IList<GameObject> prefabs, Transform parent, float gap = 2f)
    {
        var rows = new Dictionary<int, List<GameObject>>();
        var heights = new Dictionary<int, float>();
        foreach (GameObject prefab in prefabs)
        {
            if (prefab == null)
                continue;
            LowPolyTree info = prefab.GetComponent<LowPolyTree>();
            int key = info != null ? (int)info.Species : -1;
            if (!rows.TryGetValue(key, out List<GameObject> row))
            {
                rows[key] = row = new List<GameObject>();
                heights[key] = 0f;
            }
            row.Add(prefab);
            heights[key] = Mathf.Max(heights[key], MeshBounds(prefab).size.y);
        }
        var order = new List<int>(rows.Keys);
        order.Sort((a, b) => heights[a].CompareTo(heights[b]));

        var area = new Bounds(Vector3.zero, Vector3.zero);
        bool first = true;
        float z = 0f;
        foreach (int key in order)
        {
            List<GameObject> row = rows[key];
            float space = Mathf.Clamp(heights[key] * 0.5f, 0.4f, gap);
            float width = 0f, depth = 0f;
            foreach (GameObject prefab in row)
            {
                Bounds b = MeshBounds(prefab);
                width += b.size.x + space;
                depth = Mathf.Max(depth, b.size.z);
            }
            float x = -width * 0.5f;
            foreach (GameObject prefab in row)
            {
                Bounds b = MeshBounds(prefab);
                var tree = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
                tree.transform.position = new Vector3(x + space * 0.5f - b.min.x, 0f, z + depth * 0.5f - b.center.z);
                x += b.size.x + space;
                var placed = new Bounds(tree.transform.position + b.center, b.size);
                if (first)
                    area = placed;
                else
                    area.Encapsulate(placed);
                first = false;
            }
            z += depth + space * 2f;
        }
        return area;
    }

    /// <summary>The tree prefabs (with a <see cref="LowPolyTree"/>) in a folder, in one look, by species, foliage and name.</summary>
    public static List<GameObject> FindTrees(string folder, TreeLook look = TreeLook.Classic)
    {
        var list = new List<GameObject>();
        if (string.IsNullOrEmpty(folder) || !AssetDatabase.IsValidFolder(folder))
            return list;
        foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { folder }))
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid));
            if (prefab != null && prefab.GetComponent<LowPolyTree>() != null && (prefab.TryGetComponent(out LowPolyTreeInk ink) ? ink.Look : TreeLook.Classic) == look)
                list.Add(prefab);
        }
        list.Sort((a, b) =>
        {
            LowPolyTree x = a.GetComponent<LowPolyTree>(), y = b.GetComponent<LowPolyTree>();
            int bySpecies = x.Species.CompareTo(y.Species);
            if (bySpecies != 0)
                return bySpecies;
            int byFoliage = x.Foliage.CompareTo(y.Foliage);
            return byFoliage != 0 ? byFoliage : string.CompareOrdinal(a.name, b.name);
        });
        return list;
    }

    /// <summary>
    /// The box a prefab takes up: its mesh's and the ripe fruit's it shows (all there is of a herb-sized mushroom, whose
    /// own mesh is empty), a metre cube on the ground when it has neither.
    /// </summary>
    private static Bounds MeshBounds(GameObject prefab)
    {
        bool any = false;
        var bounds = new Bounds(Vector3.up * 0.5f, Vector3.one);
        MeshFilter filter = prefab.GetComponent<MeshFilter>();
        if (filter != null && filter.sharedMesh != null && filter.sharedMesh.vertexCount > 0)
        {
            bounds = filter.sharedMesh.bounds;
            any = true;
        }
        Transform fruit = prefab.transform.Find(LowPolyTreeFruit.FruitChildName);
        MeshFilter fruitFilter = fruit != null ? fruit.GetComponent<MeshFilter>() : null;
        if (fruitFilter != null && fruitFilter.sharedMesh != null && fruitFilter.sharedMesh.vertexCount > 0)
        {
            Bounds shown = fruitFilter.sharedMesh.bounds;
            shown.center += fruit.localPosition;
            if (any)
                bounds.Encapsulate(shown);
            else
                bounds = shown;
        }
        return bounds;
    }
}
#endif
