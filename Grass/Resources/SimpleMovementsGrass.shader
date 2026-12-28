// The package's grass, for URP: tufts of modelled blades that bend in the wind, drawn by a Grass Field in as few triangles
// as their size on the screen needs (Documentation/Rendering/02-Grass.md). All of the vertex work is in
// SimpleMovementsGrass.hlsl; SimpleMovementsGrassCull.compute decides which tufts are drawn and how detailed.
//
// The material also works on ordinary Mesh Renderers with the original tuft meshes. The Grass Painter window fills it in
// from the material a tuft already has. It is in a Resources folder so it is always included in builds.
Shader "SimpleMovements/Grass"
{
    Properties
    {
        [Header(Colours)]
        [MainColor] _TopColor ("Tips", Color) = (0.145, 0.455, 0.129, 1)
        _BottomColor ("Roots", Color) = (0.137, 0.498, 0.314, 1)
        _Gradient ("Gradient (1 = over the whole blade)", Range(0.1, 5)) = 1.17
        _VariationColor ("Patches (alpha: strength)", Color) = (0.293, 0.604, 0.346, 1)
        [NoScaleOffset] _VariationMap ("Patches' Noise", 2D) = "black" {}
        _VariationScale ("Patches' Scale (per metre)", Float) = 0.01
        _VariationOffset ("Patches' Offset", Vector) = (0, 0, 0, 0)

        [Header(Light)]
        _RootShade ("Darker At The Roots", Range(0, 1)) = 0
        _Translucency ("Sun Shines Through", Range(0, 1)) = 0
        [Toggle(_GRASS_PBR)] _Lit ("Reflections (like a Lit shader graph)", Float) = 0
        _Smoothness ("Smoothness (with Reflections)", Range(0, 1)) = 0

        [Header(Wind)]
        [NoScaleOffset] _WindMap ("Wind's Noise", 2D) = "gray" {}
        _WindScale ("Scale (per metre)", Float) = 0.03
        _WindDirection ("Gusts Travel To (x, z)", Vector) = (0.77, 0.64, 0, 0)
        _WindSpeed ("Speed (metres per second)", Float) = 3
        _WindLean ("Blades Lean To (x, z)", Vector) = (1, 0.84, 0, 0)
        _WindStrength ("Strength (metres)", Float) = 1
        _WindCalm ("Calm Below (of the noise)", Range(0, 1)) = 0.212
        _WindGradient ("How Much Of It Reaches The Tips", Range(0, 2)) = 0.328
        _WindStretch ("Stretch (0: blades keep their length)", Range(0, 1)) = 0
        _WindUneven ("Uneven Between Blades", Range(0, 1)) = 0.3
        _WindFlutter ("Flutter (metres)", Range(0, 0.05)) = 0.004
        _WindColor ("Colour In A Gust (alpha: strength)", Color) = (0.341, 0.631, 0.38, 0.83)

        [Header(Feet)]
        _Bending ("Bends Under Feet And Wheels", Range(0, 1)) = 1

        [Header(Texture for flowers and cards)]
        [Toggle(_GRASS_TEXTURE)] _Textured ("Use A Texture", Float) = 0
        _BaseMap ("Texture (alpha cuts holes)", 2D) = "white" {}
        _Cutoff ("Alpha Cutoff", Range(0, 1)) = 0.5
    }

    // ------------------------------------------------------------------ URP
    SubShader
    {
        PackageRequirements { "com.unity.render-pipelines.universal": "12.0" }
        // Before the ground: every blade in front of it saves the ground's own, more expensive shading.
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry-1" "DisableBatching"="True" "IgnoreProjector"="True" }
        Cull Off

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        // The buffer the culling writes can only be read with shader model 4.5; without it the CPU draws instances.
        #pragma target 3.5
        #pragma target 4.5 _GRASS_INDIRECT
        #pragma multi_compile_local_vertex _ _GRASS_INDIRECT
        #pragma multi_compile_instancing
        #pragma instancing_options assumeuniformscaling nolightprobe nolightmap
        #pragma shader_feature_local_fragment _GRASS_TEXTURE

        #if defined(_GRASS_INDIRECT)
        #define GRASS_SETUP(input)
        #else
        #define GRASS_SETUP(input) UNITY_SETUP_INSTANCE_ID(input)
        #endif
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForwardOnly" }

            HLSLPROGRAM
            #pragma vertex GrassForwardVertex
            #pragma fragment GrassForwardFragment
            #pragma shader_feature_local_fragment _GRASS_PBR
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fragment _ _LIGHT_COOKIES
            // Forward+ lights: URP 17.1 (Unity 6.1) renamed the keyword _FORWARD_PLUS to _CLUSTER_LIGHT_LOOP, and from then
            // on merely declaring _FORWARD_PLUS makes URP print a deprecation warning, so each version declares only its own.
            #if UNITY_VERSION >= 600010
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #else
            #pragma multi_compile _ _FORWARD_PLUS
            #endif
            #pragma multi_compile_fog

            #include "SimpleMovementsSky.hlsl"
            #include "SimpleMovementsGrass.hlsl"

            // The player's Grass setting on Low: the sun and its shadows are worked out at the vertices.
            #if defined(_MAIN_LIGHT_SHADOWS_SCREEN) // these shadows are a picture of the screen: always per pixel
            #define GRASS_SUN_PER_PIXEL
            #else
            #define GRASS_SUN_PER_PIXEL [branch] if (!GrassLow())
            #endif

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half4 low : TEXCOORD1;          // colour at the ground; w: fog
                half4 high : TEXCOORD2;         // colour at the tips; w: how much sun shines through
                half3 light : TEXCOORD3;        // ambient and vertex lights; on Low also the sun
                half3 normalWS : TEXCOORD4;
                float3 coords : TEXCOORD5;      // texture, height
            };

            Varyings GrassForwardVertex(GrassAttributes input)
            {
                Varyings output = (Varyings)0;
                GRASS_SETUP(input);
                GrassPoint p = GrassGet(input);
                output.positionCS = TransformWorldToHClip(p.position);
                output.positionWS = p.position;
                output.normalWS = (half3)p.normal;
                GrassColours(p, output.low.rgb, output.high.rgb);
                output.low.w = (half)ComputeFogFactor(output.positionCS.z);
                // Looking towards the sun, blades glow: strongest where the eye, the blade and the sun are in line.
                float3 view = SafeNormalize(_WorldSpaceCameraPos.xyz - p.position);
                float through = saturate(dot(view, -_MainLightPosition.xyz));
                output.high.w = (half)(_Translucency * through * through * saturate(p.up));
                output.light = SkyLight(p.normal) + VertexLighting(p.position, p.normal);
            #if !defined(_MAIN_LIGHT_SHADOWS_SCREEN)
                [branch] if (GrassLow())
                {
                    Light sun = GetMainLight(TransformWorldToShadowCoord(p.position), p.position, half4(1, 1, 1, 1));
                    output.light += sun.color * (sun.distanceAttenuation * sun.shadowAttenuation * (saturate(dot((half3)p.normal, sun.direction)) + output.high.w));
                }
            #endif
                output.coords = float3(TRANSFORM_TEX(input.coords.xy, _BaseMap), p.up);
                return output;
            }

            #if defined(USE_CLUSTER_LIGHT_LOOP)
            #define GRASS_CLUSTERED USE_CLUSTER_LIGHT_LOOP
            #define GRASS_SUBTRACTIVE_CHECK CLUSTER_LIGHT_LOOP_SUBTRACTIVE_LIGHT_CHECK
            #else
            #define GRASS_CLUSTERED USE_FORWARD_PLUS
            #define GRASS_SUBTRACTIVE_CHECK FORWARD_PLUS_SUBTRACTIVE_LIGHT_CHECK
            #endif

            // Plain diffuse light, all a thin blade needs: the sun with its shadows, the sky, lamps.
            half3 GrassDiffuse(InputData inputData, half through)
            {
                half4 shadowMask = half4(1, 1, 1, 1);
                half direct = 1, indirect = 1;
            #if defined(_SCREEN_SPACE_OCCLUSION)
                [branch] if (!GrassLow())
                {
                    AmbientOcclusionFactor occlusion = GetScreenSpaceAmbientOcclusion(inputData.normalizedScreenSpaceUV);
                    direct = occlusion.directAmbientOcclusion;
                    indirect = occlusion.indirectAmbientOcclusion;
                }
            #endif
                half3 light = inputData.bakedGI * indirect;
                GRASS_SUN_PER_PIXEL
                {
                    Light sun = GetMainLight(inputData.shadowCoord, inputData.positionWS, shadowMask);
                    light += sun.color * (sun.distanceAttenuation * sun.shadowAttenuation * direct
                        * (saturate(dot(inputData.normalWS, sun.direction)) + through));
                }
            #if defined(_ADDITIONAL_LIGHTS)
                uint lights = GetAdditionalLightsCount();
                #if GRASS_CLUSTERED
                [loop] for (uint lightIndex = 0; lightIndex < min(URP_FP_DIRECTIONAL_LIGHTS_COUNT, MAX_VISIBLE_LIGHTS); lightIndex++)
                {
                    GRASS_SUBTRACTIVE_CHECK
                    Light lamp = GetAdditionalLight(lightIndex, inputData.positionWS, shadowMask);
                    light += lamp.color * (lamp.distanceAttenuation * lamp.shadowAttenuation * direct * saturate(dot(inputData.normalWS, lamp.direction)));
                }
                #endif
                LIGHT_LOOP_BEGIN(lights)
                    Light lamp = GetAdditionalLight(lightIndex, inputData.positionWS, shadowMask);
                    light += lamp.color * (lamp.distanceAttenuation * lamp.shadowAttenuation * direct * saturate(dot(inputData.normalWS, lamp.direction)));
                LIGHT_LOOP_END
            #endif
                return light;
            }

            half4 GrassForwardFragment(Varyings input) : SV_Target
            {
                half3 albedo = GrassTexture(input.coords.xy) * GrassAlbedo(input.low.rgb, input.high.rgb, input.coords.z);

                InputData inputData = (InputData)0;
                inputData.positionWS = input.positionWS;
                inputData.normalWS = NormalizeNormalPerPixel(input.normalWS);
                inputData.viewDirectionWS = SafeNormalize(_WorldSpaceCameraPos.xyz - input.positionWS);
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
            #if defined(_MAIN_LIGHT_SHADOWS_SCREEN)
                inputData.shadowCoord = float4(inputData.normalizedScreenSpaceUV, 0, 1);
            #else
                inputData.shadowCoord = TransformWorldToShadowCoord(input.positionWS);
            #endif
                inputData.fogCoord = input.low.w;
                inputData.shadowMask = half4(1, 1, 1, 1);

                inputData.bakedGI = input.light;
                half3 color;
            #if defined(_GRASS_PBR)
                [branch] if (_SMFoliageLess.x < 0.5)
                {
                // Everything a Lit shader graph does, reflections included. The player's Grass setting on Medium or Low: plain light instead.
                SurfaceData surface = (SurfaceData)0;
                surface.albedo = albedo;
                surface.smoothness = _Smoothness;
                surface.normalTS = half3(0, 0, 1);
                surface.occlusion = 1;
                surface.alpha = 1;
                color = UniversalFragmentPBR(inputData, surface).rgb + albedo * _MainLightColor.rgb * input.high.w;
                }
                else
            #endif
                color = albedo * GrassDiffuse(inputData, input.high.w);
                return half4(MixFog(color, inputData.fogCoord), 1);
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
            #pragma vertex GrassShadowVertex
            #pragma fragment GrassShadowFragment
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            // (CommonMaterial first: older URP versions' Shadows.hlsl uses it without including it.)
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/CommonMaterial.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
            #define GRASS_SHADOW_PASS
            #include "SimpleMovementsGrass.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            Varyings GrassShadowVertex(GrassAttributes input)
            {
                Varyings output;
                GRASS_SETUP(input);
                GrassPoint p = GrassGet(input);
            #if defined(_CASTING_PUNCTUAL_LIGHT_SHADOW)
                float3 lightDirectionWS = normalize(_LightPosition - p.position);
            #else
                float3 lightDirectionWS = _LightDirection;
            #endif
                output.positionCS = TransformWorldToHClip(ApplyShadowBias(p.position, p.normal, lightDirectionWS));
            #if UNITY_REVERSED_Z
                output.positionCS.z = min(output.positionCS.z, UNITY_NEAR_CLIP_VALUE);
            #else
                output.positionCS.z = max(output.positionCS.z, UNITY_NEAR_CLIP_VALUE);
            #endif
                output.uv = TRANSFORM_TEX(input.coords.xy, _BaseMap);
                return output;
            }

            half4 GrassShadowFragment(Varyings input) : SV_Target
            {
                GrassTexture(input.uv);
                return 0;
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
            #pragma vertex GrassDepthVertex
            #pragma fragment GrassDepthFragment

            #include "SimpleMovementsGrass.hlsl"

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            Varyings GrassDepthVertex(GrassAttributes input)
            {
                Varyings output;
                GRASS_SETUP(input);
                output.positionCS = TransformWorldToHClip(GrassGet(input).position);
                output.uv = TRANSFORM_TEX(input.coords.xy, _BaseMap);
                return output;
            }

            half4 GrassDepthFragment(Varyings input) : SV_Target
            {
                GrassTexture(input.uv);
                return input.positionCS.z;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode"="DepthNormalsOnly" }
            ZWrite On

            HLSLPROGRAM
            #pragma vertex GrassDepthNormalsVertex
            #pragma fragment GrassDepthNormalsFragment
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT

            #include "SimpleMovementsGrass.hlsl"

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 normalWS : TEXCOORD0;
                float2 uv : TEXCOORD1;
            };

            Varyings GrassDepthNormalsVertex(GrassAttributes input)
            {
                Varyings output;
                GRASS_SETUP(input);
                GrassPoint p = GrassGet(input);
                output.positionCS = TransformWorldToHClip(p.position);
                output.normalWS = p.normal;
                output.uv = TRANSFORM_TEX(input.coords.xy, _BaseMap);
                return output;
            }

            half4 GrassDepthNormalsFragment(Varyings input) : SV_Target
            {
                GrassTexture(input.uv);
                float3 normalWS = normalize(input.normalWS);
            #if defined(_GBUFFER_NORMALS_OCT)
                float2 octNormalWS = PackNormalOctQuadEncode(normalWS);
                float2 remappedOctNormalWS = saturate(octNormalWS * 0.5 + 0.5);
                return half4(PackFloat2To888(remappedOctNormalWS), 0.0);
            #else
                return half4(normalWS, 0.0);
            #endif
            }
            ENDHLSL
        }
    }

    Fallback Off
}
