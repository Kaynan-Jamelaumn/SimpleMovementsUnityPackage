// The drawing of "SimpleMovements/Anime Water" (see AnimeWater.shader).
#ifndef SIMPLEMOVEMENTS_ANIME_WATER_INCLUDED
#define SIMPLEMOVEMENTS_ANIME_WATER_INCLUDED

TEXTURE2D(_RippleMap);   SAMPLER(sampler_RippleMap);
TEXTURE2D(_NetMap);      SAMPLER(sampler_NetMap);
TEXTURE2D(_FoamMap);     SAMPLER(sampler_FoamMap);
TEXTURE2D(_CausticsMap); SAMPLER(sampler_CausticsMap);

CBUFFER_START(UnityPerMaterial)
    half4 _ShallowColor;
    half4 _DeepColor;
    half4 _NetColor;
    half4 _FoamColor;
    half4 _SkyColor;
    half4 _UnderwaterColor;
    float _Anime;
    float _DeepAt;
    float _ClearTo;
    float _Refraction;
    SM_WAVE_SETTINGS
    float _WaveLength;
    float _WaveFade;
    float _Swell;
    float _Variety;
    float _VarietySize;
    float _WindStreaks;
    float _RippleSize;
    float _RippleStrength;
    float _DriftSpeed;
    float _NetSize;
    float _NetStrength;
    float _NetThickness;
    float _NetStyle;
    float _NetPatches;
    float _NetDeep;
    float _NetFar;
    float _FoamSize;
    float _FoamWidth;
    float _FoamLines;
    float _FoamSpeed;
    float _ObjectFoam;
    float _CrestFoam;
    float _RapidsFoam;
    float _CausticsSize;
    float _CausticsStrength;
    float _CausticsDepth;
    float _SkyReflection;
    float _Reflection;
    float _Glints;
    float _Smoothness;
    float _Flow;
    float _FlowSpeed;
    float _UnderwaterRange;
    float _LightBeams;
    float _BeamShadows;
    float _DepthLight;
    float _UnderwaterWobble;
    float _Specks;
    float _Bubbles;
    float _TessSpacing;
CBUFFER_END

#include "AnimeWaterWaves.hlsl"
#include "../../../Procedural/World/Weather/Resources/SimpleMovementsWeatherGround.hlsl"

struct Attributes
{
    float4 positionOS : POSITION;
    float4 color : COLOR;       // generated terrain water: r = depth / 10 m, g = water type (1 = river ... 1.25 = waterfall), b = 0. Meshes without colours read white. With basin: b = 0.99 x how much of this water is missing (another one shows below it), a = share of the waves
    float2 current : TEXCOORD1; // rivers: direction x speed (world x, z)
    float4 basin : TEXCOORD2;   // WaterBasin, and generated terrain water with this look: depth (m), distance to the shore (m), wave size, metres between its points + 64 x its place in the wave table. 0 on other meshes
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct Varyings
{
    float4 positionCS : SV_POSITION;
    float3 positionWS : TEXCOORD0;
    float4 rest : TEXCOORD1;    // x and z of the still water, depth (m), distance to the shore (m)
    float4 extra : TEXCOORD2;   // current (x, z), wave size, 1 where the mesh knows its depth (2 + its place in the wave table: also where it is deep)
    float4 more : TEXCOORD3;    // fog, how much it falls (0-1; below 0: no river of the generated terrain), wave length (m), 0 calm ... 1 lively place
    float4 shape : TEXCOORD4;   // slope of the waves (see SM_WaveOffset), and their height
    float2 cover : TEXCOORD5;   // 1 = this water covers all below it, less where it goes over into another water; height of the still water
    UNITY_VERTEX_INPUT_INSTANCE_ID
    UNITY_VERTEX_OUTPUT_STEREO
};

// ---------------------------------------------------------------------------------------------- waves

// How big the waves are on the generated terrain's water types (vertex colour g).
float TypeWaveSize(float type)
{
    float t = type * 4.0;
    if (t < 1.5) return 1.0;   // ocean
    if (t < 2.5) return 0.6;   // lake
    if (t < 3.5) return 0.3;   // pond
    if (t < 4.5) return 0.15;  // river
    return 0.0;                // waterfall
}

// How much the generated terrain's water falls. -1: it is no river.
float FallOf(float type) { return type > 0.99 ? saturate((type - 1.0) * 4.0) : -1.0; }

// What a mesh knows about the water at one of its points.
struct WaterPoint
{
    float depth, shore, size, known, fall, waveLength;
    float share; // how much of its waves there is here: 0 where another water with other waves begins, so that there is no gap between them
    float cell; // metres between the points here
    float slot; // place in the wave table, 0 = none
    float cover; // see Varyings
};

WaterPoint ReadPoint(Attributes input, float3 positionWS)
{
    WaterPoint p = (WaterPoint)0;
    p.depth = p.shore = 1000.0;
    p.size = p.share = p.cover = 1.0;
    p.waveLength = _WaveLength;
    p.fall = -1.0;
    p.cell = 0.01 * distance(positionWS, _WorldSpaceCameraPos); // the generated terrain's water has bigger squares far away
    if (input.basin.z > 0.0)
    {
        p.slot = floor(input.basin.w / 64.0);
        p.depth = input.basin.x;
        p.shore = input.basin.y;
        p.size = input.basin.z;
        p.share = input.color.a;
        p.cell = max(p.cell, input.basin.w - p.slot * 64.0);
        p.waveLength = SM_WaveLengthIn(_WaveLength, p.size);
        p.known = 2.0 + p.slot;
        p.cover = 1.0;
        if (input.color.b < 0.995) // not made by hand
        {
            p.cover = saturate(1.0 - input.color.b / 0.99);
            p.fall = FallOf(input.color.g);
        }
    }
    else if (input.color.b < 0.5)
    {
        p.depth = input.color.r * 10.0;
        p.shore = p.depth * 2.0;
        p.size = TypeWaveSize(input.color.g);
        p.cell = max(p.cell, 1.0);
        p.known = 1.0;
        p.fall = FallOf(input.color.g);
    }
    else
        p.cell = max(p.cell, length(float3(UNITY_MATRIX_M._m00, UNITY_MATRIX_M._m10, UNITY_MATRIX_M._m20))); // a Unity Plane: squares of 1 m x its scale
    return p;
}

// Is this place further outside the picture than so many metres?
bool OutOfSight(float3 positionWS, float room)
{
    float4x4 m = UNITY_MATRIX_VP;
    float4 p = mul(m, float4(positionWS, 1.0));
    float4 inside = p.w + float4(p.x, -p.x, p.y, -p.y); // below 0: beyond the left, right, lower and upper side
    float4 metres = float4(length(m[3].xyz + m[0].xyz), length(m[3].xyz - m[0].xyz), length(m[3].xyz + m[1].xyz), length(m[3].xyz - m[1].xyz));
    return any(inside < -room * metres);
}

// How far outside the picture a point of a basin may lie and still belong to something in sight: its triangles are that big, and the
// waves carry it that far. Water that is not in the wave table: not known.
float Room(WaterPoint p, float height)
{
    int row = SM_WaveRow(p.slot);
    return row < 0 ? 1e6 : (_SMWaveTable[max(row, 0)].x - 1.0) * _WaveHeight * height + _Swell * p.size * 2.0 + p.cell * 2.0 + 0.5;
}

// Puts a point of the still water onto the waves.
Varyings OnTheWaves(Attributes input, float3 positionWS, WaterPoint p)
{
    Varyings output = (Varyings)0;
    UNITY_TRANSFER_INSTANCE_ID(input, output);
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

    // The water is calm at the shore, so the waves never climb the bank or uncover the bottom.
    float height = p.size * p.share * smoothstep(0.0, _WaveFade, p.depth);
    float2 rest = positionWS.xz;
    float still = positionWS.y;
    float3 slope = 0.0, wave = 0.0;
    float gust = 0.5;
    // Behind the camera and beside the picture nobody sees the waves: that is most of a big lake.
    [branch] if (!OutOfSight(positionWS, Room(p, height)))
    {
        wave = SM_WaveOffset(rest, _Time.y, _WaveHeight * height, p.waveLength, p.cell, p.slot, slope, gust);
        positionWS += wave;
        positionWS.y += SM_Swell(rest, _Time.y, _Swell * p.share * saturate(p.size * 2.0));
    }

    output.positionWS = positionWS;
    output.positionCS = TransformWorldToHClip(positionWS);
    output.rest = float4(rest, p.depth, p.shore);
    output.extra = float4(input.current, height, p.known);
    output.more = float4(ComputeFogFactor(output.positionCS.z), p.fall, p.waveLength, gust);
    output.shape = float4(slope, wave.y);
    output.cover = float2(p.cover, still);
    return output;
}

Varyings WaterVert(Attributes input)
{
    UNITY_SETUP_INSTANCE_ID(input);
    float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
    return OnTheWaves(input, positionWS, ReadPoint(input, positionWS));
}

// ---------------------------------------------------------------------------------------------- helpers

// The player's graphics settings (Settings > Graphics > Water Quality). They are the same for the whole picture, so what is left
// out costs nothing.
bool High() { return _SMWaterLess.x < 0.5; }    // everything
bool Low() { return _SMWaterLess.x > 1.5; }     // only the colours, one layer of ripples, foam at the shore and the glints

// A soft step that becomes a clean cartoon edge the closer the look is to anime.
half Crisp(half value, half edge, half softness)
{
    half w = max(softness * (1.0 - 0.94 * (half)_Anime), fwidth(value) * 0.7 + 0.001);
    return smoothstep(edge - w, edge + w, value);
}

// The URP asset's "Depth Texture" and "Opaque Texture" may be off: then a tiny stand-in texture is bound.
bool HasSceneDepth() { return _CameraDepthTexture_TexelSize.z > 32.0 && _SMWaterScene.x > -0.5; }
bool HasSceneColor() { return _CameraOpaqueTexture_TexelSize.z > 32.0 && _SMWaterScene.y > -0.5; }

// World position of what is behind the water on this pixel.
float3 SceneBehind(float2 screenUV)
{
    float depth = SampleSceneDepth(screenUV);
    #if !UNITY_REVERSED_Z
    depth = lerp(UNITY_NEAR_CLIP_VALUE, 1.0, depth);
    #endif
    return ComputeWorldSpacePosition(screenUV, depth, UNITY_MATRIX_I_VP);
}

float EyeDepth(float3 positionWS) { return -TransformWorldToView(positionWS).z; }

float2 Turn(float2 p) { return float2(p.x * 0.8 - p.y * 0.6, p.x * 0.6 + p.y * 0.8); }
float2 TurnBack(float2 p) { return float2(p.x * 0.8 + p.y * 0.6, p.y * 0.8 - p.x * 0.6); }

// ---- large areas: four soft random numbers (0-1) for every place, so that wide water does not look the same everywhere
float4 AreaCorner(float2 cell)
{
    float4 p = frac(cell.xyxy * float4(0.1031, 0.1030, 0.0973, 0.1099));
    p += dot(p, p.wzxy + 33.33);
    return frac((p.xxyz + p.yzzw) * p.zywx);
}

float4 AreaNoise(float2 p)
{
    float2 cell = floor(p), f = p - cell;
    f = f * f * f * (f * (f * 6.0 - 15.0) + 10.0);
    return lerp(lerp(AreaCorner(cell), AreaCorner(cell + float2(1, 0)), f.x), lerp(AreaCorner(cell + float2(0, 1)), AreaCorner(cell + float2(1, 1)), f.x), f.y);
}

// x: lighter and darker water, y: where the light net shows, z: calm (0) and lively (1) water, w: wider and narrower foam.
// Gusts run over the water with the wind, faster than all the rest. bent: moves the patterns about, so nobody sees that they repeat.
float4 Areas(float2 p, float2 wind, out float2 bent)
{
    p /= _VarietySize;
    wind /= _VarietySize;
    float4 a = AreaNoise(p - wind * 0.35), b = AreaNoise(Turn(p) * 2.3 + 5.2 + wind.yx * 0.25);
    bent = (float2(a.w, a.x) - 0.5) * 1.4 + (b.wy - 0.5) * 0.6;
    a = saturate((a * 0.65 + b * 0.35 - 0.5) * 1.7 + 0.5);
    [branch] if (High())
        a.z = lerp(a.z, AreaNoise(TurnBack(p) * 1.4 - TurnBack(wind) * 4.0 + 9.1).z, 0.55);
    return a;
}

// The water sways: every place drifts to and fro in its own way (metres, up to about 1 for size 1), so nothing slides past like a carpet.
float2 Sway(float2 p, float size, float time)
{
    p /= size;
    float4 s = sin(p.x * float4(1.37, -0.83, 2.21, 0.47) + p.y * float4(0.71, 1.63, -1.19, -2.03) + time * float4(0.23, -0.31, 0.43, 0.17) + float4(0.0, 1.9, 4.2, 2.7));
    return float2(dot(s, float4(0.50, 0.38, -0.22, 0.26)), dot(s, float4(-0.34, 0.46, 0.27, 0.36))) * size * 0.1;
}

// Slope of the small ripples: two copies of the map that drift in different directions. Far away a larger one, so the water does
// not turn into a smooth sheet there, and a finer one close to the camera. ways: how far (x) and how close (y) it is, 0-1.
half2 RippleSlope(float2 p, float2 drift, float2 other, half2 ways)
{
    half2 slope = UnpackNormal(SAMPLE_TEXTURE2D(_RippleMap, sampler_RippleMap, (p - drift) / _RippleSize)).xy;
    [branch] if (!Low())
    {
        half3 b = UnpackNormal(SAMPLE_TEXTURE2D(_RippleMap, sampler_RippleMap, Turn(p - other) / (_RippleSize * 0.53)));
        slope += (half2)TurnBack(b.xy) * 0.6;
    }
    [branch] if (High())
    {
        half2 c = UnpackNormal(SAMPLE_TEXTURE2D(_RippleMap, sampler_RippleMap, TurnBack(p - drift * 1.8) / (_RippleSize * 4.7))).xy;
        half2 d = UnpackNormal(SAMPLE_TEXTURE2D(_RippleMap, sampler_RippleMap, TurnBack(p + other * 0.7) / (_RippleSize * 0.19))).xy;
        slope = slope * (1.0 - 0.7 * ways.x) + (half2)Turn(c) * (1.8 * ways.x) + (half2)Turn(d) * (0.45 * ways.y);
    }
    return slope;
}

half FoamPattern(float2 p) { return SAMPLE_TEXTURE2D(_FoamMap, sampler_FoamMap, p / _FoamSize).r; }

#if defined(_FLOW)
// The same drawn out along the current (metres): foam and light in a river are streaks, not dots.
half FoamStreaks(float2 p, float2 along)
{
    half a = FoamPattern(p);
    [branch] if (High())
        a = saturate(((a + FoamPattern(p + along) + FoamPattern(p - along) + FoamPattern(p + along * 2.0)) * 0.25 - 0.5) * 1.6 + 0.5);
    return a;
}

// White water on water made by hand: the bubbles of the foam map, large and small ones, drawn out along the current into long torn streaks. across and down:
// how p changes from pixel to pixel (it is only drawn where there is white water, and there the graphics card can't tell by itself).
half TornStreaks(float2 p, float2 along, float reach, float2 across, float2 down)
{
    float size = _FoamSize * 2.7;
    float2 q = Turn(p) / size, turned = Turn(along) * (reach * 0.1667 / size), qx = Turn(across) / size, qy = Turn(down) / size;
    half large = 0.0;
    [unroll] for (int i = -3; i <= 3; i++)
        large += SAMPLE_TEXTURE2D_GRAD(_FoamMap, sampler_FoamMap, q + turned * i, qx, qy).r;
    large *= 0.1429;
    [branch] if (!Low())
    {
        size = _FoamSize * 1.13;
        half small = 0.0;
        [unroll] for (int k = -2; k <= 2; k++)
            small += SAMPLE_TEXTURE2D_GRAD(_FoamMap, sampler_FoamMap, (p + along * (reach * 0.11 * k)) / size, across / size, down / size).r;
        large = large * 0.6 + small * 0.08;
    }
    return saturate((large - 0.546) * 2.6 + 0.5);
}

half NetStreaks(float2 p, float2 along)
{
    half net = 0.0;
    [branch] if (!Low())
    {
        net = SAMPLE_TEXTURE2D(_NetMap, sampler_NetMap, p / _NetSize).r;
        [branch] if (High())
            net = (net + SAMPLE_TEXTURE2D(_NetMap, sampler_NetMap, (p + along) / _NetSize).r + SAMPLE_TEXTURE2D(_NetMap, sampler_NetMap, (p - along) / _NetSize).r) * 0.4333;
    }
    return net;
}
#endif

// The streaks of falling and fast water, on the sheet of water itself: x = metres across the current, y = seconds the water has been on its
// way (2.4 m forward in a second), and the way down counts too. So nothing is squeezed or smeared where it is steep, and the streaks run over the
// edge, down and on in one piece: long and fast on a fall, short and slower on level water. They are the slopes of the ripple map, drawn out.
// at: the still water. atX, atY: how that changes from pixel to pixel. dir: a fixed direction, a pattern that turns with the current would tear.
// close: 1 in front of the camera ... 0 far away. Returns large streaks (x), smaller and faster ones (y), the light on them (z), and where the
// water is rough and where it is calm (w, that drifts along a little slower).
half4 SheetStreaks(float3 at, float3 atX, float3 atY, float2 dir, float time, half close)
{
    float3 side = float3(-dir.y, 0.0, dir.x), way = float3(dir.x * 0.42, -0.05, dir.y * 0.42);
    float2 p = float2(dot(at, side), dot(at, way)), px = float2(dot(atX, side), dot(atX, way)), py = float2(dot(atY, side), dot(atY, way));
    half4 sheet = 0.0;
    float2 size = rcp(float2(_FoamSize * 2.1, 5.5));
    sheet.x = UnpackNormal(SAMPLE_TEXTURE2D_GRAD(_RippleMap, sampler_RippleMap, p * size - float2(0.0, frac(time * size.y * 1.2)), px * size, py * size)).x;
    size = rcp(float2(_FoamSize * 9.0, 18.0));
    sheet.w = UnpackNormal(SAMPLE_TEXTURE2D_GRAD(_RippleMap, sampler_RippleMap, p * size + float2(0.4, 0.2 - frac(time * size.y)), px * size, py * size)).x;
    [branch] if (!Low())
    {
        size = rcp(float2(_FoamSize * 0.9, 2.9));
        sheet.y = UnpackNormal(SAMPLE_TEXTURE2D_GRAD(_RippleMap, sampler_RippleMap, p * size + float2(0.37, 0.61 - frac(time * size.y * 1.5)), px * size, py * size)).x;
    }
    [branch] if (High())
    {
        size = rcp(float2(_FoamSize * 0.42, 1.7));
        half2 fine = UnpackNormal(SAMPLE_TEXTURE2D_GRAD(_RippleMap, sampler_RippleMap, p * size + float2(0.71, 0.13 - frac(time * size.y * 1.8)), px * size, py * size)).xy;
        sheet.z = fine.x + fine.y * 0.35;
        [branch] if (close > 0.6) // bubbles (drawn out: short ones would go on by half their own length from one frame to the next, which flickers)
        {
            size = rcp(float2(_FoamSize * 0.27, 1.4));
            half bubbles = SAMPLE_TEXTURE2D_GRAD(_FoamMap, sampler_FoamMap, p * size + float2(0.23, 0.53 - frac(time * size.y * 1.2)), px * size, py * size).r;
            sheet.z += (bubbles - 0.54) * saturate(close * 2.5 - 1.5) * 0.4;
        }
    }
    return sheet;
}

// A net of light lines that swims slowly and keeps changing its shape.
half LightNet(float2 p, float2 drift, half2 wobble)
{
    half net = 0.0;
    [branch] if (!Low())
    {
        net = SAMPLE_TEXTURE2D(_NetMap, sampler_NetMap, (p - drift * 0.5) / _NetSize + wobble * 0.05).r;
        [branch] if (High()) // the second net makes the lines of the first swell, thin out and break
            net += (SAMPLE_TEXTURE2D(_NetMap, sampler_NetMap, Turn(p + drift * 0.4) / (_NetSize * 1.7) - wobble * 0.04).r - 0.42) * 0.45;
    }
    return net;
}

// One size of the painted net: step 0 as set, 1 twice as large, 2 four times ... Every size is turned its own way.
half NetOfSize(float2 p, float2 drift, half2 wobble, float step, float2 across, float2 down)
{
    float2 turn;
    sincos(step * 0.93, turn.y, turn.x);
    float2x2 grow = float2x2(turn.x, -turn.y, turn.y, turn.x) * rcp(_NetSize * exp2(step));
    half net = SAMPLE_TEXTURE2D_GRAD(_NetMap, sampler_NetMap, mul(grow, p - drift * 0.5) + step * 0.37 + wobble * 0.05, mul(grow, across), mul(grow, down)).r;
    [branch] if (High()) // makes the lines swell, thin out and break, and close again elsewhere
    {
        grow = mul(grow, float2x2(0.47, -0.35, 0.35, 0.47));
        net += (SAMPLE_TEXTURE2D_GRAD(_NetMap, sampler_NetMap, mul(grow, p + drift * 0.4) - wobble * 0.04, mul(grow, across), mul(grow, down)).r - 0.42) * 0.45;
    }
    return net;
}

// The painted net on the whole water. Its meshes grow with the distance, so that from far away it stays a drawing and does not
// become a small pattern that repeats.
half WideNet(float2 p, float2 drift, half2 wobble, float seenFrom)
{
    half net = 0.0;
    [branch] if (!Low())
    {
        float2 across = ddx(p), down = ddy(p);
        float size = max(0.0, log2(max(seenFrom, 0.1) / (_NetSize * 3.5))), step = floor(size), next = size - step;
        half near = NetOfSize(p, drift, wobble, step, across, down), far = NetOfSize(p, drift, wobble, step + 1.0, across, down);
        net = max(near - (half)(next * next) * 0.8, far - (half)((1.0 - next) * (1.0 - next)) * 0.8); // the lines of one get thin while those of the other grow
    }
    return net;
}

// Light bent by the waves and gathered on the ground.
half Caustics(float2 p, float2 drift, float blurred)
{
    half a = SAMPLE_TEXTURE2D_BIAS(_CausticsMap, sampler_CausticsMap, (p - drift * 0.7) / _CausticsSize, blurred).r;
    half b = a * 0.8;
    [branch] if (High())
        b = SAMPLE_TEXTURE2D_BIAS(_CausticsMap, sampler_CausticsMap, Turn(p + drift * 0.5) / (_CausticsSize * 1.27), blurred).r;
    return min(a, b) * 1.7 + a * b;
}

// ---------------------------------------------------------------------------------------------- water

half4 WaterFrag(Varyings input, FRONT_FACE_TYPE face : FRONT_FACE_SEMANTIC) : SV_Target
{
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

    float3 positionWS = input.positionWS;
    float2 rest = input.rest.xy;
    float time = _Time.y;
    float2 screenUV = GetNormalizedScreenSpaceUV(input.positionCS);
    float3 viewDir = GetWorldSpaceNormalizeViewDir(positionWS);
    float eyeDepth = max(0.01, EyeDepth(positionWS));
    bool below = !IS_FRONT_VFACE(face, true, false) && viewDir.y < 0.0;

    // ---- surface shape: the waves (in High computed again per pixel, smoother than the mesh) and the ripples on them
    float pixel = max(length(ddx(rest)), length(ddy(rest)));
    float3 waveSlope = input.shape.xyz;
    float waveHeight = input.shape.w, gust = input.more.w;
    [branch] if (High())
        waveHeight = SM_WaveOffset(rest, time, _WaveHeight * input.extra.z, input.more.z, pixel, input.extra.w - 2.0, waveSlope, gust).y;
    float2 windDir;
    sincos(radians(_WaveDirection), windDir.y, windDir.x);
    float2 wind = windDir * (_DriftSpeed * time);
    float2 bent0 = 0.0;
    float4 areas = 0.5;
    [branch] if (!Low())
        areas = Areas(rest, wind, bent0);
    bool everywhere = _NetStyle < 0.5;                 // the drawn look: a crisp net on all the water, clear colours
    float clouds = _Variety * (everywhere ? 0.35 : 1.0);
    half2 far = (half2)float2(saturate(eyeDepth * 0.014 - 0.15) * (everywhere ? 0.4 : 1.0), saturate(1.15 - eyeDepth * 0.045));
    float2 sway = Sway(rest, _NetSize * 1.3, time);
    float2 uneven = rest + sway + bent0 * (_RippleSize * 0.8 * _Variety); // so the ripples do not stand in rows
    #if defined(_FLOW)
    // Rivers: two copies of every pattern run downstream half a cycle apart and cross-fade, so they never stretch.
    // Not at the same moment everywhere: that would look like a pulse.
    float2 current = input.extra.xy * _FlowSpeed;
    float speed = length(current);
    float2 along = current / max(0.2, speed);
    float2 cycle = frac(time * 0.4 + areas.w * 2.0 + float2(0.0, 0.5));
    float2 drift0 = current * (cycle.x * 2.5) + wind * 0.3;
    float2 drift1 = current * (cycle.y * 2.5) + wind * 0.3 + 3.7;
    half mixed = (half)abs(1.0 - 2.0 * cycle.x);
    half2 ripple = lerp(RippleSlope(uneven, drift0, drift0 * 0.6, far), RippleSlope(uneven, drift1, drift1 * 0.6, far), mixed) * (half)(1.0 + 0.35 * saturate(speed * 0.4));
    half2 wobble = ripple;
    float2 streak = along * (_FoamSize * 0.13 * min(speed, 2.5)), lines = along * (_NetSize * 0.09 * saturate(speed));
    half pattern = lerp(FoamStreaks(rest - drift0 + wobble * 0.10, streak), FoamStreaks(rest - drift1 + wobble * 0.10, streak), mixed);
    half net = lerp(NetStreaks(rest - drift0 + wobble * 0.5, lines), NetStreaks(rest - drift1 + wobble * 0.5, lines), mixed);
    #else
    float speed = 0.0;
    float2 along = input.extra.xy / max(0.2, length(input.extra.xy)); // (for falls)
    half2 ripple = RippleSlope(uneven, wind, float2(-wind.y, wind.x) * 0.6 - wind * 0.25, far);
    half2 wobble = ripple;
    half pattern = FoamPattern(rest + sway * 0.6 - wind * 0.35 + wobble * 0.12);
    half net;
    [branch] if (everywhere)
        net = WideNet(rest + sway + bent0 * (_NetSize * 0.5 * _Variety), wind, wobble, eyeDepth * rsqrt(clamp(abs(viewDir.y) * 1.6, 0.06, 1.0))); // at a flat angle it looks smaller too
    else
        net = LightNet(rest + sway + bent0 * (_NetSize * 0.8 * _Variety), wind, wobble);
    #endif

    // Long smooth streaks along the wind, here and there.
    half slick = 0.0;
    [branch] if (High() && _WindStreaks > 0.001)
    {
        float2 q = rest - wind * 0.35;
        q = float2(dot(q, windDir), dot(q, float2(-windDir.y, windDir.x))) + bent0 * (_VarietySize * 0.10);
        float4 s = AreaNoise(q / (_VarietySize * float2(1.3, 0.11)));
        float4 finer = AreaNoise(q / (_VarietySize * float2(0.31, 0.045)) + 17.3); // (torn edges: one smooth step alone looks like a sheet of glass)
        slick = (half)(smoothstep(0.50, 1.0, s.x * 0.72 + finer.x * 0.36) * smoothstep(0.35, 0.65, areas.w) * _WindStreaks);
    }

    half netStrength = (half)(_NetStrength * saturate(eyeDepth * 0.7 - 0.1)); // not right in front of the lens
    half netEdge = lerp(1.0, 0.5, (half)_NetThickness);
    half quiet = everywhere ? (half)rcp(1.0 + eyeDepth * eyeDepth * 0.00008) : 1.0h; // the drawing gets quieter with the distance: 1 near, 0.25 at 200 m
    if (everywhere)
        netEdge += (half)(_Variety * (0.45 - areas.y) * 0.45 - 0.10 * clamp(waveHeight / max(0.02, _WaveHeight), -1.0, 1.0) + 0.08 * (1.0 - quiet)); // broader lines here than there, and on the crests
    else
    {
        netStrength *= (half)rcp(1.0 + eyeDepth * eyeDepth / (_NetFar * _NetFar));
        netEdge += (half)(_NetPatches * (1.0 - smoothstep(0.36, 0.78, areas.y)) * 0.75); // its lines get thin and end where it shows no longer
    }
    half lively = (half)lerp(1.0, lerp(0.4, 1.6, areas.z), _Variety) * (1.0 - 0.75 * slick);
    half detail = (half)(_RippleStrength * lerp(0.65, 1.35, gust)) * lively * (half)rcp(1.0 + eyeDepth * 0.012);
    waveSlope.xy *= lerp(1.0, 0.55 + 0.8 * areas.z, _Variety);
    // Rain: rings run out where the drops hit, close by; farther away the surface is only rough.
    float2 rings = 0.0;
    [branch] if (_SMWeatherRain > 0.01 && !below && eyeDepth < 60.0)
    {
        float hits = saturate(_SMWeatherRain * 1.6) * SMW_Here(positionWS.xz) * SMW_Open(positionWS + float3(0.0, 0.5, 0.0), 0.0);
        [branch] if (hits > 0.01)
            rings = SMW_RainRings(positionWS.xz, time) * (hits * 0.3 * rcp(1.0 + eyeDepth * eyeDepth * 0.006));
        ripple += (half2)(rings * 2.0);
    }
    float3 normal = SM_WaveNormal(waveSlope + float3(ripple * detail * 0.55, 0.0));
    float3 smoothNormal = SM_WaveNormal(waveSlope + float3(ripple * detail * 0.18, 0.0));
    half falls = (half)saturate(input.more.y);
    // The plane of the still water: level, but a slope where a river runs downhill. Light and sky go by it, and how much water lies below
    // the surface: straight down there would be none on a slope that is seen from below.
    float3 still = float3(rest.x, input.cover.y, rest.y), plane = cross(ddy(still), ddx(still));
    plane = plane.y < 0.0 ? -plane : plane;
    bool level = !(dot(plane.xz, plane.xz) > 4e-6 * plane.y * plane.y); // less than 0.2 %: a lake or the sea
    plane = level ? float3(0, 1, 0) : normalize(plane);
    float3 lean = plane;
    [branch] if (falls > 0.0) // over the edge of a fall it bends in a curve, and not in a fold like the mesh
    {
        lean = normalize(plane / max(0.05, plane.y) * (1.0 - 0.6 * falls) + float3(along.x * 0.9 * falls, 0.6, along.y * 0.9 * falls) * falls);
        level = false;
    }
    [branch] if (!level)
    {
        normal = normalize(lean + (normal - float3(0, 1, 0)));
        smoothNormal = normalize(lean + (smoothNormal - float3(0, 1, 0)));
    }

    // ---- light
    Light sun = GetMainLight();
    [branch] if (!Low())
        sun = GetMainLight(TransformWorldToShadowCoord(positionWS), positionWS, half4(1, 1, 1, 1));
    half3 sunLight = sun.color * (sun.shadowAttenuation * sun.distanceAttenuation);
    half3 ambient = max(SampleSH(half3(smoothNormal)), 0.0);
    half3 light = sunLight * (0.30 + 0.70 * saturate((half)dot(smoothNormal, sun.direction))) + ambient;

    // ---- what is behind the water, and how much water lies in between
    bool hasDepth = HasSceneDepth();
    bool hasColor = HasSceneColor() && High(); // otherwise what is under it shows through straight, by blending
    float known = input.extra.w;
    float meshDepth = max(0.0, input.rest.z);
    float3 behind = positionWS - viewDir * 1000.0;
    float under = meshDepth, through = meshDepth / max(0.2, abs(viewDir.y));
    float2 bent = screenUV;
    if (hasDepth)
    {
        behind = SceneBehind(screenUV);
        under = max(0.0, dot(positionWS - behind, plane));
        through = distance(behind, positionWS);
    }
    float straightUnder = under;
    [branch] if (High())
    {
        float2 bend = mul((float3x3)UNITY_MATRIX_V, normal - float3(0, 1, 0)).xy;
        bent += bend * (_Refraction * 0.35 * saturate(through * 0.6) / (1.0 + eyeDepth * 0.12));
        bent = clamp(bent, 0.002, 0.998);
        if (hasDepth && !below)
        {
            float3 bentBehind = SceneBehind(bent);
            if (dot(positionWS - bentBehind, plane) > 0.0 && EyeDepth(bentBehind) > eyeDepth)
            {
                behind = bentBehind;
                under = max(0.0, dot(positionWS - behind, plane));
                through = distance(behind, positionWS);
            }
            else
                bent = screenUV; // something in front of the water: do not smear it into the water
        }
    }

    // The colour goes by the depth right below the surface. What the eye looks at through the water lies further away, and jumps
    // where the ground drops: that would be a hard line on the water. So it only counts where it can still be seen.
    float depthHere = under;
    if (known > 0.5)
    {
        depthHere = lerp(meshDepth, min(meshDepth, under), exp(-2.3 * through / _ClearTo));
        depthHere = lerp(depthHere, under, known > 1.5 ? 0.0 : smoothstep(8.0, 9.8, meshDepth)); // the generated terrain counts up to 10 m
    }

    // ---- the pattern of moving light on the ground
    half onGround = 0.0;
    [branch] if (hasDepth && !Low())
    {
        float2 onSurface = behind.xz + sun.direction.xz * (under / max(0.3, sun.direction.y));
        onGround = Caustics(onSurface, wind, saturate(under * 0.12) * 2.0);
        onGround = lerp(onGround, Crisp(onGround, 0.42, 0.35) * 0.9, 0.55 * (half)_Anime) * (1.0 - falls);
    }

    half fresnel = (half)pow(1.0 - saturate(abs(dot(smoothNormal, viewDir))), 5.0);
    half3 color;        // light the water itself sends to the eye
    half seen;          // how much of what is behind it shows through
    half3 halfDir = SafeNormalize(half3(sun.direction) + half3(viewDir));

    if (below)
    {
        // From below: a bright window to the world above, and around it the mirror of the deep.
        half facing = (half)saturate(abs(dot(normal, viewDir)));
        half window = smoothstep(0.52, 0.74, facing);
        color = _UnderwaterColor.rgb * light * (0.55 + 0.45 * facing) * (1.0 - window);
        half web = Crisp(net, netEdge, 0.3);
        color += _NetColor.rgb * light * web * netStrength * (0.35 + 0.5 * window);
        seen = window * 0.92;
    }
    else
    {
        // ---- body colour: shallow to deep, the crests glow a little, the hollows are darker
        half deep = (half)(1.0 - exp(-2.3 * depthHere * lerp(1.0, 0.45 + 1.1 * areas.x, clouds) / _DeepAt)); // the border of the deep wanders
        half bands = 5.0, step5 = deep * bands;
        half banded = (floor(step5) + smoothstep(0.30, 0.70, frac(step5))) / bands;
        deep = lerp(deep, banded, 0.55 * (half)_Anime);
        half3 body = lerp(_ShallowColor.rgb, _DeepColor.rgb, deep);
        // (Less and less from far away: seen from high above, the crests of two trains of waves are the pattern of a woven cloth.)
        half lift = (half)(waveHeight / max(0.02, _WaveHeight) * (0.15 + 0.85 * rcp(1.0 + eyeDepth * eyeDepth * 0.0004)));
        body = lerp(body, _ShallowColor.rgb, saturate(lift * 1.2) * (everywhere ? 0.12 + 0.26 * quiet : lerp(0.10, 0.30, (half)_Anime))) * (1.0 + 0.30 * min(lift, 0.0));
        // Wide water is never one colour: lighter and darker areas, and a paler shine on the calm ones.
        body *= (half)(1.0 + clouds * 0.8 * (areas.x - 0.5));
        body = lerp(body, body * 0.75 + _SkyColor.rgb * 0.17, saturate((half)(clouds * (0.6 - areas.z)) + slick) * 0.75);
        // The drawn net shines into the water beside it.
        if (everywhere)
            body = lerp(body, _ShallowColor.rgb, smoothstep(netEdge - 0.42, netEdge, net) * 0.30 * netStrength * quiet);
        seen = (half)exp(-2.3 * through / _ClearTo);
        color = body * light * (1.0 - seen);

        // ---- the moving light on the ground
        half reach = (half)(smoothstep(0.02, 0.35, under) * exp(-under / _CausticsDepth));
        color += lerp(half3(1, 1, 1), _ShallowColor.rgb, 0.35) * sunLight * (onGround * reach * (half)_CausticsStrength * 0.55 * seen);

        // ---- sky on the water, more of it at a flat angle
        half3 mirrored = reflect(-half3(viewDir), half3(normalize(lerp(normal, smoothNormal, 0.6))));
        mirrored.y = abs(mirrored.y);
        half3 sky = _SkyColor.rgb * light * 0.9;
        [branch] if (!Low())
            sky = lerp(sky, GlossyEnvironmentReflection(mirrored, positionWS, 0.12h, 1.0h, screenUV), (half)_SkyReflection);
        // Clouds cover the blue sky, on the water too.
        sky = lerp(sky, (half3)_SMWeatherSky.rgb * (0.8h + 0.3h * mirrored.y), (half)_SMWeatherSky.a);
        half mirror = saturate(0.03 + fresnel * 1.05) * (half)_Reflection;
        color = lerp(color, sky, mirror);
        seen *= 1.0 - mirror;

        // ---- the painted net of light
        half web = Crisp(net, netEdge, 0.28) * (everywhere ? 1.0h : (half)lerp(1.0, exp(-depthHere / _DeepAt), _NetDeep));
        netStrength *= 1.0 - falls; // not on falling water
        half webFade = (half)((everywhere ? lerp(0.45, 1.0, quiet) : rcp(1.0 + eyeDepth * 0.010)) * smoothstep(0.0, 0.5, under));
        color += _NetColor.rgb * light * (web * webFade * netStrength * (0.45 + 0.55 * saturate(0.5 + lift)));

        // ---- the rings of the rain: the side that leans towards the bright sky overhead is light, the other one dark
        color = max(0.0h, color + light * (half)(dot(rings, viewDir.xz) * rsqrt(max(dot(viewDir.xz, viewDir.xz), 0.05))));
    }

    // ---- foam
    half dull = 0.0; // white water does not glitter
    {
        float shore = known > 0.5 ? input.rest.w : straightUnder * 2.0;
        half foam = 0.0;
        half grain = pattern - 0.5;
        if (_FoamWidth > 0.01)
        {
            float width = _FoamWidth * lerp(1.0, 0.4 + 1.1 * areas.w, _Variety); // not the same all along the shore
            half s = (half)(shore / width) + grain * 0.22;                                    // 0 at the waterline, 1 where the foam ends
            half fade = saturate(1.0 - s);
            half beat = (half)frac(s * _FoamLines + time * _FoamSpeed + wobble.x * 0.12 + areas.x * 3.0 * _Variety); // lines that roll to the shore
            half rolling = saturate(1.0 - beat * lerp(3.4, 1.9, fade)) * smoothstep(0.0, 0.08, beat);
            half lines = rolling * smoothstep(0.0, 0.55, fade) * step(0.01, _FoamLines);
            half edge = 1.0 - smoothstep(0.04, 0.16 + 0.05 * (half)sin(time * 0.85 + rest.x * 0.5 + rest.y * 0.4), s);
            foam = max(Crisp(lines + grain * 0.55, 0.42, 0.25) * saturate(fade * 1.6), Crisp(edge + grain * 0.25, 0.45, 0.2));
        }
        if (hasDepth && _ObjectFoam > 0.001 && !below)
        {
            half around = (half)saturate(1.0 - straightUnder / _ObjectFoam) * (1.0 - falls);
            around *= known > 0.5 ? (half)smoothstep(0.05, 0.35, meshDepth - straightUnder) : 1.0h; // not the shore itself: that has its own foam
            foam = max(foam, Crisp(around + grain * 0.5, 0.45, 0.25));
        }
        // The crests of the lively places break, and leave torn foam behind on their backs.
        half crest = 0.0;
        [branch] if (_CrestFoam > 0.001)
        {
            half back = (half)(dot(waveSlope.xy, windDir) * _WaveLength / max(0.1, 6.28 * _WaveHeight));
            crest = saturate((half)(waveHeight / max(0.02, _WaveHeight)) * 1.7 + saturate(back) * 0.45 - 0.55) * (half)(_CrestFoam * lerp(1.0, lerp(0.1, 1.7, areas.z), _Variety));
            [branch] if (High())
            {
                float2 q = rest - wind * 0.35;
                q = float2(dot(q, windDir) * 0.45, dot(q, float2(-windDir.y, windDir.x)));
                grain = min(grain, FoamPattern(q / 2.3) - 0.5 + 0.35 * crest);
            }
        }
        // Slower water carries a few flakes along.
        half wild = max(crest, (half)(_RapidsFoam * _Variety * 0.42 * saturate(speed * 1.5 - 0.3) * smoothstep(0.50, 0.85, areas.y)));
        half shade = 0.86 + 0.16 * pattern;
        half value = 0.5, edge = 1.0, soft = 0.20, much = 0.0; // white water is where the value is over the edge
        #if defined(_FLOW)
        // Water made by hand is level. If it is fast it foams, more here and less there - in streaks, with dark water between them.
        float2 across = ddx(rest), down = ddy(rest);
        [branch] if (input.more.y < -0.5)
        {
            half white = (half)saturate((speed - 0.9) * 0.40) * (half)(_RapidsFoam * lerp(1.0, 0.55 + 0.75 * areas.z, _Variety));
            [branch] if (white > 0.01)
            {
                float reach = lerp(2.0, 8.0, saturate(speed * 0.3));
                value = lerp(TornStreaks(rest - drift0 + wobble * 0.10, along, reach, across, down), TornStreaks(rest - drift1 + wobble * 0.10, along, reach, across, down), mixed);
            }
            edge = lerp(0.98, 0.43, white);
            much = saturate(white * 5.0);
            shade = lerp(shade, 0.52 + 0.50 * value, saturate(white * 1.5)); // thin where the streaks end, bright in the middle
        }
        float pace = speed;
        #else
        float pace = length(input.extra.xy);
        #endif
        float3 sheetAt = still + float3(bent0.x, 0.0, bent0.y) * (_FoamSize * 1.1 * _Variety), sheetX = ddx(sheetAt), sheetY = ddy(sheetAt); // (the streaks bend a little here and there: in straight rows one sees that the pattern repeats)
        [branch] if (input.more.y > -0.5)
        {
            // The generated terrain's rivers: the faster, the more white water. That is rapids on a slope, and what churns below a fall, where the
            // current takes a while to calm down. Falling water is white nearly everywhere, and so stands out from the rapids, also from far away.
            half fast = (half)saturate((pace - 0.9) * 0.32), white = min(1.0, max((fast * (1.5 - 0.5 * fast) + 0.22 * smoothstep(0.7, 1.0, fast)) * (half)_RapidsFoam * 1.05, falls * 0.97));
            [branch] if (white > 0.01)
            {
                half close = (half)rcp(1.0 + eyeDepth * eyeDepth * 0.0004);
                half4 sheet = 0.0;
                // Sixteen directions: an even one goes over into an odd one, and that into the next even one. So each is only exchanged for
                // another where nothing of it shows.
                float2 to = along + plane.xz * saturate(1.0 - 2.0 * pace);
                float turn = atan2(to.y, to.x + 1e-5) * 2.5464791, even = 2.0 * round(turn * 0.5), odd = 2.0 * floor(turn * 0.5) + 1.0;
                half ofOdd = (half)smoothstep(0.3, 0.7, abs(turn - even));
                float2 dir;
                [branch] if (ofOdd < 1.0)
                {
                    sincos(even * 0.39269908, dir.y, dir.x);
                    sheet = SheetStreaks(sheetAt, sheetX, sheetY, dir, time * _FlowSpeed, close) * (1.0 - ofOdd);
                }
                [branch] if (ofOdd > 0.0)
                {
                    sincos(odd * 0.39269908, dir.y, dir.x);
                    sheet += SheetStreaks(sheetAt, sheetX, sheetY, dir, time * _FlowSpeed, close) * ofOdd;
                }
                // From far away only the large shapes are left: small ones would be a pattern of dashes there.
                value = sheet.x * lerp(0.9, 1.3, close) + sheet.w * lerp(2.4, 2.6, close) * (1.0 - 0.25 * falls) + (sheet.y + sheet.z * 0.5) * close;
                edge = lerp(1.9, -0.5, white);
                soft = 0.45 + 0.004 * (half)min(eyeDepth, 250.0);
                much = smoothstep(0.05, 0.42, white); // a small riffle has a few thin streaks, not a few white strokes in calm water
                dull = saturate(white * 1.5);
                // Beside the streaks the water is milky, on a fall everywhere, and what lies below it hardly shows.
                half milk = max(smoothstep(edge - 1.4, edge + 0.2, value) * saturate(white * 3.0) * lerp(0.8, 0.55, close), max(falls * falls * 0.5, white * white * 0.35));
                color = lerp(color, (_ShallowColor.rgb * 0.65 + _FoamColor.rgb * saturate(0.18 + 0.2 * sheet.x + 0.16 * sheet.y + 0.1 * sheet.z)) * light, milk);
                seen *= 1.0 - max(milk, falls * 0.8);
                shade = lerp(shade, 0.80 + 0.12 * sheet.x + 0.20 * sheet.y + 0.45 * sheet.z, saturate(white * 4.0));
                wild *= 1.0 - saturate(white * 2.4); // no flakes between the streaks
            }
        }
        foam = max(foam, Crisp(value, edge, soft) * much);
        foam = max(foam, Crisp(wild + grain * 0.9, 0.55, 0.25) * saturate(wild * 3.0));
        foam *= _FoamColor.a * (below ? 0.45 : 1.0);
        color = lerp(color, _FoamColor.rgb * light * shade, foam);
        seen *= 1.0 - foam;
    }

    // ---- sun glints, and lamps on the water at night
    if (!below)
    {
        half power = exp2(4.0 + 7.0 * (half)_Smoothness);
        half glint = pow(saturate((half)dot(half3(normal), halfDir)), power);
        glint = lerp(glint, smoothstep(0.30, 0.42, glint), (half)_Anime) * (1.0 - dull);
        color += sunLight * (glint * (half)_Glints * step(0.0, sun.direction.y));

        #if defined(_ADDITIONAL_LIGHTS)
        [branch] if (!Low())
        {
        InputData inputData = (InputData)0;
        inputData.positionWS = positionWS;
        inputData.normalizedScreenSpaceUV = screenUV;
        uint lightCount = GetAdditionalLightsCount();
        half3 lamps = 0;
        half3 lampGlints = 0;
        LIGHT_LOOP_BEGIN(lightCount)
            Light lamp = GetAdditionalLight(lightIndex, positionWS);
            half3 lampLight = lamp.color * lamp.distanceAttenuation;
            lamps += lampLight * (0.25 + 0.75 * saturate(dot(half3(smoothNormal), lamp.direction)));
            half lampSpot = pow(saturate(dot(half3(normal), SafeNormalize(lamp.direction + half3(viewDir)))), power * 0.35);
            lampGlints += lampLight * lampSpot;
        LIGHT_LOOP_END
        color += lamps * lerp(_ShallowColor.rgb, _DeepColor.rgb, 0.35) * (1.0 - seen) * 0.6 + lampGlints * (half)_Glints;
        }
        #endif
    }

    // ---- the waterline fades instead of ending in a hard line
    half wet = hasDepth && !below ? (half)saturate(straightUnder * 30.0) : 1.0h;
    color *= wet;
    seen = lerp(1.0h, seen, wet);

    // ---- fog on the water's own light only (what shows through already has it)
    half fogFactor = (half)input.more.x;
    color = MixFog(color, fogFactor) - seen * MixFog(half3(0, 0, 0), fogFactor);

    // ---- what shows through: bent, from the opaque texture; without that texture (or in a hand's width of water) by blending
    half bending = hasColor ? (half)saturate(through * 3.0) : 0.0h;
    half3 scene = hasColor ? (half3)SampleSceneColor(bent) : half3(0, 0, 0);
    if (!below)
        scene *= lerp(half3(1, 1, 1), _ShallowColor.rgb * 0.6 + 0.4, (half)saturate(through * 0.4));
    color += scene * (seen * bending);
    // (Premultiplied: where this water ends over another one, that one shows as much more.)
    return half4(max(color, 0.0), 1.0 - seen * (1.0 - bending)) * (half)saturate(input.cover.x);
}

#endif
