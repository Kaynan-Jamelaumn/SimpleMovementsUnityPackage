// The view below the surface of a WaterBasin with "SimpleMovements/Anime Water": coloured haze that gets thicker with the distance,
// beams of sunlight, moving light on the ground, specks and bubbles, and a gentle wobble. When the camera is half in the water, only the
// half below the waterline changes. Drawn over the screen by UnderwaterView.cs with the settings of the water's own material: there is
// nothing to set up.
//
// Pass 0 is drawn by every version of URP. The others need its render graph (Water/Urp/WaterUrp.cs): 1 = the beams in a small picture,
// which pass 0 then takes them from; 2 = specks and bubbles; 3 = the wobble. Without them pass 0 works out the beams itself, and there
// are no specks and no wobble.
Shader "Hidden/SimpleMovements/Underwater"
{
    Properties
    {
        // The same names as in AnimeWater.shader: copied from the water's material.
        _ShallowColor ("Shallow Color", Color) = (0.25, 0.80, 0.76, 1)
        _UnderwaterColor ("Underwater Color", Color) = (0.05, 0.42, 0.55, 1)
        _UnderwaterRange ("Underwater View Range (m)", Float) = 16
        _WaveHeight ("Wave Height (m)", Float) = 0.35
        _WaveSpeed ("Wave Speed", Float) = 0.8
        _WaveSharpness ("Wave Sharpness", Float) = 1.2
        _WaveDirection ("Direction (degrees)", Float) = 35
        _WaveChaos ("Chaos Of All Variations", Float) = 1
        _Wave1A ("Main Swell", Vector) = (0, 0, 1, 0)
        _Wave1B ("Main Swell", Vector) = (0, 1, 1, 0)
        _Wave2A ("Cross Swell", Vector) = (0, 0, 1, 0)
        _Wave2B ("Cross Swell", Vector) = (0, 1, 1, 0)
        _Wave3A ("Back Swell", Vector) = (0, 0, 1, 0)
        _Wave3B ("Back Swell", Vector) = (0, 1, 1, 0)
        _Wave4A ("Wind Waves", Vector) = (0, 0, 1, 0)
        _Wave4B ("Wind Waves", Vector) = (0, 1, 1, 0)
        _Wave5A ("Chop", Vector) = (0, 0, 1, 0)
        _Wave5B ("Chop", Vector) = (0, 1, 1, 0)
        _Wave6A ("Small Waves", Vector) = (0, 0, 1, 0)
        _Wave6B ("Small Waves", Vector) = (0, 1, 1, 0)
        _DriftSpeed ("Drift Speed (m per s)", Float) = 0.35
        [NoScaleOffset] _CausticsMap ("Caustics", 2D) = "black" {}
        _CausticsSize ("Caustics Size (m)", Float) = 5
        _CausticsStrength ("Caustics Strength", Float) = 1
        _CausticsDepth ("Caustics Fade With Depth (m)", Float) = 4
        _LightBeams ("Light Beams Under Water", Float) = 0.6
        _BeamShadows ("Objects Block The Beams", Float) = 0
        _DepthLight ("Darker And Bluer With The Depth", Float) = 0
        _UnderwaterWobble ("Wobble", Float) = 0
        _Specks ("Floating Specks", Float) = 0
        _Bubbles ("Bubbles", Float) = 0
        // Set for every camera: still level, deepest bottom, wave size at the camera, highest crest; wave length, mesh spacing, swell, place in the wave table.
        [HideInInspector] _Water ("Water", Vector) = (0, -10, 0, 0)
        [HideInInspector] _Waves ("Waves", Vector) = (8, 0.25, 0.03, 0)
    }

    SubShader
    {
        PackageRequirements { "com.unity.render-pipelines.universal": "14.0" }
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent+900" "RenderType"="Transparent" "IgnoreProjector"="True" }

        HLSLINCLUDE
        #define _SURFACE_TYPE_TRANSPARENT 1
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
        #include "AnimeWaterWaveSettings.hlsl"

        TEXTURE2D(_CausticsMap); SAMPLER(sampler_CausticsMap);
        TEXTURE2D(_SMUnderwaterBeams);                                    // pass 1: the beams, and how far (m) each pixel looks through water
        TEXTURE2D(_SMUnderwaterScene); SAMPLER(sampler_SMUnderwaterScene); // for pass 3: the picture so far
        float4 _SMUnderwaterBeamsSize; // width, height (0 = there is no small picture), pixels of the screen for one of its own (x, y)

        CBUFFER_START(UnityPerMaterial)
            half4 _ShallowColor;
            half4 _UnderwaterColor;
            float4 _Water;
            float4 _Waves;
            float _UnderwaterRange;
            SM_WAVE_SETTINGS
            float _DriftSpeed;
            float _CausticsSize;
            float _CausticsStrength;
            float _CausticsDepth;
            float _LightBeams;
            float _BeamShadows;
            float _DepthLight;
            float _UnderwaterWobble;
            float _Specks;
            float _Bubbles;
        CBUFFER_END

        #include "AnimeWaterWaves.hlsl"

        struct Attributes
        {
            float4 positionOS : POSITION;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };

        struct Varyings
        {
            float4 positionCS : SV_POSITION;
            float wave : TEXCOORD0; // height of the surface above its still level, right at the glass of the camera
            UNITY_VERTEX_OUTPUT_STEREO
        };

        // The mesh is a grid of 32 x 18 squares over the screen. The glass of the camera is less than a metre wide, and the surface nearly
        // straight between two of its points: so the waves are only worked out there, and not for every pixel.
        Varyings Vert(Attributes input)
        {
            Varyings output = (Varyings)0;
            UNITY_SETUP_INSTANCE_ID(input);
            UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
            output.positionCS = float4(input.positionOS.xy, UNITY_NEAR_CLIP_VALUE, 1.0);
            float4 glass = mul(UNITY_MATRIX_I_VP, output.positionCS);
            glass.xyz /= glass.w;
            [branch] if (abs(glass.y - _Water.x) < _Water.w + 0.4) // deeper down it does not matter where exactly it is
                output.wave = SM_WaveHeightAt(glass.xz, _Time.y, _WaveHeight * _Water.z, _Waves.x, _Waves.y, _Waves.w, _Waves.z);
            return output;
        }

        float2 Turn(float2 p) { return float2(p.x * 0.8 - p.y * 0.6, p.x * 0.6 + p.y * 0.8); }

        float2 Drift()
        {
            float2 windDir;
            sincos(radians(_WaveDirection), windDir.y, windDir.x);
            return windDir * (_DriftSpeed * _Time.y);
        }

        // What a pixel looks at.
        struct Look
        {
            float3 glass, dir;  // where it looks into the world: on the glass of the camera, and in which direction
            float depth;        // of the glass under the moving surface (m)
            float through;      // how much water it looks through (m)
            float3 ground;      // what it sees there
            bool seesGround, intoWater;
        };

        Look LookAt(float2 uv, float wave)
        {
            Look look = (Look)0;
            look.glass = ComputeWorldSpacePosition(uv, UNITY_NEAR_CLIP_VALUE, UNITY_MATRIX_I_VP);
            look.dir = IsPerspectiveProjection() ? normalize(look.glass - GetCameraPositionWS()) : -normalize(UNITY_MATRIX_V[2].xyz);
            look.depth = _Water.x + wave - look.glass.y;
            // To the scene, or to the surface above, or (without a depth texture) to the bottom.
            look.through = 1000.0;
            look.intoWater = look.dir.y < 0.0;
            if (look.dir.y > 1e-4)
                look.through = max(0.0, look.depth) / look.dir.y;
            if (_CameraDepthTexture_TexelSize.z > 32.0 && _SMWaterScene.x > -0.5)
            {
                float raw = SampleSceneDepth(uv);
                #if !UNITY_REVERSED_Z
                raw = lerp(UNITY_NEAR_CLIP_VALUE, 1.0, raw);
                #endif
                look.ground = ComputeWorldSpacePosition(uv, raw, UNITY_MATRIX_I_VP);
                look.intoWater = look.ground.y < _Water.x - 0.02;
                float toScene = distance(look.ground, look.glass);
                look.seesGround = toScene < look.through;
                look.through = min(look.through, toScene);
            }
            else if (look.dir.y < -1e-4)
                look.through = max(0.0, look.glass.y - _Water.y) / -look.dir.y;
            return look;
        }

        // 1 in the sun, 0 in the shadow of something.
        half InTheSun(float3 positionWS)
        {
            half lit = 1.0;
            #if defined(_MAIN_LIGHT_SHADOWS) || defined(_MAIN_LIGHT_SHADOWS_CASCADE)
            [branch] if (_BeamShadows > 0.001)
                lit = lerp(1.0h, GetMainLight(TransformWorldToShadowCoord(positionWS), positionWS, half4(1, 1, 1, 1)).shadowAttenuation, (half)_BeamShadows);
            #endif
            return lit;
        }

        // Beams of sunlight: the light that comes through between the waves, gathered along the way. In the shadow of something there are
        // none, and the water itself is darker (below 0).
        half Beams(Look look, float3 sunDir, float2 drift, float jitter)
        {
            const int steps = 8;
            float reach = min(look.through, _UnderwaterRange), slant = max(0.3, sunDir.y);
            half beams = 0;
            [unroll]
            for (int i = 0; i < steps; i++)
            {
                float t = (i + jitter) / steps;
                float3 p = look.glass + look.dir * (reach * t);
                float above = max(0.0, _Water.x - p.y) / slant;
                half c = SAMPLE_TEXTURE2D_LOD(_CausticsMap, sampler_CausticsMap, (p.xz + sunDir.xz * above - drift * 0.6) / (_CausticsSize * 2.6), 4.5).r;
                half lit = InTheSun(p);
                beams += (smoothstep(0.10, 0.42, c) * lit - 0.6 * (1.0 - lit)) * (half)(exp(-above * 0.12) * (1.0 - t * 0.6));
            }
            return beams / steps;
        }

        bool BeamsWanted() { return _LightBeams > 0.001 && _SMWaterLess.x < 0.5; } // only in High (the player's Water Quality)
        ENDHLSL

        Pass
        {
            Name "Underwater"
            Tags { "LightMode"="UniversalForward" }
            Blend One SrcAlpha // rgb = light added by the water, a = how much of the picture stays
            ZWrite Off
            ZTest Always
            Cull Off
            Stencil { Ref 1 ReadMask 1 Comp NotEqual } // not where the camera sees the surface from above

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fragment _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE

            half Caustics(float2 p, float2 drift, float level)
            {
                half a = SAMPLE_TEXTURE2D_LOD(_CausticsMap, sampler_CausticsMap, (p - drift * 0.7) / _CausticsSize, level).r;
                half b = SAMPLE_TEXTURE2D_LOD(_CausticsMap, sampler_CausticsMap, Turn(p + drift * 0.5) / (_CausticsSize * 1.27), level).r;
                return min(a, b) * 1.7 + a * b;
            }

            // The beams out of the small picture: from the four nearest of its pixels, but only those that look about as far as this one,
            // so nothing shines over the edge of a thing in front.
            half BeamsFromSmall(float2 pixel, float through)
            {
                float2 p = pixel / _SMUnderwaterBeamsSize.zw - 0.5;
                int2 corner = (int2)floor(p), last = (int2)_SMUnderwaterBeamsSize.xy - 1;
                float2 f = p - floor(p);
                float sum = 0.0, weights = 0.0;
                [unroll]
                for (int i = 0; i < 4; i++)
                {
                    int2 o = int2(i & 1, i >> 1);
                    float2 there = LOAD_TEXTURE2D_LOD(_SMUnderwaterBeams, clamp(corner + o, 0, last), 0).rg;
                    float2 near = lerp(1.0 - f, f, (float2)o) + 0.02;
                    float w = near.x * near.y / (0.02 + abs(there.g - min(through, _UnderwaterRange)) / (0.1 * through + 0.1));
                    sum += there.r * w;
                    weights += w;
                }
                return (half)(sum / weights);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                Look look = LookAt(GetNormalizedScreenSpaceUV(input.positionCS), input.wave);

                // A pixel that looks at something below the level, and not at the surface from above (see Stencil), looks through water:
                // so the edge fits the drawn waves exactly, although the mesh and the formula differ by a few centimetres.
                clip(look.depth + (look.intoWater ? 0.04 + 0.06 * _Waves.y : 0.0));

                // Light comes from above and gets weaker on the way down.
                Light sun = GetMainLight();
                half3 light = sun.color * (0.35 + 0.65 * saturate(sun.direction.y)) + max(SampleSH(half3(0, 1, 0)), 0.0);
                half sunny = (half)saturate(sun.direction.y * 4.0);
                half clear = (half)exp(-2.3 * look.through / _UnderwaterRange), stays = clear;
                float middle = max(0.0, _Water.x - (look.glass.y + look.dir.y * min(look.through, _UnderwaterRange * 0.5) * 0.5));
                half dim = (half)exp(-middle / (_UnderwaterRange * 1.4));
                half up = (half)saturate(look.dir.y * 0.5 + 0.5);
                half3 haze = lerp(_UnderwaterColor.rgb, _ShallowColor.rgb, 0.45 * up * up) * light * (0.25 + 0.75 * dim) * lerp(0.75, 1.1, up);
                float under = max(0.0, _Water.x - look.ground.y);

                // The deeper, the less light arrives: red goes first, then green, and blue gets furthest. Things on the bottom get darker too.
                [branch] if (_DepthLight > 0.001)
                {
                    haze *= lerp(half3(1, 1, 1), (half3)exp(-middle / _UnderwaterRange * float3(2.4, 1.1, 0.5)), (half)_DepthLight);
                    if (look.seesGround)
                        stays *= lerp(1.0h, (half)exp(-under / (_UnderwaterRange * 0.9)), (half)_DepthLight);
                }
                half3 color = haze * (1.0 - clear);
                float2 drift = Drift();

                [branch] if (BeamsWanted())
                {
                    half beams;
                    [branch] if (_SMUnderwaterBeamsSize.x > 0.5)
                        beams = BeamsFromSmall(input.positionCS.xy, look.through);
                    else
                        beams = Beams(look, sun.direction, drift, InterleavedGradientNoise(input.positionCS.xy, 0));
                    color = max(color * 0.3, color + _ShallowColor.rgb * sun.color * (beams * (half)_LightBeams * 0.55 * sunny * (1.0 - clear)));
                }

                // Moving light on the ground and on everything else down here.
                [branch] if (look.seesGround && _SMWaterLess.x < 1.5)
                {
                    half c = Caustics(look.ground.xz + sun.direction.xz * (under / max(0.3, sun.direction.y)), drift, saturate(under * 0.12) * 1.5);
                    half fade = (half)(smoothstep(0.0, 0.3, under) * exp(-under / (_CausticsDepth * 1.5)));
                    color += lerp(half3(1, 1, 1), _ShallowColor.rgb, 0.4) * sun.color * (c * fade * (half)_CausticsStrength * 0.45 * sunny * clear * InTheSun(look.ground));
                }

                return half4(color, stays);
            }
            ENDHLSL
        }

        Pass
        {
            Name "Underwater Beams"
            Tags { "LightMode"="SMUnderwaterBeams" }
            ZWrite Off
            ZTest Always
            Cull Off

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fragment _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE

            float4 Frag(Varyings input) : SV_Target
            {
                // positionCS counts the pixels of the small picture.
                Look look = LookAt(GetNormalizedScreenSpaceUV(input.positionCS.xy * _SMUnderwaterBeamsSize.zw), input.wave);
                half beams = 0.0;
                [branch] if (look.depth > -0.3) // well above the waterline there are none
                    beams = Beams(look, GetMainLight().direction, Drift(), InterleavedGradientNoise(input.positionCS.xy, 0));
                return float4(beams, min(look.through, _UnderwaterRange), 0.0, 1.0);
            }
            ENDHLSL
        }

        Pass
        {
            Name "Underwater Specks"
            Tags { "LightMode"="SMUnderwaterSpecks" }
            Blend One OneMinusSrcAlpha
            ColorMask RGB
            ZWrite Off
            ZTest LEqual
            Cull Off
            Stencil { Ref 1 ReadMask 1 Comp NotEqual }

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex SpeckVert
            #pragma fragment SpeckFrag

            struct Speck
            {
                float4 seed : POSITION;    // where it is in the box around the camera (0-1)
                float4 corner : TEXCOORD0; // corner of its square (-1 or 1), 1 = a bubble, a random number
            };

            struct SpeckVaryings
            {
                float4 positionCS : SV_POSITION;
                float3 corner : TEXCOORD0; // and 1 = a bubble
                half4 light : TEXCOORD1;   // and how much of it shows
            };

            SpeckVaryings SpeckVert(Speck input)
            {
                SpeckVaryings output = (SpeckVaryings)0;
                output.positionCS = float4(2.0, 2.0, 2.0, 1.0); // beside the picture: not drawn
                bool bubble = input.corner.z > 0.5;
                float random = input.corner.w;
                float amount = (bubble ? _Bubbles : _Specks) * (_SMWaterLess.x < 0.5 ? 1.0 : 0.5); // half of them in Medium
                [branch] if (frac(random * 7.31) < amount)
                {
                    // The same box of water goes on and on in all directions: whatever leaves it on one side comes in on the other.
                    float box = bubble ? 9.0 : 7.0, time = _Time.y;
                    float3 p = input.seed.xyz * box;
                    if (bubble)
                        p += float3(sin(time * 2.1 + random * 40.0) * 0.05, time * (0.35 + 0.25 * random), cos(time * 1.7 + random * 60.0) * 0.05);
                    else
                        p += float3(sin(time * 0.21 + random * 50.0), sin(time * 0.17 + random * 90.0) * 0.7 - time * 0.02, cos(time * 0.19 + random * 70.0)) * 0.4;
                    float3 eye = GetCameraPositionWS(), away = (frac((p - eye) / box + 0.5) - 0.5) * box;
                    p = eye + away;
                    float far = length(away), under = _Water.x - _Water.w - p.y;
                    float shows = smoothstep(0.25, 0.8, far) * (1.0 - smoothstep(box * 0.35, box * 0.5, far)) * saturate(under * 5.0) * exp(-2.3 * far / _UnderwaterRange);
                    [branch] if (shows > 0.004)
                    {
                        float size = bubble ? 0.009 + 0.026 * random * random : 0.006 + 0.010 * random;
                        float pixel = far * 1.3 / (abs(UNITY_MATRIX_P._m11) * _ScreenParams.y); // never smaller than a pixel or so: fainter instead
                        shows *= saturate(size * size / (pixel * pixel));
                        size = max(size, pixel);
                        p += (UNITY_MATRIX_V[0].xyz * input.corner.x + UNITY_MATRIX_V[1].xyz * input.corner.y) * size;
                        output.positionCS = TransformWorldToHClip(p);

                        Light sun = GetMainLight();
                        float above = max(0.0, _Water.x - p.y) / max(0.3, sun.direction.y);
                        half beam = SAMPLE_TEXTURE2D_LOD(_CausticsMap, sampler_CausticsMap, (p.xz + sun.direction.xz * above - Drift() * 0.6) / (_CausticsSize * 2.6), 4.5).r;
                        half3 light = sun.color * (0.35 + 1.4 * smoothstep(0.10, 0.42, beam)) * (half)saturate(sun.direction.y * 4.0) + _GlossyEnvironmentColor.rgb; // no light probes here: this mesh is no object of the scene
                        output.light.rgb = light * lerp(_ShallowColor.rgb, half3(1, 1, 1), 0.5) * (half)exp(-under / (_UnderwaterRange * 1.4));
                        output.light.a = (half)shows * (bubble ? 0.9 : 0.8);
                        output.corner = float3(input.corner.xy, bubble);
                    }
                }
                return output;
            }

            half4 SpeckFrag(SpeckVaryings input) : SV_Target
            {
                half r = (half)length(input.corner.xy);
                half speck = saturate(1.0 - r);
                half shine = (half)saturate(1.0 - length(input.corner.xy - float2(-0.35, 0.4)) * 3.5);
                half ring = smoothstep(0.55, 0.88, r) * (1.0 - smoothstep(0.90, 1.0, r)) * 0.8 + shine + 0.10 * step(r, 0.9h);
                half shows = lerp(speck * speck, ring, (half)input.corner.z) * input.light.a;
                return half4(input.light.rgb * shows, shows * 0.35);
            }
            ENDHLSL
        }

        Pass
        {
            Name "Underwater Wobble"
            Tags { "LightMode"="SMUnderwaterWobble" }
            ColorMask RGB
            ZWrite Off
            ZTest Always
            Cull Off
            Stencil { Ref 1 ReadMask 1 Comp NotEqual }

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag

            half4 Frag(Varyings input) : SV_Target
            {
                float2 uv = GetNormalizedScreenSpaceUV(input.positionCS);
                float3 glass = ComputeWorldSpacePosition(uv, UNITY_NEAR_CLIP_VALUE, UNITY_MATRIX_I_VP);
                float depth = _Water.x + input.wave - glass.y;
                clip(depth);
                // Slow, wide waves in the picture. Still at the waterline and at the edges of the screen, where there is nothing to bend.
                float t = _Time.y;
                float2 p = uv * float2(_ScreenParams.x / _ScreenParams.y, 1.0);
                float2 bend = float2(sin(p.y * 9.0 + t * 1.3 + sin(p.x * 4.0 + t * 0.7)) + 0.5 * sin(p.y * 21.0 - t * 1.9 + p.x * 6.0),
                                     sin(p.x * 8.0 - t * 1.1 + sin(p.y * 5.0 - t * 0.6)) + 0.5 * sin(p.x * 19.0 + t * 1.7 + p.y * 7.0));
                float2 edge = saturate(min(uv, 1.0 - uv) * 14.0);
                uv += bend * float2(_ScreenParams.y / _ScreenParams.x, 1.0) * (0.0055 * _UnderwaterWobble * edge.x * edge.y * smoothstep(0.0, 0.08, depth));
                return half4(SAMPLE_TEXTURE2D_LOD(_SMUnderwaterScene, sampler_SMUnderwaterScene, uv, 0).rgb, 1.0);
            }
            ENDHLSL
        }
    }
}
