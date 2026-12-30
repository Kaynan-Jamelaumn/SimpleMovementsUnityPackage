using System;

/// <summary>
/// The numbers behind the grass's levels of detail: how many tufts are drawn at a distance, how much wider the ones that
/// stay become so the grass still covers the same ground, and when each simpler mesh takes over. Pure C# (no UnityEngine
/// types), unit-tested outside Unity (see GrassMathTests). SimpleMovementsGrassCommon.hlsl holds the same formulas for
/// the GPU: change both together.
/// <para>Distances here are <b>effective metres</b>: metres on a 1080-line screen with a 60 degree field of view, where
/// something one metre wide and one metre away covers <see cref="ReferenceFocal"/> pixels. <see cref="GrassLens"/> turns
/// real distances into them, so a zoomed-in camera or a 4K screen keeps detail farther away and a small picture drops it
/// sooner: what decides is always the size on the screen.</para>
/// </summary>
public static class GrassMath
{
    /// <summary>Pixels per metre at one metre: 1080 lines, 60 degrees (540 / tan 30).</summary>
    public const float ReferenceFocal = 935.3074f;

    /// <summary>Most mesh levels a grass type has.</summary>
    public const int MaxLods = 4;

    /// <summary>A distance no grass is ever at.</summary>
    public const float Never = 1e9f;

    /// <summary>
    /// The last quarter of the tufts still drawn is on its way out, each thinner than the one before it: walking away,
    /// a tuft narrows to nothing instead of vanishing.
    /// </summary>
    public const float Ramp = 0.25f;

    public static float Saturate(float v) => v < 0f ? 0f : v > 1f ? 1f : v;

    public static float SmoothStep(float from, float to, float v)
    {
        if (!(to > from)) return v < from ? 0f : 1f;
        float t = Saturate((v - from) / (to - from));
        return t * t * (3f - 2f * t);
    }

    /// <summary>A finite number in a range, or <paramref name="otherwise"/> for anything that is not a number.</summary>
    public static float Clamp(float v, float min, float max, float otherwise)
    {
        if (float.IsNaN(v) || float.IsInfinity(v)) return otherwise;
        return v < min ? min : v > max ? max : v;
    }

    /// <summary>
    /// The threshold that makes the grass keep the share <paramref name="mean"/> (0..1) of its width. Tufts are ranked
    /// evenly from 0 to 1 inside a cell; <see cref="Presence"/> says how much of a tuft of a given rank is left.
    /// The inverse of <see cref="Mean"/>, exact, and it never falls while the share grows.
    /// </summary>
    public static float Cut(float mean)
    {
        const float full = 1f - Ramp;
        if (!(mean > 0f)) return 0f;
        if (mean <= 1f - 0.5f * Ramp) return mean / (1f - 0.5f * Ramp);
        float q = 1f - Ramp * Math.Min(mean, 1f);
        return (q - (float)Math.Sqrt(Math.Max(0f, q * q - full * full))) / (full * full);
    }

    /// <summary>How much of its width a tuft of <paramref name="rank"/> (0..1) keeps under <paramref name="cut"/>.</summary>
    public static float Presence(float rank, float cut) => cut <= 0f ? 0f : Saturate((cut - rank) / (Ramp * cut));

    /// <summary>The average of <see cref="Presence"/> over all ranks: the share of the grass's width that is drawn.</summary>
    public static float Mean(float cut)
    {
        const float full = 1f - Ramp;
        if (!(cut > 0f)) return 0f;
        if (cut <= 1f) return cut * (1f - 0.5f * Ramp);
        if (cut >= 1f / full) return 1f;
        return (2f - 1f / cut - cut * full * full) / (2f * Ramp);
    }

    /// <summary>How many of <paramref name="count"/> ranked tufts have anything left under <paramref name="cut"/>: always the first ones.</summary>
    public static int Kept(int count, float cut)
    {
        if (count <= 0 || !(cut > 0f)) return 0;
        if (cut >= 1f) return count;
        // One spare for the rounding: the GPU decides each tuft for itself.
        return Math.Min(count, (int)(cut * count) + 1);
    }

    /// <summary>The rank of tuft <paramref name="index"/> of <paramref name="count"/>.</summary>
    public static float Rank(int index, int count) => (index + 0.5f) / Math.Max(1, count);
}

/// <summary>Turns a camera's real distances into the grass's effective ones (see <see cref="GrassMath"/>).</summary>
public readonly struct GrassLens
{
    /// <summary>Effective distance = distance x Scale + Constant (an orthographic camera shows everything as from one distance).</summary>
    public readonly float Scale, Constant;

    public GrassLens(float scale, float constant)
    {
        Scale = scale;
        Constant = constant;
    }

    /// <param name="pixelHeight">Lines the camera really renders (render scale included).</param>
    /// <param name="verticalFov">Degrees.</param>
    /// <param name="detail">1 = as made; 0.5 drops detail at half the distance.</param>
    public static GrassLens Perspective(float pixelHeight, float verticalFov, float detail)
    {
        double lines = GrassMath.Clamp(pixelHeight, 16f, 32768f, 1080f);
        double half = GrassMath.Clamp(verticalFov, 1f, 179f, 60f) * Math.PI / 360.0;
        double focal = lines * 0.5 / Math.Tan(half);
        return new GrassLens((float)(GrassMath.ReferenceFocal / (focal * Detail(detail))), 0f);
    }

    /// <param name="halfHeight">The orthographic size: half the height of the view, metres.</param>
    public static GrassLens Orthographic(float pixelHeight, float halfHeight, float detail)
    {
        double lines = GrassMath.Clamp(pixelHeight, 16f, 32768f, 1080f);
        double pixelsPerMetre = lines / (2.0 * GrassMath.Clamp(halfHeight, 1e-3f, 1e6f, 5f));
        return new GrassLens(0f, (float)(GrassMath.ReferenceFocal / (pixelsPerMetre * Detail(detail))));
    }

    /// <summary>
    /// From a projection matrix (which also knows of physical cameras and changed ones): <paramref name="m11"/> is its
    /// second row's second number.
    /// </summary>
    public static GrassLens FromProjection(float pixelHeight, float m11, bool orthographic, float detail)
    {
        float half = 1f / Math.Max(1e-6f, Math.Abs(GrassMath.Clamp(m11, -1e6f, 1e6f, 1f)));
        return orthographic ? Orthographic(pixelHeight, half, detail)
            : Perspective(pixelHeight, (float)(Math.Atan(half) * 360.0 / Math.PI), detail);
    }

    private static double Detail(float detail) => GrassMath.Clamp(detail, 0.05f, 20f, 1f);

    public float Effective(float distance) => distance * Scale + Constant;

    /// <summary>How far away, in real metres, the effective distance <paramref name="effective"/> is reached.</summary>
    public float RealDistance(float effective)
    {
        if (Scale > 0f) return Math.Max(0f, (effective - Constant) / Scale);
        return effective > Constant ? GrassMath.Never : 0f;
    }
}

/// <summary>
/// One grass type's levels of detail in effective metres, checked and ready to use: where each mesh hands over, where
/// thinning starts, where the grass and its shadows end.
/// </summary>
public sealed class GrassLodProfile
{
    /// <summary>Meshes in use (1 to <see cref="GrassMath.MaxLods"/>).</summary>
    public int LodCount { get; private set; } = 1;
    /// <summary>Distance at which mesh i hands over to mesh i + 1 (<see cref="GrassMath.Never"/> when there is none).</summary>
    public readonly float[] Switch = { GrassMath.Never, GrassMath.Never, GrassMath.Never };
    /// <summary>Distance at which mesh i starts turning into the shape of mesh i + 1.</summary>
    public readonly float[] MorphStart = { GrassMath.Never, GrassMath.Never, GrassMath.Never };
    /// <summary>Past this, fewer and wider tufts: a blade's width on the screen stays the same from here on.</summary>
    public float ThinStart { get; private set; } = 30f;
    /// <summary>The smallest share of the tufts kept by thinning (the fade at the end goes below it).</summary>
    public float MinDensity { get; private set; } = 0.1f;
    public float FadeStart { get; private set; } = 75f;
    public float FadeEnd { get; private set; } = 100f;
    /// <summary>Shadows shrink from <see cref="ShadowStart"/> and are gone at <see cref="ShadowEnd"/> (0 = no shadows).</summary>
    public float ShadowStart { get; private set; }
    public float ShadowEnd { get; private set; }

    /// <summary>Smallest gap between two hand-over distances, metres.</summary>
    public const float MinGap = 0.25f;

    /// <param name="lodCount">Meshes the type has.</param>
    /// <param name="switches">Hand-over distances (one fewer than meshes; missing or bad ones are filled in).</param>
    /// <param name="morphBand">Share of each hand-over distance used to change shape (0.05 to 0.9).</param>
    public void Set(int lodCount, float[] switches, float morphBand, float thinStart, float minDensity,
        float maxDistance, float fadeBand, float shadowDistance)
    {
        LodCount = Math.Max(1, Math.Min(GrassMath.MaxLods, lodCount));
        morphBand = GrassMath.Clamp(morphBand, 0.05f, 0.9f, 0.3f);
        float before = 0f;
        for (int i = 0; i < Switch.Length; i++)
        {
            if (i >= LodCount - 1)
            {
                Switch[i] = MorphStart[i] = GrassMath.Never;
                continue;
            }
            float wanted = switches != null && i < switches.Length ? switches[i] : float.NaN;
            wanted = GrassMath.Clamp(wanted, 0f, GrassMath.Never, 6f * (1 << i));
            Switch[i] = Math.Max(before + MinGap, wanted);
            // Never starts before this mesh is in use: a tuft arriving at a level always arrives in that level's own shape.
            MorphStart[i] = Math.Max(before, Switch[i] * (1f - morphBand));
            before = Switch[i];
        }
        ThinStart = GrassMath.Clamp(thinStart, 0.5f, GrassMath.Never, 30f);
        MinDensity = GrassMath.Clamp(minDensity, 0.01f, 1f, 0.1f);
        FadeEnd = GrassMath.Clamp(maxDistance, 1f, 100000f, 100f);
        FadeStart = FadeEnd * (1f - GrassMath.Clamp(fadeBand, 0.02f, 1f, 0.25f));
        ShadowEnd = GrassMath.Clamp(shadowDistance, 0f, FadeEnd, 0f);
        ShadowStart = ShadowEnd * 0.75f;
    }

    /// <summary>The mesh for a tuft at <paramref name="e"/>, and how far it has turned into the next one's shape (0..1).</summary>
    public int Lod(float e, out float morph)
    {
        int lod = 0;
        while (lod < LodCount - 1 && e >= Switch[lod]) lod++;
        morph = lod < LodCount - 1 ? GrassMath.Saturate((e - MorphStart[lod]) / Math.Max(1e-4f, Switch[lod] - MorphStart[lod])) : 0f;
        return lod;
    }

    /// <summary>The share of tufts whose combined width still covers the ground (1 near the camera), before the fade at the end.</summary>
    public float Density(float e) => Math.Max(MinDensity, Math.Min(1f, ThinStart / Math.Max(e, 1e-3f)));

    /// <summary>1, falling to 0 at the end of the grass.</summary>
    public float Fade(float e) => 1f - GrassMath.SmoothStep(FadeStart, FadeEnd, e);

    /// <summary>Which ranks are drawn at <paramref name="e"/> (see <see cref="GrassMath.Presence"/>). Never grows with the distance.</summary>
    public float Cut(float e) => GrassMath.Cut(Density(e) * Fade(e));

    /// <summary>How much wider the blades that are left are drawn.</summary>
    public float Widen(float e) => 1f / Density(e);

    /// <summary>
    /// How much farther from its middle a tuft's blades stand: fewer tufts are farther apart, so each one spreads over the
    /// ground of the ones that are gone and the gaps between them stay as small as they were.
    /// </summary>
    public float Spread(float e) => Math.Min(MaxSpread, (float)Math.Sqrt(1.0 / Density(e)));

    /// <summary>Largest <see cref="Spread"/>.</summary>
    public const float MaxSpread = 2f;

    /// <summary>1 near the camera, 0 from <see cref="ShadowEnd"/> on: how tall a tuft is in the shadow map.</summary>
    public float Shadow(float e) => ShadowEnd > 0f ? 1f - GrassMath.SmoothStep(ShadowStart, ShadowEnd, e) : 0f;
}
