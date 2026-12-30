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
    // Below the place where it goes on from its upper course a river gets wider by at most this much per unit (half of it).
    private const float Growing = 0.2f;
    // A river that would make the bigger one cut in deeper than this is left out.
    private const float DeepestCapture = 8f;
    // So much deeper at most the bigger river cuts in to be level along the mouth of the other one.
    private const float DeepestMouth = 4f;

    // A river reaches the middle of the other one a little downstream of the nearest place.
    private static float JoinsAhead(float distance) => Mathf.Clamp(0.8f * distance, 6f, 45f);

    private static RiverBanks BanksOf(RiverCourse river, WaterSettings s, TerrainHeightSampler sampler) =>
        (Volatile.Read(ref river.Banks) ?? Keep(ref river.Banks, NewBanks(river, s, sampler))).Value;

    private static RiverEnd EndOf(RiverCourse river, WaterSettings s, TerrainHeightSampler sampler) =>
        (Volatile.Read(ref river.End) ?? Keep(ref river.End, NewEnd(river, s, sampler))).Value;

    private static RiverWater WaterOf(RiverCourse river, WaterSettings s, TerrainHeightSampler sampler) =>
        (Volatile.Read(ref river.Water) ?? Keep(ref river.Water, NewWater(river, s, sampler))).Value;

    /// <summary>The river that is the upper course of this one (see <see cref="RiverPath.GoesOn"/>); null = it has a spring or a lake of its own.</summary>
    internal static RiverPath UpperCourseOf(RiverPath river, WaterSettings s, TerrainHeightSampler sampler) => river.Upper != null ? PathOf(river.Upper, s, sampler) : null;

    /// <summary>The finished river; null when nothing of it is left.</summary>
    private static RiverPath PathOf(RiverCourse river, WaterSettings s, TerrainHeightSampler sampler) =>
        (Volatile.Read(ref river.Path) ?? Keep(ref river.Path, NewPath(river, s, sampler))).Value;

    // Many chunk threads can ask at once: it is worked out by one of them, and everyone gets the identical result. (Methods of their
    // own, so that their lambdas are only allocated the first time.) If that ever fails, the river is left out: it must not run through others.
    private static Lazy<RiverBanks> NewBanks(RiverCourse river, WaterSettings s, TerrainHeightSampler sampler) =>
        new Lazy<RiverBanks>(() => FindBanks(river, s, sampler), LazyThreadSafetyMode.ExecutionAndPublication);

    private static Lazy<RiverEnd> NewEnd(RiverCourse river, WaterSettings s, TerrainHeightSampler sampler) =>
        new Lazy<RiverEnd>(() => Safely(() => FindEnd(river, s, sampler), RiverEnd.Gone), LazyThreadSafetyMode.ExecutionAndPublication);

    private static Lazy<RiverWater> NewWater(RiverCourse river, WaterSettings s, TerrainHeightSampler sampler) =>
        new Lazy<RiverWater>(() => Safely(() => FindWater(river, s, sampler), new RiverWater(river, BanksOf(river, s, sampler))), LazyThreadSafetyMode.ExecutionAndPublication);

    private static Lazy<RiverPath> NewPath(RiverCourse river, WaterSettings s, TerrainHeightSampler sampler) =>
        new Lazy<RiverPath>(() => Safely(() => Shape(river, s, sampler), null), LazyThreadSafetyMode.ExecutionAndPublication);

    private static Lazy<T> Keep<T>(ref Lazy<T> place, Lazy<T> mine) => Interlocked.CompareExchange(ref place, mine, null) ?? mine;

    private static T Safely<T>(Func<T> make, T otherwise)
    {
        try
        {
            TerrainWorkerPool.GiveUpIfStopped();
            return make();
        }
        catch (OperationCanceledException)
        {
            throw;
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

    // Does a river run across this outlet of a lake from here on, outside the lake?
    private static bool Cross(RiverCourse river, int from, RiverCourse outlet)
    {
        for (int k = 0; k + 1 < outlet.Points.Length; k++)
        {
            Vector2 a = outlet.Points[k], b = outlet.Points[k + 1];
            if (outlet.SourceLake.DistanceFrom(b) < 0f)
                continue;
            for (int i = from; i + 1 < river.Points.Length; i++)
            {
                Vector2 c = river.Points[i], d = river.Points[i + 1];
                if (Side(a, b, c) != Side(a, b, d) && Side(c, d, a) != Side(c, d, b))
                    return true;
            }
        }
        return false;

        bool Side(Vector2 one, Vector2 two, Vector2 p) => (two.x - one.x) * (p.y - one.y) - (two.y - one.y) * (p.x - one.x) > 0f;
    }

    private static RiverEnd FindEnd(RiverCourse river, WaterSettings s, TerrainHeightSampler sampler)
    {
        // The rivers around it that go on where they meet it, and their points by place.
        float widest = Mathf.Max(NarrowestHalf(s), 0.5f * Mathf.Max(s.RiverMouthWidth, s.RiverSourceWidth) * (1f + s.RiverWidthVariation) * (1f + EstuaryWidening));
        // (Each can still take in others and be wider than it was traced, see FindWater.)
        float room = BankWidth(s) + RoomBetween, reach = 2f * widest + room + MostValleyRoom, grown = WidestHalf(s);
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
        LakeFeature source = river.SourceLake;
        for (int i = 0; i < river.Points.Length; i++)
        {
            Vector2 p = river.Points[i];
            if (source != null && source.TryGetLocal(p.x, p.y, out float rho, out _) && rho < 1.25f)
                continue;   // still leaving its own lake
            // On the last stretch into a lake: the river that flows out of it is not in the way, their waters meet in the lake.
            bool atLake = river.MouthLake != null && river.MouthLake.TryGetLocal(p.x, p.y, out _, out float toLake) && toLake < InletReach(s) + 1f;

            foreach (RiverCourse other in others)
            {
                LakeFeature lake = other.TerminalLake;
                if (lake != null && lake.DistanceFrom(p) < lake.RimWidth + Mathf.Max(grown, river.HalfWidth[i]) + 2f
                    && OwnLake(other, s, sampler) != null)
                    return Ends(river, i, other, 0, true, s, sampler);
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
                        // (Nor is its first stretch beside the lake: a river that joined it there would run along the lake's shore, lower than the lake.)
                        if (river.MouthLake != null && other.SourceLake == river.MouthLake
                            && (atLake || (river.MouthLake.DistanceFrom(other.Points[k]) < InletReach(s) && !Cross(river, i, other))))
                            continue;
                        float away = Vector2.Distance(p, other.Points[k]);
                        float both = Mathf.Max(grown, river.HalfWidth[i]) + Mathf.Max(grown, other.HalfWidth[k]);
                        if (away > both + room + MostValleyRoom)
                            continue;
                        float mine = BanksOf(river, s, sampler).Highest[i], its = BanksOf(other, s, sampler).Highest[k];
                        float needed = both + room + Mathf.Min(MostValleyRoom, Mathf.Abs(mine - its) / s.RiverValleySlopeTan);
                        // Close to the sea each has a mouth of its own, instead of turning along the beach to the other one. Two mouths can even
                        // be one bay: at sea level they have the same water anyway.
                        if (river.MouthType == WaterBodyType.Ocean && other.MouthType == WaterBodyType.Ocean && river.MouthArc - river.Arc[i] < EstuaryLength)
                        {
                            if (Mathf.Max(mine, its) < s.SeaLevel + 0.6f)
                                continue;
                            needed = both + 2f;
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
                return source != null && LeadsTo(nearest, source, s, sampler) ? RiverEnd.Gone : Ends(river, i, nearest, at, false, s, sampler);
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
                return Ends(river, last, other, 0, true, s, sampler);
            int nearest = -1;
            float distance = float.MaxValue;
            for (int k = 0; k < other.Points.Length; k++)
            {
                Vector2 p = other.Points[k];
                if (!own.TryGetLocal(p.x, p.y, out _, out float beyond) || beyond > own.RimWidth + Mathf.Max(grown, other.HalfWidth[k]) + BankWidth(s) || !IsThere(other, k, s, sampler))
                    continue;
                float away = Vector2.Distance(p, river.Points[last]);
                if (away < distance)
                {
                    distance = away;
                    nearest = k;
                }
            }
            if (nearest >= 0)
                return Ends(river, last, other, nearest, false, s, sampler);
        }
        return RiverEnd.Own;
    }

    /// <summary>Does this river's water come to that lake in the end? (What flows out of a lake must not flow back into it.)</summary>
    private static bool LeadsTo(RiverCourse river, LakeFeature lake, WaterSettings s, TerrainHeightSampler sampler)
    {
        while (true)
        {
            RiverEnd end = EndOf(river, s, sampler);
            if (end == RiverEnd.Gone)
                return false;
            if (end.Into == null)
                return river.MouthLake == lake;
            if (end.InLake)
                return end.Into.TerminalLake == lake;
            river = end.Into;   // (that is one further up in the order: it does not go round)
        }
    }

    private static RiverEnd Ends(RiverCourse river, int last, RiverCourse into, int at, bool inLake, WaterSettings s, TerrainHeightSampler sampler)
    {
        // A stub beside the bigger river. (A lake's outlet may be as short as it is.)
        if (river.SourceLake == null && river.Arc[last] < ShortestTributary)
            return RiverEnd.Gone;
        // The other one touches the lake itself: no thumb beside it.
        if (river.SourceLake != null && river.Arc[last] < ShortestTributary && !inLake
            && river.SourceLake.TryGetLocal(into.Points[at].x, into.Points[at].y, out _, out float beyond) && beyond < river.SourceLake.RimWidth + into.HalfWidth[at])
            return RiverEnd.Gone;
        if (!inLake && BanksOf(into, s, sampler).Highest[at] - BanksOf(river, s, sampler).Highest[last] > DeepestCapture)
            return RiverEnd.Gone;
        return new RiverEnd { Into = into, InLake = inLake, Last = last, At = at };
    }

    /// <summary>
    /// Could the smaller river flow into the bigger one at all? Quick, and true for some that don't. (To find out where one ends, everything
    /// around it has to be traced: without this question that goes on and on across the country.)
    /// </summary>
    private static bool CouldMeet(RiverCourse smaller, RiverCourse bigger, WaterSettings s)
    {
        float room = BankWidth(s) + RoomBetween + MostValleyRoom, grown = WidestHalf(s);
        LakeFeature lake = smaller.TerminalLake;
        for (int k = 0; k < bigger.Points.Length; k++)
        {
            Vector2 p = bigger.Points[k];
            if (lake != null && lake.TryGetLocal(p.x, p.y, out _, out float beyond) && beyond <= lake.RimWidth + Mathf.Max(grown, bigger.HalfWidth[k]) + BankWidth(s))
                return true;
            for (int i = 0; i < smaller.Points.Length; i++)
            {
                float reach = Mathf.Max(grown, smaller.HalfWidth[i]) + Mathf.Max(grown, bigger.HalfWidth[k]) + room;
                if ((smaller.Points[i] - p).sqrMagnitude <= reach * reach * 1.0001f)
                    return true;
            }
        }
        return false;
    }

    private static long PlaceKey(int x, int y) => ((long)x << 32) ^ (uint)y;

    // ------------------------------------------------------------------------------------------------ 2. how high its water may stand

    /// <summary>
    /// What the rivers that flow into it make of a river: from there on it has their water, too, and is as low as they are. (And one that comes out of a lake
    /// has the water of those that flow into the lake.)
    /// </summary>
    private static RiverWater FindWater(RiverCourse river, WaterSettings s, TerrainHeightSampler sampler)
    {
        RiverBanks banks = BanksOf(river, s, sampler);
        var water = new RiverWater(river, banks);
        var others = new List<RiverCourse>();
        LakeFeature source = river.SourceLake;
        GatherCourses(river.Min, river.Max, Mathf.Max(JoinLength, source != null ? source.BoundRadius : 0f), s, sampler, others);
        others.RemoveAll(o => o == river || RiverCourse.Compare(o, river) < 0);
        float through = 0f;
        if (source != null)
            foreach (RiverCourse other in others)
                if (other.MouthLake == source && EndOf(other, s, sampler) == RiverEnd.Own)
                    through += Square(WaterOf(other, s, sampler).HalfWidth[other.Points.Length - 1]);
        others.RemoveAll(o => !CouldMeet(o, river, s) || EndOf(o, s, sampler).Into != river || EndOf(o, s, sampler).InLake);
        if (others.Count == 0 && through <= 0f)
            return water;

        // Where another one comes in at its first few steps, those are no river of their own beside it: it begins with the other's water.
        int n = river.Points.Length, first = n;
        if (source == null)
            foreach (RiverCourse other in others)
            {
                RiverEnd end = EndOf(other, s, sampler);
                if (river.Arc[end.At] >= ShortestTributary)
                    continue;
                int begins = end.At;
                while (begins < n - 4 && river.Arc[begins + 1] <= JoinsAt(other, end, river))
                    begins++;
                if (begins >= first)
                    continue;
                first = begins;
                water.Upper = other;
            }
        water.First = first < n ? first : 0;

        // The squares of the widths add up, over a stretch before the other one is all there; and it is at least as deep as that one.
        water.Highest = (float[])banks.Highest.Clone();
        water.HalfWidth = (float[])river.HalfWidth.Clone();
        water.Depth = (float[])river.Depth.Clone();
        water.HighGround = (float[])banks.HighGround.Clone();
        water.SideSlope = (float[])banks.SideSlope.Clone();
        var more = new float[n];
        float upper = 0f;   // how wide the river is (half of it) that is its upper course
        for (int i = 0; i < n; i++)
            more[i] = through;
        foreach (RiverCourse other in others)
        {
            RiverEnd end = EndOf(other, s, sampler);
            RiverWater its = WaterOf(other, s, sampler);
            float half = its.HalfWidth[end.Last], depth = its.Depth[end.Last], full = JoinsAt(other, end, river), from = full - 2f * half - 1f;
            bool begins = water.First > 0 && full <= river.Arc[water.First] + TraceStep;
            if (begins)
                upper = Mathf.Max(upper, half);
            for (int i = 0; i < n; i++)
            {
                float share = begins ? 1f : river.Held[i] && river.Arc[i] < full ? 0f : WaterGenerator.SmoothStep01((river.Arc[i] - from) / (full - from));
                more[i] += share * half * half;
                water.Depth[i] = Mathf.Max(water.Depth[i], Mathf.Lerp(river.Depth[i], depth, share));
            }
        }
        float widest = river.TerminalLake != null ? Mathf.Min(WidestHalf(s), WidestHalfInto(river.TerminalLake)) : WidestHalf(s);
        float[] bends = RoomInBends(river, s);
        // Where it goes on from another one it has no water of its own yet: it begins as wide as that one is, and gets wider from there little by little.
        // (Else both banks would have a shoulder there.)
        float gone = upper > 0f ? Square(river.HalfWidth[water.First]) : 0f;
        for (int i = 0; i < n; i++)
        {
            float half = river.HalfWidth[i], wide = Mathf.Min(Mathf.Min(widest, bends[i]), Mathf.Sqrt(Mathf.Max(0f, Square(half) - gone) + more[i]));
            wide = upper > 0f ? Mathf.Max(NarrowestHalf(s), Mathf.Min(wide, upper + Growing * Mathf.Max(0f, river.Arc[i] - river.Arc[water.First]))) : Mathf.Max(half, wide);
            water.HalfWidth[i] = wide;
            water.Depth[i] = Mathf.Max(water.Depth[i], Mathf.Min(s.RiverDepth, river.Depth[i] * Mathf.Pow(wide / half, 0.75f)));
        }

        // Wider water has other banks.
        float surface = float.PositiveInfinity;
        for (int i = 0; i < n; i++)
        {
            if (water.HalfWidth[i] > river.HalfWidth[i] + 0.05f && !river.Held[i] && i >= water.First)
            {
                Vector2 along = river.Points[Mathf.Min(i + 1, n - 1)] - river.Points[Mathf.Max(i - 1, 0)], p = river.Points[i];
                float ground = sampler.SampleBaseHeight(p.x, p.y);
                surface = Mathf.Min(surface, BetweenBanks(p, along, ground, water.HalfWidth[i], s, sampler, out water.HighGround[i], out water.SideSlope[i]));
            }
            surface = Mathf.Min(surface, water.Highest[i]);
            water.Highest[i] = Mathf.Max(surface, river.MouthLevel);
        }

        // Where another one comes in, it has one level along the whole mouth - the one it has below it: a fall is above the mouth, and not beside
        // it, where the two would touch at different heights. And it is no higher than the water that comes in.
        var own = (float[])water.Highest.Clone();
        foreach (RiverCourse other in others)
        {
            RiverEnd end = EndOf(other, s, sampler);
            RiverWater its = WaterOf(other, s, sampler);
            float half = its.HalfWidth[end.Last], mouth = half + 0.5f * water.HalfWidth[end.At], below = JoinsAt(other, end, river) + mouth;
            int from = end.At, to = end.At;
            // (Close to the sea two rivers may run right beside each other before they meet: as far up as their channels touch.)
            while (from > 0 && (river.Arc[end.At] - river.Arc[from] < mouth + 4f
                                || Vector2.Distance(river.Points[from], other.Points[end.Last]) < water.HalfWidth[from] + half + BankWidth(s)))
                from--;
            while (from < n - 1 && river.Held[from])
                from++;   // (not in the lake it flows out of)
            while (to < n - 1 && river.Arc[to] < below)
                to++;
            while (to > from && own[from] - own[to] > DeepestMouth)
                to--;
            float arrives = Mathf.Min(its.Highest[end.Last], own[to]);
            for (int i = from; i < n && water.Highest[i] > arrives; i++)
                water.Highest[i] = Mathf.Max(arrives, river.MouthLevel);
        }
        return water;
    }

    private static float Square(float v) => v * v;

    /// <summary>How wide a river may be (half of it) that ends in a lake of a river's own: that has to be seen as a lake.</summary>
    private static float WidestHalfInto(LakeFeature lake) => 0.68f * WidestInOwnLake * lake.MeanRadius;

    /// <summary>How wide a river can be at every point (half of it) without its water overlapping in a bend (see <see cref="SmoothCourse"/>).</summary>
    private static float[] RoomInBends(RiverCourse river, WaterSettings s)
    {
        const float Beside = 14f, Widening = 0.12f, Rounded = 20f;
        int n = river.Points.Length;
        var room = new float[n];
        for (int i = 0, before = 0, after = 0; i < n; i++)
        {
            while (before + 1 < i && river.Arc[i] - river.Arc[before + 1] >= Beside)
                before++;
            while (after < n - 1 && river.Arc[after] - river.Arc[i] < Beside)
                after++;
            // The circle through the point and those a little up and down the river.
            Vector2 a = river.Points[i] - river.Points[before], b = river.Points[after] - river.Points[i], c = a + b;
            float twist = Mathf.Abs(a.x * b.y - a.y * b.x), radius = twist > 1e-3f ? a.magnitude * b.magnitude * c.magnitude / (2f * twist) : float.PositiveInfinity;
            room[i] = Mathf.Max(river.HalfWidth[i], (radius - 0.5f * BankWidth(s) - 2f) / 1.5f);
        }
        // It gets narrower and wider again little by little.
        for (int i = 1; i < n; i++)
            room[i] = Mathf.Min(room[i], room[i - 1] + Widening * (river.Arc[i] - river.Arc[i - 1]));
        for (int i = n - 2; i >= 0; i--)
            room[i] = Mathf.Min(room[i], room[i + 1] + Widening * (river.Arc[i + 1] - river.Arc[i]));
        if (float.IsInfinity(room[0]))
            return room;   // (no bends anywhere)

        // And not all at once at the narrowest place: both banks would have a corner there. (The average over some units up and down the river.)
        var rounded = new float[n];
        for (int i = 0, from = 0; i < n; i++)
        {
            while (river.Arc[i] - river.Arc[from] > Rounded)
                from++;
            float sum = 0f, weights = 0f;
            for (int k = from; k < n && river.Arc[k] - river.Arc[i] < Rounded; k++)
            {
                float weight = (1f - Mathf.Abs(river.Arc[k] - river.Arc[i]) / Rounded) * (river.Arc[Mathf.Min(k + 1, n - 1)] - river.Arc[Mathf.Max(k - 1, 0)]);
                sum += room[k] * weight;
                weights += weight;
            }
            rounded[i] = weights > 1e-4f ? sum / weights : room[i];
        }
        return rounded;
    }

    /// <summary>With all the water of others, a river gets no wider than this (half of it).</summary>
    private static float WidestHalf(WaterSettings s) =>
        Mathf.Max(NarrowestHalf(s), 0.5f * Mathf.Max(s.RiverMouthWidth, s.RiverSourceWidth) * (1f + 0.5f * s.RiverWidthVariation));

    /// <summary>How far down a river another one reaches the middle of it.</summary>
    private static float JoinsAt(RiverCourse other, RiverEnd end, RiverCourse river) => river.Arc[end.At] + JoinsAhead(Vector2.Distance(other.Points[end.Last], river.Points[end.At]));

    // ------------------------------------------------------------------------------------------------ 3. what it looks like

    private static RiverPath Shape(RiverCourse river, WaterSettings s, TerrainHeightSampler sampler)
    {
        RiverEnd end = EndOf(river, s, sampler);
        if (end == RiverEnd.Gone)
            return null;
        RiverPath other = end.Into != null ? PathOf(end.Into, s, sampler) : null, into = end.InLake ? null : other;
        if (end.Into != null && other == null)
            return null;

        RiverWater water = WaterOf(river, s, sampler);
        int kept = end.Into != null ? end.Last + 1 : river.Points.Length;
        var line = new RiverLine(kept + 32);
        for (int i = Mathf.Max(0, Mathf.Min(water.First, kept - 3)); i < kept; i++)
            line.Add(river.Points[i], water.HalfWidth[i], water.Depth[i], water.HighGround[i], water.SideSlope[i], water.Highest[i], river.Held[i]);
        // Never wider than the water it flows into has room for.
        float room = end.InLake ? WidestHalfInto(end.Into.TerminalLake) : into != null ? WidestBelow(into, line.Points[line.Count - 1], 60f) : float.PositiveInfinity;
        for (int i = 0; i < line.Count; i++)
            line.HalfWidth[i] = Mathf.Min(line.HalfWidth[i], Mathf.Max(room, NarrowestHalf(s)));
        if (end.InLake)
            LeadInto(end.Into.TerminalLake, line, s, sampler);
        else if (into != null)
            LeadInto(into, line, into.GoesOn && into.Upper == river, s, sampler);

        // Downhill all the way; the levels of the lake it leaves and of the water it flows into are given.
        for (int i = 1; i < line.Count; i++)
            if (line.Level[i] > line.Level[i - 1])
                line.Level[i] = line.Level[i - 1];
        Grade(line);
        Narrow(line, s);
        RiverFall[] falls = s.WaterfallsEnabled ? Waterfalls.Shape(line, s) : new RiverFall[0];
        RoundBends(line);
        if (water.First == 0 && river.SourceLake != null)
            OpenInto(river.SourceLake, line, true);
        else if (water.First == 0)
            BeginInAPoint(line);
        OpenInto(end.InLake ? end.Into.TerminalLake : end.Into == null ? river.MouthLake : null, line, false);

        RiverPath path = Finish(line, falls, river, s);
        path.JoinsRiver = into;
        path.EndsIn = other;
        path.GoesOn = water.First > 0;
        path.Upper = path.GoesOn ? water.Upper : null;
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

    // Where a river comes out of a lake or flows into one its banks part: over so many times its width up to the shore, by as much as this there, and on
    // in the same curve in the lake, whose shore bends away on both sides ...
    private const float OpeningLength = 1.1f, Opening = 0.6f, OpensInTheLake = 1.3f;
    // ... and its bed rises to so little below the water: the lake is shallow at its shore, too.
    private const float OpeningDepth = 1.4f;

    /// <summary>
    /// The banks of a river part where it comes out of a lake (<paramref name="leaves"/>) or flows into one: they go over into the lake's shore in a
    /// curve. With the same width up to the shore it would be a strip that ends in two corners there.
    /// </summary>
    private static void OpenInto(LakeFeature lake, RiverLine line, bool leaves)
    {
        if (lake == null)
            return;
        int n = line.Count, on = leaves ? 1 : -1, at = leaves ? 0 : n - 1;
        while (at + on >= 0 && at + on < n && lake.DistanceFromWater(line.Points[at + on]) <= 0f)
            at += on;
        if (at + on < 0 || at + on >= n || lake.DistanceFromWater(line.Points[at]) > 0f)
            return;
        float half = line.HalfWidth[at + on], widest = Mathf.Max(half, 0.6f * lake.MeanRadius), reach = 2f * half * OpeningLength;
        // (Only as much as brings it to that width at the lake's shore beside it: reached before, it would run on as wide as that and end in two corners.)
        float opening = Mathf.Min(Opening, (widest / half - 1f) / 1.44f);
        int to = at + on;
        while (to + on >= 0 && to + on < n && lake.DistanceFromWater(line.Points[to]) < reach)
            to += on;

        // Points close enough together for a curve.
        for (int i = Mathf.Max(at, to) - 1; i >= Mathf.Min(at, to); i--)
        {
            Vector2 a = line.Points[i], b = line.Points[i + 1];
            int pieces = Mathf.Min(8, Mathf.CeilToInt(Vector2.Distance(a, b) / 2.5f));
            for (int k = pieces - 1; k >= 1; k--)
                line.Insert(i, k / (float)(k + 1), Vector2.Lerp(a, b, k / (float)pieces));
        }

        // (Along the river: one that turns and runs beside the shore for a while is not kept wide by that.)
        n = line.Count;
        line.Measure();
        float shore = float.NaN;
        for (int i = leaves ? 0 : n - 1; i >= 0 && i < n; i += on)
        {
            float away = lake.DistanceFromWater(line.Points[i]);
            if (away > 0f)
            {
                if (float.IsNaN(shore))
                    shore = line.Arc[i] - on * away;
                away = Mathf.Max(away, Mathf.Abs(line.Arc[i] - shore));
            }
            if (away >= reach)
                break;
            float near = Mathf.Min(OpensInTheLake, 1f - away / reach) * Mathf.Clamp01(1.5f - 2.5f * Mathf.Abs(line.Level[i] - lake.Level));   // (not where it falls)
            line.HalfWidth[i] = Mathf.Max(line.HalfWidth[i], Mathf.Min(widest, line.HalfWidth[i] * (1f + opening * near * near)));
            line.Depth[i] = Mathf.Lerp(line.Depth[i], Mathf.Min(line.Depth[i], OpeningDepth), WaterGenerator.SmoothStep01(near));
        }
        line.Measure();
    }

    // A brook gets as wide as it is at its spring over so many times that width.
    private const float SpringTip = 2f;

    /// <summary>
    /// A spring wells up in one place, from where the brook gets wider. (As wide as the mesh can show without gaps from the start, it would be the end of a
    /// basin: a square in the grass, with a white line of foam around it.)
    /// </summary>
    private static void BeginInAPoint(RiverLine line)
    {
        float length = SpringTip * 2f * line.HalfWidth[0];
        line.Measure();
        int last = 0;
        while (last < line.Count - 1 && line.Arc[last] < length)
            last++;
        for (int i = last - 1; i >= 0; i--)
        {
            Vector2 a = line.Points[i], b = line.Points[i + 1];
            int pieces = Mathf.Min(8, Mathf.CeilToInt(Vector2.Distance(a, b) / (0.125f * length)));
            for (int k = pieces - 1; k >= 1; k--)
                line.Insert(i, k / (float)(k + 1), Vector2.Lerp(a, b, k / (float)pieces));
        }
        line.Measure();
        for (int i = 0; i < line.Count && line.Arc[i] < length; i++)
            line.HalfWidth[i] *= Mathf.Max(0.1f, Mathf.Sqrt(1f - Square(1f - line.Arc[i] / length)));   // (half an ellipse)
        line.Measure();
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
        int steps = Mathf.CeilToInt(target / (0.2f * TraceStep));
        for (int k = 1; k <= steps; k++)
        {
            Vector2 p = from + toCenter * (target / distance * k / steps);
            float ground = sampler.SampleBaseHeight(p.x, p.y);
            bool inside = lake.TryGetLocal(p.x, p.y, out _, out float beyond) && beyond < 0.8f * TraceStep;
            line.Add(p, half, depth, ground, 0f, inside ? lake.Level : Mathf.Max(lake.Level, Mathf.Min(line.Level[line.Count - 1], ground - s.RiverBankFreeboard)), inside);
        }
    }

    /// <summary>
    /// Leads a river from its last point into another one: in a bend that ends in the middle of that river, along with its water. In the
    /// other river's channel both have the same level, and in its valley this one is low enough for the valley's side.
    /// </summary>
    /// <param name="isUpper">It is that river's upper course, which begins with its water: it is led to the first point, however near other places are.</param>
    private static void LeadInto(RiverPath into, RiverLine line, bool isUpper, WaterSettings s, TerrainHeightSampler sampler)
    {
        int last = line.Count - 1;
        Vector2 from = line.Points[last], before = line.Points[Mathf.Max(0, last - 2)];
        float half = line.HalfWidth[last], depth = line.Depth[last];
        Nearest(into, from, out int piece, out float t, out float distance);

        // A little downstream of the nearest place, but not beyond the other river's own end.
        if (isUpper)
        {
            piece = 0;
            t = 0f;
        }
        bool goesOn = isUpper || (into.GoesOn && piece == 0 && t <= 0f);   // (it is that river's upper course)
        float ahead = goesOn ? 6f : JoinsAhead(distance);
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
        // (Where it has come along beside that place, or past it, it turns there in a bend, not in a corner.)
        float back = Vector2.Dot(heading, target - from) / Mathf.Max(1e-6f, length * length);
        if (back < 0f)
            heading -= (target - from) * back;
        heading = heading.sqrMagnitude > 1e-4f ? heading.normalized : (target - from).normalized;
        Vector2 one = from + heading * handle, two = target - stream * handle;
        int steps = Mathf.Max(2, Mathf.CeilToInt(1.15f * length / (0.6f * TraceStep)));
        // (It ends in the middle of the other river, and must not reach across it.)
        float endHalf = Mathf.Min(half, (goesOn ? 1f : 0.8f) * Mathf.Lerp(into.HalfWidth[piece], into.HalfWidth[piece + 1], t));
        // Its bed goes over into that one's: no trench goes on in the other river.
        float endDepth = Mathf.Min(depth, Mathf.Lerp(into.Surface[piece] - into.Bed[piece], into.Surface[piece + 1] - into.Bed[piece + 1], t));
        for (int k = 1; k <= steps; k++)
        {
            float u = k / (float)steps, v = 1f - u;
            Vector2 p = from * (v * v * v) + one * (3f * v * v * u) + two * (3f * v * u * u) + target * (u * u * u);
            Vector2 along = (one - from) * (v * v) + (two - one) * (2f * v * u) + (target - two) * (u * u);
            float ground = sampler.SampleBaseHeight(p.x, p.y), wide = Mathf.Lerp(half, endHalf, u);
            float level = Mathf.Min(line.Level[line.Count - 1], BetweenBanks(p, along, ground, wide, s, sampler, out float high, out float sideSlope));
            line.Add(p, wide, Mathf.Lerp(depth, endDepth, u), high, sideSlope, level, false);
        }

        // (The land on the way there may lie lower than that river: its water is never lower than that one's.)
        float arrives = Mathf.Lerp(into.Surface[piece], into.Surface[piece + 1], t);
        for (int i = last + 1; i < line.Count; i++)
            line.Level[i] = Mathf.Max(line.Level[i], arrives);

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
                if (i > last)
                    line.Level[i] = Mathf.Max(line.Level[i], level);
            }
        }
    }

    /// <summary>How wide a river gets (half of it) within so many units below the place next to a position.</summary>
    private static float WidestBelow(RiverPath river, Vector2 position, float within)
    {
        Nearest(river, position, out int piece, out _, out _);
        float widest = river.HalfWidth[piece];
        for (int k = piece + 1; k < river.Points.Length && within > 0f; k++)
        {
            widest = Mathf.Max(widest, river.HalfWidth[k]);
            within -= Vector2.Distance(river.Points[k - 1], river.Points[k]);
        }
        return widest;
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
