// What the shaders of the weather share: the soft noise, and the map of what lies under the open sky around the camera.
#ifndef SIMPLEMOVEMENTS_WEATHER_INCLUDED
#define SIMPLEMOVEMENTS_WEATHER_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
#include "SimpleMovementsWeatherGround.hlsl"

// Made by WeatherNoise.cs, it repeats without a seam: r = falling streaks, g = flakes, b = billows, a = finer billows.
TEXTURE2D(_SMWeatherNoise); SAMPLER(sampler_SMWeatherNoise);

float4 _SMWaterScene;       // from WaterPipeline.cs: x = 1 when the scene's depth is ready for transparent things, -1 when not

#define SMW_NOWHERE -10000.0

bool SMW_OnMap(float2 xz)
{
    float2 off = abs(xz - _SMWeatherCoverArea.xy);
    return max(off.x, off.y) < _SMWeatherCoverArea.z;
}

// Height of what the weather falls on at a place, and what that is.
float2 SMW_Cover(float2 xz)
{
    [branch] if (!SMW_OnMap(xz))
        return float2(SMW_NOWHERE, -1.0);
    return SMW_CoverCell((int2)floor(xz * _SMWeatherCoverArea.w));
}

// The same between the squares: smooth on slopes, still a sharp edge at a roof.
float2 SMW_CoverSmooth(float2 xz)
{
    [branch] if (!SMW_OnMap(xz))
        return float2(SMW_NOWHERE, -1.0);
    float2 at = xz * _SMWeatherCoverArea.w - 0.5, low = floor(at), f = at - low;
    int2 cell = (int2)low;
    float2 a = SMW_CoverCell(cell), b = SMW_CoverCell(cell + int2(1, 0)), c = SMW_CoverCell(cell + int2(0, 1)), d = SMW_CoverCell(cell + int2(1, 1));
    float2 own = f.y < 0.5 ? (f.x < 0.5 ? a : b) : (f.x < 0.5 ? c : d);
    float4 h = float4(a.x, b.x, c.x, d.x);
    h = abs(h - own.x) < 0.9 ? h : own.xxxx;
    return float2(lerp(lerp(h.x, h.y, f.x), lerp(h.z, h.w, f.x), f.y), own.y);
}

// 0 on the ground and behind things, 1 well in front of them: soft clouds do not end in a sharp line there.
float SMW_Soft(float4 positionCS, float3 positionWS, float depth, float soft)
{
    float above = saturate((positionWS.y - SMW_CoverSmooth(positionWS.xz).x) / soft);
    [branch] if (_SMWaterScene.x > 0.5)
    {
        float scene = LinearEyeDepth(SampleSceneDepth(GetNormalizedScreenSpaceUV(positionCS)), _ZBufferParams);
        above = min(above, saturate((scene - depth) / soft));
    }
    return above;
}

#endif
