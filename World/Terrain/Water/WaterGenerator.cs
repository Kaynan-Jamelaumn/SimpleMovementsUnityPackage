using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Entry point for water generation, plus small helpers shared by the individual water body generators
/// (<see cref="OceanGenerator"/>, <see cref="LakeGenerator"/>, <see cref="RiverGenerator"/>).
///
/// Water bodies are geographic features, not height ranges: each type has its own placement rules,
/// its own water level and its own way of shaping the terrain, and none of them is decided by biome.
/// Every feature is a pure function of world position + seed (like the Voronoi biome points), computed
/// once and cached globally, so all chunks see exactly the same oceans, lakes and river paths - which
/// is what keeps them seamless across chunk borders.
/// </summary>
public static class WaterGenerator
{
    /// <summary>
    /// Forgets every cached lake, pond and river. Must be called whenever a new world is generated
    /// (seed or settings changed), for the same reason as <see cref="VoronoiBiomeGenerator.ClearCache"/>.
    /// </summary>
    public static void ClearCaches()
    {
        TerrainWorkerPool.AwaitEnded();
        LakeGenerator.ClearCache();
        RiverGenerator.ClearCache();
        SeaStacks.ClearCache();
        VolcanoGenerator.ClearCache();
        ErosionTiles.ClearCache();
        MountainMassifs.ClearCache();
        // Landmark spots are chosen from the world's shape, so they go with it.
        ObjectPlacementEngine.ClearCaches();
    }

    /// <summary>
    /// Gathers every water feature that can influence the given (padded) chunk area and prepares the
    /// per-cell data used while its height map is generated.
    /// </summary>
    public static ChunkWaterContext CreateChunkContext(WaterSettings settings, TerrainHeightSampler sampler, Vector2 origin, int size)
    {
        int padding = 0;
        return CreateChunkContext(settings, sampler, origin, size, ref padding, 0);
    }

    /// <summary>
    /// The same for a chunk with a strip around it, <paramref name="padding"/> cells wide - or <paramref name="paddingNearRivers"/>, when a river
    /// is that close. (Only there different kinds of water meet, and the water's mesh has to know more of what is around the chunk.)
    /// </summary>
    internal static ChunkWaterContext CreateChunkContext(WaterSettings settings, TerrainHeightSampler sampler, Vector2 chunkOrigin, int chunkSize,
        ref int padding, int paddingNearRivers)
    {
        int everywhere = padding, widest = Mathf.Max(padding, paddingNearRivers);
        Vector2 rectMin = chunkOrigin - new Vector2(widest, widest);
        Vector2 rectMax = chunkOrigin + new Vector2(chunkSize - 1 + widest, chunkSize - 1 + widest);
        long total = GenerationStats.Start();

        long stage = GenerationStats.Start();
        List<LakeFeature> lakes = new List<LakeFeature>();
        LakeGenerator.GatherForRect(rectMin, rectMax, settings, sampler, lakes);
        GenerationStats.Record(GenerationStats.WaterLakes, stage);

        stage = GenerationStats.Start();
        List<RiverPath> rivers = new List<RiverPath>();
        RiverGenerator.Gather(rectMin, rectMax, settings, sampler, rivers);
        GenerationStats.Record(GenerationStats.WaterRivers, stage);

        // Areas kept dry (the hub city and its levelled ring): drop every lake and river that reaches them. The test
        // uses each feature as a whole, so every chunk drops the same ones and nothing is cut at a chunk border. A river that flows into a
        // dropped one goes as well: it would end on dry land. And one that goes on from a dropped one: it would begin as broad as that one is, out of nothing.
        if (WorldAreas.Count > 0)
        {
            lakes.RemoveAll(l => WorldAreas.Touches(WorldAreaRules.NoWater, l.Center, l.BoundRadius));
            rivers.RemoveAll(river =>
            {
                for (; river != null; river = river.EndsIn)
                    for (RiverPath part = river; part != null; part = RiverGenerator.UpperCourseOf(part, settings, sampler))
                        if (RiverTouchesDryArea(part) || IsLeftOut(part.SourceLake) || (part.EndsIn == null && IsLeftOut(part.Course?.MouthLake)))
                            return true;
                return false;
            });
        }

        // Lakes created where a river got trapped aren't on the lake grid - they come with their river.
        for (int i = 0; i < rivers.Count; i++)
        {
            LakeFeature terminal = rivers[i].TerminalLake;
            if (terminal != null && terminal.Intersects(rectMin, rectMax) && !lakes.Contains(terminal)
                && !(WorldAreas.Count > 0 && WorldAreas.Touches(WorldAreaRules.NoWater, terminal.Center, terminal.BoundRadius)))
                lakes.Add(terminal);
        }

        // Resolve every lake's final water level up front (it's computed once, lazily, from the global
        // river data) rather than on first touch inside the per-cell loops.
        stage = GenerationStats.Start();
        for (int i = 0; i < lakes.Count; i++)
        {
            float unused = lakes[i].WaterLevel;
        }
        GenerationStats.Record(GenerationStats.WaterLakeLevels, stage);

        if (rivers.Count > 0)
            padding = widest;
        var context = new ChunkWaterContext(settings, chunkOrigin - new Vector2(padding, padding), chunkSize + 2 * padding, lakes, rivers, everywhere);
        GenerationStats.Record(GenerationStats.WaterSetup, total);
        return context;
    }

    /// <summary>Is this lake left out, because it reaches into an area that is kept dry?</summary>
    private static bool IsLeftOut(LakeFeature lake) => lake != null && WorldAreas.Touches(WorldAreaRules.NoWater, lake.Center, lake.BoundRadius);

    private static bool RiverTouchesDryArea(RiverPath river)
    {
        if (river == null || river.Points == null)
            return false;
        Vector2 mid = (river.BoundsMin + river.BoundsMax) * 0.5f;
        float boundRadius = (river.BoundsMax - river.BoundsMin).magnitude * 0.5f;
        if (!WorldAreas.Touches(WorldAreaRules.NoWater, mid, boundRadius + 64f))
            return false;
        for (int i = 0; i < river.Points.Length; i++)
        {
            float valley = river.ValleyHalfWidth != null && i < river.ValleyHalfWidth.Length ? river.ValleyHalfWidth[i] : 0f;
            float half = river.HalfWidth != null && i < river.HalfWidth.Length ? river.HalfWidth[i] : 0f;
            if (WorldAreas.Touches(WorldAreaRules.NoWater, river.Points[i], Mathf.Max(valley, half) + 8f))
                return true;
        }
        return false;
    }

    public static float SmoothStep01(float v)
    {
        if (v <= 0f) return 0f;
        if (v >= 1f) return 1f;
        return v * v * (3f - 2f * v);
    }

    /// <summary>Normalized fractal Perlin noise, roughly in [-1, 1].</summary>
    public static float Fbm(float x, float y, int seed, float salt, int octaves)
    {
        float shift = seed * 0.0001f + salt, shiftX = NoiseOffset.Of(shift), shiftY = NoiseOffset.Of(shift * 1.31f);
        float amplitude = 1f;
        float frequency = 1f;
        float sum = 0f;
        float norm = 0f;

        for (int o = 0; o < octaves; o++)
        {
            sum += (Mathf.PerlinNoise(x * frequency + shiftX, y * frequency + shiftY) * 2f - 1f) * amplitude;
            norm += amplitude;
            amplitude *= 0.5f;
            frequency *= 2.07f;
        }

        return norm > 0f ? sum / norm : 0f;
    }

    /// <summary>Well-mixed deterministic hash (Squirrel Eiserloh's bit noise) for seeding per-cell RNGs.</summary>
    public static int Hash(int x, int y, int seed, int salt)
    {
        unchecked
        {
            uint h = (uint)x * 0xB5297A4Du;
            h += (uint)seed;
            h ^= (uint)y * 0x68E31DA4u;
            h += (uint)salt * 0x1B56C4E9u;
            h ^= h >> 8;
            h += h << 13 ^ 0x68E31DA4u;
            h ^= h >> 7;
            h *= 0x1B56C4E9u;
            h ^= h << 17;
            h ^= h >> 11;
            return (int)h;
        }
    }

    public static long CellKey(Vector2Int cell)
    {
        return ((long)cell.x << 32) | (uint)cell.y;
    }

    public static Vector2Int CellOf(Vector2 position, float spacing)
    {
        return new Vector2Int(Mathf.FloorToInt(position.x / spacing), Mathf.FloorToInt(position.y / spacing));
    }
}
