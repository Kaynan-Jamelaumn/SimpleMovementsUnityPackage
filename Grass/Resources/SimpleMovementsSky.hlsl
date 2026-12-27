// URP's lighting with the light of the sky for grass and trees: include it instead of Lighting.hlsl, after Core.hlsl.
//
// Unity fills in the sky's light and reflections (unity_SHAr..., unity_SpecCube0) for ordinary objects only. What is drawn
// from lists or as instances finds zeros there, so SkyLight.cs passes the light on.
#ifndef SIMPLEMOVEMENTS_SKY_INCLUDED
#define SIMPLEMOVEMENTS_SKY_INCLUDED

// Reflections come from the sky's own cube map, which is there for every way of drawing. Textures and their numbers are
// declared in Core.hlsl, so this only changes which ones URP's lighting reads.
#undef samplerunity_SpecCube0
#define unity_SpecCube0 _GlossyEnvironmentCubeMap
#define samplerunity_SpecCube0 sampler_GlossyEnvironmentCubeMap
#define unity_SpecCube0_HDR _GlossyEnvironmentCubeMap_HDR

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

float4 _SimpleMovementsSky[7];  // [6].w: 1 when it is known

half3 SkyLight(float3 normal)
{
#if defined(_GRASS_INDIRECT) || defined(_TREE_INDIRECT) || defined(INSTANCING_ON)
    if (_SimpleMovementsSky[6].w > 0.0)
    {
        float3 light = max(0.0, SampleSH9(_SimpleMovementsSky, normal));
    #if defined(UNITY_COLORSPACE_GAMMA)
        light = LinearToSRGB(light);
    #endif
        return (half3)light;
    }
#endif
    return (half3)max(0.0, SampleSH(normal));
}

#endif
