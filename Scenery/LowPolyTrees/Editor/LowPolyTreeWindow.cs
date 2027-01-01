#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// The low poly tree tools' Low Poly Tree Generator window: how many variants of each species in each foliage it comes
/// in (the species in their groups - trees, fantasy, stylized, fruit trees, herbs, flowers, wild plants, mushrooms,
/// vegetables - each group folding away), the seed, the detail and the folder, then Generate (see
/// <see cref="LowPolyTreeGenerator"/>) and look at the result in a showcase scene (<see cref="LowPolyTreeShowcaseScene"/>).
/// </summary>
public sealed class LowPolyTreeWindow : EditorWindow
{
    private static readonly TreeSpecies[] SpeciesList = LowPolyTreeCatalog.Species;
    private static readonly TreeFoliage[] FoliageList = LowPolyTreeCatalog.AllFoliages;
    private static readonly TreeGroup[] GroupList = (TreeGroup[])Enum.GetValues(typeof(TreeGroup));
    private const int MaxVariants = 20;

    [SerializeField] private string folder;
    [SerializeField] private int seed = 1;
    [SerializeField] private TreeDetail detail = TreeDetail.High;
    [SerializeField] private bool lightmapUvs;
    [SerializeField] private bool resetPalette;
    [SerializeField] private bool comic;
    [SerializeField] private bool anime;
    [SerializeField] private TreeLeavesCollision leavesCollision = TreeLeavesCollision.SolidOnly;
    [SerializeField] private int[] counts;
    [SerializeField] private bool[] folded;
    [SerializeField] private string report = "";
    [SerializeField] private string reportFolder = "";

    private Vector2 scroll;

    [MenuItem(LowPolyTreeEditorSetup.Menu + "Low Poly Tree Generator...", false, LowPolyTreeEditorSetup.MenuPriority)]
    public static void Open()
    {
        var window = GetWindow<LowPolyTreeWindow>("Low Poly Trees");
        window.minSize = new Vector2(560f, 620f);
        window.Show();
    }

    private void OnEnable()
    {
        if (counts == null || counts.Length != SpeciesList.Length * FoliageList.Length)
            SetDefaults();
        if (folded == null || folded.Length != GroupList.Length)
            folded = new bool[GroupList.Length];
        if (string.IsNullOrEmpty(folder))
            folder = LowPolyTreeGenerator.DefaultFolder;
    }

    private static int Index(TreeSpecies species, TreeFoliage foliage) => (int)species * FoliageList.Length + (int)foliage;

    private void SetDefaults()
    {
        counts = new int[SpeciesList.Length * FoliageList.Length];
        foreach (LowPolyTreeCatalog.Entry entry in LowPolyTreeCatalog.Defaults)
            counts[Index(entry.Species, entry.Foliage)] = entry.Variants;
    }

    private void SetAll(int variants)
    {
        foreach ((TreeSpecies species, TreeFoliage foliage) in LowPolyTreeCatalog.Pairs())
            counts[Index(species, foliage)] = variants;
    }

    /// <summary>Every species of one group in every foliage it comes in: <paramref name="variants"/> each, or (-1) the defaults.</summary>
    private void SetGroup(TreeGroup group, int variants)
    {
        foreach ((TreeSpecies species, TreeFoliage foliage) in LowPolyTreeCatalog.Pairs())
            if (LowPolyTreeCatalog.Group(species) == group)
                counts[Index(species, foliage)] = variants >= 0 ? variants : 0;
        if (variants < 0)
            foreach (LowPolyTreeCatalog.Entry entry in LowPolyTreeCatalog.Defaults)
                if (LowPolyTreeCatalog.Group(entry.Species) == group)
                    counts[Index(entry.Species, entry.Foliage)] = entry.Variants;
    }

    /// <summary>How many prefabs one group would make.</summary>
    private int GroupCount(TreeGroup group)
    {
        int count = 0;
        foreach ((TreeSpecies species, TreeFoliage foliage) in LowPolyTreeCatalog.Pairs())
            if (LowPolyTreeCatalog.Group(species) == group)
                count += counts[Index(species, foliage)];
        return count;
    }

    private static string GroupTip(TreeGroup group)
    {
        switch (group)
        {
            case TreeGroup.Trees: return "Broadleaf trees, conifers, palms, desert and dead trees, bushes, stumps and logs, bamboo and giant trees.";
            case TreeGroup.Fantasy: return "Giant mushrooms, mushroom trees, the crystal tree and the world tree.";
            case TreeGroup.Stylized: return "Trees with shaped leaves: cubes, pyramids, columns and clouds.";
            case TreeGroup.FruitTrees: return "Fruit trees and berry bushes, the fantasy ones too: their fruit grows, ripens, falls and is picked.";
            case TreeGroup.Herbs: return "Herbs and magical herbs, picked for their leaves, flowers and roots. Small plants: walked through, with a trigger box to aim at.";
            case TreeGroup.Flowers: return "Wild and garden flowers, picked as cut flowers. Small plants: walked through, with a trigger box to aim at.";
            case TreeGroup.WildPlants: return "Ferns, grass, reeds and water lilies to fill the ground and the water's edge (nothing to pick).";
            case TreeGroup.Mushrooms: return "Herb-sized mushrooms on a patch of forest floor (they come up after rain), and the mixed mushroom cluster.";
            case TreeGroup.Vegetables: return "Vegetables and crops - roots in rows, potatoes, tomatoes, cabbages, pumpkins, corn, wheat, beans, peppers, strawberries.";
            default: return "";
        }
    }

    private void OnGUI()
    {
        scroll = EditorGUILayout.BeginScrollView(scroll);
        EditorGUILayout.HelpBox(
            "Builds low poly tree and plant prefabs. Each tree's collider is exactly its drawn wood - trunk, branches, roots - so characters " +
            "can walk right up to it; leaves get their own exact collider as Leaves Collision says. Herbs, flowers, mushrooms and vegetables " +
            "get a trigger box instead (walked through, still aimed at), in folders of their own. Every tree and plant shares one palette " +
            "texture, one emission map (for the glowing ones) and one material. Generating again updates the prefabs in place " +
            "(references and what you added to them stay).",
            MessageType.Info);

        EditorGUILayout.BeginHorizontal();
        folder = EditorGUILayout.TextField(new GUIContent("Folder", "Where the prefabs go (inside Assets). Meshes go to its Meshes subfolder."), folder);
        if (GUILayout.Button(new GUIContent("…", "Pick a folder"), GUILayout.Width(26f)))
            PickFolder();
        EditorGUILayout.EndHorizontal();
        seed = EditorGUILayout.IntField(new GUIContent("Seed", "Changes the shape of every tree; the same seed always gives the same trees."), seed);
        detail = (TreeDetail)EditorGUILayout.EnumPopup(new GUIContent("Detail",
            "High: more, smaller facets - rounder trunks, smoothly bending branches, leaf clusters of many lumps, conifer tiers " +
            "with more needle points (about 1,700 to 20,000 triangles a tree). Low: the classic low poly look with few, large " +
            "facets (about 450 to 4,500), for big forests or slower devices. Ultra: smaller facets still, for trees seen up " +
            "close (about 2,000 to 40,000; generating takes about twice as long as High). The same seed gives the same trees at every " +
            "detail, under the same names, so generating again switches them in place."), detail);

        EditorGUILayout.Space();
        EditorGUILayout.LabelField(new GUIContent("Variants", "How many different shapes of each tree to make (0: none). A dash: that " +
                                                               "species does not come in that season."), EditorStyles.boldLabel);
        EditorGUILayout.BeginHorizontal();
        GUILayout.Label("", GUILayout.Width(112f));
        foreach (TreeFoliage foliage in FoliageList)
            GUILayout.Label(new GUIContent(foliage.ToString(), LowPolyTreeCatalog.Description(foliage)), GUILayout.Width(64f));
        EditorGUILayout.EndHorizontal();
        foreach (TreeGroup group in GroupList)
        {
            int g = (int)group;
            EditorGUILayout.BeginHorizontal();
            int groupCount = GroupCount(group);
            folded[g] = !EditorGUILayout.Foldout(!folded[g], new GUIContent(LowPolyTreeCatalog.GroupName(group) + (groupCount > 0 ? $" ({groupCount})" : ""),
                GroupTip(group)), true, EditorStyles.foldoutHeader);
            if (GUILayout.Button(new GUIContent("Defaults", "The default set of this group."), EditorStyles.miniButtonLeft, GUILayout.Width(64f)))
                SetGroup(group, -1);
            if (GUILayout.Button(new GUIContent("1 Of Each", "One variant of every species of this group in every season it has."), EditorStyles.miniButtonMid, GUILayout.Width(72f)))
                SetGroup(group, 1);
            if (GUILayout.Button(new GUIContent("None", "None of this group."), EditorStyles.miniButtonRight, GUILayout.Width(48f)))
                SetGroup(group, 0);
            EditorGUILayout.EndHorizontal();
            if (folded[g])
                continue;
            foreach (TreeSpecies species in SpeciesList)
            {
                if (LowPolyTreeCatalog.Group(species) == group)
                    SpeciesRow(species);
            }
        }
        EditorGUILayout.BeginHorizontal();
        if (GUILayout.Button(new GUIContent("Defaults", "The default set: every species, " + LowPolyTreeCatalog.DefaultCount + " prefabs."), EditorStyles.miniButtonLeft))
            SetDefaults();
        if (GUILayout.Button(new GUIContent("3 Of Each", "Three variants of every species in every season it has."), EditorStyles.miniButtonMid))
            SetAll(3);
        if (GUILayout.Button("None", EditorStyles.miniButtonRight))
            SetAll(0);
        EditorGUILayout.EndHorizontal();
        OptionsAndGenerate();
        EditorGUILayout.EndScrollView();
    }

    /// <summary>One species' row: its name, then a variant count under each foliage it comes in.</summary>
    private void SpeciesRow(TreeSpecies species)
    {
        EditorGUILayout.BeginHorizontal();
        GUILayout.Label(new GUIContent(LowPolyTreeCatalog.DisplayName(species), LowPolyTreeCatalog.Description(species)), GUILayout.Width(112f));
        foreach (TreeFoliage foliage in FoliageList)
        {
            if (LowPolyTreeCatalog.Supports(species, foliage))
            {
                int i = Index(species, foliage);
                counts[i] = Mathf.Clamp(EditorGUILayout.IntField(counts[i], GUILayout.Width(58f)), 0, MaxVariants);
                GUILayout.Space(6f);
            }
            else
            {
                GUILayout.Label(new GUIContent("–", LowPolyTreeCatalog.DisplayName(species) + " does not come " + foliage.ToString().ToLowerInvariant() + "."),
                    GUILayout.Width(64f));
            }
        }
        EditorGUILayout.EndHorizontal();
    }

    /// <summary>The options under the variants, Generate, and the report of the last run.</summary>
    private void OptionsAndGenerate()
    {
        EditorGUILayout.Space();
        leavesCollision = (TreeLeavesCollision)EditorGUILayout.EnumPopup(new GUIContent("Leaves Collision",
            "The wood (trunk, branches, roots, mushroom stems) always has a collider that is exactly its drawn shape - no hull " +
            "round the tree - so characters walk right up to the bark and under the branches. Which leaves get their own exact " +
            "collider too (child Leaves Collider): Solid Only - mushroom caps, coral and crystals, which characters stand on; leaves, needles and " +
            "fronds do not collide, so characters walk through the foliage. All - every tree's leaves (characters bump into leaf " +
            "clusters, rays hit them). None - the wood alone. Small plants (herbs, flowers, mushrooms, vegetables) never block: " +
            "each has a trigger box round it, which characters walk through and the player can still aim at to pick."), leavesCollision);
        lightmapUvs = EditorGUILayout.Toggle(new GUIContent("Lightmap UVs",
            "Also generate lightmap UVs, for trees placed by hand in scenes with baked lighting. Not needed for trees the world spawns."), lightmapUvs);
        resetPalette = EditorGUILayout.Toggle(new GUIContent("Reset Palette Colours",
            "Write the palette textures (the trees', their emission map and the fruit's) again. Leave off to keep colours you painted into " +
            LowPolyTreeGenerator.PaletteFile + ", " + LowPolyTreeGenerator.EmissionFile + " and " + LowPolyTreeGenerator.FruitPaletteFile + "."), resetPalette);
        comic = EditorGUILayout.Toggle(new GUIContent("Comic Copies", "Also make every tree in the comic look, in the folder Comic: a few flat tones, hard shadows and " +
            "black ink lines on the same faceted tree. Needs the Universal Render Pipeline. Copies that are there already are brought up to date in any case."), comic);
        anime = EditorGUILayout.Toggle(new GUIContent("Anime Copies", "Also make every tree in the anime look, in the folder Anime: bright colours from teal shadows to a warm " +
            "light, and fine lines on the same faceted tree. Needs the Universal Render Pipeline. Copies that are there already are brought up to date in any case."), anime);

        EditorGUILayout.Space();
        int count = PrefabCount();
        using (new EditorGUI.DisabledScope(count == 0))
        {
            if (GUILayout.Button(count == 1 ? "Generate 1 Prefab" : $"Generate {count} Prefabs", GUILayout.Height(30f)))
                Generate();
        }

        if (!string.IsNullOrEmpty(report))
        {
            EditorGUILayout.Space();
            EditorGUILayout.HelpBox(report.TrimEnd(), MessageType.None);
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Select Folder"))
                LowPolyTreeGenerator.SelectFolder(reportFolder);
            if (GUILayout.Button(new GUIContent("Create Showcase Scene", "A new scene with every tree in the folder in rows, and a camera to fly round and click them.")))
                ShowCase();
            EditorGUILayout.EndHorizontal();
        }
    }

    private int PrefabCount()
    {
        int count = 0;
        foreach ((TreeSpecies species, TreeFoliage foliage) in LowPolyTreeCatalog.Pairs())
            count += counts[Index(species, foliage)];
        return count;
    }

    private void Generate()
    {
        var requests = new List<LowPolyTreeGenerator.Request>();
        foreach ((TreeSpecies species, TreeFoliage foliage) in LowPolyTreeCatalog.Pairs())
        {
            int variants = counts[Index(species, foliage)];
            if (variants > 0)
                requests.Add(new LowPolyTreeGenerator.Request(species, foliage, variants));
        }
        var options = new LowPolyTreeGenerator.Options
        {
            Folder = folder,
            Seed = seed,
            Detail = detail,
            LightmapUvs = lightmapUvs,
            LeavesCollision = leavesCollision,
            ResetPalette = resetPalette,
            Requests = requests,
        };
        if (comic)
            options.AlsoIn.Add(TreeLook.Comic);
        if (anime)
            options.AlsoIn.Add(TreeLook.Anime);
        try
        {
            LowPolyTreeGenerator.Result result = LowPolyTreeGenerator.Generate(options);
            report = result.Report;
            reportFolder = result.Folder;
            resetPalette = false;
            Debug.Log(result.Report);
            LowPolyTreeGenerator.SelectFolder(result.Folder);
        }
        catch (ArgumentException e)
        {
            EditorUtility.DisplayDialog("Low poly trees", e.Message, "OK");
        }
    }

    private void ShowCase()
    {
        List<GameObject> prefabs = LowPolyTreeShowcaseScene.FindTrees(reportFolder);
        if (prefabs.Count == 0)
        {
            ShowNotification(new GUIContent("No tree prefabs in " + reportFolder));
            return;
        }
        if (UnityEditor.SceneManagement.EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            LowPolyTreeShowcaseScene.Create(prefabs);
    }

    private void PickFolder()
    {
        string start = AssetDatabase.IsValidFolder(folder) ? folder : "Assets";
        string chosen = EditorUtility.OpenFolderPanel("Folder for the trees", start, "");
        if (string.IsNullOrEmpty(chosen))
            return;
        chosen = chosen.Replace('\\', '/');
        string assets = Application.dataPath.Replace('\\', '/');
        if (chosen == assets || chosen.StartsWith(assets + "/", StringComparison.Ordinal))
            folder = "Assets" + chosen.Substring(assets.Length);
        else
            ShowNotification(new GUIContent("Pick a folder inside Assets"));
    }
}
#endif
