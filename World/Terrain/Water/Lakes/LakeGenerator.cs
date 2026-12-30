using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;

/// <summary>
/// Places lakes and ponds as sparse, deterministic features: the world is divided into a grid (a coarse
/// one for lakes, a finer one for ponds) and each cell holds at most one candidate, whose footprint is
/// kept entirely inside its own cell. It looks for the best hollow of the land in its cell, and only becomes a lake/pond if that suits one:
///
/// - gentle enough ground (a lake doesn't sit on a mountainside, and doesn't have to be dug into a hill),
/// - away from the ocean's coastal zone,
/// - preferably a natural depression (the center lower than its surroundings),
/// - in a biome that likes that kind of water (<see cref="Biome.lakeLikelihood"/>/<see cref="Biome.pondLikelihood"/>).
///
/// The water level comes from the site itself (the lowest point of the natural rim), so a lake sits in
/// the landscape instead of at some global height, and its shore runs where the ground rises out of that water. Ponds are the same
/// system at a much smaller scale, shallower, allowed on slightly steeper ground, never overlapping a lake and never in the way of a river.
/// </summary>
public static class LakeGenerator
{
    private const int LakeSalt = 0x1A4E;
    private const int PondSalt = 0x70D5;
    private const int TerminalSalt = 0x7E21;
    private const int RingSamples = 12;
    private const float MaxHarmonicSum = 0.38f;
    // Upper bound on (biome likelihood x depression bonus), so the cheap early-out roll never rejects a
    // cell that the full evaluation could still accept.
    private const float MaxAcceptanceMultiplier = 3f;
    // The most promising places of a cell that are looked at closely, and how small the lake may get by following the land.
    private const int PlacesToTry = 3;
    private const float SmallestShare = 0.55f;
    // This far outside the outline the land may lie so much lower than the water, at most: otherwise it would stand on the shoulder of a hill.
    private const float UsualFreeboard = 0.6f;
    private const float LandAround = 14f, LowestAroundPond = 1.8f, LowestAroundLake = 3f;
    // ... and so much higher, at most: its shore would be a niche cut out of the foot of a cliff.
    private const float HighestAroundPond = 8f, HighestAroundLake = 14f;
    // The lake that gathers in a basin has no bank higher than this between itself and lower land, if any level of the water allows that.
    private const float HighestDam = 1.5f;
    /// <summary>The lake a river ends in never has a bank higher than this between itself and lower land: it would stand behind a dam.</summary>
    internal const float WorstDam = 4f;

    private static readonly ConcurrentDictionary<long, Lazy<LakeFeature>> Lakes = new ConcurrentDictionary<long, Lazy<LakeFeature>>();
    private static readonly ConcurrentDictionary<long, Lazy<LakeFeature>> Ponds = new ConcurrentDictionary<long, Lazy<LakeFeature>>();

    public static void ClearCache()
    {
        Lakes.Clear();
        Ponds.Clear();
    }

    /// <summary>
    /// Width (world units) of the band past a lake's outline in which the terrain is guaranteed to stay
    /// above the lake. At least 1.5 terrain mesh vertices, so the water mesh edge always lands on it.
    /// </summary>
    public static float RimWidth(WaterSettings s) => Mathf.Max(s.ShoreRimWidth, 1.5f * s.LodCells);

    public static float DamFadeLength(WaterSettings s) => Mathf.Max(16f, RimWidth(s) * 2f);

    /// <summary>Grid spacing actually used - enlarged if needed so the largest possible footprint fits inside one cell.</summary>
    public static float EffectiveSpacing(WaterSettings s, bool pond)
    {
        float maxRadius = pond ? s.PondMaxRadius : s.LakeMaxRadius;
        float spacing = pond ? s.PondSpacing : s.LakeSpacing;
        float extent = maxRadius * (1f + MaxHarmonicSum) + RimWidth(s) + DamFadeLength(s);
        return Mathf.Max(spacing, 2f * extent + 4f);
    }

    public static LakeFeature GetLake(Vector2Int cell, WaterSettings s, TerrainHeightSampler sampler)
    {
        return s.LakesEnabled ? Get(Lakes, cell, false, s, sampler) : null;
    }

    public static LakeFeature GetPond(Vector2Int cell, WaterSettings s, TerrainHeightSampler sampler)
    {
        return s.PondsEnabled ? Get(Ponds, cell, true, s, sampler) : null;
    }

    /// <summary>Adds every lake and pond whose footprint overlaps the given world rectangle.</summary>
    public static void GatherForRect(Vector2 rectMin, Vector2 rectMax, WaterSettings s, TerrainHeightSampler sampler, List<LakeFeature> into)
    {
        if (s.LakesEnabled)
            GatherGrid(false, rectMin, rectMax, s, sampler, into);
        if (s.PondsEnabled)
            GatherGrid(true, rectMin, rectMax, s, sampler, into);
    }

    /// <summary>
    /// The grid lake (not pond) whose outline, scaled by <paramref name="rhoLimit"/>, contains
    /// <paramref name="position"/>, if any. Lakes never extend past their own grid cell, so only that
    /// one cell needs checking.
    /// </summary>
    public static LakeFeature FindLakeContaining(Vector2 position, LakeFeature exclude, WaterSettings s, TerrainHeightSampler sampler, float rhoLimit = 1f)
    {
        if (!s.LakesEnabled)
            return null;

        LakeFeature lake = GetLake(WaterGenerator.CellOf(position, EffectiveSpacing(s, false)), s, sampler);
        if (lake == null || lake == exclude)
            return null;

        return lake.TryGetLocal(position.x, position.y, out float rho, out _) && rho < rhoLimit ? lake : null;
    }

    /// <summary>The grid lake (not pond) whose outline is nearer than <paramref name="reach"/> units, if any.</summary>
    public static LakeFeature FindLakeNear(Vector2 position, LakeFeature exclude, float reach, WaterSettings s, TerrainHeightSampler sampler)
    {
        if (!s.LakesEnabled)
            return null;
        LakeFeature lake = GetLake(WaterGenerator.CellOf(position, EffectiveSpacing(s, false)), s, sampler);
        if (lake == null || lake == exclude)
            return null;
        return lake.DistanceFrom(position) < reach ? lake : null;
    }

    /// <summary>
    /// A lake formed where a river got trapped in a basin with no way further downhill (an endorheic
    /// lake). It isn't on the lake grid - its river owns it. It is as big as wanted, or smaller where the land has no room for that; null
    /// when there is no room at all.
    /// </summary>
    public static LakeFeature CreateTerminalLake(Vector2 center, float radius, WaterSettings s, TerrainHeightSampler sampler)
    {
        float smallest = Mathf.Max(8f, 1.6f * s.LodCells);
        for (float size = Mathf.Max(radius, smallest); ; size *= 0.75f)
        {
            bool last = size * 0.75f < smallest;
            System.Random rng = new System.Random(WaterGenerator.Hash(Mathf.RoundToInt(center.x), Mathf.RoundToInt(center.y), s.Seed, TerminalSalt));
            LakeFeature lake = CreateShape(WaterBodyType.Lake, size, rng, s);
            lake.Center = center;
            lake.Biome = sampler.SampleBiome(center.x, center.y);
            float depth = Mathf.Min(s.LakeMaxDepth, 2f + size * 0.1f);
            if (WaterOf(lake) is BiomeWater own)
                depth *= own.depth; // the river decides how big it is
            if (EvaluateSite(lake, s, sampler, depth, out _, out _, false) && HasRoom(lake, s, sampler))
            {
                HookUpWaterLevel(lake, s, sampler);
                return lake;
            }
            if (last)
                return null;
        }
    }

    /// <summary>How far the water of a lake stands above the lowest land right behind its shore, all around it in small steps: so high a bank is raised there.</summary>
    internal static float HighestBank(LakeFeature lake, TerrainHeightSampler sampler)
    {
        float lowestLand = float.PositiveInfinity;
        int around = Mathf.CeilToInt(Mathf.PI * 2f * (lake.BoundRadius - lake.RimWidth - lake.DamFadeLength) / 3f);
        for (int k = 0; k < around; k++)
        {
            float angle = k * (Mathf.PI * 2f / around), r = lake.ShapeRadius(angle) * LakeFeature.InnerFraction + 2f;
            lowestLand = Mathf.Min(lowestLand, sampler.SampleBaseHeight(lake.Center.x + Mathf.Cos(angle) * r, lake.Center.y + Mathf.Sin(angle) * r));
        }
        return lake.Level - lowestLand;
    }

    /// <summary>
    /// The lake that gathers in the basin around <paramref name="bottom"/>: the water stands as high as the land closes around it (between the two
    /// levels given), and its shore is where the land rises out of it - nothing is dug, and there is no dam. Null when there is no such basin
    /// within <paramref name="widest"/> units, when the lake is smaller than <paramref name="smallest"/> on average, or when nothing <paramref name="suits"/>.
    /// </summary>
    internal static LakeFeature FillBasin(Vector2 bottom, float highest, float lowest, float widest, float smallest, WaterSettings s, TerrainHeightSampler sampler, Func<LakeFeature, bool> suits)
    {
        const int Directions = 40;
        const float Step = 3f, LevelStep = 0.75f;
        int steps = Mathf.CeilToInt(widest / Step) + 1;
        float above = s.ShoreFreeboard + 0.2f, narrowest = Mathf.Max(5f, 2f * s.LodCells);
        // The land in every direction, up to where it is higher than any water could be. (All around soon: one direction in which it doesn't rise is enough
        // to know that there is no basin.)
        var ground = new float[Directions][];
        for (int n = 0; n < Directions; n++)
        {
            int k = n * 11 % Directions;
            float angle = k * (Mathf.PI * 2f / Directions), rises = float.NegativeInfinity;
            var there = new List<float>(steps);
            for (int i = 0; i < steps; i++)
            {
                there.Add(RiverGenerator.RoughHeight(bottom.x + Mathf.Cos(angle) * i * Step, bottom.y + Mathf.Sin(angle) * i * Step, sampler));
                if (i > 0)
                    rises = Mathf.Max(rises, there[i]);
                if (there[i] > highest + above)
                    break;
            }
            if (rises < lowest + above)
                return null;
            ground[k] = there.ToArray();
        }

        LakeFeature best = null;
        float leastDam = WorstDam;
        for (float level = highest; level >= lowest; level -= LevelStep)
        {
            float[] radii = ShoreAt(level + above);
            if (radii == null)
                continue;
            float mean = 0f;
            foreach (float r in radii)
                mean += r / Directions;
            if (mean < smallest)
                break;   // (lower water makes it even smaller)
            LakeFeature lake = CreateShape(WaterBodyType.Lake, mean, new System.Random(WaterGenerator.Hash(Mathf.RoundToInt(bottom.x), Mathf.RoundToInt(bottom.y), s.Seed, TerminalSalt)), s);
            lake.Center = bottom;
            lake.Biome = sampler.SampleBiome(bottom.x, bottom.y);
            lake.Level = level;
            lake.BowlDepth = Mathf.Clamp(0.8f * (level - ground[0][0]), 1.5f, Mathf.Max(1.5f, s.LakeMaxDepth));
            lake.SetOutline(radii);
            // A narrow valley can run off between two of the directions, and the outline is rounder than the land: the lake would end in such an arm on a
            // dam. Lower water has fewer of them.
            float dam = HighestBank(lake, sampler);
            if (dam >= leastDam || !HasRoom(lake, s, sampler) || !suits(lake))
                continue;
            best = lake;
            leastDam = dam;
            if (dam <= HighestDam)
                break;
        }
        // (Asked once more: whoever asks for the lake remembers where the river comes into the last one it was shown.)
        if (best == null || !suits(best))
            return null;
        HookUpWaterLevel(best, s, sampler);
        return best;

        // Where the land has risen this high, all around; null when it doesn't everywhere.
        float[] ShoreAt(float height)
        {
            var radii = new float[Directions];
            for (int k = 0; k < Directions; k++)
            {
                float[] land = ground[k];
                int i = 1;
                while (i < land.Length && land[i] < height)
                    i++;
                if (i >= land.Length)
                    return null;
                float r = (i - 1 + Mathf.Clamp01((height - land[i - 1]) / Mathf.Max(1e-3f, land[i] - land[i - 1]))) * Step;
                radii[k] = Mathf.Max(narrowest, r) / LakeFeature.InnerFraction;
            }
            for (int pass = 0; pass < 2; pass++)
            {
                var smooth = new float[Directions];
                for (int k = 0; k < Directions; k++)
                    smooth[k] = 0.25f * radii[(k + Directions - 1) % Directions] + 0.5f * radii[k] + 0.25f * radii[(k + 1) % Directions];
                radii = smooth;
            }
            return radii;
        }
    }

    /// <summary>Does this lake stay clear of the sea and of the lakes of the grid?</summary>
    private static bool HasRoom(LakeFeature lake, WaterSettings s, TerrainHeightSampler sampler)
    {
        if (s.OceansEnabled)
            for (int k = 0; k < RingSamples; k++)
            {
                float angle = k * (Mathf.PI * 2f / RingSamples);
                Vector2 point = lake.Center + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * (lake.ShapeRadius(angle) + lake.RimWidth);
                if (OceanGenerator.LandSide(s, point.x, point.y) < 0f)
                    return false;
            }
        return !OverlapsLake(lake, s, sampler);
    }

    private static void GatherGrid(bool pond, Vector2 rectMin, Vector2 rectMax, WaterSettings s, TerrainHeightSampler sampler, List<LakeFeature> into)
    {
        float spacing = EffectiveSpacing(s, pond);
        Vector2Int min = WaterGenerator.CellOf(rectMin, spacing);
        Vector2Int max = WaterGenerator.CellOf(rectMax, spacing);

        for (int cy = min.y; cy <= max.y; cy++)
        {
            for (int cx = min.x; cx <= max.x; cx++)
            {
                Vector2Int cell = new Vector2Int(cx, cy);
                LakeFeature feature = pond ? GetPond(cell, s, sampler) : GetLake(cell, s, sampler);
                if (feature != null && feature.Intersects(rectMin, rectMax))
                    into.Add(feature);
            }
        }
    }

    private static LakeFeature Get(ConcurrentDictionary<long, Lazy<LakeFeature>> cache, Vector2Int cell, bool pond, WaterSettings s, TerrainHeightSampler sampler)
    {
        long key = WaterGenerator.CellKey(cell);
        if (!cache.TryGetValue(key, out Lazy<LakeFeature> lazy))
        {
            // Lazy + ExecutionAndPublication: many chunk threads can ask for the same cell at once, but
            // it's evaluated exactly once and everyone gets the identical result.
            lazy = cache.GetOrAdd(key, NewEntry(cell, pond, s, sampler));
        }
        return lazy.Value;
    }

    // Separate from Get so the lambda's captured variables are only allocated when a cell is first seen,
    // not on every lookup (C# allocates a method's closure when the method starts).
    private static Lazy<LakeFeature> NewEntry(Vector2Int cell, bool pond, WaterSettings s, TerrainHeightSampler sampler)
    {
        return new Lazy<LakeFeature>(() => SafeEvaluate(cell, pond, s, sampler), LazyThreadSafetyMode.ExecutionAndPublication);
    }

    private static LakeFeature SafeEvaluate(Vector2Int cell, bool pond, WaterSettings s, TerrainHeightSampler sampler)
    {
        try
        {
            TerrainWorkerPool.GiveUpIfStopped();
            return Evaluate(cell, pond, s, sampler);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            return null;
        }
    }

    private static LakeFeature Evaluate(Vector2Int cell, bool pond, WaterSettings s, TerrainHeightSampler sampler)
    {
        System.Random rng = new System.Random(WaterGenerator.Hash(cell.x, cell.y, s.Seed, pond ? PondSalt : LakeSalt));
        float chance = pond ? s.PondChance : s.LakeChance;
        float roll = (float)rng.NextDouble();
        if (roll >= Mathf.Min(1f, chance * MaxAcceptanceMultiplier))
            return null;

        float minRadius = pond ? s.PondMinRadius : s.LakeMinRadius;
        float maxRadius = pond ? s.PondMaxRadius : s.LakeMaxRadius;
        float sizeRoll = Mathf.Pow((float)rng.NextDouble(), 1.6f); // skewed toward the smaller end
        // (Hardly bigger than the squares of the terrain's mesh, only shreds of it would show.)
        float radius = Mathf.Max(Mathf.Lerp(minRadius, maxRadius, sizeRoll), Mathf.Min(1.6f * s.LodCells, maxRadius));

        LakeFeature shape = CreateShape(pond ? WaterBodyType.Pond : WaterBodyType.Lake, radius, rng, s);

        // Keep the whole footprint (outline + rim + dam fade) inside this cell, so a position only ever
        // needs to check the lake of its own cell and two lakes can never overlap.
        float spacing = EffectiveSpacing(s, pond);
        float margin = shape.BoundRadius + 1f;
        float span = Mathf.Max(0f, spacing - 2f * margin);
        Vector2 cellMin = new Vector2(cell.x, cell.y) * spacing;
        List<Vector2> places = FindHollows(shape.Radius, cellMin + new Vector2(margin, margin), span, rng, sampler);

        float usualDepth = pond
            ? s.PondDepth * Mathf.Lerp(0.7f, 1.3f, (float)rng.NextDouble())
            : s.LakeMaxDepth * Mathf.Lerp(0.45f, 1f, sizeRoll);
        float outletRoll = (float)rng.NextDouble();

        // The best place that has everything a lake needs.
        foreach (Vector2 place in places)
        {
            LakeFeature lake = shape.Copy();
            lake.Center = place;
            Biome biome = sampler.SampleBiome(place.x, place.y);
            float likelihood = biome == null || !biome.allowsWaterBodies ? 0f : (pond ? biome.pondLikelihood : biome.lakeLikelihood);
            if (roll >= chance * likelihood)
                continue;
            lake.Biome = biome;
            float targetDepth = usualDepth;
            if (WaterOf(lake) is BiomeWater own)
            {
                targetDepth *= own.depth;
                Resize(lake, own.size, cellMin, spacing);
            }
            if (!EvaluateSite(lake, s, sampler, targetDepth, out float depressionScore, out float lowestAngle, true))
                continue;
            if (roll >= chance * likelihood * Mathf.Lerp(0.35f, 1f, depressionScore))
                continue;

            if (pond)
            {
                if (OverlapsLake(lake, s, sampler) || RiverGenerator.IsNearRiver(lake, s, sampler))
                    continue;
            }
            else if (outletRoll < s.LakeOutletChance)
            {
                // Outlet through the lowest point of the rim - where the water would naturally spill over.
                Vector2 direction = new Vector2(Mathf.Cos(lowestAngle), Mathf.Sin(lowestAngle));
                lake.HasOutlet = true;
                lake.OutletDirection = direction;
                lake.OutletPoint = lake.Center + direction * (lake.ShapeRadius(lowestAngle) * 0.7f);
            }

            HookUpWaterLevel(lake, s, sampler);
            return lake;
        }
        return null;
    }

    /// <summary>What its biome wants different for this lake or pond; null = nothing.</summary>
    private static BiomeWater WaterOf(LakeFeature lake)
    {
        if (ReferenceEquals(lake.Biome, null))
            return null;
        BiomeWater own = lake.Type == WaterBodyType.Pond ? lake.Biome.pondWater : lake.Biome.lakeWater;
        return own != null && !(own.size == 1f && own.depth == 1f) ? own : null;
    }

    /// <summary>
    /// Makes a lake bigger or smaller around its centre. It never leaves its cell of the grid (which is how everyone finds it), so
    /// near the cell's border there may be less room than wanted.
    /// </summary>
    private static void Resize(LakeFeature lake, float factor, Vector2 cellMin, float spacing)
    {
        if (factor == 1f)
            return;
        float around = lake.RimWidth + lake.DamFadeLength, outline = lake.BoundRadius - around;
        Vector2 toMin = lake.Center - cellMin, toMax = cellMin + new Vector2(spacing, spacing) - lake.Center;
        float room = Mathf.Min(Mathf.Min(toMin.x, toMin.y), Mathf.Min(toMax.x, toMax.y)) - 1f - around;
        factor = Mathf.Max(Mathf.Min(factor, room / outline), Mathf.Min(1f, factor));
        lake.Radius *= factor;
        lake.BoundRadius = outline * factor + around;
    }

    private static void HookUpWaterLevel(LakeFeature lake, WaterSettings s, TerrainHeightSampler sampler)
    {
        if (s.RiversEnabled && lake.Type != WaterBodyType.Pond) // (no river comes near a pond)
            lake.SetWaterLevelSource(() => RiverGenerator.ComputeLakeWaterLevel(lake, s, sampler));
    }

    private static LakeFeature CreateShape(WaterBodyType type, float radius, System.Random rng, WaterSettings s)
    {
        LakeFeature lake = new LakeFeature
        {
            Type = type,
            Radius = radius,
            RimWidth = RimWidth(s),
            DamFadeLength = DamFadeLength(s),
            Freeboard = s.ShoreFreeboard,
            ShoreWidth = Mathf.Max(1f, 1.1f * s.LodCells),
            HarmonicAmplitude = new float[3],
            HarmonicPhase = new float[3],
        };

        // A few low harmonics give irregular, organic outlines (bays, lobes, elongation) without ever
        // folding back on themselves - amplitudes sum to at most MaxHarmonicSum.
        lake.HarmonicAmplitude[0] = 0.06f + 0.14f * (float)rng.NextDouble();
        lake.HarmonicAmplitude[1] = 0.03f + 0.08f * (float)rng.NextDouble();
        lake.HarmonicAmplitude[2] = 0.02f + 0.05f * (float)rng.NextDouble();
        for (int i = 0; i < 3; i++)
            lake.HarmonicPhase[i] = (float)rng.NextDouble() * Mathf.PI * 2f;

        float amplitudeSum = lake.HarmonicAmplitude[0] + lake.HarmonicAmplitude[1] + lake.HarmonicAmplitude[2];
        lake.BoundRadius = radius * (1f + amplitudeSum) + lake.RimWidth + lake.DamFadeLength;
        return lake;
    }

    /// <summary>
    /// The places in a cell of the grid where water would gather, the best one first: the lowest spots of hollows that are about as big as the
    /// lake. On land without hollows, the flattest places that were found.
    /// </summary>
    /// <param name="corner">Lowest corner of the square the centre may lie in.</param>
    /// <param name="span">How big that square is.</param>
    private static List<Vector2> FindHollows(float radius, Vector2 corner, float span, System.Random rng, TerrainHeightSampler sampler)
    {
        Vector2 any = corner + new Vector2((float)rng.NextDouble(), (float)rng.NextDouble()) * span;
        var places = new List<Vector2> { any };
        if (span < 1f)
            return places;

        // The heights all over the square, and how much lower each place is than those next to it.
        int side = Mathf.Clamp(Mathf.CeilToInt(span / (1.1f * radius)) + 1, 3, 9);
        float spacing = span / (side - 1);
        var heights = new float[side, side];
        for (int y = 0; y < side; y++)
            for (int x = 0; x < side; x++)
                heights[x, y] = At(corner + new Vector2(x, y) * spacing);
        var tried = new bool[side, side];
        var costs = new List<float> { Cost(any) };
        for (int place = 0; place < PlacesToTry; place++)
        {
            int bx = 0, by = 0;
            float deepest = float.NegativeInfinity;
            for (int y = 0; y < side; y++)
                for (int x = 0; x < side; x++)
                {
                    if (tried[x, y])
                        continue;
                    float sum = 0f;
                    int count = 0;
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                            if ((dx != 0 || dy != 0) && x + dx >= 0 && y + dy >= 0 && x + dx < side && y + dy < side)
                            {
                                sum += Mathf.Min(heights[x + dx, y + dy] - heights[x, y], 0.5f * spacing);
                                count++;
                            }
                    if (sum / count > deepest)
                    {
                        deepest = sum / count;
                        bx = x;
                        by = y;
                    }
                }
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                    if (bx + dx >= 0 && by + dy >= 0 && bx + dx < side && by + dy < side)
                        tried[bx + dx, by + dy] = true;

            // Down to its lowest spot.
            Vector2 at = corner + new Vector2(bx, by) * spacing;
            float height = heights[bx, by];
            for (float step = 0.5f * spacing; step > 0.12f * radius; step *= 0.5f)
                for (int k = 0; k < 4; k++)
                {
                    Vector2 next = at + new Vector2(k == 0 ? step : k == 1 ? -step : 0f, k == 2 ? step : k == 3 ? -step : 0f);
                    if (next.x < corner.x || next.y < corner.y || next.x > corner.x + span || next.y > corner.y + span)
                        continue;
                    float there = At(next);
                    if (there < height)
                    {
                        height = there;
                        at = next;
                    }
                }
            float cost = Cost(at);
            int better = 0;
            while (better < costs.Count && costs[better] <= cost)
                better++;
            costs.Insert(better, cost);
            places.Insert(better, at);
        }
        return places;

        float At(Vector2 p) => sampler.SampleBaseHeight(p.x, p.y);

        // How little a place suits a lake: how uneven the ground around it is, and how much of a hill it lies on.
        float Cost(Vector2 p)
        {
            float low = float.PositiveInfinity, high = float.NegativeInfinity;
            for (int k = 0; k < 8; k++)
            {
                float angle = k * (Mathf.PI / 4f), h = At(p + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius);
                low = Mathf.Min(low, h);
                high = Mathf.Max(high, h);
            }
            float middle = At(p);
            return 0.4f * (high - low) + 1.5f * Mathf.Max(0f, middle - low) - 0.5f * Mathf.Min(low - middle, 0.15f * radius);
        }
    }

    /// <summary>
    /// Samples the undisturbed terrain around the lake to decide whether the site works and to derive the water level (just below the
    /// lowest rim point), and gives the lake its outline: where the ground rises out of that water, and the lake's own irregular shape where it
    /// doesn't. Returns false for sites where it would have to be dug deep into the land or gets too small, and with
    /// <paramref name="onGrid"/> (a lake of the lake grid, which can just as well not be there) for those that are too steep or too close to the ocean.
    /// </summary>
    private static bool EvaluateSite(LakeFeature lake, WaterSettings s, TerrainHeightSampler sampler, float depth,
        out float depressionScore, out float lowestAngle, bool onGrid)
    {
        depressionScore = 0f;
        lowestAngle = 0f;
        bool pond = lake.Type == WaterBodyType.Pond;
        float coastBuffer = s.CoastBlendWidth * s.ContinentGradient;

        if (onGrid && s.OceansEnabled && OceanGenerator.LandSide(s, lake.Center.x, lake.Center.y) < coastBuffer)
            return false;

        float centerHeight = sampler.SampleBaseHeight(lake.Center.x, lake.Center.y);
        float ringMin = float.PositiveInfinity;
        float ringMax = float.NegativeInfinity;
        float ringSum = 0f;

        for (int k = 0; k < RingSamples; k++)
        {
            float angle = k * (Mathf.PI * 2f / RingSamples);
            Vector2 point = lake.Center + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * lake.HarmonicRadius(angle);

            if (onGrid && s.OceansEnabled && OceanGenerator.LandSide(s, point.x, point.y) < coastBuffer)
                return false;

            float h = sampler.SampleBaseHeight(point.x, point.y);
            ringSum += h;
            ringMax = Mathf.Max(ringMax, h);
            if (h < ringMin)
            {
                ringMin = h;
                lowestAngle = angle;
            }
        }

        float slope = (ringMax - ringMin) / (2f * lake.Radius);
        if (onGrid && slope > (pond ? s.PondMaxSiteSlope : s.LakeMaxSiteSlope))
            return false;

        // The water stands just below where it would spill. A pond on leaning ground has a low bank on its lower side, so that it isn't
        // cut as deep into the upper one. In a deep hollow it only covers the bottom.
        lake.Level = ringMin - s.ShoreFreeboard;
        if (pond)
            lake.Level += Mathf.Min(0.35f * (ringMax - ringMin), 1f);
        lake.Level = Mathf.Min(lake.Level, centerHeight + (pond ? 1.6f : 1.3f) * depth);
        lake.BowlDepth = depth;
        // (Who wants higher shores than usual gets the lakes and ponds a little deeper in the land, and not fewer of them.)
        float lower = Mathf.Max(0f, s.ShoreFreeboard - UsualFreeboard);
        if (centerHeight - lake.Level > lower + (pond ? 0.6f + 0.4f * depth : 1f + 0.5f * depth))
            return false;   // on a hill

        float easyCut = pond ? 0.9f + 0.03f * lake.Radius : 1.6f + 0.015f * lake.Radius;
        if (!FollowLand(lake, sampler, 1.25f * s.LodCells, easyCut + lower, 1.5f * easyCut + 0.03f * lake.Radius + lower))
            return false;

        if (onGrid)
            for (int k = 0; k < 16; k++)
            {
                float angle = k * (Mathf.PI / 8f), r = lake.ShapeRadius(angle) + LandAround;
                float above = sampler.SampleBaseHeight(lake.Center.x + Mathf.Cos(angle) * r, lake.Center.y + Mathf.Sin(angle) * r) - lake.Level;
                if (above < (pond ? -LowestAroundPond : -LowestAroundLake) || above > lower + (pond ? HighestAroundPond : HighestAroundLake))
                    return false;
            }

        float concavity = ringSum / RingSamples - centerHeight;
        depressionScore = Mathf.Clamp01(0.5f + concavity / (0.06f * lake.Radius + 1f));
        return true;
    }

    /// <summary>
    /// Gives a lake its outline: in every direction the shore lies where the ground has risen <paramref name="easyCut"/> above the water (so much
    /// is dug away), but no further out than its own irregular shape. False when more than <paramref name="deepestCut"/> would have to go for
    /// even a small lake.
    /// </summary>
    /// <param name="narrowest">The outline is at least this far from the centre (unless the lake is smaller altogether).</param>
    private static bool FollowLand(LakeFeature lake, TerrainHeightSampler sampler, float narrowest, float easyCut, float deepestCut)
    {
        const int Steps = 7;
        int directions = Mathf.Clamp(Mathf.RoundToInt(lake.Radius * 0.8f), 20, 48);
        var radii = new float[directions];
        for (int k = 0; k < directions; k++)
        {
            float angle = k * (Mathf.PI * 2f / directions), full = lake.HarmonicRadius(angle), smallest = Mathf.Max(SmallestShare * full, Mathf.Min(full, narrowest));
            Vector2 outward = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
            // The water ends at InnerFraction of the outline.
            float from = smallest * LakeFeature.InnerFraction, to = full * LakeFeature.InnerFraction, before = GroundAt(from);
            radii[k] = full;
            if (before > 0f)
            {
                radii[k] = smallest;
                if (before + easyCut > deepestCut)
                    return false;
                continue;
            }
            for (int step = 1; step <= Steps; step++)
            {
                float r = Mathf.Lerp(from, to, step / (float)Steps), here = GroundAt(r);
                if (here > 0f)
                {
                    radii[k] = Mathf.Lerp(r - (to - from) / Steps, r, before / (before - here)) / LakeFeature.InnerFraction;
                    break;
                }
                before = here;
            }

            // How much higher the ground is there than it may be.
            float GroundAt(float r) => sampler.SampleBaseHeight(lake.Center.x + outward.x * r, lake.Center.y + outward.y * r) - lake.Level - easyCut;
        }

        // Without spikes.
        var smooth = new float[directions];
        for (int pass = 0; pass < 2; pass++)
        {
            for (int k = 0; k < directions; k++)
                smooth[k] = 0.25f * radii[(k + directions - 1) % directions] + 0.5f * radii[k] + 0.25f * radii[(k + 1) % directions];
            (radii, smooth) = (smooth, radii);
        }
        lake.SetOutline(radii);
        return true;
    }

    private static bool OverlapsLake(LakeFeature pond, WaterSettings s, TerrainHeightSampler sampler)
    {
        if (!s.LakesEnabled)
            return false;

        float spacing = EffectiveSpacing(s, false);
        Vector2 extent = new Vector2(pond.BoundRadius, pond.BoundRadius);
        Vector2Int min = WaterGenerator.CellOf(pond.Center - extent, spacing);
        Vector2Int max = WaterGenerator.CellOf(pond.Center + extent, spacing);

        for (int cy = min.y; cy <= max.y; cy++)
        {
            for (int cx = min.x; cx <= max.x; cx++)
            {
                LakeFeature lake = GetLake(new Vector2Int(cx, cy), s, sampler);
                if (lake != null && (lake.Center - pond.Center).magnitude < lake.BoundRadius + pond.BoundRadius)
                    return true;
            }
        }

        return false;
    }
}
