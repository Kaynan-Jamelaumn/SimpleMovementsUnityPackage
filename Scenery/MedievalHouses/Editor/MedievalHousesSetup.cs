using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// The Medieval Houses pack's menu (World ▸ Medieval Houses) and what it looks after by itself: its materials use the shader
/// of the project's render pipeline (URP or Built-in), and its prefabs have their meshes.
/// </summary>
[InitializeOnLoad]
public static class MedievalHousesSetup
{
    private const string LookedKey = "MedievalHouses.Looked";
    private const string UrpLit = "Universal Render Pipeline/Lit";
    private const string BuiltInLit = "Standard";

    static MedievalHousesSetup() => EditorApplication.delayCall += LookOnce;

    /// <summary>Once in each editor session: puts right what a freshly copied pack may need.</summary>
    private static void LookOnce()
    {
        if (SessionState.GetBool(LookedKey, false)) return;
        if (EditorApplication.isCompiling || EditorApplication.isUpdating)
        {
            EditorApplication.delayCall += LookOnce;
            return;
        }
        SessionState.SetBool(LookedKey, true);
        if (Folder() == null) return;
        MatchMaterials();
        string first = Paths("Prefabs", "Prefab").FirstOrDefault(); // one tells: the same import numbered the meshes of all
        GameObject prefab = first == null ? null : AssetDatabase.LoadAssetAtPath<GameObject>(first);
        if (prefab != null && MissesMeshes(prefab)) RepairLinks();
    }

    // ------------------------------------------------------------------ where the pack is
    /// <summary>The pack's folder, wherever it was copied to ("Assets/MedievalHouses"), or null.</summary>
    public static string Folder()
    {
        foreach (string guid in AssetDatabase.FindAssets(nameof(MedievalHousesSetup) + " t:MonoScript"))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (Path.GetFileNameWithoutExtension(path) != nameof(MedievalHousesSetup)) continue;
            string editor = Path.GetDirectoryName(path);
            return Path.GetDirectoryName(editor)?.Replace('\\', '/');
        }
        return null;
    }

    private static IEnumerable<string> Paths(string subfolder, string type)
    {
        string folder = Folder() + "/" + subfolder;
        if (!AssetDatabase.IsValidFolder(folder)) return Enumerable.Empty<string>();
        return AssetDatabase.FindAssets("t:" + type, new[] { folder }).Select(guid => AssetDatabase.GUIDToAssetPath(guid)).OrderBy(p => p, System.StringComparer.Ordinal);
    }

    private static IEnumerable<T> All<T>(string subfolder, string type) where T : Object =>
        Paths(subfolder, type).Select(p => AssetDatabase.LoadAssetAtPath<T>(p)).Where(a => a != null);

    /// <summary>The pack's roof materials.</summary>
    public static List<Material> Roofs() => Named("Roof_");

    /// <summary>The pack's materials for walls: plaster, bricks, stone, boards, shingles and woven twigs.</summary>
    public static List<Material> Walls() => Named("Plaster_", "Fade_", "Bricks_", "StoneBlocks_", "Rubble_", "Siding_", "UprightBoards_", "Boards_", "Shingles_", "Wattle_");

    /// <summary>The pack's materials whose names begin like that, one kind after the other.</summary>
    private static List<Material> Named(params string[] kinds)
    {
        if (Folder() == null) return new List<Material>();
        List<Material> all = All<Material>("Materials", "Material").ToList();
        return kinds.SelectMany(kind => all.Where(m => m.name.StartsWith(kind))).ToList();
    }

    private static List<GameObject> Prefabs()
    {
        List<GameObject> all = All<GameObject>("Prefabs", "Prefab").ToList();
        all.Sort((a, b) => EditorUtility.NaturalCompare(a.name, b.name)); // (MH100 comes after MH99)
        return all;
    }

    // ------------------------------------------------------------------ materials
    [MenuItem(SMMenu.MedievalHouses + "Match Materials To The Render Pipeline", false, SMMenu.Order.MedievalHouses + 20)]
    private static void MatchMaterialsMenu() =>
        Debug.Log($"[Medieval Houses] {MatchMaterials()} materials changed to the shader of this project's render pipeline.");

    /// <summary>Gives the pack's materials the shader of the project's render pipeline. Returns how many it changed.</summary>
    private static int MatchMaterials()
    {
        RenderPipelineAsset pipeline = GraphicsSettings.currentRenderPipeline;
        bool builtIn = pipeline == null;
        if (!builtIn && !pipeline.GetType().Name.StartsWith("Universal")) return 0; // another pipeline has its own converter
        Shader lit = Shader.Find(builtIn ? BuiltInLit : UrpLit);
        if (lit == null) return 0;
        int changed = 0;
        foreach (Material m in All<Material>("Materials", "Material"))
        {
            string now = m.shader != null ? m.shader.name : "";
            // Only the pack's own two shaders (or a missing one) are changed: a shader you chose yourself stays.
            if (m.shader == lit || (now != UrpLit && now != BuiltInLit && now != "Hidden/InternalErrorShader" && now != "")) continue;
            int queue = m.renderQueue;
            bool glass = queue >= (int)RenderQueue.Transparent;
            m.shader = lit; // colours, textures and smoothness are stored under both shaders' names
            Transparency(m, glass, builtIn);
            m.renderQueue = glass ? (int)RenderQueue.Transparent : -1;
            EditorUtility.SetDirty(m);
            changed++;
        }
        if (changed > 0) AssetDatabase.SaveAssets();
        return changed;
    }

    private static void Transparency(Material m, bool glass, bool builtIn)
    {
        m.SetOverrideTag("RenderType", glass ? "Transparent" : "");
        Set(m, "_Surface", glass ? 1f : 0f);
        Set(m, "_Mode", glass ? 3f : 0f);
        Set(m, "_SrcBlend", (float)(!glass ? BlendMode.One : builtIn ? BlendMode.One : BlendMode.SrcAlpha));
        Set(m, "_DstBlend", (float)(glass ? BlendMode.OneMinusSrcAlpha : BlendMode.Zero));
        Set(m, "_ZWrite", glass ? 0f : 1f);
        Keyword(m, "_SURFACE_TYPE_TRANSPARENT", glass && !builtIn);
        Keyword(m, "_ALPHAPREMULTIPLY_ON", glass && builtIn);
    }

    private static void Set(Material m, string property, float value)
    {
        if (m.HasProperty(property)) m.SetFloat(property, value);
    }

    private static void Keyword(Material m, string keyword, bool on)
    {
        if (on) m.EnableKeyword(keyword);
        else m.DisableKeyword(keyword);
    }

    // ------------------------------------------------------------------ links
    /// <summary>
    /// The prefabs name their meshes the way Unity numbers what it imports from a model. Should an import have numbered
    /// them differently, this finds every mesh again by its name (Editor/Links.txt says which).
    /// </summary>
    [MenuItem(SMMenu.MedievalHouses + "Repair Missing Meshes", false, SMMenu.Order.MedievalHouses + 21)]
    private static void RepairLinksMenu() => Debug.Log($"[Medieval Houses] {RepairLinks()} missing meshes put back.");

    private static bool MissesMeshes(GameObject prefab) =>
        prefab.GetComponentsInChildren<MeshFilter>(true).Any(f => f.sharedMesh == null) || prefab.GetComponentsInChildren<MeshCollider>(true).Any(c => c.sharedMesh == null);

    private static int RepairLinks()
    {
        string folder = Folder();
        TextAsset links = folder == null ? null : AssetDatabase.LoadAssetAtPath<TextAsset>(folder + "/Editor/Links.txt");
        if (links == null) return 0;
        var meshes = new Dictionary<string, Mesh>();
        int repaired = 0;
        // prefab | path of the object in it | model | mesh
        foreach (IGrouping<string, string[]> lines in links.text.Split('\n').Select(l => l.Trim().Split('|')).Where(p => p.Length == 4).GroupBy(p => p[0]))
        {
            string path = folder + "/" + lines.Key;
            GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (asset == null || !MissesMeshes(asset)) continue;
            GameObject root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                int before = repaired;
                foreach (string[] line in lines)
                {
                    Transform at = line[1] == "" ? root.transform : root.transform.Find(line[1]);
                    Mesh mesh = MeshNamed(folder + "/" + line[2], line[3], meshes);
                    if (at == null || mesh == null) continue;
                    if (at.TryGetComponent(out MeshFilter filter) && filter.sharedMesh == null)
                    {
                        filter.sharedMesh = mesh;
                        repaired++;
                    }
                    if (at.TryGetComponent(out MeshCollider collider) && collider.sharedMesh == null)
                    {
                        collider.sharedMesh = mesh;
                        repaired++;
                    }
                }
                if (repaired > before) PrefabUtility.SaveAsPrefabAsset(root, path);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }
        if (repaired > 0) Debug.Log($"[Medieval Houses] {repaired} missing meshes put back by their names.");
        return repaired;
    }

    private static Mesh MeshNamed(string model, string name, Dictionary<string, Mesh> known)
    {
        if (known.TryGetValue(model + "|" + name, out Mesh mesh)) return mesh;
        foreach (Mesh m in AssetDatabase.LoadAllAssetsAtPath(model).OfType<Mesh>())
            known[model + "|" + m.name] = m;
        return known.TryGetValue(model + "|" + name, out mesh) ? mesh : null;
    }

    // ------------------------------------------------------------------ a look at all of them
    [MenuItem(SMMenu.MedievalHouses + "Place One Of Each In The Scene", false, SMMenu.Order.MedievalHouses)]
    private static void PlaceAllMenu() => PlaceAll(false);

    [MenuItem(SMMenu.MedievalHouses + "Place One Of Each In The Scene (Closed Versions)", false, SMMenu.Order.MedievalHouses + 1)]
    private static void PlaceAllClosedMenu() => PlaceAll(true);

    private static void PlaceAll(bool closed)
    {
        const float gap = 6f;
        List<GameObject> prefabs = Prefabs().Where(p => p.name.EndsWith("_Closed") == closed).ToList();
        if (prefabs.Count == 0) return;
        int columns = Mathf.CeilToInt(Mathf.Sqrt(prefabs.Count));
        var parent = new GameObject(closed ? "Medieval Houses (Closed)" : "Medieval Houses");
        Undo.RegisterCreatedObjectUndo(parent, "Place Houses");
        float z = 0f;
        for (int i = 0; i < prefabs.Count; i += columns)
        {
            float x = 0f, deepest = 0f;
            foreach (GameObject prefab in prefabs.Skip(i).Take(columns))
            {
                var house = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent.transform);
                Bounds b = SizeOf(house);
                house.transform.localPosition = new Vector3(x - b.min.x, 0f, z - b.min.z);
                x += b.size.x + gap;
                deepest = Mathf.Max(deepest, b.size.z);
            }
            z += deepest + gap * 2f;
        }
        Selection.activeGameObject = parent;
        if (SceneView.lastActiveSceneView != null) SceneView.lastActiveSceneView.FrameSelected();
    }

    private static Bounds SizeOf(GameObject house)
    {
        Renderer[] all = house.GetComponentsInChildren<Renderer>();
        if (all.Length == 0) return new Bounds(Vector3.zero, Vector3.one * 10f);
        Bounds b = all[0].bounds;
        foreach (Renderer r in all) b.Encapsulate(r.bounds);
        return b;
    }
}
