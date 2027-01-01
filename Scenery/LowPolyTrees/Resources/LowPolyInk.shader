// The ink lines round comic trees and fruit, for URP: the shape once more, a little larger and turned inside out, so only a rim of
// it is seen behind the drawing. Its normals have to be smooth, or the line breaks at the corners: trees bring a mesh of their
// own for it (LowPolyTreeLooks.FillInk), the round fruit are smooth as they are.
//
// It is in a Resources folder so it is always included in builds.
Shader "Low Poly Trees/Ink"
{
    Properties
    {
        [MainColor] _BaseColor ("Ink", Color) = (0.05, 0.05, 0.07, 1)
        _Width ("Width In The World (m)", Range(0, 0.1)) = 0.022
        _MostPixels ("At Most As Wide As (pixels of a screen 1080 high)", Range(0.5, 12)) = 3
    }

    SubShader
    {
        PackageRequirements { "com.unity.render-pipelines.universal": "12.0" }
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry+1" "IgnoreProjector"="True" }
        Cull Front

        HLSLINCLUDE
        #pragma target 3.5
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            half4 _BaseColor;
            float _Width;
            float _MostPixels;
        CBUFFER_END

        struct ComicAttributes
        {
            float4 positionOS : POSITION;
            float3 normalOS : NORMAL;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };

        float3 ComicNormal(ComicAttributes input) { return TransformObjectToWorldNormal(input.normalOS); }

        float3 InkPosition(ComicAttributes input)
        {
            float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
            // How large a pixel is there, in metres.
            float depth = abs(TransformWorldToView(positionWS).z);
            float pixel = (unity_OrthoParams.w > 0.5 ? 2.0 * unity_OrthoParams.y : 2.0 * depth / max(abs(UNITY_MATRIX_P._m11), 1e-4)) / _ScreenParams.y;
            // As wide as the brush close by, never wider than some pixels; and it thins out before it is finer than the screen can show.
            float wide = min(_Width, _MostPixels * pixel * _ScreenParams.y / 1080.0);
            wide *= smoothstep(0.15, 0.7, wide / max(pixel, 1e-6));
            return positionWS + ComicNormal(input) * wide;
        }

        float4 ComicClip(ComicAttributes input)
        {
            float4 positionCS = TransformWorldToHClip(InkPosition(input));
            // A hair further away than the drawing itself.
        #if UNITY_REVERSED_Z
            positionCS.z -= 0.00005 * positionCS.w;
        #else
            positionCS.z += 0.0001 * positionCS.w;
        #endif
            return positionCS;
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForwardOnly" }

            HLSLPROGRAM
            #pragma vertex InkVertex
            #pragma fragment InkFragment
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            #include "LowPolyComic.hlsl"

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half4 color : TEXCOORD0;            // w: fog
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings InkVertex(ComicAttributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.positionCS = ComicClip(input);
                // Coloured ink does not shine in the dark.
                half3 light = ComicSky() + _MainLightColor.rgb;
                output.color = half4(_BaseColor.rgb * saturate(max(light.r, max(light.g, light.b))), ComputeFogFactor(output.positionCS.z));
                return output;
            }

            half4 InkFragment(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                return half4(MixFog(input.color.rgb, input.color.w), 1);
            }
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
