using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;

// RiverGenerator: finding the way out of a pit over its lowest saddle, and smoothing that route (see RiverGenerator.cs).
public static partial class RiverGenerator
{
    /// <summary>
    /// Finds where a pit would overflow if it filled with water: a priority-flood on a coarse grid around
    /// the pit's lowest point, always expanding the cell that needs the least water to reach, until it
    /// reaches ground lower than the pit (or the ocean, or a lake, if these lie lower). That's exactly how a basin fills and
    /// spills, so the route it took crosses the rim at its lowest saddle. Water that lies higher than the pit is in the way, and so is
    /// the lake the river flows out of; <paramref name="surfaceCap"/> is that one's level (+infinity for a spring). Tried at a fine spacing first,
    /// then a coarse one to catch outflows across wide basins. Returns false for a basin that would need more than
    /// <see cref="MaxFillDepth"/> of water, or whose outflow is farther than the search area - a genuinely
    /// enclosed basin, where the river ends in a terminal lake.
    /// </summary>
    private static bool TryFindSpillPath(Vector2 pit, float pitHeight, float surfaceCap, LakeFeature sourceLake, WaterSettings s, TerrainHeightSampler sampler, Queue<Vector2> path)
    {
        return TryFindSpillPath(pit, pitHeight, surfaceCap, SpillGridSpacing, sourceLake, s, sampler, path)
            || TryFindSpillPath(pit, pitHeight, surfaceCap, SpillGridSpacing * 3f, sourceLake, s, sampler, path);
    }

    private static bool TryFindSpillPath(Vector2 pit, float pitHeight, float surfaceCap, float spacing, LakeFeature sourceLake, WaterSettings s, TerrainHeightSampler sampler, Queue<Vector2> path)
    {
        const int radius = SpillGridRadius;
        const int size = radius * 2 + 1;
        int cells = size * size;
        bool[] visited = new bool[cells];
        int[] parent = new int[cells];
        CellHeap open = new CellHeap(256);

        // The grid is aligned to the world (not to the pit), so every search - by other rivers draining into the same
        // basin, or by this one spilling on through a chain of pits - reads the same points, cached (GroundAtCorner).
        Vector2 center = new Vector2(Mathf.Round(pit.x / spacing) * spacing, Mathf.Round(pit.y / spacing) * spacing);
        int startIndex = radius * size + radius;
        visited[startIndex] = true;
        parent[startIndex] = -1;
        open.Push(pitHeight, startIndex);
        int found = -1;

        while (open.Count > 0 && found < 0)
        {
            open.Pop(out float level, out int current);
            if (level > pitHeight + MaxFillDepth)
                break;

            int cx = current % size;
            int cy = current / size;
            for (int dy = -1; dy <= 1 && found < 0; dy++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0)
                        continue;

                    int nx = cx + dx;
                    int ny = cy + dy;
                    if (nx < 0 || ny < 0 || nx >= size || ny >= size)
                        continue;

                    int neighbor = ny * size + nx;
                    if (visited[neighbor])
                        continue;

                    visited[neighbor] = true;
                    parent[neighbor] = current;
                    Vector2 point = center + new Vector2((nx - radius) * spacing, (ny - radius) * spacing);

                    // Only ground lower than the pit's own bottom counts as an outflow: anything higher
                    // is still part of the same (combined) basin, and would just drain back into the pit.
                    float height = GroundAtCorner(Mathf.RoundToInt(point.x / TraceStep), Mathf.RoundToInt(point.y / TraceStep), sampler);
                    LakeFeature lake = LakeGenerator.FindLakeNear(point, null, InletReach(s), s, sampler);
                    bool sea = lake == null && s.OceansEnabled && height < s.SeaLevel && OceanGenerator.LandSide(s, point.x, point.y) < 0f;
                    if (lake != null || sea)
                    {
                        if (lake == sourceLake && lake != null || !FlowsInto(sea ? s.SeaLevel : lake.Level, Mathf.Min(pitHeight, surfaceCap)))
                            continue;
                        found = neighbor;
                        break;
                    }
                    if (height < pitHeight - 1f)
                    {
                        found = neighbor;
                        break;
                    }

                    open.Push(Mathf.Max(level, height), neighbor);
                }
            }
        }

        if (found < 0)
            return false;

        List<Vector2> route = new List<Vector2>();
        for (int cell = found; cell >= 0; cell = parent[cell])
            route.Add(center + new Vector2((cell % size - radius) * spacing, (cell / size - radius) * spacing));
        route.Reverse();
        route[0] = pit;   // leaves from the pit itself, not the grid point nearest to it

        // The grid route is a staircase of 45/90 degree moves - smooth it, then walk it at TraceStep.
        route = Wind(ChaikinSmooth(ChaikinSmooth(route)), sourceLake, s, sampler);
        path.Clear();
        float carried = 0f;
        for (int i = 1; i < route.Count; i++)
        {
            Vector2 a = route[i - 1];
            Vector2 b = route[i];
            float segment = (b - a).magnitude;
            float t = TraceStep - carried;
            while (t <= segment)
            {
                path.Enqueue(Vector2.Lerp(a, b, t / segment));
                t += TraceStep;
            }
            carried = segment - (t - TraceStep);
        }

        if (path.Count == 0)
            path.Enqueue(route[route.Count - 1]);
        return true;
    }

    /// <summary>
    /// The way over a grid runs in long straight lines, and a river along it would look like a canal. So it is led to and fro over the
    /// ground, by as much as the river winds elsewhere, but not up onto higher ground, and it starts and ends where it did. (By the noise of the land, and in
    /// a regular swing besides: where the noise hardly changes along a line, it only moves the line aside.)
    /// </summary>
    private static List<Vector2> Wind(List<Vector2> route, LakeFeature sourceLake, WaterSettings s, TerrainHeightSampler sampler)
    {
        const float Step = 8f, Highest = 1.5f, Swing = 0.4f;
        float width = 0.3f * s.RiverMeander * s.RiverMeanderWavelength / 0.55f;
        if (width < 1f)
            return route;
        var points = new List<Vector2> { route[0] };
        float length = 0f, carried = 0f;
        for (int i = 1; i < route.Count; i++)
        {
            float segment = Vector2.Distance(route[i - 1], route[i]), t = Step - carried;
            for (; t <= segment; t += Step)
                points.Add(Vector2.Lerp(route[i - 1], route[i], t / segment));
            carried = segment - (t - Step);
            length += segment;
        }
        points.Add(route[route.Count - 1]);

        int n = points.Count;
        float turns = Step * 2f * Mathf.PI / Mathf.Max(60f, 1.1f * s.RiverMeanderWavelength), begins = 0.01f * (route[0].x + 1.7f * route[0].y);
        var aside = new Vector2[n];
        var share = new float[n];
        for (int i = 1; i < n - 1; i++)
        {
            Vector2 p = points[i];
            float ends = WaterGenerator.SmoothStep01(Mathf.Min(i, n - 1 - i) * Step / Mathf.Min(70f, 0.45f * length)), wave = 1.2f * s.RiverMeanderWavelength;
            Vector2 along = (points[i + 1] - points[i - 1]).normalized;
            aside[i] = new Vector2(Noise(p, wave, 3.7f) + 0.22f * Noise(p, 0.4f * wave, 11.3f), Noise(p, wave, 27.1f) + 0.22f * Noise(p, 0.4f * wave, 41.9f)) * (width * ends)
                + new Vector2(-along.y, along.x) * (Swing * width * ends * Mathf.Sin(i * turns + begins));
            if (i % 2 == 0 && i < n - 2)
                continue;   // (to look at every other one is enough)
            float ground = RoughHeight(p.x, p.y, sampler);
            for (share[i] = 1f; share[i] > 0.01f; share[i] -= 0.25f)
            {
                Vector2 there = p + aside[i] * share[i];
                if (RoughHeight(there.x, there.y, sampler) < ground + Highest && LakeGenerator.FindLakeNear(there, null, InletReach(s), s, sampler) == null)
                    break;
            }
        }
        for (int i = 2; i < n - 2; i += 2)
            share[i] = Mathf.Min(share[i - 1], share[i + 1]);
        // Evenly, and nowhere further than there is room.
        for (int pass = 0; pass < 6; pass++)
        {
            float before = share[0];
            for (int i = 1; i < n - 1; i++)
            {
                float here = share[i];
                share[i] = Mathf.Min(here, 0.25f * before + 0.5f * here + 0.25f * share[i + 1]);
                before = here;
            }
        }
        for (int i = 1; i < n - 1; i++)
            points[i] += aside[i] * Mathf.Max(0f, share[i]);
        return points;

        float Noise(Vector2 p, float wave, float salt) => 2f * Mathf.PerlinNoise(p.x / wave + salt, p.y / wave + 2.3f * salt) - 1f;
    }

    // The ground at the corners of a grid of TraceStep units, shared by all rivers: where there are many, they come by the same places again and again.
    // The corners are fixed, so what is kept never depends on which river asked first.
    private const int GroundTile = 32, MostGroundTiles = 6000;
    private static readonly ConcurrentDictionary<long, float[]> Ground = new ConcurrentDictionary<long, float[]>();
    private static int groundTiles;

    private static float GroundAtCorner(int x, int y, TerrainHeightSampler sampler)
    {
        long key = PlaceKey(x >> 5, y >> 5);
        if (!Ground.TryGetValue(key, out float[] tile))
        {
            tile = new float[GroundTile * GroundTile];
            for (int i = 0; i < tile.Length; i++)
                tile[i] = float.NaN;
            if (Interlocked.Increment(ref groundTiles) > MostGroundTiles)
                ClearGround();   // a long journey: start over rather than keep growing
            tile = Ground.GetOrAdd(key, tile);
        }
        int corner = (y & 31) * GroundTile + (x & 31);
        float height = Volatile.Read(ref tile[corner]);
        if (float.IsNaN(height))
        {
            height = sampler.SampleBaseHeight(x * TraceStep, y * TraceStep);
            Volatile.Write(ref tile[corner], height);
        }
        return height;
    }

    /// <summary>The ground at a place, evenly between the corners of that grid: exact enough to find the way downhill, and a fraction of the work.</summary>
    internal static float RoughHeight(float x, float y, TerrainHeightSampler sampler)
    {
        float gx = x / TraceStep, gy = y / TraceStep;
        int left = Mathf.FloorToInt(gx), low = Mathf.FloorToInt(gy);
        float u = gx - left, v = gy - low;
        return Mathf.Lerp(Mathf.Lerp(GroundAtCorner(left, low, sampler), GroundAtCorner(left + 1, low, sampler), u),
            Mathf.Lerp(GroundAtCorner(left, low + 1, sampler), GroundAtCorner(left + 1, low + 1, sampler), u), v);
    }

    private static void ClearGround()
    {
        Ground.Clear();
        Interlocked.Exchange(ref groundTiles, 0);
    }

    private static List<Vector2> ChaikinSmooth(List<Vector2> points)
    {
        if (points.Count < 3)
            return points;

        List<Vector2> smoothed = new List<Vector2>(points.Count * 2);
        smoothed.Add(points[0]);
        for (int i = 0; i < points.Count - 1; i++)
        {
            smoothed.Add(Vector2.Lerp(points[i], points[i + 1], 0.25f));
            smoothed.Add(Vector2.Lerp(points[i], points[i + 1], 0.75f));
        }
        smoothed.Add(points[points.Count - 1]);
        return smoothed;
    }

    /// <summary>Minimal binary min-heap of (key, cell index), for the spill priority-flood.</summary>
    private sealed class CellHeap
    {
        private float[] keys;
        private int[] values;
        public int Count;

        public CellHeap(int capacity)
        {
            keys = new float[capacity];
            values = new int[capacity];
        }

        public void Push(float key, int value)
        {
            if (Count == keys.Length)
            {
                Array.Resize(ref keys, Count * 2);
                Array.Resize(ref values, Count * 2);
            }

            int i = Count++;
            while (i > 0)
            {
                int parentIndex = (i - 1) / 2;
                if (keys[parentIndex] <= key)
                    break;
                keys[i] = keys[parentIndex];
                values[i] = values[parentIndex];
                i = parentIndex;
            }
            keys[i] = key;
            values[i] = value;
        }

        public void Pop(out float key, out int value)
        {
            key = keys[0];
            value = values[0];
            Count--;
            if (Count == 0)
                return;

            float lastKey = keys[Count];
            int lastValue = values[Count];
            int i = 0;
            while (true)
            {
                int child = i * 2 + 1;
                if (child >= Count)
                    break;
                if (child + 1 < Count && keys[child + 1] < keys[child])
                    child++;
                if (lastKey <= keys[child])
                    break;
                keys[i] = keys[child];
                values[i] = values[child];
                i = child;
            }
            keys[i] = lastKey;
            values[i] = lastValue;
        }
    }
}
