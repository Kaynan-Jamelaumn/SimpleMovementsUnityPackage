#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// The low poly tree tools' Generate: writes tree prefabs built by <see cref="LowPolyTreeBuilder"/>, at the detail
/// <see cref="Options.Detail"/> asks for (High unless told otherwise; menu: <see cref="LowPolyTreeEditorSetup.Menu"/>).
/// <code>
/// &lt;folder&gt;/                    (default: LowPolyTreeEditorSetup.DefaultFolder)
///   Oak_01.prefab ...          one prefab per tree: MeshFilter + MeshRenderer + MeshCollider (the wood) + LowPolyTree,
///                              and a child "Leaves Collider" with a MeshCollider (the leaves)
///   Meshes/Oak_01.asset ...    one mesh per tree (readable, flat shaded, UVs on the palette, vertex colours), holding
///                              the tree's two collision meshes: exactly its drawn wood and its drawn leaves
///   LowPolyTreePalette.png     the colours of every tree (16 shades of each colour)
///   LowPolyTreeEmission.png    the light of glowing trees (the palette's layout; black where nothing glows)
///   LowPolyTrees.mat           one material for every tree (the render pipeline's lit shader, emission on, GPU instancing on)
///   LowPolyFruitPalette.png    the fruit's colours, from unripe to rotten (made when a fruit tree is generated)
///   LowPolyFruitEmission.png   the light of glowing produce (the fruit palette's layout; black where nothing glows)
///   LowPolyFruit.mat           the material of what small plants bear (a little glossy, emission on)
///   LowPolyFruit Comic.mat ... comic fruit on the fruit trees and berry bushes, and trees in a comic or anime look: see
///                              <see cref="LowPolyTreeLookMaker"/>
///   Herbs/ Flowers/ Wild Plants/ Mushrooms/ Vegetables/
///                              the small plants' prefabs, each group in a folder of its own (their meshes likewise
///                              under Meshes/): MeshFilter + MeshRenderer + a trigger BoxCollider round the plant (walked
///                              through, still aimed at and picked from) + LowPolyTree
/// </code>
/// A fruit tree or berry bush's prefab also holds the tree in every season it goes through (its mesh asset keeps one
/// mesh per foliage: blossom, green, autumn, bare, winter; the wood, and so its collider, is the same in each), the spots
/// its fruit hang from and its fruit (<see cref="LowPolyTreeFruit"/>, with a mesh of ripe fruit for the editor).
/// Generating again updates everything in place: GUIDs stay (scenes and prefabs keep their references), and what was
/// added to a prefab by hand (components, children, layer, another material) is kept. The palette and emission map are
/// written only when missing, when their layout changed, or when Reset Palette Colours is ticked, so they can be
/// repainted. When the layout changed (a newer version added colours), every other tree in the folder is rebuilt from
/// its <see cref="LowPolyTree"/> settings too, since its mesh points at the old layout.
/// </summary>
public static class LowPolyTreeGenerator
{
    public const string Menu = LowPolyTreeEditorSetup.Menu;
    public const string PaletteFile = LowPolyTreeFactory.PaletteName + ".png";
    public const string EmissionFile = LowPolyTreeFactory.EmissionName + ".png";
    public const string MaterialFile = LowPolyTreeFactory.MaterialName + ".mat";
    public const string FruitPaletteFile = LowPolyTreeFactory.FruitPaletteName + ".png";
    public const string FruitEmissionFile = LowPolyTreeFactory.FruitEmissionName + ".png";
    public const string FruitMaterialFile = LowPolyTreeFactory.FruitMaterialName + ".mat";
    public const string MeshFolder = "Meshes";
    private const string LastFolderKey = "LowPolyTrees.LastFolder";

    /// <summary>Where the trees go unless another folder is picked.</summary>
    public static string DefaultFolder => LowPolyTreeEditorSetup.DefaultFolder;

    /// <summary>The folder trees were last generated into in this editor session (else the default folder).</summary>
    public static string LastFolder
    {
        get => SessionState.GetString(LastFolderKey, DefaultFolder);
        private set => SessionState.SetString(LastFolderKey, value);
    }

    /// <summary>One kind of tree to generate: a species in a foliage, in a number of variants (shapes).</summary>
    [Serializable]
    public struct Request
    {
        public TreeSpecies Species;
        public TreeFoliage Foliage;
        public int Variants;

        public Request(TreeSpecies species, TreeFoliage foliage, int variants)
        {
            Species = species;
            Foliage = foliage;
            Variants = variants;
        }
    }

    /// <summary>What Generate Default Trees makes (<see cref="LowPolyTreeCatalog.Defaults"/>: every species, 172 prefabs).</summary>
    public static Request[] Defaults =>
        Array.ConvertAll(LowPolyTreeCatalog.Defaults, entry => new Request(entry.Species, entry.Foliage, entry.Variants));

    public sealed class Options
    {
        /// <summary>A project folder ("Assets/...").</summary>
        public string Folder = DefaultFolder;
        /// <summary>Changes every tree's shape; the same seed always gives the same trees.</summary>
        public int Seed = 1;
        /// <summary>
        /// High: more, smaller facets (rounder trunks, smoothly bending branches, leaf clusters of many lumps; about 1,700
        /// to 20,000 triangles a tree). Low: the classic look with few, large facets (about 450 to 4,500). Ultra: smaller
        /// facets still, for trees seen up close (about 2,000 to 40,000). The same seed gives the same trees at every
        /// detail, under the same names, so generating again switches them in place.
        /// </summary>
        public TreeDetail Detail = TreeDetail.High;
        /// <summary>Also generate lightmap UVs (for trees placed by hand in scenes with baked lighting).</summary>
        public bool LightmapUvs;
        /// <summary>Write the palette and emission map again even when they exist (losing colours painted into them).</summary>
        public bool ResetPalette;
        /// <summary>
        /// Which trees' leaves get their own exact collider (on the child "Leaves Collider") next to the wood's, which
        /// every tree has. SolidOnly (the default): mushroom caps and crystals, which characters stand on; leaves,
        /// needles and fronds do not collide, so characters walk through the foliage up to the trunk and branches.
        /// All: every tree's leaves. None: the wood alone.
        /// </summary>
        public TreeLeavesCollision LeavesCollision = TreeLeavesCollision.SolidOnly;
        /// <summary>
        /// The looks to make a copy of every tree in, too (<see cref="LowPolyTreeLookMaker"/>). Copies that are there already
        /// are brought up to date in any case.
        /// </summary>
        public List<TreeLook> AlsoIn = new List<TreeLook>();
        public List<Request> Requests = new List<Request>(Defaults);
    }

    public sealed class Result
    {
        public string Folder;
        public readonly List<GameObject> Prefabs = new List<GameObject>();
        /// <summary>The trees' copies in other looks that were made or brought up to date.</summary>
        public int Copies;
        public string Report = "";
    }

    /// <summary>
    /// A fruit tree or berry bush is ready to be saved as a prefab: the game adds what belongs to it (its growth rules, see
    /// FruitTreeEditors). Called for the ones made anew and for those made again.
    /// </summary>
    public static event Action<GameObject> FruitTreeMade;

    internal static void TellFruitTreeMade(GameObject tree) => FruitTreeMade?.Invoke(tree);

    [MenuItem(LowPolyTreeEditorSetup.Menu + "Generate Default Trees", false, LowPolyTreeEditorSetup.MenuPriority + 1)]
    public static void GenerateDefaultTrees()
    {
        Result result = Generate(new Options());
        Debug.Log(result.Report);
        SelectFolder(result.Folder);
    }

    [MenuItem(SMMenu.Help + "Low Poly Trees", false, SMMenu.Order.Help + 64)]
    public static void Help()
    {
        if (EditorUtility.DisplayDialog("Low poly trees",
                "Low Poly Tree Generator... builds tree prefabs: oaks, ancient oaks, maples, birches, willows and golden " +
                "willows, acacias, jungle trees, pines, firs, cypresses, palms, dead trees, cacti, bushes, stumps, fallen logs " +
                "and bamboo; giant redwoods and world trees; stylized trees with shaped leaves (cubes, pyramids, columns, cloud " +
                "pads, crystals); mushroom clusters, giant mushrooms, mushroom trees, morels, ink caps and funnel, coral and " +
                "tiered mushrooms - green, autumn, snowy, in " +
                "blossom or glowing (each in the seasons it has); fruit trees and berry bushes (apple, pear, cherry, plum, " +
                "peach, orange, lemon, coconut palm, blueberry, raspberry, blackberry, redcurrant, and the fantasy moonfruit, " +
                "emberfruit, starfruit, gemfruit, frostberry and glowberry) that hold every season and their fruit, from " +
                "flower to windfall (Low Poly Tree Fruit); and a nature pack of small plants - herbs, flowers, ferns, grass, " +
                "reeds, water lilies, herb-sized mushrooms and vegetables - with their flowers, leaves, mushrooms and crops at " +
                "every stage the same way - in as many variants as you like. Generate Default Trees " +
                "makes " + LowPolyTreeCatalog.DefaultCount + " of them in one click; Create Showcase Scene lays them all out " +
                "to fly round and click. They come at High detail (more, smaller facets), Low (the classic look with few, " +
                "large facets) or Ultra (for close-ups): the same trees at each.\n\n" +
                "Each prefab's collider is exactly its drawn wood - the trunk, every branch and root - triangle for triangle " +
                "(a non-convex MeshCollider), with the leaves on a separate exact collider (child Leaves Collider) where they collide. " +
                "No hull round the tree: characters walk right up to the bark and under the branches. By default only mushroom " +
                "caps and crystals have a leaves collider, so characters walk through foliage; set Leaves Collision to All for every tree's " +
                "leaves. The small plants are walked through: each has a trigger box round it instead, which the player's aim still " +
                "finds, to pick it. Its Low Poly Tree component tells wood from leaves for a raycast hit.\n\n" + LowPolyTreeEditorSetup.Where,
                "Open Guide", "Close"))
            LowPolyTreeEditorSetup.OpenGuide();
    }

    /// <summary>Builds and saves every requested tree; returns the prefabs and a report.</summary>
    public static Result Generate(Options options)
    {
        string folder = (string.IsNullOrWhiteSpace(options.Folder) ? DefaultFolder : options.Folder).Replace('\\', '/').TrimEnd('/');
        if (folder != "Assets" && !folder.StartsWith("Assets/", StringComparison.Ordinal))
            throw new ArgumentException("The tree folder must be inside the project's Assets folder: " + folder);
        folder = LowPolyTreeEditorSetup.EnsureFolder(folder);
        string meshFolder = LowPolyTreeEditorSetup.EnsureFolder(folder + "/" + MeshFolder);
        Texture2D palette = EnsureTexture(folder + "/" + PaletteFile, LowPolyTreeFactory.CreatePaletteTexture, options.ResetPalette, LowPolyTreePalette.SpareColour,
            out bool relaid, out bool newColours);
        Texture2D emission = EnsureTexture(folder + "/" + EmissionFile, LowPolyTreeFactory.CreateEmissionTexture, options.ResetPalette, new Color32(0, 0, 0, 255),
            out _, out _);
        Material material = EnsureMaterial(folder + "/" + MaterialFile, palette, emission);
        var built = new HashSet<Mesh>();
        Material fruitMaterial = null;
        Material FruitMaterial() => fruitMaterial != null ? fruitMaterial : fruitMaterial = EnsureFruitMaterial(folder, options.ResetPalette);

        var result = new Result { Folder = folder };
        var report = new StringBuilder();
        int total = 0, done = 0;
        foreach (Request request in options.Requests)
            total += Mathf.Max(0, request.Variants);
        try
        {
            foreach (Request request in options.Requests)
            {
                for (int variant = 0; variant < request.Variants; variant++)
                {
                    string name = LowPolyTreeNames.AssetName(request.Species, request.Foliage, variant);
                    EditorUtility.DisplayProgressBar("Low Poly Trees", name, done++ / (float)Mathf.Max(1, total));
                    int seed = LowPolyTreeNames.VariantSeed(options.Seed, request.Species, variant);
                    LowPolyTreeMeshData data = LowPolyTreeBuilder.Build(request.Species, request.Foliage, seed, options.Detail);
                    bool leavesCollide = LowPolyTreeCatalog.LeavesCollide(request.Species, options.LeavesCollision);
                    // The herbs, flowers, wild plants, mushrooms and vegetables each in a folder of their own.
                    string subfolder = LowPolyTreeCatalog.Subfolder(request.Species);
                    string prefabFolder = subfolder.Length > 0 ? LowPolyTreeEditorSetup.EnsureFolder(folder + "/" + subfolder) : folder;
                    string plantMeshFolder = subfolder.Length > 0 ? LowPolyTreeEditorSetup.EnsureFolder(meshFolder + "/" + subfolder) : meshFolder;
                    string meshPath = plantMeshFolder + "/" + name + ".asset";
                    Mesh mesh = SaveMesh(meshPath, name, data, options.LightmapUvs, !LowPolyTreeCatalog.IsSmallPlant(request.Species), leavesCollide,
                        out Mesh wood, out Mesh leaves);
                    built.Add(mesh);
                    Action<GameObject> fruit = null;
                    if (LowPolyTreeCatalog.BearsFruit(request.Species))
                    {
                        LowPolyTreeFruit.FoliageMesh[] seasons = SaveSeasons(meshPath, mesh, request.Species, request.Foliage, seed, options.Detail, options.LightmapUvs);
                        Mesh ripe = SaveRipeFruit(folder, meshPath, mesh, request.Species, seed, data);
                        Material fruitMat = FruitMaterialOf(folder, request.Species, FruitMaterial, out Material fruitInk);
                        fruit = go => ConfigureFruit(go, data, request.Species, seed, seasons, ripe, fruitMat, fruitInk);
                    }
                    GameObject prefab = SavePrefab(prefabFolder + "/" + name + ".prefab", name, mesh, wood, leaves, material, data, request, seed, fruit);
                    result.Prefabs.Add(prefab);
                    Vector3 size = data.Max - data.Min;
                    report.AppendLine(string.Format(CultureInfo.InvariantCulture, "  {0}: {1:0.0} m tall, {2:0.0} m wide, {3} triangles ({4} wood)",
                        name, size.y, Mathf.Max(size.x, size.z), data.TriangleCount, data.WoodTriangleCount));
                }
            }
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }
        string paletteNote = "";
        if (relaid)
        {
            int rebuilt = RebuildOthers(folder, material, FruitMaterial, built);
            paletteNote = "\nThe palette and emission map were written again: the trees now use a larger palette (" + LowPolyTreePalette.Width +
                          " x " + LowPolyTreePalette.Height + "), so colours painted into the old one are gone" +
                          (rebuilt > 0 ? ", and " + rebuilt + " other tree(s) in the folder were rebuilt to match it." : ".");
        }
        else if (newColours)
        {
            paletteNote = "\nThe palette got the colours of the newer trees (in its rows that were still blank grey); every other colour in it, " +
                          "painted over or not, is kept.";
        }
        if (relaid || newColours || options.ResetPalette)
            LowPolyTreeLookMaker.PaletteChanged(folder, options.ResetPalette);
        MakeLooks(result, options);
        AssetDatabase.SaveAssets();
        LastFolder = folder;
        string colliders = options.LeavesCollision == TreeLeavesCollision.All ? "exact wood and leaves colliders" :
            options.LeavesCollision == TreeLeavesCollision.None ? "an exact wood collider (leaves do not collide)" :
            "an exact wood collider (and an exact one on mushroom caps and crystals; foliage does not collide)";
        int fruitTrees = 0;
        foreach (GameObject prefab in result.Prefabs)
            if (prefab != null && prefab.GetComponent<LowPolyTreeFruit>() != null)
                fruitTrees++;
        string fruitNote = fruitTrees == 0 ? "" :
            $"\n{fruitTrees} of them are fruit trees, berry bushes or plants with something to pick, holding every season and their fruit (Low Poly Tree Fruit).";
        string looksNote = result.Copies == 0 ? "" : $"\n{result.Copies} copies of them in other looks (the {TreeLook.Comic} and {TreeLook.Anime} folders) are up to date.";
        result.Report = $"Low Poly Trees: {result.Prefabs.Count} prefab(s) at {options.Detail} detail in {folder}, each with {colliders}.{paletteNote}{fruitNote}{looksNote}\n{report}";
        return result;
    }

    /// <summary>Copies of the trees just made: in the looks asked for, and those that were there brought up to date.</summary>
    private static void MakeLooks(Result result, Options options)
    {
        try
        {
            for (int i = 0; i < result.Prefabs.Count; i++)
            {
                GameObject tree = result.Prefabs[i];
                foreach (TreeLook look in LowPolyTreeLooks.Drawn)
                {
                    if (!LowPolyTreeLookMaker.CanCopy(tree) || ((options.AlsoIn == null || !options.AlsoIn.Contains(look)) && LowPolyTreeLookMaker.CopyOf(tree, look) == null))
                        continue;
                    EditorUtility.DisplayProgressBar("Low Poly Trees", tree.name + " " + look, i / (float)result.Prefabs.Count);
                    if (LowPolyTreeLookMaker.MakeCopy(tree, look) != null)
                        result.Copies++;
                }
            }
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }
    }

    public static void SelectFolder(string folder)
    {
        Object asset = AssetDatabase.LoadAssetAtPath<Object>(folder);
        if (asset == null)
            return;
        Selection.activeObject = asset;
        EditorGUIUtility.PingObject(asset);
    }

    // ------------------------------------------------------------------ assets

    /// <summary>
    /// The tree's mesh asset, updated in place when it exists (its GUID and every reference to it stay), with the tree's
    /// collision meshes inside it (<paramref name="wood"/> and <paramref name="leaves"/>, see <see cref="SaveColliderMesh"/>).
    /// </summary>
    private static Mesh SaveMesh(string path, string name, LowPolyTreeMeshData data, bool lightmapUvs, bool exactColliders, bool leavesCollide,
        out Mesh wood, out Mesh leaves)
    {
        Mesh mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        bool exists = mesh != null;
        if (!exists)
            mesh = new Mesh();
        mesh.name = name;
        LowPolyTreeFactory.FillMesh(mesh, data);
        if (lightmapUvs)
            Unwrapping.GenerateSecondaryUVSet(mesh);
        if (exists)
            EditorUtility.SetDirty(mesh);
        else
            AssetDatabase.CreateAsset(mesh, path);
        wood = SaveColliderMesh(path, mesh, name + WoodColliderSuffix, data, TreePart.Wood, exactColliders);
        leaves = SaveColliderMesh(path, mesh, name + LeavesColliderSuffix, data, TreePart.Leaves, exactColliders && leavesCollide);
        return mesh;
    }

    private const string WoodColliderSuffix = " Wood Collider", LeavesColliderSuffix = " Leaves Collider";

    /// <summary>
    /// One collision mesh of a tree (<see cref="LowPolyTreeFactory.FillColliderMesh"/>), kept inside the tree's mesh asset
    /// under its own name and updated in place. Removed (null) when it is not <paramref name="wanted"/> or the tree has
    /// none of that part.
    /// </summary>
    private static Mesh SaveColliderMesh(string path, Mesh main, string name, LowPolyTreeMeshData data, TreePart part, bool wanted) =>
        SaveSubMesh(path, main, name, wanted && data.TriangleCountOf(part) > 0, mesh => LowPolyTreeFactory.FillColliderMesh(mesh, data, part));

    /// <summary>
    /// A mesh kept inside the tree's mesh asset under its own <paramref name="name"/>: filled by <paramref name="fill"/>
    /// and updated in place (its references stay), or removed (null) when it is not <paramref name="wanted"/>.
    /// </summary>
    private static Mesh SaveSubMesh(string path, Mesh main, string name, bool wanted, Action<Mesh> fill)
    {
        Mesh mesh = null;
        foreach (Object sub in AssetDatabase.LoadAllAssetRepresentationsAtPath(path))
            if (sub is Mesh m && m.name == name)
            {
                mesh = m;
                break;
            }
        if (!wanted)
        {
            if (mesh != null)
            {
                AssetDatabase.RemoveObjectFromAsset(mesh);
                Object.DestroyImmediate(mesh, true);
            }
            return null;
        }
        bool exists = mesh != null;
        if (!exists)
            mesh = new Mesh();
        fill(mesh);
        mesh.name = name;
        if (exists)
            EditorUtility.SetDirty(mesh);
        else
            AssetDatabase.AddObjectToAsset(mesh, main);
        return mesh;
    }

    /// <summary>
    /// A fruit tree's mesh in every foliage its species goes through (<see cref="LowPolyTreeCatalog.Foliages"/>): the one
    /// it wears in the prefab is <paramref name="main"/>; each other is kept inside its mesh asset as "&lt;name&gt; &lt;foliage&gt;"
    /// (the same tree - the same wood, the same fruit spots - in other leaves). Meshes of foliages it no longer has go.
    /// </summary>
    private static LowPolyTreeFruit.FoliageMesh[] SaveSeasons(string path, Mesh main, TreeSpecies species, TreeFoliage worn, int seed, TreeDetail detail, bool lightmapUvs)
    {
        var seasons = new List<LowPolyTreeFruit.FoliageMesh>();
        foreach (TreeFoliage foliage in LowPolyTreeCatalog.AllFoliages)
        {
            bool has = LowPolyTreeCatalog.Supports(species, foliage);
            if (foliage == worn)
            {
                seasons.Add(new LowPolyTreeFruit.FoliageMesh(foliage, main));
                continue;
            }
            Mesh mesh = SaveSubMesh(path, main, main.name + " " + foliage, has, m =>
            {
                LowPolyTreeFactory.FillMesh(m, LowPolyTreeBuilder.Build(species, foliage, seed, detail));
                if (lightmapUvs)
                    Unwrapping.GenerateSecondaryUVSet(m);
            });
            if (mesh != null)
                seasons.Add(new LowPolyTreeFruit.FoliageMesh(foliage, mesh));
        }
        return seasons.ToArray();
    }

    /// <summary>
    /// The tree's fruit, every one ripe: what the prefab shows in the editor. A tree's or bush's comic fruit is an asset of its
    /// own (<see cref="LowPolyTreeLookMaker.SaveRipeFruit"/>); what a small plant bears is kept inside its mesh asset as
    /// "&lt;name&gt; Fruit".
    /// </summary>
    private static Mesh SaveRipeFruit(string folder, string path, Mesh main, TreeSpecies species, int seed, LowPolyTreeMeshData data)
    {
        TreeFruit kind = LowPolyTreeCatalog.Fruit(species);
        if (!LowPolyTreeCatalog.IsSmallPlant(species))
        {
            SaveSubMesh(path, main, main.name + " Fruit", false, null);
            return LowPolyTreeLookMaker.SaveRipeFruit(folder, main.name, kind, seed, data.Detail, data.FruitPoints);
        }
        var fruit = new LowPolyFruitMesh();
        LowPolyTreeFruit.BuildAll(fruit, kind, LowPolyFruitBuilder.VarietyOf(kind, seed), data.Detail, data.FruitPoints, seed, i => LowPolyTreeFruit.RipeLook(seed, i));
        return SaveSubMesh(path, main, main.name + " Fruit", fruit.TriangleCount > 0, m => LowPolyTreeFactory.FillFruitMesh(m, fruit));
    }

    /// <summary>
    /// Makes <paramref name="root"/> a fruit tree: its <see cref="LowPolyTreeFruit"/> gets the fruit, the spots, the
    /// seasons and the ripe fruit mesh.
    /// </summary>
    private static void ConfigureFruit(GameObject root, LowPolyTreeMeshData data, TreeSpecies species, int seed, LowPolyTreeFruit.FoliageMesh[] seasons,
        Mesh ripe, Material fruitMaterial, Material fruitInk)
    {
        TreeFruit kind = LowPolyTreeCatalog.Fruit(species);
        LowPolyTreeFruit fruit = root.GetComponent<LowPolyTreeFruit>();
        if (fruit == null)
            fruit = root.AddComponent<LowPolyTreeFruit>();
        fruit.Configure(kind, LowPolyFruitBuilder.VarietyOf(kind, seed), seed, data.Detail, data.FruitPoints, fruitMaterial, seasons);
        fruit.SetEditorMesh(ripe);
        fruit.SetMaterials(fruitMaterial, fruitInk);
        FruitTreeMade?.Invoke(root);
    }

    /// <summary>What a plant's fruit are drawn with: comic fruit, with their lines, on trees and bushes; plainly lit on small plants.</summary>
    private static Material FruitMaterialOf(string folder, TreeSpecies species, Func<Material> plain, out Material ink)
    {
        ink = null;
        if (LowPolyTreeCatalog.IsSmallPlant(species))
            return plain();
        LowPolyTreeLookMaker.FruitMaterials(folder, out Material fruit, out ink);
        return ink != null ? fruit : plain();
    }

    /// <summary>The fruit's material: the one of the trees made last, else any of the project's; made when there is none.</summary>
    public static Material FruitMaterial()
    {
        string folder = LastFolder;
        Material there = AssetDatabase.LoadAssetAtPath<Material>(folder + "/" + FruitMaterialFile);
        string name = Path.GetFileNameWithoutExtension(FruitMaterialFile);
        foreach (string guid in there == null ? AssetDatabase.FindAssets(name + " t:Material") : Array.Empty<string>())
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (there == null && Path.GetFileName(path) == FruitMaterialFile)
                there = AssetDatabase.LoadAssetAtPath<Material>(path);
        }
        return there != null ? there : EnsureFruitMaterial(LowPolyTreeEditorSetup.EnsureFolder(folder), false);
    }

    /// <summary>The tree's prefab: made new, or the existing one updated so what was added to it by hand stays.</summary>
    private static GameObject SavePrefab(string path, string name, Mesh mesh, Mesh wood, Mesh leaves, Material material, LowPolyTreeMeshData data, Request request, int seed,
        Action<GameObject> fruit)
    {
        if (AssetDatabase.LoadAssetAtPath<GameObject>(path) != null)
        {
            GameObject root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                LowPolyTreeFactory.Configure(root, mesh, wood, leaves, material, data, request.Species, request.Foliage, seed);
                fruit?.Invoke(root);
                return PrefabUtility.SaveAsPrefabAsset(root, path);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        var tree = new GameObject(name);
        LowPolyTreeFactory.Configure(tree, mesh, wood, leaves, material, data, request.Species, request.Foliage, seed);
        fruit?.Invoke(tree);
        try
        {
            return PrefabUtility.SaveAsPrefabAsset(tree, path);
        }
        finally
        {
            Object.DestroyImmediate(tree);
        }
    }

    /// <summary>
    /// Every other tree in the folder (prefabs with a <see cref="LowPolyTree"/> whose mesh was not just built), rebuilt
    /// from its species, foliage, seed and detail so its mesh fits the palette's new layout; their prefabs are kept as
    /// they are apart from the tree (leaves that collided still collide; a tree made by an older version, with one
    /// collider on its drawn mesh, gets the wood collider, and the leaves collider if its leaves are solid). Returns how
    /// many were rebuilt.
    /// </summary>
    private static int RebuildOthers(string folder, Material material, Func<Material> fruitMaterial, HashSet<Mesh> built)
    {
        int rebuilt = 0;
        foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { folder }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            LowPolyTree info = asset != null ? asset.GetComponent<LowPolyTree>() : null;
            MeshFilter filter = asset != null ? asset.GetComponent<MeshFilter>() : null;
            Mesh mesh = filter != null ? filter.sharedMesh : null;
            if (info == null || mesh == null || built.Contains(mesh) || !AssetDatabase.Contains(mesh))
                continue;
            // (A copy in another look has the tree's own mesh: it follows its tree.)
            if (asset.GetComponent<LowPolyTreeInk>() != null)
                continue;
            EditorUtility.DisplayProgressBar("Low Poly Trees", "Rebuilding " + asset.name, 1f);
            LowPolyTreeMeshData data = LowPolyTreeBuilder.Build(info.Species, info.Foliage, info.Seed, info.Detail);
            bool lightmapUvs = mesh.uv2 != null && mesh.uv2.Length > 0;
            MeshCollider whole = asset.GetComponent<MeshCollider>();
            bool leavesCollide = info.LeavesCollider != null ||
                                 (whole != null && whole.sharedMesh == mesh && LowPolyTreeCatalog.HasSolidLeaves(info.Species));
            string meshPath = AssetDatabase.GetAssetPath(mesh);
            LowPolyTreeFactory.FillMesh(mesh, data);
            if (lightmapUvs)
                Unwrapping.GenerateSecondaryUVSet(mesh);
            EditorUtility.SetDirty(mesh);
            bool exact = !LowPolyTreeCatalog.IsSmallPlant(info.Species);
            Mesh wood = SaveColliderMesh(meshPath, mesh, mesh.name + WoodColliderSuffix, data, TreePart.Wood, exact);
            Mesh leaves = SaveColliderMesh(meshPath, mesh, mesh.name + LeavesColliderSuffix, data, TreePart.Leaves, exact && leavesCollide);
            built.Add(mesh);
            Action<GameObject> fruit = null;
            if (LowPolyTreeCatalog.BearsFruit(info.Species))
            {
                // Its other seasons point at the old layout too.
                LowPolyTreeFruit.FoliageMesh[] seasons = SaveSeasons(meshPath, mesh, info.Species, info.Foliage, info.Seed, info.Detail, lightmapUvs);
                Mesh ripe = SaveRipeFruit(folder, meshPath, mesh, info.Species, info.Seed, data);
                Material fruitMat = FruitMaterialOf(folder, info.Species, fruitMaterial, out Material fruitInk);
                fruit = go => ConfigureFruit(go, data, info.Species, info.Seed, seasons, ripe, fruitMat, fruitInk);
            }
            GameObject root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                LowPolyTreeFactory.Configure(root, mesh, wood, leaves, material, data, info.Species, info.Foliage, info.Seed);
                fruit?.Invoke(root);
                PrefabUtility.SaveAsPrefabAsset(root, path);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
            LowPolyTreeLookMaker.Refresh(AssetDatabase.LoadAssetAtPath<GameObject>(path));
            rebuilt++;
        }
        EditorUtility.ClearProgressBar();
        return rebuilt;
    }

    /// <summary>
    /// A palette-sized texture (the palette or the emission map): written when missing, when asked, or when it has
    /// another layout than the trees use now (<paramref name="relaid"/>: an older version's); imported point filtered,
    /// uncompressed, without mipmaps.
    /// </summary>
    private static Texture2D EnsureTexture(string path, Func<Texture2D> create, bool reset, Color32 spare, out bool relaid, out bool added)
    {
        Texture2D existing = File.Exists(path) ? AssetDatabase.LoadAssetAtPath<Texture2D>(path) : null;
        relaid = existing != null && (existing.width != LowPolyTreePalette.Width || existing.height != LowPolyTreePalette.Height);
        added = false;
        if (!reset && !relaid && existing != null && AddNewColours(path, create, spare))
        {
            added = true;
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
        }
        if (reset || relaid || existing == null)
            WritePointTexture(path, create());
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    /// <summary>Writes <paramref name="texture"/> (then destroyed) as a PNG, imported point filtered, uncompressed, without mipmaps.</summary>
    private static void WritePointTexture(string path, Texture2D texture) => WritePaletteTexture(path, texture, FilterMode.Point);

    internal static void WritePaletteTexture(string path, Texture2D texture, FilterMode filter)
    {
        File.WriteAllBytes(path, texture.EncodeToPNG());
        Object.DestroyImmediate(texture);
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
        if (AssetImporter.GetAtPath(path) is TextureImporter importer)
        {
            importer.textureType = TextureImporterType.Default;
            importer.sRGBTexture = true;
            importer.mipmapEnabled = false;
            importer.filterMode = filter;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.alphaSource = TextureImporterAlphaSource.None;
            importer.SaveAndReimport();
        }
    }

    /// <summary>
    /// Gives an existing palette (or emission map) of the right size the colours a newer version added: each row of
    /// swatches that is still all <paramref name="spare"/> (blank, as an older version left the rows it did not use) and
    /// has colours in the newer palette takes them; every other row stays as it is, painted over or not. True when the
    /// file was written.
    /// </summary>
    internal static bool AddNewColours(string path, Func<Texture2D> create, Color32 spare)
    {
        var existing = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        Texture2D fresh = create();
        try
        {
            if (!existing.LoadImage(File.ReadAllBytes(path)) || existing.width != fresh.width || existing.height != fresh.height)
                return false;
            Color32[] old = existing.GetPixels32(), now = fresh.GetPixels32();
            int count = LowPolyTreePalette.SwatchPixels * fresh.width;
            bool changed = false;
            for (int first = 0; first + count <= old.Length; first += count)
            {
                if (!AllOf(old, first, count, spare) || AllOf(now, first, count, spare))
                    continue;
                Array.Copy(now, first, old, first, count);
                changed = true;
            }
            if (!changed)
                return false;
            existing.SetPixels32(old);
            File.WriteAllBytes(path, existing.EncodeToPNG());
            return true;
        }
        finally
        {
            Object.DestroyImmediate(existing);
            Object.DestroyImmediate(fresh);
        }
    }

    private static bool AllOf(Color32[] pixels, int first, int count, Color32 colour)
    {
        for (int i = first; i < first + count; i++)
            if (pixels[i].r != colour.r || pixels[i].g != colour.g || pixels[i].b != colour.b)
                return false;
        return true;
    }

    /// <summary>
    /// The fruit's palette and material in <paramref name="folder"/>: the palette written when missing, of another size
    /// (an older layout) or when <paramref name="reset"/>; the material made when missing, else kept (with the palette put
    /// back in; a stock lit shader of another render pipeline swapped for this one's).
    /// </summary>
    private static Material EnsureFruitMaterial(string folder, bool reset)
    {
        Texture2D palette = EnsureFruitTexture(folder + "/" + FruitPaletteFile, LowPolyTreeFactory.CreateFruitPaletteTexture, reset);
        Texture2D emission = EnsureFruitTexture(folder + "/" + FruitEmissionFile, LowPolyTreeFactory.CreateFruitEmissionTexture, reset);

        string path = folder + "/" + FruitMaterialFile;
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = LowPolyTreeFactory.CreateFruitMaterial(palette, emission: emission);
            AssetDatabase.CreateAsset(material, path);
            return material;
        }
        Shader lit = LowPolyTreeFactory.LitShader();
        if (material.shader == null || material.shader.name == "Hidden/InternalErrorShader" ||
            (LowPolyTreeFactory.IsStockLitShader(material.shader) && material.shader != lit))
        {
            material.shader = lit;
            LowPolyTreeFactory.ApplyDefaults(material, palette, emission);
            LowPolyTreeFactory.SetSmoothness(material, LowPolyTreeFactory.FruitSmoothness);
        }
        else
        {
            LowPolyTreeFactory.SetPalette(material, palette);
            // A fruit material from before the glowing produce gets the emission map (its emission colour, if set, is kept).
            LowPolyTreeFactory.SetEmission(material, emission);
        }
        EditorUtility.SetDirty(material);
        return material;
    }

    /// <summary>A fruit texture in the fruit palette's layout: written when missing, of another size (an older layout) or when <paramref name="reset"/>.</summary>
    private static Texture2D EnsureFruitTexture(string path, Func<Texture2D> create, bool reset)
    {
        Texture2D existing = File.Exists(path) ? AssetDatabase.LoadAssetAtPath<Texture2D>(path) : null;
        if (reset || existing == null || existing.width != LowPolyFruitPalette.Width || existing.height != LowPolyFruitPalette.Height)
            WritePointTexture(path, create());
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    /// <summary>
    /// The shared material: made with the render pipeline's lit shader when missing; otherwise kept as it is (with the
    /// palette and emission map put back in), except that a stock lit shader of another render pipeline is swapped for
    /// this one's.
    /// </summary>
    private static Material EnsureMaterial(string path, Texture2D palette, Texture2D emission)
    {
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = LowPolyTreeFactory.CreateMaterial(palette, emission: emission);
            AssetDatabase.CreateAsset(material, path);
            return material;
        }
        Shader lit = LowPolyTreeFactory.LitShader();
        if (material.shader == null || material.shader.name == "Hidden/InternalErrorShader" ||
            (LowPolyTreeFactory.IsStockLitShader(material.shader) && material.shader != lit))
        {
            material.shader = lit;
            LowPolyTreeFactory.ApplyDefaults(material, palette, emission);
        }
        else
        {
            LowPolyTreeFactory.SetPalette(material, palette);
            LowPolyTreeFactory.SetEmission(material, emission);
        }
        EditorUtility.SetDirty(material);
        return material;
    }
}
#endif
