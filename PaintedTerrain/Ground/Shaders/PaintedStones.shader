// The stones that stand on a painted terrain (PaintedStones.cs). They take their colours from the picture of the ground they stand on,
// with the same large areas, so a stone fits over its picture. Every face is flat, as on low-poly models.
Shader "SimpleMovements/Painted Stones"
{
    Properties
    {
        [MainTexture] _BaseMap ("Picture Of The Ground", 2D) = "grey" {}
        [MainColor] _BaseColor ("Colour", Color) = (1, 1, 1, 1)
        _Smoothness ("Smoothness", Range(0, 1)) = 0.12
        [HideInInspector] _AreaStrength ("Large Areas: Strength", Range(0, 1)) = 0
        [HideInInspector] _AreaSize ("Large Areas: Size (m)", Range(5, 200)) = 34
        [HideInInspector] _Reach ("Seen Up To (m)", Float) = 45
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

        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _BaseColor;
            half _Smoothness;
            float _AreaStrength;
            float _AreaSize;
            float _Reach;
        CBUFFER_END

        // The areas are settings of this material, too.
        #define PAINTED_GROUND_OWN_AREAS
        #include "PaintedGround.hlsl"
        #include "../../../Procedural/World/Weather/Resources/SimpleMovementsWeatherGround.hlsl"

        struct StoneAttributes
        {
            float4 positionOS : POSITION;
            float4 uv : TEXCOORD0;      // xy: the place in the picture, z: height over the ground (m), w: 1 at the top, 0 at the foot
            half4 color : COLOR;        // every stone is a little different (0.5 = as painted)
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };

        // The last stones sink into the ground, so none appears suddenly.
        float3 StonePosition(StoneAttributes input)
        {
            float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
            float gone = smoothstep(_Reach * 0.72, _Reach * 0.98, distance(positionWS, _WorldSpaceCameraPos));
            positionWS.y -= gone * (max(input.uv.z, 0.0) + 0.02);
            return positionWS;
        }

        // The direction the flat face looks to.
        half3 StoneNormal(float3 positionWS)
        {
            float3 n = cross(ddy(positionWS), ddx(positionWS));
            n = n * rsqrt(max(dot(n, n), 1e-20));
            return (half3)(dot(n, _WorldSpaceCameraPos - positionWS) < 0.0 ? -n : n);
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForwardOnly" }

            HLSLPROGRAM
            #pragma vertex StoneVertex
            #pragma fragment StoneFragment
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fragment _ _LIGHT_COOKIES
            // URP 17.1 (Unity 6.1) renamed this keyword.
            #if UNITY_VERSION >= 600010
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #else
            #pragma multi_compile _ _FORWARD_PLUS
            #endif
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float4 positionWS : TEXCOORD0;      // w: fog
                float3 uv : TEXCOORD1;              // z: 1 at the top of the stone
                nointerpolation half3 tint : TEXCOORD2;
                half3 lamps : TEXCOORD3;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings StoneVertex(StoneAttributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                float3 positionWS = StonePosition(input);
                output.positionCS = TransformWorldToHClip(positionWS);
                output.positionWS = float4(positionWS, ComputeFogFactor(output.positionCS.z));
                output.uv = float3(input.uv.xy, input.uv.w);
                output.tint = input.color.rgb * 2.0h;
                output.lamps = VertexLighting(positionWS, half3(0, 1, 0));
                return output;
            }

            half4 StoneFragment(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float3 positionWS = input.positionWS.xyz;

                InputData inputData = (InputData)0;
                inputData.positionWS = positionWS;
                inputData.normalWS = StoneNormal(positionWS);
                inputData.viewDirectionWS = SafeNormalize(_WorldSpaceCameraPos - positionWS);
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
            #if defined(_MAIN_LIGHT_SHADOWS_SCREEN)
                inputData.shadowCoord = float4(inputData.normalizedScreenSpaceUV, 0, 1);
            #else
                inputData.shadowCoord = TransformWorldToShadowCoord(positionWS);
            #endif
                inputData.fogCoord = input.positionWS.w;
                inputData.vertexLighting = input.lamps;
                inputData.shadowMask = half4(1, 1, 1, 1);
                inputData.bakedGI = SampleSH(inputData.normalWS);

                half3 area = lerp(half3(1, 1, 1), GroundArea(positionWS.xz), 0.55);
                SurfaceData surface = (SurfaceData)0;
                surface.albedo = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv.xy).rgb * _BaseColor.rgb * input.tint * area;
                surface.smoothness = _Smoothness;
                surface.normalTS = half3(0, 0, 1);
                surface.occlusion = lerp(0.5h, 1.0h, saturate((half)input.uv.z)); // darker at the foot
                surface.albedo *= lerp(0.8h, 1.0h, saturate((half)input.uv.z));
                [branch] if (SMW_Leaves()) // wet and shiny after rain, white in the snow like the ground it stands on
                {
                    float here = SMW_Here(positionWS.xz) * SMW_Open(positionWS, 1.2), wet = 0.8 * saturate(_SMWeatherWetness) * here, snow = SMW_Snow(positionWS, inputData.normalWS.y, here);
                    surface.albedo = lerp(surface.albedo * (half)(1.0 - 0.35 * wet), (half3)SMW_SNOW_COLOR, (half)snow);
                    surface.smoothness = lerp(lerp(surface.smoothness, max(surface.smoothness, 0.6h), (half)wet), 0.3h, (half)snow);
                }
                surface.alpha = 1;
                half3 color = UniversalFragmentPBR(inputData, surface).rgb;
                return half4(MixFog(color, inputData.fogCoord), 1);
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
            #pragma vertex StoneDepthVertex
            #pragma fragment StoneDepthFragment
            #pragma multi_compile_instancing

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings StoneDepthVertex(StoneAttributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.positionCS = TransformWorldToHClip(StonePosition(input));
                return output;
            }

            half4 StoneDepthFragment(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                return input.positionCS.z;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormalsOnly"
            Tags { "LightMode"="DepthNormalsOnly" }
            ZWrite On

            HLSLPROGRAM
            #pragma vertex StoneNormalsVertex
            #pragma fragment StoneNormalsFragment
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            #pragma multi_compile_instancing

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings StoneNormalsVertex(StoneAttributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.positionWS = StonePosition(input);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                return output;
            }

            half4 StoneNormalsFragment(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float3 normalWS = StoneNormal(input.positionWS);
            #if defined(_GBUFFER_NORMALS_OCT)
                float2 oct = saturate(PackNormalOctQuadEncode(normalWS) * 0.5 + 0.5);
                return half4(PackFloat2To888(oct), 0);
            #else
                return half4(normalWS, 0);
            #endif
            }
            ENDHLSL
        }
    }

    Fallback Off
}
