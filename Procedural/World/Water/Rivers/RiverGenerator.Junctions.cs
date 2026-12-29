using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;

// RiverGenerator: rivers that meet (see RiverGenerator.cs).
//
// Rivers are traced independently, so two of them often end up in the same valley. There one flows into the other, and from there
// on they are one river with one water level. Three questions are settled for that, each once per river and for everybody:
//
// 1. Where does a river end (EndOf)? Two rivers have a fixed order (RiverCourse.Compare): the one that reaches lower water, or else
//    the longer one, goes on. The other one ends where it first comes near it - near the part of it that is there: that river may end
//    in a third one before. So the answer only depends on rivers further up in the order.
// 2. How high may its water stand (LevelsOf)? A river that takes in a lower one is itself as low from there on. So this
//    only depends on the rivers that flow into it, further down in the order.
// 3. What does it look like (PathOf)? It is led to the river it flows into, in a bend, and its water comes down to that river's. That
//    river has to be finished for it: again one further up.
//
// None of it goes round in circles, so chunks can ask from any thread, in any order, and all see the same rivers.
public static partial class RiverGenerator
{
    // Rivers never run side by side with less land than this between their banks: they meet instead.
    private const float RoomBetween = 8f;
    // Where one lies lower, its valley needs room too. At most this much is made for it.
    private const float MostValleyRoom = 45f;
    // The bend with which a river flows into another one is no longer than this.
    private const float JoinLength = 110f;
    // What is left of a smaller river has to be this long, or it is no river.
    private const float ShortestTributary = 90f;
    // A river that would make the bigger one cut in deeper than this is left out.
    private const float DeepestCapture = 8f;

    private static RiverEnd EndOf(RiverCourse river, WaterSettings s, TerrainHeightSampler sampler) =>
        (Volatile.Read(ref river.End) ?? Keep(ref river.End, NewEnd(river, s, sampler))).Value;

    private static float[] LevelsOf(RiverCourse river, WaterSettings s, TerrainHeightSampler sampler) =>
        (Volatile.Read(ref river.Levels) ?? Keep(ref river.Levels, NewLevels(river, s, sampler))).Value;

    /// <summary>The finished river; null when nothing of it is left.</summary>
    private static RiverPath PathOf(RiverCourse river, WaterSettings s, TerrainHeightSampler sampler) =>
        (Volatile.Read(ref river.Path) ?? Keep(ref river.Path, NewPath(river, s, sampler))).Value;

    // Many chunk threads can ask at once: it is worked out by one of them, and everyone gets the identical result. (Methods of their
    // own, so that their lambdas are only allocated the first time.)
    private static Lazy<RiverEnd> NewEnd(RiverCourse river, WaterSettings s, TerrainHeightSampler sampler) =>
        new Lazy<RiverEnd>(() => Safely(() => FindEnd(river, s, sampler), RiverEnd.Own), LazyThreadSafetyMode.ExecutionAndPublication);

    private static Lazy<float[]> NewLevels(RiverCourse river, WaterSettings s, TerrainHeightSampler sampler) =>
        new Lazy<float[]>(() => Safely(() => FindLevels(river, s, sampler), river.Highest), LazyThreadSafetyMode.ExecutionAndPublication);

    private static Lazy<RiverPath> NewPath(RiverCourse river, WaterSettings s, TerrainHeightSampler sampler) =>
        new Lazy<RiverPath>(() => Safely(() => Shape(river, s, sampler), null), LazyThreadSafetyMode.ExecutionAndPublication);

    private static Lazy<T> Keep<T>(ref Lazy<T> place, Lazy<T> mine) => Interlocked.CompareExchange(ref place, mine, null) ?? mine;

    private static T Safely<T>(Func<T> make, T otherwise)
    {
        try
        {
            return make();
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            return otherwise;
        }
    }

    // ------------------------------------------------------------------------------------------------ 1. where it ends

    /// <summary>Is this point of a river still part of it once it is known where it ends?</summary>
    private static bool IsThere(RiverCourse river, int point, WaterSettings s, TerrainHeightSampler sampler)
    {
        RiverEnd end = EndOf(river, s, sampler);
        return end != RiverEnd.Gone && (end.Into == null || point <= end.Last);
    }

    /// <summary>The lake a river ends in that is its own, if it is there: not when the river flows into another one.</summary>
    private static LakeFeature OwnLake(RiverCourse river, WaterSettings s, TerrainHeightSampler sampler)
    {
        if (river.TerminalLake == null)
            return null;
        RiverEnd end = EndOf(river, s, sampler);
        return end != RiverEnd.Gone && end.Into == null ? river.TerminalLake : null;
    }

    private static RiverEnd FindEnd(RiverCourse river, WaterSettings s, TerrainHeightSampler sampler)
    {
        if (!s.RiverJunctions)
            return RiverEnd.Own;

        // The rivers around it that go on where they meet it, and their points by place.
        float widest = Mathf.Max(NarrowestHalf(s), 0.5f * Mathf.Max(s.RiverMouthWidth, s.RiverSourceWidth) * (1f + s.RiverWidthVariation) * (1f + EstuaryWidening));
        float room = BankWidth(s) + RoomBetween, reach = 2f * widest + room + MostValleyRoom;
        var others = new List<RiverCourse>();
        GatherCourses(river.Min, river.Max, Mathf.Max(reach, MaxTerminalLakeRadius * 1.4f + room), s, sampler, others);
        others.RemoveAll(o => o == river || RiverCourse.Compare(o, river) > 0);
        if (others.Count == 0)
            return RiverEnd.Own;
        others.Sort(RiverCourse.Compare);
        var places = new Dictionary<long, List<KeyValuePair<RiverCourse, int>>>();
        foreach (RiverCourse other in others)
            for (int k = 0; k < other.Points.Length; k++)
            {
                Vector2 p = other.Points[k];
                if (p.x < river.Min.x - reach || p.y < river.Min.y - reach || p.x > river.Max.x + reach || p.y > river.Max.y + reach)
                    continue;
                long key = PlaceKey(Mathf.FloorToInt(p.x / reach), Mathf.FloorToInt(p.y / reach));
                if (!places.TryGetValue(key, out var there))
                    places[key] = there = new List<KeyValuePair<RiverCourse, int>>();
                there.Add(new KeyValuePair<RiverCourse, int>(other, k));
            }

        // Down the river: the first place where it comes near one of them, or near a lake that one of them ends in.
        for (int i = 0; i < river.Points.Length; i++)
        {
            Vector2 p = river.Points[i];
            if (river.SourceLake != null && river.SourceLake.TryGetLocal(p.x, p.y, out float rho, out _) && rho < 1.25f)
                continue;   // still leaving its own lake

            foreach (RiverCourse other in others)
            {
                LakeFeature lake = other.TerminalLake;
                if (lake != null && lake.TryGetLocal(p.x, p.y, out _, out float beyond) && beyond < lake.RimWidth + river.HalfWidth[i] + 2f
                    && OwnLake(other, s, sampler) != null)
                    return Ends(river, i, other, 0, true);
            }

            RiverCourse nearest = null;
            int at = 0;
            float distance = float.MaxValue;
            int cx = Mathf.FloorToInt(p.x / reach), cy = Mathf.FloorToInt(p.y / reach);
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (!places.TryGetValue(PlaceKey(cx + dx, cy + dy), out var there))
                        continue;
                    foreach (KeyValuePair<RiverCourse, int> place in there)
                    {
                        RiverCourse other = place.Key;
                        int k = place.Value;
                        float away = Vector2.Distance(p, other.Points[k]);
                        float needed = river.HalfWidth[i] + other.HalfWidth[k] + room
                            + Mathf.Min(MostValleyRoom, Mathf.Abs(river.Highest[i] - other.Highest[k]) / s.RiverValleySlopeTan);
                        // Close to the sea each has a mouth of its own, instead of turning along the beach to the other one. Two mouths can even
                        // be one bay: at sea level they have the same water anyway.
                        if (river.MouthType == WaterBodyType.Ocean && other.MouthType == WaterBodyType.Ocean && river.MouthArc - river.Arc[i] < EstuaryLength)
                        {
                            if (Mathf.Max(river.Highest[i], other.Highest[k]) < s.SeaLevel + 0.6f)
                                continue;
                            needed = river.HalfWidth[i] + other.HalfWidth[k] + 2f;
                        }
                        if (away > needed || !IsThere(other, k, s, sampler))
                            continue;
                        // The nearest one; the same for everybody where two are as near.
                        if (away < distance || (away == distance && (other == nearest ? k < at : RiverCourse.Compare(other, nearest) < 0)))
                        {
                            distance = away;
                            nearest = other;
                            at = k;
                        }
                    }
                }
            if (nearest != null)
                return Ends(river, i, nearest, at, false);
        }

        // It meets nobody, but one of them may run through the lake it ends in.
        LakeFeature own = river.TerminalLake;
        if (own == null)
            return RiverEnd.Own;
        int last = river.Points.Length - 1;
        foreach (RiverCourse other in others)
        {
            LakeFeature lake = other.TerminalLake;
            if (lake != null && (lake.Center - own.Center).magnitude < lake.BoundRadius + own.BoundRadius - own.DamFadeLength && OwnLake(other, s, sampler) != null)
                return Ends(river, last, other, 0, true);
            int nearest = -1;
            float distance = float.MaxValue;
            for (int k = 0; k < other.Points.Length; k++)
            {
                Vector2 p = other.Points[k];
                if (!own.TryGetLocal(p.x, p.y, out _, out float beyond) || beyond > own.RimWidth + other.HalfWidth[k] + BankWidth(s) || !IsThere(other, k, s, sampler))
                    continue;
                float away = Vector2.Distance(p, river.Points[last]);
                if (away < distance)
                {
                    distance = away;
                    nearest = k;
                }
            }
            if (nearest >= 0)
                return Ends(river, last, other, nearest, false);
        }
        return RiverEnd.Own;
    }

    private static RiverEnd Ends(RiverCourse river, int last, RiverCourse into, int at, bool inLake)
    {
        // A stub beside the bigger river. (A lake's outlet may be as short as it is.)
        if (river.SourceLake == null && river.Arc[last] < ShortestTributary)
            return RiverEnd.Gone;
        if (!inLake && into.Highest[at] - river.Highest[last] > DeepestCapture)
            return RiverEnd.Gone;
        return new RiverEnd { Into = into, InLake = inLake, Last = last, At = at };
    }

    private static long PlaceKey(int x, int y) => ((long)x << 32) ^ (uint)y;

    // ------------------------------------------------------------------------------------------------ 2. how high its water may stand

    private static float[] FindLevels(RiverCourse river, WaterSettings s, TerrainHeightSampler sampler)
    {
        if (!s.RiverJunctions)
            return river.Highest;
        var others = new List<RiverCourse>();
        GatherCourses(river.Min, river.Max, JoinLength, s, sampler, others);
        float[] levels = null;
        foreach (RiverCourse other in others)
        {
            if (other == river || RiverCourse.Compare(other, river) < 0)
                continue;
            RiverEnd end = EndOf(other, s, sampler);
            if (end.Into != river || end.InLake)
                continue;
            // Its water comes in here: from the point before, because its bend starts beside the river.
            float arrives = LevelsOf(other, s, sampler)[end.Last];
            int at = Mathf.Max(0, end.At - 1);
            while (at < river.Held.Length - 1 && river.Held[at])
                at++;   // (not in the lake it flows out of)
            if (arrives >= river.Highest[at])
                continue;
            levels = levels ?? (float[])river.Highest.Clone();
            for (int i = at; i < levels.Length && levels[i] > arrives; i++)
                levels[i] = Mathf.Max(arrives, river.MouthLevel);
        }
        return levels ?? river.Highest;
    }

    // ------------------------------------------------------------------------------------------------ 3. what it looks like

    private static RiverPath Shape(RiverCourse river, WaterSettings s, TerrainHeightSampler sampler)
    {
        RiverEnd end = EndOf(river, s, sampler);
        if (end == RiverEnd.Gone)
            return null;
        RiverPath other = end.Into != null ? PathOf(end.Into, s, sampler) : null, into = end.InLake ? null : other;
        if (end.Into != null && other == null)
            return null;

        float[] levels = LevelsOf(river, s, sampler);
        int kept = end.Into != null ? end.Last + 1 : river.Points.Length;
        var line = new RiverLine(kept + 32);
        for (int i = 0; i < kept; i++)
            line.Add(river.Points[i], river.HalfWidth[i], river.Depth[i], river.HighGround[i], river.SideSlope[i], levels[i], river.Held[i]);
        if (end.InLake)
            LeadInto(end.Into.TerminalLake, line, s, sampler);
        else if (into != null)
            LeadInto(into, line, s, sampler);

        // Downhill all the way; the levels of the lake it leaves and of the water it flows into are given.
        for (int i = 1; i < line.Count; i++)
            if (line.Level[i] > line.Level[i - 1])
                line.Level[i] = line.Level[i - 1];
        Grade(line);
        RiverFall[] falls = s.WaterfallsEnabled ? Waterfalls.Shape(line, s) : new RiverFall[0];
        RoundBends(line);

        RiverPath path = Finish(line, falls, river, s);
        path.JoinsRiver = into;
        path.EndsIn = other;
        path.MouthType = into != null ? WaterBodyType.River : end.InLake ? WaterBodyType.Lake : river.MouthType;
        if (end.Into == null && river.TerminalLake != null)
        {
            LakeFeature lake = path.TerminalLake = river.TerminalLake;
            Vector2 reach = new Vector2(lake.BoundRadius, lake.BoundRadius);
            path.BoundsMin = Vector2.Min(path.BoundsMin, lake.Center - reach);
            path.BoundsMax = Vector2.Max(path.BoundsMax, lake.Center + reach);
        }
        return path;
    }

    /// <summary>Leads a river from its last point to well inside a lake.</summary>
    private static void LeadInto(LakeFeature lake, RiverLine line, WaterSettings s, TerrainHeightSampler sampler)
    {
        int last = line.Count - 1;
        Vector2 from = line.Points[last], toCenter = lake.Center - from;
        float distance = toCenter.magnitude, half = line.HalfWidth[last], depth = line.Depth[last];
        float target = distance - 0.5f * lake.ShapeRadius(Mathf.Atan2(-toCenter.y, -toCenter.x));
        if (distance < 1f || target < 1f)
            return;
        int steps = Mathf.CeilToInt(target / (0.6f * TraceStep));
        for (int k = 1; k <= steps; k++)
        {
            Vector2 p = from + toCenter * (target / distance * k / steps);
            float ground = sampler.SampleBaseHeight(p.x, p.y);
            bool inside = lake.TryGetLocal(p.x, p.y, out float rho, out _) && rho < 1f;
            line.Add(p, half, depth, ground, 0f, inside ? lake.Level : Mathf.Max(lake.Level, Mathf.Min(line.Level[line.Count - 1], ground - s.RiverBankFreeboard)), inside);
        }
    }

    /// <summary>
    /// Leads a river from its last point into another one: in a bend that ends in the middle of that river, along with its water. In the
    /// other river's channel both have the same level, and in its valley this one is low enough for the valley's side.
    /// </summary>
    private static void LeadInto(RiverPath into, RiverLine line, WaterSettings s, TerrainHeightSampler sampler)
    {
        int last = line.Count - 1;
        Vector2 from = line.Points[last], before = line.Points[Mathf.Max(0, last - 2)];
        float half = line.HalfWidth[last], depth = line.Depth[last];
        Nearest(into, from, out int piece, out float t, out float distance);

        // A little downstream of the nearest place, but not beyond the other river's own end.
        float ahead = Mathf.Clamp(0.8f * distance, 6f, 45f);
        while (piece < into.Points.Length - 2 && ahead > (1f - t) * Vector2.Distance(into.Points[piece], into.Points[piece + 1]))
        {
            ahead -= (1f - t) * Vector2.Distance(into.Points[piece], into.Points[piece + 1]);
            piece++;
            t = 0f;
        }
        Vector2 a = into.Points[piece], b = into.Points[piece + 1], stream = b - a;
        t = Mathf.Clamp01(t + ahead / Mathf.Max(0.01f, stream.magnitude));
        Vector2 target = Vector2.Lerp(a, b, t);
        stream = stream.sqrMagnitude > 1e-6f ? stream.normalized : (target - from).normalized;

        float length = Vector2.Distance(from, target), handle = 0.42f * length;
        Vector2 heading = from - before;
        heading = heading.sqrMagnitude > 1e-6f ? heading.normalized : (target - from).normalized;
        if (Vector2.Dot(heading, target - from) < 0f)
            heading = (target - from).normalized;
        Vector2 one = from + heading * handle, two = target - stream * handle;
        int steps = Mathf.Max(2, Mathf.CeilToInt(1.15f * length / (0.6f * TraceStep)));
        // (It ends in the middle of the other river, and must not reach across it.)
        float endHalf = Mathf.Min(half, 0.8f * Mathf.Lerp(into.HalfWidth[piece], into.HalfWidth[piece + 1], t));
        for (int k = 1; k <= steps; k++)
        {
            float u = k / (float)steps, v = 1f - u;
            Vector2 p = from * (v * v * v) + one * (3f * v * v * u) + two * (3f * v * u * u) + target * (u * u * u);
            Vector2 along = (one - from) * (v * v) + (two - one) * (2f * v * u) + (target - two) * (u * u);
            float ground = sampler.SampleBaseHeight(p.x, p.y), wide = Mathf.Lerp(half, endHalf, u);
            float level = Mathf.Min(line.Level[line.Count - 1], BetweenBanks(p, along, ground, wide, s, sampler, out float high, out float sideSlope));
            line.Add(p, wide, depth, high, sideSlope, level, false);
        }

        // In the other river's channel and valley.
        for (int i = line.Count - 1; i > 0; i--)
        {
            Nearest(into, line.Points[i], out int k, out float along, out float away);
            float level = Mathf.Lerp(into.Surface[k], into.Surface[k + 1], along);
            float beyond = away - Mathf.Lerp(into.HalfWidth[k], into.HalfWidth[k + 1], along);
            if (beyond > MostValleyRoom + BankWidth(s))
                break;
            if (beyond < 2f)
            {
                line.Level[i] = level;
                line.Held[i] = true;
            }
            else if (!line.Held[i])
            {
                line.Level[i] = Mathf.Min(line.Level[i], level + ValleyRise(beyond - line.HalfWidth[i] - 1f, s));
                // (The land on the way there may lie lower than that river.)
                if (i > last)
                    line.Level[i] = Mathf.Max(line.Level[i], level);
            }
        }
    }

    /// <summary>The place on a river next to a position: between which points it is, how far along between them (0-1), and how far away.</summary>
    private static void Nearest(RiverPath river, Vector2 position, out int piece, out float along, out float distance)
    {
        piece = 0;
        along = 0f;
        float best = float.MaxValue;
        for (int k = 0; k + 1 < river.Points.Length; k++)
        {
            Vector2 a = river.Points[k], ab = river.Points[k + 1] - a;
            float lengthSq = ab.sqrMagnitude, t = lengthSq > 1e-8f ? Mathf.Clamp01(Vector2.Dot(position - a, ab) / lengthSq) : 0f;
            float d = (position - a - ab * t).sqrMagnitude;
            if (d < best)
            {
                best = d;
                piece = k;
                along = t;
            }
        }
        distance = Mathf.Sqrt(best);
    }
}
