using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

/// <summary>
/// The shape of the water in one hole: a grid of points over it with the water's depth at each (0 or less = that much of
/// the ground is above the water there). Positions are metres from the water object. Made by <see cref="HoleFill"/>, stored in the
/// scene as a small compressed block (<see cref="Encode"/>), and used for the mesh and for swimming, so what you see is
/// exactly where you swim.
/// </summary>
public sealed class WaterShape
{
    /// <summary>The surface goes on under the bank until the ground is this high above the water (centimetres).</summary>
    public const int Bank = 25;

    /// <summary>Grid points along x and z.</summary>
    public readonly int Width, Length;
    /// <summary>Metres between two grid points.</summary>
    public readonly float Cell;
    /// <summary>Position of the first grid point, in metres from the water object.</summary>
    public readonly float OriginX, OriginZ;
    /// <summary>Depth of the deepest point (metres).</summary>
    public readonly float MaxDepth;
    /// <summary>Surface of the water (square metres).</summary>
    public readonly float Area;

    private readonly short[] depth; // centimetres
    private float[] shore;

    public WaterShape(int width, int length, float cell, float originX, float originZ, short[] depthInCentimetres)
    {
        if (width < 2 || length < 2 || depthInCentimetres == null || depthInCentimetres.Length != width * length || !(cell > 0f))
            throw new ArgumentException("Water shape: the grid does not fit its data.");
        Width = width;
        Length = length;
        Cell = cell;
        OriginX = originX;
        OriginZ = originZ;
        depth = depthInCentimetres;
        int max = 0, wet = 0;
        foreach (short d in depth)
        {
            if (d <= 0)
                continue;
            wet++;
            if (d > max)
                max = d;
        }
        MaxDepth = max * 0.01f;
        Area = wet * cell * cell;
    }

    /// <summary>Depth at a grid point in metres; 0 or less = dry.</summary>
    public float DepthOf(int x, int z) => depth[z * Width + x] * 0.01f;

    /// <summary>Water depth at a position (metres from the water object); 0 where there is no water.</summary>
    public float DepthAt(float x, float z)
    {
        float gx = (x - OriginX) / Cell, gz = (z - OriginZ) / Cell;
        if (!(gx >= 0f) || !(gz >= 0f) || gx > Width - 1 || gz > Length - 1)
            return 0f;
        int ix = Math.Min((int)gx, Width - 2), iz = Math.Min((int)gz, Length - 2);
        float fx = gx - ix, fz = gz - iz;
        int i = iz * Width + ix;
        float a = depth[i] + (depth[i + 1] - depth[i]) * fx;
        float b = depth[i + Width] + (depth[i + Width + 1] - depth[i + Width]) * fx;
        return Math.Max(0f, (a + (b - a) * fz) * 0.01f);
    }

    // ------------------------------------------------------------------------------------------------ distance to the shore

    /// <summary>Distance from every wet grid point to the nearest shore (metres; 0 on dry points).</summary>
    public float[] ShoreDistances()
    {
        if (shore != null)
            return shore;
        const float Far = 1e6f;
        var s = new float[depth.Length];
        for (int z = 0; z < Length; z++)
            for (int x = 0; x < Width; x++)
            {
                int i = z * Width + x;
                if (depth[i] <= 0)
                    continue;
                // Next to the shore: where the waterline cuts the grid lines to the dry neighbours.
                float dx = Math.Min(Cut(i, x > 0 ? i - 1 : -1), Cut(i, x < Width - 1 ? i + 1 : -1));
                float dz = Math.Min(Cut(i, z > 0 ? i - Width : -1), Cut(i, z < Length - 1 ? i + Width : -1));
                if (dx < Far && dz < Far)
                    s[i] = dx * dz / (float)Math.Sqrt(dx * dx + dz * dz + 1e-12f);
                else
                    s[i] = Math.Min(dx, dz);
            }
        // Everywhere else: spreads inwards from there (fast sweeping, four directions, twice).
        for (int pass = 0; pass < 8; pass++)
        {
            bool xUp = (pass & 1) == 0, zUp = (pass & 2) == 0;
            for (int b = 0; b < Length; b++)
            {
                int z = zUp ? b : Length - 1 - b;
                for (int a = 0; a < Width; a++)
                {
                    int x = xUp ? a : Width - 1 - a, i = z * Width + x;
                    if (depth[i] <= 0)
                        continue;
                    float h = Math.Min(x > 0 ? s[i - 1] : Far, x < Width - 1 ? s[i + 1] : Far);
                    float v = Math.Min(z > 0 ? s[i - Width] : Far, z < Length - 1 ? s[i + Width] : Far);
                    float lo = Math.Min(h, v), hi = Math.Max(h, v), d;
                    if (hi - lo >= Cell)
                        d = lo + Cell;
                    else
                        d = 0.5f * (lo + hi + (float)Math.Sqrt(Math.Max(0f, 2f * Cell * Cell - (hi - lo) * (hi - lo))));
                    if (d < s[i])
                        s[i] = d;
                }
            }
        }
        return shore = s;

        float Cut(int wet, int other)
        {
            if (other < 0)
                return Cell;
            if (depth[other] > 0)
                return Far;
            return Cell * depth[wet] / Math.Max(1f, depth[wet] - depth[other]);
        }
    }

    // ------------------------------------------------------------------------------------------------ mesh

    /// <summary>The flat water surface: x, z (metres from the water object), depth and distance to the shore of every corner.</summary>
    public sealed class Surface
    {
        public readonly List<float> X = new List<float>(), Z = new List<float>(), Depth = new List<float>(), Shore = new List<float>();
        /// <summary>The grid point every corner belongs to (z * Width + x).</summary>
        public readonly List<int> Point = new List<int>();
        public readonly List<int> Triangles = new List<int>();
    }

    /// <summary>
    /// The surface as triangles. It goes on a little under the bank, where the ground hides it, so there is never a gap at the
    /// waterline when the water moves. It ends where the ground is <see cref="Bank"/> higher than the water, so it does not
    /// come out behind a wall.
    /// </summary>
    public Surface BuildSurface()
    {
        float[] distance = ShoreDistances();
        var s = new Surface();
        var id = new int[depth.Length];
        for (int z = 0; z < Length - 1; z++)
            for (int x = 0; x < Width - 1; x++)
            {
                int a = z * Width + x, b = a + 1, c = a + Width, d = c + 1;
                bool wa = depth[a] > -Bank, wb = depth[b] > -Bank, wc = depth[c] > -Bank, wd = depth[d] > -Bank;
                if (!wa && !wb && !wc && !wd)
                    continue;
                int ia = Corner(a), ib = Corner(b), ic = Corner(c), id2 = Corner(d);
                // Cut the square so that a single corner on the other side gets its own triangle: a smoother edge.
                bool other = wa != wd && wb == wc || (wa == wd && wb == wc && ((x ^ z) & 1) == 0);
                if (other)
                {
                    Add(ia, ic, ib);
                    Add(ib, ic, id2);
                }
                else
                {
                    Add(ia, ic, id2);
                    Add(ia, id2, ib);
                }
            }
        return s;

        void Add(int a, int b, int c)
        {
            // Pulling the corners in can fold a triangle over in a sharp bend of the bank: it lies under the ground, left out.
            float up = (s.X[c] - s.X[a]) * (s.Z[b] - s.Z[a]) - (s.X[b] - s.X[a]) * (s.Z[c] - s.Z[a]);
            if (up <= Cell * Cell * 1e-4f)
                return;
            s.Triangles.Add(a);
            s.Triangles.Add(b);
            s.Triangles.Add(c);
        }

        int Corner(int i)
        {
            if (id[i] != 0)
                return id[i] - 1;
            int gx = i % Width, gz = i / Width;
            float px = gx, pz = gz;
            if (depth[i] <= -Bank)
            {
                // Too high: pulled towards its neighbours, to where the ground is as high as the bank may be.
                float sx = 0f, sz = 0f;
                int n = 0;
                for (int oz = -1; oz <= 1; oz++)
                    for (int ox = -1; ox <= 1; ox++)
                    {
                        int nx = gx + ox, nz = gz + oz;
                        if (nx < 0 || nz < 0 || nx >= Width || nz >= Length)
                            continue;
                        int w = depth[nz * Width + nx];
                        if (w <= -Bank)
                            continue;
                        float t = Math.Min(1f, (w + Bank) / (float)(w - depth[i]) + 0.05f);
                        sx += nx + (gx - nx) * t;
                        sz += nz + (gz - nz) * t;
                        n++;
                    }
                if (n > 0)
                {
                    px = sx / n;
                    pz = sz / n;
                }
            }
            s.X.Add(OriginX + px * Cell);
            s.Z.Add(OriginZ + pz * Cell);
            s.Depth.Add(Math.Max(0, (int)depth[i]) * 0.01f);
            s.Shore.Add(distance[i]);
            s.Point.Add(i);
            id[i] = s.X.Count;
            return id[i] - 1;
        }
    }

    // ------------------------------------------------------------------------------------------------ storage

    private const byte Version = 1;

    /// <summary>The shape as a small block of bytes (depths in centimetres, compressed).</summary>
    public byte[] Encode()
    {
        using (var memory = new MemoryStream())
        {
            memory.WriteByte(Version);
            using (var zip = new DeflateStream(memory, CompressionLevel.Optimal, true))
            using (var w = new BinaryWriter(zip))
            {
                w.Write(Width);
                w.Write(Length);
                w.Write(Cell);
                w.Write(OriginX);
                w.Write(OriginZ);
                // Differences between neighbours, low and high bytes apart: compresses far better.
                var low = new byte[depth.Length];
                var high = new byte[depth.Length];
                for (int z = 0, i = 0; z < Length; z++)
                    for (int x = 0; x < Width; x++, i++)
                    {
                        int before = x > 0 ? depth[i - 1] : z > 0 ? depth[i - Width] : 0;
                        ushort delta = (ushort)(short)(depth[i] - before);
                        low[i] = (byte)delta;
                        high[i] = (byte)(delta >> 8);
                    }
                w.Write(low);
                w.Write(high);
            }
            return memory.ToArray();
        }
    }

    /// <summary>Reads what <see cref="Encode"/> wrote; null when there is nothing or it is damaged.</summary>
    public static WaterShape Decode(byte[] data)
    {
        if (data == null || data.Length < 2 || data[0] != Version)
            return null;
        try
        {
            using (var memory = new MemoryStream(data, 1, data.Length - 1))
            using (var zip = new DeflateStream(memory, CompressionMode.Decompress))
            using (var r = new BinaryReader(zip))
            {
                int width = r.ReadInt32(), length = r.ReadInt32();
                float cell = r.ReadSingle(), x0 = r.ReadSingle(), z0 = r.ReadSingle();
                if (width < 2 || length < 2 || width > HoleFill.MaxGrid || length > HoleFill.MaxGrid)
                    return null;
                int n = width * length;
                byte[] low = r.ReadBytes(n), high = r.ReadBytes(n);
                if (low.Length != n || high.Length != n)
                    return null;
                var depth = new short[n];
                for (int z = 0, i = 0; z < length; z++)
                    for (int x = 0; x < width; x++, i++)
                    {
                        int before = x > 0 ? depth[i - 1] : z > 0 ? depth[i - width] : 0;
                        depth[i] = (short)(before + (short)(ushort)(low[i] | high[i] << 8));
                    }
                return new WaterShape(width, length, cell, x0, z0, depth);
            }
        }
        catch (Exception e) when (e is IOException || e is InvalidDataException || e is ArgumentException)
        {
            return null;
        }
    }
}
