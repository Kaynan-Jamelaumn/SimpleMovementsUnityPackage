// The grass's vertex work, shared by every pass of SimpleMovementsGrass.shader: where a tuft stands, how it bends in the
// wind, its colours. A tuft comes from one of three places:
//  - _GRASS_INDIRECT: the lists the culling wrote (SimpleMovementsGrassCull.compute); the usual way;
//  - INSTANCING_ON: matrices from the CPU (GrassInstances), on devices without compute shaders;
//  - neither: an ordinary Mesh Renderer that uses the material, one tuft or a whole mesh of them.
//
// Vertices know the middle of their blade (position - side): a blade gets wider without its tuft growing. They also know
// their place in the next simpler mesh, and are there before that mesh takes over.
#ifndef SIMPLEMOVEMENTS_GRASS_INCLUDED
#define SIMPLEMOVEMENTS_GRASS_INCLUDED

#include "SimpleMovementsGrassCommon.hlsl"
#include "../../Procedural/World/Weather/Resources/SimpleMovementsWeatherGround.hlsl"

CBUFFER_START(UnityPerMaterial)
    float4 _BaseMap_ST;
    float4 _WindMap_TexelSize;
    float4 _VariationMap_TexelSize;
    half4 _TopColor;
    half4 _BottomColor;
    half4 _VariationColor;
    half4 _WindColor;
    float4 _VariationOffset;
    float4 _WindDirection;
    float4 _WindLean;
    float _VariationScale;
    float _WindScale;
    float _WindSpeed;
    float _WindCalm;
    float _WindStrength;
    float _WindGradient;
    float _WindStretch;
    float _WindUneven;
    float _WindFlutter;
    float _Bending;
    half _Gradient;
    half _RootShade;
    half _Translucency;
    half _Smoothness;
    half _Cutoff;
CBUFFER_END

TEXTURE2D(_BaseMap);        SAMPLER(sampler_BaseMap);
TEXTURE2D(_WindMap);        SAMPLER(sampler_WindMap);
TEXTURE2D(_VariationMap);   SAMPLER(sampler_VariationMap);

// Trodden grass around the camera (GrassTread, GrassTreading): lean x and z, how far down, down * (height of the feet - _GrassTreadBase).
TEXTURE2D(_GrassTreadMap);  SAMPLER(sampler_GrassTreadMap);
float _GrassTreadBase;

// What the player's graphics settings leave out (GameSettings.cs), 0 = nothing. x: grass, 1 = medium, 2 = low; z: wind, 1 = simple, 2 = off.
// The same for the whole picture, so what is left out costs nothing.
float4 _SMFoliageLess;

bool GrassLow() { return _SMFoliageLess.x > 1.5; }

// Set per draw by GrassView or GrassInstances; all zero for ordinary renderers.
float4 _GrassWind;          // xy: how far the gusts have travelled (metres), z: factor on their strength, w: 1 = use these
float4 _GrassWindLean;      // xy: where the blades lean instead of the material's own direction, w: 1 = use it

#if defined(_GRASS_INDIRECT)
StructuredBuffer<GrassDrawn> _GrassDrawn;
float _GrassListStart;      // where the list of this draw call starts (a whole number)
#elif defined(INSTANCING_ON)
UNITY_INSTANCING_BUFFER_START(GrassTufts)
    UNITY_DEFINE_INSTANCED_PROP(float4, _GrassTuft)     // colour factors; w: random * 255 (whole part) and rank (the rest)
UNITY_INSTANCING_BUFFER_END(GrassTufts)
float4 _GrassEye;           // as in the culling shader
float4 _GrassLens;
float4 _GrassSwitches;      // the level drawn: starts turning into the next one, hands over, 1 = solid; factor on the width of the blades
float4 _GrassEnds;
float4 _GrassShadowEnds;
#endif

struct GrassAttributes
{
    float3 position : POSITION;
    float3 side : NORMAL;           // from the middle of the blade to the vertex
    float4 coords : TEXCOORD0;      // u, v, height 0..1 as the colours and the wind use it (ordinary meshes: v), a number for the blade
    float3 next : TEXCOORD1;        // the same two in the next level of detail
    float3 nextSide : TEXCOORD2;
#if defined(_GRASS_INDIRECT)
    uint instance : SV_InstanceID;
#else
    UNITY_VERTEX_INPUT_INSTANCE_ID
#endif
};

struct GrassPoint
{
    float3 position;    // world space, bent by the wind and by feet
    float3 normal;      // the ground's
    float3 root;        // the tuft's
    float up;           // 0 at the ground, 1 at the tip; for the colours
    float gust;         // the wind at the tuft: 0 calm
    float3 tint;
};

// A noise texture read at the roots of the tufts: a level of about 256 texels is as fine as a slow pattern needs, and stays in the cache.
float GrassNoiseLevel(float4 texelSize)
{
    return max(0.0, log2(max(1.0, texelSize.z)) - 8.0);
}

float2 GrassWindTo()
{
    float2 to = _WindDirection.xy;
    return to / max(1e-4, length(to));
}

// How hard the wind blows at a place: the noise travels over the grass, and below _WindCalm it even leans back a little.
// Stormy weather makes the gusts stronger, not the leaning back.
float GrassGust(float2 xz)
{
    float gust = 0.0;
    [branch] if (_SMFoliageLess.z < 1.5)
    {
        bool own = _GrassWind.w < 0.5;
        float2 travelled = own ? GrassWindTo() * (_WindSpeed * _Time.y) : _GrassWind.xy, at = (xz - travelled) * _WindScale;
        float noise;
        [branch] if (_SMFoliageLess.z < 0.5)
            noise = SAMPLE_TEXTURE2D_LOD(_WindMap, sampler_WindMap, at, GrassNoiseLevel(_WindMap_TexelSize)).r;
        else // simple: plain waves in place of the noise
            noise = 0.5 + 0.28 * sin(dot(at, float2(17.0, 9.0))) + 0.22 * sin(dot(at, float2(-8.0, 27.0)) + 1.3);
        float push = noise - _WindCalm, weather = own ? 1.0 : _GrassWind.z;
        gust = push * _WindStrength * (push > 0.0 ? weather : min(weather, 1.0));
    }
    return gust;
}

// What the wind adds to a point of a blade; height: metres above the blade's root.
float3 GrassBend(float gust, float height, float up, float blade)
{
    float3 bend = 0.0;
    [branch] if (_SMFoliageLess.z < 1.5)
    {
        float push = gust * saturate(up * _WindGradient) * (1.0 + (blade - 0.5) * _WindUneven);
        float2 lean = _GrassWindLean.w > 0.5 ? _GrassWindLean.xy * length(_WindLean.xy) : _WindLean.xy;
        float2 aside = lean * push;
        // Kept at its length, a blade that leans over comes down; stretched, it rises instead (_WindStretch 1).
        float tall = max(height, 1e-3), keep = tall / sqrt(tall * tall + dot(aside, aside));
        bend = float3(aside.x, 0.0, aside.y) * lerp(keep, 1.0, _WindStretch);
        bend.y = lerp(min(height, 0.0) + max(height, 0.0) * keep - height, push, _WindStretch);
        // A quick shiver across the wind, stronger in a gust. Not in simple wind.
        [branch] if (_SMFoliageLess.z < 0.5)
        {
            float shiver = sin(_Time.y * (9.0 + 5.0 * blade) + blade * 43.0) * _WindFlutter * (0.35 + saturate(gust)) * up * up;
            bend.xz += float2(-lean.y, lean.x) * (shiver / max(1e-3, length(lean)));
        }
    }
    return bend;
}

// What feet and wheels did to the grass at a place: xy which way it leans (1 = right over), z how far down it is.
float3 GrassTreadAt(float3 root, float2 xz)
{
    float3 tread = 0.0;
    [branch] if (_GrassTread.w > 0.5 && _Bending > 0.0 && !GrassLow())
    {
        float inside = saturate((_GrassTread.z - distance(xz, _GrassTread.xy)) * 0.25);
        [branch] if (inside > 0.0)
        {
            float4 map = SAMPLE_TEXTURE2D_LOD(_GrassTreadMap, sampler_GrassTreadMap, xz * (1.0 / GRASS_TREAD_SPAN), 0.0);
            // Whoever walks on a bridge does not bend the grass under it, nor that on a ledge overhead.
            float feet = map.w / max(map.z, 1e-3) + _GrassTreadBase - root.y;
            tread = map.xyz * (inside * _Bending * saturate((0.6 - feet) * 2.5) * saturate((feet + 2.5) * 2.0));
        }
    }
    return tread;
}

// Pushes a point of a blade over; height: metres above the blade's root. The blade becomes an arc of the same length.
float3 GrassLie(float3 tread, float height, float up, float blade, float3 ground)
{
    // Right under a foot blades go down to every side, each of them as a whole.
    float2 own;
    sincos(blade * GRASS_TWO_PI, own.x, own.y);
    float2 to = tread.xy + own * (0.6 * tread.z * saturate(1.0 - length(tread.xy)));
    float push = length(to), turn = min(push, 1.0) * (1.9 + 0.5 * blade) * saturate(up);
    if (turn < 1e-3) return 0.0;
    float tall = max(height, 0.0);
    float2 aside = to * (tall * (1.0 - cos(turn)) / (turn * push));
    return float3(aside.x, tall * (sin(turn) / turn - 1.0) - dot(aside, ground.xz) / max(ground.y, 0.35), aside.y);
}

GrassPoint GrassGet(GrassAttributes input)
{
    GrassPoint p;
    float3 middle = input.position - input.side, side = input.side, local;
    float random;
    p.up = input.coords.y;

#if defined(_GRASS_INDIRECT)
    p.up = input.coords.z;
    GrassDrawn d = _GrassDrawn[(uint)_GrassListStart + input.instance];
    float morph = (d.form >> 16) * (1.0 / 65535.0);
    middle = lerp(middle, input.next - input.nextSide, morph);
    side = lerp(side, input.nextSide, morph);
    float footprint = f16tof32(d.size >> 16);
    float3 size = float3(footprint, f16tof32(d.size & 0xffff), footprint);
    local = middle * size + side * f16tof32(d.form & 0xffff);
    float s, c;
    sincos((d.turn & 0xffff) * (GRASS_TWO_PI / 65536.0), s, c);
    local.xz = float2(local.x * c + local.z * s, local.z * c - local.x * s);
    p.root = d.root;
    p.normal = GrassUpright(float2(GrassSigned(d.normal & 0xffff, 32768), GrassSigned(d.normal >> 16, 32768)) * (1.0 / 32767.0));
    p.tint = float3(d.tint & 255, (d.tint >> 8) & 255, (d.tint >> 16) & 255) * (1.0 / 128.0);
    random = (d.turn >> 16) * (1.0 / 65535.0);
    float height = local.y;
    // The roots follow the slope of the ground.
    local.y -= dot(local.xz, p.normal.xz) / max(p.normal.y, 0.35);
#else
    float4x4 m = GetObjectToWorldMatrix();
    p.root = float3(m._m03, m._m13, m._m23);
    p.tint = 1.0;
    random = frac(sin(dot(p.root.xz, float2(12.9898, 78.233))) * 43758.5453);
    float width = 1.0;
    #if defined(INSTANCING_ON)
    if (_GrassEnds.w > 0.0)
    {
        float4 tuft = UNITY_ACCESS_INSTANCED_PROP(GrassTufts, _GrassTuft);
        float e = distance(p.root, _GrassEye.xyz) * _GrassLens.x + _GrassLens.y;
        float presence = GrassPresence(frac(tuft.w), GrassCut(GrassShare(_GrassEnds, e)));
        float morph = saturate((e - _GrassSwitches.x) / max(1e-4, _GrassSwitches.y - _GrassSwitches.x));
        middle = lerp(middle, input.next - input.nextSide, morph);
        side = lerp(side, input.nextSide, morph);
        bool solid = _GrassSwitches.z > 0.5;
        float density = GrassDensity(_GrassEnds, e), spread = solid ? presence : GrassSpread(density);
        width = solid ? presence : presence * _GrassSwitches.w / density;
        float tall = solid ? presence : 1.0;
        #if defined(GRASS_SHADOW_PASS)
        tall *= GrassShadow(_GrassShadowEnds, e);
        #endif
        middle *= float3(spread, tall, spread);
        if (presence <= 0.0) middle = 0.0;
        p.up = input.coords.z;
        p.tint = tuft.rgb;
        random = floor(tuft.w) * (1.0 / 255.0);
    }
    #endif
    float3 whole = middle + side * width;
    float height = whole.y * length(float3(m._m01, m._m11, m._m21));
    local = mul((float3x3)m, whole);
    // The matrix leans the tuft's ground plane: its normal is the ground's.
    p.normal = normalize(cross(float3(m._m02, m._m12, m._m22), float3(m._m00, m._m10, m._m20)));
    p.normal = p.normal.y < 0.0 ? -p.normal : p.normal;
#endif

    p.gust = GrassGust(p.root.xz);
    float blade = frac(input.coords.w + random);
    float3 tread = GrassTreadAt(p.root, p.root.xz + local.xz);
    // What lies on the ground is out of the wind.
    p.position = p.root + local + GrassLie(tread, height, p.up, blade, p.normal)
        + GrassBend(p.gust, height, p.up, blade) * (1.0 - 0.7 * saturate(tread.z));
    // Lying among the others it gets less light: the colours of further down.
    p.up *= 1.0 - 0.45 * saturate(tread.z);
    return p;
}

// The colours of a tuft at the ground and at the tips.
void GrassColours(GrassPoint p, out half3 low, out half3 high)
{
    float patch = _VariationMap_TexelSize.z > 8.0 ? 0.5 : 0.0; // low: the same middle colour everywhere
    [branch] if (!GrassLow())
        patch = SAMPLE_TEXTURE2D_LOD(_VariationMap, sampler_VariationMap, p.root.xz * _VariationScale + _VariationOffset.xy,
            GrassNoiseLevel(_VariationMap_TexelSize)).r;
    half vary = (half)saturate(patch) * _VariationColor.a, wind = (half)saturate(p.gust) * _WindColor.a;
    low = lerp(lerp(_BottomColor.rgb, _VariationColor.rgb, vary), _WindColor.rgb, wind) * (half3)p.tint;
    high = lerp(lerp(_TopColor.rgb, _VariationColor.rgb, vary), _WindColor.rgb, wind) * (half3)p.tint;
    // Wet grass is darker, and in the snow its tips are white.
    [branch] if (SMW_Leaves())
    {
        float here = SMW_Here(p.root.xz) * SMW_Open(p.root, SMW_Slope(p.normal));
        half wet = (half)(saturate(_SMWeatherWetness) * here), snow = (half)SMW_Snow(p.root, p.normal.y, here);
        low = lerp(low * (1.0h - 0.3h * wet), (half3)SMW_SNOW_COLOR * 0.85h, snow * 0.5h);
        high = lerp(high * (1.0h - 0.22h * wet), (half3)SMW_SNOW_COLOR, snow * 0.88h);
    }
}

half3 GrassAlbedo(half3 low, half3 high, float up)
{
    half dark = 1.0h - (half)saturate(up * 1.6);
    return lerp(low, high, (half)saturate(up * _Gradient)) * (1.0h - _RootShade * dark * dark);
}

// Cuts holes where a texture is transparent (flowers, leaves on cards); blades need none.
half3 GrassTexture(float2 uv)
{
#if defined(_GRASS_TEXTURE)
    half4 texel = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uv);
    clip(texel.a - _Cutoff);
    return texel.rgb;
#else
    return 1.0h;
#endif
}

#endif
