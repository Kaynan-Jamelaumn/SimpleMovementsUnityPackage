// Shared texturing for the "SimpleMovements/Terrain" shader (SimpleMovementsTerrain.shader), included by every one of
// its URP passes. No lighting here, only the ground's colour and gloss.
//
// Biome textures: _TextureArray. What each biome does with them is in _GroundTable, one column per biome
// (TerrainGenerator.BiomeDefinitions order): its first texture, and up to five more with where they show - in patches,
// on slopes, high up, low down, near water (see GroundLayer.cs; GroundTable.cs writes the table).
// Splat maps: _SplatMaps, one layer per 4 biomes (weights in RGBA), sampled with the mesh's second UV (0-1 per chunk).
// Mapping: textures are projected in world space - from above on gentle ground, and from the sides as well on
// steep ground (tri-planar), so cliffs, mountain faces and abrupt drops don't stretch them. World-space
// projection also makes every texture continue seamlessly across chunk borders.
#ifndef SIMPLEMOVEMENTS_TERRAIN_INCLUDED
#define SIMPLEMOVEMENTS_TERRAIN_INCLUDED

// The material's values go in the UnityPerMaterial buffer (URP's SRP Batcher needs that). Where the buffer macros
// aren't defined (an editor's HLSL checker, which doesn't include URP's Core.hlsl) they're plain values.
#if defined(CBUFFER_START)
#define SM_MATERIAL_BUFFER_START CBUFFER_START(UnityPerMaterial)
#define SM_MATERIAL_BUFFER_END CBUFFER_END
#else
#define SM_MATERIAL_BUFFER_START
#define SM_MATERIAL_BUFFER_END
#endif

SM_MATERIAL_BUFFER_START
float _TextureTiling;
float _TextureArrayLength;
float _SplatMapCount;
float _BiomeCount;
float _TextureBlendSharpness;
float _UVRotationStrength;
float _UVScaleVariation;
float _UVNoiseStrength;
float _UVNoiseScale;
float _NoiseSeedOffset;
float _TriplanarStrength;
float _TriplanarSharpness;
float _TriplanarSlopeStart;
float _TriplanarSlopeEnd;
float _Smoothness;
float _WetnessDarkening;
float _WetnessSmoothness;
float _HideTiling;
float _NaturalBorders;
float _LightAndDark;
SM_MATERIAL_BUFFER_END

// What the weather leaves on the ground (WeatherSystem): wet from rain, snow, dry under roofs.
#include "../../../Weather/Resources/SimpleMovementsWeatherGround.hlsl"

#define TERRAIN_DECLARE_ARRAY(name) Texture2DArray name; SamplerState sampler##name
#define TERRAIN_SAMPLE_ARRAY_GRAD(name, coord, dx, dy) name.SampleGrad(sampler##name, coord, dx, dy)
#define TERRAIN_SAMPLE_ARRAY_LOD(name, coord, lod) name.SampleLevel(sampler##name, coord, lod)
#define TERRAIN_DECLARE_TEX(name) Texture2D name; SamplerState sampler##name
#define TERRAIN_SAMPLE_TEX_LOD(name, uv, lod) name.SampleLevel(sampler##name, uv, lod)

TERRAIN_DECLARE_ARRAY(_TextureArray);
TERRAIN_DECLARE_ARRAY(_SplatMaps);
TERRAIN_DECLARE_TEX(_WetnessMap);
Texture2D<float4> _GroundTable;

float TerrainHash(float2 p)
{
    p = frac(p * float2(123.34, 456.21));
    p += dot(p, p + 45.32);
    return frac(p.x * p.y);
}

float TerrainValueNoise(float2 p)
{
    float2 i = floor(p);
    float2 f = frac(p);
    float2 u = f * f * (3.0 - 2.0 * f);
    float a = TerrainHash(i);
    float b = TerrainHash(i + float2(1, 0));
    float c = TerrainHash(i + float2(0, 1));
    float d = TerrainHash(i + float2(1, 1));
    return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
}

// The noise that mixes the ground, 0 to 1; good for a hundred kilometres around the middle of the world. GroundTable.cs does the same
// sums, and knows how the values of GroundNoise are spread: change them together.
float GroundHash(float2 cell)
{
    float3 p = frac(cell.xyx * 0.1031);
    p += dot(p, p.yzx + 33.33);
    return frac((p.x + p.y) * p.z);
}

float GroundValue(float2 p)
{
    float2 i = floor(p), f = p - i;
    f = f * f * (3.0 - 2.0 * f);
    return lerp(lerp(GroundHash(i), GroundHash(i + float2(1, 0)), f.x), lerp(GroundHash(i + float2(0, 1)), GroundHash(i + float2(1, 1)), f.x), f.y);
}

float GroundNoise(float2 p)
{
    return 0.65 * GroundValue(p) + 0.35 * GroundValue(p * 2.7 + 31.7);
}

// Where in that noise a place is. The height counts, too: on a cliff the noise would otherwise be nothing but stripes from top to bottom.
float2 GroundPlane(float3 positionWS)
{
    return positionWS.xz + positionWS.y * float2(0.73, -0.61);
}

// Per-layer turn and scale (Shader UV Rotation Strength / Scale Variation), so biomes don't share one tiling grid.
float2x2 TerrainLayerTransform(float layer)
{
    float h = TerrainHash(float2(layer * 7.13 + 1.7, _NoiseSeedOffset));
    float angle = _UVRotationStrength * 6.2831853 * h;
    float s, c;
    sincos(angle, s, c);
    float scale = pow(max(_UVScaleVariation, 0.01), h * 2.0 - 1.0);
    return float2x2(c, -s, s, c) * scale;
}

// A place on the ground, as the textures are projected onto it.
struct GroundPoint
{
    float3 blend;           // how much each projection contributes (x, y, z)
    float2 uvX, uvY, uvZ;
    float2 dxX, dyX, dxY, dyY, dxZ, dyZ;
    float3 shift;           // which part of the picture lies here: see GroundPicture
};

// One picture. With _HideTiling the ground is cut into areas some 25 units across that each show another part of it, and that go
// over into one another where the two look most alike: nobody sees where the picture starts again.
float3 GroundPicture(float slice, float2 uv, float2 dx, float2 dy, float shift)
{
    float number = floor(shift), part = shift - number;
    float2 here = sin(float2(3.0, 7.0) * number), next = sin(float2(3.0, 7.0) * (number + 1.0));
    float3 color = 0;
    [branch]
    if (part < 0.93)
        color = TERRAIN_SAMPLE_ARRAY_GRAD(_TextureArray, float3(uv + here, slice), dx, dy).rgb;
    [branch]
    if (part > 0.07)
    {
        float3 other = TERRAIN_SAMPLE_ARRAY_GRAD(_TextureArray, float3(uv + next, slice), dx, dy).rgb;
        color = part < 0.93 ? lerp(color, other, smoothstep(0.2, 0.8, part - 0.1 * dot(color - other, float3(1, 1, 1)))) : other;
    }
    return color;
}

// One texture of a biome, projected along the axes whose weight is non-zero (gradients from the unrotated projections,
// so skipped projections cost nothing and mip selection stays right). turn: TerrainLayerTransform; scale: how large it is, next
// to the others.
float3 TerrainSampleLayer(float slice, float2x2 turn, float scale, GroundPoint at)
{
    float2x2 m = turn / max(scale, 0.05);
    float3 color = 0;
    [branch]
    if (at.blend.y > 0)
        color += at.blend.y * GroundPicture(slice, mul(m, at.uvY), mul(m, at.dxY), mul(m, at.dyY), at.shift.y);
    [branch]
    if (at.blend.x > 0)
        color += at.blend.x * GroundPicture(slice, mul(m, at.uvX), mul(m, at.dxX), mul(m, at.dyX), at.shift.x);
    [branch]
    if (at.blend.z > 0)
        color += at.blend.z * GroundPicture(slice, mul(m, at.uvZ), mul(m, at.dxZ), mul(m, at.dyZ), at.shift.z);
    return color;
}

// How much of a layer shows at a place, 0 to 1. what: its texture, where it shows, how much, how large; how: softness, from, to, scale.
float GroundShare(float4 what, float4 how, float3 positionWS, float slope, float wet, float salt)
{
    float noise = GroundNoise(GroundPlane(positionWS) / max(what.w, 0.5) + salt);
    if (what.y < 0.5)       // patches (what.z: the noise above which they lie, for the share of the ground they are to cover)
    {
        float edge = 0.012 + 0.16 * how.x;
        return smoothstep(what.z - edge, what.z + edge, noise);
    }
    float ragged = noise - 0.5;
    if (what.y < 1.5)       // slopes, degrees
        return what.z * smoothstep(how.y, max(how.z, how.y + 0.1), slope + 16.0 * ragged);
    if (what.y < 2.5)       // high, world units
        return what.z * smoothstep(how.y, max(how.z, how.y + 0.01), positionWS.y + (2.0 + 14.0 * how.x) * ragged);
    if (what.y < 3.5)       // low, world units
        return what.z * (1.0 - smoothstep(how.y, max(how.z, how.y + 0.01), positionWS.y + (2.0 + 14.0 * how.x) * ragged));
    return what.z * smoothstep(how.y, max(how.z, how.y + 0.01), wet + 0.5 * ragged);
}

// The ground of one biome: its first texture, and the layers over it. Where two meet, the lighter parts of one come through the
// other first, as sand lies between stones and grass grows out of soil.
float3 BiomeGround(float biome, GroundPoint at, float3 positionWS, float slope, float wet)
{
    float4 first = _GroundTable.Load(int3((int) biome, 0, 0));
    float2x2 turn = TerrainLayerTransform(biome);
    float3 color = TerrainSampleLayer(first.x, turn, first.z, at);
    int count = (int) min(first.y, 5);
    [loop]
    for (int i = 0; i < count; i++)
    {
        float4 what = _GroundTable.Load(int3((int) biome, 1 + 2 * i, 0)), how = _GroundTable.Load(int3((int) biome, 2 + 2 * i, 0));
        float share = GroundShare(what, how, positionWS, slope, wet, biome * 7.31 + i * 17.17);
        [branch]
        if (share > 0.004)
        {
            // (Rock is never turned: its layers are level, and the moss on it lies on its ledges.)
            float2x2 own = turn;
            if (what.y > 0.5 && what.y < 1.5)
                own = float2x2(1, 0, 0, 1);
            float3 over = TerrainSampleLayer(what.x, own, how.w, at);
            float lighter = dot(over - color, float3(0.3, 0.59, 0.11));
            share = saturate(share + 5.0 * share * (1.0 - share) * lighter);
            color = lerp(color, over, share);
        }
    }
    return color;
}

// How much each projection contributes: only from above on gentle ground, fading into all three between the
// tri-planar start and end slopes. Projections that barely contribute are dropped (fewer texture reads).
float3 TerrainProjectionWeights(float3 normalWS)
{
    float3 n = normalize(normalWS);
    float3 w = pow(abs(n), max(_TriplanarSharpness, 1.0));
    w /= max(w.x + w.y + w.z, 1e-5);
    float slope = degrees(acos(saturate(abs(n.y))));
    float amount = _TriplanarStrength * smoothstep(_TriplanarSlopeStart, max(_TriplanarSlopeEnd, _TriplanarSlopeStart + 0.01), slope);
    w = lerp(float3(0, 1, 0), w, amount);
    w *= step(0.03, w);
    return w / max(w.x + w.y + w.z, 1e-5);
}

// The ground's colour and gloss at a point. splatUV: the mesh's second UV.
void TerrainSurface(float3 positionWS, float3 normalWS, float2 splatUV, out float3 albedo, out float smoothness)
{
    float3 blend = TerrainProjectionWeights(normalWS);

    // World-space projections, with an optional smooth offset that breaks up the tiling.
    float2 offset = 0;
    if (_UVNoiseStrength > 0)
    {
        float2 q = positionWS.xz * _UVNoiseScale + _NoiseSeedOffset;
        offset = (float2(TerrainValueNoise(q), TerrainValueNoise(q + 17.31)) - 0.5) * _UVNoiseStrength;
    }
    GroundPoint at;
    at.blend = blend;
    at.uvY = positionWS.xz * _TextureTiling + offset;
    at.uvX = positionWS.zy * _TextureTiling + offset;
    at.uvZ = positionWS.xy * _TextureTiling + offset;
    at.dxX = ddx(at.uvX); at.dyX = ddy(at.uvX);
    at.dxY = ddx(at.uvY); at.dyY = ddy(at.uvY);
    at.dxZ = ddx(at.uvZ); at.dyZ = ddy(at.uvZ);
    at.shift = 0;
    if (_HideTiling > 0)
        at.shift = 8.0 * float3(GroundValue(positionWS.zy * 0.04 + 3.1), GroundValue(positionWS.xz * 0.04 + 0.5), GroundValue(positionWS.xy * 0.04 + 7.7));

    float slope = degrees(acos(saturate(normalize(normalWS).y)));
    float wetHere = saturate(TERRAIN_SAMPLE_TEX_LOD(_WetnessMap, splatUV, 0).r);

    // (Up to 32 biomes. A chunk is only given the maps up to the last one it uses, so worlds with few biomes pay for few.)
    int maps = (int) min(_SplatMapCount, 8);
    float3 color = 0;
    float total = 0;
    [loop]
    for (int map = 0; map < maps; map++)
    {
        float4 weights = TERRAIN_SAMPLE_ARRAY_LOD(_SplatMaps, float3(splatUV, map), 0);
        // Blend Sharpness: above 1, the strongest biome takes over more of each transition.
        weights = pow(max(weights, 0), max(_TextureBlendSharpness, 0.01));
        [unroll]
        for (int channel = 0; channel < 4; channel++)
        {
            float w = weights[channel];
            float biome = map * 4 + channel;
            [branch]
            if (w > 0.004 && biome < _BiomeCount)
            {
                // Two biomes do not fade into one another like two pictures: tongues and spots of one reach into the other.
                if (_NaturalBorders > 0 && w < 0.996)
                {
                    float fray = GroundNoise(GroundPlane(positionWS) / 3.4 + biome * 5.77) - 0.5;
                    w = pow(saturate(w + _NaturalBorders * 3.2 * fray * w * (1.0 - w)), 1.0 + 1.6 * _NaturalBorders);
                }
                color += w * BiomeGround(biome, at, positionWS, slope, wetHere);
                total += w;
            }
        }
    }
    albedo = total > 0 ? color / total : float3(0.5, 0.5, 0.5);

    // Large, soft areas of a little more light and a little less: from far away no ground is all of one colour.
    if (_LightAndDark > 0)
        albedo *= 1.0 + _LightAndDark * 2.0 * (0.6 * GroundValue(positionWS.xz / 90.0 + 11.3) + 0.4 * GroundValue(positionWS.xz / 31.0 + 4.9) - 0.5);

    // Wet ground near water, and everywhere after rain: darker and glossier.
    float wet = wetHere;
    float weatherHere = 0.0;
    [branch] if (SMW_Leaves())
        weatherHere = SMW_Here(positionWS.xz) * SMW_Open(positionWS, SMW_Slope(normalWS));
    wet = max(wet, 0.8 * saturate(_SMWeatherWetness) * weatherHere);
    albedo *= 1.0 - wet * _WetnessDarkening;
    smoothness = lerp(_Smoothness, max(_Smoothness, _WetnessSmoothness), wet);

    // Snow on ground facing up (not on cliffs): settling on the flattest ground first while it snows, and
    // lying permanently above the snow line, its edge broken up by noise.
    float snow = SMW_Snow(positionWS, normalize(normalWS).y, weatherHere);
    albedo = lerp(albedo, SMW_SNOW_COLOR, snow);
    smoothness = lerp(smoothness, 0.3, snow);
}

#endif
