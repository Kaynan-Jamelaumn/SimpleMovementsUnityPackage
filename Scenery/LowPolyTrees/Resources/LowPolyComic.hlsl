#ifndef LOW_POLY_COMIC_INCLUDED
#define LOW_POLY_COMIC_INCLUDED

// What the comic shaders of the low-poly trees share: the light as a comic knows it. A place lies in the sun or in the shade, with
// a hard edge between them; how bright the sun and the sky are only makes the whole drawing lighter or darker.

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

// URP 17.1 (Unity 6.1) renamed what tells that lights are kept in clusters.
#if defined(USE_CLUSTER_LIGHT_LOOP)
#define COMIC_CLUSTERED USE_CLUSTER_LIGHT_LOOP
#define COMIC_SUBTRACTIVE_CHECK CLUSTER_LIGHT_LOOP_SUBTRACTIVE_LIGHT_CHECK
#else
#define COMIC_CLUSTERED USE_FORWARD_PLUS
#define COMIC_SUBTRACTIVE_CHECK FORWARD_PLUS_SUBTRACTIVE_LIGHT_CHECK
#endif

// The light of the sky, the same all over: a drawing is not lit from below.
half3 ComicSky()
{
    return max(half3(0, 0, 0), SampleSH(half3(0, 1, 0)) * 0.55h + SampleSH(half3(0, -1, 0)) * 0.2h + SampleSH(half3(0.7071h, 0, 0.7071h)) * 0.25h);
}

// 0 or 1, with an edge one pixel wide.
half ComicStep(half edge, half value)
{
    half wide = max(fwidth(value), 0.0001h);
    return smoothstep(edge - wide, edge + wide, value);
}

// The same for a flat face, which has one value all over.
half ComicFaceStep(half edge, half value)
{
    return smoothstep(edge - 0.015h, edge + 0.015h, value);
}

struct ComicSun
{
    half3 color;
    half3 direction;
    half open;      // 1 where nothing stands between here and the sun
};

ComicSun ComicGetSun(float3 positionWS, float2 screenUV)
{
#if defined(_MAIN_LIGHT_SHADOWS_SCREEN)
    float4 shadowCoord = float4(screenUV, 0, 1);
#else
    float4 shadowCoord = TransformWorldToShadowCoord(positionWS);
#endif
    Light sun = GetMainLight(shadowCoord, positionWS, half4(1, 1, 1, 1));
    ComicSun s;
    s.color = sun.color;
    s.direction = sun.direction;
    s.open = smoothstep(0.42h, 0.58h, sun.shadowAttenuation * sun.distanceAttenuation);
    return s;
}

// Lamps, torches and spells: each lights what faces it, with a hard edge, too.
half3 ComicLamps(float3 positionWS, half3 normalWS, float2 screenUV)
{
    half3 light = 0;
#if defined(_ADDITIONAL_LIGHTS)
    InputData inputData = (InputData)0;
    inputData.positionWS = positionWS;
    inputData.normalWS = normalWS;
    inputData.normalizedScreenSpaceUV = screenUV;
    half4 shadowMask = half4(1, 1, 1, 1);
    uint lights = GetAdditionalLightsCount();
    #if COMIC_CLUSTERED
    [loop] for (uint lightIndex = 0; lightIndex < min(URP_FP_DIRECTIONAL_LIGHTS_COUNT, MAX_VISIBLE_LIGHTS); lightIndex++)
    {
        COMIC_SUBTRACTIVE_CHECK
        Light lamp = GetAdditionalLight(lightIndex, inputData.positionWS, shadowMask);
        light += lamp.color * (lamp.distanceAttenuation * lamp.shadowAttenuation * (0.25h + 0.75h * ComicFaceStep(0.05h, dot(normalWS, lamp.direction))));
    }
    #endif
    LIGHT_LOOP_BEGIN(lights)
        Light lamp = GetAdditionalLight(lightIndex, inputData.positionWS, shadowMask);
        light += lamp.color * (lamp.distanceAttenuation * lamp.shadowAttenuation * (0.25h + 0.75h * ComicFaceStep(0.05h, dot(normalWS, lamp.direction))));
    LIGHT_LOOP_END
#endif
    return light;
}

#endif
