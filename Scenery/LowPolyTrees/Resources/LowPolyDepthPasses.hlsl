#ifndef LOW_POLY_DEPTH_PASSES_INCLUDED
#define LOW_POLY_DEPTH_PASSES_INCLUDED

// The passes that only tell how far away something is, and which way it faces. The shader that includes this says where a point
// of its mesh is: float3 ComicPosition(ComicAttributes input), and which way it faces: float3 ComicNormal(ComicAttributes input).

struct ComicDepthVaryings
{
    float4 positionCS : SV_POSITION;
    float3 normalWS : TEXCOORD0;
    UNITY_VERTEX_OUTPUT_STEREO
};

ComicDepthVaryings ComicDepthVertex(ComicAttributes input)
{
    ComicDepthVaryings output = (ComicDepthVaryings)0;
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
    output.positionCS = ComicClip(input);
    output.normalWS = ComicNormal(input);
    return output;
}

half4 ComicDepthFragment(ComicDepthVaryings input) : SV_Target
{
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
    return input.positionCS.z;
}

half4 ComicNormalsFragment(ComicDepthVaryings input) : SV_Target
{
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
    float3 normalWS = SafeNormalize(input.normalWS);
#if defined(_GBUFFER_NORMALS_OCT)
    float2 oct = saturate(PackNormalOctQuadEncode(normalWS) * 0.5 + 0.5);
    return half4(PackFloat2To888(oct), 0);
#else
    return half4(normalWS, 0);
#endif
}

#endif
