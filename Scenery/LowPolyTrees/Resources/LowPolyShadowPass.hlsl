#ifndef LOW_POLY_SHADOW_PASS_INCLUDED
#define LOW_POLY_SHADOW_PASS_INCLUDED

// The shadow a comic tree or fruit casts (see LowPolyDepthPasses.hlsl for what the including shader provides).

// (CommonMaterial first: older URP versions' Shadows.hlsl uses it without including it.)
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/CommonMaterial.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

float3 _LightDirection;
float3 _LightPosition;

struct ComicShadowVaryings
{
    float4 positionCS : SV_POSITION;
};

ComicShadowVaryings ComicShadowVertex(ComicAttributes input)
{
    ComicShadowVaryings output;
    UNITY_SETUP_INSTANCE_ID(input);
    float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
#if defined(_CASTING_PUNCTUAL_LIGHT_SHADOW)
    float3 lightDirectionWS = normalize(_LightPosition - positionWS);
#else
    float3 lightDirectionWS = _LightDirection;
#endif
    output.positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, ComicNormal(input), lightDirectionWS));
#if UNITY_REVERSED_Z
    output.positionCS.z = min(output.positionCS.z, UNITY_NEAR_CLIP_VALUE);
#else
    output.positionCS.z = max(output.positionCS.z, UNITY_NEAR_CLIP_VALUE);
#endif
    return output;
}

half4 ComicShadowFragment(ComicShadowVaryings input) : SV_Target
{
    return 0;
}

#endif
