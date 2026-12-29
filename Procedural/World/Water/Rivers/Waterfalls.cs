using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Turns steep stretches of a river into waterfalls. Wherever the water surface drops at least as steeply as
/// Waterfall Min Slope over a meaningful height (a river running off a cliff, a ledge, a plateau edge or a
/// sea cliff), the water falls in one or more tiers: a steep drop, then a calmer pool, and again. The water follows the land:
/// pools are only cut a little way into the slope, so a mountain stays a mountain and doesn't get craters. The last drop ends in a
/// wider, deeper plunge pool.
///
/// The land beside it is that of the river's valley, so a fall is a ledge that runs across the valley and dies out in its sides.
/// </summary>
internal static class Waterfalls
{
    // A drop takes up at least this many of the terrain mesh's squares: a sheer one would come out as a row of teeth, because every
    // vertex of the mesh is then either above or below it.
    private const float SquaresToADrop = 1.7f;
    // How steep a drop is where the mesh is fine enough (rise per unit), and how deep a pool is cut into the slope at most.
    private const float Steepest = 2.4f, PoolCut = 2.2f;

    /// <summary>
    /// Shapes the steep stretches of a river, whose levels are even already (RiverGenerator.Levels.cs), and tells where the water falls.
    /// The water only ever gets lower, and never rises downstream.
    /// </summary>
    public static RiverFall[] Shape(RiverLine line, WaterSettings s)
    {
        var falls = new List<RiverFall>();
        var zones = new List<Vector2>(); // from, to (along the river)
        FindSteep(line, s, zones);
        float shortest = SquaresToADrop * s.LodCells + 0.6f;
        for (int z = zones.Count - 1; z >= 0; z--)
        {
            float from = zones[z].x, to = zones[z].y, bottom = LevelAt(line, to);
            float drop = LevelAt(line, from) - bottom, run = Mathf.Max(shortest, drop / Steepest);
            if (to - from < run)
            {
                // A cliff: the water starts to fall a little before its edge, in a notch.
                float start = Mathf.Max(z > 0 ? zones[z - 1].y : 0f, to - run);
                Fall(line, start, to, to, float.PositiveInfinity, falls, s);
            }
            else
            {
                int tiers = Mathf.Clamp(Mathf.RoundToInt(drop / s.WaterfallTierHeight), 1, 12);
                tiers = Mathf.Clamp(tiers, 1, Mathf.Max(1, Mathf.FloorToInt((to - from) / (2.5f * shortest + 3f))));
                float tier = (to - from) / tiers;
                for (int t = tiers - 1; t >= 0; t--)
                {
                    float top = from + tier * t, end = top + tier;
                    float height = LevelAt(line, top) - LevelAt(line, end);
                    Fall(line, top, Mathf.Min(end, top + Mathf.Max(shortest, height / Steepest)), end, PoolCut, falls, s);
                }
            }
        }
        falls.Reverse();
        return falls.ToArray();
    }

    /// <summary>
    /// One tier: the water drops from <paramref name="top"/> to <paramref name="foot"/>, and then goes on as level as
    /// <paramref name="deepest"/> allows, down to its level at <paramref name="end"/>.
    /// </summary>
    private static void Fall(RiverLine line, float top, float foot, float end, float deepest, List<RiverFall> falls, WaterSettings s)
    {
        float high = LevelAt(line, top), low = LevelAt(line, end);
        if (high - low < 0.5f || end - top < 0.5f)
            return;
        Refine(line, top, foot, end, Mathf.Max(1.2f, 0.7f * s.LodCells));
        int first = -1;
        for (int i = 0; i < line.Count; i++)
        {
            float at = line.Arc[i];
            if (at < top - 1e-3f || at > end + 1e-3f)
                continue;
            if (first < 0)
                first = i;
            float falling = at >= foot ? low : Mathf.Lerp(high, low, (at - top) / Mathf.Max(0.01f, foot - top));
            if (!line.Held[i])
                line.Level[i] = Mathf.Min(line.Level[i], Mathf.Max(falling, line.Level[i] - deepest));
            // Over the edge the water is shallow.
            float shallow = at <= foot ? 0.8f : Mathf.Lerp(0.8f, 1f, (at - foot) / Mathf.Max(1f, end - foot));
            line.Depth[i] *= shallow;
        }
        if (first < 0)
            return;

        // The plunge pool.
        float height = high - low;
        for (int i = first; i < line.Count; i++)
        {
            float half = line.HalfWidth[i], pool = 2.2f * half + 4f, beyond = line.Arc[i] - foot;
            if (beyond > pool)
                break;
            if (beyond < 0f || line.Held[i])
                continue;
            float here = Mathf.Sin(Mathf.PI * Mathf.Clamp01((beyond + 0.15f * pool) / (1.15f * pool)));
            line.Depth[i] += here * Mathf.Min(0.2f * height, 0.8f * s.RiverDepth);
            line.HalfWidth[i] = half * (1f + 0.15f * here * Mathf.Min(1f, height / 8f));
        }
        Vector2 direction = line.Points[Mathf.Min(first + 1, line.Count - 1)] - line.Points[Mathf.Max(0, first - 1)];
        falls.Add(new RiverFall
        {
            Position = line.Points[first],
            Direction = direction.sqrMagnitude > 1e-8f ? direction.normalized : new Vector2(1f, 0f),
            Top = high,
            Bottom = low,
            Length = end - top,
        });
    }

    /// <summary>The steep stretches that fall far enough to be a waterfall, with short gentler pieces in between.</summary>
    private static void FindSteep(RiverLine line, WaterSettings s, List<Vector2> zones)
    {
        int n = line.Count, k = 0;
        line.Measure();
        while (k < n - 1)
        {
            if (!Steep(k))
            {
                k++;
                continue;
            }
            int a = k, b = k + 1, j = k + 1;
            while (j < n - 1)
            {
                if (Steep(j))
                    b = ++j;
                else if (j + 1 < n - 1 && Steep(j + 1) && line.Arc[j + 1] - line.Arc[j] < 12f)
                    j++;
                else
                    break;
            }
            k = b;
            if (line.Level[a] - line.Level[b] >= s.WaterfallMinDrop)
                zones.Add(new Vector2(line.Arc[a], line.Arc[b]));
        }

        bool Steep(int i) => line.Level[i] - line.Level[i + 1] >= s.WaterfallMinGrade * Mathf.Max(0.5f, line.Arc[i + 1] - line.Arc[i]);
    }

    /// <summary>Puts points between two places along a river until they are no more than <paramref name="spacing"/> apart, and one at each of them.</summary>
    private static void Refine(RiverLine line, float top, float foot, float end, float spacing)
    {
        InsertAt(line, top);
        InsertAt(line, foot);
        InsertAt(line, end);
        for (int i = 0; i + 1 < line.Count; i++)
        {
            if (line.Arc[i] < top - 1e-3f)
                continue;
            if (line.Arc[i] > end - 1e-3f)
                break;
            int pieces = Mathf.CeilToInt((line.Arc[i + 1] - line.Arc[i]) / spacing - 0.2f);
            if (pieces < 2)
                continue;
            Vector2 a = line.Points[i], b = line.Points[i + 1];
            for (int k = pieces - 1; k >= 1; k--)
                line.Insert(i, k / (float)(k + 1), Vector2.Lerp(a, b, k / (float)pieces));
            line.Measure();
            i += pieces - 1;
        }
    }

    private static void InsertAt(RiverLine line, float place)
    {
        int i = Piece(line, place);
        float from = line.Arc[i], length = line.Arc[i + 1] - from;
        if (place - from < 0.4f || from + length - place < 0.4f)
            return;
        float t = (place - from) / length;
        line.Insert(i, t, Vector2.Lerp(line.Points[i], line.Points[i + 1], t));
        line.Measure();
    }

    private static float LevelAt(RiverLine line, float place)
    {
        int i = Piece(line, place);
        return Mathf.Lerp(line.Level[i], line.Level[i + 1], Mathf.InverseLerp(line.Arc[i], line.Arc[i + 1], place));
    }

    private static int Piece(RiverLine line, float place)
    {
        int i = 0;
        while (i < line.Count - 2 && line.Arc[i + 1] < place)
            i++;
        return i;
    }
}
