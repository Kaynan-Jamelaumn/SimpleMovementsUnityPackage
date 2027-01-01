#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// World > Biome Library: ready-made biomes to pick from, each with a picture - grassland, forest, desert, dunes, swamp, mountains, tundra, enchanted and corrupted
/// woods, beaches, reefs... - and ready-made worlds of several of them. One button adds what is ticked to the Terrain Generator of the scene, complete with land,
/// climate, weather, ground, trees, plants, rocks and water. This part has what the window knows and does; how it is drawn is in BiomeLibraryWindow.Drawing.cs.
/// </summary>
public sealed partial class BiomeLibraryWindow : EditorWindow
{
    [SerializeField] private TerrainGenerator generator;
    [SerializeField] private string search = "";
    /// <summary>The shelf that is shown; -1 = all of them.</summary>
    [SerializeField] private int shelf = -1;
    /// <summary>The names of the biomes that are ticked, in the order in which they were.</summary>
    [SerializeField] private List<string> chosen = new List<string>();
    /// <summary>The biome that is described at the side.</summary>
    [SerializeField] private string shown = "Grassland";
    [SerializeField] private bool replace, turnOnSea = true, turnOnVolcanoes = true, fitTextures = true, balance = true;

    private SearchField field;
    private Done done;

    /// <summary>What was added last, and what there is to say about it.</summary>
    private sealed class Done
    {
        public readonly List<MadeBiome> Made = new List<MadeBiome>();
        public readonly List<string> Missing = new List<string>();
        /// <summary>How much of the land or the sea each biome has; empty: it was not measured.</summary>
        public Dictionary<Biome, float> Shares = new Dictionary<Biome, float>();
    }

    // ------------------------------------------------------------------ opening

    [MenuItem(SMMenu.World + "Biome Library...", false, SMMenu.Order.World + 39)]
    private static void OpenFromMenu() => Open();

    /// <summary>Shows the library, for a generator or for the one in the scene.</summary>
    public static void Open(TerrainGenerator generator = null)
    {
        var window = GetWindow<BiomeLibraryWindow>("Biome Library");
        window.minSize = new Vector2(420f, 420f);
        if (generator != null)
            window.generator = generator;
        window.done = null;
        window.Show();
    }

    private void OnEnable()
    {
        field = new SearchField();
        wantsMouseMove = true;
        BiomeMaker.Forget();
        BiomePictures.Forget();
    }

    private void OnProjectChange()
    {
        BiomeMaker.Forget();
        BiomePictures.Forget();
        Repaint();
    }

    private void OnHierarchyChange() => Repaint();

    // ------------------------------------------------------------------ what is there and what is wanted

    private List<BiomeRecipe> Wanted => chosen.Select(BiomeLibrary.Named).Where(r => r != null).ToList();

    private static int CountIn(TerrainGenerator g) => g == null || g.BiomeDefinitions == null ? 0 : g.BiomeDefinitions.Count(b => b?.BiomePrefab != null);

    /// <summary>The biome of the world that was made from a recipe, by its name; null = there is none.</summary>
    private Biome InWorld(BiomeRecipe recipe)
    {
        if (generator == null || generator.BiomeDefinitions == null)
            return null;
        foreach (BiomeInstance entry in generator.BiomeDefinitions)
            if (entry?.BiomePrefab != null && entry.BiomePrefab.name == recipe.Name)
                return entry.BiomePrefab;
        return null;
    }

    private bool Fits(BiomeRecipe recipe)
    {
        if (search.Trim().Length == 0)
            return shelf < 0 || (int)recipe.Shelf == shelf;
        foreach (string word in search.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
            if (!Has(recipe.Name, word) && !Has(recipe.Text, word) && !Has(BiomeLibrary.NameOf(recipe.Shelf), word) && !recipe.Parts.Any(p => p.Plants.Any(n => Has(n, word))))
                return false;
        return true;
    }

    private static bool Has(string text, string word) => text != null && text.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0;

    private void Toggle(BiomeRecipe recipe)
    {
        if (!chosen.Remove(recipe.Name))
            chosen.Add(recipe.Name);
        done = null;
    }

    private static bool NeedsSea(BiomeRecipe r) => r.Placement == BiomePlacement.Beach || r.Placement == BiomePlacement.Ocean;

    /// <summary>Why the ticked biomes cannot be added now, or null.</summary>
    private string Problem(List<BiomeRecipe> wanted)
    {
        if (generator == null)
            return "There is no Terrain Generator in the open scene. Open the scene of your world.";
        if (Application.isPlaying)
            return "The game is running. Stop it first: what is changed now would be lost.";
        if (wanted.Count == 0)
            return null;
        int all = (replace ? 0 : CountIn(generator)) + wanted.Count;
        if (all > BiomeLibrary.MostBiomes)
            return $"That would be {all} biomes, and a world can have {BiomeLibrary.MostBiomes}. Tick fewer, or replace those there are.";
        if ((replace || CountIn(generator) == 0) && wanted.All(r => r.Placement != BiomePlacement.Land))
            return "Tick at least one biome of the land, too: beaches, seas and volcanoes lie beside others.";
        return null;
    }

    // ------------------------------------------------------------------ adding

    private void AddChosen()
    {
        List<BiomeRecipe> wanted = Wanted;
        int there = CountIn(generator);
        if (replace && there > 0 && !EditorUtility.DisplayDialog("Replace All Biomes", $"Take the {there} biomes there are now, with everything listed in them, out of the Terrain Generator and put {wanted.Count} ready-made ones in their place?\n\n" +
                "Their Biome assets stay in the project, and Undo brings them back.", "Replace", "Cancel"))
            return;

        Undo.IncrementCurrentGroup();
        int group = Undo.GetCurrentGroup();
        List<MadeBiome> made;
        try
        {
            made = BiomeMaker.AddTo(generator, wanted, (what, part) => !EditorUtility.DisplayCancelableProgressBar("Biome Library", what, part), replace);
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }
        if (made == null)
        {
            ShowNotification(new GUIContent("Stopped. Nothing was changed."));
            return;
        }
        Switch(wanted);
        Dictionary<Biome, float> shares = balance ? Balance(made) : new Dictionary<Biome, float>();
        Undo.SetCurrentGroupName(made.Count == 1 ? "Add " + made[0].Recipe.Name : $"Add {made.Count} Biomes");
        Undo.CollapseUndoOperations(group);

        done = new Done { Shares = shares };
        done.Made.AddRange(made);
        done.Missing.AddRange(made.SelectMany(m => m.Missing).Distinct());
        chosen.Clear();
        detailsScroll = Vector2.zero;
        Repaint();
    }

    /// <summary>Weighs the new biomes so that each gets its part of this world. (Stopping it only leaves them at the weights they have.)</summary>
    private Dictionary<Biome, float> Balance(List<MadeBiome> made)
    {
        try
        {
            return BiomeBalance.Balance(generator, made.ToDictionary(m => m.Entry.BiomePrefab, m => m.Recipe.Part),
                part => !EditorUtility.DisplayCancelableProgressBar("Biome Library", "Giving every biome its part of the world", part));
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }
    }

    /// <summary>Turns on what the new biomes need.</summary>
    private void Switch(List<BiomeRecipe> wanted)
    {
        bool sea = turnOnSea && wanted.Any(NeedsSea), volcanoes = turnOnVolcanoes && wanted.Any(r => r.Placement == BiomePlacement.Volcanic);
        BiomeMaker.Set(generator, so =>
        {
            if (sea)
            {
                so.FindProperty("enableWater").boolValue = true;
                so.FindProperty("enableOceans").boolValue = true;
            }
            if (volcanoes)
                so.FindProperty("enableVolcanoes").boolValue = true;
            if (balance)
                so.FindProperty("useWeightedBiome").boolValue = true;
            SerializedProperty size = so.FindProperty("terrainTextureSize");
            if (fitTextures && size.floatValue <= 0f)
                size.floatValue = BiomeMaker.GroundSize;
        });
    }

    private bool SeaIsOff => generator != null && !(generator.EnableWater && generator.EnableOceans);
    private bool VolcanoesAreOff => generator != null && !new SerializedObject(generator).FindProperty("enableVolcanoes").boolValue;
    private bool TexturesAreAutomatic => generator != null && new SerializedObject(generator).FindProperty("terrainTextureSize").floatValue <= 0f;
}
#endif
