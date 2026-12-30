// The trees' vertex work, shared by every pass of SimpleMovementsTree.shader: where a tree stands and how the wind moves it.
// A tree comes from one of three places:
//  - _TREE_INDIRECT: the lists of a Tree Field (TreeFieldView); the usual way;
//  - INSTANCING_ON: matrices from the CPU (TreeFieldView.DrawInstances), on devices without compute shaders, and falling leaves;
//  - neither: an ordinary Mesh Renderer, the prefabs the Tree Painter window can make.
//
// TreeGust and TreeMove are TreeBreeze.Gust and TreeBreeze.Move in C#, where they are explained and unit-tested: change
// both together.
#ifndef SIMPLEMOVEMENTS_TREE_INCLUDED
#define SIMPLEMOVEMENTS_TREE_INCLUDED

#include "SimpleMovementsTreeCommon.hlsl"
#include "../../Procedural/World/Weather/Resources/SimpleMovementsWeatherGround.hlsl"

CBUFFER_START(UnityPerMaterial)
    float4 _BaseMap_ST;
    float4 _BaseMap_TexelSize;
    half4 _BaseColor;
    half4 _EmissionColor;
    float4 _TreeGive;       // the top leans (share of the height), branches sway (metres), leaves flutter (metres), how quickly
    half _Cutoff;
    half _BumpScale;
    half _Smoothness;
    half _Metallic;
    half _Translucency;
    half _Variation;
    half _FlipBack;
    float _TreeStyle;       // the way leaves shake: TreeMovement in C#, up to Swirl
CBUFFER_END

TEXTURE2D(_BaseMap);        SAMPLER(sampler_BaseMap);
TEXTURE2D(_BumpMap);        SAMPLER(sampler_BumpMap);
TEXTURE2D(_EmissionMap);    SAMPLER(sampler_EmissionMap);

// The wind, the same for all trees (TreeWind sets it). All zero while there is no Tree Field: then it blows by itself.
float4 _TreeWind;           // xy: which way it blows, z: how hard, w: seconds
float4 _TreeGusts;          // xy: how far the gusts have travelled, z: 2 pi / metres from gust to gust, w: how gusty

// What the player's graphics settings leave out (GameSettings.cs), 0 = nothing. y: trees and leaves, 1 = medium, 2 = low; z: wind,
// 1 = simple, 2 = off. The same for the whole picture, so what is left out costs nothing.
float4 _SMFoliageLess;

bool TreeLow() { return _SMFoliageLess.y > 1.5; }

#if defined(_TREE_INDIRECT)
StructuredBuffer<TreePlaced> _Trees;
StructuredBuffer<TreePicked> _TreeDrawn;
float _TreeListStart;       // where the list of this draw call starts (a whole number)
float _TreeTintScale;       // 1 / how bright the leaves of the kind are: painted ones become as bright as the paint
#elif defined(INSTANCING_ON)
UNITY_INSTANCING_BUFFER_START(TreeInstances)
    UNITY_DEFINE_INSTANCED_PROP(float4, _TreeTint)  // the paint, not sRGB; w: how much
    UNITY_DEFINE_INSTANCED_PROP(float4, _TreeLook)  // fade, random, shake, size (0: no Tree Field drew this)
UNITY_INSTANCING_BUFFER_END(TreeInstances)
float _TreeTintScale;
#endif

struct TreeAttributes
{
    float3 position : POSITION;
    float3 normal : NORMAL;
#if defined(_NORMALMAP)
    float4 tangent : TANGENT;
#endif
    half4 color : COLOR;            // a colour on top of the material's (TreeTint in C#); 128 of 255: none
    float2 uv : TEXCOORD0;
    float4 wind : TEXCOORD1;        // flutter (0: wood), number of the leaf, how far out on the branches, how high up (TreeLevel.Wind)
#if defined(_TREE_INDIRECT)
    uint instance : SV_InstanceID;
#else
    UNITY_VERTEX_INPUT_INSTANCE_ID
#endif
};

struct TreePoint
{
    float3 position;    // world space, moved by the wind
    float3 normal;
    float4 tangent;
    half4 tint;         // the paint; w: how much, 0 on wood
    half vary;          // factor on the brightness, a little different for every tree
    half leaf;          // 1: leaves, 0: wood
    float fade;
};

// ------------------------------------------------------------------ wind

float TreeGust(float2 xz, float4 wind, float4 gusts)
{
    float2 p = (xz - gusts.xy) * gusts.z;
    float n = sin(p.x + 1.7 * sin(p.y * 0.61)) * sin(p.y * 0.83 + 1.3 * sin(p.x * 0.47));
    return wind.z * (1.0 + gusts.w * n);
}

// The way a leaf goes in the wind, for the movements that are more than fluttering. shiver: what that would be.
float3 TreeLeafWay(float3 at, float number, float own, float3 shiver, float4 wind, float2 travelled)
{
    float t = wind.w, quick = t * _TreeGive.w;
    if (_TreeStyle < 0.5) return shiver;
    if (_TreeStyle < 1.5) // shimmer: quick and fine, it comes and goes
    {
        float comes = 0.5 + 0.5 * sin(t * 0.9 + dot(at, float3(0.35, 0.2, 0.41)));
        return (0.2 + 0.5 * comes * comes) * sin(quick * 3.2 * float3(1.0, 1.23, 1.11) + own + float3(0.0, 1.0, 2.1));
    }
    if (_TreeStyle < 2.5) // waves: they travel with the gusts, so nothing jumps when the wind turns
    {
        float2 p = (at.xz - travelled) * (0.18 * _TreeGive.w);
        float a = sin(p.x + 1.3 * sin(p.y * 0.7) + at.y * 0.5), b = sin(p.y + 1.3 * sin(p.x * 0.7) + at.y * 0.5 + 1.0);
        return float3(wind.x * 1.3 * (a + b), 1.1 * (a - b), wind.y * 1.3 * (a + b)) + 0.5 * shiver;
    }
    if (_TreeStyle < 3.5) // hanging: slowly to and fro
    {
        float s = quick * 0.36 + number * 1.6 + dot(at.xz, float2(0.5, 0.4)), swing = sin(s);
        float along = 1.6 + 3.1 * swing, aside = 1.7 * sin(s * 0.73 + 1.3);
        return float3(wind.x * along - wind.y * aside, swing * swing, wind.y * along + wind.x * aside);
    }
    float turned = quick * 0.8 + own; // swirl: small circles
    return float3(1.6 * sin(turned + 1.5707963), 0.55 * sin(turned * 0.5 + 1.0), 1.6 * sin(turned));
}

float3 TreeMove(float3 at, float3 root, float4 part, float random, float size, float shake)
{
    float4 wind = _TreeWind, gusts = _TreeGusts;
    if (gusts.z <= 0.0) // nobody says how the wind blows
    {
        wind = float4(0.769, 0.639, 1.0, _Time.y);
        gusts = float4(wind.xy * (6.0 * _Time.y), 0.14, 0.5);
    }
    bool calm = _SMFoliageLess.z > 1.5, simple = _SMFoliageLess.z > 0.5;
    float3 move = 0.0;
    [branch] if (!calm || shake > 0.0) // without wind only a tree that somebody hits moves
    {
        if (calm) wind.z = 0.0;
        float gust = TreeGust(root.xz, wind, gusts), push = gust / (1.0 + 0.3 * gust), t = wind.w, turn = random * 6.2831853;
        float high = max(0.0, at.y - root.y), tall = part.w * high;
        // The trunk leans over and swings, more towards its top.
        float lean = _TreeGive.x * push * (0.7 + 0.3 * sin(t * 0.93 + turn)) * tall;
        float across = _TreeGive.x * push * 0.25 * sin(t * 0.71 + turn * 1.7) * tall + shake * 0.035 * sin(t * 23.0) * tall;
        // The branches go up and down, not all at once.
        float phase = t * 1.7 + turn + at.x * 0.9 + at.z * 0.77, sway = _TreeGive.y * push * part.z * size;
        lean += sway * (0.4 + 0.4 * sin(phase * 0.83));
        move.xz = wind.xy * lean + float2(-wind.y, wind.x) * across;
        move.y = sway * 0.6 * sin(phase) - 0.5 * dot(move.xz, move.xz) / max(high, 0.5);
        // Leaves shake, each at its own time; one that somebody has hit always shakes this way. Not in simple wind.
        [branch] if (part.x > 0.0 && (!simple || shake > 0.0))
        {
            float own = part.y * 6.2831853 + dot(at, float3(1.9, 2.3, 1.7)), q = t * _TreeGive.w + own;
            float3 shiver = float3(sin(q), 0.7 * sin(q * 1.31 + 1.0), sin(q * 0.87 + 2.1)), way = 0.0;
            [branch] if (!simple)
                way = min(1.0, 0.25 * wind.z + 0.6 * push) * TreeLeafWay(at, part.y, own, shiver, wind, gusts.xy);
            move += _TreeGive.z * part.x * (way + 2.0 * shake * shiver);
        }
    }
    return move;
}

// ------------------------------------------------------------------ the point

half3 TreeLinear(half3 c)
{
#if defined(UNITY_COLORSPACE_GAMMA)
    return c;
#else
    return c * (c * (c * 0.305306011h + 0.682171111h) + 0.012522878h);
#endif
}

TreePoint TreeGet(TreeAttributes input)
{
    TreePoint p;
    float random, size = 1.0, shake = 0.0;
    p.tint = 0.0;
    p.fade = 1.0;
#if defined(_TREE_INDIRECT)
    TreePicked picked = _TreeDrawn[(uint)_TreeListStart + input.instance];
    TreePlaced tree = _Trees[picked.tree];
    float3x4 m = float3x4(tree.x, tree.y, tree.z);
    p.fade = picked.fade;
    p.tint = half4(TreeLinear(half3(tree.tint & 255, (tree.tint >> 8) & 255, (tree.tint >> 16) & 255) * (1.0h / 255.0h)) * _TreeTintScale, (tree.tint >> 24) * (1.0h / 255.0h));
    random = tree.random;
    size = tree.size;
    shake = picked.shake;
#else
    float3x4 m = (float3x4)GetObjectToWorldMatrix();
    random = frac(sin(dot(float2(m._m03, m._m23), float2(12.9898, 78.233))) * 43758.5453);
    #if defined(INSTANCING_ON)
    float4 look = UNITY_ACCESS_INSTANCED_PROP(TreeInstances, _TreeLook);
    if (look.w > 0.0)
    {
        float4 tint = UNITY_ACCESS_INSTANCED_PROP(TreeInstances, _TreeTint);
        p.tint = half4(tint.rgb * _TreeTintScale, tint.w);
        p.fade = look.x;
        random = look.y;
        shake = look.z;
        size = look.w;
    }
    #endif
#endif
    float3 root = float3(m._m03, m._m13, m._m23), at = mul(m, float4(input.position, 1.0));
    p.position = at + TreeMove(at, root, input.wind, random, size, shake);
    // Directions stay at right angles to a surface that is stretched, too.
    float3 x = float3(m._m00, m._m10, m._m20), y = float3(m._m01, m._m11, m._m21), z = float3(m._m02, m._m12, m._m22);
    p.normal = normalize(cross(y, z) * input.normal.x + cross(z, x) * input.normal.y + cross(x, y) * input.normal.z);
#if defined(_NORMALMAP)
    p.tangent = float4(normalize(mul((float3x3)m, input.tangent.xyz)), input.tangent.w);
#else
    p.tangent = 0.0;
#endif
    p.leaf = input.wind.x > 0.05 ? 1.0h : 0.0h;
    p.tint.w *= p.leaf;
    p.vary = (half)(1.0 + _Variation * (random - 0.5));
    return p;
}

// ------------------------------------------------------------------ holes and colours

// Two levels of detail that fade into each other share the pixels between them.
void TreeFade(float4 positionCS, float fade)
{
#if defined(_TREE_FADE) || defined(LOD_FADE_CROSSFADE)
    #if !defined(_TREE_FADE)
    fade = unity_LODFade.x;
    #endif
    float dither = InterleavedGradientNoise(positionCS.xy, 0);
    clip(fade - (fade >= 0.0 ? dither : -dither));
#endif
}

half4 TreeTexture(float2 uv)
{
    half4 texel = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uv) * _BaseColor;
#if defined(_ALPHATEST_ON)
    // The smaller the picture of the texture, the more its holes and leaves run into one grey: without this, crowns would
    // get thinner with every step away from them.
    float2 across = ddx(uv) * _BaseMap_TexelSize.zw, down = ddy(uv) * _BaseMap_TexelSize.zw;
    float level = max(0.0, 0.5 * log2(max(1e-8, max(dot(across, across), dot(down, down)))));
    clip(texel.a * (1.0 + 0.25 * level) - _Cutoff);
#endif
    return texel;
}

// The colour of a vertex, as a factor on the material's (TreeTint.Unpack in C#).
half3 TreeTinted(half4 color)
{
    half3 c = color.rgb * (255.0h / 128.0h);
    return c * c;
}

// Rain makes a tree darker, snow lies on what faces up: on boughs and on the crown. own: a number of the place, so that not everything
// turns white at once. Returns how much snow there is.
half TreeWeather(inout half3 albedo, float3 positionWS, half3 normalWS, half own)
{
    half snow = 0.0h;
    [branch] if (SMW_Leaves())
    {
        float here = SMW_Here(positionWS.xz), wet = saturate(_SMWeatherWetness) * here;
        float caps = _SMSnowCaps * saturate((positionWS.y - _SMSnowLine) / 25.0);
        float much = max(_SMWeatherSnow * here * 1.25, caps);
        snow = (half)(saturate(much * 1.35 - 0.35 * own) * smoothstep(0.75 - 0.75 * much, 1.05 - 0.5 * much, normalWS.y * 0.85 + 0.15 + 0.2 * (own - 0.5)));
        albedo = lerp(albedo * (half)(1.0 - 0.25 * wet), (half3)SMW_SNOW_COLOR, snow * 0.92h);
    }
    return snow;
}

// Painted leaves keep their light and dark places and take the paint's colour.
half3 TreePaint(half3 albedo, half4 tint, half vary)
{
    half light = dot(albedo, half3(0.2126, 0.7152, 0.0722));
    return lerp(albedo, min(1.0h, light * tint.rgb), tint.w) * vary;
}

#endif
