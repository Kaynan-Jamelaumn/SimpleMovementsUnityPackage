using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;

/// <summary>
/// Rivers are traced paths, not a height range: each one starts at a spring on higher ground (or at a
/// lake's outlet), then walks the terrain downhill with some momentum and a meander wobble, until it
/// reaches the ocean or a lake - or gets trapped in a basin, where it ends in a small lake of its own.
///
/// The course is traced over the same deterministic base terrain every chunk generates from, once, and
/// cached globally (a <see cref="RiverCourse"/>). Then it is settled, again once for everybody, which rivers meet: the smaller one
/// flows into the bigger one, and both have the same water there (see RiverGenerator.Junctions.cs). Each chunk then only
/// draws the rivers that touch it (<see cref="RiverPath"/>). That's what keeps a
/// river continuous across chunk borders - no chunk ever decides a river's course on its own.
///
/// Along the path the water surface is forced to only go downhill (it's the running minimum of the
/// terrain beside the river), which is what lets a river cut a gorge through a rise instead of flowing
/// uphill; small steps are evened out, big ones become waterfalls (RiverGenerator.Levels.cs). The channel sits below that
/// surface, and a valley whose width depends on how deep the cut
/// is (shallow = wide gentle valley, deep = gorge) is carved around it.
/// </summary>
public static partial class RiverGenerator
{
    public const float TraceStep = 10f;
    public const float ValleyFade = 24f;
    private const float GradientEpsilon = 8f;
    private const float Inertia = 0.55f;
    // Steps without reaching lower ground before a river counts as trapped in a pit.
    private const int PitSteps = 8;
    private const int MaxPitSpills = 40;
    // Spill search: coarse grid around a pit, and how deep a pit may be (below its lowest saddle) before
    // it counts as an enclosed basin rather than something a river would overflow: the river cuts a gorge that deep.
    private const int SpillGridRadius = 30;
    private const float SpillGridSpacing = 20f;
    private const float MaxFillDepth = 20f;
    private const float CoastBias = 0.5f;
    private const float CoastBiasEpsilon = 150f;
    private const float CarveFadeLift = 1000f;
    private const float MaxTerminalLakeRadius = 70f;
    // A spring on a crest is moved down from it by at most so many steps.
    private const int StepsOffCrest = 4;
    private const int SpringSalt = 0x5A11;
    private const int OutletSalt = 0x0B7E;

    private static readonly ConcurrentDictionary<long, Lazy<RiverCourse>> Springs = new ConcurrentDictionary<long, Lazy<RiverCourse>>();
    private static readonly ConcurrentDictionary<long, Lazy<RiverCourse>> Outlets = new ConcurrentDictionary<long, Lazy<RiverCourse>>();

    public static void ClearCache()
    {
        Springs.Clear();
        Outlets.Clear();
        ClearGround();
    }

    /// <summary>How far from the bank the land is kept above the water, so that the water mesh ends inside it.</summary>
    internal static float BankWidth(WaterSettings s) => Mathf.Max(4f, 1.5f * s.LodCells);

    /// <summary>
    /// How far a river can reach past the box of its traced points: its valley, the lake it ends in, the bend with which it flows
    /// into another one.
    /// </summary>
    private static float WidestReach(WaterSettings s)
    {
        float mouth = 0.5f * Mathf.Max(s.RiverMouthWidth, s.RiverSourceWidth) * (1f + s.RiverWidthVariation) * (1f + EstuaryWidening);
        float valley = Mathf.Max(s.RiverMaxValleyHalfWidth, NarrowestValley(WidestHalf(s))) + JoinLength;
        return Mathf.Max(Mathf.Max(valley, NarrowestValley(mouth)) + ValleyFade, MaxTerminalLakeRadius * 1.4f + LakeGenerator.RimWidth(s) + LakeGenerator.DamFadeLength(s));
    }

    /// <summary>Adds every river that passes within influence of the given world rectangle.</summary>
    public static void Gather(Vector2 rectMin, Vector2 rectMax, WaterSettings s, TerrainHeightSampler sampler, List<RiverPath> into)
    {
        var courses = new List<RiverCourse>();
        GatherCourses(rectMin, rectMax, WidestReach(s), s, sampler, courses);
        foreach (RiverCourse course in courses)
        {
            // Its box can be near while the river itself is far away: then nobody needs to know where it ends.
            if (!course.ComesNear(rectMin, rectMax, WidestReach(s)))
                continue;
            RiverPath river = PathOf(course, s, sampler);
            if (river != null && river.Intersects(rectMin, rectMax))
                into.Add(river);
        }
    }

    /// <summary>
    /// Works out every river that could reach the rectangle, spread over all CPU cores, so a following
    /// <see cref="Gather"/> of that area only reads the cache. The rivers are exactly the same either way (each is
    /// traced once, from its own cell); this is for tools that need a large area at once, like the editor's world preview.
    /// </summary>
    public static void Prefetch(Vector2 rectMin, Vector2 rectMax, WaterSettings s, TerrainHeightSampler sampler)
    {
        if (!s.RiversEnabled)
            return;
        TraceAll(rectMin, rectMax, WidestReach(s), s, sampler, -1);
        var courses = new List<RiverCourse>();
        GatherCourses(rectMin, rectMax, WidestReach(s), s, sampler, courses);
        System.Threading.Tasks.Parallel.ForEach(courses, course => PathOf(course, s, sampler));
    }

    /// <summary>
    /// Every river as it was traced whose points come within <paramref name="room"/> of the rectangle. A river can be at
    /// most <see cref="WaterSettings.RiverFollowed"/> away from its source, so only sources within that distance can reach it.
    /// </summary>
    private static void GatherCourses(Vector2 rectMin, Vector2 rectMax, float room, WaterSettings s, TerrainHeightSampler sampler, List<RiverCourse> into)
    {
        if (!s.RiversEnabled)
            return;
        SourceCells(rectMin, rectMax, room, s, false, out Vector2Int min, out Vector2Int max);
        // The first chunks of a new area can need hundreds of rivers traced: trace the missing ones on all
        // cores but one (left for the main thread) first. Each is traced once, from its own cell, so the rivers
        // are exactly the same either way.
        int untraced = CountUntraced(Springs, min, max);
        Vector2Int lakeMin = default, lakeMax = default;
        if (s.LakesEnabled)
        {
            SourceCells(rectMin, rectMax, room, s, true, out lakeMin, out lakeMax);
            untraced += CountUntraced(Outlets, lakeMin, lakeMax);
        }
        if (untraced >= ParallelTraceThreshold)
            TraceAll(rectMin, rectMax, room, s, sampler, Mathf.Max(1, Environment.ProcessorCount - 1));

        Add(Springs, min, max, false);
        if (s.LakesEnabled)
            Add(Outlets, lakeMin, lakeMax, true);

        void Add(ConcurrentDictionary<long, Lazy<RiverCourse>> cache, Vector2Int first, Vector2Int last, bool outlet)
        {
            for (int cy = first.y; cy <= last.y; cy++)
                for (int cx = first.x; cx <= last.x; cx++)
                {
                    RiverCourse course = GetCached(cache, new Vector2Int(cx, cy), outlet, s, sampler);
                    if (course != null && course.IsNear(rectMin, rectMax, room))
                        into.Add(course);
                }
        }
    }

    /// <summary>The cells of the spring grid (or of the lake grid, for outlets) from which a river can get this close to the rectangle.</summary>
    private static void SourceCells(Vector2 rectMin, Vector2 rectMax, float room, WaterSettings s, bool outlets, out Vector2Int min, out Vector2Int max)
    {
        float reach = s.RiverFollowed + TraceStep * (4f + StepsOffCrest) + room, spacing = outlets ? LakeGenerator.EffectiveSpacing(s, false) : s.RiverSpacing;
        Vector2 around = new Vector2(reach, reach);
        min = WaterGenerator.CellOf(rectMin - around, spacing);
        max = WaterGenerator.CellOf(rectMax + around, spacing);
    }

    /// <summary>
    /// Traces what is missing around the rectangle on at most <paramref name="maxThreads"/> threads (-1 = no limit). Only the tracing:
    /// this can run while it is being settled where a river ends, which must not start with the next one (it may be that very river).
    /// </summary>
    private static void TraceAll(Vector2 rectMin, Vector2 rectMax, float room, WaterSettings s, TerrainHeightSampler sampler, int maxThreads)
    {
        var cells = new List<KeyValuePair<Vector2Int, bool>>();
        for (int kind = 0; kind < (s.LakesEnabled ? 2 : 1); kind++)
        {
            SourceCells(rectMin, rectMax, room, s, kind == 1, out Vector2Int min, out Vector2Int max);
            for (int cy = min.y; cy <= max.y; cy++)
                for (int cx = min.x; cx <= max.x; cx++)
                    cells.Add(new KeyValuePair<Vector2Int, bool>(new Vector2Int(cx, cy), kind == 1));
        }

        // Asked for by a terrain worker (a chunk whose area has many rivers still to trace): shared with the pool's
        // other workers (see TerrainWorkerPool.For) instead of a second set of threads. Those run below the main
        // thread's priority and are as many as the terrain is allowed to use; the thread pool's would run at the
        // main thread's own priority, on top of the workers, and take frames from the game while an area's rivers
        // are traced. The rivers are the same either way: each is traced once, from its own cell.
        TerrainWorkerPool pool = TerrainWorkerPool.Current;
        if (pool != null && maxThreads > 0)
        {
            pool.For(cells.Count, i => GetCached(cells[i].Value ? Outlets : Springs, cells[i].Key, cells[i].Value, s, sampler));
            return;
        }
        var options = new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = maxThreads };
        System.Threading.Tasks.Parallel.ForEach(cells, options, cell => GetCached(cell.Value ? Outlets : Springs, cell.Key, cell.Value, s, sampler));
    }

    /// <summary>Untraced cells a gather needs before it traces them on all cores (a few are quicker one at a time).</summary>
    private const int ParallelTraceThreshold = 24;

    private static int CountUntraced(ConcurrentDictionary<long, Lazy<RiverCourse>> cache, Vector2Int min, Vector2Int max)
    {
        int count = 0;
        for (int cy = min.y; cy <= max.y; cy++)
        {
            for (int cx = min.x; cx <= max.x; cx++)
            {
                if (!cache.TryGetValue(WaterGenerator.CellKey(new Vector2Int(cx, cy)), out Lazy<RiverCourse> lazy) || !lazy.IsValueCreated)
                    count++;
            }
        }
        return count;
    }

    private static RiverCourse GetCached(ConcurrentDictionary<long, Lazy<RiverCourse>> cache, Vector2Int cell, bool outlet, WaterSettings s, TerrainHeightSampler sampler)
    {
        long key = WaterGenerator.CellKey(cell);
        if (!cache.TryGetValue(key, out Lazy<RiverCourse> lazy))
        {
            // Lazy + ExecutionAndPublication: many chunk threads can ask for the same river at once, but
            // it's traced exactly once and everyone gets the identical result.
            lazy = cache.GetOrAdd(key, NewEntry(cell, outlet, s, sampler));
        }
        return lazy.Value;
    }

    // Separate from GetCached so the lambda's captured variables are only allocated when a cell is first
    // seen, not on every lookup (C# allocates a method's closure when the method starts).
    private static Lazy<RiverCourse> NewEntry(Vector2Int cell, bool outlet, WaterSettings s, TerrainHeightSampler sampler)
    {
        return new Lazy<RiverCourse>(() => SafeEvaluate(cell, outlet, s, sampler), LazyThreadSafetyMode.ExecutionAndPublication);
    }

    private static RiverCourse SafeEvaluate(Vector2Int cell, bool outlet, WaterSettings s, TerrainHeightSampler sampler)
    {
        try
        {
            TerrainWorkerPool.GiveUpIfStopped();
            RiverCourse river = outlet ? EvaluateOutlet(cell, s, sampler) : EvaluateSpring(cell, s, sampler);
            if (river != null)
                river.Rank = WaterGenerator.Hash(cell.x, cell.y, s.Seed, outlet ? OutletSalt + 1 : SpringSalt + 1);
            return river;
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

    private static RiverCourse EvaluateSpring(Vector2Int cell, WaterSettings s, TerrainHeightSampler sampler)
    {
        System.Random rng = new System.Random(WaterGenerator.Hash(cell.x, cell.y, s.Seed, SpringSalt));
        float roll = (float)rng.NextDouble();
        // 3 = the highest biome riverSpringLikelihood allowed (times the most snowmelt can add), so this
        // early-out never rejects a spring the full evaluation below could accept.
        if (roll >= Mathf.Min(1f, s.RiverChance * 3f * (1f + s.SnowmeltSprings)))
            return null;

        Vector2 spring = new Vector2(
            (cell.x + 0.15f + 0.7f * (float)rng.NextDouble()) * s.RiverSpacing,
            (cell.y + 0.15f + 0.7f * (float)rng.NextDouble()) * s.RiverSpacing);
        float phase = (float)rng.NextDouble() * 100f;
        spring = OffCrest(spring, sampler);

        if (s.OceansEnabled && OceanGenerator.LandSide(s, spring.x, spring.y) < s.CoastBlendWidth * s.ContinentGradient)
            return null;

        // Springs favor higher ground: none below the minimum elevation, ramping up above it.
        float elevation = sampler.SampleBaseHeight(spring.x, spring.y) - s.SeaLevel;
        float elevationFactor = WaterGenerator.SmoothStep01((elevation - s.RiverMinSpringElevation) / Mathf.Max(1f, s.RiverMinSpringElevation));
        if (elevationFactor <= 0f)
            return null;

        if (LakeGenerator.FindLakeContaining(spring, null, s, sampler) != null)
            return null;

        Biome biome = sampler.SampleBiome(spring.x, spring.y);
        float likelihood = biome == null || !biome.allowsWaterBodies ? 0f : Mathf.Max(0f, biome.riverSpringLikelihood);
        // Snowmelt: above the snow line, springs are more likely (fading in over a quarter of the snow line's height).
        float snow = s.SnowmeltSprings > 0f && s.SnowLineHeight > 0f
            ? WaterGenerator.SmoothStep01((elevation - s.SnowLineHeight) / Mathf.Max(1f, 0.25f * s.SnowLineHeight))
            : 0f;
        if (roll >= s.RiverChance * likelihood * elevationFactor * (1f + s.SnowmeltSprings * snow))
            return null;

        return Trace(spring, Vector2.zero, float.PositiveInfinity, null, phase, true, s, sampler);
    }

    /// <summary>
    /// Water doesn't well up on top of a crest or a saddle, where nothing higher could feed it: from there a spring is moved down the slope, until the land
    /// rises behind it, but only a few steps.
    /// </summary>
    private static Vector2 OffCrest(Vector2 spring, TerrainHeightSampler sampler)
    {
        const float Near = 12f, Far = 28f, Aside = 0.8f; // (units, and to both sides: radians)
        for (int step = 0; step < StepsOffCrest; step++)
        {
            var uphill = new Vector2(
                sampler.SampleBaseHeight(spring.x + GradientEpsilon, spring.y) - sampler.SampleBaseHeight(spring.x - GradientEpsilon, spring.y),
                sampler.SampleBaseHeight(spring.x, spring.y + GradientEpsilon) - sampler.SampleBaseHeight(spring.x, spring.y - GradientEpsilon));
            if (uphill.sqrMagnitude < 1e-6f)
                break;
            uphill.Normalize();
            float here = sampler.SampleBaseHeight(spring.x, spring.y);
            if (Rises(uphill) && Rises(Rotate(uphill, Aside)) && Rises(Rotate(uphill, -Aside)))
                break;
            spring -= uphill * TraceStep;

            bool Rises(Vector2 way) => sampler.SampleBaseHeight(spring.x + way.x * Near, spring.y + way.y * Near) >= here
                && sampler.SampleBaseHeight(spring.x + way.x * Far, spring.y + way.y * Far) >= here;
        }
        return spring;
    }

    private static RiverCourse EvaluateOutlet(Vector2Int lakeCell, WaterSettings s, TerrainHeightSampler sampler)
    {
        LakeFeature lake = LakeGenerator.GetLake(lakeCell, s, sampler);
        if (lake == null || !lake.HasOutlet)
            return null;

        System.Random rng = new System.Random(WaterGenerator.Hash(lakeCell.x, lakeCell.y, s.Seed, OutletSalt));
        float phase = (float)rng.NextDouble() * 100f;
        return Trace(lake.OutletPoint, lake.OutletDirection, lake.Level, lake, phase, false, s, sampler);
    }
}
