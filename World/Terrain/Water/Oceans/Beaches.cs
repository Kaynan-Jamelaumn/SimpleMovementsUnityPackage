using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Where the beaches of a world are, when it has Beach biomes (<see cref="BiomePlacement.Beach"/>): along the sea, on the stretches of
/// coast that are no cliffs, from the shallow water over the sand to where the land begins - and round the islands in the open sea.
/// A beach takes no part in the layout of the land biomes; it is painted over whatever land lies behind it, as the volcanic biome is
/// over a volcano. With several Beach biomes the climate decides which of them a coast gets: palms in the south, pebbles in the north.
///
/// It also shapes the ground a little: the land holds back until the sand ends, and the biome's own landform makes low dunes on it.
/// Everything depends on the place, the seed and the settings alone, so all chunks agree about it. Without a Beach biome nothing of
/// this happens, and a world stays exactly as it was.
/// </summary>
internal sealed class Beaches
{
    private const float WanderSalt = 5023.7f, RaggedSalt = 5381.3f;
    // About how long a stretch of coast is over which a beach gets wider and narrower, and how fine its edge is frayed.
    private const float WanderSize = 160f, RaggedSize = 19f;
    // Over so much more rock than a beach takes (see CoastCharacter: 0 = sand, 1 = cliff) it comes to its end.
    private const float RockEnd = 0.2f;
    // The land behind starts to climb this far into the beach, as a share of its width: it is felt only behind the sand.
    private const float HoldBack = 0.6f;
    // Round an island: sand from so far below the sea up to so far above it, where the land biomes begin (each over a few units of height).
    private const float ShoalFrom = -6f, ShoalTo = -2.5f, IslandRise = 2.5f;
    // How sharply the climate decides between several Beach biomes.
    private const float ClimateSharpness = 4f;

    private readonly WaterSettings water;
    private readonly LandformSettings landforms;
    private readonly TerrainClimate climate;
    private readonly float climateScale;
    private readonly bool weighted, anyIslands, anyDunes;
    private readonly Biome[] biomes;
    private readonly BiomeBeach[] rules;
    private readonly LandformType[] shapes;
    // Beyond these (units from the waterline, sea and land) there is no beach, whatever the noise says; and no trace of one in the ground.
    private readonly float farthestOut, farthestIn, holdReach;

    [System.ThreadStatic] private static float[] scratchCover, scratchShares;

    /// <summary>The Beach biomes, in the order of the generator's list.</summary>
    public IReadOnlyList<Biome> Biomes => biomes;

    /// <summary>Islands have beaches, too.</summary>
    public bool OnIslands => anyIslands;

    /// <summary>The beaches of a generator, or null: it has no Beach biome, or no sea.</summary>
    public static Beaches Create(TerrainGenerator generator, List<Biome> all, WaterSettings water, LandformSettings landforms)
    {
        if (water == null || !water.OceansEnabled)
            return null;
        List<Biome> found = all.FindAll(b => b.placement == BiomePlacement.Beach);
        return found.Count > 0 ? new Beaches(generator, found, water, landforms) : null;
    }

    private Beaches(TerrainGenerator generator, List<Biome> found, WaterSettings water, LandformSettings landforms)
    {
        this.water = water;
        this.landforms = landforms;
        biomes = found.ToArray();
        rules = new BiomeBeach[biomes.Length];
        shapes = new LandformType[biomes.Length];
        climate = generator.TerrainClimate;
        climateScale = generator.ClimateNoiseScale;
        weighted = generator.useWeightedBiome;
        float widest = 0f;
        for (int i = 0; i < biomes.Length; i++)
        {
            BiomeBeach rule = rules[i] = biomes[i].beach ?? new BiomeBeach();
            shapes[i] = LandformGenerator.Effective(biomes[i], landforms.Mode);
            float edge = Mathf.Max(1f, rule.edge);
            widest = Mathf.Max(widest, rule.width * (1f + rule.widthVariation));
            farthestIn = Mathf.Max(farthestIn, rule.width * (1f + rule.widthVariation) + 1.5f * edge);
            farthestOut = Mathf.Max(farthestOut, rule.underWater + 1.5f * edge);
            anyIslands |= rule.islands;
            anyDunes |= biomes[i].baseElevation != 0f || (shapes[i] != LandformType.Classic && biomes[i].amplitude != 0f);
        }
        // (Behind a cliff the land takes two and a half times as long to come up: see OceanGenerator.ShapeHeight.)
        holdReach = 2.5f * water.CoastBlendWidth + HoldBack * widest;
    }

    // ------------------------------------------------------------------ what is beach

    /// <summary>
    /// How much of a place is beach, 0-1. <paramref name="cover"/> gets the share of each of <see cref="Biomes"/> (valid until the next call
    /// on this thread).
    /// </summary>
    /// <param name="side">The coast field there (<see cref="OceanGenerator.LandSide"/>).</param>
    /// <param name="inland">On an island: how much of the place is behind its beach, where the land biomes grow. 0 everywhere else.</param>
    public float At(TerrainHeightSampler sampler, float x, float y, float side, out float[] cover, out float inland)
    {
        cover = Scratch(ref scratchCover, biomes.Length);
        inland = 0f;
        float distance = side / water.ContinentGradient;
        bool coast = distance > -farthestOut && distance < farthestIn;
        // (An island only begins to be one here: a shallow place in the sea next to it is not its shore.)
        float island = anyIslands && side < 0f ? WaterGenerator.SmoothStep01(OceanGenerator.Island(water, x, y, side, true) / 0.2f) : 0f;
        if (!coast && island <= 0f)
            return 0f;

        float ragged = WaterGenerator.Fbm(x / RaggedSize, y / RaggedSize, water.Seed, RaggedSalt, 2);
        float rock = coast ? OceanGenerator.CoastCharacter(water, x, y) : 0f, wander = coast ? Wander(x, y) : 0f;
        float shoal = 0f, top = 0f;
        if (island > 0f)
        {
            // An island is as high as its place in the sea makes it: only the finished ground tells where its shore is.
            float above = sampler.SamplePreVolcanoHeight(x, y) - water.SeaLevel;
            top = island * WaterGenerator.SmoothStep01((above - water.BeachHeight - 0.5f + 1.5f * ragged) / IslandRise);
            shoal = island * WaterGenerator.SmoothStep01((above - ShoalFrom) / (ShoalTo - ShoalFrom));
        }

        float[] shares = Shares(x, y);
        float total = 0f;
        for (int i = 0; i < biomes.Length; i++)
        {
            float sand = coast ? Sand(rules[i], distance, rock, wander, ragged) : 0f;
            if (island > 0f && rules[i].islands)
            {
                sand = Mathf.Max(sand, shoal) * (1f - top);
                inland += shares[i] * top;
            }
            cover[i] = shares[i] * sand;
            total += cover[i];
        }
        return total;
    }

    /// <summary>How much of a place at the coast is beach by the rules of one biome.</summary>
    /// <param name="distance">From the waterline, in units: + on land, - in the sea.</param>
    private static float Sand(BiomeBeach rule, float distance, float rock, float wander, float ragged)
    {
        float soft = Soft(rule, rock);
        if (soft <= 0f)
            return 0f;
        float edge = Mathf.Max(1f, rule.edge), fray = 0.6f * edge * ragged;
        float ends = 1f - WaterGenerator.SmoothStep01((distance - Width(rule, soft, wander) + fray) / edge + 0.5f);
        float begins = WaterGenerator.SmoothStep01((distance + rule.underWater + fray) / edge + 0.5f);
        return soft * ends * begins;
    }

    /// <summary>1 where the coast is sandy enough for a beach, 0 where it is too rocky.</summary>
    private static float Soft(BiomeBeach rule, float rock) => 1f - WaterGenerator.SmoothStep01((rock - rule.rockyShores) / RockEnd);

    /// <summary>How wide a beach is here. Toward its rocky ends it gets narrower.</summary>
    private static float Width(BiomeBeach rule, float soft, float wander) => rule.width * (1f + rule.widthVariation * wander) * (0.4f + 0.6f * soft);

    /// <summary>-1 to 1, slowly along the coast.</summary>
    private float Wander(float x, float y) => Mathf.Clamp(1.7f * WaterGenerator.Fbm(x / WanderSize, y / WanderSize, water.Seed, WanderSalt, 2), -1f, 1f);

    /// <summary>
    /// How much each Beach biome counts at a place (together 1): all for the one whose climate it is, with soft borders. It is told by
    /// differences, so that a coast far from every one of their climates still gets the nearest.
    /// </summary>
    private float[] Shares(float x, float y)
    {
        float[] shares = Scratch(ref scratchShares, biomes.Length);
        if (biomes.Length == 1)
        {
            shares[0] = 1f;
            return shares;
        }
        var position = new Vector2(x, y);
        float temperature = ClimateGenerator.GetTemperature(position, water.Seed, climateScale), moisture = ClimateGenerator.GetMoisture(position, water.Seed, climateScale);
        if (climate != null)
            climate.Apply(position, ref temperature, ref moisture);
        float best = float.NegativeInfinity, total = 0f;
        for (int i = 0; i < biomes.Length; i++)
        {
            Biome biome = biomes[i];
            float t = (temperature - biome.idealTemperature) / Mathf.Max(0.01f, biome.temperatureTolerance), m = (moisture - biome.idealMoisture) / Mathf.Max(0.01f, biome.moistureTolerance);
            shares[i] = -ClimateSharpness * (t * t + m * m) + (weighted ? Mathf.Log(Mathf.Max(0.0001f, biome.weight)) : 0f);
            best = Mathf.Max(best, shares[i]);
        }
        for (int i = 0; i < biomes.Length; i++)
            total += shares[i] = Mathf.Exp(shares[i] - best);
        for (int i = 0; i < biomes.Length; i++)
            shares[i] /= total;
        return shares;
    }

    // ------------------------------------------------------------------ the ground

    /// <summary>
    /// How far from the waterline (units) the land behind the beach holds back before it starts to climb. 0 on rocky coasts and where no
    /// beach is near.
    /// </summary>
    public float HeldBack(float x, float y, float side)
    {
        float distance = side / water.ContinentGradient;
        if (distance <= 0f || distance >= holdReach)
            return 0f;
        float rock = OceanGenerator.CoastCharacter(water, x, y), wander = float.NaN, held = 0f;
        float[] shares = null;
        for (int i = 0; i < biomes.Length; i++)
        {
            float soft = Soft(rules[i], rock);
            if (soft <= 0f)
                continue;
            if (shares == null)
            {
                shares = Shares(x, y);
                wander = Wander(x, y);
            }
            held += shares[i] * soft * HoldBack * Width(rules[i], soft, wander);
        }
        return held;
    }

    /// <summary>
    /// The ground of a coast with the beach's own low dunes on it: the landform of its biome, from behind the wet sand to where the beach ends.
    /// They never dig down to the sea.
    /// </summary>
    public float WithDunes(float x, float y, float side, float height)
    {
        float distance = side / water.ContinentGradient;
        if (!anyDunes || distance <= 0f || distance >= farthestIn)
            return height;
        float dry = WaterGenerator.SmoothStep01((distance - 0.3f * water.BeachWidth) / (0.5f * water.BeachWidth));
        if (dry <= 0f)
            return height;
        float rock = OceanGenerator.CoastCharacter(water, x, y), wander = Wander(x, y), ragged = WaterGenerator.Fbm(x / RaggedSize, y / RaggedSize, water.Seed, RaggedSalt, 2);
        float[] shares = Shares(x, y);
        float dunes = 0f;
        for (int i = 0; i < biomes.Length; i++)
        {
            float sand = shares[i] * Sand(rules[i], distance, rock, wander, ragged);
            if (sand > 0f)
                dunes += sand * (biomes[i].baseElevation + LandformGenerator.Relief(shapes[i], biomes[i], x, y, landforms));
        }
        return height + Mathf.Max(dry * dunes, -0.35f * Mathf.Max(0f, height - water.SeaLevel));
    }

    private static float[] Scratch(ref float[] buffer, int size)
    {
        if (buffer == null || buffer.Length < size)
            buffer = new float[Mathf.Max(size, 4)];
        return buffer;
    }
}
