using System;
using UnityEngine;

/// <summary>
/// The waves of the "SimpleMovements/Anime Water" shader, computed on the CPU: for something that floats on them, and to
/// know whether the camera is above or under the surface. The same formulas as AnimeWaterWaves.hlsl, where they are explained:
/// change both together.
/// </summary>
public static class WaterWaves
{
    /// <summary>The wave settings of a water material.</summary>
    public struct Settings
    {
        /// <summary>Metres from the still level to about the highest crests.</summary>
        public float Height;
        /// <summary>Metres from crest to crest of the main swell.</summary>
        public float Length;
        public float Speed;
        /// <summary>0 = round, 1 = like real water, 2 = pointed.</summary>
        public float Sharpness;
        /// <summary>Degrees.</summary>
        public float Direction;
        /// <summary>Waves are smaller in water shallower than this (metres).</summary>
        public float CalmDepth;
        /// <summary>Slow up and down of the whole surface (metres).</summary>
        public float Swell;
        /// <summary>Factor on the chaos of all variations.</summary>
        public float Chaos;
        /// <summary>The waves that overlap: one for every <see cref="WaveKind"/>.</summary>
        public WaveVariation[] Variations;
        /// <summary>What the player's settings leave out: 0 nothing, 1 all but three variations, 2 all but two simple waves, 3 every wave.</summary>
        public int Less;
    }

    private const int Count = WaveVariation.Count;
    private const float TwoPi = 6.2831853f;
    // The four slow movements: 2 pi / their length (as a share of the wave length) in x and z, how quickly they go, where they start.
    private static readonly float[] SlowX = { 2.0422274f, -1.0734194f, -0.8144941f, 0.4923325f }, SlowZ = { 1.1156739f, 1.2013856f, -0.7716718f, -0.5994349f };
    private static readonly float[] SlowSpeed = { 0.31f, 0.23f, 0.19f, 0.13f }, SlowStart = { 0f, 1.9f, 4.2f, 2.7f };
    // How they bend the crests of every variation, and make its waves grow and fade.
    private static readonly float[,] Bend =
    {
        { 0.05f, 0.06f, 0.07f, 0.08f }, { 0.05f, -0.06f, 0.07f, -0.08f }, { -0.05f, 0.06f, 0.07f, -0.08f },
        { 0.05f, 0.06f, -0.07f, -0.08f }, { -0.05f, 0.06f, -0.07f, 0.08f }, { 0.05f, -0.06f, -0.07f, 0.08f }
    };
    private static readonly float[,] Groups =
    {
        { 0.6f, 0.3f, -0.4f, 0.3f }, { -0.3f, 0.6f, 0.3f, 0.4f }, { 0.4f, -0.4f, 0.6f, 0.2f },
        { -0.6f, 0.2f, 0.3f, 0.5f }, { 0.3f, 0.5f, 0.4f, -0.4f }, { 0.5f, -0.5f, 0.3f, -0.3f }
    };
    // The second wave of every variation: its length as a share of the first one's; and where both start.
    private static readonly float[] Ratio = { 0.77f, 0.83f, 0.71f, 0.79f, 0.68f, 0.74f };
    private static readonly float[,] Starts = { { 0f, 2.4f }, { 1.7f, 5.1f }, { 4.1f, 0.6f }, { 2.6f, 3.8f }, { 5.3f, 1.2f }, { 3.3f, 5.9f } };

    /// <summary>Wave length in a body of water of this wave size (0-1): shorter in a small pond.</summary>
    public static float LengthIn(float waveLength, float size) => waveLength * (0.5f + 0.5f * Clamp01(size));

    /// <summary>How many variations are drawn with these player's settings: the first ones that are switched on.</summary>
    public static int Most(int less) => less <= 0 ? Count : less == 1 ? 3 : less == 2 ? 2 : 0;

    private static bool IsOn(in WaveVariation v) => v.enabled && v.height > 1e-4f;

    /// <summary>
    /// The highest a wave can ever get above the still level (metres), in water of this wave size: when all of them meet.
    /// </summary>
    public static float Highest(in Settings s, float size)
    {
        float sum = 0f;
        int left = s.Variations == null ? 0 : Most(s.Less);
        for (int i = 0; i < Count && left > 0; i++)
            if (IsOn(s.Variations[i]))
            {
                sum += s.Variations[i].height * (s.Less < 2 ? 1f : 0.65f);
                left--;
            }
        return s.Height * Math.Max(0f, size) * sum;
    }

    /// <summary>
    /// Where the water point that rests at (x, z) is now, as an offset from there. <paramref name="cell"/>: metres between
    /// the points of the mesh; waves too short to show at that spacing are left out.
    /// </summary>
    public static void Offset(in Settings s, float height, float cell, float x, float z, float time, out float dx, out float dy, out float dz)
    {
        dx = dy = dz = 0f;
        WaveVariation[] all = s.Variations;
        int most = all == null ? 0 : Most(s.Less);
        float length = MathF.Max(0.1f, s.Length), steep = 0f;
        bool pairs = s.Less < 2;
        for (int i = 0, left = most; i < Count && left > 0; i++)
        {
            if (!IsOn(all[i]))
                continue;
            steep += all[i].height * all[i].sharpness * (pairs ? 0.6f + 0.4f / Ratio[i] : 0.65f) / MathF.Max(0.01f, all[i].length);
            left--;
        }
        if (steep <= 0f && most == 0 || height <= 1e-5f)
            return;
        steep *= height * TwoPi / length;
        float round = MathF.Min(s.Sharpness, 0.85f / MathF.Max(steep, 1e-4f)), chaosOfAll = pairs ? s.Chaos : 0f;

        float slow0 = 0f, slow1 = 0f, slow2 = 0f, slow3 = 0f;
        if (chaosOfAll > 0f)
        {
            slow0 = Slow(0, s, length, x, z, time);
            slow1 = Slow(1, s, length, x, z, time);
            slow2 = Slow(2, s, length, x, z, time);
            slow3 = Slow(3, s, length, x, z, time);
        }
        for (int i = 0, left = most; i < Count && left > 0; i++)
        {
            if (!IsOn(all[i]))
                continue;
            left--;
            WaveVariation v = all[i];
            float chaos = Clamp01(v.chaos * chaosOfAll);
            float moved = chaos * length * (Bend[i, 0] * slow0 + Bend[i, 1] * slow1 + Bend[i, 2] * slow2 + Bend[i, 3] * slow3);
            float grown = Math.Min(1f, Math.Max(-1f, Groups[i, 0] * slow0 + Groups[i, 1] * slow1 + Groups[i, 2] * slow2 + Groups[i, 3] * slow3));
            for (int second = 0; second < (pairs ? 2 : 1); second++)
            {
                float l = MathF.Max(0.1f, v.length * length * (second == 0 ? 1f : Ratio[i])), k = TwoPi / l;
                float a = v.height * height * (pairs ? second == 0 ? 0.6f : 0.4f : 0.65f) * Clamp01(l / MathF.Max(1e-4f, cell * 2f) - 1f);
                a *= 1f - 0.4f * chaos * (1f + (second == 0 ? grown : -grown));
                float angle = (s.Direction + v.direction + (pairs ? second == 0 ? 0.5f : -0.5f : 0f) * v.spread) * (MathF.PI / 180f);
                float cx = MathF.Cos(angle), cz = MathF.Sin(angle);
                float phase = k * (cx * x + cz * z + moved) - MathF.Sqrt(9.81f * k) * s.Speed * v.speed * time + Starts[i, second];
                float sideways = a * round * v.sharpness * MathF.Cos(phase);
                dy += a * MathF.Sin(phase);
                dx += cx * sideways;
                dz += cz * sideways;
            }
        }
    }

    /// <summary>
    /// The same waves for the shader, as far as they do not depend on the place (SM_WaveOffset in AnimeWaterWaves.hlsl reads them):
    /// <list type="bullet">
    /// <item>row 0: 1 + how far a point can move with waves 1 m high (just 1: no waves at all), wave length, steepness, sharpness</item>
    /// <item>row 1: speed of the slow movements, chaos of all, chaos of variations 1 and 2; row 2: chaos of variations 3 to 6</item>
    /// <item>rows 3 to 26: for each of the twelve waves its direction x wave number (x, z), how quickly it goes and where it
    /// starts; then its height, sharpness, wave number and 1 / wave number. Height 0 = left out.</item>
    /// </list>
    /// </summary>
    internal static void Prepare(in Settings s, Vector4[] rows, int at)
    {
        Array.Clear(rows, at, 3 + Count * 4);
        WaveVariation[] all = s.Variations;
        int left = all == null ? 0 : Most(s.Less);
        bool pairs = s.Less < 2;
        float length = MathF.Max(0.1f, s.Length), steep = 0f, far = 0f, chaosOfAll = pairs ? s.Chaos : 0f;
        for (int i = 0; i < Count && left > 0; i++)
        {
            if (!IsOn(all[i]))
                continue;
            left--;
            WaveVariation v = all[i];
            steep += v.height * v.sharpness * (pairs ? 0.6f + 0.4f / Ratio[i] : 0.65f) / MathF.Max(0.01f, v.length);
            far += v.height * MathF.Max(1f, s.Sharpness * v.sharpness);
            float chaos = Clamp01(v.chaos * chaosOfAll);
            if (i < 2)
                rows[at + 1][i + 2] = chaos;
            else
                rows[at + 2][i - 2] = chaos;
            for (int second = 0; second < (pairs ? 2 : 1); second++)
            {
                float k = TwoPi / MathF.Max(0.1f, v.length * length * (second == 0 ? 1f : Ratio[i]));
                float angle = (s.Direction + v.direction + (pairs ? second == 0 ? 0.5f : -0.5f : 0f) * v.spread) * (MathF.PI / 180f);
                int row = at + 3 + i * 4 + second * 2;
                rows[row] = new Vector4(MathF.Cos(angle) * k, MathF.Sin(angle) * k, MathF.Sqrt(9.81f * k) * s.Speed * v.speed, Starts[i, second]);
                rows[row + 1] = new Vector4(v.height * (pairs ? second == 0 ? 0.6f : 0.4f : 0.65f), v.sharpness, k, 1f / k);
            }
        }
        rows[at] = new Vector4(1f + far, length, steep * TwoPi / length, s.Sharpness);
        rows[at + 1].x = MathF.Sqrt(9.81f / length) * s.Speed;
        rows[at + 1].y = chaosOfAll;
    }

    private static float Slow(int i, in Settings s, float length, float x, float z, float time) =>
        MathF.Sin((SlowX[i] * x + SlowZ[i] * z) / length - SlowSpeed[i] * MathF.Sqrt(9.81f / length) * s.Speed * time + SlowStart[i]);

    private static float Clamp01(float v) => Math.Min(1f, Math.Max(0f, v));

    /// <summary>How much of their full height the waves have in water of this depth and wave size (0-1).</summary>
    public static float Share(in Settings s, float size, float depth)
    {
        float t = Clamp01(depth / MathF.Max(1e-4f, s.CalmDepth));
        return size * t * t * (3f - 2f * t);
    }

    /// <summary>
    /// Height of the surface above its still level, straight over a world position. <paramref name="size"/>: the wave size
    /// of this water; <paramref name="depth"/>: how deep it is there (metres); <paramref name="cell"/>: metres between the
    /// points of its mesh. <see cref="Settings.Length"/> must be the one for this size (<see cref="LengthIn"/>).
    /// </summary>
    public static float HeightAt(in Settings s, float size, float depth, float cell, float x, float z, float time)
    {
        float height = s.Height * Share(s, size, depth);
        float rx = x, rz = z;
        Offset(s, height, cell, rx, rz, time, out float dx, out float dy, out float dz);
        for (int i = 0; i < 3; i++)
        {
            rx = x - dx;
            rz = z - dz;
            Offset(s, height, cell, rx, rz, time, out dx, out dy, out dz);
        }
        if (s.Less > 2) // no waves at all: it stands still
            return dy;
        float swell = s.Swell * Clamp01(size * 2f);
        return dy + swell * (0.6f * MathF.Sin(time * 0.85f + rx * 0.11f + rz * 0.07f) + 0.4f * MathF.Sin(time * 0.53f - rx * 0.05f + rz * 0.09f));
    }
}
