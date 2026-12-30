using System;
using System.Collections.Generic;
using UnityEngine;

// RiverGenerator: drawing rivers into a chunk's grid (see RiverGenerator.cs).
public static partial class RiverGenerator
{
    // Water flow speed for shaders: a gentle base current, faster with the surface's drop per unit length.
    private const float FlowBaseSpeed = 0.4f;
    private const float FlowGradeSpeed = 12f;
    private const float FlowMaxSpeed = 4f;
    // Below a steep stretch the current takes about so many units to slow down.
    private const float CalmingDown = 9f;
    // After so many units a spring runs as fast as its slope makes it.
    private const float SpringRuns = 18f;
    // How steeply a bank that had to be raised falls away on its far side, and how far it can reach there.
    private const float BankSlope = 0.42f, BankFade = 14f;
    // Over so many units beside a bigger river the level of one that flows into it goes over into the bigger one's.
    private const float JoinReach = 6f;
    // So far into a bigger river goes the current of one that comes in fast.
    private const float ChurningOn = 11f;
    // The edge over which water falls is no ruler line: it lies up to so far up and down the river (at most this share of its half width).
    private const float LipReach = 6f, LipShare = 0.45f;

    /// <summary>Working memory of a thread: the place on a river that is nearest to each cell.</summary>
    private sealed class NearestPlace
    {
        public float[] DistanceSq = new float[0], Along = new float[0];
        // The sides of the river's valley.
        public float[] Valley = new float[0];
        public int[] Piece = new int[0];
        public Vector2[] Direction = new Vector2[0];
        public float[] Speed = new float[0];
        // Distance along the river, and how far the edge of a fall lies up and down it.
        public float[] Arc = new float[0], Lip = new float[0];
        public readonly List<RiverPath> Rivers = new List<RiverPath>();
        // The cells that can be near the river at hand.
        public int X0, Y0, X1, Y1;
    }

    [ThreadStatic] private static NearestPlace nearestPlace;

    /// <summary>
    /// How far a valley's carve is lifted <paramref name="beyond"/> units past its edge: the valley wall steepens
    /// gradually (about 45 degrees a quarter of the way out, over 60 halfway) so it meets higher ground as a steep
    /// slope rather than a sheer step, then rises out of reach before the carve ends.
    /// </summary>
    private static float ValleyEdgeLift(float beyond)
    {
        if (beyond <= 0f)
            return 0f;
        float u = beyond / ValleyFade;
        return 2f * ValleyFade * u * u + CarveFadeLift * WaterGenerator.SmoothStep01((u - 0.8f) / 0.2f);
    }

    /// <summary>
    /// How much of a raised bank there is so far from the water's edge: all of it beside the water, nothing where it ends. (Where the land falls away
    /// steeply behind it, the bank would end in a wall there otherwise.)
    /// </summary>
    internal static float BankShare(float edge, WaterSettings s) => 1f - WaterGenerator.SmoothStep01(((edge - BankWidth(s)) / BankFade - 0.35f) / 0.65f);

    /// <summary>
    /// Writes every river's influence into a chunk's per-cell arrays. The water at a cell is that of the nearest place on the river,
    /// so it has one level across the river everywhere; the valley is the lowest that any stretch near the cell wants, so it has no breaks.
    /// The rivers are drawn from the biggest to the smallest, whatever order they come in: where one flows into another, the
    /// bigger one's water is there already, and the other's level goes over into it.
    /// </summary>
    public static void Rasterize(List<RiverPath> rivers, WaterSettings s, Vector2 origin, int size, RiverRaster raster)
    {
        Vector2 rectMax = origin + new Vector2(size - 1, size - 1);
        NearestPlace near = nearestPlace ?? (nearestPlace = new NearestPlace());
        near.Rivers.Clear();
        foreach (RiverPath river in rivers)
            if (river.Points.Length > 1 && river.Intersects(origin, rectMax))
                near.Rivers.Add(river);
        near.Rivers.Sort((a, b) => RiverCourse.Compare(a.Course, b.Course));
        foreach (RiverPath river in near.Rivers)
            if (FindNearest(river, origin, size, near))
            {
                FindValley(river, origin, size, near, s);
                FindLips(river, near);
                Draw(river, near, s, origin, size, raster);
            }
        near.Rivers.Clear();
    }

    /// <summary>For every cell within a river's reach the nearest place on it. False when it doesn't reach into the area.</summary>
    private static bool FindNearest(RiverPath river, Vector2 origin, int size, NearestPlace near)
    {
        near.X0 = Mathf.Max(0, Mathf.CeilToInt(river.BoundsMin.x - origin.x));
        near.Y0 = Mathf.Max(0, Mathf.CeilToInt(river.BoundsMin.y - origin.y));
        near.X1 = Mathf.Min(size - 1, Mathf.FloorToInt(river.BoundsMax.x - origin.x));
        near.Y1 = Mathf.Min(size - 1, Mathf.FloorToInt(river.BoundsMax.y - origin.y));
        if (near.X0 > near.X1 || near.Y0 > near.Y1)
            return false;
        if (near.DistanceSq.Length < size * size)
        {
            near.DistanceSq = new float[size * size];
            near.Along = new float[size * size];
            near.Valley = new float[size * size];
            near.Piece = new int[size * size];
        }
        for (int y = near.Y0; y <= near.Y1; y++)
            for (int x = near.X0, i = y * size + x; x <= near.X1; x++, i++)
                near.DistanceSq[i] = near.Valley[i] = float.PositiveInfinity;

        bool any = false;
        for (int k = 0; k + 1 < river.Points.Length; k++)
        {
            Vector2 a = river.Points[k], b = river.Points[k + 1];
            float reach = Mathf.Max(river.ValleyHalfWidth[k], river.ValleyHalfWidth[k + 1]) + ValleyFade;
            int x0 = Mathf.Max(near.X0, Mathf.CeilToInt(Mathf.Min(a.x, b.x) - reach - origin.x));
            int x1 = Mathf.Min(near.X1, Mathf.FloorToInt(Mathf.Max(a.x, b.x) + reach - origin.x));
            int y0 = Mathf.Max(near.Y0, Mathf.CeilToInt(Mathf.Min(a.y, b.y) - reach - origin.y));
            int y1 = Mathf.Min(near.Y1, Mathf.FloorToInt(Mathf.Max(a.y, b.y) + reach - origin.y));
            if (x0 > x1 || y0 > y1)
                continue;
            any = true;

            float abx = b.x - a.x, aby = b.y - a.y, lengthSq = abx * abx + aby * aby;
            float perX = lengthSq > 1e-8f ? abx / lengthSq : 0f, perY = lengthSq > 1e-8f ? aby / lengthSq : 0f;
            for (int y = y0; y <= y1; y++)
            {
                // (World cell first: a cell on the border of two chunks gets exactly the same in both.)
                float py = origin.y + y - a.y;
                for (int x = x0, i = y * size + x0; x <= x1; x++, i++)
                {
                    float px = origin.x + x - a.x;
                    float t = px * perX + py * perY;
                    t = t < 0f ? 0f : t > 1f ? 1f : t;
                    float dx = px - abx * t, dy = py - aby * t, distanceSq = dx * dx + dy * dy;
                    if (distanceSq >= near.DistanceSq[i])
                        continue;
                    near.DistanceSq[i] = distanceSq;
                    near.Piece[i] = k;
                    near.Along[i] = t;
                }
            }
        }
        if (any)
            FindCurrent(river, near);
        return any;
    }

    /// <summary>Direction and speed of the current at every point of a river: faster where the water's surface drops steeply.</summary>
    private static void FindCurrent(RiverPath river, NearestPlace near)
    {
        int n = river.Points.Length;
        if (near.Speed.Length < n)
        {
            near.Speed = new float[n * 2];
            near.Direction = new Vector2[n * 2];
            near.Arc = new float[n * 2];
            near.Lip = new float[n * 2];
        }
        bool spring = river.SourceLake == null && !river.GoesOn;
        float arc = 0f;
        for (int i = 0; i < n; i++)
        {
            Vector2 before = river.Points[Mathf.Max(0, i - 1)], after = river.Points[Mathf.Min(n - 1, i + 1)], along = after - before;
            float length = along.magnitude;
            near.Direction[i] = length > 1e-4f ? along / length : new Vector2(1f, 0f);
            float grade = Mathf.Max(0f, river.Surface[Mathf.Max(0, i - 1)] - river.Surface[Mathf.Min(n - 1, i + 1)]) / Mathf.Max(0.5f, length);
            near.Speed[i] = Mathf.Min(FlowMaxSpeed, FlowBaseSpeed + grade * FlowGradeSpeed);
            // A spring is clear water first, and no white one from its first step.
            if (i > 0)
                arc += Vector2.Distance(river.Points[i - 1], river.Points[i]);
            if (spring && arc < SpringRuns)
                near.Speed[i] = Mathf.Lerp(FlowBaseSpeed, near.Speed[i], WaterGenerator.SmoothStep01(arc / SpringRuns));
            // Fast water takes a while to calm down: it is still churning below a fall.
            if (i > 0)
                near.Speed[i] = Mathf.Max(near.Speed[i], FlowBaseSpeed + (near.Speed[i - 1] - FlowBaseSpeed) * Mathf.Exp(-(river.Points[i] - river.Points[i - 1]).magnitude / CalmingDown));
        }
    }

    /// <summary>Where the water falls or runs fast, how far the edge of it may lie up and down the river: not where it flows into other water.</summary>
    private static void FindLips(RiverPath river, NearestPlace near)
    {
        const float Around = 14f, FromEnd = 12f;
        int n = river.Points.Length;
        near.Arc[0] = 0f;
        for (int i = 1; i < n; i++)
            near.Arc[i] = near.Arc[i - 1] + Vector2.Distance(river.Points[i - 1], river.Points[i]);
        float length = near.Arc[n - 1];
        for (int i = 0; i < n; i++)
        {
            float steepest = 0f;
            for (int k = i; k > 0 && near.Arc[i] - near.Arc[k] < Around; k--)
                Consider(k, near.Arc[i] - near.Arc[k]);
            for (int k = i + 1; k < n && near.Arc[k - 1] - near.Arc[i] < Around; k++)
                Consider(k, near.Arc[k - 1] - near.Arc[i]);
            float ends = WaterGenerator.SmoothStep01((Mathf.Min(near.Arc[i], length - near.Arc[i]) - FromEnd) / 30f);
            near.Lip[i] = Mathf.Min(LipReach, LipShare * river.HalfWidth[i]) * ends * WaterGenerator.SmoothStep01((steepest - 0.05f) / 0.25f);

            void Consider(int k, float away) => steepest = Mathf.Max(steepest, (river.Surface[k - 1] - river.Surface[k]) / Mathf.Max(0.5f, near.Arc[k] - near.Arc[k - 1]) * (1f - WaterGenerator.SmoothStep01(away / Around)));
        }
    }

    /// <summary>For every cell within a river's reach how high the side of its valley is there: the lowest that any stretch wants.</summary>
    private static void FindValley(RiverPath river, Vector2 origin, int size, NearestPlace near, WaterSettings s)
    {
        for (int k = 0; k + 1 < river.Points.Length; k++)
        {
            Vector2 a = river.Points[k], b = river.Points[k + 1];
            float valleyA = river.ValleyHalfWidth[k], valleyB = river.ValleyHalfWidth[k + 1], reach = Mathf.Max(valleyA, valleyB) + ValleyFade;
            int x0 = Mathf.Max(near.X0, Mathf.CeilToInt(Mathf.Min(a.x, b.x) - reach - origin.x));
            int x1 = Mathf.Min(near.X1, Mathf.FloorToInt(Mathf.Max(a.x, b.x) + reach - origin.x));
            int y0 = Mathf.Max(near.Y0, Mathf.CeilToInt(Mathf.Min(a.y, b.y) - reach - origin.y));
            int y1 = Mathf.Min(near.Y1, Mathf.FloorToInt(Mathf.Max(a.y, b.y) + reach - origin.y));
            if (x0 > x1 || y0 > y1)
                continue;

            float abx = b.x - a.x, aby = b.y - a.y, lengthSq = abx * abx + aby * aby;
            float perX = lengthSq > 1e-8f ? abx / lengthSq : 0f, perY = lengthSq > 1e-8f ? aby / lengthSq : 0f;
            float crestA = river.Surface[k] + s.RiverBankFreeboard, crestAb = river.Surface[k + 1] - river.Surface[k];
            float halfA = river.HalfWidth[k], halfAb = river.HalfWidth[k + 1] - halfA, valleyAb = valleyB - valleyA;
            float slopeA = river.ValleySlope[k], slopeAb = river.ValleySlope[k + 1] - slopeA;
            for (int y = y0; y <= y1; y++)
            {
                float py = origin.y + y - a.y;
                for (int x = x0, i = y * size + x0; x <= x1; x++, i++)
                {
                    float px = origin.x + x - a.x;
                    float t = px * perX + py * perY;
                    t = t < 0f ? 0f : t > 1f ? 1f : t;
                    float dx = px - abx * t, dy = py - aby * t, valley = valleyA + valleyAb * t, farthest = valley + ValleyFade, distanceSq = dx * dx + dy * dy;
                    if (distanceSq >= farthest * farthest)
                        continue;
                    float crest = crestA + crestAb * t;
                    if (crest >= near.Valley[i])
                        continue;
                    float distance = Mathf.Sqrt(distanceSq), beyond = distance - halfA - halfAb * t;
                    // Past the valley edge the carve fades out, so the valley blends into the untouched land.
                    float side = crest + ValleyRise(beyond, slopeA + slopeAb * t) + ValleyEdgeLift(distance - valley);
                    if (side < near.Valley[i])
                        near.Valley[i] = side;
                }
            }
        }
    }

    /// <summary>The channel, its banks and its water.</summary>
    private static void Draw(RiverPath river, NearestPlace near, WaterSettings s, Vector2 origin, int size, RiverRaster raster)
    {
        float bankWidth = BankWidth(s), joinReach = Mathf.Max(JoinReach, 1.5f * s.LodCells);
        // The shore rises this far beside the water, and the ground under the water starts about as steeply. The mesh only knows the ground
        // at its corners: with a steep bed beside a gentle bank (or the other way round) the shoreline between them would be a zigzag.
        float shoreWidth = Mathf.Max(1.2f, 1.1f * s.LodCells), shoreSlope = s.RiverBankFreeboard / shoreWidth;
        for (int y = near.Y0; y <= near.Y1; y++)
            for (int x = near.X0, i = y * size + near.X0; x <= near.X1; x++, i++)
            {
                if (float.IsPositiveInfinity(near.DistanceSq[i]))
                    continue;
                int k = near.Piece[i];
                float t = near.Along[i], distance = Mathf.Sqrt(near.DistanceSq[i]);
                float valley = river.ValleyHalfWidth[k] + (river.ValleyHalfWidth[k + 1] - river.ValleyHalfWidth[k]) * t;
                if (distance > valley + ValleyFade)
                    continue;

                float halfWidth = river.HalfWidth[k] + (river.HalfWidth[k + 1] - river.HalfWidth[k]) * t;
                float depthThere = river.Surface[k] - river.Bed[k] + (river.Surface[k + 1] - river.Bed[k + 1] - river.Surface[k] + river.Bed[k]) * t;
                // The water's level: of a place a little further up or down, where it falls. In the middle a fall eats its way up the river.
                float lip = near.Lip[k] + (near.Lip[k + 1] - near.Lip[k]) * t;
                int there = k;
                float part = t;
                if (lip > 0.05f)
                {
                    float wx = origin.x + x, wy = origin.y + y, across = Mathf.Min(1f, distance / halfWidth);
                    float by = 0.55f * (0.6f - across * across) + 1.1f * (Mathf.PerlinNoise(wx / 9f + 13.7f, wy / 9f + 4.1f) - 0.5f) + 0.5f * (Mathf.PerlinNoise(wx / 3.7f + 71.3f, wy / 3.7f + 29.9f) - 0.5f);
                    float place = near.Arc[k] + (near.Arc[k + 1] - near.Arc[k]) * t + lip * by;
                    while (there > 0 && place < near.Arc[there])
                        there--;
                    while (there < river.Points.Length - 2 && place > near.Arc[there + 1])
                        there++;
                    part = Mathf.Clamp01((place - near.Arc[there]) / Mathf.Max(1e-4f, near.Arc[there + 1] - near.Arc[there]));
                }
                float level = river.Surface[there] + (river.Surface[there + 1] - river.Surface[there]) * part, edge = distance - halfWidth, middle = 0f;
                // How far the bigger rivers are decides how much of this one's level and current there is; its bed goes with its level, or a step in the bed
                // would come out of the water beside the other river.
                float before = raster.Edge[i], share = 1f;
                if (before < float.PositiveInfinity && edge <= bankWidth)
                {
                    share = WaterGenerator.SmoothStep01(before / Mathf.Max(joinReach, 0.5f * halfWidth));
                    level = raster.Level[i] + (level - raster.Level[i]) * share;
                }
                float crest = level + s.RiverBankFreeboard;
                if (edge <= shoreWidth)
                {
                    // The channel: rounded, or for a brook more like a V; and the shore beside it.
                    float ground = crest;
                    if (edge > 0f)
                    {
                        ground = level + shoreSlope * edge;
                    }
                    else
                    {
                        float q = distance / halfWidth, power = 1.2f + 0.8f * Mathf.Clamp01((halfWidth / s.LodCells - 1.5f) * 0.25f);
                        float depth = depthThere;
                        depth = Mathf.Min(depth, Mathf.Max(1.1f, 1.4f * shoreSlope * halfWidth / power));
                        // A wide, shallow river has a flat bed, but it starts at the bank as steeply as the shore does: else the waterline is a row of teeth.
                        power = Mathf.Clamp(shoreSlope * halfWidth / Mathf.Max(0.1f, depth), power, 9f);
                        middle = 1f - q * q;
                        ground = level - depth * (1f - Mathf.Pow(q, power));
                    }
                    raster.Channel[i] = Mathf.Min(raster.Channel[i], ground);
                    raster.Carve[i] = Mathf.Min(raster.Carve[i], ground);
                    // (Also under water: where the river crosses a hollow, the ground would drop away right beside the shore, in one square.)
                    raster.Bank[i] = Mathf.Max(raster.Bank[i], ground);
                }
                else
                {
                    // The valley of a lower stretch doesn't reach under the bank of this one.
                    float bank = crest - BankSlope * Mathf.Max(0f, edge - bankWidth);
                    if (edge < bankWidth + BankFade)
                        raster.Bank[i] = Mathf.Max(raster.Bank[i], bank);
                    raster.Carve[i] = Mathf.Min(raster.Carve[i], edge < bankWidth + BankFade ? Mathf.Max(near.Valley[i], bank) : near.Valley[i]);
                }

                // The water: where the bigger one's is not, and beside the banks that of the nearer one.
                if ((share <= 0f && edge >= 0f) || (edge > bankWidth && edge >= before))
                    continue;
                Vector2 direction = near.Direction[k] + (near.Direction[k + 1] - near.Direction[k]) * t;
                float length = direction.magnitude;
                direction = length > 1e-4f ? direction / length : near.Direction[k];
                float speed = (near.Speed[there] + (near.Speed[there + 1] - near.Speed[there]) * part) * (0.6f + 0.4f * middle);
                if (share <= 0f)
                {
                    // Water that comes in fast goes on a little way in the bigger one: it churns where a fall comes down.
                    share = Mathf.Clamp01(speed - 1f) * Mathf.Min(1f, 2f * middle) * (1f - WaterGenerator.SmoothStep01(-before / ChurningOn));
                    raster.FlowX[i] += (direction.x * speed - raster.FlowX[i]) * share;
                    raster.FlowY[i] += (direction.y * speed - raster.FlowY[i]) * share;
                    continue;
                }
                if (share < 1f)
                {
                    raster.FlowX[i] += (direction.x * speed - raster.FlowX[i]) * share;
                    raster.FlowY[i] += (direction.y * speed - raster.FlowY[i]) * share;
                }
                else
                {
                    raster.FlowX[i] = direction.x * speed;
                    raster.FlowY[i] = direction.y * speed;
                }
                raster.Level[i] = level;
                if (edge < before)
                {
                    raster.Edge[i] = edge;
                    raster.DirX[i] = direction.x;
                    raster.DirY[i] = direction.y;
                }
            }
    }
}
