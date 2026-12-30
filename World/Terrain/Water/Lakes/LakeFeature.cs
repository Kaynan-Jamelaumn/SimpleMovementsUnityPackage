using System;
using System.Threading;
using UnityEngine;

/// <summary>
/// One lake or pond: an irregular outline, its own water level, and the bowl it carves into the terrain.
///
/// Radial coordinates used throughout: <c>rho</c> = distance from the center divided by the outline
/// radius in that direction (1 = on the nominal outline), <c>beyond</c> = world distance past the
/// outline (negative inside). Water can only exist where <c>rho &lt; InnerFraction</c>; from there out to
/// <see cref="RimWidth"/> past the outline the terrain is guaranteed to stay above <see cref="Level"/>,
/// which is what makes the shoreline a closed loop no matter what erosion or the surrounding terrain do.
///
/// The outline follows the land: where the ground rises out of the water before the lake has its full size, the shore is there
/// (see <see cref="LakeGenerator"/>). So the lake lies in its hollow, and the ground around it hardly has to be changed.
/// </summary>
public sealed class LakeFeature
{
    public const float InnerFraction = 0.9f;
    private const float MinRimClearance = 0.15f;
    private const float DamSlope = 0.58f; // ~30 degrees: outer face of a rim that had to be raised
    // From so far past the outline on, that rim gets this steep over about so many units.
    private const float BankWidth = 3f, BankSlope = 0.4f, BankFoot = 12f;
    // The shore, where it had to be cut into rising ground: gentle at the water, then up to this steep over about so many units.
    private const float ShoreSlope = 0.6f, ShoreFoot = 5f;
    // How much of the ground's own shape is left where it had to be lowered (of so many units at most), but nothing right at the waterline.
    private const float KeptRelief = 0.12f, MostRelief = 6f;

    public WaterBodyType Type;
    /// <summary>The biome at its centre: its water may look different (<see cref="global::Biome.lakeWater"/>).</summary>
    public Biome Biome;
    public Vector2 Center;
    public float Radius;
    /// <summary>Natural water level of the site (just below the lowest point of its rim).</summary>
    public float Level;
    /// <summary>How deep the water is in the middle, at least.</summary>
    public float BowlDepth;
    public float RimWidth;
    public float DamFadeLength;
    public float Freeboard;
    /// <summary>The shore rises to the full height of the rim over so many units, at least.</summary>
    public float ShoreWidth;
    public float[] HarmonicAmplitude;
    public float[] HarmonicPhase;
    public float BoundRadius;
    public bool HasOutlet;
    public Vector2 OutletPoint;
    public Vector2 OutletDirection;

    // Outline radius all around, in even steps from angle 0; null = only the harmonics.
    private float[] outline;
    private Lazy<float> waterLevel;

    /// <summary>
    /// The level the water actually sits at: <see cref="Level"/>, unless a river that isn't this lake's
    /// own inlet or outlet cuts through its rim lower down - then the lake drains to that river's level
    /// instead of spilling into it (see <see cref="RiverGenerator.ComputeLakeWaterLevel"/>). Computed once
    /// from the global river data, so every chunk agrees on it.
    /// </summary>
    public float WaterLevel => waterLevel != null ? waterLevel.Value : Level;

    public void SetWaterLevelSource(Func<float> compute)
    {
        waterLevel = new Lazy<float>(compute, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <summary>The same shape, for another place.</summary>
    internal LakeFeature Copy() => (LakeFeature)MemberwiseClone();

    /// <summary>Gives the lake an outline: its radius all around, in even steps from angle 0.</summary>
    internal void SetOutline(float[] radii)
    {
        outline = radii;
        float widest = 0f;
        foreach (float r in radii)
            widest = Mathf.Max(widest, r);
        BoundRadius = widest + RimWidth + DamFadeLength;
    }

    public float ShapeRadius(float angle)
    {
        if (outline == null)
            return HarmonicRadius(angle);
        int n = outline.Length;
        float place = angle / (Mathf.PI * 2f) * n;
        int before = Mathf.FloorToInt(place);
        float t = place - before;
        before = ((before % n) + n) % n;
        // A round line along them (a cubic B-spline: it never leaves the range of the values around it), not a polygon.
        float a = outline[(before + n - 1) % n], b = outline[before], c = outline[(before + 1) % n], d = outline[(before + 2) % n], u = 1f - t;
        return (u * u * u * a + (3f * t * t * t - 6f * t * t + 4f) * b + (3f * u * u * u - 6f * u * u + 4f) * c + t * t * t * d) / 6f;
    }

    /// <summary>The radius of its outline, all around on average.</summary>
    internal float MeanRadius
    {
        get
        {
            if (outline == null)
                return Radius;
            float sum = 0f;
            foreach (float r in outline)
                sum += r;
            return sum / outline.Length;
        }
    }

    /// <summary>The radius of the irregular shape a lake has where the land doesn't give it another one.</summary>
    internal float HarmonicRadius(float angle)
    {
        float factor = 1f;
        for (int i = 0; i < HarmonicAmplitude.Length; i++)
            factor += HarmonicAmplitude[i] * Mathf.Cos((i + 2) * angle + HarmonicPhase[i]);
        return Radius * factor;
    }

    public bool TryGetLocal(float x, float y, out float rho, out float beyond) => TryGetLocal(x, y, out rho, out beyond, out _);

    /// <summary>How far a place is from the outline (negative inside), however far away it is: <see cref="TryGetLocal(float, float, out float, out float)"/> only knows what the lake shapes.</summary>
    internal float DistanceFrom(Vector2 place)
    {
        Vector2 from = place - Center;
        return from.magnitude - (from.sqrMagnitude > 1e-6f ? ShapeRadius(Mathf.Atan2(from.y, from.x)) : Radius);
    }

    /// <summary>How far a place is from its waterline (negative in the water).</summary>
    internal float DistanceFromWater(Vector2 place)
    {
        Vector2 from = place - Center;
        return from.magnitude - InnerFraction * (from.sqrMagnitude > 1e-6f ? ShapeRadius(Mathf.Atan2(from.y, from.x)) : Radius);
    }

    /// <param name="shape">The outline's radius in this direction.</param>
    private bool TryGetLocal(float x, float y, out float rho, out float beyond, out float shape)
    {
        rho = float.MaxValue;
        beyond = float.MaxValue;
        shape = 0f;

        float dx = x - Center.x;
        float dy = y - Center.y;
        if (dx > BoundRadius || dx < -BoundRadius || dy > BoundRadius || dy < -BoundRadius)
            return false;

        float r = Mathf.Sqrt(dx * dx + dy * dy);
        if (r > BoundRadius)
            return false;

        shape = r > 0.0001f ? ShapeRadius(Mathf.Atan2(dy, dx)) : Radius;
        rho = r / shape;
        beyond = r - shape;
        return true;
    }

    /// <summary>
    /// The ground with the lake in it: a bowl of <see cref="BowlDepth"/> below the water, a shore that rises gently out of
    /// it, and a rim without gaps (see <see cref="KeepRim"/>). Ground that is in the way is lowered by no more than it has to be.
    /// </summary>
    public float ApplyTo(float x, float y, float height)
    {
        if (!TryGetLocal(x, y, out float rho, out float beyond, out float shape))
            return height;
        float fromWater = beyond + (1f - InnerFraction) * shape, target = Level + (fromWater < 0f ? -DepthAt(-fromWater, shape) : ShoreAt(fromWater));
        if (height > target)
        {
            float relief = ReliefAt(fromWater) * Mathf.Min(height - target, MostRelief);
            // (Of a shallow lake it would leave a moat around dry land.)
            if (fromWater < 0f)
                relief = Mathf.Min(relief, 0.5f * (Level - target));
            float lowered = target + relief;
            // Out at the edge of what belongs to the lake, the land is what it was.
            float fade = beyond <= RimWidth ? 1f : 1f - WaterGenerator.SmoothStep01((beyond - RimWidth) / DamFadeLength);
            height += (Mathf.Min(lowered, height) - height) * fade;
        }
        return ApplyRim(rho, beyond, shape, height, float.PositiveInfinity);
    }

    // How steeply the ground goes through the waterline: up on the one side and down on the other. The mesh only knows the ground at its corners:
    // with a step at the line, or a steep bed beside a gentle shore, the waterline between them would be a zigzag.
    private float Steepness => (MinRimClearance + Freeboard) / ShoreWidth;

    // How deep the bowl is this far from the waterline: it goes down as steeply and as far as the rim rises on the other side of it, then rounds off.
    private float DepthAt(float fromShore, float shape)
    {
        float q = Mathf.Clamp01(1f - fromShore / (InnerFraction * shape)), bowl = BowlDepth * (1f - q * q);
        return Mathf.Max(Mathf.Min(Steepness * Mathf.Min(fromShore, ShoreWidth), 0.8f * BowlDepth),
            Mathf.Lerp(Mathf.Min(Steepness * fromShore, bowl), bowl, WaterGenerator.SmoothStep01(fromShore / (2.5f * ShoreWidth))));
    }

    // How high the shore is this far from the waterline, where it is cut into higher ground.
    private float ShoreAt(float fromWater) => Mathf.Max(Steepness * Mathf.Min(fromWater, ShoreWidth),
        ShoreSlope * fromWater * fromWater / (fromWater + Mathf.Max(ShoreFoot, 2.5f * ShoreWidth)));

    private float ReliefAt(float fromWater)
    {
        float away = Mathf.Min(1f, Mathf.Abs(fromWater) / (2f * ShoreWidth));
        return KeptRelief * away * away;
    }

    /// <summary>
    /// Makes sure, after erosion, that the lake has its shoreline and doesn't leak: raises the terrain wherever it would otherwise dip to/below
    /// the water level between the water zone and <see cref="RimWidth"/> past the outline - i.e. fills any gap in the natural rim with a sill.
    /// Past that, the raised rim falls away as a dam slope that fades back into the untouched terrain. Terrain already higher than
    /// required is never touched - but close to the water the ground goes evenly down through the waterline.
    /// </summary>
    /// <param name="valley">How high the side of a river's valley is here (+infinity: none). The rim doesn't fill it, except right at the shore.</param>
    /// <param name="inWater">The place lies where the lake's water can be.</param>
    public float KeepRim(float x, float y, float height, float valley, out bool inWater)
    {
        if (!TryGetLocal(x, y, out float rho, out float beyond, out float shape))
        {
            inWater = false;
            return height;
        }
        inWater = IsInWaterZone(rho);
        float fromWater = beyond + (1f - InnerFraction) * shape;
        if (inWater)
        {
            // Nothing that erosion has washed in stands out of the water at the shore, and the inner side of a rim goes on below the water.
            if (-fromWater < 2.5f * ShoreWidth)
                height = Mathf.Min(height, WaterLevel - 0.85f * DepthAt(-fromWater, shape));
            return Mathf.Max(height, WaterLevel + 1.3f * Steepness * fromWater * (1f - fromWater / ShoreWidth));
        }
        if (fromWater < 2f * ShoreWidth)
            height = Mathf.Min(height, Level + ShoreAt(fromWater) + ReliefAt(fromWater) * MostRelief);
        return ApplyRim(rho, beyond, shape, height, valley);
    }

    private float ApplyRim(float rho, float beyond, float shape, float height, float valley)
    {
        if (rho < InnerFraction)
            return height;

        // It rises evenly from the waterline.
        float crest = WaterLevel + Steepness * Mathf.Min(ShoreWidth, beyond + (1f - InnerFraction) * shape);
        float required;
        float weight;

        if (beyond <= RimWidth)
        {
            required = crest;
            weight = 1f;
        }
        else
        {
            float d = beyond - RimWidth;
            required = crest - d * DamSlope;
            weight = 1f - WaterGenerator.SmoothStep01(d / DamFadeLength);
        }

        // Land that was too low becomes a bank that falls away softly a little behind the shore, not a plate with an edge around it. Where the side
        // of a river's valley lies lower, it begins right behind the shore.
        float behind = beyond + (1f - InnerFraction) * shape - 1.5f * ShoreWidth, past = Mathf.Min(behind, beyond - BankWidth);
        if (past > 0f)
            required = Mathf.Min(required, crest - BankSlope * past * past / (past + BankFoot));
        if (behind > 0f && valley < required)
            required = Mathf.Max(valley, Mathf.Min(required, crest - DamSlope * behind));

        if (weight <= 0f || height >= required)
            return height;

        return height + (required - height) * weight;
    }

    public bool IsInWaterZone(float rho) => rho < InnerFraction;

    public bool IsInShoreZone(float beyond) => beyond <= RimWidth + DamFadeLength;

    public bool Intersects(Vector2 min, Vector2 max)
    {
        return Center.x + BoundRadius >= min.x && Center.x - BoundRadius <= max.x
            && Center.y + BoundRadius >= min.y && Center.y - BoundRadius <= max.y;
    }
}
