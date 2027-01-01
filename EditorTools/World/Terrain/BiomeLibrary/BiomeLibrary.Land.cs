#if UNITY_EDITOR
using System.Collections.Generic;
using ProceduralDungeon;
using UnityEngine;

// The ready-made biomes of the land as we know it: open, wooded, dry, cold and wet (see BiomeLibrary.cs).
public static partial class BiomeLibrary
{
    private static IEnumerable<BiomeRecipe> Land()
    {
        // ------------------------------------------------------------------ open land
        yield return new BiomeRecipe
        {
            Name = "Grassland", Shelf = BiomeShelf.OpenLand, Ground = "Grass",
            Layers = Over(Patch("GrassMeadow", 0.32f, 24f, 0.7f), Patch("Dirt", 0.09f, 7f), Cliff("CliffMossy")),
            Text = "Rolling green land with groves of oak and birch, bushes, and wild flowers in the grass.",
            Landform = LandformType.Plains, Amplitude = 4f, Frequency = 1f, Persistence = 0.4f,
            Temperature = 0.55f, Moisture = 0.45f, Weight = 0.92f, Part = 1.25f, ErosionResistance = 0.35f, RainfallErosion = 1f,
            Weather = BiomeWeatherPreset.Grassland, Growth = PatternPresets.Meadow,
            Parts = Parts(
                Grow(Wood, 0.8f, "Oak", "Birch"),
                Grow(Lone, 1f, "Oak"),
                Grow(Shrub, 0.3f, "Bush"),
                Grow(Berries, 0.05f, "BlackberryBush"),
                Grow(Herb, 0.2f, "Poppy", "Dandelion", "Chamomile"),
                Grass(CoverPresets.Meadow, 1f, "Meadow Grass"),
                Cover(CoverPresets.Flowers, 0.15f, "Poppy", "Tulip").Large(1.4f, 1.9f),
                Stones(StoneLook.Grey, 0.12f, 0.6f)),
        };
        yield return new BiomeRecipe
        {
            Name = "Plains", Shelf = BiomeShelf.OpenLand, Ground = "GrassPrairie",
            Layers = Over(Patch("GrassDry", 0.34f, 28f, 0.8f), Patch("GrassMeadow", 0.14f, 18f, 0.7f), Patch("Dirt", 0.08f, 8f), Cliff("CliffGrey")),
            Text = "Wide and nearly flat, with tall, dry grass in the wind and a lone tree now and then.",
            Landform = LandformType.Plains, Amplitude = 2.5f, Frequency = 0.8f, Persistence = 0.35f,
            Temperature = 0.62f, Moisture = 0.34f, TemperatureTolerance = 0.25f, MoistureTolerance = 0.22f, Weight = 1.32f, Part = 1.1f, ErosionResistance = 0.35f, RainfallErosion = 0.9f, Lakes = 0.7f, Ponds = 0.7f,
            Weather = BiomeWeatherPreset.Grassland, Growth = PatternPresets.Savanna,
            Parts = Parts(
                Grow(Lone, 1.4f, "Oak", "Maple"),
                Grow(Shrub, 0.12f, "Bush"),
                Grow(Herb, 0.15f, "Sunflower", "Dandelion"),
                Grass(CoverPresets.Meadow, 0.9f, "Prairie Grass"),
                Stones(StoneLook.Grey, 0.06f, 0.5f)),
        };
        yield return new BiomeRecipe
        {
            Name = "Flower Meadow", Shelf = BiomeShelf.OpenLand, Ground = "GrassMeadow",
            Layers = Over(Patch("Grass", 0.26f, 22f, 0.8f), Patch("GrassFlowers", 0.46f, 15f, 0.5f), Cliff("CliffMossy")),
            Text = "Soft hills full of poppies and tulips, with blossoming bushes and a few birches.",
            Landform = LandformType.Plains, Amplitude = 3.5f, Frequency = 1.1f, Persistence = 0.35f,
            Temperature = 0.57f, Moisture = 0.55f, TemperatureTolerance = 0.2f, MoistureTolerance = 0.2f, Weight = 1.16f, Part = 0.7f, ErosionResistance = 0.35f, RainfallErosion = 1f,
            Weather = BiomeWeatherPreset.Temperate, Growth = PatternPresets.Meadow,
            Parts = Parts(
                Grow(Wood, 0.45f, "Birch", "Oak_Blossom"),
                Grow(Shrub, 0.35f, "Bush_Blossom", "Bush"),
                Grow(Herb, 0.35f, "Lily", "Foxglove", "Bluebell", "Lavender"),
                Grass(CoverPresets.Meadow, 0.8f, "Meadow Grass").Tall(0.55f, 0.85f),
                Cover(CoverPresets.Flowers, 1.2f, "Poppy", "Tulip").Large(1.4f, 2.1f).WithCover(EverywhereInPatches),
                Stones(StoneLook.Mossy, 0.08f, 0.4f)),
        };
        yield return new BiomeRecipe
        {
            Name = "Savanna", Shelf = BiomeShelf.OpenLand, Ground = "GrassDry",
            Layers = Over(Patch("GrassPrairie", 0.36f, 26f, 0.8f), Patch("DirtRed", 0.20f, 12f), Patch("DirtCracked", 0.08f, 9f), Cliff("CliffRed")),
            Text = "Golden grass under a hot sun, with umbrella-shaped acacias far apart.",
            Landform = LandformType.Plains, Amplitude = 4f, Frequency = 0.9f, Persistence = 0.35f,
            Temperature = 0.79f, Moisture = 0.31f, TemperatureTolerance = 0.22f, MoistureTolerance = 0.2f, Weight = 7.1f, ErosionResistance = 0.3f, RainfallErosion = 0.7f, Lakes = 0.6f, Ponds = 0.8f, Springs = 0.6f,
            Weather = BiomeWeatherPreset.Grassland, Growth = PatternPresets.Savanna,
            Parts = Parts(
                Grow(Lone, 3.2f, "Acacia"),
                Grow(Dead, 0.35f, "DeadTree"),
                Grow(Shrub, 0.12f, "Bush").Leaves(Rgb(0x8f8a3c), Rgb(0xa88f45), 0.8f),
                Grass(CoverPresets.DryTufts, 4f, "Savanna Grass"),
                Put(Rock, 0.02f, StoneLook.Sandstone, DungeonPrimitive.Bones).Only(2).Sized(1f, 1.5f),
                Stones(StoneLook.Sandstone, 0.12f, 0.8f)),
        };

        // ------------------------------------------------------------------ woods
        yield return new BiomeRecipe
        {
            Name = "Forest", Shelf = BiomeShelf.Woods, Ground = "GrassForest",
            Layers = Over(Patch("ForestFloor", 0.40f, 17f, 0.5f), Patch("Moss", 0.17f, 9f), Cliff("CliffMossy")),
            Text = "Oaks, maples and birches over ferns, bushes, fallen logs and mushrooms, with clearings.",
            Landform = LandformType.Hills, Amplitude = 10f, Frequency = 1.3f, Persistence = 0.45f,
            Temperature = 0.5f, Moisture = 0.6f, Weight = 1.28f, Part = 1.3f, ErosionResistance = 0.4f, RainfallErosion = 1.1f,
            Weather = BiomeWeatherPreset.Temperate, Growth = PatternPresets.Woodland,
            Parts = Parts(
                Grow(Wood, 1.7f, "Oak", "Maple", "Birch"),
                Grow(Ancient, 1f, "AncientOak"),
                Grow(Dead, 0.4f, "DeadTree"),
                Grow(Log, 0.5f, "FallenLog"),
                Grow(Stump, 0.6f, "Stump"),
                Grow(Shrub, 0.5f, "Bush"),
                Grow(Berries, 0.05f, "BlueberryBush", "RaspberryBush"),
                Grow("Mushroom", 0.05f, "FlyAgaric", "Porcini", "Chanterelle"),
                Grass(CoverPresets.Woodland, 1f, "Woodland Grass"),
                Cover(CoverPresets.ForestFloor, 0.6f, "Fern"),
                Stones(StoneLook.Mossy, 0.1f, 0.6f)),
        };
        yield return new BiomeRecipe
        {
            Name = "Autumn Forest", Shelf = BiomeShelf.Woods, Ground = "GrassAutumn",
            Layers = Over(Patch("LeavesAutumn", 0.48f, 18f, 0.6f), Patch("LeavesThick", 0.17f, 9f), Cliff("CliffMossy")),
            Text = "Red, orange and golden trees above a carpet of fallen leaves.",
            Landform = LandformType.Hills, Amplitude = 9f, Frequency = 1.2f, Persistence = 0.45f,
            Temperature = 0.41f, Moisture = 0.53f, TemperatureTolerance = 0.18f, MoistureTolerance = 0.2f, Weight = 0.84f, Part = 0.8f, ErosionResistance = 0.4f, RainfallErosion = 1.1f,
            Weather = BiomeWeatherPreset.Temperate, Growth = PatternPresets.Woodland,
            Parts = Parts(
                Grow(Wood, 1.6f, "Oak_Autumn", "Maple_Autumn", "Birch_Autumn"),
                Grow(Ancient, 1f, "AncientOak_Autumn"),
                Grow(Log, 0.5f, "FallenLog"),
                Grow(Stump, 0.6f, "Stump"),
                Grow(Shrub, 0.45f, "Bush_Autumn"),
                Grow(Herb, 0.05f, "Pumpkin"),
                Grow("Mushroom", 0.06f, "FlyAgaric", "Porcini", "Parasol"),
                Grass(CoverPresets.Woodland, 0.6f, "Autumn Grass"),
                Cover(CoverPresets.ForestFloor, 0.6f, "Fern_Autumn"),
                Stones(StoneLook.Grey, 0.08f, 0.5f)),
        };
        yield return new BiomeRecipe
        {
            Name = "Blossom Grove", Shelf = BiomeShelf.Woods, Ground = "GrassBlossom",
            Layers = Over(Patch("Grass", 0.30f, 20f, 0.8f), Patch("PetalsBlossom", 0.26f, 11f, 0.6f), Cliff("CliffMossy")),
            Text = "Pink trees in flower, petals on the grass, and one giant tree in full bloom.",
            Landform = LandformType.Hills, Amplitude = 7f, Frequency = 1.1f, Persistence = 0.4f,
            Temperature = 0.6f, Moisture = 0.6f, TemperatureTolerance = 0.16f, MoistureTolerance = 0.18f, Weight = 3.6f, Part = 0.65f, ErosionResistance = 0.4f, RainfallErosion = 1f,
            Weather = BiomeWeatherPreset.Temperate, Growth = PatternPresets.OpenWoodland,
            Parts = Parts(
                Grow(Wood, 1.3f, "Oak_Blossom", "CloudTree_Blossom"),
                Grow(Ancient, 1f, "WorldTree_Blossom"),
                Grow(Shrub, 0.35f, "Bush_Blossom", "Bush"),
                Grow(Herb, 0.15f, "Lily", "Foxglove"),
                Grass(CoverPresets.Meadow, 0.8f, "Meadow Grass"),
                Cover(CoverPresets.Flowers, 0.3f, "Tulip").Large(1.3f, 1.8f),
                Stones(StoneLook.Grey, 0.08f, 0.6f)),
        };
        yield return new BiomeRecipe
        {
            Name = "Bamboo Grove", Shelf = BiomeShelf.Woods, Ground = "BambooFloor",
            Layers = Over(Patch("GrassForest", 0.34f, 17f, 0.6f), Patch("Moss", 0.16f, 9f), Cliff("CliffMossy")),
            Text = "Thick stands of bamboo with narrow glades, ferns and mossy stones.",
            Landform = LandformType.Hills, Amplitude = 8f, Frequency = 1.1f, Persistence = 0.4f,
            Temperature = 0.69f, Moisture = 0.68f, TemperatureTolerance = 0.16f, MoistureTolerance = 0.18f, Weight = 22.2f, Part = 0.65f, ErosionResistance = 0.4f, RainfallErosion = 1.2f, Ponds = 1.4f,
            Weather = BiomeWeatherPreset.Temperate, Growth = PatternPresets.DenseForest,
            Parts = Parts(
                Grow(Wood, 2.6f, "Bamboo"),
                Grow(Lone, 1.5f, "CloudTree"),
                Grow(Shrub, 0.2f, "Bush"),
                Grass(CoverPresets.Woodland, 0.6f, "Woodland Grass"),
                Cover(CoverPresets.ForestFloor, 0.8f, "Fern"),
                Put(Hilltop, 1f, StoneLook.Mossy, DungeonPrimitive.Cairn).Only(0),
                Stones(StoneLook.Mossy, 0.2f, 1f)),
        };
        yield return new BiomeRecipe
        {
            Name = "Redwood Forest", Shelf = BiomeShelf.Woods, Ground = "ForestNeedles",
            Layers = Over(Patch("ForestFloor", 0.36f, 18f, 0.6f), Patch("Moss", 0.24f, 11f), Cliff("CliffMossy")),
            Text = "Red giants thirty metres tall, with firs, ferns and huge fallen logs at their feet.",
            Landform = LandformType.Hills, Amplitude = 13f, Frequency = 0.9f, Persistence = 0.45f,
            Temperature = 0.45f, Moisture = 0.82f, TemperatureTolerance = 0.2f, MoistureTolerance = 0.2f, Weight = 14.8f, Part = 0.8f, ErosionResistance = 0.45f, RainfallErosion = 1.3f, Springs = 1.4f,
            Weather = BiomeWeatherPreset.Rainforest, Growth = PatternPresets.Woodland,
            Parts = Parts(
                Grow(Wood, 0.4f, "Redwood").Sized(0.6f, 1.1f),
                Grow(Wood, 0.6f, "Fir").Sized(0.35f, 0.85f),
                Grow(Log, 0.5f, "FallenLog").Sized(1.3f, 2.4f),
                Grow(Stump, 0.5f, "Stump").Sized(1.5f, 2.6f),
                Grow(Shrub, 0.3f, "Bush"),
                Grow("Mushroom", 0.04f, "Chanterelle", "Morel"),
                Cover(CoverPresets.ForestFloor, 1.6f, "Fern"),
                Grass(CoverPresets.Woodland, 0.4f, "Woodland Grass"),
                Stones(StoneLook.Mossy, 0.12f, 1f)),
        };
        yield return new BiomeRecipe
        {
            Name = "Highland Forest", Shelf = BiomeShelf.Woods, Ground = "GrassAlpine",
            Layers = Over(Patch("GrassForest", 0.34f, 20f, 0.7f), Patch("ForestNeedles", 0.22f, 13f, 0.5f), Cliff("CliffGrey", 26f, 38f)),
            Text = "Rugged uplands with ledges and ravines, under pines, firs and birches.",
            Landform = LandformType.Highlands, Amplitude = 16f, Frequency = 1f, Persistence = 0.45f,
            Temperature = 0.4f, Moisture = 0.67f, TemperatureTolerance = 0.22f, Weight = 1.12f, Part = 0.8f, ErosionResistance = 0.5f, RainfallErosion = 1.1f, Springs = 1.6f,
            Weather = BiomeWeatherPreset.Mountains, Growth = PatternPresets.Woodland,
            Parts = Parts(
                Grow(Wood, 1.4f, "Pine", "Fir", "Birch"),
                Grow(Dead, 0.5f, "DeadTree"),
                Grow(Log, 0.4f, "FallenLog"),
                Grow(Shrub, 0.3f, "Bush"),
                Grass(CoverPresets.Alpine, 0.8f, "Alpine Grass"),
                Cover(CoverPresets.ForestFloor, 0.5f, "Fern"),
                Put(Hilltop, 1f, StoneLook.Mossy, DungeonPrimitive.Menhir).Only(0, 1).Sized(1.5f, 2.5f),
                Put(Scree, 0.12f, StoneLook.Mossy, DungeonPrimitive.Boulder).Only(0, 2, 4).Sized(0.3f, 0.9f),
                Stones(StoneLook.Mossy, 0.25f, 1.6f)),
        };
        yield return new BiomeRecipe
        {
            Name = "Jungle", Shelf = BiomeShelf.Woods, Ground = "JungleFloor",
            Layers = Over(Patch("Moss", 0.24f, 12f, 0.5f), Patch("DirtMud", 0.14f, 9f), Cliff("CliffMossy"), Shore("DirtMud", 0.45f, 0.85f)),
            Text = "Tall trees with hanging vines, palms and bamboo, grown over nearly everywhere.",
            Landform = LandformType.Hills, Amplitude = 14f, Frequency = 1.4f, Persistence = 0.5f,
            Temperature = 0.85f, Moisture = 0.85f, TemperatureTolerance = 0.27f, MoistureTolerance = 0.27f, Weight = 27.8f, ErosionResistance = 0.35f, RainfallErosion = 1.6f, Ponds = 1.5f, Springs = 1.4f,
            Water = Tint(0x4fae86, 0x0d4a43), Weather = BiomeWeatherPreset.Rainforest, Growth = PatternPresets.DenseForest,
            Parts = Parts(
                Grow(Wood, 1.4f, "JungleTree"),
                Grow(Wood, 0.8f, "Palm", "Bamboo"),
                Grow(Bank, 0.6f, "Willow"),
                Grow(Log, 0.4f, "FallenLog"),
                Grow(Shrub, 0.8f, "Bush").Sized(0.8f, 1.6f).Leaves(Rgb(0x2f6b34), Rgb(0x4f8a3a), 0.6f),
                Grow("Mushroom", 0.04f, "Chanterelle", "Parasol"),
                Cover(CoverPresets.ForestFloor, 2.2f, "Fern").Tall(1.1f, 1.9f),
                Grass(CoverPresets.Woodland, 1f, "Jungle Grass"),
                Put(Valley, 1f, StoneLook.Mossy, DungeonPrimitive.BrokenColumn).Only(0, 1).Sized(1.2f, 2f),
                Stones(StoneLook.Mossy, 0.1f, 0.6f)),
        };

        // ------------------------------------------------------------------ dry land
        yield return new BiomeRecipe
        {
            Name = "Desert", Shelf = BiomeShelf.Dry, Ground = "SandStony",
            Layers = Over(Patch("SandSmooth", 0.38f, 24f, 0.7f), Patch("DirtCracked", 0.13f, 13f), Cliff("CliffSand", 32f, 44f)),
            Text = "Dry, stony ground with cacti, bleached bones and sandstone boulders.",
            Landform = LandformType.Dunes, Amplitude = 12f, Frequency = 0.8f, Persistence = 0.35f,
            Temperature = 0.85f, Moisture = 0.14f, TemperatureTolerance = 0.24f, MoistureTolerance = 0.2f, Weight = 22f, Part = 1.1f, ErosionResistance = 0.2f, RainfallErosion = 0.3f, Lakes = 0.15f, Ponds = 0.2f, Springs = 0.2f,
            Weather = BiomeWeatherPreset.Desert, Growth = PatternPresets.Barren,
            Parts = Parts(
                Grow(Cactus, 1.3f, "Cactus"),
                Grow(Cactus, 0.35f, "Cactus_Blossom"),
                Grow(Dead, 0.5f, "DeadTree"),
                Grow(Shrub, 0.04f, "Bush").Sized(0.4f, 0.8f).Leaves(Rgb(0x9a8a52), Rgb(0x857a45), 0.85f),
                Grow(Bank, 1f, "Palm"),
                Grass(CoverPresets.DryTufts, 0.6f, "Dry Grass"),
                Put(Rock, 0.03f, StoneLook.Sandstone, DungeonPrimitive.Bones).Sized(0.9f, 1.4f),
                Put(Valley, 1f, StoneLook.Sandstone, DungeonPrimitive.DragonBones).Only(0, 1).Sized(1.6f, 2.6f),
                Stones(StoneLook.Sandstone, 0.3f, 1.4f)),
        };
        yield return new BiomeRecipe
        {
            Name = "Dunes", Shelf = BiomeShelf.Dry, Ground = "SandDunes",
            Layers = Over(Patch("SandSmooth", 0.36f, 26f, 1f), Patch("SandStony", 0.07f, 12f, 0.6f)),
            Text = "A sea of sand in great waves, empty but for a rare oasis with palms.",
            Landform = LandformType.Dunes, Amplitude = 11f, Frequency = 1.8f, Persistence = 0.35f,
            Temperature = 0.88f, Moisture = 0.1f, TemperatureTolerance = 0.24f, MoistureTolerance = 0.22f, Weight = 27.5f, Part = 0.8f, ErosionResistance = 0.12f, RainfallErosion = 0.15f, Lakes = 0.12f, Ponds = 0.3f, Springs = 0f,
            Weather = BiomeWeatherPreset.Desert, Growth = PatternPresets.Barren,
            Parts = Parts(
                Grow(Bank, 2f, "Palm"),
                Grass(CoverPresets.LushBanks, 0.8f, "Meadow Grass"),
                Grass(CoverPresets.DryTufts, 0.12f, "Dry Grass"),
                Put(Valley, 1f, StoneLook.Sandstone, DungeonPrimitive.DragonSkull).Only(0).Sized(1.6f, 2.6f),
                Put(Boulder, 0.25f, StoneLook.Sandstone, DungeonPrimitive.Boulder).Only(0, 1, 3).Sized(1.2f, 2.8f)),
        };
        yield return new BiomeRecipe
        {
            Name = "Badlands", Shelf = BiomeShelf.Dry, Ground = "DirtRed",
            Layers = Over(Patch("DirtCracked", 0.30f, 18f, 0.5f), Patch("SandStony", 0.16f, 12f, 0.5f), Cliff("CliffRed", 22f, 34f, 2.2f)),
            Text = "Red tablelands and canyons with pillars of stone, dead trees and thorny scrub.",
            Landform = LandformType.Plateau, Amplitude = 18f, Frequency = 1f, Persistence = 0.4f,
            Temperature = 0.72f, Moisture = 0.17f, TemperatureTolerance = 0.2f, MoistureTolerance = 0.2f, Weight = 8f, Part = 0.75f, ErosionResistance = 0.6f, RainfallErosion = 0.8f, Lakes = 0.2f, Ponds = 0.3f, Springs = 0.5f,
            Weather = BiomeWeatherPreset.Desert, Growth = PatternPresets.Barren,
            Parts = Parts(
                Grow(Dead, 0.9f, "DeadTree"),
                Grow(Cactus, 0.5f, "Cactus"),
                Grow(Shrub, 0.05f, "Bush").Sized(0.4f, 0.8f).Leaves(Rgb(0x8d8440), Rgb(0x9a7a3c), 0.8f),
                Grass(CoverPresets.DryTufts, 0.6f, "Dry Grass"),
                Put(Boulder, 0.8f, StoneLook.Red, DungeonPrimitive.Menhir).Only(0, 1).Sized(1.2f, 3f),
                Put(Scree, 0.25f, StoneLook.Red, DungeonPrimitive.Boulder).Only(0, 2, 4).Sized(0.3f, 0.9f),
                Stones(StoneLook.Red, 0.3f, 1.4f)),
        };

        // ------------------------------------------------------------------ cold and high
        yield return new BiomeRecipe
        {
            Name = "Taiga", Shelf = BiomeShelf.Cold, Ground = "ForestNeedles",
            Layers = Over(Patch("GrassForest", 0.30f, 18f, 0.6f), Patch("Moss", 0.22f, 10f), Patch("SnowPatchy", 0.10f, 12f), Cliff("CliffGrey")),
            Text = "Endless pines and firs over needles and moss, with berries and mushrooms.",
            Landform = LandformType.Hills, Amplitude = 9f, Frequency = 1.1f, Persistence = 0.45f,
            Temperature = 0.28f, Moisture = 0.6f, TemperatureTolerance = 0.2f, Weight = 1f, ErosionResistance = 0.45f, RainfallErosion = 0.9f, Lakes = 1.4f, Ponds = 1.2f,
            Weather = BiomeWeatherPreset.FromClimate, Growth = PatternPresets.Woodland,
            Parts = Parts(
                Grow(Wood, 1.8f, "Pine", "Fir"),
                Grow(Wood, 0.2f, "Birch"),
                Grow(Dead, 0.4f, "DeadTree"),
                Grow(Log, 0.5f, "FallenLog"),
                Grow(Stump, 0.7f, "Stump"),
                Grow(Shrub, 0.2f, "Bush"),
                Grow(Berries, 0.06f, "BlueberryBush"),
                Grow("Mushroom", 0.05f, "Porcini", "Chanterelle", "Morel"),
                Cover(CoverPresets.ForestFloor, 0.8f, "Fern"),
                Grass(CoverPresets.Woodland, 0.5f, "Woodland Grass"),
                Stones(StoneLook.Mossy, 0.15f, 1f)),
        };
        yield return new BiomeRecipe
        {
            Name = "Snowy Forest", Shelf = BiomeShelf.Cold, Ground = "Snow",
            Layers = Over(Patch("SnowPacked", 0.34f, 20f, 0.9f), Patch("SnowPatchy", 0.20f, 12f, 0.5f), Cliff("CliffSnowy", 28f, 40f)),
            Text = "Pines, firs and oaks under fresh snow, with frosted logs and drifts.",
            Landform = LandformType.Hills, Amplitude = 9f, Frequency = 1.2f, Persistence = 0.45f,
            Temperature = 0.13f, Moisture = 0.7f, TemperatureTolerance = 0.2f, MoistureTolerance = 0.25f, Weight = 4.5f, Part = 0.8f, ErosionResistance = 0.5f, RainfallErosion = 0.6f,
            Weather = BiomeWeatherPreset.TundraAndSnow, Growth = PatternPresets.Woodland,
            Parts = Parts(
                Grow(Wood, 1.6f, "Pine_Snowy", "Fir_Snowy"),
                Grow(Wood, 0.3f, "Oak_Snowy"),
                Grow(Dead, 0.6f, "DeadTree_Snowy"),
                Grow(Log, 0.4f, "FallenLog_Snowy"),
                Grow(Stump, 0.5f, "Stump_Snowy"),
                Grow(Berries, 0.05f, "FrostberryBush"),
                Grow(Herb, 0.06f, "Frostbloom"),
                Grass(CoverPresets.Woodland, 0.3f, "Frosted Grass"),
                Cover(CoverPresets.ForestFloor, 0.5f, "Fern_Snowy"),
                Put(Rock, 0.1f, StoneLook.Frosted, DungeonPrimitive.SnowHeap).Only(0).Sized(0.9f, 2.4f),
                Stones(StoneLook.Frosted, 0.08f, 0.7f)),
        };
        yield return new BiomeRecipe
        {
            Name = "Snowy Plains", Shelf = BiomeShelf.Cold, Ground = "Snow",
            Layers = Over(Patch("SnowPacked", 0.42f, 30f, 1f), Patch("Ice", 0.08f, 13f, 0.3f), Cliff("CliffSnowy", 28f, 40f)),
            Text = "White and wide: drifts of snow, spikes of ice and a few bare trees.",
            Landform = LandformType.Plains, Amplitude = 4f, Frequency = 0.9f, Persistence = 0.35f,
            Temperature = 0.06f, Moisture = 0.45f, TemperatureTolerance = 0.2f, MoistureTolerance = 0.25f, Weight = 2.8f, Part = 0.9f, ErosionResistance = 0.5f, RainfallErosion = 0.5f,
            Weather = BiomeWeatherPreset.TundraAndSnow, Growth = PatternPresets.Barren,
            Parts = Parts(
                Grow(Lone, 1.6f, "Pine_Snowy", "Fir_Snowy"),
                Grow(Dead, 0.4f, "DeadTree_Snowy"),
                Grow(Herb, 0.05f, "Frostbloom"),
                Grass(CoverPresets.DryTufts, 0.8f, "Frosted Grass"),
                Put(Rock, 0.15f, StoneLook.Frosted, DungeonPrimitive.SnowHeap).Only(0).Sized(0.9f, 2.8f),
                Put(Rock, 0.04f, StoneLook.Frosted, DungeonPrimitive.IceSpikes).Sized(0.8f, 2.2f),
                Stones(StoneLook.Frosted, 0.06f, 0.7f)),
        };
        yield return new BiomeRecipe
        {
            Name = "Tundra", Shelf = BiomeShelf.Cold, Ground = "TundraMoss",
            Layers = Over(Patch("SnowPatchy", 0.32f, 20f, 0.5f), Patch("Pebbles", 0.12f, 9f), Cliff("CliffGrey", 28f, 40f)),
            Text = "Snow melting on moss and lichen, with dwarf shrubs, stones and cairns.",
            Landform = LandformType.Plains, Amplitude = 8f, Frequency = 1.2f, Persistence = 0.45f,
            Temperature = 0.16f, Moisture = 0.32f, TemperatureTolerance = 0.2f, MoistureTolerance = 0.25f, Weight = 0.96f, Part = 0.8f, ErosionResistance = 0.55f, RainfallErosion = 0.6f, Ponds = 1.6f,
            Weather = BiomeWeatherPreset.TundraAndSnow, Growth = PatternPresets.Barren,
            Parts = Parts(
                Grow(Shrub, 0.25f, "Bush_Autumn").Sized(0.3f, 0.65f),
                Grow(Lone, 1f, "Fir", "Pine_Snowy").Sized(0.3f, 0.6f),
                Grow(Dead, 0.2f, "DeadTree"),
                Grow(Herb, 0.06f, "Frostbloom", "Sage"),
                Grass(CoverPresets.Alpine, 0.5f, "Alpine Grass", "Autumn Grass").Tall(0.6f, 0.9f),
                Put(Hilltop, 1f, StoneLook.Grey, DungeonPrimitive.Cairn).Only(0, 1).Sized(1f, 1.5f),
                Stones(StoneLook.Grey, 0.3f, 1.2f)),
        };
        yield return new BiomeRecipe
        {
            Name = "Glacier Valleys", Shelf = BiomeShelf.Cold, Ground = "Snow",
            Layers = Over(Patch("SnowPacked", 0.38f, 30f, 1f), Patch("Ice", 0.12f, 24f, 0.6f), Cliff("CliffFrost", 30f, 43f, 2.6f), Cliff("CliffIce", 54f, 66f, 3f)),
            Text = "High, icy peaks with broad valleys that glaciers have carved.",
            Landform = LandformType.Glacial, Amplitude = 55f, Frequency = 1.2f, Persistence = 0.5f,
            Temperature = 0.08f, Moisture = 0.58f, TemperatureTolerance = 0.2f, MoistureTolerance = 0.25f, Weight = 2.92f, Part = 0.7f, ErosionResistance = 0.8f, RainfallErosion = 0.7f, Lakes = 1.4f, Springs = 1.5f,
            Water = Tint(0x9fe0ea, 0x1d5f86, 0.7f), Weather = BiomeWeatherPreset.TundraAndSnow, Growth = PatternPresets.Barren,
            Parts = Parts(
                Grow(Wood, 0.4f, "Fir_Snowy", "Pine_Snowy").With(BelowTheTreeLine),
                Grass(CoverPresets.Alpine, 0.25f, "Frosted Grass"),
                Put(Rock, 0.06f, StoneLook.Frosted, DungeonPrimitive.IceSpikes).Sized(0.8f, 3f),
                Put(Rock, 0.02f, StoneLook.Frosted, DungeonPrimitive.IceBlocks).Only(0).Sized(1f, 2.4f),
                Put(Rock, 0.1f, StoneLook.Frosted, DungeonPrimitive.SnowHeap).Only(0).Sized(1f, 3f),
                Put(Scree, 0.2f, StoneLook.Frosted, DungeonPrimitive.Boulder).Only(0, 2, 4).Sized(0.3f, 1f),
                Stones(StoneLook.Frosted, 0.2f, 2f)),
        };
        yield return new BiomeRecipe
        {
            Name = "Mountains", Shelf = BiomeShelf.Cold, Ground = "GrassAlpine",
            Layers = Over(Patch("GrassMeadow", 0.28f, 22f, 0.7f), Patch("Pebbles", 0.13f, 10f), Cliff("CliffGrey", 24f, 35f, 2.2f), Peak("Snow", 58f, 80f), Cliff("CliffGrey", 47f, 58f, 2.2f)),
            Text = "Bare rock, scree and boulders, with pines and alpine grass on the lower slopes.",
            Landform = LandformType.Mountains, Amplitude = 60f, Frequency = 1.5f, Persistence = 0.5f,
            Temperature = 0.35f, Moisture = 0.42f, TemperatureTolerance = 0.3f, MoistureTolerance = 0.35f, Weight = 0.56f, Part = 1.25f, ErosionResistance = 0.85f, RainfallErosion = 0.8f, Springs = 2f,
            Weather = BiomeWeatherPreset.Mountains, Growth = PatternPresets.OpenWoodland,
            Parts = Parts(
                Grow(Wood, 0.6f, "Pine", "Fir").With(BelowTheTreeLine),
                Grow(Dead, 0.4f, "DeadTree"),
                Grow(Shrub, 0.12f, "Bush").Sized(0.4f, 0.9f),
                Grow(Herb, 0.06f, "Sage", "Mint"),
                Grass(CoverPresets.Alpine, 0.8f, "Alpine Grass"),
                Put(Hilltop, 1f, StoneLook.Grey, DungeonPrimitive.Cairn).Only(0, 1).Sized(1f, 1.6f),
                Put(Scree, 0.3f, StoneLook.Grey, DungeonPrimitive.Boulder).Only(0, 2, 4).Sized(0.3f, 1.1f),
                Stones(StoneLook.Grey, 0.3f, 2.2f)),
        };

        // ------------------------------------------------------------------ wet land
        yield return new BiomeRecipe
        {
            Name = "Swamp", Shelf = BiomeShelf.Wet, Ground = "SwampMoss",
            Layers = Over(Patch("DirtMud", 0.30f, 13f, 0.5f), Patch("Moss", 0.16f, 9f), Cliff("CliffMossy"), Shore("DirtMud", 0.4f, 0.8f)),
            Text = "Low, misty wetland full of murky ponds, willows, dead trees, reeds and water lilies.",
            Landform = LandformType.Wetland, Amplitude = 2f, Frequency = 1f, Persistence = 0.3f,
            Temperature = 0.62f, Moisture = 0.9f, MoistureTolerance = 0.24f, Weight = 20.4f, Part = 0.8f, ErosionResistance = 0.25f, RainfallErosion = 1.4f, Lakes = 1.5f, Ponds = 3f, Springs = 0.6f,
            Water = Tint(0x6d7a3c, 0x232c18, 0.35f), Weather = BiomeWeatherPreset.SwampAndWetland, Growth = PatternPresets.Woodland,
            Parts = Parts(
                Grow(Wood, 0.6f, "Willow"),
                Grow(Bank, 1.2f, "Willow"),
                Grow(Dead, 4f, "DeadTree"),
                Grow(Log, 0.7f, "FallenLog"),
                Grow(Stump, 0.8f, "Stump"),
                Grow(Shrub, 0.25f, "Bush").Leaves(Rgb(0x55622f), Rgb(0x6f7436), 0.75f),
                Grow(Lily, 0.4f, "WaterLily"),
                Grow(Herb, 0.06f, "Nightshade", "Mint"),
                Grow("Mushroom", 0.06f, "ShaggyInkCap", "Glowcap"),
                Cover(CoverPresets.Reeds, 1f, "Reeds"),
                Grass(CoverPresets.LushBanks, 0.7f, "Marsh Grass"),
                Grass(CoverPresets.Woodland, 0.5f, "Marsh Grass").Tall(0.5f, 0.9f),
                Cover(CoverPresets.ForestFloor, 0.7f, "Fern").Tinted(0.85f, 0.9f, 0.65f),
                Stones(StoneLook.Mossy, 0.05f, 0.3f)),
        };
    }
}
#endif
