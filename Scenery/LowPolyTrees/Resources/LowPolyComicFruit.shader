// Comic fruit, for URP: their colour in three flat tones - shade, light, and a lighter patch towards the sun - and a white spot
// where the sun mirrors in the skin. The line round them is a second material on the same mesh (Low Poly Trees/Ink).
//
// It is in a Resources folder so it is always included in builds.
Shader "Low Poly Trees/Comic Fruit"
{
    Properties
    {
        [MainTexture] [NoScaleOffset] _BaseMap ("Fruit Palette", 2D) = "grey" {}
        [MainColor] _BaseColor ("Tint", Color) = (1, 1, 1, 1)
        [NoScaleOffset] _EmissionMap ("Glow Palette", 2D) = "black" {}
        [HDR] _EmissionColor ("Glow", Color) = (0, 0, 0, 1)

        [Header(Tones)]
        _ShadeTint ("Colour In The Shade", Color) = (0.50, 0.44, 0.64, 1)
        _SunTint ("Colour In The Sun", Color) = (1.0, 0.98, 0.92, 1)
        _Patch ("The Lighter Patch", Range(0, 1)) = 0.55
        _PatchSize ("Its Size", Range(0, 1)) = 0.3
        _Spot ("The White Spot", Range(0, 1)) = 1
        _SpotSize ("Its Size", Range(0, 0.2)) = 0.032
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
        SAMPLER(sampler_BaseMap);
        TEXTURE2D(_EmissionMap);

        CBUFFER_START(UnityPerMaterial)
            half4 _BaseColor;
            half4 _EmissionColor;
            half4 _ShadeTint;
            half4 _SunTint;
            half _Patch;
            half _PatchSize;
            half _Spot;
            half _SpotSize;
            half _Brightness;
        CBUFFER_END

        struct ComicAttributes
        {
            float4 positionOS : POSITION;
            float3 normalOS : NORMAL;
            half4 color : COLOR;        // a: 1 on the skin, which shines; 0.7 on a skin cut like a gem; 0 on stalk and leaves
            float2 uv : TEXCOORD0;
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
            #pragma vertex ComicFruitVertex
            #pragma fragment ComicFruitFragment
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
                half4 normalWS : TEXCOORD2;         // w: does it shine?
                half3 sky : TEXCOORD3;              // and lamps, where they are worked out at the vertices
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings ComicFruitVertex(ComicAttributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                output.positionCS = TransformWorldToHClip(positionWS);
                output.positionWS = float4(positionWS, ComputeFogFactor(output.positionCS.z));
                output.uv = input.uv;
                output.normalWS = half4((half3)ComicNormal(input), input.color.a);
                output.sky = ComicSky() + VertexLighting(positionWS, output.normalWS.xyz);
                return output;
            }

            half4 ComicFruitFragment(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float3 positionWS = input.positionWS.xyz;
                float2 screenUV = GetNormalizedScreenSpaceUV(input.positionCS);
                half3 normalWS = normalize(input.normalWS.xyz);
                // Cut like a gem: its normals are smooth for the line round it, its facets are flat.
                float3 facet = cross(ddy(positionWS), ddx(positionWS));
                facet *= rsqrt(max(dot(facet, facet), 1e-20));
                facet = dot(facet, _WorldSpaceCameraPos - positionWS) < 0.0 ? -facet : facet;
                normalWS = abs(input.normalWS.w - 0.7h) < 0.1h ? (half3)facet : normalWS;
                half3 view = (half3)SafeNormalize(GetWorldSpaceViewDir(positionWS));
                ComicSun sun = ComicGetSun(positionWS, screenUV);
                half facing = dot(normalWS, sun.direction);
                half mirror = dot(normalWS, (half3)SafeNormalize(sun.direction + view));
                half lit = ComicStep(0.05h, facing) * sun.open;
                half bright = ComicStep(1.0h - _PatchSize, facing) * lit;
                half spot = ComicStep(1.0h - _SpotSize, mirror) * lit * step(0.5h, input.normalWS.w);

                half3 skin = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).rgb * _BaseColor.rgb;
                half3 albedo = skin * lerp(_ShadeTint.rgb, _SunTint.rgb, lit);
                albedo = lerp(albedo, min(skin * 1.45h + 0.03h, 1.0h), bright * _Patch);
                albedo = lerp(albedo, half3(1.0, 0.98, 0.94), spot * _Spot);

                half3 light = input.sky + sun.color * lerp(0.42h, 0.8h, lit) + ComicLamps(positionWS, normalWS, screenUV);
                half3 color = albedo * light * _Brightness;
                color += SAMPLE_TEXTURE2D(_EmissionMap, sampler_BaseMap, input.uv).rgb * _EmissionColor.rgb;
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
