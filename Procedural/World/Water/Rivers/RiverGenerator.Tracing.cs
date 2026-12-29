using System;
using System.Collections.Generic;
using UnityEngine;

// RiverGenerator: tracing a river downhill from its spring or lake outlet (see RiverGenerator.cs).
public static partial class RiverGenerator
{
    // Water runs straight down a steep slope; only on gentle ground it winds and is drawn towards the coast. Between these two
    // steepnesses (rise per unit) the one turns into the other.
    private const float WindingUpTo = 0.06f, StraightFrom = 0.24f;

    private static RiverCourse Trace(Vector2 start, Vector2 initialDirection, float surfaceCap, LakeFeature sourceLake,
        float phase, bool isSpring, WaterSettings s, TerrainHeightSampler sampler)
    {
        GenerationStats.Count(GenerationStats.RiversTraced);
        int maxPoints = Mathf.Max(3, Mathf.CeilToInt(s.RiverMaxLength / TraceStep) + 1);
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

        while (points.Count < maxPoints)
        {
            float height = sampler.SampleBaseHeight(position.x, position.y);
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
                    if (FlowsInto(s.SeaLevel, lowestBefore))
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
                    if (FlowsInto(lake.Level, lowestBefore))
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

            if (index - lowestIndex > PitSteps)
            {
                // No lower ground for a while: trapped in a pit. Back up to its lowest point and overflow
                // it the way water would - through the lowest saddle of its rim. A basin too deep to fill
                // (or out of spills) ends the river in a terminal lake instead.
                TruncateAfter(points, natural, insideSource, lowestIndex);
                position = points[lowestIndex];

                if (spills >= MaxPitSpills || !TryFindSpillPath(position, lowest, sourceLake, s, sampler, spillPath))
                    break;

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
            float heightX = sampler.SampleBaseHeight(position.x + GradientEpsilon, position.y) - sampler.SampleBaseHeight(position.x - GradientEpsilon, position.y);
            float heightY = sampler.SampleBaseHeight(position.x, position.y + GradientEpsilon) - sampler.SampleBaseHeight(position.x, position.y - GradientEpsilon);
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

        if (s.RiverMeanderCutoffs)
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
            for (int k = 1; k <= 3; k++)
                AddPoint(points, natural, insideSource, last + heading * (TraceStep * k), sampler);
        }
        else if (mouth == WaterBodyType.Lake)
        {
            LeadInto(receivingLake);
        }
        else
        {
            // It ends in the lowest place it has found, in a lake of its own; if there is no room for one (on a slope, beside the
            // sea or another lake), a little further up.
            int end = points.Count - 1;
            for (int earliest = Mathf.Max(2, Mathf.CeilToInt(0.6f * end)); end >= earliest; end -= 3)
            {
                terminal = LakeGenerator.CreateTerminalLake(points[end], Mathf.Clamp(18f + length * 0.012f, 18f, MaxTerminalLakeRadius), s, sampler);
                float lowestGround = float.PositiveInfinity;
                for (int k = 0; k <= end; k++)
                    lowestGround = Mathf.Min(lowestGround, natural[k]);
                if (terminal != null && FlowsInto(terminal.Level, lowestGround))
                    break;
                terminal = null;
            }
            if (terminal == null || (isSpring && end * TraceStep < s.RiverMinLength))
                return null;
            TruncateAfter(points, natural, insideSource, end);
            length = end * TraceStep;
            mouth = WaterBodyType.Lake;
            receivingLake = terminal;
            LeadInto(terminal);
        }

        RiverCourse river = BuildCourse(points, insideSource, length, surfaceCap, mouth, receivingLake, phase, s, sampler);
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
    private static float InletReach(WaterSettings s) => LakeGenerator.RimWidth(s) + 0.5f * s.RiverMouthWidth;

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
    private static float TypicalHalfWidth(int index, int count, WaterSettings s)
    {
        float progress = count > 1 ? Mathf.Clamp01(index / (float)(count - 1)) : 0f;
        return Mathf.Max(NarrowestHalf(s), 0.5f * Mathf.Lerp(s.RiverSourceWidth, s.RiverMouthWidth, Mathf.Pow(progress, 0.6f)) * (1f + s.RiverWidthVariation));
    }

    private static Vector2 Rotate(Vector2 v, float angle)
    {
        float cos = Mathf.Cos(angle);
        float sin = Mathf.Sin(angle);
        return new Vector2(v.x * cos - v.y * sin, v.x * sin + v.y * cos);
    }
}
