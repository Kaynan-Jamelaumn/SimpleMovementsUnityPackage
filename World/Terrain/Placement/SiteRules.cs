using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Where something may grow - slope, water, height and the shape of the land, biome borders, climate, distances, own
/// rules - compiled for the worker threads from a <see cref="BiomeObject"/> or a <see cref="GroundCover"/>. Placed
/// objects and painted grass are judged by the same code (<see cref="ObjectPlacementEngine.JudgeSite"/>), so a rule means
/// the same for both.
/// </summary>
public sealed class SiteRules
{
    public float MinSlope, MaxSlope;
    public SlopeRules Slope;
    public WaterRules Water;
    public AltitudeRules Altitude;
    /// <summary>The preferred height band (Use Custom Height Preference), when it has one.</summary>
    public bool PrefersHeight;
    public float PreferredMinHeight, PreferredOptimalHeight, PreferredMaxHeight, HeightPreferenceStrength;
    public BiomeRules Biomes;
    public float BiomeCenterPreference;
    /// <summary>By biome index (see <see cref="PlacementPlan.Biomes"/>).</summary>
    public bool[] AllowedBiome, IncompatibleBiome;
    /// <summary>Its biome rules look at borders with other biomes.</summary>
    public bool UsesBorders;
    public ClimateRules Climate;
    public List<FeatureDistanceRule> Distances;

    // Your own rules (see PlacementRule); null when it has none.
    private PlacementRule[] own;
    private bool[] broken;   // the ones that failed: they no longer count

    public bool HasOwn => own != null;

    /// <summary>
    /// What the own rules say about a spot, multiplied together (0-1). A rule that throws is reported once and left out
    /// from then on, rather than leaving the chunk without anything on it.
    /// </summary>
    public float OwnFactor(in PlacementSpot spot)
    {
        float factor = 1f;
        for (int i = 0; i < own.Length && factor > 0f; i++)
        {
            if (broken[i])
                continue;
            float chance;
            try
            {
                chance = own[i].Evaluate(spot);
            }
            catch (System.Exception e)
            {
                broken[i] = true;
                Debug.LogException(e);
                continue;
            }
            factor *= chance > 0f ? Mathf.Min(1f, chance) : 0f;   // (not a number counts as 0)
        }
        return factor;
    }

    /// <summary>The rules of an object listed under <paramref name="owner"/> (main thread).</summary>
    public static SiteRules From(PlacementPlan plan, Biome owner, BiomeObject def)
    {
        var rules = new SiteRules
        {
            Slope = def.slope,
            Water = def.water,
            Altitude = def.altitude,
            PrefersHeight = def.useCustomHeightPreference,
            PreferredMinHeight = def.preferredMinHeight,
            PreferredOptimalHeight = def.preferredOptimalHeight,
            PreferredMaxHeight = def.preferredMaxHeight,
            HeightPreferenceStrength = def.heightPreferenceStrength,
            Climate = def.climate,
            Distances = def.featureDistances,
        };
        rules.Compile(plan, owner, def.biomes, def.biomeCenterPreference, def.slopeThreshold * def.slopeAvoidance, def.ownRules);
        return rules;
    }

    /// <summary>The rules of a ground cover listed under <paramref name="owner"/> (main thread).</summary>
    public static SiteRules From(PlacementPlan plan, Biome owner, GroundCover cover)
    {
        var rules = new SiteRules
        {
            Slope = cover.slope,
            Water = cover.water,
            Altitude = cover.altitude,
            Climate = cover.climate,
            Distances = cover.featureDistances,
        };
        rules.Compile(plan, owner, cover.biomes, cover.biomeCenterPreference, cover.slopeThreshold, cover.ownRules);
        return rules;
    }

    private void Compile(PlacementPlan plan, Biome owner, BiomeRules biomes, float centerPreference, float steepest, List<PlacementRule> own)
    {
        MaxSlope = Mathf.Clamp(steepest, 0f, 90f);
        MinSlope = Mathf.Clamp(Slope.minSlope, 0f, MaxSlope);

        Biomes = biomes;
        BiomeCenterPreference = centerPreference;
        AllowedBiome = new bool[plan.Biomes.Count];
        IncompatibleBiome = new bool[plan.Biomes.Count];
        Mark(plan, AllowedBiome, owner, true);
        foreach (Biome biome in biomes.alsoAllowedIn)
            Mark(plan, AllowedBiome, biome, true);
        foreach (Biome biome in biomes.forbiddenIn)
            Mark(plan, AllowedBiome, biome, false);
        foreach (Biome biome in biomes.incompatibleNeighbours)
            Mark(plan, IncompatibleBiome, biome, true);
        UsesBorders = centerPreference > 0f || biomes.borderMode != BiomeBorderMode.Anywhere || biomes.incompatibleNeighbours.Count > 0;

        if (own == null)
            return;
        var rules = new List<PlacementRule>();
        foreach (PlacementRule rule in own)
        {
            if (rule == null)
                continue;
            try
            {
                rule.Prepare();
                rules.Add(rule);
            }
            catch (System.Exception e)
            {
                // A mistake in one rule must not leave the world without objects.
                Debug.LogException(e, rule);
            }
        }
        if (rules.Count > 0)
        {
            this.own = rules.ToArray();
            broken = new bool[rules.Count];
        }
    }

    private static void Mark(PlacementPlan plan, bool[] set, Biome biome, bool value)
    {
        if (biome != null && plan.BiomeIndex.TryGetValue(biome, out int index))
            set[index] = value;
    }
}

/// <summary>What the ground is like at one spot, and how well it suits the rules it was judged by.</summary>
public struct SiteInfo
{
    /// <summary>Terrain normal over about a mesh cell, and its slope in degrees.</summary>
    public Vector3 Normal;
    public float Slope;
    /// <summary>Height of the terrain mesh (world Y).</summary>
    public float Ground;
    public WaterBodyType Water;
    /// <summary>Water surface (world Y), NaN on dry land.</summary>
    public float WaterSurface;
    public float WaterDepth;
    /// <summary>The soft preferences multiplied together (0-1).</summary>
    public float Soft;
}
