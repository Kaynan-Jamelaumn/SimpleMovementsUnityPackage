using System.Collections.Generic;
using UnityEngine;

// RiverGenerator: turning a traced walk into a river's course - round bends, widths, depths, and how high its water may stand
// (see RiverGenerator.cs).
public static partial class RiverGenerator
{
    // The mouth of a river widens over so many units before the coast, up to so many times its width.
    private const float EstuaryLength = 80f, EstuaryWidening = 0.7f;
    // ... and gets as shallow as this.
    private const float MouthDepth = 1.2f;
    // A spring is a narrow brook at first, and so shallow that it comes out of the grass bit by bit.
    private const float SpringLength = 40f, SpringShallow = 14f;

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
            if (river.TerminalLake == lake || river.SourceLake == lake || river.Course.MouthLake == lake)
                continue;

            for (int i = 0; i < river.Points.Length; i++)
            {
                if (lake.DistanceFrom(river.Points[i]) - river.HalfWidth[i] <= tooClose && river.Surface[i] < level)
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
                float between = pond.DistanceFrom(river.Points[i]) - river.HalfWidth[i];
                if (between > pond.RimWidth + pond.DamFadeLength)
                    continue;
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

    /// <summary>
    /// A point right where a river comes into the lake it flows into. From there on it has the lake's level: between a point in front of a small lake
    /// and the next one in its middle, the level would only come down in the lake, and at its shore the river would stand above it.
    /// </summary>
    private static void AddShorePoint(List<Vector2> points, List<bool> insideSource, LakeFeature lake)
    {
        for (int i = 0; i + 1 < points.Count; i++)
        {
            if (lake.DistanceFrom(points[i]) < 0f || lake.DistanceFrom(points[i + 1]) >= 0f)
                continue;
            float before = 0f, behind = 1f;
            for (int k = 0; k < 8; k++)
            {
                float t = 0.5f * (before + behind);
                if (lake.DistanceFrom(Vector2.Lerp(points[i], points[i + 1], t)) < 0f)
                    behind = t;
                else
                    before = t;
            }
            if ((1f - behind) * Vector2.Distance(points[i], points[i + 1]) > 1f)
            {
                points.Insert(i + 1, Vector2.Lerp(points[i], points[i + 1], behind));
                insideSource.Insert(i + 1, insideSource[i] && insideSource[i + 1]);
            }
            return;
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

    /// <summary>
    /// How far a river has come on its way to be as big as rivers get (0-1). A short one stays a brook: only one that is half of River Max Length long gets
    /// as wide as a mouth can be (or one that takes in others, see FindWater).
    /// </summary>
    private static float Progress(float arc, float length, WaterSettings s) => Mathf.Clamp01(arc / Mathf.Max(TraceStep, Mathf.Max(length, 0.5f * s.RiverMaxLength)));

    private static float WidthAfter(float arc, float length, float sourceWidth, float mouthWidth, WaterSettings s) =>
        Mathf.Lerp(sourceWidth, mouthWidth, Mathf.Pow(Progress(arc, length, s), 0.6f));

    /// <summary>The course of a river from its traced points. <paramref name="length"/>: without the stretch inside the water it flows into.</summary>
    private static RiverCourse BuildCourse(List<Vector2> points, List<bool> insideSource, float length, float surfaceCap,
        WaterBodyType mouth, LakeFeature receivingLake, float phase, float sourceWidth, float mouthWidth, WaterSettings s, TerrainHeightSampler sampler, LakeFeature sourceLake = null)
    {
        SmoothCourse(points, insideSource, s);
        if (mouth != WaterBodyType.Ocean)
            AddShorePoint(points, insideSource, receivingLake);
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
            Natural = natural.ToArray(),
            InSource = insideSource.ToArray(),
            SurfaceCap = surfaceCap,
            Held = new bool[n],
            MouthType = mouth,
            MouthLevel = mouth == WaterBodyType.Ocean ? s.SeaLevel : receivingLake.Level,
            MouthLake = mouth == WaterBodyType.Ocean ? null : receivingLake,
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

        // It is as low as the lake a little before it gets there: a step right at the shore would come out as a zigzag.
        for (int i = n - 1; i > 0; i--)
            if (mouth == WaterBodyType.Lake && !course.Held[i] && course.MouthArc - course.Arc[i] < 0.8f * TraceStep)
                course.Held[i] = true;

        // Widths and depths: from the spring to the mouth.
        bool spring = !insideSource[0];
        int down = 0;
        while (down < n - 1 && course.Arc[down] < SpringShallow)
            down++;
        // (On a slope so thin a film of water would have ragged edges.)
        float slopes = WaterGenerator.SmoothStep01(((natural[0] - natural[down]) / Mathf.Max(1f, course.Arc[down]) - 0.04f) / 0.16f);
        for (int i = 0; i < n; i++)
        {
            float widthNoise = Mathf.PerlinNoise(course.Arc[i] / 110f + phase * 2.3f, 7.7f) * 2f - 1f;
            // (As many times narrower in one place as it is wider in another: with 1 - variation a wide river would shrink to a thread and swell again.)
            float width = WidthAfter(course.Arc[i], length, sourceWidth, mouthWidth, s) * (widthNoise >= 0f ? 1f + s.RiverWidthVariation * widthNoise : 1f / (1f - s.RiverWidthVariation * widthNoise));
            if (spring)
                width *= Mathf.Lerp(0.45f, 1f, WaterGenerator.SmoothStep01(course.Arc[i] / SpringLength));
            if (mouth == WaterBodyType.Ocean)
            {
                float near = Mathf.Clamp01(1f - (course.MouthArc - course.Arc[i]) / EstuaryLength);
                width *= 1f + EstuaryWidening * near * near;
            }
            course.HalfWidth[i] = Mathf.Max(NarrowestHalf(s), width * 0.5f);
            course.Depth[i] = s.RiverDepth * Mathf.Lerp(0.4f, 1f, Progress(course.Arc[i], length, s));
            if (spring && course.Arc[i] < SpringShallow)
                course.Depth[i] = Mathf.Lerp(Mathf.Min(0.15f, course.Depth[i]), course.Depth[i], Mathf.Max(slopes, WaterGenerator.SmoothStep01(course.Arc[i] / SpringShallow)));
            // A river drops its sand where it reaches the sea. (Deep river water is dark, shallow sea bright: over a shallow bar the one goes over into the other.)
            if (mouth == WaterBodyType.Ocean)
                course.Depth[i] = Mathf.Lerp(course.Depth[i], Mathf.Min(course.Depth[i], MouthDepth), WaterGenerator.SmoothStep01(1f - (course.MouthArc - course.Arc[i]) / EstuaryLength));
        }

        // Beside the lake it comes out of, an outlet stays level with it as long as the land is high enough: only the lake's shore lies in between,
        // and between two waters of different heights that is too thin for the mesh.
        for (int i = 0; i < n && sourceLake != null; i++)
        {
            if (insideSource[i])
                continue;
            Vector2 outward = points[i] + (points[i] - sourceLake.Center).normalized * (course.HalfWidth[i] + 2f);
            if (sourceLake.DistanceFrom(points[i]) >= InletReach(s)
                || Mathf.Min(natural[i], sampler.SampleBaseHeight(outward.x, outward.y)) < surfaceCap + Mathf.Min(0.2f, s.RiverBankFreeboard))
                break;
            course.InSource[i] = course.Held[i] = true;
        }

        return course;
    }

    /// <summary>
    /// How high a river's water may stand: the running minimum of the terrain beside it (minus freeboard), so it only ever goes downhill and
    /// always sits below both banks - right beside the water, and where the bank ends.
    /// </summary>
    private static RiverBanks FindBanks(RiverCourse river, WaterSettings s, TerrainHeightSampler sampler)
    {
        int n = river.Points.Length;
        var banks = new RiverBanks { HighGround = new float[n], SideSlope = new float[n], Highest = new float[n] };
        float surface = river.SurfaceCap;
        for (int i = 0; i < n; i++)
        {
            float high = river.Natural[i];
            if (!river.InSource[i] && !(river.Held[i] && i > 0))
            {
                Vector2 along = river.Points[Mathf.Min(i + 1, n - 1)] - river.Points[Mathf.Max(i - 1, 0)];
                surface = Mathf.Min(surface, BetweenBanks(river.Points[i], along, high, river.HalfWidth[i], s, sampler, out high, out banks.SideSlope[i]));
                // Behind a spring the land rises as it does beside a river: its valley ends there in a side as steep, not in a flat place cut out of the mountain.
                if (i == 0 && along.sqrMagnitude > 1e-8f)
                {
                    float far = river.HalfWidth[i] + BankWidth(s) + 4f;
                    Vector2 behind = river.Points[i] - along.normalized * far;
                    float rise = sampler.SampleBaseHeight(behind.x, behind.y) - river.Natural[i];
                    high = Mathf.Max(high, river.Natural[i] + rise);
                    banks.SideSlope[i] = Mathf.Max(banks.SideSlope[i], rise / far);
                }
            }
            else if (!river.InSource[i])
            {
                surface = Mathf.Min(surface, river.MouthLevel);
            }
            banks.HighGround[i] = high;
            banks.Highest[i] = Mathf.Max(surface, river.MouthLevel);
        }
        return banks;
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
