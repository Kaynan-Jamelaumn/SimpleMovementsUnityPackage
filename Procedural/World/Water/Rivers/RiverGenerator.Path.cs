using System.Collections.Generic;
using UnityEngine;

// RiverGenerator: turning a traced walk into a river's course - round bends, widths, depths, and how high its water may stand
// (see RiverGenerator.cs).
public static partial class RiverGenerator
{
    // The mouth of a river widens over so many units before the coast, up to so many times its width.
    private const float EstuaryLength = 80f, EstuaryWidening = 0.7f;
    // A spring is a narrow brook at first.
    private const float SpringLength = 40f;

    /// <summary>
    /// The narrowest channel (half its width) that the mesh can show without gaps: some vertex of the terrain has to lie in the water
    /// everywhere along it, at any angle.
    /// </summary>
    internal static float NarrowestHalf(WaterSettings s) => s.LodCells > 1 ? 0.8f * s.LodCells : 0.75f;

    /// <summary>
    /// A lake's actual water level: its natural <see cref="LakeFeature.Level"/>, lowered to the surface of
    /// any river that cuts through its rim below that level (other than its own inlets, which never sit
    /// below it, and its own outlet). Such a river would otherwise leave the lake's water standing next
    /// to a lower channel - it drains the lake instead, the way a river cutting into a pond does. Rivers that come near a lake flow
    /// into it, so this hardly ever happens.
    /// </summary>
    public static float ComputeLakeWaterLevel(LakeFeature lake, WaterSettings s, TerrainHeightSampler sampler)
    {
        float level = lake.Level;
        if (!s.RiversEnabled)
            return level;
        // As far from the waterline as the mesh needs to show that there is land in between.
        float tooClose = Mathf.Min(lake.RimWidth, 1.5f * s.LodCells + 1f);

        List<RiverPath> rivers = new List<RiverPath>();
        Vector2 extent = new Vector2(lake.BoundRadius, lake.BoundRadius);
        Gather(lake.Center - extent, lake.Center + extent, s, sampler, rivers);

        for (int r = 0; r < rivers.Count; r++)
        {
            RiverPath river = rivers[r];
            if (river.TerminalLake == lake || river.SourceLake == lake)
                continue;

            for (int i = 0; i < river.Points.Length; i++)
            {
                Vector2 point = river.Points[i];
                if (!lake.TryGetLocal(point.x, point.y, out _, out float beyond))
                    continue;

                if (beyond - river.HalfWidth[i] <= tooClose && river.Surface[i] < level)
                    level = river.Surface[i];
            }
        }

        return level;
    }

    /// <summary>Does a river come so close to this pond that its valley would cut into the pond's bank?</summary>
    public static bool IsNearRiver(LakeFeature pond, WaterSettings s, TerrainHeightSampler sampler)
    {
        if (!s.RiversEnabled)
            return false;
        var rivers = new List<RiverPath>();
        Vector2 extent = new Vector2(pond.BoundRadius, pond.BoundRadius);
        Gather(pond.Center - extent, pond.Center + extent, s, sampler, rivers);
        float room = pond.RimWidth + BankWidth(s);
        foreach (RiverPath river in rivers)
        {
            LakeFeature lake = river.TerminalLake;
            if (lake != null && (lake.Center - pond.Center).magnitude < lake.BoundRadius + pond.BoundRadius)
                return true;
            for (int i = 0; i < river.Points.Length; i++)
            {
                Vector2 point = river.Points[i];
                if (!pond.TryGetLocal(point.x, point.y, out _, out float beyond))
                    continue;
                float between = beyond - river.HalfWidth[i];
                if (between < room || river.Surface[i] + ValleyRise(between - pond.RimWidth, s) < pond.Level)
                    return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Rounds the traced walk, whose steps are ten units long and can turn sharply: rivers run in curves. A bend is never tighter
    /// than the river is wide, so the water before the bend and after it don't overlap.
    /// </summary>
    private static void SmoothCourse(List<Vector2> points, List<bool> insideSource, WaterSettings s)
    {
        const int Always = 3, AtMost = 40;
        int n = points.Count;
        float bank = BankWidth(s);
        var next = new Vector2[n];
        for (int pass = 0; pass < AtMost; pass++)
        {
            bool moved = false;
            for (int i = 1; i < n - 1; i++)
            {
                Vector2 before = points[i - 1], here = points[i], after = points[i + 1];
                next[i] = here;
                if (insideSource[i])
                    continue;
                if (pass >= Always)
                {
                    // The circle through the three points.
                    Vector2 a = here - before, b = after - here, c = after - before;
                    float twist = Mathf.Abs(a.x * b.y - a.y * b.x), needed = 1.5f * TypicalHalfWidth(i, n, s) + 0.5f * bank + 2f;
                    bool turnsBack = a.x * b.x + a.y * b.y <= 0f;
                    if (!turnsBack && a.magnitude * b.magnitude * c.magnitude >= 2f * twist * needed)
                        continue;
                }
                next[i] = 0.25f * before + 0.5f * here + 0.25f * after;
                moved = true;
            }
            if (!moved)
                break;
            for (int i = 1; i < n - 1; i++)
                points[i] = next[i];
        }
    }

    /// <summary>Height change between two river points above which the stretch between them is sampled more finely.</summary>
    private const float RefineDrop = 3f;
    /// <summary>Shortest stretch <see cref="RefineDrops"/> splits.</summary>
    private const float RefineMinLength = 1.2f;

    /// <summary>
    /// Adds points where the land height changes sharply between two traced points (a cliff band, a plateau or
    /// terrace edge), halving the stretch until the change is small or the pieces are about a unit long. The water
    /// level is only checked at points, so without this it would slope straight across such a drop - standing
    /// above the ground below it, held up by raised banks - and a waterfall would start before the real edge.
    /// </summary>
    private static void RefineDrops(List<Vector2> points, List<float> natural, List<bool> insideSource, TerrainHeightSampler sampler)
    {
        for (int i = 0; i < points.Count - 1; i++)
        {
            while (Mathf.Abs(natural[i + 1] - natural[i]) > RefineDrop && (points[i + 1] - points[i]).sqrMagnitude > RefineMinLength * RefineMinLength * 4f)
            {
                // Split this stretch in half; the loop then looks at its first half again, and the second half
                // when the index moves on - depth first, so points stay in order along the river.
                Vector2 middle = 0.5f * (points[i] + points[i + 1]);
                points.Insert(i + 1, middle);
                natural.Insert(i + 1, sampler.SampleBaseHeight(middle.x, middle.y));
                insideSource.Insert(i + 1, insideSource[i] && insideSource[i + 1]);
            }
        }
    }

    private static void TruncateAfter(List<Vector2> points, List<float> natural, List<bool> insideSource, int lastIndex)
    {
        int keep = lastIndex + 1;
        if (keep >= points.Count)
            return;

        points.RemoveRange(keep, points.Count - keep);
        natural.RemoveRange(keep, natural.Count - keep);
        insideSource.RemoveRange(keep, insideSource.Count - keep);
    }

    private static void AddPoint(List<Vector2> points, List<float> natural, List<bool> insideSource, Vector2 point, TerrainHeightSampler sampler)
    {
        points.Add(point);
        natural.Add(sampler.SampleBaseHeight(point.x, point.y));
        insideSource.Add(false);
    }

    /// <summary>The course of a river from its traced points. <paramref name="length"/>: without the stretch inside the water it flows into.</summary>
    private static RiverCourse BuildCourse(List<Vector2> points, List<bool> insideSource, float length, float surfaceCap,
        WaterBodyType mouth, LakeFeature receivingLake, float phase, WaterSettings s, TerrainHeightSampler sampler)
    {
        SmoothCourse(points, insideSource, s);
        // Where the land drops sharply between two points, add points first (see RefineDrops).
        var natural = new List<float>(points.Count);
        for (int i = 0; i < points.Count; i++)
            natural.Add(sampler.SampleBaseHeight(points[i].x, points[i].y));
        RefineDrops(points, natural, insideSource, sampler);

        int n = points.Count;
        var course = new RiverCourse
        {
            Points = points.ToArray(),
            Arc = new float[n],
            HalfWidth = new float[n],
            Depth = new float[n],
            HighGround = new float[n],
            SideSlope = new float[n],
            Highest = new float[n],
            Held = new bool[n],
            MouthType = mouth,
            MouthLevel = mouth == WaterBodyType.Ocean ? s.SeaLevel : receivingLake.Level,
            Length = length,
            Min = points[0],
            Max = points[0],
        };

        // Where it reaches the water it flows into.
        for (int i = 0; i < n; i++)
        {
            Vector2 p = points[i];
            if (i > 0)
                course.Arc[i] = course.Arc[i - 1] + Vector2.Distance(points[i - 1], p);
            course.Min = Vector2.Min(course.Min, p);
            course.Max = Vector2.Max(course.Max, p);
            bool inMouth = mouth == WaterBodyType.Ocean
                ? OceanGenerator.LandSide(s, p.x, p.y) < 0f
                : receivingLake.TryGetLocal(p.x, p.y, out float rho, out _) && rho < 1f;
            course.Held[i] = insideSource[i] || inMouth;
            if (!inMouth)
                course.MouthArc = course.Arc[i];
        }

        // Widths and depths: from the spring to the mouth.
        bool spring = !insideSource[0];
        for (int i = 0; i < n; i++)
        {
            float progress = Mathf.Clamp01(course.Arc[i] / Mathf.Max(TraceStep, length));
            float widthNoise = Mathf.PerlinNoise(course.Arc[i] / 110f + phase * 2.3f, 7.7f) * 2f - 1f;
            float width = Mathf.Lerp(s.RiverSourceWidth, s.RiverMouthWidth, Mathf.Pow(progress, 0.6f)) * (1f + s.RiverWidthVariation * widthNoise);
            if (spring)
                width *= Mathf.Lerp(0.45f, 1f, WaterGenerator.SmoothStep01(course.Arc[i] / SpringLength));
            if (mouth == WaterBodyType.Ocean)
            {
                float near = Mathf.Clamp01(1f - (course.MouthArc - course.Arc[i]) / EstuaryLength);
                width *= 1f + EstuaryWidening * near * near;
            }
            course.HalfWidth[i] = Mathf.Max(NarrowestHalf(s), width * 0.5f);
            course.Depth[i] = s.RiverDepth * Mathf.Lerp(0.4f, 1f, progress);
        }

        // How high the water may stand: the running minimum of the terrain beside the river (minus freeboard), so it only
        // ever goes downhill and always sits below both banks - right beside the water, and where the bank ends.
        float surface = surfaceCap;
        for (int i = 0; i < n; i++)
        {
            float high = natural[i];
            if (!insideSource[i] && !(course.Held[i] && i > 0))
            {
                Vector2 along = points[Mathf.Min(i + 1, n - 1)] - points[Mathf.Max(i - 1, 0)];
                surface = Mathf.Min(surface, BetweenBanks(points[i], along, natural[i], course.HalfWidth[i], s, sampler, out high, out course.SideSlope[i]));
            }
            else if (!insideSource[i])
            {
                surface = Mathf.Min(surface, course.MouthLevel);
            }
            course.HighGround[i] = high;
            course.Highest[i] = Mathf.Max(surface, course.MouthLevel);
        }
        return course;
    }

    /// <summary>How high a river's water may stand at a point: below the ground on both sides, right beside the water and where the bank ends.</summary>
    /// <param name="along">The river's direction there.</param>
    /// <param name="ground">The ground in the middle of it.</param>
    /// <param name="high">The highest ground beside it.</param>
    /// <param name="sideSlope">How steeply the land rises to that side (per unit).</param>
    private static float BetweenBanks(Vector2 point, Vector2 along, float ground, float halfWidth, WaterSettings s, TerrainHeightSampler sampler,
        out float high, out float sideSlope)
    {
        along = along.sqrMagnitude > 1e-8f ? along.normalized : new Vector2(1f, 0f);
        var across = new Vector2(-along.y, along.x);
        float near = halfWidth + 2f, far = halfWidth + BankWidth(s) + 4f;
        float left = At(near), right = At(-near), farLeft = At(far), farRight = At(-far);
        high = Mathf.Max(Mathf.Max(ground, Mathf.Max(left, right)), Mathf.Max(farLeft, farRight));
        sideSlope = Mathf.Max(0f, Mathf.Max(farLeft, farRight) - ground) / far;
        return Mathf.Min(Mathf.Min(ground, Mathf.Min(left, right)) - s.RiverBankFreeboard, Mathf.Min(farLeft, farRight) - 0.15f);

        float At(float away) => sampler.SampleBaseHeight(point.x + across.x * away, point.y + across.y * away);
    }
}
