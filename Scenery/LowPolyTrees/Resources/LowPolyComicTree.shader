// The comic and the anime look of the low-poly trees, for URP. The trees are the same faceted ones: every facet carries its tone
// (how light it is, 0 to 1) along its palette, and its colour family across it. Here a facet takes one flat tone of its family,
// by its own and by whether the sun reaches it, with hard edges between light and shade. The lines round trunk and leaves are a
// mesh of their own (Low Poly Trees/Ink).
//
// It is in a Resources folder so it is always included in builds.
Shader "Low Poly Trees/Comic"
{
    Properties
    {
        [MainTexture] [NoScaleOffset] _BaseMap ("Palette", 2D) = "grey" {}
        [MainColor] _BaseColor ("Tint", Color) = (1, 1, 1, 1)
        [NoScaleOffset] _EmissionMap ("Glow Palette", 2D) = "black" {}
        [HDR] _EmissionColor ("Glow", Color) = (0, 0, 0, 1)

        [Header(Tones)]
        _Steps ("Flat Tones (0 = as many as the palette has)", Range(0, 16)) = 7
        _Own ("Of The Facet's Own Tone", Range(0, 1)) = 0.5
        _InShade ("Lightness In The Shade", Range(0, 1)) = 0.03
        _InSun ("Lightness In The Sun", Range(0, 1)) = 0.24
        _Facing ("Lighter Towards The Sun", Range(0, 1)) = 0.4
        _Rim ("Light Along The Edges", Range(0, 1)) = 0

        [Header(Light)]
        _SunTint ("Colour In The Sun", Color) = (1.0, 0.98, 0.92, 1)
        _ShadeTint ("Colour In The Shade", Color) = (0.86, 0.92, 1.0, 1)
        _Brightness ("Brightness", Range(0.2, 2)) = 1
    }

    SubShader
    {
        PackageRequirements { "com.unity.render-pipelines.universal": "12.0" }
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" "IgnoreProjector"="True" }

        HLSLINCLUDE
        #pragma target 3.5
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        TEXTURE2D(_BaseMap);
        TEXTURE2D(_EmissionMap);

        CBUFFER_START(UnityPerMaterial)
            half4 _BaseColor;
            half4 _EmissionColor;
            half4 _SunTint;
            half4 _ShadeTint;
            half _Steps;
            half _Own;
            half _InShade;
            half _InSun;
            half _Facing;
            half _Rim;
            half _Brightness;
        CBUFFER_END

        struct ComicAttributes
        {
            float4 positionOS : POSITION;
            float3 normalOS : NORMAL;
            float2 uv : TEXCOORD0;      // x: the facet's tone, y: its colour family
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };

        float4 ComicClip(ComicAttributes input) { return TransformObjectToHClip(input.positionOS.xyz); }
        float3 ComicNormal(ComicAttributes input) { return TransformObjectToWorldNormal(input.normalOS); }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForwardOnly" }

            HLSLPROGRAM
            #pragma vertex ComicTreeVertex
            #pragma fragment ComicTreeFragment
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _LIGHT_COOKIES
            // URP 17.1 (Unity 6.1) renamed this keyword.
            #if UNITY_VERSION >= 600010
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #else
            #pragma multi_compile _ _FORWARD_PLUS
            #endif
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            #include "LowPolyComic.hlsl"

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float4 positionWS : TEXCOORD0;      // w: fog
                float2 uv : TEXCOORD1;
                half3 normalWS : TEXCOORD2;
                half3 sky : TEXCOORD3;              // and lamps, where they are worked out at the vertices
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings ComicTreeVertex(ComicAttributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                output.positionCS = TransformWorldToHClip(positionWS);
                output.positionWS = float4(positionWS, ComputeFogFactor(output.positionCS.z));
                output.uv = input.uv;
                output.normalWS = (half3)ComicNormal(input);
                output.sky = ComicSky() + VertexLighting(positionWS, output.normalWS);
                return output;
            }

            half4 ComicTreeFragment(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float3 positionWS = input.positionWS.xyz;
                float2 screenUV = GetNormalizedScreenSpaceUV(input.positionCS);
                half3 normalWS = normalize(input.normalWS);
                ComicSun sun = ComicGetSun(positionWS, screenUV);
                half facing = dot(normalWS, sun.direction);
                half lit = ComicFaceStep(0.045h, facing) * sun.open;

                // Which of the sixteen tones of its colour family.
                half tone = _Own * (half)input.uv.x + lerp(_InShade, _InSun, lit) + _Facing * saturate(facing) * lit;
                tone = _Steps > 0.5h ? (floor(clamp(tone, 0.0h, 0.999h) * _Steps) + 0.5h) / _Steps : saturate(tone);
                float2 at = float2((floor(tone * 15.0h + 0.5h) + 0.5h) / 16.0h, input.uv.y);
                half3 albedo = SAMPLE_TEXTURE2D_LOD(_BaseMap, sampler_PointClamp, at, 0).rgb * _BaseColor.rgb;

                half3 view = (half3)SafeNormalize(GetWorldSpaceViewDir(positionWS));
                half edge = ComicFaceStep(0.575h, 1.0h - saturate(dot(normalWS, view))) * lit * _Rim;
                albedo = lerp(albedo, min(albedo * 1.35h + half3(0.06, 0.06, 0.02), 1.0h), edge);
                albedo *= lerp(_ShadeTint.rgb, _SunTint.rgb, lit);

                half3 light = input.sky + sun.color * lerp(0.34h, 0.8h, lit) + ComicLamps(positionWS, normalWS, screenUV);
                half3 color = albedo * light * _Brightness;
                color += SAMPLE_TEXTURE2D_LOD(_EmissionMap, sampler_PointClamp, input.uv, 0).rgb * _EmissionColor.rgb;
                return half4(MixFog(color, input.positionWS.w), 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode"="ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0

            HLSLPROGRAM
            #pragma vertex ComicShadowVertex
            #pragma fragment ComicShadowFragment
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #pragma multi_compile_instancing
            #include "LowPolyShadowPass.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode"="DepthOnly" }
            ZWrite On
            ColorMask R

            HLSLPROGRAM
            #pragma vertex ComicDepthVertex
            #pragma fragment ComicDepthFragment
            #pragma multi_compile_instancing
            #include "LowPolyDepthPasses.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormalsOnly"
            Tags { "LightMode"="DepthNormalsOnly" }
            ZWrite On

            HLSLPROGRAM
            #pragma vertex ComicDepthVertex
            #pragma fragment ComicNormalsFragment
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            #pragma multi_compile_instancing
            #include "LowPolyDepthPasses.hlsl"
            ENDHLSL
        }
    }

    Fallback Off
}
