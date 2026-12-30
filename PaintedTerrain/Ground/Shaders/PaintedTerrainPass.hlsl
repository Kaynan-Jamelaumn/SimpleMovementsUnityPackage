#ifndef SIMPLE_MOVEMENTS_PAINTED_TERRAIN_PASS_INCLUDED
#define SIMPLE_MOVEMENTS_PAINTED_TERRAIN_PASS_INCLUDED

// URP's own terrain shader does all the work. Only the way it reads the pictures of the grounds is replaced, so that they do not
// repeat, and grounds that are not painted at a place are not read there at all.

#include "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitInput.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DistanceFog.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/GBufferOutput.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DBuffer.hlsl"
#include "PaintedGround.hlsl"
#include "../../../Procedural/World/Weather/Resources/SimpleMovementsWeatherGround.hlsl"

float _HideRepetition;

// The same for all pictures of a pixel: see PrepareGround.
static half4 groundWeights;   // how much of each layer is painted here
static half4 groundWays;      // how each layer may be varied
static float4 groundPlaces;   // the two places soft ground is taken from (xy, zw)
static half groundMix;        // how much of the second one
static half3 groundArea;      // the colour of the large areas
static half groundWet;        // what the weather left on it: rain
static half groundSnow;       // and snow

/// Any other picture, read as always.
float4 ReadPlain(TEXTURE2D_PARAM(map, samplerMap), float2 uv)
{
    return SAMPLE_TEXTURE2D(map, samplerMap, uv);
}

/// A picture of one of the four grounds.
half4 ReadGround(TEXTURE2D_PARAM(map, samplerMap), float2 uv, uint layer)
{
    float2 dx = ddx(uv), dy = ddy(uv);
    half4 color = 0;
    UNITY_BRANCH
    if (groundWeights[layer] > 0.0)
    {
        half way = groundWays[layer];
        float2 one = uv, two = uv;
        half share = 0;
        if (way < 0.01) // soft
        {
            one = uv + groundPlaces.xy;
            two = uv + groundPlaces.zw;
            share = groundMix;
        }
        else if (way > 1.5) // rows
        {
            float rows = floor(way + 0.5);
            float y = uv.y * rows, row = floor(y), inside = y - row;
            // Between two rows lies bare ground, or a joint. The rows meet there.
            float edge = rows > 5.5 ? 0.02 : 0.06;
            float up = saturate((inside - 1.0 + edge) / edge), down = saturate(1.0 - inside / edge);
            float beside = up > 0.0 ? 1.0 : -1.0;
            float2 mine = GroundRow(row, rows), next = GroundRow(row + beside, rows);
            one = float2(uv.x + mine.y, (mine.x + inside) / rows);
            two = float2(uv.x + next.y, (next.x + inside - beside) / rows);
            share = (half)(0.5 * max(up, down));
        }
        if (share < 0.996)
            color = SAMPLE_TEXTURE2D_GRAD(map, samplerMap, one, dx, dy);
        UNITY_BRANCH
        if (share > 0.004)
            color = lerp(color, SAMPLE_TEXTURE2D_GRAD(map, samplerMap, two, dx, dy), share);
    }
    return color;
}

/// The colour of a ground, with the large areas. Stone changes less than grass and earth.
half4 ReadGroundColor(TEXTURE2D_PARAM(map, samplerMap), float2 uv, uint layer)
{
    half4 color = ReadGround(TEXTURE2D_ARGS(map, samplerMap), uv, layer);
    color.rgb *= lerp(half3(1, 1, 1), groundArea, groundWays[layer] < 0.01 ? 1.0 : 0.55);
    color.rgb = lerp(color.rgb * (1.0h - 0.35h * groundWet), (half3)SMW_SNOW_COLOR, groundSnow);
    return color;
}

/// Works out once what all pictures of this pixel share.
void PrepareGround(float2 terrainUV, float3 positionWS)
{
    float2 uv = (terrainUV * (_Control_TexelSize.zw - 1.0) + 0.5) * _Control_TexelSize.xy;
    groundWeights = ReadPlain(TEXTURE2D_ARGS(_Control, sampler_Control), uv);
    groundWays = half4(_MaskMapRemapScale0.r, _MaskMapRemapScale1.r, _MaskMapRemapScale2.r, _MaskMapRemapScale3.r);
    if (_HideRepetition < 0.5)
        groundWays = 1;
    groundArea = GroundArea(positionWS.xz);

    // Wide patches, each with its own part of the picture. (After "texture repetition" by Inigo Quilez.)
    float area = GroundNoise(positionWS.xz / 24.0 + 5.3) * 7.0;
    float number = floor(area);
    groundPlaces = sin(float4(3.0, 7.0, 3.0, 7.0) * float4(number.xx, number.xx + 1.0) + float4(0.0, 1.0, 0.0, 1.0));
    groundMix = (half)smoothstep(0.25, 0.75, area - number);

    groundWet = groundSnow = 0.0h;
    float3 slope = cross(ddy(positionWS), ddx(positionWS)); // before the branch: it looks at the pixels beside this one
    UNITY_BRANCH
    if (SMW_Leaves())
    {
        float here = SMW_Here(positionWS.xz) * SMW_Open(positionWS, SMW_Slope(slope));
        groundWet = (half)(0.8 * saturate(_SMWeatherWetness) * here);
        groundSnow = (half)SMW_Snow(positionWS, abs(slope.y) * rsqrt(max(dot(slope, slope), 1e-20)), here);
    }
}

#define READ_TERRAIN__Control(map, samplerMap, uv) ReadPlain(TEXTURE2D_ARGS(map, samplerMap), uv)
#define READ_TERRAIN__TerrainNormalmapTexture(map, samplerMap, uv) ReadPlain(TEXTURE2D_ARGS(map, samplerMap), uv)
#define READ_TERRAIN__MainTex(map, samplerMap, uv) ReadPlain(TEXTURE2D_ARGS(map, samplerMap), uv)
#define READ_TERRAIN__MetallicTex(map, samplerMap, uv) ReadPlain(TEXTURE2D_ARGS(map, samplerMap), uv)
#define READ_TERRAIN__Splat0(map, samplerMap, uv) ReadGroundColor(TEXTURE2D_ARGS(map, samplerMap), uv, 0)
#define READ_TERRAIN__Splat1(map, samplerMap, uv) ReadGroundColor(TEXTURE2D_ARGS(map, samplerMap), uv, 1)
#define READ_TERRAIN__Splat2(map, samplerMap, uv) ReadGroundColor(TEXTURE2D_ARGS(map, samplerMap), uv, 2)
#define READ_TERRAIN__Splat3(map, samplerMap, uv) ReadGroundColor(TEXTURE2D_ARGS(map, samplerMap), uv, 3)
#define READ_TERRAIN__Normal0(map, samplerMap, uv) ReadGround(TEXTURE2D_ARGS(map, samplerMap), uv, 0)
#define READ_TERRAIN__Normal1(map, samplerMap, uv) ReadGround(TEXTURE2D_ARGS(map, samplerMap), uv, 1)
#define READ_TERRAIN__Normal2(map, samplerMap, uv) ReadGround(TEXTURE2D_ARGS(map, samplerMap), uv, 2)
#define READ_TERRAIN__Normal3(map, samplerMap, uv) ReadGround(TEXTURE2D_ARGS(map, samplerMap), uv, 3)
#define READ_TERRAIN__Mask0(map, samplerMap, uv) ReadGround(TEXTURE2D_ARGS(map, samplerMap), uv, 0)
#define READ_TERRAIN__Mask1(map, samplerMap, uv) ReadGround(TEXTURE2D_ARGS(map, samplerMap), uv, 1)
#define READ_TERRAIN__Mask2(map, samplerMap, uv) ReadGround(TEXTURE2D_ARGS(map, samplerMap), uv, 2)
#define READ_TERRAIN__Mask3(map, samplerMap, uv) ReadGround(TEXTURE2D_ARGS(map, samplerMap), uv, 3)

#undef SAMPLE_TEXTURE2D
#define SAMPLE_TEXTURE2D(map, samplerMap, uv) READ_TERRAIN_##map(map, samplerMap, uv)
#include "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitPasses.hlsl"

#ifdef TERRAIN_GBUFFER
GBufferFragOutput PaintedFragment(Varyings IN)
{
    PrepareGround(IN.uvMainAndLM.xy, IN.positionWS);
    return SplatmapFragment(IN);
}
#else
void PaintedFragment(
    Varyings IN
    , out half4 outColor : SV_Target0
#ifdef _WRITE_RENDERING_LAYERS
    , out uint outRenderingLayers : SV_Target1
#endif
    )
{
    PrepareGround(IN.uvMainAndLM.xy, IN.positionWS);
#ifdef _WRITE_RENDERING_LAYERS
    SplatmapFragment(IN, outColor, outRenderingLayers);
#else
    SplatmapFragment(IN, outColor);
#endif
}
#endif

#endif
