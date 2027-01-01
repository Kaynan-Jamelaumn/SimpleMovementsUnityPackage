#if UNITY_EDITOR
using System.Collections.Generic;
using ProceduralDungeon;
using UnityEngine;

// The ready-made biomes that are not of this world: enchanted, mushroom, corrupted and crystal woods, and the land of fire (see BiomeLibrary.cs).
public static partial class BiomeLibrary
{
    private static IEnumerable<BiomeRecipe> Magic()
    {
        yield return new BiomeRecipe
        {
            Name = "Enchanted Forest", Shelf = BiomeShelf.Magic, Ground = "GrassEnchanted",
            Layers = Over(Patch("CloverEnchanted", 0.34f, 14f, 0.6f), Patch("CrystalGround", 0.16f, 14f, 0.8f), Cliff("CliffMossy")),
            Text = "Turquoise and violet trees, glowing flowers and mushrooms, crystals, and a world tree that shines.",
            Landform = LandformType.Hills, Amplitude = 8f, Frequency = 1.1f, Persistence = 0.4f,
            Temperature = 0.53f, Moisture = 0.76f, TemperatureTolerance = 0.18f, MoistureTolerance = 0.2f, Weight = 9.2f, Part = 0.7f, ErosionResistance = 0.45f, RainfallErosion = 1f, Ponds = 1.8f, Springs = 1.3f,
            Water = Tint(0x6fe3e0, 0x3a2f8f, 0.5f), Weather = BiomeWeatherPreset.AlwaysCalm, Growth = PatternPresets.Woodland,
            Parts = Parts(
                Grow(Wood, 1.2f, "Oak", "Maple").Leaves(Rgb(0x2fa39a), Rgb(0x8f6fd6)),
                Grow(Wood, 0.2f, "CrystalTree_Glowing", "TieredMushroom_Glowing"),
                Grow(Ancient, 1f, "WorldTree_Glowing"),
                Grow(Lone, 0.35f, "MoonfruitTree", "StarfruitTree", "GemfruitTree"),
                Grow(Shrub, 0.3f, "Bush").Leaves(Rgb(0x7a5fd0), Rgb(0xd27fd0)),
                Grow(Shrub, 0.08f, "MushroomCluster_Glowing"),
                Grow(Berries, 0.06f, "GlowberryBush"),
                Grow(Herb, 0.15f, "Moonpetal", "TwilightBloom"),
                Grass(CoverPresets.Woodland, 1.2f, "Enchanted Grass"),
                Cover(CoverPresets.ForestFloor, 0.5f, "Fern").Tinted(0.45f, 0.8f, 1.95f),
                Cover(CoverPresets.SmallMushrooms, 1f, "GlowcapSingle"),
                Put(Rock, 0.05f, StoneLook.Crystal, DungeonPrimitive.Crystal).Sized(0.8f, 1.8f),
                Put(Valley, 1f, StoneLook.Crystal, DungeonPrimitive.Runestone).Only(0, 2).Sized(1.3f, 2f),
                Stones(StoneLook.Crystal, 0.06f, 0.5f)),
        };
        yield return new BiomeRecipe
        {
            Name = "Mushroom Forest", Shelf = BiomeShelf.Magic, Ground = "Mycelium",
            Layers = Over(Patch("Moss", 0.24f, 14f, 0.5f), Patch("ForestFloor", 0.20f, 12f, 0.5f), Cliff("CliffMossy")),
            Text = "Mushrooms as tall as trees over a floor of threads and little caps that glow in the dark.",
            Landform = LandformType.Hills, Amplitude = 8f, Frequency = 1.2f, Persistence = 0.45f,
            Temperature = 0.56f, Moisture = 0.86f, TemperatureTolerance = 0.22f, MoistureTolerance = 0.2f, Weight = 27.8f, Part = 0.7f, ErosionResistance = 0.4f, RainfallErosion = 1.2f, Ponds = 1.8f,
            Water = Tint(0x7fb7b0, 0x3b2a52, 0.5f), Weather = BiomeWeatherPreset.SwampAndWetland, Growth = PatternPresets.Woodland,
            Parts = Parts(
                Grow(Wood, 0.8f, "GiantMushroom", "MushroomTree", "TieredMushroom").Tagged("Tree"),
                Grow(Wood, 0.5f, "InkCap", "GiantMorel", "FunnelMushroom").Tagged("Tree"),
                Grow(Wood, 0.25f, "GiantMushroom_Glowing", "MushroomTree_Glowing", "FunnelMushroom_Glowing").Tagged("Tree"),
                Grow(Shrub, 0.3f, "MushroomCluster", "MushroomCluster_Glowing").Tagged("Mushroom"),
                Grow(Shrub, 0.08f, "CoralFungus").Tagged("Mushroom"),
                Grow("Mushroom", 0.08f, "FlyAgaric", "Glowcap", "Morel", "Parasol"),
                Cover(CoverPresets.SmallMushrooms, 3f, "FlyAgaricSingle", "PorciniSingle", "GlowcapSingle", "PuffballSingle"),
                Grass(CoverPresets.Woodland, 0.6f, "Fungal Grass"),
                Cover(CoverPresets.ForestFloor, 0.6f, "Fern").Tinted(0.8f, 0.72f, 1.7f),
                Put(Rock, 0.03f, StoneLook.Mossy, DungeonPrimitive.Polyps).Sized(0.8f, 1.8f),
                Stones(StoneLook.Mossy, 0.06f, 0.4f)),
        };
        yield return new BiomeRecipe
        {
            Name = "Corrupted Dark Forest", Shelf = BiomeShelf.Magic, Ground = "CorruptedSoil",
            Layers = Over(Patch("Corrupted", 0.30f, 15f, 0.5f), Patch("VolcanicAsh", 0.16f, 11f, 0.6f), Cliff("CliffDark", 28f, 40f)),
            Text = "A dying wood of black and violet leaves, bare trees, bones and obsidian, with glowing veins in the ground.",
            Landform = LandformType.Highlands, Amplitude = 10f, Frequency = 1.3f, Persistence = 0.5f,
            Temperature = 0.35f, Moisture = 0.84f, TemperatureTolerance = 0.2f, MoistureTolerance = 0.2f, Weight = 13.7f, Part = 0.7f, ErosionResistance = 0.5f, RainfallErosion = 1.2f, Ponds = 1.6f,
            Water = Tint(0x5b2f7a, 0x120a1c, 0.4f), Weather = BiomeWeatherPreset.SwampAndWetland, Growth = PatternPresets.Woodland,
            Parts = Parts(
                Grow(Wood, 0.7f, "DeadTree"),
                Grow(Wood, 0.8f, "Oak", "Maple").Leaves(Rgb(0x24122e), Rgb(0x4a1f52), 0.95f),
                Grow(Wood, 0.1f, "CrystalTree", "CoralFungus_Glowing"),
                Grow(Stump, 0.8f, "Stump"),
                Grow(Log, 0.4f, "FallenLog"),
                Grow(Shrub, 0.3f, "Bush").Leaves(Rgb(0x2e1838), Rgb(0x5a2660), 0.95f),
                Grow(Berries, 0.05f, "GlowberryBush"),
                Grow(Herb, 0.1f, "Nightshade", "Mandrake"),
                Grass(CoverPresets.Woodland, 0.7f, "Corrupted Grass"),
                Cover(CoverPresets.ForestFloor, 0.4f, "Fern").Tinted(0.6f, 0.28f, 1.5f),
                Put(Rock, 0.06f, StoneLook.Shadow, DungeonPrimitive.Obsidian).Only(0, 2).Sized(0.8f, 2f),
                Put(Rock, 0.02f, StoneLook.Shadow, DungeonPrimitive.Bones).Sized(1f, 1.4f),
                Put(Rock, 0.02f, StoneLook.Shadow, DungeonPrimitive.Polyps).Only(1).Sized(0.8f, 1.6f),
                Put(Rock, 0.015f, StoneLook.Shadow, DungeonPrimitive.Cocoon).Only(0, 2).Sized(0.9f, 1.4f),
                Put(Valley, 1f, StoneLook.Shadow, DungeonPrimitive.DragonSkull).Only(0).Sized(1.6f, 2.4f),
                Stones(StoneLook.Shadow, 0.1f, 0.8f)),
        };
        yield return new BiomeRecipe
        {
            Name = "Crystal Grove", Shelf = BiomeShelf.Magic, Ground = "CrystalGround",
            Layers = Over(Patch("GrassEnchanted", 0.13f, 17f, 0.9f), Patch("CrystalField", 0.32f, 12f, 0.5f), Cliff("CliffCrystal", 28f, 40f)),
            Text = "Blue uplands where trees and clusters of crystal grow from the rock.",
            Landform = LandformType.Highlands, Amplitude = 10f, Frequency = 1.1f, Persistence = 0.45f,
            Temperature = 0.3f, Moisture = 0.27f, TemperatureTolerance = 0.16f, MoistureTolerance = 0.18f, Weight = 0.4f, Part = 0.6f, ErosionResistance = 0.8f, RainfallErosion = 0.6f, Ponds = 1.2f,
            Water = Tint(0x9ae6f4, 0x3b4fa8, 0.5f), Weather = BiomeWeatherPreset.AlwaysCalm, Growth = PatternPresets.OpenWoodland,
            Parts = Parts(
                Grow(Wood, 0.6f, "CrystalTree", "CrystalTree_Glowing"),
                Grow(Lone, 0.3f, "MoonfruitTree"),
                Grow(Herb, 0.06f, "Moonpetal"),
                Grass(CoverPresets.DryTufts, 1.5f, "Crystal Grass"),
                Put(Rock, 0.9f, StoneLook.Crystal, DungeonPrimitive.Crystal).Sized(0.8f, 2.6f),
                Put(Rock, 0.4f, StoneLook.Crystal, DungeonPrimitive.CrystalCluster).Sized(1f, 3.4f),
                Put(Valley, 1f, StoneLook.Crystal, DungeonPrimitive.CrystalCluster).Only(0).Sized(4f, 6f),
                Stones(StoneLook.Crystal, 0.15f, 1f)),
        };
        yield return new BiomeRecipe
        {
            Name = "Volcanic", Shelf = BiomeShelf.Magic, Ground = "VolcanicAsh", Placement = BiomePlacement.Volcanic,
            Layers = Over(Patch("CliffDark", 0.28f, 16f, 0.4f), Patch("LavaCracks", 0.16f, 12f, 0.25f), Cliff("CliffDark", 28f, 40f)),
            Text = "Painted over volcanoes: cracked basalt with embers in it, ash, obsidian and burnt trees.",
            Landform = LandformType.Plains, Amplitude = 10f, Frequency = 1f, Persistence = 0.5f,
            Temperature = 0.6f, Moisture = 0.3f, TemperatureTolerance = 0.5f, MoistureTolerance = 0.5f, ErosionResistance = 0.9f, RainfallErosion = 0.5f, Lakes = 0.3f, Ponds = 0.3f, Springs = 0.3f,
            Weather = BiomeWeatherPreset.FromClimate, Growth = PatternPresets.Barren,
            Parts = Parts(
                Grow(Dead, 1.2f, "DeadTree"),
                Grow(Lone, 0.25f, "EmberfruitTree"),
                Grow(Herb, 0.06f, "Emberroot"),
                Put(Rock, 0.1f, StoneLook.Basalt, DungeonPrimitive.Obsidian).Sized(0.8f, 2.6f),
                Put(Rock, 0.05f, StoneLook.Basalt, DungeonPrimitive.AshHeap).Only(0).Sized(1f, 2.4f),
                Put(Scree, 0.3f, StoneLook.Basalt, DungeonPrimitive.Boulder).Only(0, 2, 4).Sized(0.3f, 1f),
                Stones(StoneLook.Basalt, 0.35f, 2f)),
        };
    }
}
#endif
