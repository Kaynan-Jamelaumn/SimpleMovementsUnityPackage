using System;
using System.Collections.Generic;
using UnityEngine;

// RiverGenerator: tracing a river downhill from its spring or lake outlet (see RiverGenerator.cs).
public static partial class RiverGenerator
{
    // Water runs straight down a steep slope; only on gentle ground it winds and is drawn towards the coast. Between these two
    // steepnesses (rise per unit) the one turns into the other.
    private const float WindingUpTo = 0.06f, StraightFrom = 0.24f;
    // A river that hasn't come to any water within the longest length isn't cut off there, where it would just stop: it is followed on, up to so
    // many times that length - but no further away from its source, because chunks look for rivers only so far around.
    private const int FollowedTo = 2;
    // The lake a river ends in is at least so big (its mean radius), and the river no wider than this share of it.
    private const float SmallestOwnLake = 18f, WidestInOwnLake = 0.5f;
    // How high the water of an enclosed basin stands above its bottom, at most and at least.
    private const float DeepestBasin = 9f, ShallowestBasin = 1f;

    private static RiverCourse Trace(Vector2 start, Vector2 initialDirection, float surfaceCap, LakeFeature sourceLake,
        float phase, bool isSpring, WaterSettings s, TerrainHeightSampler sampler)
    {
        GenerationStats.Count(GenerationStats.RiversTraced);
        int maxPoints = Mathf.Max(3, Mathf.CeilToInt(s.RiverFollowed / TraceStep) + 1);
        List<Vector2> points = new List<Vector2>(maxPoints + 8);
        List<float> natural = new List<float>(maxPoints + 8);
        List<bool> insideSource = new List<bool>(maxPoints + 8);
        Queue<Vector2> spillPath = new Queue<Vector2>();

        Vector2 position = start;
        Vector2 direction = initialDirection.sqrMagnitude > 1e-6f ? initialDirection.normalized : Vector2.zero;
        bool leavingSource = sourceLake != null, nearSource = leavingSource;
        float lowest = float.PositiveInfinity;
        int lowestIndex = 0;
        int spills = 0;
        bool followingSpill = false;
        WaterBodyType mouth = WaterBodyType.None;
        LakeFeature receivingLake = null;
        int left = 0;   // where an outlet has left its lake
        bool turnedBack = false;

        // (No further from its source than a river can reach: see GatherCourses.)
        float farthest = Mathf.Max(0.5f * s.RiverFollowed, s.RiverFollowed - 0.5f * s.LakeMaxRadius - InletReach(s));
        while (points.Count < FollowedTo * maxPoints && (position - start).sqrMagnitude < farthest * farthest)
        {
            float height = RoughHeight(position.x, position.y, sampler);
            int index = points.Count;
            points.Add(position);
            natural.Add(height);

            if (leavingSource)
            {
                // An outlet heads straight out through its lake's lowest rim point before following the
                // terrain - otherwise the lake's own basin could pull it right back in.
                bool stillInside = sourceLake.TryGetLocal(position.x, position.y, out float rho, out _) && rho < 1.25f;
                insideSource.Add(stillInside);
                if (stillInside)
                {
                    position += direction * TraceStep;
                    continue;
                }

                leavingSource = false;
                left = index;
            }
            else
            {
                insideSource.Add(false);
            }

            float lowestBefore = lowest;
            int lowestIndexBefore = lowestIndex;
            if (followingSpill)
            {
                // Just arrived past the saddle: measure progress from here, not from the pit bottom
                // (the ground past a saddle only has to be lower than the saddle, not than the pit).
                if (spillPath.Count == 0)
                {
                    followingSpill = false;
                    lowest = height;
                    lowestIndex = index;
                }
            }
            else if (height < lowest - 0.05f)
            {
                lowest = height;
                lowestIndex = index;
            }

            if (index > 0)
            {
                // Water only flows into water that lies lower than all the ground it came over. Where the sea or a lake lies
                // higher, the river has come through a basin of its own and stays there.
                if (s.OceansEnabled && OceanGenerator.LandSide(s, position.x, position.y) < 0f)
                {
                    if (FlowsInto(s.SeaLevel, Mathf.Min(lowestBefore, surfaceCap)))
                        mouth = WaterBodyType.Ocean;
                    else
                        lowestIndex = lowestIndexBefore;
                    break;
                }

                // Not only inside the outline: a river that comes as close as the lake's shore flows into it as an inlet
                // rather than grazing (and cutting through) its rim.
                LakeFeature lake = LakeGenerator.FindLakeNear(position, sourceLake, InletReach(s), s, sampler);
                if (lake != null)
                {
                    // (And never into a lake that lies higher than the one it comes from.)
                    if (lake.Level <= surfaceCap && FlowsInto(lake.Level, lowestBefore))
                    {
                        mouth = WaterBodyType.Lake;
                        receivingLake = lake;
                    }
                    else
                        lowestIndex = lowestIndexBefore;
                    break;
                }

                // A river that comes back to the lake it flows out of is no outlet.
                if (sourceLake != null)
                {
                    bool near = sourceLake.TryGetLocal(position.x, position.y, out _, out float beyond) && beyond < InletReach(s);
                    if (near && (!nearSource || index > 40))
                        return null;
                    nearSource &= near;
                }
            }

            if (spillPath.Count > 0)
            {
                // Following a spill path out of a pit: the water surface stays at the pit's level along it,
                // so crossing the rim becomes a gorge cut through its lowest saddle.
                Vector2 next = spillPath.Dequeue();
                direction = (next - position).sqrMagnitude > 1e-6f ? (next - position).normalized : direction;
                position = next;
                continue;
            }

            // The land beside a lake often slopes back to it, but an outlet doesn't turn round: it takes the way on which the water spills.
            bool turnsBack = sourceLake != null && index > left && sourceLake.TryGetLocal(position.x, position.y, out float back, out _) && back < 1.2f;
            if (turnsBack)
            {
                if (turnedBack)
                    return null;
                turnedBack = true;
                lowestIndex = left;
                lowest = natural[left];
            }

            if (turnsBack || index - lowestIndex > PitSteps)
            {
                // No lower ground for a while: trapped in a pit. Back up to its lowest point and overflow
                // it the way water would - through the lowest saddle of its rim. A basin too deep to fill
                // (or out of spills) ends the river in a terminal lake instead.
                TruncateAfter(points, natural, insideSource, lowestIndex);
                position = points[lowestIndex];

                if (spills >= MaxPitSpills || !TryFindSpillPath(position, lowest, surfaceCap, sourceLake, s, sampler, spillPath))
                {
                    if (turnsBack)
                        return null;
                    break;
                }

                spills++;
                followingSpill = true;
                // Trimmed back to the pit bottom, so the first spill waypoint comes next.
                Vector2 first = spillPath.Dequeue();
                direction = (first - position).sqrMagnitude > 1e-6f ? (first - position).normalized : direction;
                position = first;
                lowestIndex = points.Count - 1;
                continue;
            }

            // Downhill direction from a fairly wide finite difference, so small noise bumps don't steer it.
            float heightX = RoughHeight(position.x + GradientEpsilon, position.y, sampler) - RoughHeight(position.x - GradientEpsilon, position.y, sampler);
            float heightY = RoughHeight(position.x, position.y + GradientEpsilon, sampler) - RoughHeight(position.x, position.y - GradientEpsilon, sampler);
            Vector2 downhill = new Vector2(-heightX, -heightY);
            float steepness = downhill.magnitude / (2f * GradientEpsilon);
            if (downhill.sqrMagnitude > 1e-10f)
                downhill.Normalize();
            else
                downhill = direction.sqrMagnitude > 0f ? direction : new Vector2(1f, 0f);
            // Along a hillside a river would have to stand on a dam: the steeper the ground, the straighter it goes down.
            float freedom = 1f - 0.85f * WaterGenerator.SmoothStep01((steepness - WindingUpTo) / (StraightFrom - WindingUpTo));

            if (s.OceansEnabled)
            {
                // Continental drainage: a gentle pull toward the nearest coast (the continent field's
                // downhill direction, sampled wide so it reflects the landmass rather than local detail).
                // Local terrain still dominates - this only tilts a step by up to ~27 degrees - but on
                // flat or undulating ground it keeps rivers heading for the sea instead of wandering.
                float sideX = OceanGenerator.LandSide(s, position.x + CoastBiasEpsilon, position.y) - OceanGenerator.LandSide(s, position.x - CoastBiasEpsilon, position.y);
                float sideY = OceanGenerator.LandSide(s, position.x, position.y + CoastBiasEpsilon) - OceanGenerator.LandSide(s, position.x, position.y - CoastBiasEpsilon);
                Vector2 seaward = new Vector2(-sideX, -sideY);
                if (seaward.sqrMagnitude > 1e-12f)
                    downhill = (downhill + seaward.normalized * (CoastBias * freedom)).normalized;
            }

            if (direction.sqrMagnitude == 0f)
                direction = downhill;

            // Meander: rotate the downhill direction by a smooth, arc-length-driven wobble (two octaves so
            // bends aren't all the same size). Capped below 90 degrees, so every step still goes downhill.
            float arc = index * TraceStep;
            float wiggle = freedom * s.RiverMeander * (
                (Mathf.PerlinNoise(arc / s.RiverMeanderWavelength + phase, 0.37f) * 2f - 1f)
                + 0.5f * (Mathf.PerlinNoise(arc / (s.RiverMeanderWavelength * 0.37f) + phase * 1.7f, 5.1f) * 2f - 1f));
            Vector2 desired = Rotate(downhill, wiggle);

            Vector2 blended = desired * (1f - Inertia) + direction * Inertia;
            direction = blended.sqrMagnitude > 1e-8f ? blended.normalized : desired;
            position += direction * TraceStep;
        }

        if (mouth == WaterBodyType.None)
        {
            // Trapped in an enclosed basin, or out of length: end at the lowest point reached, where a
            // terminal lake will form.
            TruncateAfter(points, natural, insideSource, Mathf.Max(1, lowestIndex));
        }

        CutOffLoops(points, natural, insideSource, s, sampler);

        if (points.Count < 3)
            return null;

        float length = (points.Count - 1) * TraceStep;
        if (isSpring && length < s.RiverMinLength)
            return null;

        // Run the channel a little way into whatever the river flows into, so the two waters connect.
        LakeFeature terminal = null;
        if (mouth == WaterBodyType.Ocean)
        {
            // Straight out to sea, however it came along the beach.
            Vector2 last = points[points.Count - 1];
            float outX = OceanGenerator.LandSide(s, last.x + TraceStep, last.y) - OceanGenerator.LandSide(s, last.x - TraceStep, last.y);
            float outY = OceanGenerator.LandSide(s, last.x, last.y + TraceStep) - OceanGenerator.LandSide(s, last.x, last.y - TraceStep);
            Vector2 heading = (last - points[points.Count - 2]).normalized - new Vector2(outX, outY).normalized;
            heading = heading.sqrMagnitude > 1e-6f ? heading.normalized : (last - points[points.Count - 2]).normalized;
            // (Not into an island on the other side: the channel ends as round as it is wide.)
            float round = 0.5f * s.RiverMouthWidth * (1f + EstuaryWidening) + 5f;
            for (int k = 1; k <= 3; k++)
            {
                Vector2 p = last + heading * (TraceStep * k), ahead = p + heading * round, aside = new Vector2(-heading.y, heading.x) * (0.7f * round);
                if (k > 1 && (IsDry(ahead) || IsDry(p + heading * (0.7f * round) + aside) || IsDry(p + heading * (0.7f * round) - aside)))
                    break;
                AddPoint(points, natural, insideSource, p, sampler);
            }

            bool IsDry(Vector2 place) => sampler.SampleBaseHeight(place.x, place.y) > s.SeaLevel - 0.5f;
        }
        else if (mouth == WaterBodyType.Lake)
        {
            LeadInto(receivingLake);
        }
        else
        {
            // It ends in the lowest place it has found, in a lake of its own: the water that gathers in the basin there, as high as the land
            // closes around it. Where there is no basin, a lake is made room for - there, or a little further up.
            int end = points.Count - 1;
            float before = surfaceCap;
            var lowestTo = new float[end + 1];   // the lowest ground it came over before each point
            for (int k = 0; k <= end; k++)
            {
                lowestTo[k] = before;
                before = Mathf.Min(before, natural[k]);
            }
            int entry = end;
            terminal = LakeGenerator.FillBasin(points[end], natural[end] + DeepestBasin, natural[end] + ShallowestBasin, MaxTerminalLakeRadius * 1.3f, SmallestOwnLake, s, sampler, lake =>
            {
                for (entry = 0; entry < end; entry++)
                    if (lake.TryGetLocal(points[entry].x, points[entry].y, out float rho, out _) && rho < 1f)
                        break;
                return entry >= 3 && lake.Level <= surfaceCap && FlowsInto(lake.Level, lowestTo[entry]);
            });
            if (terminal != null)
            {
                end = entry;
            }
            else
            {
                float wanted = Mathf.Clamp(Mathf.Max(18f + length * 0.012f, 1.7f * s.RiverMouthWidth), SmallestOwnLake, MaxTerminalLakeRadius);
                int last = end, earliest = Mathf.Max(2, Mathf.CeilToInt(0.6f * last)), further = Mathf.Max(3, Mathf.CeilToInt((last - earliest) / 10f));
                for (int at = last; at >= earliest; at -= further)
                {
                    LakeFeature lake = LakeGenerator.CreateTerminalLake(points[at], wanted, s, sampler);
                    if (lake == null || lake.MeanRadius < 0.7f * SmallestOwnLake || lake.Level > surfaceCap || !FlowsInto(lake.Level, Mathf.Min(lowestTo[at], natural[at]))
                        || LakeGenerator.HighestBank(lake, sampler) > LakeGenerator.WorstDam)
                        continue;
                    if (terminal == null || lake.MeanRadius > 1.3f * terminal.MeanRadius)
                    {
                        terminal = lake;
                        end = at;
                    }
                    if (terminal.MeanRadius > 0.8f * wanted)
                        break;
                }
            }
            if (terminal == null || (isSpring && end * TraceStep < s.RiverMinLength))
                return null;
            TruncateAfter(points, natural, insideSource, end);
            length = end * TraceStep;
            mouth = WaterBodyType.Lake;
            receivingLake = terminal;
            LeadInto(terminal);
        }

        // As wide as suits the lakes at its ends: no broad river ends in a pool, and no brook drains a big lake.
        float sourceWidth = s.RiverSourceWidth, mouthWidth = s.RiverMouthWidth;
        if (sourceLake != null)
            sourceWidth = Mathf.Max(sourceWidth, Mathf.Min(0.6f * mouthWidth, 0.12f * sourceLake.Radius));
        if (terminal != null)
            mouthWidth = Mathf.Min(mouthWidth, WidestInOwnLake * terminal.MeanRadius);
        RiverCourse river = BuildCourse(points, insideSource, length, surfaceCap, mouth, receivingLake, phase, Mathf.Min(sourceWidth, Mathf.Max(mouthWidth, s.RiverSourceWidth)), mouthWidth, s, sampler, sourceLake);
        river.SourceLake = sourceLake;
        river.TerminalLake = terminal;
        return river;

        // On from the last point to well inside a lake.
        void LeadInto(LakeFeature lake)
        {
            Vector2 last = points[points.Count - 1], toCenter = lake.Center - last;
            float distance = toCenter.magnitude;
            if (distance < 1f)
                return;
            float target = distance - 0.5f * lake.ShapeRadius(Mathf.Atan2(-toCenter.y, -toCenter.x));
            int steps = Mathf.CeilToInt(target / TraceStep);
            for (int k = 1; k <= steps; k++)
                AddPoint(points, natural, insideSource, last + toCenter * (target / distance * k / steps), sampler);
        }
    }

    /// <summary>Can a river flow into water at this level that came over ground this low?</summary>
    private static bool FlowsInto(float level, float lowestGround) => lowestGround >= level - 0.25f;

    /// <summary>A river that comes this close to a lake's outline flows into it: nearer than its bank could be to the lake's rim.</summary>
    private static float InletReach(WaterSettings s) => LakeGenerator.RimWidth(s) + WidestHalf(s);

    /// <summary>
    /// Where the course bends back so tightly that it passes right beside (or over) an earlier stretch of
    /// itself, the river takes the shortcut, as real rivers cut through a meander neck: the loop in between is
    /// dropped. Otherwise the two stretches' channels would overlap at different water levels, leaving the
    /// upper stretch's water standing against ground the lower stretch had carved away.
    /// </summary>
    private static void CutOffLoops(List<Vector2> points, List<float> natural, List<bool> insideSource, WaterSettings s, TerrainHeightSampler sampler)
    {
        float bank = BankWidth(s);
        int i = 4;
        while (i < points.Count)
        {
            int n = points.Count;
            float halfI = TypicalHalfWidth(i, n, s);
            int cut = -1;
            for (int j = 0; j <= i - 4; j++)
            {
                if (insideSource[j] || insideSource[i])
                    continue;
                float reach = halfI + TypicalHalfWidth(j, n, s) + bank + 2f;
                if ((points[i] - points[j]).sqrMagnitude < reach * reach)
                {
                    cut = j;
                    break;
                }
            }

            if (cut < 0)
            {
                i++;
                continue;
            }

            int remove = i - cut - 1;
            points.RemoveRange(cut + 1, remove);
            natural.RemoveRange(cut + 1, remove);
            insideSource.RemoveRange(cut + 1, remove);

            // The shortcut can be a few steps long: fill it with points at the usual spacing, so the water level
            // steps down along it like anywhere else instead of sloping across one long segment.
            Vector2 from = points[cut], to = points[cut + 1];
            int extra = Mathf.CeilToInt(Vector2.Distance(from, to) / TraceStep) - 1;
            for (int k = 1; k <= extra; k++)
            {
                Vector2 point = Vector2.Lerp(from, to, k / (float)(extra + 1));
                points.Insert(cut + k, point);
                natural.Insert(cut + k, sampler.SampleBaseHeight(point.x, point.y));
                insideSource.Insert(cut + k, false);
            }
            i = cut + 2 + Mathf.Max(0, extra);
        }
    }

    /// <summary>A river's widest likely half-width at a point, from the same taper <see cref="BuildCourse"/> uses.</summary>
    private static float TypicalHalfWidth(int index, int count, WaterSettings s) =>
        Mathf.Max(NarrowestHalf(s), 0.5f * WidthAfter(index * TraceStep, (count - 1) * TraceStep, s.RiverSourceWidth, s.RiverMouthWidth, s) * (1f + s.RiverWidthVariation));

    private static Vector2 Rotate(Vector2 v, float angle)
    {
        float cos = Mathf.Cos(angle);
        float sin = Mathf.Sin(angle);
        return new Vector2(v.x * cos - v.y * sin, v.x * sin + v.y * cos);
    }
}
