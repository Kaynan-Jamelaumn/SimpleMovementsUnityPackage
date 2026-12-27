using System;

/// <summary>
/// The wind of a grass material (the _Wind... numbers of SimpleMovementsGrass.shader) and how far it can carry a blade: a
/// tuft must still count as in view while the wind leans it into the picture. <see cref="Bend"/> is what GrassBend in
/// SimpleMovementsGrass.hlsl does: change both together. Pure C#, unit-tested outside Unity (see GrassMathTests).
/// </summary>
public struct GrassWind
{
    /// <summary>Which way blades lean, and how far in a gust of 1.</summary>
    public float LeanX, LeanZ;
    public float Strength;
    /// <summary>Below this much of the noise (0..1) blades lean the other way.</summary>
    public float Calm;
    /// <summary>How much of the wind reaches the tip.</summary>
    public float Gradient;
    /// <summary>0: blades keep their length and come down as they lean. 1: they stretch and rise.</summary>
    public float Stretch;
    /// <summary>Difference between blades, 0..1.</summary>
    public float Uneven;
    /// <summary>Size of the quick shiver, metres.</summary>
    public float Flutter;

    /// <summary>
    /// The box a point of a blade can be moved in, metres in world space. <paramref name="factor"/>: the weather's own
    /// strength, 1 = as the material says.
    /// </summary>
    public void Reach(float factor, out float lowX, out float lowY, out float lowZ, out float highX, out float highY, out float highZ)
    {
        float most = Sane(Strength) * GrassMath.Saturate(Sane(Gradient)) * (1f + 0.5f * Math.Abs(Sane(Uneven)));
        float a = Blow(0f, factor) * most, b = Blow(1f, factor) * most;
        float low = Math.Min(0f, Math.Min(a, b)), high = Math.Max(0f, Math.Max(a, b));
        float shiver = Math.Abs(Sane(Flutter)) * 1.35f;
        float x = Sane(LeanX), z = Sane(LeanZ), up = GrassMath.Saturate(Sane(Stretch));
        lowX = Math.Min(x * low, x * high) - shiver;
        highX = Math.Max(x * low, x * high) + shiver;
        lowZ = Math.Min(z * low, z * high) - shiver;
        highZ = Math.Max(z * low, z * high) + shiver;
        lowY = up * low;
        highY = up * high;
    }

    /// <summary>The largest of these movements in any direction, metres.</summary>
    public float Farthest(float factor)
    {
        Reach(factor, out float x0, out float y0, out float z0, out float x1, out float y1, out float z1);
        return Math.Max(Math.Max(Math.Max(-x0, x1), Math.Max(-y0, y1)), Math.Max(-z0, z1));
    }

    /// <summary>What the wind adds to a point of a blade.</summary>
    /// <param name="noise">The wind's noise at the tuft, 0..1.</param>
    /// <param name="height">Metres above the blade's root.</param>
    /// <param name="up">0 at the root, 1 at the tip.</param>
    /// <param name="blade">A number for the blade, 0..1.</param>
    public void Bend(float noise, float factor, float height, float up, float blade, float time, out float x, out float y, out float z)
    {
        float gust = Blow(noise, factor) * Strength;
        float push = gust * GrassMath.Saturate(up * Gradient) * (1f + (blade - 0.5f) * Uneven);
        float asideX = LeanX * push, asideZ = LeanZ * push;
        float tall = Math.Max(height, 1e-3f), keep = tall / (float)Math.Sqrt(tall * tall + asideX * asideX + asideZ * asideZ);
        float share = keep + (1f - keep) * Stretch;
        x = asideX * share;
        z = asideZ * share;
        float down = Math.Min(height, 0f) + Math.Max(height, 0f) * keep - height;
        y = down + (push - down) * Stretch;
        float shiver = (float)Math.Sin(time * (9f + 5f * blade) + blade * 43f) * Flutter * (0.35f + GrassMath.Saturate(gust)) * up * up;
        float length = Math.Max(1e-3f, (float)Math.Sqrt(LeanX * LeanX + LeanZ * LeanZ));
        x -= LeanZ / length * shiver;
        z += LeanX / length * shiver;
    }

    /// <summary>Stormy weather makes the gusts stronger, not the leaning back between them.</summary>
    private float Blow(float noise, float factor)
    {
        float push = noise - Sane(Calm);
        return push * (push > 0f ? Sane(factor) : Math.Min(Sane(factor), 1f));
    }

    private static float Sane(float v) => GrassMath.Clamp(v, -100f, 100f, 0f);
}
