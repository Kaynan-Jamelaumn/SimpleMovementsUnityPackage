using System;
using System.Collections.Generic;

/// <summary>
/// Where the brush puts grass. Every place tufts can go is fixed by the spacing alone (one jittered point per square of
/// a grid over the whole field), so painting over the same ground twice adds nothing, strokes join without seams, and a
/// lighter stroke uses a part of the same places that a heavier one fills up. Pure C#, unit-tested outside Unity (see
/// GrassScatterTests).
/// </summary>
public static class GrassScatter
{
    /// <summary>A place for a tuft.</summary>
    public struct Place
    {
        public float X, Z;
        /// <summary>0..1, evenly spread: a brush of strength s fills the places below s.</summary>
        public float Order;
        /// <summary>The seed of everything random about the tuft here.</summary>
        public uint Seed;
    }

    /// <summary>How far a point may lie from the middle of its square, as a share of the square.</summary>
    private const float Jitter = 0.86f;

    /// <summary>The spacing that gives <paramref name="density"/> tufts per square metre.</summary>
    public static float Spacing(float density) => 1f / (float)Math.Sqrt(GrassMath.Clamp(density, 0.01f, 400f, 4f));

    /// <summary>Adds every place inside the circle to <paramref name="to"/>.</summary>
    public static void Circle(float x, float z, float radius, float density, uint seed, List<Place> to)
    {
        float spacing = Spacing(density);
        int x0 = (int)Math.Floor((x - radius) / spacing), x1 = (int)Math.Floor((x + radius) / spacing);
        int z0 = (int)Math.Floor((z - radius) / spacing), z1 = (int)Math.Floor((z + radius) / spacing);
        float r2 = radius * radius;
        for (int j = z0; j <= z1; j++)
            for (int i = x0; i <= x1; i++)
            {
                Place p = At(i, j, spacing, seed);
                float dx = p.X - x, dz = p.Z - z;
                if (dx * dx + dz * dz <= r2) to.Add(p);
            }
    }

    /// <summary>Adds every place inside the rectangle to <paramref name="to"/> (each place belongs to exactly one of several rectangles side by side).</summary>
    public static void Rectangle(float minX, float minZ, float maxX, float maxZ, float density, uint seed, List<Place> to)
    {
        float spacing = Spacing(density);
        int x0 = (int)Math.Floor(minX / spacing), x1 = (int)Math.Floor(maxX / spacing);
        int z0 = (int)Math.Floor(minZ / spacing), z1 = (int)Math.Floor(maxZ / spacing);
        for (int j = z0; j <= z1; j++)
            for (int i = x0; i <= x1; i++)
            {
                Place p = At(i, j, spacing, seed);
                if (p.X >= minX && p.X < maxX && p.Z >= minZ && p.Z < maxZ) to.Add(p);
            }
    }

    private static Place At(int i, int j, float spacing, uint seed)
    {
        uint h = Hash((uint)i, (uint)j, seed);
        uint state = h;
        float jx = Next(ref state) - 0.5f, jz = Next(ref state) - 0.5f, order = Next(ref state);
        return new Place
        {
            X = (i + 0.5f + jx * Jitter) * spacing,
            Z = (j + 0.5f + jz * Jitter) * spacing,
            Order = order,
            Seed = state
        };
    }

    public static uint Hash(uint a, uint b, uint c)
    {
        uint h = a * 0x9E3779B1u ^ Rotate(b * 0x85EBCA77u, 13) ^ Rotate(c * 0xC2B2AE3Du, 7);
        h ^= h >> 15;
        h *= 0x2C1B3C6Du;
        h ^= h >> 12;
        h *= 0x297A2D39u;
        return h ^ (h >> 15);
    }

    private static uint Rotate(uint v, int by) => (v << by) | (v >> (32 - by));

    /// <summary>The next number of the sequence, 0 (included) to 1 (not included).</summary>
    public static float Next(ref uint state)
    {
        state += 0x9E3779B9u;
        uint h = state;
        h = (h ^ (h >> 16)) * 0x21F0AAADu;
        h = (h ^ (h >> 15)) * 0x735A2D97u;
        h ^= h >> 15;
        return (h >> 8) / 16777216f;
    }

    /// <summary>The strength of a round brush at <paramref name="distance"/> from its middle: full inside, soft over the outer part.</summary>
    /// <param name="softness">0 = a hard edge, 1 = soft from the middle on.</param>
    public static float Brush(float distance, float radius, float softness)
    {
        if (!(radius > 0f) || distance > radius) return 0f;
        softness = GrassMath.Saturate(softness);
        return 1f - GrassMath.SmoothStep(radius * (1f - softness), radius, distance) * (softness > 0f ? 1f : 0f);
    }

    /// <summary>
    /// Soft patches about <paramref name="size"/> metres across: 0 in the bare ones, 1 in the full ones, half and half.
    /// </summary>
    public static float Patches(float x, float z, float size, uint seed)
    {
        float scale = 1f / Math.Max(0.1f, size);
        float n = Smooth(x * scale, z * scale, seed) * 0.7f + Smooth(x * scale * 2.3f, z * scale * 2.3f, seed ^ 0x5bd1e995u) * 0.3f;
        return GrassMath.SmoothStep(0.35f, 0.65f, n);
    }

    /// <summary>
    /// Clouds with clear sky between them: a square of <paramref name="size"/> x <paramref name="size"/> numbers 0..1, row by
    /// row, that repeats without a seam. What a noise texture for the wind and the patches is filled with: about a fifth of
    /// it is clear, and its mean a good quarter, whatever the seed.
    /// </summary>
    public static float[] Clouds(int size, uint seed)
    {
        var clouds = new float[size * size];
        float weight = 1f;
        for (int period = 4; period <= 64 && period <= size; period *= 2, weight *= 0.5f)
            for (int j = 0; j < size; j++)
                for (int i = 0; i < size; i++)
                    clouds[j * size + i] += Smooth((i + 0.5f) * period / size, (j + 0.5f) * period / size, seed + (uint)period, period) * weight;
        double mean = 0, spread = 0;
        foreach (float n in clouds) mean += n;
        mean /= clouds.Length;
        foreach (float n in clouds) spread += (n - mean) * (n - mean);
        spread = Math.Sqrt(spread / clouds.Length) + 1e-9;
        for (int i = 0; i < clouds.Length; i++) clouds[i] = GrassMath.Saturate((float)(0.25 + 0.27 * (clouds[i] - mean) / spread));
        return clouds;
    }

    /// <summary>Random numbers 0..1 on a grid with steps of 1, smoothly joined; repeated every <paramref name="period"/> steps (0: never).</summary>
    private static float Smooth(float x, float z, uint seed, int period = 0)
    {
        int i = (int)Math.Floor(x), j = (int)Math.Floor(z);
        float u = GrassMath.SmoothStep(0f, 1f, x - i), v = GrassMath.SmoothStep(0f, 1f, z - j);
        float a = Corner(i, j, seed, period), b = Corner(i + 1, j, seed, period);
        float c = Corner(i, j + 1, seed, period), d = Corner(i + 1, j + 1, seed, period);
        float low = a + (b - a) * u, high = c + (d - c) * u;
        return low + (high - low) * v;
    }

    private static float Corner(int i, int j, uint seed, int period)
    {
        if (period > 0)
        {
            i = (i % period + period) % period;
            j = (j % period + period) % period;
        }
        uint state = Hash((uint)i, (uint)j, seed);
        return Next(ref state);
    }

    /// <summary>Picks one of the weighted choices for <paramref name="roll"/> (0..1): the index, or -1 when no weight is above 0.</summary>
    public static int Pick(IReadOnlyList<float> weights, float roll)
    {
        float total = 0f;
        for (int i = 0; i < weights.Count; i++) total += Math.Max(0f, weights[i]);
        if (!(total > 0f)) return -1;
        float at = GrassMath.Saturate(roll) * total;
        int last = -1;
        for (int i = 0; i < weights.Count; i++)
        {
            if (!(weights[i] > 0f)) continue;
            last = i;
            at -= weights[i];
            if (at < 0f) return i;
        }
        return last;
    }
}

/// <summary>
/// Which squares of the grid of places (see <see cref="GrassScatter"/>) already hold a tuft: one square holds one, so
/// painting twice over the same ground adds nothing, and painting over thin grass only fills its gaps.
/// </summary>
public sealed class GrassSquares
{
    private readonly HashSet<long> taken = new HashSet<long>();
    private float spacing = 1f;

    /// <summary>Forgets everything; the squares are those of this density from now on.</summary>
    public void Reset(float density)
    {
        taken.Clear();
        spacing = GrassScatter.Spacing(density);
    }

    /// <summary>Takes the square a point lies in. False when it was taken before.</summary>
    public bool Take(float x, float z) => taken.Add(((long)(int)Math.Floor(x / spacing) << 32) | (uint)(int)Math.Floor(z / spacing));
}
