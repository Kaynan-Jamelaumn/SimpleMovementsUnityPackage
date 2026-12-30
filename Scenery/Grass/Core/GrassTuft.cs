using System;
using System.Collections.Generic;

/// <summary>One tuft of grass, in its field's space (metres). Pure C#.</summary>
public struct GrassTuft
{
    public float X, Y, Z;
    /// <summary>Turn around the vertical, radians.</summary>
    public float Yaw;
    /// <summary>Factors on the type's own size (0 to <see cref="GrassPacking.MaxScale"/>).</summary>
    public float Height, Width;
    /// <summary>The ground's normal under the tuft (its Y is worked out): the roots follow the slope.</summary>
    public float NormalX, NormalZ;
    /// <summary>Colour factors, 1 = the type's own colour (0 to <see cref="GrassPacking.MaxTint"/>).</summary>
    public float R, G, B;
    /// <summary>0..1, different for every tuft: varies its wind and colour.</summary>
    public float Random;

    public static GrassTuft At(float x, float y, float z) => new GrassTuft
    {
        X = x, Y = y, Z = z, Height = 1f, Width = 1f, R = 1f, G = 1f, B = 1f
    };
}

/// <summary>A square of ground and the tufts of one type on it: a run of the tile's packed list.</summary>
[Serializable]
public struct GrassCell
{
    /// <summary>Position in the field's grid, in cells of <see cref="GrassPacking.CellSize"/> metres.</summary>
    public int x, z;
    /// <summary>Index in the field's list of grass types.</summary>
    public int type;
    /// <summary>First tuft and number of tufts in the tile's packed list.</summary>
    public int start, count;
    /// <summary>Lowest root and the height range the packed heights cover, metres.</summary>
    public float minY, rangeY;
    /// <summary>Largest height and width factor in the cell (for its bounds).</summary>
    public float top, wide;
}

/// <summary>
/// Tufts packed into 16 bytes (four uints), relative to their cell:
/// <code>
/// 0: x 16 | z 16                                    position in the cell, 0.12 mm steps
/// 1: y 16 | yaw 8 | height 8                        y over the cell's own height range
/// 2: normal x 8 | normal z 8 | width 8 | random 8
/// 3: red 8 | green 8 | blue 8 | free 8
/// </code>
/// SimpleMovementsGrassCommon.hlsl unpacks the same layout on the GPU: change both together. Pure C#, unit-tested.
/// </summary>
public static class GrassPacking
{
    /// <summary>Side of a cell, metres. Small enough to cull tightly near the camera, large enough to walk through quickly.</summary>
    public const float CellSize = 8f;
    /// <summary>Uints per tuft.</summary>
    public const int Stride = 4;
    /// <summary>Largest height and width factor.</summary>
    public const float MaxScale = 255f / 64f;
    /// <summary>Largest colour factor.</summary>
    public const float MaxTint = 255f / 128f;
    /// <summary>Largest number of tufts one cell holds of one type.</summary>
    public const int MaxPerCell = 65535;

    private const float TwoPi = 6.2831855f;

    public static int CellOf(float v) => (int)Math.Floor(v / CellSize);

    /// <summary>The height range of a cell, on a coarse grid of heights so that editing a cell rarely moves the others' steps.</summary>
    public static void HeightRange(float min, float max, out float minY, out float rangeY)
    {
        minY = (float)Math.Floor(min * 4f) / 4f;
        rangeY = Math.Max(0.25f, (float)Math.Ceiling((max - minY) * 4f) / 4f);
    }

    public static void Pack(in GrassTuft t, in GrassCell cell, uint[] to, int at)
    {
        float originX = cell.x * CellSize, originZ = cell.z * CellSize;
        uint x = Unorm((t.X - originX) / CellSize, 65535f);
        uint z = Unorm((t.Z - originZ) / CellSize, 65535f);
        uint y = Unorm((t.Y - cell.minY) / Math.Max(1e-4f, cell.rangeY), 65535f);
        float turn = t.Yaw / TwoPi;
        turn -= (float)Math.Floor(turn);
        uint yaw = (uint)Math.Round((double)turn * 256.0) & 255u;
        to[at] = x | (z << 16);
        to[at + 1] = y | (yaw << 16) | (Byte(t.Height * 64f) << 24);
        to[at + 2] = Snorm(t.NormalX) | (Snorm(t.NormalZ) << 8) | (Byte(t.Width * 64f) << 16) | (Unorm(t.Random, 255f) << 24);
        to[at + 3] = Byte(t.R * 128f) | (Byte(t.G * 128f) << 8) | (Byte(t.B * 128f) << 16);
    }

    public static GrassTuft Unpack(uint[] from, int at, in GrassCell cell)
    {
        uint a = from[at], b = from[at + 1], c = from[at + 2], d = from[at + 3];
        return new GrassTuft
        {
            X = cell.x * CellSize + (a & 0xffff) / 65535f * CellSize,
            Z = cell.z * CellSize + (a >> 16) / 65535f * CellSize,
            Y = cell.minY + (b & 0xffff) / 65535f * cell.rangeY,
            Yaw = ((b >> 16) & 255) / 256f * TwoPi,
            Height = (b >> 24) / 64f,
            NormalX = FromSnorm(c & 255),
            NormalZ = FromSnorm((c >> 8) & 255),
            Width = ((c >> 16) & 255) / 64f,
            Random = (c >> 24) / 255f,
            R = (d & 255) / 128f,
            G = ((d >> 8) & 255) / 128f,
            B = ((d >> 16) & 255) / 128f
        };
    }

    private static uint Unorm(float v, float max)
    {
        if (!(v > 0f)) return 0; // not a number too
        return v >= 1f ? (uint)max : (uint)Math.Round(v * (double)max);
    }

    private static uint Byte(float v)
    {
        if (!(v > 0f)) return 0;
        return v >= 255f ? 255u : (uint)Math.Round((double)v);
    }

    private static uint Snorm(float v)
    {
        if (float.IsNaN(v)) v = 0f;
        v = v < -1f ? -1f : v > 1f ? 1f : v;
        return (uint)(int)Math.Round(v * 127.0) & 255u;
    }

    private static float FromSnorm(uint v) => Math.Max(-1f, (sbyte)(byte)v / 127f);
}

/// <summary>
/// The order of a cell's tufts. Thinning draws only the first part of the list, so every first part must be spread evenly
/// over the cell: the tufts are sorted along a Z-shaped curve through the cell (neighbours in the list are neighbours on
/// the ground), then dealt out in bit-reversed order (first one from each half, then one from each quarter...).
/// </summary>
public static class GrassOrder
{
    /// <summary>The place of a point along the curve; x and z are 16 bits each.</summary>
    public static uint Morton(uint x, uint z) => Spread(x) | (Spread(z) << 1);

    private static uint Spread(uint v)
    {
        v &= 0xffff;
        v = (v | (v << 8)) & 0x00ff00ff;
        v = (v | (v << 4)) & 0x0f0f0f0f;
        v = (v | (v << 2)) & 0x33333333;
        return (v | (v << 1)) & 0x55555555;
    }

    public static uint ReverseBits(uint v)
    {
        v = ((v >> 1) & 0x55555555) | ((v & 0x55555555) << 1);
        v = ((v >> 2) & 0x33333333) | ((v & 0x33333333) << 2);
        v = ((v >> 4) & 0x0f0f0f0f) | ((v & 0x0f0f0f0f) << 4);
        v = ((v >> 8) & 0x00ff00ff) | ((v & 0x00ff00ff) << 8);
        return (v >> 16) | (v << 16);
    }

    /// <summary>
    /// Deals out 0..count-1 so that every first part is spread evenly: result[i] is the i-th to take. Works for any count.
    /// </summary>
    public static int[] Deal(int count)
    {
        var order = new int[Math.Max(0, count)];
        if (count <= 0) return order;
        int bits = 0;
        while ((1 << bits) < count) bits++;
        int at = 0;
        for (uint i = 0; i < 1u << bits; i++)
        {
            uint j = bits == 0 ? 0 : ReverseBits(i) >> (32 - bits);
            if (j < count) order[at++] = (int)j;
        }
        return order;
    }

    // Working memory of Sort, per thread.
    [ThreadStatic] private static uint[] keys;
    [ThreadStatic] private static GrassTuft[] source;

    /// <summary>Puts a cell's tufts in drawing order.</summary>
    public static void Sort(List<GrassTuft> tufts, int cellX, int cellZ)
    {
        int n = tufts.Count;
        if (n < 2) return;
        if (keys == null || keys.Length < n)
        {
            keys = new uint[n + n / 4];
            source = new GrassTuft[keys.Length];
        }
        uint[] along = keys;
        GrassTuft[] from = source;
        float originX = cellX * GrassPacking.CellSize, originZ = cellZ * GrassPacking.CellSize;
        for (int i = 0; i < n; i++)
        {
            GrassTuft t = tufts[i];
            from[i] = t;
            along[i] = Morton(Grid(t.X - originX), Grid(t.Z - originZ));
        }
        Array.Sort(along, from, 0, n);
        // Dealt out as Deal does.
        int bits = 0;
        while ((1 << bits) < n) bits++;
        int at = 0;
        for (uint i = 0; at < n; i++)
        {
            uint j = ReverseBits(i) >> (32 - bits);
            if (j < n) tufts[at++] = from[j];
        }
    }

    private static uint Grid(float v)
    {
        v /= GrassPacking.CellSize;
        return !(v > 0f) ? 0u : v >= 1f ? 65535u : (uint)(v * 65535f);
    }
}
