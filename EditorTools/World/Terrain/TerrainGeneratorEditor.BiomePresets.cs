#if UNITY_EDITOR
using System.Collections.Generic;
using System.Text;
using System.IO;
using UnityEditor;
using UnityEngine;

// TerrainGeneratorEditor: the ready-made biomes of the Biome Library in this inspector's menus, and saving/loading a backup of a biome's settings (see TerrainGeneratorEditor.cs).
public partial class TerrainGeneratorEditor : Editor
{
    // --- The biomes of the Biome Library (BiomeLibrary), from the menus of this inspector: a whole one, or only its land and climate, or only its ground. ---

    /// <summary>What a biome can take over from a ready-made one.</summary>
    private static void ShowBiomePresetMenu(TerrainGenerator generator, Biome biome)
    {
        var menu = new GenericMenu();
        foreach (BiomeRecipe recipe in BiomeLibrary.All)
        {
            BiomeRecipe chosen = recipe;
            menu.AddItem(new GUIContent("Land And Climate/" + MenuPath(recipe)), false, () =>
            {
                Undo.RecordObject(biome, $"{chosen.Name}: Land And Climate");
                chosen.Shape(biome, BiomeMaker.WidthOf(generator));
                EditorUtility.SetDirty(biome);
            });
        }
        foreach (BiomeRecipe recipe in BiomeLibrary.All)
        {
            BiomeRecipe chosen = recipe;
            menu.AddItem(new GUIContent("Ground Textures/" + MenuPath(recipe)), false, () =>
            {
                Undo.RecordObject(biome, $"{chosen.Name}: Ground Textures");
                BiomeMaker.Forget();
                BiomeMaker.GiveGround(chosen, biome, null, GroundStyles.StyleFor(biome));
                EditorUtility.SetDirty(biome);
            });
        }
        int index = generator != null && generator.BiomeDefinitions != null ? System.Array.FindIndex(generator.BiomeDefinitions, d => d?.BiomePrefab == biome) : -1;
        foreach (BiomeRecipe recipe in BiomeLibrary.All)
        {
            BiomeRecipe chosen = recipe;
            var label = new GUIContent("Everything (replaces what is in it)/" + MenuPath(recipe));
            if (index < 0)
                menu.AddDisabledItem(label);
            else
                menu.AddItem(label, false, () =>
                {
                    if (EditorUtility.DisplayDialog($"Turn {biome.name} Into {chosen.Name}", $"{biome.name} gets the land, climate, water, weather and ground of {chosen.Name}, and its trees, plants, rocks and grass are replaced. Its name stays.\n\nUndo brings everything back.", "Turn Into " + chosen.Name, "Cancel"))
                        TurnInto(generator, index, chosen);
                });
        }
        menu.ShowAsContext();
    }

    private static string MenuPath(BiomeRecipe recipe) => BiomeLibrary.NameOf(recipe.Shelf) + "/" + recipe.Name;

    /// <summary>Lists the ready-made biomes, for an entry of the generator that has no Biome asset yet.</summary>
    private void ShowNewBiomeMenu(TerrainGenerator generator, int b)
    {
        var menu = new GenericMenu();
        foreach (BiomeRecipe recipe in BiomeLibrary.All)
        {
            BiomeRecipe chosen = recipe;
            menu.AddItem(new GUIContent(MenuPath(recipe)), false, () => TurnInto(generator, b, chosen));
        }
        menu.AddSeparator("");
        menu.AddItem(new GUIContent("Empty"), false, () =>
        {
            Biome made = NewBiome(generator);
            ChangeGenerator(generator, "New Biome", g => g.BiomeDefinitions[b].BiomePrefab = made);
            settingsChangedByButton = true;
        });
        menu.ShowAsContext();
    }

    /// <summary>Makes an entry of the generator a ready-made biome, with a progress bar that can stop it.</summary>
    private static void TurnInto(TerrainGenerator generator, int b, BiomeRecipe recipe)
    {
        MadeBiome made;
        try
        {
            made = BiomeMaker.TurnInto(generator, b, recipe, (what, part) => !EditorUtility.DisplayCancelableProgressBar(recipe.Name, what, part));
            if (made != null && generator.useWeightedBiome)
                BiomeBalance.Balance(generator, new Dictionary<Biome, float> { { made.Entry.BiomePrefab, recipe.Part } }, part => !EditorUtility.DisplayCancelableProgressBar(recipe.Name, "Giving it its part of the world", part));
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }
        if (made != null && made.Missing.Count > 0)
            Debug.LogWarning($"[Biome Library] {recipe.Name} is made, but this project does not have: {string.Join(", ", made.Missing)}.", generator);
    }

    /// <summary>An empty Biome asset with a name no other biome of the generator has.</summary>
    private static Biome NewBiome(TerrainGenerator generator)
    {
        var biome = ScriptableObject.CreateInstance<Biome>();
        biome.name = BiomeMaker.FreeName(generator, "New Biome");
        AssetDatabase.CreateAsset(biome, SMAssetsEditor.UniquePath(SMAssets.Biomes, biome.name + ".asset"));
        AssetDatabase.SaveAssets();
        return biome;
    }

    // --- Save/Load a full backup of a biome's tunable fields, as JSON under Assets/Resources/SimpleMovements/World/Biome Backups/. Keyed
    // by the biome asset's GUID (falling back to its name) so a rename doesn't orphan its backup. ---

    [System.Serializable]
    private class BiomeStateSnapshot
    {
        public float minHeight, maxHeight, amplitude, frequency, weight, persistence;
        public float idealTemperature, idealMoisture, temperatureTolerance, moistureTolerance;
        public float erosionResistance, rainfallErosionMultiplier;
        // Added with the water system; version 0 = older backup without them (left untouched on load).
        public int version;
        public float baseElevation;
        public bool allowsWaterBodies;
        public float lakeLikelihood, pondLikelihood, riverSpringLikelihood;
        // Version 2 adds the landform.
        public int landform;
        // Version 3 adds the placement role.
        public int placement;
        // Version 4 adds how the biome's own lakes and ponds differ.
        public WaterState lakeWater, pondWater;
        // Version 5 adds how far a beach reaches, and the ground: its textures by GUID.
        public BiomeBeach beach;
        public string ground;
        public List<GroundState> layers;
    }

    /// <summary>A <see cref="BiomeWater"/> in a backup: its material by GUID, which still finds it in another session.</summary>
    [System.Serializable]
    private class WaterState
    {
        public string look;
        public float size, depth, waves;

        public static WaterState Of(BiomeWater water)
        {
            string path = water.look != null ? AssetDatabase.GetAssetPath(water.look) : null;
            return new WaterState { look = string.IsNullOrEmpty(path) ? "" : AssetDatabase.AssetPathToGUID(path), size = water.size, depth = water.depth, waves = water.waves };
        }

        public BiomeWater Make()
        {
            string path = string.IsNullOrEmpty(look) ? null : AssetDatabase.GUIDToAssetPath(look);
            return new BiomeWater { look = string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<Material>(path), size = size, depth = depth, waves = waves };
        }
    }

    /// <summary>A <see cref="GroundLayer"/> in a backup: its texture by GUID.</summary>
    [System.Serializable]
    private class GroundState
    {
        public string texture;
        public int place;
        public float amount, size, softness, from, to, scale;

        public static GroundState Of(GroundLayer l) => new GroundState
        {
            texture = GuidOf(l.texture), place = (int)l.place, amount = l.amount, size = l.size, softness = l.softness, from = l.from, to = l.to, scale = l.scale,
        };

        public GroundLayer Make() => new GroundLayer { texture = TextureOf(texture), place = (GroundPlace)place, amount = amount, size = size, softness = softness, from = from, to = to, scale = scale };
    }

    private static string GuidOf(Object asset)
    {
        string path = asset != null ? AssetDatabase.GetAssetPath(asset) : null;
        return string.IsNullOrEmpty(path) ? "" : AssetDatabase.AssetPathToGUID(path);
    }

    private static Texture2D TextureOf(string guid)
    {
        string path = string.IsNullOrEmpty(guid) ? null : AssetDatabase.GUIDToAssetPath(guid);
        return string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    private static string BiomeBackupFolder => SMAssets.FolderPath(SMAssets.BiomeBackups);

    private static string GetBiomeBackupPath(Biome biome)
    {
        string assetPath = AssetDatabase.GetAssetPath(biome);
        string guid = !string.IsNullOrEmpty(assetPath) ? AssetDatabase.AssetPathToGUID(assetPath) : null;
        string safeName = string.IsNullOrEmpty(biome.name) ? "UnnamedBiome" : biome.name;
        string fileKey = !string.IsNullOrEmpty(guid) ? guid : safeName;
        string file = $"{safeName}_{fileKey}.json";
        // A backup made by an older version (Assets/BiomeBackups) until Organise Generated Assets moves it.
        string legacy = $"Assets/BiomeBackups/{file}";
        string current = $"{BiomeBackupFolder}/{file}";
        return !File.Exists(current) && File.Exists(legacy) ? legacy : current;
    }

    private static bool HasSavedBiomeState(Biome biome)
    {
        return biome != null && File.Exists(GetBiomeBackupPath(biome));
    }

    private static void SaveBiomeState(Biome biome)
    {
        SMAssetsEditor.Folder(SMAssets.BiomeBackups);

        BiomeStateSnapshot snapshot = new BiomeStateSnapshot
        {
            minHeight = biome.minHeight,
            maxHeight = biome.maxHeight,
            amplitude = biome.amplitude,
            frequency = biome.frequency,
            weight = biome.weight,
            persistence = biome.persistence,
            idealTemperature = biome.idealTemperature,
            idealMoisture = biome.idealMoisture,
            temperatureTolerance = biome.temperatureTolerance,
            moistureTolerance = biome.moistureTolerance,
            erosionResistance = biome.erosionResistance,
            rainfallErosionMultiplier = biome.rainfallErosionMultiplier,
            version = 5,
            landform = (int)biome.landform,
            placement = (int)biome.placement,
            baseElevation = biome.baseElevation,
            allowsWaterBodies = biome.allowsWaterBodies,
            lakeLikelihood = biome.lakeLikelihood,
            pondLikelihood = biome.pondLikelihood,
            riverSpringLikelihood = biome.riverSpringLikelihood,
            lakeWater = WaterState.Of(biome.lakeWater),
            pondWater = WaterState.Of(biome.pondWater),
            beach = biome.beach != null ? biome.beach.Copy() : new BiomeBeach(),
            ground = GuidOf(biome.texture),
            layers = biome.groundLayers == null ? new List<GroundState>() : biome.groundLayers.FindAll(l => l != null).ConvertAll(GroundState.Of),
        };

        string path = GetBiomeBackupPath(biome);
        File.WriteAllText(path, JsonUtility.ToJson(snapshot, true));
        AssetDatabase.ImportAsset(path);
        Debug.Log($"[TerrainGenerator] Saved biome state for '{biome.name}' to {path}");
    }

    private static void LoadBiomeState(Biome biome)
    {
        string path = GetBiomeBackupPath(biome);
        if (!File.Exists(path))
        {
            EditorUtility.DisplayDialog("No Saved State", $"No saved state found for '{biome.name}'. Use Save State first.", "OK");
            return;
        }

        BiomeStateSnapshot snapshot = JsonUtility.FromJson<BiomeStateSnapshot>(File.ReadAllText(path));
        if (snapshot == null)
        {
            Debug.LogError($"[TerrainGenerator] Failed to parse saved state at {path}");
            return;
        }

        Undo.RecordObject(biome, "Load Biome State");
        biome.minHeight = snapshot.minHeight;
        biome.maxHeight = snapshot.maxHeight;
        biome.amplitude = snapshot.amplitude;
        biome.frequency = snapshot.frequency;
        biome.weight = snapshot.weight;
        biome.persistence = snapshot.persistence;
        biome.idealTemperature = snapshot.idealTemperature;
        biome.idealMoisture = snapshot.idealMoisture;
        biome.temperatureTolerance = snapshot.temperatureTolerance;
        biome.moistureTolerance = snapshot.moistureTolerance;
        biome.erosionResistance = snapshot.erosionResistance;
        biome.rainfallErosionMultiplier = snapshot.rainfallErosionMultiplier;
        if (snapshot.version >= 1)
        {
            biome.baseElevation = snapshot.baseElevation;
            biome.allowsWaterBodies = snapshot.allowsWaterBodies;
            biome.lakeLikelihood = snapshot.lakeLikelihood;
            biome.pondLikelihood = snapshot.pondLikelihood;
            biome.riverSpringLikelihood = snapshot.riverSpringLikelihood;
        }
        if (snapshot.version >= 2)
        {
            biome.landform = (LandformType)snapshot.landform;
        }
        if (snapshot.version >= 3)
        {
            biome.placement = (BiomePlacement)snapshot.placement;
        }
        if (snapshot.version >= 4)
        {
            biome.lakeWater = snapshot.lakeWater.Make();
            biome.pondWater = snapshot.pondWater.Make();
        }
        if (snapshot.version >= 5)
        {
            biome.beach = snapshot.beach ?? new BiomeBeach();
            biome.texture = TextureOf(snapshot.ground) ?? biome.texture;
            biome.groundLayers = snapshot.layers == null ? new List<GroundLayer>() : snapshot.layers.ConvertAll(l => l.Make());
        }
        EditorUtility.SetDirty(biome);
        Debug.Log($"[TerrainGenerator] Loaded biome state for '{biome.name}' from {path}");
    }
}
#endif
