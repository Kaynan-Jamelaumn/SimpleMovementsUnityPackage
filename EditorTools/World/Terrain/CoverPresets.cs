#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>A starting point for the rules of a biome's grass and small plants (see <see cref="GroundCover"/>).</summary>
public sealed class CoverPreset
{
    public string Name;
    /// <summary>Menu path ("Grass/Meadow").</summary>
    public string Menu;
    public Action<GroundCover> Apply;

    /// <summary>A new cover with these rules. What <paramref name="old"/> had besides rules stays: its name, kinds of grass and colour.</summary>
    public GroundCover Make(GroundCover old = null)
    {
        var cover = new GroundCover { name = Name };
        Apply(cover);
        if (old == null)
            return cover;
        cover.enabled = old.enabled;
        cover.name = CoverPresets.All.Exists(p => p.Name == old.name) ? Name : old.name; // unless it was called like its last preset
        cover.kinds = old.kinds;
        cover.tint = old.tint;
        return cover;
    }
}

/// <summary>
/// Ready-made rules for the grass and small plants of a biome. Each starts from a fresh cover and sets only what makes this kind
/// of growth: where it is thick, thin or missing.
/// </summary>
public static class CoverPresets
{
    public const string Meadow = "Meadow Grass", Woodland = "Woodland Grass", DryTufts = "Dry Tufts", Alpine = "Alpine Grass", LushBanks = "Lush Banks",
        Flowers = "Flowers", ForestFloor = "Forest Floor", SmallMushrooms = "Small Mushrooms", Reeds = "Reeds", ShorePlants = "Shore Plants", Seagrass = "Seagrass";

    private const WaterBodyMask FreshWater = WaterBodyMask.Lake | WaterBodyMask.Pond | WaterBodyMask.River;

    public static readonly List<CoverPreset> All = new List<CoverPreset>
    {
        new CoverPreset { Name = Meadow, Menu = "Grass/Meadow (covers the ground)", Apply = c =>
        {
            c.density = 9f;
            c.patchiness = 0.3f;
            c.patchSize = 6f;
            c.slopeThreshold = 38f;
            Follow(c, ClearingResponse.Ignores, 0.3f);
        }},
        new CoverPreset { Name = Woodland, Menu = "Grass/Woodland (thick in clearings, thin under trees)", Apply = c =>
        {
            c.density = 5f;
            c.patchiness = 0.6f;
            c.patchSize = 7f;
            c.slopeThreshold = 38f;
            Follow(c, ClearingResponse.Prefers, -0.3f);
        }},
        new CoverPreset { Name = DryTufts, Menu = "Grass/Dry Tufts (savanna, desert)", Apply = c =>
        {
            c.density = 0.9f;
            c.patchiness = 0.75f;
            c.patchSize = 9f;
            c.slopeThreshold = 35f;
            Noise(c, 70f, 0.85f, 0.45f);
            Follow(c, ClearingResponse.Ignores, 0.5f);
        }},
        new CoverPreset { Name = Alpine, Menu = "Grass/Alpine (mountain slopes)", Apply = c =>
        {
            c.density = 5f;
            c.patchiness = 0.6f;
            c.patchSize = 5f;
            c.slopeThreshold = 48f;
            c.slope.usePreferredSlope = true;
            c.slope.preferredMinSlope = 0f;
            c.slope.preferredMaxSlope = 25f;
            c.slope.slopeFalloff = 18f;
            Follow(c, ClearingResponse.Ignores, 0.5f);
        }},
        new CoverPreset { Name = LushBanks, Menu = "Grass/Lush Banks (near lakes and rivers)", Apply = c =>
        {
            c.density = 11f;
            c.patchiness = 0.35f;
            c.patchSize = 5f;
            c.water.placement = WaterPlacement.NearWater;
            c.water.bodies = FreshWater;
            c.water.maxWaterDistance = 14f;
            Follow(c, ClearingResponse.Ignores, 0f);
        }},
        new CoverPreset { Name = Flowers, Menu = "Plants/Flowers (in clearings and thin places)", Apply = c =>
        {
            c.density = 1.2f;
            c.patchiness = 0.8f;
            c.patchSize = 5f;
            c.slopeThreshold = 32f;
            Noise(c, 40f, 0.9f, 0.5f);
            Follow(c, ClearingResponse.Prefers, -0.4f);
        }},
        new CoverPreset { Name = ForestFloor, Menu = "Plants/Forest Floor (ferns, low plants under trees)", Apply = c =>
        {
            c.density = 0.6f;
            c.patchiness = 0.7f;
            c.patchSize = 8f;
            c.slopeThreshold = 38f;
            Noise(c, 45f, 0.7f, 0.6f);
            Follow(c, ClearingResponse.StaysOut, 1f);
        }},
        new CoverPreset { Name = SmallMushrooms, Menu = "Plants/Small Mushrooms (in patches under trees)", Apply = c =>
        {
            c.density = 0.35f;
            c.patchiness = 0.85f;
            c.patchSize = 4f;
            c.slopeThreshold = 35f;
            Noise(c, 40f, 0.9f, 0.45f);
            Follow(c, ClearingResponse.StaysOut, 0.6f);
        }},
        new CoverPreset { Name = Reeds, Menu = "Water/Reeds (standing in shallow water)", Apply = c =>
        {
            c.density = 6f;
            c.patchiness = 0.8f;
            c.patchSize = 8f;
            c.slopeThreshold = 45f;
            c.water.placement = WaterPlacement.InWater;
            c.water.bodies = FreshWater;
            c.water.maxDepth = 0.8f;
            c.water.avoidFastFlow = 0.8f;
            Noise(c, 30f, 0.9f, 0.5f);
            Follow(c, ClearingResponse.Ignores, 0f);
        }},
        new CoverPreset { Name = ShorePlants, Menu = "Water/Shore Plants (at the water's edge)", Apply = c =>
        {
            c.density = 5f;
            c.patchiness = 0.75f;
            c.patchSize = 7f;
            c.slopeThreshold = 45f;
            c.water.placement = WaterPlacement.Shoreline;
            c.water.bodies = FreshWater;
            c.water.maxShoreDistance = 2.5f;
            Follow(c, ClearingResponse.Ignores, 0f);
        }},
        new CoverPreset { Name = Seagrass, Menu = "Water/Seagrass (on the bottom)", Apply = c =>
        {
            c.density = 4f;
            c.patchiness = 0.85f;
            c.patchSize = 9f;
            c.slopeThreshold = 45f;
            c.water.placement = WaterPlacement.InWater;
            c.water.bodies = WaterBodyMask.Ocean | WaterBodyMask.Lake;
            c.water.minDepth = 0.8f;
            c.water.maxDepth = 9f;
            Noise(c, 60f, 0.9f, 0.45f);
            Follow(c, ClearingResponse.Ignores, 0f);
        }},
    };

    public static CoverPreset Named(string name) => All.Find(p => p.Name == name);

    private static void Follow(GroundCover c, ClearingResponse clearings, float patches)
    {
        c.pattern.clearings = clearings;
        c.pattern.patches = patches;
    }

    private static void Noise(GroundCover c, float scale, float strength, float coverage)
    {
        c.densityNoise.enabled = true;
        c.densityNoise.scale = scale;
        c.densityNoise.strength = strength;
        c.densityNoise.coverage = coverage;
    }
}

/// <summary>A starting point for the open and the thick places of a biome (see <see cref="VegetationPattern"/>).</summary>
public sealed class PatternPreset
{
    public string Name, Note;
    public Action<VegetationPattern> Apply;

    public VegetationPattern Make()
    {
        var pattern = new VegetationPattern();
        Apply(pattern);
        return pattern;
    }
}

/// <summary>Ready-made <see cref="VegetationPattern"/>s, from grown over to nearly empty.</summary>
public static class PatternPresets
{
    public const string DenseForest = "Dense Forest", Woodland = "Natural Woodland", OpenWoodland = "Open Woodland", Meadow = "Meadow With Groves",
        Savanna = "Savanna", Barren = "Barren", Even = "Even";

    public static readonly List<PatternPreset> All = new List<PatternPreset>
    {
        New(DenseForest, "Grown over nearly everywhere, with a few small glades.", 0.06f, 26f, 0.3f, 0.4f, 50f),
        New(Woodland, "Woods with clearings, thickets and thinner parts in between (what a new biome starts with).", 0.15f, 35f, 0.35f, 0.5f, 45f),
        New(OpenWoodland, "As much open ground as trees, with soft edges.", 0.4f, 45f, 0.55f, 0.65f, 45f),
        New(Meadow, "Open land with groves here and there.", 0.7f, 70f, 0.5f, 0.6f, 40f),
        New(Savanna, "Wide open land, with loose groups far apart.", 0.8f, 90f, 0.7f, 0.8f, 60f),
        New(Barren, "Nearly empty: desert, tundra, rock.", 0.75f, 80f, 0.8f, 1f, 70f),
        New(Even, "No clearings and the same density everywhere: only each object's own rules count.", 0f, 35f, 0.35f, 0f, 45f),
    };

    public static PatternPreset Named(string name) => All.Find(p => p.Name == name);

    private static PatternPreset New(string name, string note, float clearings, float size, float edge, float patchiness, float patchSize) => new PatternPreset
    {
        Name = name, Note = note,
        Apply = p =>
        {
            p.clearings = clearings;
            p.clearingSize = size;
            p.clearingEdge = edge;
            p.patchiness = patchiness;
            p.patchSize = patchSize;
        },
    };
}
#endif
