#if UNITY_EDITOR
using System.Collections.Generic;
using ProceduralDungeon;
using UnityEngine;

// The ready-made biomes along the sea and under it (see BiomeLibrary.cs).
public static partial class BiomeLibrary
{
    private static IEnumerable<BiomeRecipe> Sea()
    {
        // ------------------------------------------------------------------ beaches: along the coast, wherever it is no cliff
        yield return new BiomeRecipe
        {
            Name = "Beach", Shelf = BiomeShelf.Sea, Ground = "SandBeach", Placement = BiomePlacement.Beach,
            Layers = Over(Patch("SandSmooth", 0.34f, 22f, 0.9f), Patch("SandShells", 0.16f, 7f, 0.5f), Cliff("CliffSand", 38f, 50f), Hollow("SandReef", -6f, -1f), Shore("SandWet", 0.45f, 0.85f)),
            Text = "Lies along the sea: soft sand and low dunes with palms, shells, driftwood and a stranded boat, going down into shallow water.",
            Landform = LandformType.Dunes, Amplitude = 1f, Frequency = 5f, Persistence = 0.35f,
            Temperature = 0.7f, Moisture = 0.55f, TemperatureTolerance = 0.35f, MoistureTolerance = 0.5f, ErosionResistance = 0.15f, RainfallErosion = 0.6f, Lakes = 0f, Ponds = 0f, Springs = 0f,
            Beach = new BiomeBeach(), Weather = BiomeWeatherPreset.Coast, Growth = PatternPresets.Even,
            Parts = Parts(
                Grow(Seaside, 6f, "Palm").With(Palms),
                Grow(Seaside, 2.6f, "CoconutPalm").With(Palms),
                Grass(CoverPresets.DryTufts, 4f, "Dune Grass").WithCover(DuneGrass),
                Put(Shells, 5f, StoneLook.Sandstone, DungeonPrimitive.SeaShells),
                Grow(Driftwood, 1f, "FallenLog"),
                Put(Valley, 1f, StoneLook.Sandstone, DungeonPrimitive.Rowboat).With(Stranded),
                Put(Kelp, 0.4f, StoneLook.Sandstone, DungeonPrimitive.Seaweed).AsPlants(true).With(InTheSea),
                Put(Rock, 0.15f, StoneLook.Sandstone, DungeonPrimitive.Boulder).Sized(0.25f, 0.8f),
                Put(Boulder, 1.2f, StoneLook.Sandstone, DungeonPrimitive.Boulder).Only(0, 1, 3).Sized(1f, 2.4f)),
        };
        yield return new BiomeRecipe
        {
            Name = "Rocky Shore", Shelf = BiomeShelf.Sea, Ground = "Pebbles", Placement = BiomePlacement.Beach,
            Layers = Over(Patch("SandStony", 0.32f, 14f, 0.5f), Patch("CliffGrey", 0.18f, 10f, 0.3f), Cliff("CliffGrey", 30f, 42f), Shore("SandWet", 0.5f, 0.9f)),
            Text = "The beach of cold coasts: pebbles, boulders and driftwood, with kelp in the water. Next to a warm Beach the climate decides which one a coast gets.",
            Landform = LandformType.Plains, Amplitude = 0.6f, Frequency = 5f, Persistence = 0.4f,
            Temperature = 0.22f, Moisture = 0.5f, TemperatureTolerance = 0.3f, MoistureTolerance = 0.5f, ErosionResistance = 0.6f, RainfallErosion = 0.6f, Lakes = 0f, Ponds = 0f, Springs = 0f,
            Beach = new BiomeBeach { width = 28f, underWater = 22f, rockyShores = 0.5f, edge = 10f }, Weather = BiomeWeatherPreset.Coast, Growth = PatternPresets.Even,
            Parts = Parts(
                Grow(Lone, 2f, "Pine", "DeadTree").With(BehindTheSurf),
                Grass(CoverPresets.DryTufts, 1.2f, "Alpine Grass", "Dune Grass").WithCover(DuneGrass),
                Grow(Driftwood, 1.4f, "FallenLog"),
                Put(Valley, 1f, StoneLook.Shore, DungeonPrimitive.Anchor).Only(0, 1).With(Stranded),
                Put(Kelp, 0.8f, StoneLook.Shore, DungeonPrimitive.Seaweed).AsPlants(true).With(InTheSea).Sized(0.9f, 1.8f),
                Put(Rock, 0.5f, StoneLook.Shore, DungeonPrimitive.Boulder).Sized(0.25f, 0.9f).With(AnyShore),
                Put(Boulder, 3f, StoneLook.Shore, DungeonPrimitive.Boulder).Only(0, 1, 3).Sized(1.2f, 3f).With(AnyShore)),
        };

        // ------------------------------------------------------------------ under the sea
        yield return new BiomeRecipe
        {
            Name = "Deep Sea", Shelf = BiomeShelf.Sea, Ground = "Seabed", Placement = BiomePlacement.Ocean,
            Layers = Over(Patch("SandDeep", 0.40f, 30f, 0.8f), Patch("SeaMoss", 0.14f, 14f, 0.5f), Cliff("CliffSea", 26f, 38f)),
            Text = "The usual bottom of the sea: rippled sand with stones, a little seaweed and sunken anchors.",
            Landform = LandformType.SeaPlain, Amplitude = 10f, Frequency = 0.8f, Persistence = 0.5f,
            TemperatureTolerance = 0.5f, MoistureTolerance = 0.5f, Weight = 0.74f, Part = 1.7f, Growth = PatternPresets.Meadow,
            Parts = Parts(
                Put(Kelp, 0.3f, StoneLook.Shore, DungeonPrimitive.Seaweed).AsPlants(true).With(InTheSea).Sized(0.9f, 1.8f),
                Grass(CoverPresets.Seagrass, 0.4f, "Seagrass"),
                Put(Coral, 0.12f, StoneLook.Shore, DungeonPrimitive.Boulder).Sized(0.4f, 2f),
                Put(Valley, 1f, StoneLook.Shore, DungeonPrimitive.Anchor).Only(0, 1).With(Sunken)),
        };
        yield return new BiomeRecipe
        {
            Name = "Sea Ravines", Shelf = BiomeShelf.Sea, Ground = "SandDeep", Placement = BiomePlacement.Ocean,
            Layers = Over(Patch("SeaMoss", 0.26f, 18f, 0.5f), Patch("Seabed", 0.20f, 22f, 0.7f), Cliff("CliffSea", 22f, 34f, 2.2f)),
            Text = "Rocky ground under the sea, cut by deep ravines.",
            Landform = LandformType.SeaRavines, Amplitude = 22f, Frequency = 0.8f, Persistence = 0.5f,
            Temperature = 0.4f, TemperatureTolerance = 0.5f, MoistureTolerance = 0.5f, Weight = 0.48f, Growth = PatternPresets.OpenWoodland,
            Parts = Parts(
                Put(Kelp, 0.5f, StoneLook.Shore, DungeonPrimitive.Seaweed).AsPlants(true).With(InTheSea).Sized(1f, 2.4f),
                Put(Coral, 0.12f, StoneLook.Shore, DungeonPrimitive.Boulder).Sized(0.5f, 2.6f),
                Put(Coral, 0.02f, StoneLook.Shore, DungeonPrimitive.GiantClam)),
        };
        yield return new BiomeRecipe
        {
            Name = "Coral Reef", Shelf = BiomeShelf.Sea, Ground = "SandReef", Placement = BiomePlacement.Ocean,
            Layers = Over(Patch("ReefBed", 0.48f, 14f, 0.35f), Patch("SeagrassBed", 0.12f, 11f, 0.5f), Cliff("ReefBed", 24f, 36f, 1.4f)),
            Text = "Shallow, warm water over gardens of coral, giant clams and seagrass.",
            Landform = LandformType.SeaReef, Amplitude = 30f, Frequency = 0.8f, Persistence = 0.5f,
            Temperature = 0.85f, TemperatureTolerance = 0.25f, MoistureTolerance = 0.5f, Weight = 2.31f, Growth = PatternPresets.Woodland,
            Parts = Parts(
                Put(Coral, 5f, StoneLook.Shore, DungeonPrimitive.CoralReef).AsPlants().With(EverywhereInTheReef).With(SunkIn).Sized(0.9f, 2.6f),
                Grow(Coral, 0.4f, "CoralFungus").With(EverywhereInTheReef).Sized(0.4f, 1f),
                Put(Coral, 0.10f, StoneLook.Shore, DungeonPrimitive.GiantClam).AsPlants(),
                Put(Kelp, 0.5f, StoneLook.Shore, DungeonPrimitive.Seaweed).AsPlants(true).With(InTheSea),
                Grass(CoverPresets.Seagrass, 0.8f, "Seagrass").Tall(0.6f, 1f),
                Put(Coral, 0.12f, StoneLook.Shore, DungeonPrimitive.Boulder).Sized(0.4f, 1.8f)),
        };
        yield return new BiomeRecipe
        {
            Name = "Kelp Sea", Shelf = BiomeShelf.Sea, Ground = "SeaMoss", Placement = BiomePlacement.Ocean,
            Layers = Over(Patch("SeagrassBed", 0.30f, 16f, 0.6f), Patch("SandDeep", 0.24f, 14f, 0.5f), Cliff("CliffSea", 24f, 36f)),
            Text = "Cold, rocky ground with forests of kelp.",
            Landform = LandformType.SeaRocky, Amplitude = 8f, Frequency = 1.2f, Persistence = 0.5f,
            Temperature = 0.2f, TemperatureTolerance = 0.35f, MoistureTolerance = 0.5f, Weight = 1.11f, Growth = PatternPresets.OpenWoodland,
            Parts = Parts(
                Put(Kelp, 2.4f, StoneLook.Shore, DungeonPrimitive.Seaweed).AsPlants(true).With(InTheSea).Sized(1.6f, 4f),
                Grass(CoverPresets.Seagrass, 0.6f, "Seagrass").Tall(1f, 1.6f),
                Put(Coral, 0.2f, StoneLook.Shore, DungeonPrimitive.Boulder).Sized(0.5f, 2.6f)),
        };
        yield return new BiomeRecipe
        {
            Name = "Tropical Lagoon", Shelf = BiomeShelf.Sea, Ground = "SandReef", Placement = BiomePlacement.Ocean,
            Layers = Over(Patch("SeagrassBed", 0.20f, 16f, 0.6f), Patch("ReefBed", 0.16f, 10f, 0.3f), Cliff("ReefBed", 26f, 38f, 1.4f)),
            Text = "Shallow, clear water over white sand, with small gardens of coral, starfish and giant clams: made to swim and dive in.",
            Landform = LandformType.SeaPlain, Amplitude = 4f, Frequency = 1f, Persistence = 0.5f, BaseElevation = 26f,
            Temperature = 0.9f, TemperatureTolerance = 0.25f, MoistureTolerance = 0.5f, Weight = 3.43f, Part = 0.9f, Growth = PatternPresets.Meadow,
            Parts = Parts(
                Put(Coral, 1.8f, StoneLook.Shore, DungeonPrimitive.CoralReef).AsPlants().With(SunkIn).Sized(0.7f, 2f),
                Put(Coral, 0.7f, StoneLook.Sandstone, DungeonPrimitive.SeaShells).AsPlants().Sized(0.8f, 1.6f),
                Put(Coral, 0.07f, StoneLook.Shore, DungeonPrimitive.GiantClam).AsPlants(),
                Grass(CoverPresets.Seagrass, 0.35f, "Seagrass").Tall(0.4f, 0.8f),
                Put(Coral, 0.08f, StoneLook.Shore, DungeonPrimitive.Boulder).Sized(0.3f, 1.4f)),
        };
        yield return new BiomeRecipe
        {
            Name = "Seagrass Meadow", Shelf = BiomeShelf.Sea, Ground = "SeagrassBed", Placement = BiomePlacement.Ocean,
            Layers = Over(Patch("SandReef", 0.26f, 18f, 0.5f), Patch("SeaMoss", 0.18f, 13f, 0.6f), Cliff("CliffSea", 28f, 40f)),
            Text = "Meadows under the sea: wide fields of waving seagrass between banks of pale sand.",
            Landform = LandformType.SeaPlain, Amplitude = 6f, Frequency = 0.9f, Persistence = 0.5f, BaseElevation = 19f,
            Temperature = 0.6f, TemperatureTolerance = 0.3f, MoistureTolerance = 0.5f, Weight = 0.6f, Growth = PatternPresets.Meadow,
            Parts = Parts(
                Grass(CoverPresets.Seagrass, 2f, "Seagrass").Tall(0.7f, 1.3f),
                Put(Kelp, 0.35f, StoneLook.Shore, DungeonPrimitive.Seaweed).AsPlants(true).With(InTheSea),
                Put(Coral, 0.35f, StoneLook.Sandstone, DungeonPrimitive.SeaShells).AsPlants().Sized(0.8f, 1.5f),
                Put(Coral, 0.09f, StoneLook.Shore, DungeonPrimitive.Boulder).Sized(0.4f, 1.8f)),
        };
        yield return new BiomeRecipe
        {
            Name = "Frozen Sea", Shelf = BiomeShelf.Sea, Ground = "SandDeep", Placement = BiomePlacement.Ocean,
            Layers = Over(Patch("Pebbles", 0.22f, 15f, 0.5f), Patch("SeaMoss", 0.12f, 12f, 0.5f), Cliff("CliffSea", 26f, 38f)),
            Text = "Dark, ice-cold water. Icebergs drift on it, most of them larger than a house.",
            Landform = LandformType.SeaPlain, Amplitude = 9f, Frequency = 0.8f, Persistence = 0.5f,
            Temperature = 0.06f, TemperatureTolerance = 0.25f, MoistureTolerance = 0.5f, Weight = 7.05f, Part = 0.9f, Growth = PatternPresets.Even,
            Parts = Parts(
                Put(Boulder, 1f, StoneLook.Ice, DungeonPrimitive.Boulder).Only(0, 1, 2, 3).With(Drifting).Sized(5f, 13f),
                Put(Boulder, 1f, StoneLook.Ice, DungeonPrimitive.Boulder).Only(0, 2, 4).With(Drifting).With(Floes).Sized(1.2f, 3.4f),
                Put(Kelp, 0.3f, StoneLook.Shore, DungeonPrimitive.Seaweed).AsPlants(true).With(InTheSea).Sized(1f, 2.2f),
                Put(Coral, 0.18f, StoneLook.Shore, DungeonPrimitive.Boulder).Sized(0.5f, 2.4f)),
        };
        yield return new BiomeRecipe
        {
            Name = "Sunken Ruins", Shelf = BiomeShelf.Sea, Ground = "Seabed", Placement = BiomePlacement.Ocean,
            Layers = Over(Patch("StoneBricks", 0.20f, 11f, 0.15f), Patch("SeaMoss", 0.22f, 13f, 0.5f), Cliff("CliffSea", 26f, 38f)),
            Text = "A town the sea has taken: broken columns, statues and jars on old paving, grown over with weed.",
            Landform = LandformType.SeaPlain, Amplitude = 5f, Frequency = 0.9f, Persistence = 0.5f, BaseElevation = 17f,
            Temperature = 0.65f, TemperatureTolerance = 0.4f, MoistureTolerance = 0.5f, Weight = 0.38f, Part = 0.5f, Growth = PatternPresets.Meadow,
            Parts = Parts(
                Put(Coral, 0.30f, StoneLook.Shore, DungeonPrimitive.BrokenColumn, DungeonPrimitive.FallenColumn).Only(0, 1).With(OfARuin).Sized(1.3f, 2.1f),
                Put(Coral, 0.16f, StoneLook.Shore, DungeonPrimitive.Amphorae, DungeonPrimitive.Rubble).Only(0, 1).With(OfARuin).Sized(1f, 1.5f),
                Put(Coral, 0.04f, StoneLook.Shore, DungeonPrimitive.FishStatue, DungeonPrimitive.BeastStatue).Only(0).With(OfARuin).Sized(1.3f, 1.9f),
                Put(Kelp, 0.7f, StoneLook.Shore, DungeonPrimitive.Seaweed).AsPlants(true).With(InTheSea).Sized(1f, 2.4f),
                Grass(CoverPresets.Seagrass, 0.4f, "Seagrass"),
                Put(Coral, 0.09f, StoneLook.Shore, DungeonPrimitive.Boulder).Sized(0.4f, 2f)),
        };
        yield return new BiomeRecipe
        {
            Name = "Glowing Deep", Shelf = BiomeShelf.Sea, Ground = "AbyssGlow", Placement = BiomePlacement.Ocean,
            Layers = Over(Patch("SandDeep", 0.24f, 20f, 0.9f), Cliff("CliffDark", 24f, 36f)),
            Text = "The dark bottom of a deep sea where nothing but crystals, polyps and strange veins in the ground gives light.",
            Landform = LandformType.SeaRavines, Amplitude = 14f, Frequency = 0.9f, Persistence = 0.5f, BaseElevation = -8f,
            Temperature = 0.4f, TemperatureTolerance = 0.5f, MoistureTolerance = 0.5f, Weight = 0.2f, Part = 0.5f, Growth = PatternPresets.OpenWoodland,
            Parts = Parts(
                Put(Coral, 0.5f, StoneLook.Crystal, DungeonPrimitive.CrystalCluster).AsPlants().Sized(0.9f, 2.4f),
                Put(Coral, 0.9f, StoneLook.Crystal, DungeonPrimitive.Polyps).AsPlants().Sized(0.9f, 1.8f),
                Put(Coral, 0.12f, StoneLook.Shadow, DungeonPrimitive.Boulder).Sized(0.6f, 2.8f),
                Put(Kelp, 0.3f, StoneLook.Shore, DungeonPrimitive.Seaweed).AsPlants(true).With(InTheSea).Sized(1f, 2.6f)),
        };
    }

    // ------------------------------------------------------------------ rules of the coast

    /// <summary>Palms stand behind the surf and lean a little, in loose groups.</summary>
    private static void Palms(BiomeObject o)
    {
        o.water.minWaterDistance = 9f;
        o.water.maxWaterDistance = 60f;
        o.spacing.softSpacing = 6f;
        o.orientation.randomTilt = 9f;
        // (A beach is narrow: groups as far apart as in a forest would leave most of it without any.)
        o.clusterCount = 26;
        o.clusterRadius = 17f;
        o.clustering.outsideDensity = 0.3f;
    }

    /// <summary>Grass on the dunes at the back of a beach.</summary>
    private static void DuneGrass(GroundCover c)
    {
        c.water.placement = WaterPlacement.AwayFromWater;
        c.water.bodies = WaterBodyMask.Ocean;
        c.water.minWaterDistance = 14f;
        c.densityNoise.scale = 35f;
    }

    /// <summary>What the sea has washed up: one now and then, a little above the waves.</summary>
    private static void Stranded(BiomeObject o)
    {
        o.limits.regionSize = 320f;
        o.limits.minDistanceBetween = 180f;
        o.altitude.terrainPosition = TerrainPosition.Any;
        o.slopeThreshold = 14f;
        o.water.placement = WaterPlacement.NearWater;
        o.water.bodies = WaterBodyMask.Ocean;
        o.water.minWaterDistance = 3f;
        o.water.maxWaterDistance = 16f;
        o.orientation.mode = OrientationMode.RandomYaw;
        o.orientation.terrainAlignment = 1f;
        o.orientation.randomTilt = 8f;
        o.ground.sinkDepth = 0.12f;
        o.biomes.footprintInBiome = false;
    }

    /// <summary>What has sunk to the bottom of the sea.</summary>
    private static void Sunken(BiomeObject o)
    {
        Stranded(o);
        o.water.placement = WaterPlacement.InWater;
        o.water.minWaterDistance = 0f;
        o.water.maxWaterDistance = 0f;
        o.water.heightInWater = WaterHeightMode.OnBottom;
        o.water.minDepth = 4f;
        o.slopeThreshold = 30f;
        o.scaleRange = new Vector2(1.4f, 2.4f);
    }

    /// <summary>Ice that drifts on the sea, half of it under water.</summary>
    private static void Drifting(BiomeObject o)
    {
        o.probabilityToSpawn = 0.003f;
        o.minSpacing = 34f;
        o.isClusterable = false;
        o.orientation.mode = OrientationMode.FullyRandom;
        o.altitude.terrainPosition = TerrainPosition.Any;
        o.slopeThreshold = 90f;
        o.water.placement = WaterPlacement.InWater;
        o.water.bodies = WaterBodyMask.Ocean;
        o.water.heightInWater = WaterHeightMode.OnSurface;
        o.water.minDepth = 9f;
    }

    /// <summary>Small pieces of ice, around the large ones.</summary>
    private static void Floes(BiomeObject o)
    {
        o.probabilityToSpawn = 0.02f;
        o.minSpacing = 6f;
        o.water.minDepth = 2.5f;
    }

    /// <summary>What is left of a town: it stands and lies in groups, a little sunk in and out of plumb.</summary>
    private static void OfARuin(BiomeObject o)
    {
        o.clusterCount = 6;
        o.clusterRadius = 22f;
        o.clustering.insideDensity = 5f;
        o.clustering.outsideDensity = 0.1f;
        o.minSpacing = 4f;
        o.water.minDepth = 4f;
        o.slopeThreshold = 25f;
        o.orientation.randomTilt = 7f;
        o.ground.sinkDepth = 0.15f;
    }

    /// <summary>In the sea there is no current for it to lie along.</summary>
    private static void InTheSea(BiomeObject o)
    {
        o.water.bodies = WaterBodyMask.Ocean;
        o.water.minDepth = 0.9f;
        o.orientation.mode = OrientationMode.RandomYaw;
        o.orientation.maxTilt = 15f;
        o.slopeThreshold = 50f;
    }

    /// <summary>Not only in groups far apart: a reef is covered with it.</summary>
    private static void EverywhereInTheReef(BiomeObject o)
    {
        o.clusterCount = 14;
        o.clustering.insideDensity = 2f;
        o.clustering.outsideDensity = 0.45f;
    }

    /// <summary>The stone it grows on lies in the sand, and not on it.</summary>
    private static void SunkIn(BiomeObject o) => o.ground.sinkDepth = 0.28f;

    /// <summary>On the shore and in the shallows alike.</summary>
    private static void AnyShore(BiomeObject o)
    {
        o.water.placement = WaterPlacement.Anywhere;
        o.slopeThreshold = 40f;
    }
}
#endif
