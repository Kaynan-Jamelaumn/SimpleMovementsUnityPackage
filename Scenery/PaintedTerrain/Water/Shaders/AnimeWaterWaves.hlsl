// The waves of "SimpleMovements/Anime Water" and what else the water and the underwater view share. WaterWaves.cs computes the
// same waves on the CPU: change both together. Include it after the material's buffer (see AnimeWaterWaveSettings.hlsl).
//
// Up to six variations overlap, each a pair of waves with its own direction, length and speed. What keeps them from looking
// like a pattern is their chaos: four slow, long movements that wander over the water bend the crests, and let the waves of a
// pair grow and fade in turns. So there are wilder and calmer places, and the waves come from changing directions.
//
// Directions, wave numbers and speeds are the same for every pixel. So WaterWaveTable.cs works them out once in a frame and hands
// them over in a table, for up to SM_WAVE_SLOTS waters. Other water works them out here: more work, the same waves.
#ifndef SIMPLEMOVEMENTS_ANIME_WATER_WAVES_INCLUDED
#define SIMPLEMOVEMENTS_ANIME_WATER_WAVES_INCLUDED

// Is the scene's depth (x) and colour (y) ready for transparent things? 1 = yes, -1 = no, 0 = not known. Set by WaterPipeline.cs.
float4 _SMWaterScene;

// The four slow movements: 2 pi / their length (as a share of the wave length) in x and z, how quickly they go, where they start.
static const float4 SM_SlowX = float4(2.0422274, -1.0734194, -0.8144941, 0.4923325);
static const float4 SM_SlowZ = float4(1.1156739, 1.2013856, -0.7716718, -0.5994349);
static const float4 SM_SlowSpeed = float4(0.31, 0.23, 0.19, 0.13);
static const float4 SM_SlowStart = float4(0.0, 1.9, 4.2, 2.7);

// Everything that is summed up over the variations.
struct SM_WaveSum
{
    float2 rest;        // where the water point rests
    float time, height, waveLength;
    float perCell;      // 1 / (2 x the spacing of the points)
    float round;        // factor on the sideways movement
    float4 slowSin, slowCosX, slowCosZ;
    float3 offset, slope;
};

// The two waves of a variation, ready to be added up. a: direction x wave number (x, z), how quickly it goes, where it starts.
// b: height, sharpness, wave number, 1 / wave number.
struct SM_WavePair
{
    float4 a1, b1, a2, b2;
    float chaos;
};

// One wave from its settings: what WaterWaveTable.cs works out for the table.
void SM_MakeWave(float height, float waveLength, float angle, float speed, float sharpness, float start, out float4 a, out float4 b)
{
    float k = 6.2831853 / max(0.1, waveLength);
    float2 dir;
    sincos(angle, dir.y, dir.x);
    a = float4(dir * k, sqrt(9.81 * k) * speed, start);
    b = float4(height, sharpness, k, rcp(k));
}

// A variation: from the table, or, for water that has no place in it, worked out from the settings of the material (a and b).
SM_WavePair SM_Variation(int row, int i, float use, float4 a, float4 b, float chaos, float waveLength, float pairs, float ratio, float2 starts)
{
    SM_WavePair v = (SM_WavePair)0;
    v.chaos = chaos;
    [branch] if (row >= 0)
    {
        int at = row + 3 + i * 4;
        v.a1 = _SMWaveTable[at];
        v.b1 = _SMWaveTable[at + 1];
        v.a2 = _SMWaveTable[at + 2];
        v.b2 = _SMWaveTable[at + 3];
    }
    else if (use > 0.5)
    {
        float angle = radians(_WaveDirection + a.w), spread = radians(b.x) * 0.5 * pairs, l = a.z * waveLength, speed = b.y * _WaveSpeed;
        SM_MakeWave(a.y * lerp(0.65, 0.6, pairs), l, angle + spread, speed, b.z, starts.x, v.a1, v.b1);
        SM_MakeWave(a.y * 0.4 * pairs, l * ratio, angle - spread, speed, b.z, starts.y, v.a2, v.b2);
    }
    return v;
}

// How much of a wave shows at this spacing of the points: too short ones are left out.
float SM_Shows(SM_WaveSum w, float4 b) { return saturate(6.2831853 * b.w * w.perCell - 1.0); }

// One wave. bend: how far its crests are moved (metres) and the slope of that; swell: factor on its height, and the slope of that.
void SM_AddWave(inout SM_WaveSum w, float4 a, float4 b, float3 bend, float3 swell)
{
    float height = b.x * w.height * SM_Shows(w, b), s, c;
    sincos(dot(a.xy, w.rest) + b.z * bend.x - a.z * w.time + a.w, s, c);
    float2 dir = a.xy * b.w, climb = a.xy + b.z * bend.yz; // climb: which way the wave really runs here
    float moved = height * swell.x * w.round * b.y;
    w.offset.y += height * swell.x * s;
    w.offset.xz += dir * (moved * c);
    w.slope.xy += height * (swell.x * c * climb + s * swell.yz);
    w.slope.z += moved * s * dot(dir, climb);
}

// Both waves of a variation. bend and groups: how the slow movements act on it.
void SM_AddVariation(inout SM_WaveSum w, SM_WavePair v, float4 bend, float4 groups)
{
    [branch] if (v.b1.x * SM_Shows(w, v.b1) > 0.0) // the second one is always shorter
    {
        float3 moved = v.chaos * float3(w.waveLength * dot(bend, w.slowSin), dot(bend, w.slowCosX), dot(bend, w.slowCosZ));
        float g = dot(groups, w.slowSin);
        float3 grown = 0.4 * v.chaos * float3(clamp(g, -1.0, 1.0), abs(g) < 1.0 ? float2(dot(groups, w.slowCosX), dot(groups, w.slowCosZ)) / w.waveLength : 0.0);
        float3 even = float3(1.0 - 0.4 * v.chaos, 0.0, 0.0);
        SM_AddWave(w, v.a1, v.b1, moved, even - grown);
        [branch] if (v.b2.x * SM_Shows(w, v.b2) > 0.0)
            SM_AddWave(w, v.a2, v.b2, moved, even + grown);
    }
}

// How steep a variation can get; ratio: 0.6 + 0.4 / that of its second wave.
float SM_Steepness(float use, float4 a, float4 b, float ratio, float pairs)
{
    return use * a.y * b.z * lerp(0.65, ratio, pairs) / max(0.01, a.z);
}

// First row of a water in the table, or -1 when it has no place there. slot: 1 and up, 0 = none.
int SM_WaveRow(float slot)
{
    int row = ((int)(slot + 0.5) - 1) * SM_WAVE_ROWS;
    return slot > 0.5 && _SMWaveTable[max(row, 0)].x > 0.5 ? row : -1;
}

// Where the water point that rests at (rest.x, still level, rest.y) is now, as an offset from there. The points move in circles
// (Gerstner waves), so crests are narrow and troughs wide. slope = (d height / dx, d height / dz, how much the water is squeezed together).
// height: metres; about the highest crests. waveLength: metres. cell: metres between two points of the mesh, or two pixels: waves
// too short to show at that spacing are left out. slot: the water's place in the table. gust: 0 calm ... 1 lively place, for the ripples.
float3 SM_WaveOffset(float2 rest, float time, float height, float waveLength, float cell, float slot, out float3 slope, out float gust)
{
    slope = 0.0;
    gust = 0.5;
    int row = SM_WaveRow(slot);
    SM_WaveSum w = (SM_WaveSum)0;
    float3 on1 = 0.0, on2 = 0.0;
    float2 chaos12;
    float4 chaos36;
    float any, steep, sharpness, slowSpeed, chaosOfAll, pairs = 1.0;
    w.waveLength = max(0.1, waveLength);
    [branch] if (row >= 0)
    {
        float4 first = _SMWaveTable[row], second = _SMWaveTable[row + 1];
        any = first.x - 1.0;
        w.waveLength = first.y;
        steep = first.z;
        sharpness = first.w;
        slowSpeed = second.x;
        chaosOfAll = second.y;
        chaos12 = second.zw;
        chaos36 = _SMWaveTable[row + 2];
    }
    else
    {
        // The first variations that are switched on, as many as the player's settings allow.
        float most = _SMWaterLess.y < 0.5 ? 6.0 : _SMWaterLess.y < 1.5 ? 3.0 : _SMWaterLess.y < 2.5 ? 2.0 : 0.0;
        on1 = float3(_Wave1A.x * _Wave1A.y, _Wave2A.x * _Wave2A.y, _Wave3A.x * _Wave3A.y) > 1e-4 ? 1.0 : 0.0;
        on2 = float3(_Wave4A.x * _Wave4A.y, _Wave5A.x * _Wave5A.y, _Wave6A.x * _Wave6A.y) > 1e-4 ? 1.0 : 0.0;
        float3 before1 = float3(0.0, on1.x, on1.x + on1.y), before2 = dot(on1, 1.0) + float3(0.0, on2.x, on2.x + on2.y);
        on1 *= before1 < most ? 1.0 : 0.0;
        on2 *= before2 < most ? 1.0 : 0.0;
        any = dot(on1 + on2, 1.0);
        pairs = _SMWaterLess.y < 1.5 ? 1.0 : 0.0;
        steep = SM_Steepness(on1.x, _Wave1A, _Wave1B, 1.1194805, pairs) + SM_Steepness(on1.y, _Wave2A, _Wave2B, 1.0819277, pairs)
            + SM_Steepness(on1.z, _Wave3A, _Wave3B, 1.1633803, pairs) + SM_Steepness(on2.x, _Wave4A, _Wave4B, 1.1063291, pairs)
            + SM_Steepness(on2.y, _Wave5A, _Wave5B, 1.1882353, pairs) + SM_Steepness(on2.z, _Wave6A, _Wave6B, 1.1405405, pairs);
        steep *= 6.2831853 / w.waveLength;
        sharpness = _WaveSharpness;
        slowSpeed = sqrt(9.81 / w.waveLength) * _WaveSpeed;
        chaosOfAll = _WaveChaos * pairs;
        chaos12 = saturate(float2(_Wave1B.w, _Wave2B.w) * chaosOfAll);
        chaos36 = saturate(float4(_Wave3B.w, _Wave4B.w, _Wave5B.w, _Wave6B.w) * chaosOfAll);
    }
    float3 result = 0.0;
    [branch] if (any * height > 1e-5)
    {
        w.rest = rest;
        w.time = time;
        w.height = height;
        w.perCell = rcp(max(1e-4, cell * 2.0));
        w.round = min(sharpness, 0.85 / max(steep * height, 1e-4)); // more would fold the crests over
        [branch] if (chaosOfAll > 0.0)
        {
            float4 slow = (SM_SlowX * rest.x + SM_SlowZ * rest.y) / w.waveLength - SM_SlowSpeed * (slowSpeed * time) + SM_SlowStart, c;
            sincos(slow, w.slowSin, c);
            w.slowCosX = c * SM_SlowX;
            w.slowCosZ = c * SM_SlowZ;
            gust = saturate(0.5 + chaosOfAll * dot(w.slowSin, float4(0.22, -0.18, 0.2, 0.2)));
        }
        SM_AddVariation(w, SM_Variation(row, 0, on1.x, _Wave1A, _Wave1B, chaos12.x, w.waveLength, pairs, 0.77, float2(0.0, 2.4)), float4(0.05, 0.06, 0.07, 0.08), float4(0.6, 0.3, -0.4, 0.3));
        SM_AddVariation(w, SM_Variation(row, 1, on1.y, _Wave2A, _Wave2B, chaos12.y, w.waveLength, pairs, 0.83, float2(1.7, 5.1)), float4(0.05, -0.06, 0.07, -0.08), float4(-0.3, 0.6, 0.3, 0.4));
        SM_AddVariation(w, SM_Variation(row, 2, on1.z, _Wave3A, _Wave3B, chaos36.x, w.waveLength, pairs, 0.71, float2(4.1, 0.6)), float4(-0.05, 0.06, 0.07, -0.08), float4(0.4, -0.4, 0.6, 0.2));
        SM_AddVariation(w, SM_Variation(row, 3, on2.x, _Wave4A, _Wave4B, chaos36.y, w.waveLength, pairs, 0.79, float2(2.6, 3.8)), float4(0.05, 0.06, -0.07, -0.08), float4(-0.6, 0.2, 0.3, 0.5));
        SM_AddVariation(w, SM_Variation(row, 4, on2.y, _Wave5A, _Wave5B, chaos36.z, w.waveLength, pairs, 0.68, float2(5.3, 1.2)), float4(-0.05, 0.06, -0.07, 0.08), float4(0.3, 0.5, 0.4, -0.4));
        SM_AddVariation(w, SM_Variation(row, 5, on2.z, _Wave6A, _Wave6B, chaos36.w, w.waveLength, pairs, 0.74, float2(3.3, 5.9)), float4(0.05, -0.06, -0.07, 0.08), float4(0.5, -0.5, 0.3, -0.3));
        slope = w.slope;
        result = w.offset;
    }
    return result;
}

float3 SM_WaveNormal(float3 slope)
{
    return normalize(float3(-slope.x, max(0.05, 1.0 - slope.z), -slope.y));
}

// The slow swell of the whole surface that makes the waterline creep up and down the bank.
float SM_Swell(float2 rest, float time, float height)
{
    height *= _SMWaterLess.y < 2.5 ? 1.0 : 0.0; // no waves at all: it stands still
    return height * (0.6 * sin(time * 0.85 + rest.x * 0.11 + rest.y * 0.07) + 0.4 * sin(time * 0.53 - rest.x * 0.05 + rest.y * 0.09));
}

// A small pond has shorter waves than a lake. size: the wave size of a WaterBasin (0-1).
float SM_WaveLengthIn(float waveLength, float size) { return waveLength * lerp(0.5, 1.0, saturate(size)); }

// Height of the surface above the still level straight over a world point (the points move sideways too, so it is searched for).
float SM_WaveHeightAt(float2 xz, float time, float height, float waveLength, float cell, float slot, float swell)
{
    float3 slope;
    float gust;
    float2 rest = xz;
    float3 offset = SM_WaveOffset(rest, time, height, waveLength, cell, slot, slope, gust);
    [unroll]
    for (int i = 0; i < 3; i++)
    {
        rest = xz - offset.xz;
        offset = SM_WaveOffset(rest, time, height, waveLength, cell, slot, slope, gust);
    }
    return offset.y + SM_Swell(rest, time, swell);
}

#endif
