#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// Makes comic and anime copies of low poly trees (<see cref="LowPolyTreeLooks"/>), and keeps what they share:
/// <code>
/// &lt;folder&gt;/                              (the folder of the tree's own Meshes folder)
///   Comic/Oak_01 Comic.prefab ...        the same tree, colliders, seasons and fruit, with the look's material and ink lines
///   Anime/Oak_01 Anime.prefab ...
///   Meshes/Ink/Oak_01 Ink.asset ...      the mesh the lines are drawn with (both looks use it)
///   Meshes/Fruit/AppleTree_01 Fruit.asset   the ripe fruit the prefab shows in the editor
///   LowPolyTreePalette Comic.png, LowPolyTrees Comic.mat, LowPolyTrees Comic Ink.mat (the same for Anime)
///   LowPolyFruitPalette Comic.png, LowPolyFruit Comic.mat, LowPolyFruit Ink.mat   the comic fruit of every fruit tree
/// </code>
/// A copy that is there already is brought up to date: its GUID, and what was added to it by hand, stay. The tree generator
/// does this by itself for the trees it makes again.
/// </summary>
public static class LowPolyTreeLookMaker
{
    public const string FruitMaterialFile = "LowPolyFruit Comic.mat", FruitInkFile = "LowPolyFruit Ink.mat";
    public const string FruitPaletteFile = "LowPolyFruitPalette Comic.png", FruitEmissionFile = "LowPolyFruitEmission Comic.png";
    public const string InkFolder = "Ink", FruitFolder = "Fruit";

    public static string PaletteFile(TreeLook look) => LowPolyTreeFactory.PaletteName + " " + look + ".png";
    public static string MaterialFile(TreeLook look) => LowPolyTreeFactory.MaterialName + " " + look + ".mat";
    public static string InkFile(TreeLook look) => LowPolyTreeFactory.MaterialName + " " + look + " Ink.mat";

    // ------------------------------------------------------------------ the menu

    private const string ComicMenu = LowPolyTreeEditorSetup.Menu + "Make Comic Copies of Selected Trees";
    private const string AnimeMenu = LowPolyTreeEditorSetup.Menu + "Make Anime Copies of Selected Trees";

    [MenuItem(ComicMenu, false, LowPolyTreeEditorSetup.MenuPriority + 3)]
    private static void MakeComic() => MakeSelected(TreeLook.Comic);

    [MenuItem(AnimeMenu, false, LowPolyTreeEditorSetup.MenuPriority + 4)]
    private static void MakeAnime() => MakeSelected(TreeLook.Anime);

    private static void MakeSelected(TreeLook look)
    {
        List<GameObject> trees = Selected();
        if (trees.Count == 0)
        {
            EditorUtility.DisplayDialog("Low poly trees", "Select tree prefabs of the Low Poly Tree Generator in the Project window, or a folder of them (or trees in the scene).", "OK");
            return;
        }
        List<GameObject> made = MakeCopies(trees, look);
        if (made.Count == 0)
        {
            EditorUtility.DisplayDialog("Low poly trees", "No copies were made: the project's render pipeline cannot draw the " + look.ToString().ToLowerInvariant() + " look (it needs the Universal Render Pipeline).", "OK");
            return;
        }
        Selection.objects = made.ToArray();
        EditorGUIUtility.PingObject(made[0]);
        Debug.Log($"Low Poly Trees: {made.Count} {look} tree(s) in {Path.GetDirectoryName(AssetDatabase.GetAssetPath(made[0])).Replace('\\', '/')}.", made[0]);
    }

    /// <summary>The trees selected: prefabs, those in selected folders, and the prefabs of trees selected in a scene.</summary>
    private static List<GameObject> Selected()
    {
        var trees = new List<GameObject>();
        foreach (GameObject go in Selection.GetFiltered<GameObject>(SelectionMode.DeepAssets))
            Add(go);
        foreach (GameObject go in Selection.gameObjects)
            if (!AssetDatabase.Contains(go))
                Add(PrefabUtility.GetCorrespondingObjectFromOriginalSource(go));
        return trees;

        void Add(GameObject go)
        {
            if (go != null)
                go = go.transform.root.gameObject;
            if (CanCopy(go) && !trees.Contains(go))
                trees.Add(go);
        }
    }

    // ------------------------------------------------------------------ copies

    /// <summary>Is it a tree prefab of the generator, and not a copy in another look itself?</summary>
    public static bool CanCopy(GameObject tree) => tree != null && AssetDatabase.Contains(tree) && tree.GetComponent<LowPolyTree>() != null &&
                                                   tree.GetComponent<LowPolyTreeInk>() == null && ShapeOf(tree) != null;

    /// <summary>Makes a copy of every tree in a look (or brings it up to date); returns the copies.</summary>
    public static List<GameObject> MakeCopies(IReadOnlyList<GameObject> trees, TreeLook look)
    {
        var made = new List<GameObject>();
        try
        {
            for (int i = 0; i < trees.Count; i++)
            {
                if (!CanCopy(trees[i]))
                    continue;
                EditorUtility.DisplayProgressBar("Low Poly Trees", trees[i].name + " " + look, i / (float)trees.Count);
                GameObject copy = MakeCopy(trees[i], look);
                if (copy != null)
                    made.Add(copy);
            }
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }
        AssetDatabase.SaveAssets();
        return made;
    }

    /// <summary>Where a tree's copy in a look is, or goes.</summary>
    public static string CopyPath(GameObject tree, TreeLook look)
    {
        string root = RootOf(tree), sub = LowPolyTreeCatalog.Subfolder(tree.GetComponent<LowPolyTree>().Species);
        return root + "/" + look + (sub.Length > 0 ? "/" + sub : "") + "/" + tree.name + " " + look + ".prefab";
    }

    /// <summary>A tree's copy in a look, if there is one.</summary>
    public static GameObject CopyOf(GameObject tree, TreeLook look) => AssetDatabase.LoadAssetAtPath<GameObject>(CopyPath(tree, look));

    /// <summary>
    /// A tree's copy in a look: made, or brought up to date with the tree. Null when it is no tree of the generator, or the
    /// project's render pipeline cannot draw the look.
    /// </summary>
    public static GameObject MakeCopy(GameObject tree, TreeLook look)
    {
        if (look == TreeLook.Classic || !CanCopy(tree))
            return null;
        string root = RootOf(tree);
        Material material = TreeMaterial(root, look), ink = InkMaterial(root, look);
        if (material == null || ink == null)
            return null;

        LowPolyTree info = tree.GetComponent<LowPolyTree>();
        LowPolyTreeFruit fruit = tree.GetComponent<LowPolyTreeFruit>();
        Mesh lines = Lines(tree, info, root);
        Mesh ripe = null;
        Material fruitMaterial = null, fruitInk = null;
        if (fruit != null)
        {
            FruitMaterials(root, out fruitMaterial, out fruitInk);
            ripe = SaveRipeFruit(root, tree.name, fruit.Kind, fruit.Seed, fruit.Detail, fruit.Points);
        }

        string path = CopyPath(tree, look);
        LowPolyTreeEditorSetup.EnsureFolder(Path.GetDirectoryName(path).Replace('\\', '/'));
        bool there = AssetDatabase.LoadAssetAtPath<GameObject>(path) != null;
        if (!there && !AssetDatabase.CopyAsset(AssetDatabase.GetAssetPath(tree), path))
            return null;
        GameObject copy = PrefabUtility.LoadPrefabContents(path);
        try
        {
            copy.name = tree.name + " " + look;
            if (there)
                Follow(copy, tree, info, fruit);
            copy.GetComponent<MeshRenderer>().sharedMaterial = material;
            Draw(copy, look, lines, ink);
            if (fruit != null)
            {
                LowPolyTreeFruit own = copy.GetComponent<LowPolyTreeFruit>();
                own.SetEditorMesh(ripe);
                own.SetMaterials(fruitMaterial, fruitInk);
            }
            return PrefabUtility.SaveAsPrefabAsset(copy, path);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(copy);
        }
    }

    /// <summary>Brings the copies of a tree that was just made again up to date (those there are). Returns how many.</summary>
    public static int Refresh(GameObject tree)
    {
        int done = 0;
        if (CanCopy(tree))
            foreach (TreeLook look in LowPolyTreeLooks.Drawn)
                if (CopyOf(tree, look) != null && MakeCopy(tree, look) != null)
                    done++;
        return done;
    }

    /// <summary>Gives a copy that was there the tree as it is now: its shape, its colliders and its fruit.</summary>
    private static void Follow(GameObject copy, GameObject tree, LowPolyTree info, LowPolyTreeFruit fruit)
    {
        LowPolyTreeMeshData data = LowPolyTreeBuilder.Build(info.Species, info.Foliage, info.Seed, info.Detail);
        LowPolyTreeFactory.Configure(copy, ShapeOf(tree), info.WoodCollider != null ? info.WoodCollider.sharedMesh : null,
            info.LeavesCollider != null ? info.LeavesCollider.sharedMesh : null, null, data, info.Species, info.Foliage, info.Seed);
        if (fruit == null)
            return;
        LowPolyTreeFruit own = copy.GetComponent<LowPolyTreeFruit>();
        if (own == null)
            own = copy.AddComponent<LowPolyTreeFruit>();
        var spots = new TreeFruitPoint[fruit.Points.Count];
        for (int i = 0; i < spots.Length; i++)
            spots[i] = fruit.Points[i];
        var seasons = new LowPolyTreeFruit.FoliageMesh[fruit.Foliages.Count];
        for (int i = 0; i < seasons.Length; i++)
            seasons[i] = fruit.Foliages[i];
        own.Configure(fruit.Kind, fruit.Variety, fruit.Seed, fruit.Detail, spots, own.FruitMaterial, seasons);
        LowPolyTreeGenerator.TellFruitTreeMade(copy);
    }

    /// <summary>Puts the lines on the child "Ink".</summary>
    private static void Draw(GameObject copy, TreeLook look, Mesh lines, Material ink)
    {
        Transform child = copy.transform.Find(LowPolyTreeInk.ChildName);
        if (child == null)
        {
            child = new GameObject(LowPolyTreeInk.ChildName).transform;
            child.gameObject.layer = copy.layer;
            child.SetParent(copy.transform, false);
        }
        // (Not '??': in the Editor a missing component is a null that '??' does not see.)
        MeshFilter filter = child.GetComponent<MeshFilter>();
        if (filter == null)
            filter = child.gameObject.AddComponent<MeshFilter>();
        filter.sharedMesh = lines;
        MeshRenderer renderer = child.GetComponent<MeshRenderer>();
        if (renderer == null)
            renderer = child.gameObject.AddComponent<MeshRenderer>();
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        LowPolyTreeInk drawing = copy.GetComponent<LowPolyTreeInk>();
        if (drawing == null)
            drawing = copy.AddComponent<LowPolyTreeInk>();
        drawing.Configure(look, renderer, ink);
    }

    private static Mesh ShapeOf(GameObject tree)
    {
        MeshFilter filter = tree != null ? tree.GetComponent<MeshFilter>() : null;
        return filter != null ? filter.sharedMesh : null;
    }

    /// <summary>The folder a tree was generated into: the one its Meshes folder is in (else the prefab's own).</summary>
    public static string RootOf(GameObject tree)
    {
        string mesh = AssetDatabase.GetAssetPath(ShapeOf(tree)).Replace('\\', '/');
        int at = mesh.LastIndexOf("/" + LowPolyTreeGenerator.MeshFolder + "/", StringComparison.Ordinal);
        return at > 0 ? mesh.Substring(0, at) : Path.GetDirectoryName(AssetDatabase.GetAssetPath(tree)).Replace('\\', '/');
    }

    // ------------------------------------------------------------------ meshes

    /// <summary>
    /// The mesh a tree's lines are drawn with. One that is there and still fits is kept (trees of one shape may share it, and
    /// both looks do); one that does not is made again in place, unless another tree uses it, too.
    /// </summary>
    private static Mesh Lines(GameObject tree, LowPolyTree info, string root)
    {
        Mesh shape = ShapeOf(tree);
        Vector3[] vertices = shape.vertices;
        int[] triangles = shape.triangles;
        var corners = new Vector3[triangles.Length];
        for (int i = 0; i < corners.Length; i++)
            corners[i] = vertices[triangles[i]];
        var points = new List<Vector3>();
        var normals = new List<Vector3>();
        var wood = new List<int>();
        var leaves = new List<int>();
        LowPolyTreeLooks.BuildInk(corners, info.WoodTriangles, points, normals, wood, leaves);

        foreach (TreeLook look in LowPolyTreeLooks.Drawn)
        {
            GameObject copy = CopyOf(tree, look);
            LowPolyTreeInk drawn = copy != null ? copy.GetComponent<LowPolyTreeInk>() : null;
            Mesh now = drawn != null && drawn.Lines != null && drawn.Lines.TryGetComponent(out MeshFilter filter) ? filter.sharedMesh : null;
            if (Fits(now, points, wood, leaves))
                return now;
        }
        string folder = LowPolyTreeEditorSetup.EnsureFolder(root + "/" + LowPolyTreeGenerator.MeshFolder + "/" + InkFolder);
        string path = folder + "/" + tree.name + " Ink.asset";
        Mesh mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (Fits(mesh, points, wood, leaves))
            return mesh;
        if (mesh != null && UsedByAnother(mesh, tree, root))
        {
            mesh = null;
            path = AssetDatabase.GenerateUniqueAssetPath(path);
        }
        bool there = mesh != null;
        if (!there)
            mesh = new Mesh();
        LowPolyTreeLooks.FillInk(mesh, corners, info.WoodTriangles);
        mesh.name = Path.GetFileNameWithoutExtension(path);
        if (there)
            EditorUtility.SetDirty(mesh);
        else
            AssetDatabase.CreateAsset(mesh, path);
        return mesh;
    }

    private static bool Fits(Mesh mesh, List<Vector3> points, List<int> wood, List<int> leaves)
    {
        if (mesh == null || mesh.vertexCount != points.Count || mesh.subMeshCount != 2 || mesh.GetIndexCount(0) != wood.Count || mesh.GetIndexCount(1) != leaves.Count)
            return false;
        Vector3[] there = mesh.vertices;
        for (int i = 0; i < there.Length; i++)
            if ((there[i] - points[i]).sqrMagnitude > 1e-5f)
                return false;
        return true;
    }

    /// <summary>Are these the lines of another tree of the folder, too?</summary>
    private static bool UsedByAnother(Mesh lines, GameObject tree, string root)
    {
        foreach (TreeLook look in LowPolyTreeLooks.Drawn)
        {
            string folder = root + "/" + look, own = tree.name + " " + look;
            if (!AssetDatabase.IsValidFolder(folder))
                continue;
            foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { folder }))
            {
                GameObject other = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid));
                if (other != null && other.name != own && other.TryGetComponent(out LowPolyTreeInk ink) && ink.Lines != null &&
                    ink.Lines.TryGetComponent(out MeshFilter filter) && filter.sharedMesh == lines)
                    return true;
            }
        }
        return false;
    }

    /// <summary>
    /// A tree's fruit, every one ripe: what its prefab shows in the editor (in the game each tree draws its own, by how they
    /// grow). An asset of its own, next to the trees' meshes; drawn no finer than High, which is enough for a prefab. Null: no fruit.
    /// </summary>
    internal static Mesh SaveRipeFruit(string root, string treeName, TreeFruit kind, int seed, TreeDetail detail, IReadOnlyList<TreeFruitPoint> spots)
    {
        var fruit = new LowPolyFruitMesh();
        LowPolyTreeFruit.BuildAll(fruit, kind, LowPolyFruitBuilder.VarietyOf(kind, seed), detail < TreeDetail.High ? detail : TreeDetail.High, spots, seed,
            i => LowPolyTreeFruit.RipeLook(seed, i));
        string path = root + "/" + LowPolyTreeGenerator.MeshFolder + "/" + FruitFolder + "/" + treeName + " Fruit.asset";
        Mesh mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (fruit.TriangleCount == 0)
        {
            if (mesh != null)
                AssetDatabase.DeleteAsset(path);
            return null;
        }
        bool there = mesh != null;
        if (!there)
            mesh = new Mesh();
        LowPolyTreeFactory.FillFruitMesh(mesh, fruit);
        mesh.name = treeName + " Fruit";
        if (there)
            EditorUtility.SetDirty(mesh);
        else
        {
            LowPolyTreeEditorSetup.EnsureFolder(root + "/" + LowPolyTreeGenerator.MeshFolder + "/" + FruitFolder);
            AssetDatabase.CreateAsset(mesh, path);
        }
        return mesh;
    }

    // ------------------------------------------------------------------ materials

    /// <summary>A look's material of the trees in a folder: made, with its palette, when there is none. Null: the project cannot draw it.</summary>
    public static Material TreeMaterial(string root, TreeLook look)
    {
        string path = root + "/" + MaterialFile(look);
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material != null)
            return material;
        if (Shader.Find(LowPolyTreeLooks.TreeShaderName) == null)
            return null;
        material = LowPolyTreeLooks.TreeMaterial(look, LookPalette(root, look, false), AssetDatabase.LoadAssetAtPath<Texture2D>(root + "/" + LowPolyTreeGenerator.EmissionFile));
        AssetDatabase.CreateAsset(material, path);
        return material;
    }

    /// <summary>The ink of a look's trees in a folder: made when there is none.</summary>
    public static Material InkMaterial(string root, TreeLook look) => Kept(root + "/" + InkFile(look), () => LowPolyTreeLooks.InkMaterial(look));

    /// <summary>
    /// What comic fruit is drawn with, and its lines: those of the folder, made when there are none. Where the project cannot
    /// draw them, the fruit's plain material and no lines (null).
    /// </summary>
    public static void FruitMaterials(string root, out Material fruit, out Material ink)
    {
        fruit = Kept(root + "/" + FruitMaterialFile, () => Shader.Find(LowPolyTreeLooks.FruitShaderName) == null ? null : LowPolyTreeLooks.FruitMaterial(
            PaletteTexture(root + "/" + FruitPaletteFile, LowPolyTreeLooks.CreateFruitPalette, FilterMode.Bilinear, false),
            PaletteTexture(root + "/" + FruitEmissionFile, LowPolyTreeFactory.CreateFruitEmissionTexture, FilterMode.Bilinear, false)));
        ink = fruit != null ? Kept(root + "/" + FruitInkFile, LowPolyTreeLooks.FruitInkMaterial) : null;
        if (fruit == null)
            fruit = LowPolyTreeGenerator.FruitMaterial();
    }

    /// <summary>The materials of comic fruit wherever the project has them (the trees made last first): what fruit items are drawn with.</summary>
    public static Material[] FruitMaterials()
    {
        string root = LowPolyTreeGenerator.LastFolder;
        if (AssetDatabase.LoadAssetAtPath<Material>(root + "/" + FruitMaterialFile) == null)
            foreach (string guid in AssetDatabase.FindAssets(Path.GetFileNameWithoutExtension(FruitMaterialFile) + " t:Material"))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid).Replace('\\', '/');
                if (Path.GetFileName(path) == FruitMaterialFile)
                    root = Path.GetDirectoryName(path).Replace('\\', '/');
            }
        LowPolyTreeEditorSetup.EnsureFolder(root);
        FruitMaterials(root, out Material fruit, out Material ink);
        return ink != null ? new[] { fruit, ink } : new[] { fruit };
    }

    /// <summary>
    /// The trees' own palette has changed: the looks' palettes that are there are made from it again (and, with
    /// <paramref name="fruit"/>, the comic fruit's).
    /// </summary>
    internal static void PaletteChanged(string root, bool fruit)
    {
        foreach (TreeLook look in LowPolyTreeLooks.Drawn)
            if (File.Exists(root + "/" + PaletteFile(look)))
                LookPalette(root, look, true);
        if (!fruit)
            return;
        if (File.Exists(root + "/" + FruitPaletteFile))
            PaletteTexture(root + "/" + FruitPaletteFile, LowPolyTreeLooks.CreateFruitPalette, FilterMode.Bilinear, true);
        if (File.Exists(root + "/" + FruitEmissionFile))
            PaletteTexture(root + "/" + FruitEmissionFile, LowPolyTreeFactory.CreateFruitEmissionTexture, FilterMode.Bilinear, true);
    }

    /// <summary>A look's palette: made from the trees' own (with what was painted into it), when missing or <paramref name="again"/>.</summary>
    private static Texture2D LookPalette(string root, TreeLook look, bool again) => PaletteTexture(root + "/" + PaletteFile(look), () =>
    {
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        string own = root + "/" + LowPolyTreeGenerator.PaletteFile;
        bool fits = File.Exists(own) && texture.LoadImage(File.ReadAllBytes(own)) && texture.width == LowPolyTreePalette.Width && texture.height == LowPolyTreePalette.Height;
        Color32[] pixels = LowPolyTreeLooks.Restyle(fits ? texture.GetPixels32() : LowPolyTreePalette.Pixels(), look);
        Object.DestroyImmediate(texture);
        texture = new Texture2D(LowPolyTreePalette.Width, LowPolyTreePalette.Height, TextureFormat.RGBA32, false);
        texture.SetPixels32(pixels);
        texture.Apply();
        return texture;
    }, FilterMode.Point, again);

    private static Texture2D PaletteTexture(string path, Func<Texture2D> make, FilterMode filter, bool again)
    {
        if (again || !File.Exists(path))
            LowPolyTreeGenerator.WritePaletteTexture(path, make(), filter);
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    private static Material Kept(string path, Func<Material> make)
    {
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material != null)
            return material;
        material = make();
        if (material != null)
            AssetDatabase.CreateAsset(material, path);
        return material;
    }
}
#endif
