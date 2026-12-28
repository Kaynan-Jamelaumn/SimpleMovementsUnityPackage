#ifndef SIMPLE_MOVEMENTS_PAINTED_GROUND_INCLUDED
#define SIMPLE_MOVEMENTS_PAINTED_GROUND_INCLUDED

// What keeps the painted grounds from looking the same everywhere. The terrain and the stones that stand on it use the same rules,
// and PaintedStones.cs follows them too: a stone must lie exactly over its picture.
//
// How a ground may be varied is written in its terrain layer, in Channel Remapping > Red > Max. (That is the metal of the mask, and no
// painted ground has any.)
//    0         soft ground, such as grass: pictures from different places flow into each other
//    1         as it is, like any other terrain layer
//    2 to 16   the picture has this many rows. No stone lies across two of them, so they can follow each other in any order, each moved
//              sideways by itself.

#if !defined(PAINTED_GROUND_OWN_AREAS)
float _AreaStrength; // how much lighter, darker, warmer and cooler the large areas are
float _AreaSize;     // metres
#endif

float GroundHash(float2 p)
{
    float3 q = frac(float3(p.xyx) * 0.1031);
    q += dot(q, q.yzx + 33.33);
    return frac((q.x + q.y) * q.z);
}

/// Soft noise, 0 to 1.
float GroundNoise(float2 p)
{
    float2 i = floor(p), f = p - i;
    f = f * f * (3.0 - 2.0 * f);
    return lerp(lerp(GroundHash(i), GroundHash(i + float2(1, 0)), f.x), lerp(GroundHash(i + float2(0, 1)), GroundHash(i + float2(1, 1)), f.x), f.y);
}

/// The colour of the large areas at a place in the world (x and z). Multiply the ground with it.
half3 GroundArea(float2 place)
{
    float2 p = float2(place.x * 0.88 - place.y * 0.48, place.x * 0.48 + place.y * 0.88) / max(_AreaSize, 1.0); // turned: no lines along the axes
    float light = GroundNoise(p) * 0.6 + GroundNoise(p * 3.7 + 19.3) * 0.4;
    float warm = GroundNoise(p * 0.6 + 71.7) * 0.65 + GroundNoise(p * 2.3 + 47.1) * 0.35;
    return (half3)(1.0 + _AreaStrength * ((light - 0.5) * 0.62 + (warm - 0.5) * float3(0.36, 0.10, -0.52)));
}

/// Which row of a picture is shown in a row of the ground (x, counted from 0), and how far it is moved sideways (y, as a share of the
/// picture's width). The order only repeats after 89 rows. Whole numbers all the way, so that PaintedStones.cs gets exactly the same.
float2 GroundRow(float row, float rows)
{
    row -= 89.0 * floor((row + 0.5) / 89.0);
    float side = row * 55.0, which = row * 67.0;
    side -= 89.0 * floor((side + 0.5) / 89.0);
    which -= 89.0 * floor((which + 0.5) / 89.0);
    return float2(floor((which * rows + 0.5) / 89.0), side / 89.0);
}

#endif
