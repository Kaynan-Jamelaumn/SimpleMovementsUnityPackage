// What the passes of SimpleMovementsCreature.shader share: the numbers of the material, the data in the vertices, the
// lights, and the three draw styles (Documentation/Mob/08-Creatures.md).
//
// The meshes carry everything the styles need, so one material draws every creature:
//   colour      rgb: the paint (sRGB), a: how open to the light the place is
//   texcoord 0  the coordinate the hatching follows: along the coat, around the body (in body lengths)
//   texcoord 1  x: distance to the outline of a feather, lock or scale (in body lengths; an ink line runs where it is 0)
//               y: 4 x size + kind. Size: its longest side in sixteenths of a metre. Kind: -1 thin blade, 0..1 how glossy, 2 a light
#ifndef SIMPLEMOVEMENTS_CREATURE_INCLUDED
#define SIMPLEMOVEMENTS_CREATURE_INCLUDED

CBUFFER_START(UnityPerMaterial)
half4 _BaseColor;
half4 _EmissionColor;
half4 _InkColor;
half4 _ShadeColor;
half4 _RimColor;
half _Facets;
half _Outline;
half _InnerLines;
half _Hatching;
half _Gloss;
half _MinLight;
half _GlowStrength;
CBUFFER_END

struct CreatureAttributes
{
    float4 positionOS : POSITION;
    float3 normalOS : NORMAL;
    half4 color : COLOR;
    float2 hatch : TEXCOORD0;
    float2 code : TEXCOORD1;
};

// ------------------------------------------------------------------ small tools

// Like smoothstep, but may also run downwards (a > b).
half CreatureRamp(half a, half b, half x)
{
    half t = saturate((x - a) / (b - a));
    return t * t * (3.0h - 2.0h * t);
}

half CreatureLine4(half4 at, half4 value, half x) // straight lines through four points
{
    half3 t = saturate((x.xxx - at.xyz) / (at.yzw - at.xyz));
    return value.x + (value.y - value.x) * t.x + (value.z - value.y) * t.y + (value.w - value.z) * t.z;
}

half CreatureLuma(half3 c) { return dot(c, half3(0.3h, 0.6h, 0.1h)); }

float CreatureHash(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }

half CreatureNoise(float2 p) // -1..1, smooth
{
    float2 i = floor(p), f = p - i;
    f = f * f * (3.0 - 2.0 * f);
    float a = CreatureHash(i), b = CreatureHash(i + float2(1, 0)), c = CreatureHash(i + float2(0, 1)), d = CreatureHash(i + float2(1, 1));
    return (half)(lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y) * 2.0 - 1.0);
}

half3 CreaturePaint(half3 color)
{
#if !defined(UNITY_COLORSPACE_GAMMA)
    color = SRGBToLinear(color);
#endif
    return color * _BaseColor.rgb;
}

// Size (metres) and kind out of texcoord 1.
void CreatureDecode(float code, out float size, out half kind)
{
    float s = floor((code + 1.5) * 0.25);
    size = s * 0.0625;
    kind = (half)(code - 4.0 * s);
}

// How many metres one pixel covers at a point on the screen.
float CreatureMetresPerPixel(float4 positionCS)
{
    return 2.0 * abs(positionCS.w) / (abs(UNITY_MATRIX_P._m11) * _ScreenParams.y);
}

// Two levels of detail that fade into each other share the pixels between them.
void CreatureFade(float4 positionCS)
{
#if defined(LOD_FADE_CROSSFADE)
    float dither = InterleavedGradientNoise(positionCS.xy, 0);
    clip(unity_LODFade.x - (unity_LODFade.x >= 0.0 ? dither : -dither));
#endif
}

#endif
