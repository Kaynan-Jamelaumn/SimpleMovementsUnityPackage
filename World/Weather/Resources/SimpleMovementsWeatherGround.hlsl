// What the weather leaves on everything out there: wet and dark after rain, white after snow, dry under a roof, rings on the water. The
// ground, the grass, the trees, the stones and the water include it, so they all agree. No include of a render pipeline here.
//
// WeatherSystem.cs sets these for all shaders; without one they are 0 and nothing happens.
#ifndef SIMPLEMOVEMENTS_WEATHER_GROUND_INCLUDED
#define SIMPLEMOVEMENTS_WEATHER_GROUND_INCLUDED

float _SMWeatherWetness;    // how wet the ground is (0-1)
float _SMWeatherSnow;       // how much snow lies (0-1)
float _SMWeatherRain;       // how hard it rains right now (0-1)
float4 _SMWeatherSky;       // the light of the clouded sky (linear), a: how much of the sky is clouded
float _SMSnowCaps;          // 1: there is always snow above the height _SMSnowLine
float _SMSnowLine;
// Rain and snow are the weather where the viewer is, so they fade out with the distance from it: viewer x, viewer z, radius of the full
// strength, 1 / how far it fades; radius 0 = everywhere.
float4 _SMWeatherArea;

// Made by WeatherCover.cs: for every half metre around the camera the height of the first thing under the open sky (r), and what
// it is (g: 0 = something solid, 1 = water, -1 = nothing there or not known yet).
Texture2D _SMWeatherCover;
float4 _SMWeatherCoverArea; // middle (world x, z), how far it reaches (m), squares per metre; reach 0 = there is no map
float4 _SMWeatherCoverSize; // squares across (a power of two)

float2 SMW_CoverCell(int2 cell)
{
    return _SMWeatherCover.Load(int3(cell & ((int)_SMWeatherCoverSize.x - 1), 0)).rg;
}

/// 1 where the weather around the viewer counts, less and less farther away.
float SMW_Here(float2 xz)
{
    return _SMWeatherArea.z > 0.0 ? 1.0 - saturate((distance(xz, _SMWeatherArea.xy) - _SMWeatherArea.z) * _SMWeatherArea.w) : 1.0;
}

/// How steep something is: metres up for every metre along.
float SMW_Slope(float3 normalWS) { return length(normalWS.xz) / max(abs(normalWS.y), 0.12); }

/// 0 under a roof or a bridge, 1 under the open sky. Known around the camera only; farther away everything counts as open. slope: of the
/// ground there, so that the next square of a steep hillside, which is higher, does not count as a roof.
float SMW_Open(float3 positionWS, float slope)
{
    float open = 1.0;
    float2 off = abs(positionWS.xz - _SMWeatherCoverArea.xy);
    float known = saturate((_SMWeatherCoverArea.z - max(off.x, off.y)) * 0.2);
    [branch] if (known > 0.0)
    {
        float2 at = positionWS.xz * _SMWeatherCoverArea.w - 0.5, low = floor(at), f = at - low;
        int2 cell = (int2)low;
        float4 high = float4(SMW_CoverCell(cell).r, SMW_CoverCell(cell + int2(1, 0)).r, SMW_CoverCell(cell + int2(0, 1)).r, SMW_CoverCell(cell + int2(1, 1)).r);
        float4 under = saturate((high - positionWS.y - 0.7 - 0.8 * slope) * 1.5);
        f = f * f * (3.0 - 2.0 * f);
        open = 1.0 - known * lerp(lerp(under.x, under.y, f.x), lerp(under.z, under.w, f.x), f.y);
    }
    return open;
}

/// Soft noise (0-1): snow does not lie evenly.
float SMW_Drift(float2 xz)
{
    float2 p = xz * 0.15 + 7.3, i = floor(p), f = p - i, u = f * f * (3.0 - 2.0 * f);
    float4 q = frac(float4(i.x, i.x + 1.0, i.y, i.y + 1.0) * float4(123.34, 123.34, 456.21, 456.21));
    float4 a = q.xyxy, b = q.zzww, d = a * (a + 45.32) + b * (b + 45.32);
    float4 h = frac((a + d) * (b + d));
    return lerp(lerp(h.x, h.y, u.x), lerp(h.z, h.w, u.x), u.y);
}

/// How white something is (0-1): snow that has settled, and the snow that always lies up high. up: how much it faces up (1 = level).
float SMW_Snow(float3 positionWS, float up, float open)
{
    float snow = 0.0;
    [branch] if (_SMWeatherSnow > 0.001 || _SMSnowCaps > 0.5)
    {
        float flatness = saturate((up - 0.5) / 0.35), drift = SMW_Drift(positionWS.xz);
        float settled = saturate(_SMWeatherSnow * open * (1.4 + 0.8 * (0.5 - drift)) - (1.0 - flatness) * 0.8);
        float caps = _SMSnowCaps * saturate((positionWS.y + (drift - 0.5) * 24.0 - _SMSnowLine) / 25.0) * saturate(flatness * 1.5);
        snow = saturate(max(settled, caps));
    }
    return snow;
}

#define SMW_SNOW_COLOR float3(0.9, 0.92, 0.95)

/// Does the weather leave anything on things right now? (To skip the rest.)
bool SMW_Leaves() { return _SMWeatherWetness + _SMWeatherSnow > 0.001 || _SMSnowCaps > 0.5; }

/// Where drops hit the water rings run out: what they add to the slope of its surface.
float2 SMW_RainRings(float2 xz, float time)
{
    float2 slope = 0.0;
    [unroll]
    for (int i = 0; i < 2; i++)
    {
        float2 at = xz * (i == 0 ? 2.7 : 4.1) + 17.3 * i, cell = floor(at), f = at - cell;
        float3 h = frac(float3(cell.xyx) * float3(0.1031, 0.1030, 0.0973) + 0.37 * i);
        h += dot(h, h.yzx + 33.33);
        h = frac((h.xxy + h.yzz) * h.zyx);
        // Every cell has one drop after the other, each at another place of it.
        float clock = time * (1.1 + 0.7 * h.z) + h.x * 11.0, turn = floor(clock), age = clock - turn;
        float2 place = 0.32 + 0.36 * frac(h.xy + turn * float2(0.7548777, 0.5698403)), off = f - place;
        float far = length(off), ring = far - 0.34 * age;
        slope += off / max(far, 1e-3) * (sin(ring * 46.0) * exp(-ring * ring * 420.0) * (1.0 - age) * (1.0 - age) * step(frac(h.y + turn * 0.6180340), 0.25 + 0.75 * _SMWeatherRain));
    }
    return slope;
}

#endif
