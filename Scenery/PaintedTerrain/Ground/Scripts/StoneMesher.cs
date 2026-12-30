using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Builds the stones that lie in one square of a terrain. It follows the same rules as the terrain's shader (PaintedGround.hlsl), so every
/// stone comes exactly over its picture.
/// </summary>
public static class StoneMesher
{
    /// <summary>How the picture lies on the terrain.</summary>
    public struct Tiling
    {
        /// <summary>Metres one picture covers, and how far it is moved.</summary>
        public Vector2 Size, Offset;
        /// <summary>The shader shows this many rows of the picture in an order of its own; 0 = the picture stays as it is.</summary>
        public int Rows;
    }

    /// <summary>What the stones stand on. Positions are metres from the corner of the terrain.</summary>
    public interface IGround
    {
        float HeightAt(float x, float z);
        /// <summary>How much of this ground is painted there, 0 to 1.</summary>
        float PaintedAt(float x, float z);
    }

    /// <summary>The mesh while it is built. Use it again for the next one.</summary>
    public sealed class Lists
    {
        public readonly List<Vector3> Positions = new List<Vector3>();
        /// <summary>x, y: place in the picture; z: height over the ground; w: 1 at the top, 0 at the foot.</summary>
        public readonly List<Vector4> Uvs = new List<Vector4>();
        public readonly List<Color32> Colors = new List<Color32>();
        public readonly List<int> Triangles = new List<int>();

        public void Clear()
        {
            Positions.Clear();
            Uvs.Clear();
            Colors.Clear();
            Triangles.Clear();
        }
    }

    private const float Foot = 0.10f; // how deep a stone goes into the ground
    private const int MostCorners = 16;

    private static readonly Vector2[] outer = new Vector2[MostCorners], inner = new Vector2[MostCorners], look = new Vector2[MostCorners];
    private static readonly float[] under = new float[MostCorners];

    /// <summary>
    /// Which row of a picture is shown in a row of the ground, and how far it is moved sideways, as a share of the picture's width.
    /// The same as GroundRow in PaintedGround.hlsl.
    /// </summary>
    public static int RowOf(int row, int rows, out float shift)
    {
        row = (row % 89 + 89) % 89;
        shift = row * 55 % 89 / 89f;
        return row * 67 % 89 * rows / 89;
    }

    /// <summary>
    /// Adds the stones whose middle is in <paramref name="area"/> (metres from the corner of the terrain). Neighbouring areas share no stone.
    /// </summary>
    /// <param name="height">Factor on the height of the stones.</param>
    public static void Add(StoneShapes shapes, in Tiling tiling, Rect area, float height, IGround ground, Lists into)
    {
        Vector2 size = tiling.Size;
        if (size.x < 0.01f || size.y < 0.01f || height <= 0f)
            return;
        Vector2 move = new Vector2(tiling.Offset.x / size.x, tiling.Offset.y / size.y);
        float uMin = area.xMin / size.x + move.x, uMax = area.xMax / size.x + move.x, vMin = area.yMin / size.y + move.y, vMax = area.yMax / size.y + move.y;
        float scale = size.x / shapes.Size;
        StoneShapes.Stone[] stones = shapes.Stones;
        for (int k = 0; k < stones.Length; k++)
        {
            Vector2[] corners = stones[k].corners;
            if (corners == null || corners.Length < 3 || corners.Length > MostCorners)
                continue;
            // Without an order of rows the whole picture is one row.
            Vector2 middle = Middle(corners);
            int rows = Mathf.Max(1, tiling.Rows), its = Mathf.Clamp(Mathf.FloorToInt(middle.y * rows), 0, rows - 1);
            float inside = middle.y - its / (float)rows; // how far up in its row
            for (int row = Mathf.CeilToInt((vMin - inside) * rows); row / (float)rows + inside < vMax; row++)
            {
                float shift = 0f;
                if (rows > 1 && RowOf(row, rows, out shift) != its)
                    continue;
                for (int tile = Mathf.CeilToInt(uMin + shift - middle.x); tile + middle.x - shift < uMax; tile++)
                {
                    var at = new Vector2((tile + middle.x - shift - move.x) * size.x, (row / (float)rows + inside - move.y) * size.y);
                    Stand(stones[k], corners, middle, at, size, scale, height, Hash(tile, row, k), ground, into);
                }
            }
        }
    }

    private static void Stand(in StoneShapes.Stone stone, Vector2[] corners, Vector2 middle, Vector2 at, Vector2 size, float scale, float height, uint random, IGround ground, Lists into)
    {
        if (ground.PaintedAt(at.x, at.y) < 0.5f)
            return;
        int n = corners.Length;
        float radius = float.MaxValue;
        for (int i = 0; i < n; i++)
        {
            outer[i] = Vector2.Scale(corners[i] - middle, size);
            if (ground.PaintedAt(at.x + outer[i].x, at.y + outer[i].y) < 0.35f)
                return; // half of it would stand on another ground
        }
        for (int i = 0; i < n; i++)
            radius = Mathf.Min(radius, EdgeDistance(outer[i], outer[(i + 1) % n]));

        float up = stone.height * height * scale;
        Inset(n, Mathf.Min(up * 0.85f, radius * 0.4f), inner);
        // The picture has slanted edges, too. The stone takes its colours from the flat top, and the light makes the edges.
        Inset(n, Mathf.Min(stone.edge * scale * 1.25f, radius * 0.55f), look);

        // It lies as the ground does, but flat: on the plane that fits best.
        float centre = ground.HeightAt(at.x, at.y), mean = 0f;
        for (int i = 0; i < n; i++)
            mean += under[i] = ground.HeightAt(at.x + outer[i].x, at.y + outer[i].y);
        mean /= n;
        float xx = 1e-6f, zz = 1e-6f, xz = 0f, xh = 0f, zh = 0f;
        for (int i = 0; i < n; i++)
        {
            float x = outer[i].x, z = outer[i].y, h = under[i] - mean;
            xx += x * x;
            zz += z * z;
            xz += x * z;
            xh += x * h;
            zh += z * h;
        }
        float det = Mathf.Max(xx * zz - xz * xz, 1e-9f);
        var slope = new Vector2((xh * zz - zh * xz) / det, (zh * xx - xh * xz) / det);
        float lift = Mathf.Max(0f, centre - mean);
        for (int i = 0; i < n; i++)
            lift = Mathf.Max(lift, under[i] - mean - Vector2.Dot(slope, outer[i]));
        // No two lie quite the same.
        float reach = Mathf.Max(radius, 0.05f), most = up * 0.18f / reach;
        var lean = new Vector2((Part(random, 0) - 0.5f) * 2f * most, (Part(random, 8) - 0.5f) * 2f * most);

        float light = 0.5f + (Part(random, 16) - 0.5f) * 0.095f, warm = (Part(random, 24) - 0.5f) * 0.026f;
        var tint = new Color32((byte)Mathf.RoundToInt((light + warm) * 255f), (byte)Mathf.RoundToInt(light * 255f), (byte)Mathf.RoundToInt((light - warm) * 255f), 255);

        int first = into.Positions.Count;
        for (int i = 0; i < n; i++)
        {
            float plane = mean + lift + Vector2.Dot(slope + lean, inner[i]);
            into.Positions.Add(new Vector3(at.x + inner[i].x, plane + up, at.y + inner[i].y));
            into.Uvs.Add(new Vector4(middle.x + look[i].x / size.x, middle.y + look[i].y / size.y, up + lift, 1f));
            into.Colors.Add(tint);
        }
        for (int i = 0; i < n; i++)
        {
            into.Positions.Add(new Vector3(at.x + outer[i].x, under[i] - Foot, at.y + outer[i].y));
            into.Uvs.Add(new Vector4(middle.x + look[i].x / size.x, middle.y + look[i].y / size.y, 0f, -Foot / Mathf.Max(up + lift, 0.01f)));
            into.Colors.Add(tint);
        }
        for (int i = 1; i < n - 1; i++)
        {
            into.Triangles.Add(first);
            into.Triangles.Add(first + i);
            into.Triangles.Add(first + i + 1);
        }
        for (int i = 0; i < n; i++)
        {
            int next = (i + 1) % n, a = first + i, b = first + next, c = a + n, d = b + n;
            into.Triangles.Add(a);
            into.Triangles.Add(c);
            into.Triangles.Add(d);
            into.Triangles.Add(a);
            into.Triangles.Add(d);
            into.Triangles.Add(b);
        }
    }

    private static Vector2 Middle(Vector2[] corners)
    {
        Vector2 sum = Vector2.zero;
        for (int i = 0; i < corners.Length; i++)
            sum += corners[i];
        return sum / corners.Length;
    }

    /// <summary>How far the middle (0, 0) is from the line through two corners.</summary>
    private static float EdgeDistance(Vector2 a, Vector2 b)
    {
        Vector2 along = b - a;
        return Mathf.Abs(along.x * a.y - along.y * a.x) / Mathf.Max(along.magnitude, 1e-5f);
    }

    /// <summary>The outline, smaller by a margin that is the same on all sides.</summary>
    private static void Inset(int n, float margin, Vector2[] result)
    {
        for (int i = 0; i < n; i++)
        {
            Vector2 before = Inwards(outer[(i + n - 1) % n], outer[i]), after = Inwards(outer[i], outer[(i + 1) % n]);
            result[i] = outer[i] + (before + after) * (margin / Mathf.Max(1f + Vector2.Dot(before, after), 0.35f));
        }
    }

    /// <summary>Points into the stone, from an edge of its outline (clockwise, seen from above).</summary>
    private static Vector2 Inwards(Vector2 a, Vector2 b)
    {
        Vector2 along = b - a;
        return new Vector2(along.y, -along.x) / Mathf.Max(along.magnitude, 1e-5f);
    }

    private static uint Hash(int x, int y, int k)
    {
        unchecked
        {
            uint h = (uint)x * 374761393u + (uint)y * 668265263u + (uint)k * 2246822519u;
            h = (h ^ (h >> 13)) * 1274126177u;
            h ^= h >> 16;
            h *= 2654435761u;
            return h ^ (h >> 15);
        }
    }

    private static float Part(uint random, int from) => ((random >> from) & 255u) / 255f;
}
