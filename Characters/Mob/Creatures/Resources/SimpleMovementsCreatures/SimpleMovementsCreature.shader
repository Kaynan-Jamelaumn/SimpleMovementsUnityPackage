// The creatures (Documentation/Mob/08-Creatures.md), for URP, in three draw styles:
//   Faceted    one flat colour per polygon (the default)
//   Inked      flat cel tones with ink lines
//   Dark Ink   black shadows and hatching that follows the coat
// The paint is in the vertices, so three materials (one per style, next to this file) draw every creature.
//
// It is in a Resources folder so it is always included in builds: the style can be changed while playing.
Shader "SimpleMovements/Creature"
{
    Properties
    {
        [KeywordEnum(Faceted, Inked, DarkInk)] _Style ("Draw Style", Float) = 0

        [Header(All styles)]
        [MainColor] _BaseColor ("Tint", Color) = (1, 1, 1, 1)
        [HDR] _EmissionColor ("Glow", Color) = (0, 0, 0, 1)
        _Gloss ("Shine On Hard Parts", Range(0, 2)) = 1
        _GlowStrength ("Light Of Eyes, Runes And Flames", Range(0, 8)) = 1.2
        _MinLight ("Least Light (so nothing is ever quite black)", Range(0, 0.2)) = 0.012

        [Header(Faceted)]
        _Facets ("Lighter And Darker Polygons", Range(0, 1)) = 0.1

        [Header(Inked and Dark Ink)]
        _InkColor ("Ink", Color) = (0.137, 0.086, 0.106, 1)
        _Outline ("Line Around The Creature", Range(0, 3)) = 1
        _InnerLines ("Lines Inside", Range(0, 3)) = 1
        _ShadeColor ("Shadow Tone (Inked)", Color) = (0.783, 0.722, 0.808, 1)
        _Hatching ("Distance Of Hatch Lines (Dark Ink)", Range(0.3, 3)) = 1
        _RimColor ("Light From Behind (Dark Ink)", Color) = (0.881, 0.750, 0.557, 1)
    }

    SubShader
    {
        PackageRequirements { "com.unity.render-pipelines.universal": "12.0" }
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" "IgnoreProjector"="True" }

        HLSLINCLUDE
        #pragma target 3.5
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Random.hlsl"
        // One level of detail turning into the next.
        #pragma multi_compile_fragment _ LOD_FADE_CROSSFADE
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForwardOnly" }
            Cull Off // feathers, fur and fins are single sheets

            HLSLPROGRAM
            #pragma vertex CreatureVertex
            #pragma fragment CreatureFragment
            #pragma shader_feature_local _STYLE_FACETED _STYLE_INKED _STYLE_DARKINK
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

            #include "SimpleMovementsCreatureStyles.hlsl"

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float4 fromCamera : TEXCOORD0;              // from the camera to the point (exact however far from the origin); w: fog
                half4 normalWS : TEXCOORD1;                 // w: how open to the light
            #if defined(_STYLE_INKED) || defined(_STYLE_DARKINK)
                half4 paint : TEXCOORD2;                    // w: kind
                float4 ink : TEXCOORD3;                     // hatch coordinate, distance to an ink line, pixels per body length
            #else
                nointerpolation half4 paint : TEXCOORD2;    // of the polygon
            #endif
            #if defined(_ADDITIONAL_LIGHTS_VERTEX)
                half3 vertexLight : TEXCOORD4;
            #endif
            };

            Varyings CreatureVertex(CreatureAttributes input)
            {
                Varyings output = (Varyings)0;
                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                half3 normalWS = (half3)TransformObjectToWorldNormal(input.normalOS);
                output.positionCS = TransformWorldToHClip(positionWS);
                output.fromCamera = float4(positionWS - _WorldSpaceCameraPos.xyz, ComputeFogFactor(output.positionCS.z));
                output.normalWS = half4(normalWS, input.color.a);
                float size;
                half kind;
                CreatureDecode(input.code.y, size, kind);
                output.paint = half4(CreaturePaint(input.color.rgb), kind);
            #if defined(_STYLE_INKED) || defined(_STYLE_DARKINK)
                output.ink = float4(input.hatch, input.code.x, size / CreatureMetresPerPixel(output.positionCS));
            #else
                if (kind < 0.75h) output.paint.rgb *= 1.0h + _Facets * (half)(CreatureHash(input.hatch) - 0.5);
            #endif
            #if defined(_ADDITIONAL_LIGHTS_VERTEX)
                output.vertexLight = VertexLighting(positionWS, normalWS);
            #endif
                return output;
            }

            half4 CreatureFragment(Varyings input) : SV_Target
            {
                CreatureFade(input.positionCS);
                float3 positionWS = input.fromCamera.xyz + _WorldSpaceCameraPos.xyz;
                half3 v = (half3)GetWorldSpaceNormalizeViewDir(positionWS);
                half3 flatNormal = (half3)SafeNormalize(cross(ddy(input.fromCamera.xyz), ddx(input.fromCamera.xyz)));
                if (dot(flatNormal, v) < 0.0h) flatNormal = -flatNormal;
                half kind = input.paint.w;
                half glow = step(1.5h, kind); // eyes in the dark, runes, flames: their own light
                half gloss = max(kind, 0.0h) * (1.0h - glow);
                half open = input.normalWS.w;

                half3 n = flatNormal;
            #if defined(_STYLE_INKED) || defined(_STYLE_DARKINK)
                half thin = step(kind, -0.5h);
                n = NormalizeNormalPerPixel(input.normalWS.xyz);
                if (thin > 0.5h && dot(n, flatNormal) < 0.0h) n = -n;
            #endif

                InputData inputData = (InputData)0;
                inputData.positionWS = positionWS;
                inputData.normalWS = n;
                inputData.viewDirectionWS = v;
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
            #if defined(_MAIN_LIGHT_SHADOWS_SCREEN)
                inputData.shadowCoord = float4(inputData.normalizedScreenSpaceUV, 0, 1);
            #else
                inputData.shadowCoord = TransformWorldToShadowCoord(positionWS + flatNormal * 0.012);
            #endif
                inputData.shadowMask = half4(1, 1, 1, 1);

            #if defined(_SCREEN_SPACE_OCCLUSION) && !defined(_STYLE_INKED)
                open *= GetScreenSpaceAmbientOcclusion(inputData.normalizedScreenSpaceUV).indirectAmbientOcclusion;
            #endif
            #if defined(_ADDITIONAL_LIGHTS_VERTEX)
                CreatureLight light = CreatureGetLight(inputData, input.vertexLight);
            #else
                CreatureLight light = CreatureGetLight(inputData, half3(0, 0, 0));
            #endif

                half3 color;
            #if defined(_STYLE_INKED) || defined(_STYLE_DARKINK)
                // How large it is on the screen against the drawings the style was made on (820 pixels long).
                float drawn = input.ink.w / 820.0;
                float inner = pow(max(drawn, 0.02), 0.8);
                float edge = abs(input.ink.z) / max(length(float2(ddx(input.ink.z), ddy(input.ink.z))), 1e-7);
                #if defined(_STYLE_INKED)
                color = CreatureInked(input.paint.rgb, n, v, open, gloss, thin, edge, min(1.35 * inner, 2.4) * _InnerLines, light);
                #else
                color = CreatureDarkInk(input.paint.rgb, n, v, open, gloss, thin, edge, min(1.9 * inner, 3.2) * _InnerLines, input.ink.xy, clamp(9.0 * drawn, 4.2, 11.0) * _Hatching, light);
                #endif
            #else
                color = CreatureFaceted(input.paint.rgb, n, v, open, gloss, light);
            #endif
                half pulse = 1.0h + 0.12h * (half)sin(_TimeParameters.x * 3.7 + dot(positionWS, 1.0));
                color = lerp(color, input.paint.rgb * (_GlowStrength * pulse * (0.62h + 0.5h * abs(dot(n, v)))), glow);
                color += _EmissionColor.rgb;
                return half4(MixFog(color, input.fromCamera.w), 1);
            }
            ENDHLSL
        }

        // The line around the creature: its far side, a little fatter, in ink. The Faceted material leaves this pass out.
        Pass
        {
            Name "Outline"
            Tags { "LightMode"="SRPDefaultUnlit" }
            Cull Front

            HLSLPROGRAM
            #pragma vertex OutlineVertex
            #pragma fragment OutlineFragment
            #pragma shader_feature_local _STYLE_FACETED _STYLE_INKED _STYLE_DARKINK
            #pragma multi_compile_fog

            #include "SimpleMovementsCreature.hlsl"

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half fog : TEXCOORD0;
            };

            Varyings OutlineVertex(CreatureAttributes input)
            {
                Varyings output = (Varyings)0;
                float size;
                half kind;
                CreatureDecode(input.code.y, size, kind);
                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                float metres = CreatureMetresPerPixel(TransformWorldToHClip(positionWS));
                float drawn = pow(max(size / (metres * 820.0), 0.02), 0.6); // far away the line gets thinner more slowly than the creature
            #if defined(_STYLE_DARKINK)
                float width = clamp(3.3 * drawn, 1.3, 4.2);
            #else
                float width = clamp(2.3 * drawn, 1.0, 3.0);
            #endif
                output.positionCS = TransformWorldToHClip(positionWS + TransformObjectToWorldNormal(input.normalOS) * (width * _Outline * metres));
                output.fog = (half)ComputeFogFactor(output.positionCS.z);
            #if defined(_STYLE_INKED) || defined(_STYLE_DARKINK)
                bool none = kind < -0.5h || kind > 1.5h || _Outline <= 0.0h; // feathers and locks have their lines inside; light has none
            #else
                bool none = true;
            #endif
                if (none) output.positionCS = float4(0, 0, -10, 1); // all corners at one point: nothing to draw
                return output;
            }

            half4 OutlineFragment(Varyings input) : SV_Target
            {
                CreatureFade(input.positionCS);
                return half4(MixFog(_InkColor.rgb, input.fog), 1);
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
            Cull Off

            HLSLPROGRAM
            #pragma vertex ShadowVertex
            #pragma fragment ShadowFragment
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            // (CommonMaterial first: older URP versions' Shadows.hlsl uses it without including it.)
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/CommonMaterial.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
            #include "SimpleMovementsCreature.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            float4 ShadowVertex(CreatureAttributes input) : SV_POSITION
            {
                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                float3 normalWS = TransformObjectToWorldNormal(input.normalOS);
            #if defined(_CASTING_PUNCTUAL_LIGHT_SHADOW)
                float3 lightDirectionWS = normalize(_LightPosition - positionWS);
            #else
                float3 lightDirectionWS = _LightDirection;
            #endif
                float4 positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDirectionWS));
            #if UNITY_REVERSED_Z
                positionCS.z = min(positionCS.z, UNITY_NEAR_CLIP_VALUE);
            #else
                positionCS.z = max(positionCS.z, UNITY_NEAR_CLIP_VALUE);
            #endif
                return positionCS;
            }

            half4 ShadowFragment(float4 positionCS : SV_POSITION) : SV_Target
            {
                CreatureFade(positionCS);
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
            Cull Off

            HLSLPROGRAM
            #pragma vertex DepthVertex
            #pragma fragment DepthFragment

            #include "SimpleMovementsCreature.hlsl"

            float4 DepthVertex(CreatureAttributes input) : SV_POSITION
            {
                return TransformObjectToHClip(input.positionOS.xyz);
            }

            half4 DepthFragment(float4 positionCS : SV_POSITION) : SV_Target
            {
                CreatureFade(positionCS);
                return positionCS.z;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode"="DepthNormalsOnly" }
            ZWrite On
            Cull Off

            HLSLPROGRAM
            #pragma vertex DepthNormalsVertex
            #pragma fragment DepthNormalsFragment
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT

            #include "SimpleMovementsCreature.hlsl"

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 normalWS : TEXCOORD0;
            };

            Varyings DepthNormalsVertex(CreatureAttributes input)
            {
                Varyings output;
                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                output.positionCS = TransformWorldToHClip(positionWS);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                // Sheets seen from behind show the side that faces the camera.
                if (dot(output.normalWS, GetWorldSpaceNormalizeViewDir(positionWS)) < -0.2) output.normalWS = -output.normalWS;
                return output;
            }

            half4 DepthNormalsFragment(Varyings input) : SV_Target
            {
                CreatureFade(input.positionCS);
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
}
