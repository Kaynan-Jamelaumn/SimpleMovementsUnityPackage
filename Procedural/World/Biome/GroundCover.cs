using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>One kind of grass in a <see cref="GroundCover"/>'s mix.</summary>
[Serializable]
public class GroundCoverKind
{
    [Tooltip("The kind of grass: an asset of the Grass Painter (Tools > SimpleMovements > Scene), made from the prefab of a tuft, a flower or a small plant.")]
    public GrassType type;
    [Tooltip("How often it is picked, next to the other kinds of this mix.")]
    public float share = 1f;
    [Tooltip("Factor on the kind's own height range (x = smallest, y = tallest).")]
    public Vector2 height = Vector2.one;
    [Tooltip("Factor on the kind's own width range.")]
    public Vector2 width = Vector2.one;
}

/// <summary>
/// Grass and small plants that cover the ground of a biome: a mix of the Grass Painter's kinds of grass
/// (<see cref="GrassType"/>), planted by the painter's own planter (<see cref="GrassPlanter"/>) and drawn by its renderer
/// (<see cref="GrassField"/>) - hundreds of thousands of tufts without a GameObject. Where they grow is decided by the same
/// rules as for placed objects (<see cref="BiomeObject"/>). A biome can have several: a meadow, flowers in its clearings,
/// reeds along the water.
/// </summary>
[Serializable]
public class GroundCover
{
    public bool enabled = true;
    [Tooltip("What you call it.")]
    public string name = "Grass";

    [Tooltip("The kinds of grass and how much of each.")]
    public List<GroundCoverKind> kinds = new List<GroundCoverKind>();

    [Header("Density")]
    [Tooltip("Tufts per square metre where nothing thins them out. As in the Grass Painter: about 8 covers the ground.")]
    [Range(0.05f, 60f)] public float density = 8f;
    [Tooltip("0 = even. 1 = soft bare patches in between, about Patch Size across. As in the Grass Painter.")]
    [Range(0f, 1f)] public float patchiness = 0.35f;
    [Tooltip("Size of those patches, metres.")]
    [Range(0.5f, 60f)] public float patchSize = 6f;
    [Tooltip("Smooth noise on top: larger areas with more and with less of it.")]
    public DensityNoiseRules densityNoise = new DensityNoiseRules { enabled = false, scale = 60f, coverage = 0.6f };
    [Tooltip("How it follows the biome's clearings and thick patches (the biome's Clearings & Patches).")]
    public PatternRules pattern = new PatternRules { clearings = ClearingResponse.Ignores, patches = 0.4f };

    [Header("Look")]
    [Tooltip("Multiplies the colours of the grass's material. White: as they are.")]
    public Color tint = Color.white;

    [Header("Room")]
    [Tooltip("Room kept free around trunks, rocks and other placed objects, metres. Below 0 = the grass may grow into them.")]
    public float gapToObjects = 0.05f;

    [Header("Biomes")]
    [Tooltip("Which biomes (besides this one) it also grows in, which it avoids, and how it treats biome borders.")]
    public BiomeRules biomes = new BiomeRules { borderDistance = 12f };
    [Tooltip("0 = grows right up to the biome's border, where it mixes with the neighbour's grass; 1 = thins out toward the border (within Border Distance).")]
    [Range(0f, 1f)] public float biomeCenterPreference = 0f;

    [Header("Height")]
    [Tooltip("Altitude limits, height within the biome, height above water, and where in the land's shape it grows.")]
    public AltitudeRules altitude = new AltitudeRules();

    [Header("Slope")]
    [Tooltip("Steepest ground it grows on (degrees).")]
    [Range(0f, 90f)] public float slopeThreshold = 40f;
    [Tooltip("Minimum slope, preferred slope range and allowed surface kinds.")]
    public SlopeRules slope = new SlopeRules();

    [Header("Water")]
    [Tooltip("Dry land, near/away from water, shoreline, or in water, with distance and depth limits. In water it always stands on the bottom.")]
    public WaterRules water = new WaterRules();

    [Header("Climate")]
    [Tooltip("Limits by climate moisture, temperature and ground wetness.")]
    public ClimateRules climate = new ClimateRules();

    [Header("Distances To Features")]
    [Tooltip("Keep within, or away from, water bodies, cliffs, or features your game registers (roads, paths, settlements).")]
    public List<FeatureDistanceRule> featureDistances = new List<FeatureDistanceRule>();

    [Header("Own Rules")]
    [Tooltip("Rules of your own: assets derived from PlacementRule, or Placement Curves (Create > SimpleMovements > World).")]
    public List<PlacementRule> ownRules = new List<PlacementRule>();

    [Header("Random Seed")]
    [Tooltip("Follow the world seed or use a fixed one, and reshuffle this cover alone.")]
    public SeedRules seed = new SeedRules();

    /// <summary>It has a kind of grass that can be drawn, and any density.</summary>
    public bool HasGrass
    {
        get
        {
            if (!enabled || density <= 0f || kinds == null)
                return false;
            foreach (GroundCoverKind kind in kinds)
                if (kind != null && kind.type != null && kind.type.Ready && kind.share > 0f)
                    return true;
            return false;
        }
    }
}
