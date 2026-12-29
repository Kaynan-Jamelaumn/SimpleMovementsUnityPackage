using System.Collections.Generic;
using UnityEngine;

// RiverGenerator: the final shape of a river - its water level from source to mouth, waterfalls, valley (see RiverGenerator.cs).
public static partial class RiverGenerator
{
    // The water's level is averaged over so many units up and down the river, a few times, and gets at most this much lower by it:
    // a river wears small steps down to an even slope, and only cuts a notch into the edge of a cliff.
    private const float GradeReach = 34f, GradeCut = 2.5f;
    private const int GradePasses = 3;
    // The ground beside the bank starts level and gets steeper over about so many units, up to the valley's slope.
    private const float ValleyFoot = 5f;

    // The sides of a valley are never steeper than this (rise per unit), not even beside a waterfall; and where they would take longer than
    // this to come out of the land, they are steeper instead. So a river at the foot of a mountain doesn't take the mountain away.
    private const float SteepestValley = 5f, LongestSide = 45f;

    /// <summary>How much a valley's side is higher than the river's bank, this far from the channel.</summary>
    private static float ValleyRise(float beyond, WaterSettings s) => ValleyRise(beyond, s.RiverValleySlopeTan);

    private static float ValleyRise(float beyond, float slope) => beyond <= 0f ? 0f : slope * beyond * beyond / (beyond + ValleyFoot);

    /// <summary>
    /// Evens out the water level along a river. What the ground allows is a staircase: long level stretches, and a drop wherever the
    /// land falls. Real rivers have worn such steps down, so the level slopes gently - always lower than before, by a few units at most, and
    /// never rising downstream.
    /// </summary>
    private static void Grade(RiverLine line)
    {
        int n = line.Count;
        line.Measure();
        float[] arc = line.Arc;
        var highest = line.Level.ToArray();
        var level = line.Level.ToArray();
        var sum = new float[n];
        var next = new float[n];
        for (int pass = 0; pass < GradePasses; pass++)
        {
            for (int i = 1; i < n; i++)
                sum[i] = sum[i - 1] + 0.5f * (level[i] + level[i - 1]) * (arc[i] - arc[i - 1]);
            int from = 0, to = 0;
            for (int i = 0; i < n; i++)
            {
                float average = (Sum(arc[i] + GradeReach, ref to) - Sum(arc[i] - GradeReach, ref from)) / (2f * GradeReach);
                next[i] = line.Held[i] ? level[i] : Mathf.Max(highest[i] - GradeCut, Mathf.Min(level[i], average));
            }
            next.CopyTo(level, 0);
        }
        for (int i = 0; i < n; i++)
            line.Level[i] = i > 0 && !line.Held[i] ? Mathf.Min(level[i], line.Level[i - 1]) : level[i];
        // (Not lower than the water it is led to: that has its level.)
        for (int i = n - 2; i >= 0; i--)
            if (!line.Held[i])
                line.Level[i] = Mathf.Max(line.Level[i], line.Level[i + 1]);

        // The level added up from the source to a place; it goes on level before the source and after the mouth.
        float Sum(float place, ref int k)
        {
            if (place <= arc[0])
                return (place - arc[0]) * level[0];
            if (place >= arc[n - 1])
                return sum[n - 1] + (place - arc[n - 1]) * level[n - 1];
            while (k < n - 2 && arc[k + 1] < place)
                k++;
            float along = place - arc[k], length = arc[k + 1] - arc[k];
            float there = length > 1e-5f ? Mathf.Lerp(level[k], level[k + 1], along / length) : level[k];
            return sum[k] + 0.5f * (level[k] + there) * along;
        }
    }

    /// <summary>Puts points into the bends, so that they are drawn as curves and not as corners.</summary>
    private static void RoundBends(RiverLine line)
    {
        const float LongEnough = 5f;
        int n = line.Count;
        var given = line.Points.ToArray();
        for (int i = n - 2; i >= 0; i--)
        {
            Vector2 a = given[i], b = given[i + 1], along = b - a;
            float length = along.magnitude;
            if (length < LongEnough)
                continue;
            Vector2 before = i > 0 ? given[i - 1] : a - along, after = i + 2 < n ? given[i + 2] : b + along;
            float turn = Mathf.Max(Turn(a - before, along), Turn(along, after - b));
            int pieces = turn > 0.35f ? 3 : turn > 0.12f ? 2 : 1;
            // The curve through all points (Catmull-Rom); the neighbours count as if they were as far away as these two.
            Vector2 inA = Along(a - before, along) * length, outB = Along(along, after - b) * length;
            for (int k = pieces - 1; k >= 1; k--)
            {
                float t = k / (float)pieces, t2 = t * t, t3 = t2 * t;
                line.Insert(i, t, a * (2f * t3 - 3f * t2 + 1f) + inA * (t3 - 2f * t2 + t) + b * (-2f * t3 + 3f * t2) + outB * (t3 - t2));
            }
        }

        float Turn(Vector2 from, Vector2 to)
        {
            float lengths = from.magnitude * to.magnitude;
            return lengths > 1e-6f ? Mathf.Acos(Mathf.Clamp(Vector2.Dot(from, to) / lengths, -1f, 1f)) : 0f;
        }

        Vector2 Along(Vector2 from, Vector2 to)
        {
            Vector2 sum = from.normalized + to.normalized;
            return sum.sqrMagnitude > 1e-6f ? sum.normalized : to.normalized;
        }
    }

    /// <summary>
    /// How steep the sides of the valley are at every point: as set, but steeper than the land already is there (a mountainside beside the
    /// river stays one), and steeper below a steep stretch: there the sides would otherwise reach under the banks of the water further up,
    /// which lies higher but close by.
    /// </summary>
    private static float[] FindValleySlopes(RiverLine line, float[] sideSlopes, WaterSettings s)
    {
        int n = line.Count;
        var slopes = new float[n];
        float farthest = s.RiverMaxValleyHalfWidth + ValleyFade;
        for (int i = 0; i < n; i++)
        {
            float slope = Mathf.Max(s.RiverValleySlopeTan, Mathf.Max(1.3f * sideSlopes[i], sideSlopes[i] + CutAt(line, i, s) / LongestSide));
            for (int k = i - 1; k >= 0 && line.Arc[i] - line.Arc[k] < 1.5f * farthest; k--)
            {
                float higher = line.Level[k] - line.Level[i];
                if (higher < 0.1f)
                    continue;
                // From here to the bank beside that point.
                float bank = line.HalfWidth[k] + 2.5f, away = Mathf.Sqrt((line.Points[k] - line.Points[i]).sqrMagnitude + bank * bank) - line.HalfWidth[i];
                if (away < 1f)
                    away = 1f;
                slope = Mathf.Max(slope, 1.1f * higher * (away + ValleyFoot) / (away * away));
            }
            slopes[i] = Mathf.Min(slope, SteepestValley);
        }
        return slopes;
    }

    /// <summary>How far the river's bank lies below the land at its edge.</summary>
    private static float CutAt(RiverLine line, int i, WaterSettings s) =>
        Mathf.Max(0f, line.HighGround[i] - line.SideSlope[i] * (BankWidth(s) + 4f) - line.Level[i] - s.RiverBankFreeboard);

    /// <summary>How steeply the land rises beside the river: the steepest within a short way up and down it.</summary>
    private static float[] FindSideSlopes(RiverLine line)
    {
        const float Around = 25f;
        int n = line.Count;
        var slopes = new float[n];
        for (int i = 0; i < n; i++)
        {
            for (int k = i; k >= 0 && line.Arc[i] - line.Arc[k] < Around; k--)
                slopes[i] = Mathf.Max(slopes[i], line.SideSlope[k]);
            for (int k = i + 1; k < n && line.Arc[k] - line.Arc[i] < Around; k++)
                slopes[i] = Mathf.Max(slopes[i], line.SideSlope[k]);
        }
        return slopes;
    }

    /// <summary>The finished river: its bed, and a valley as wide as it is cut into the land.</summary>
    private static RiverPath Finish(RiverLine line, RiverFall[] falls, RiverCourse course, WaterSettings s)
    {
        int n = line.Count;
        float length = line.Measure();
        float[] sideSlopes = FindSideSlopes(line);
        var river = new RiverPath
        {
            Points = line.Points.ToArray(),
            Surface = line.Level.ToArray(),
            Bed = new float[n],
            HalfWidth = line.HalfWidth.ToArray(),
            ValleyHalfWidth = new float[n],
            ValleySlope = FindValleySlopes(line, sideSlopes, s),
            SourceLake = course.SourceLake,
            Length = length,
            Falls = falls,
            Rank = course.Rank,
            Course = course,
        };

        Vector2 min = new Vector2(float.MaxValue, float.MaxValue), max = new Vector2(float.MinValue, float.MinValue);
        for (int i = 0; i < n; i++)
        {
            river.Bed[i] = river.Surface[i] - line.Depth[i];

            // How far below the untouched terrain the river runs decides the valley: a shallow cut makes
            // a wide gentle valley, a deep one (cutting through a rise) a gorge, capped at the max width. Where the land beside the river
            // rises, the valley's side takes longer to come out of it.
            float narrow = river.HalfWidth[i] * 2.2f + 6f, cut = CutAt(line, i, s);
            float side = Mathf.Min(LongestSide, cut / Mathf.Max(0.1f, river.ValleySlope[i] - sideSlopes[i]));
            river.ValleyHalfWidth[i] = Mathf.Min(narrow + Mathf.Min(1f, cut) * ValleyFoot + side, Mathf.Max(narrow, s.RiverMaxValleyHalfWidth));

            Vector2 reach = Vector2.one * (river.ValleyHalfWidth[i] + ValleyFade);
            min = Vector2.Min(min, river.Points[i] - reach);
            max = Vector2.Max(max, river.Points[i] + reach);
        }
        river.BoundsMin = min;
        river.BoundsMax = max;
        return river;
    }
}
