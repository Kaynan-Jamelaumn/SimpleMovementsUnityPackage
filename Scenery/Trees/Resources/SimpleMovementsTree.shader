// The package's trees, for URP: they lean in the wind, their branches sway and their leaves flutter
// (Documentation/Rendering/03-Trees.md). All of the vertex work is in SimpleMovementsTree.hlsl. Trees painted on a Tree
// Field are drawn from lists the culling makes; the material also works on ordinary Mesh Renderers with the meshes the
// Tree Painter window makes (only those know what is a leaf and what is wood).
//
// It is in a Resources folder so it is always included in builds.
Shader "SimpleMovements/Tree"
{
    Properties
    {
        [Header(Colours)]
        [MainTexture] _BaseMap ("Texture (alpha cuts holes)", 2D) = "white" {}
        [MainColor] _BaseColor ("Colour", Color) = (1, 1, 1, 1)
        [Toggle(_ALPHATEST_ON)] _AlphaClip ("Cut Holes", Float) = 0
        _Cutoff ("Alpha Cutoff", Range(0, 1)) = 0.5
        [Enum(Both Sides, 0, Back, 1, Front, 2)] _Cull ("Seen From", Float) = 2
        [ToggleUI] _FlipBack ("Back Sides Have Light Of Their Own", Float) = 0
        _Variation ("Lighter And Darker Trees", Range(0, 1)) = 0

        [Header(Light)]
        [Toggle(_TREE_PBR)] _Lit ("Reflections (like URP's Lit)", Float) = 1
        _Smoothness ("Smoothness (with Reflections)", Range(0, 1)) = 0.1
        _Metallic ("Metallic (with Reflections)", Range(0, 1)) = 0
        _Translucency ("Sun Shines Through Leaves", Range(0, 1)) = 0
        [Toggle(_NORMALMAP)] _UseBumpMap ("Use A Normal Map", Float) = 0
        [Normal] _BumpMap ("Normal Map", 2D) = "bump" {}
        _BumpScale ("Normal Map Strength", Float) = 1
        [Toggle(_EMISSION)] _UseEmission ("Glows", Float) = 0
        _EmissionMap ("Glow Texture", 2D) = "white" {}
        [HDR] _EmissionColor ("Glow Colour", Color) = (0, 0, 0, 1)

        [Header(Wind on ordinary objects (a Tree Field has its own per kind))]
        _TreeGive ("Bend, Sway, Flutter, Flutter Speed", Vector) = (0.015, 0.1, 0.035, 5)
        [Enum(Flutter, 0, Shimmer, 1, Waves, 2, Hanging, 3, Swirl, 4)] _TreeStyle ("Leaf Movement", Float) = 0
    }

    // ------------------------------------------------------------------ URP
    SubShader
    {
        PackageRequirements { "com.unity.render-pipelines.universal": "12.0" }
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" "DisableBatching"="True" "IgnoreProjector"="True" }
        Cull [_Cull]

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Random.hlsl"

        // The lists of trees can only be read with shader model 4.5; without it the CPU draws instances.
        #pragma target 3.5
        #pragma target 4.5 _TREE_INDIRECT
        #pragma multi_compile_local_vertex _ _TREE_INDIRECT
        #pragma multi_compile_instancing
        #pragma instancing_options nolightprobe nolightmap
        #pragma shader_feature_local_fragment _ALPHATEST_ON
        // One level of detail turning into the next: of a Tree Field, or of a LOD Group.
        #pragma multi_compile_fragment _ _TREE_FADE LOD_FADE_CROSSFADE

        #if defined(_TREE_INDIRECT)
        #define TREE_SETUP(input)
        #else
        #define TREE_SETUP(input) UNITY_SETUP_INSTANCE_ID(input)
        #endif
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForwardOnly" }

            HLSLPROGRAM
            #pragma vertex TreeForwardVertex
            #pragma fragment TreeForwardFragment
            #pragma shader_feature_local _NORMALMAP
            #pragma shader_feature_local_fragment _TREE_PBR
            #pragma shader_feature_local_fragment _EMISSION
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

            #include "../../Grass/Resources/SimpleMovementsSky.hlsl"
            #include "SimpleMovementsTree.hlsl"

            // The player's Trees and Leaves setting on Low: the sun and its shadows are worked out at the vertices.
            #if defined(_MAIN_LIGHT_SHADOWS_SCREEN) // these shadows are a picture of the screen: always per pixel
            #define TREE_SUN_PER_PIXEL
            #else
            #define TREE_SUN_PER_PIXEL [branch] if (!TreeLow())
            #endif

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float4 positionWS : TEXCOORD0;              // w: fog
                float2 uv : TEXCOORD1;
                half4 normalWS : TEXCOORD2;                 // w: how much sun shines through
                half4 light : TEXCOORD3;                    // ambient and vertex lights, on Low also the sun; w: factor on the brightness
                nointerpolation half4 tint : TEXCOORD4;
            #if defined(_NORMALMAP)
                half4 tangentWS : TEXCOORD5;
            #endif
                nointerpolation float fade : TEXCOORD6;
                half3 own : TEXCOORD7;                      // the colour of the vertices
            };

            Varyings TreeForwardVertex(TreeAttributes input)
            {
                Varyings output = (Varyings)0;
                TREE_SETUP(input);
                TreePoint p = TreeGet(input);
                output.positionCS = TransformWorldToHClip(p.position);
                output.positionWS = float4(p.position, ComputeFogFactor(output.positionCS.z));
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                // Looking towards the sun, leaves glow: strongest where the eye, the leaf and the sun are in line.
                float3 view = SafeNormalize(_WorldSpaceCameraPos.xyz - p.position);
                half through = (half)saturate(dot(view, -_MainLightPosition.xyz));
                output.normalWS = half4((half3)p.normal, _Translucency * p.leaf * (0.25h + 0.75h * through * through));
                output.light = half4(SkyLight(p.normal) + VertexLighting(p.position, p.normal), p.vary);
            #if !defined(_MAIN_LIGHT_SHADOWS_SCREEN)
                [branch] if (TreeLow())
                {
                    Light sun = GetMainLight(TransformWorldToShadowCoord(p.position), p.position, half4(1, 1, 1, 1));
                    half facing = dot((half3)p.normal, sun.direction);
                    facing = _FlipBack > 0.5h ? 0.8h * abs(facing) : saturate(facing); // which side is seen is not known here
                    output.light.rgb += sun.color * (sun.distanceAttenuation * sun.shadowAttenuation * (facing + 0.6h * output.normalWS.w));
                }
            #endif
                output.tint = p.tint;
            #if defined(_NORMALMAP)
                output.tangentWS = half4((half3)p.tangent.xyz, (half)p.tangent.w);
            #endif
                output.fade = p.fade;
                output.own = TreeTinted(input.color);
                return output;
            }

            #if defined(USE_CLUSTER_LIGHT_LOOP)
            #define TREE_CLUSTERED USE_CLUSTER_LIGHT_LOOP
            #define TREE_SUBTRACTIVE_CHECK CLUSTER_LIGHT_LOOP_SUBTRACTIVE_LIGHT_CHECK
            #else
            #define TREE_CLUSTERED USE_FORWARD_PLUS
            #define TREE_SUBTRACTIVE_CHECK FORWARD_PLUS_SUBTRACTIVE_LIGHT_CHECK
            #endif

            // Plain diffuse light: the sun with its shadows, the sky, lamps. through: how much sun comes through from behind.
            half3 TreeDiffuse(InputData inputData, half through)
            {
                half4 shadowMask = half4(1, 1, 1, 1);
                half direct = 1, indirect = 1;
            #if defined(_SCREEN_SPACE_OCCLUSION)
                [branch] if (!TreeLow())
                {
                    AmbientOcclusionFactor occlusion = GetScreenSpaceAmbientOcclusion(inputData.normalizedScreenSpaceUV);
                    direct = occlusion.directAmbientOcclusion;
                    indirect = occlusion.indirectAmbientOcclusion;
                }
            #endif
                half3 light = inputData.bakedGI * indirect;
                TREE_SUN_PER_PIXEL
                {
                    Light sun = GetMainLight(inputData.shadowCoord, inputData.positionWS, shadowMask);
                    light += sun.color * (sun.distanceAttenuation * sun.shadowAttenuation * (direct * saturate(dot(inputData.normalWS, sun.direction)) + through));
                }
            #if defined(_ADDITIONAL_LIGHTS)
                uint lights = GetAdditionalLightsCount();
                #if TREE_CLUSTERED
                [loop] for (uint lightIndex = 0; lightIndex < min(URP_FP_DIRECTIONAL_LIGHTS_COUNT, MAX_VISIBLE_LIGHTS); lightIndex++)
                {
                    TREE_SUBTRACTIVE_CHECK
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

            half4 TreeForwardFragment(Varyings input, FRONT_FACE_TYPE face : FRONT_FACE_SEMANTIC) : SV_Target
            {
                TreeFade(input.positionCS, input.fade);
                half4 texel = TreeTexture(input.uv);
                half3 albedo = TreePaint(texel.rgb * input.own, input.tint, input.light.w);

                half3 normalWS = input.normalWS.xyz;
                bool all = _SMFoliageLess.y < 0.5; // the player's Trees and Leaves setting on High
            #if defined(_NORMALMAP)
                [branch] if (all)
                {
                half3 normalTS = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, input.uv), _BumpScale);
                half3 bitangent = cross(input.normalWS.xyz, input.tangentWS.xyz) * (input.tangentWS.w * GetOddNegativeScale());
                normalWS = mul(normalTS, half3x3(input.tangentWS.xyz, bitangent, input.normalWS.xyz));
                }
            #endif
                normalWS = NormalizeNormalPerPixel(normalWS);
                if (_FlipBack > 0.5h) normalWS *= IS_FRONT_VFACE(face, 1.0h, -1.0h);

                half snow = TreeWeather(albedo, input.positionWS.xyz, normalWS, texel.g);
                half through = input.normalWS.w * (1.0h - 0.8h * snow);

                InputData inputData = (InputData)0;
                inputData.positionWS = input.positionWS.xyz;
                inputData.normalWS = normalWS;
                inputData.viewDirectionWS = SafeNormalize(_WorldSpaceCameraPos.xyz - input.positionWS.xyz);
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
            #if defined(_MAIN_LIGHT_SHADOWS_SCREEN)
                inputData.shadowCoord = float4(inputData.normalizedScreenSpaceUV, 0, 1);
            #else
                inputData.shadowCoord = TransformWorldToShadowCoord(input.positionWS.xyz);
            #endif
                inputData.fogCoord = input.positionWS.w;
                inputData.shadowMask = half4(1, 1, 1, 1);
                inputData.bakedGI = input.light.rgb;

                half3 glow = 0.0h;
            #if defined(_EMISSION)
                glow = SAMPLE_TEXTURE2D(_EmissionMap, sampler_EmissionMap, input.uv).rgb * _EmissionColor.rgb;
            #endif
                half3 color;
            #if defined(_TREE_PBR)
                [branch] if (all)
                {
                SurfaceData surface = (SurfaceData)0;
                surface.albedo = albedo;
                surface.metallic = _Metallic;
                surface.smoothness = lerp(_Smoothness, 0.3h, snow);
                surface.normalTS = half3(0, 0, 1);
                surface.emission = glow;
                surface.occlusion = 1;
                surface.alpha = 1;
                color = UniversalFragmentPBR(inputData, surface).rgb;
                }
                else
            #endif
                color = albedo * TreeDiffuse(inputData, all ? 0.0h : 0.6h * through) + glow;
                half behind = all ? through : 0.0h;
            #if !defined(_MAIN_LIGHT_SHADOWS_SCREEN) // a picture is read without a branch around it
                [branch] if (behind > 0.0h)
            #endif
                {
                    // The sun on the far side of the leaves.
                    Light sun = GetMainLight(inputData.shadowCoord, inputData.positionWS, inputData.shadowMask);
                    color += albedo * sun.color * (sun.shadowAttenuation * behind * (0.4h + 0.6h * saturate(-dot(normalWS, sun.direction))));
                }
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
            #pragma vertex TreeShadowVertex
            #pragma fragment TreeShadowFragment
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            // (CommonMaterial first: older URP versions' Shadows.hlsl uses it without including it.)
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/CommonMaterial.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
            #include "SimpleMovementsTree.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                nointerpolation float fade : TEXCOORD1;
            };

            Varyings TreeShadowVertex(TreeAttributes input)
            {
                Varyings output;
                TREE_SETUP(input);
                TreePoint p = TreeGet(input);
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
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                output.fade = p.fade;
                return output;
            }

            half4 TreeShadowFragment(Varyings input) : SV_Target
            {
                TreeFade(input.positionCS, input.fade);
                TreeTexture(input.uv);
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
            #pragma vertex TreeDepthVertex
            #pragma fragment TreeDepthFragment

            #include "SimpleMovementsTree.hlsl"

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                nointerpolation float fade : TEXCOORD1;
            };

            Varyings TreeDepthVertex(TreeAttributes input)
            {
                Varyings output;
                TREE_SETUP(input);
                TreePoint p = TreeGet(input);
                output.positionCS = TransformWorldToHClip(p.position);
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                output.fade = p.fade;
                return output;
            }

            half4 TreeDepthFragment(Varyings input) : SV_Target
            {
                TreeFade(input.positionCS, input.fade);
                TreeTexture(input.uv);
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
            #pragma vertex TreeDepthNormalsVertex
            #pragma fragment TreeDepthNormalsFragment
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT

            #include "SimpleMovementsTree.hlsl"

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 normalWS : TEXCOORD0;
                float2 uv : TEXCOORD1;
                nointerpolation float fade : TEXCOORD2;
            };

            Varyings TreeDepthNormalsVertex(TreeAttributes input)
            {
                Varyings output;
                TREE_SETUP(input);
                TreePoint p = TreeGet(input);
                output.positionCS = TransformWorldToHClip(p.position);
                output.normalWS = p.normal;
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                output.fade = p.fade;
                return output;
            }

            half4 TreeDepthNormalsFragment(Varyings input, FRONT_FACE_TYPE face : FRONT_FACE_SEMANTIC) : SV_Target
            {
                TreeFade(input.positionCS, input.fade);
                TreeTexture(input.uv);
                float3 normalWS = normalize(input.normalWS);
                if (_FlipBack > 0.5h) normalWS *= IS_FRONT_VFACE(face, 1.0, -1.0);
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

        // The colours alone, every triangle in a square of its own: for the Tree Painter, which compares them with those of
        // the material a tree had (TreeMatcher). Nothing else draws it.
        Pass
        {
            Name "TreeLook"
            Tags { "LightMode"="TreeLook" }
            Cull Off
            ZWrite Off
            ZTest Always

            HLSLPROGRAM
            #pragma vertex TreeLookVertex
            #pragma fragment TreeLookFragment

            #include "SimpleMovementsTree.hlsl"

            float _TreeLookWhere;   // 1: show where in the picture it is
            float _TreeLookBaked;   // 1: show what the Meta pass of URP's Lit shows: the part that scatters light, and a bit of the rest

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float2 where : TEXCOORD1;
                half3 own : TEXCOORD2;
            };

            Varyings TreeLookVertex(TreeAttributes input)
            {
                Varyings output;
                TREE_SETUP(input);
                output.positionCS = TransformWorldToHClip(float3(input.wind.xy, 0.0));
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                output.where = input.wind.xy;
                output.own = TreeTinted(input.color);
                return output;
            }

            float4 TreeLookFragment(Varyings input) : SV_Target
            {
                half4 texel = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv) * _BaseColor;
                if (_TreeLookWhere > 0.5) return float4(input.where, 0.0, 1.0);
            #if defined(_ALPHATEST_ON)
                clip(texel.a - _Cutoff);
            #endif
                half3 albedo = texel.rgb * input.own;
                if (_TreeLookBaked > 0.5)
                {
                    half rough = max((1.0h - _Smoothness) * (1.0h - _Smoothness), 0.0078125h);
                    albedo = albedo * (0.96h * (1.0h - _Metallic)) + lerp(half3(0.04h, 0.04h, 0.04h), albedo, _Metallic) * (0.5h * rough);
                }
                return float4(albedo, 1.0);
            }
            ENDHLSL
        }
    }

    Fallback Off
}
