// The sky of the weather (WeatherSky.cs), over the scene's own skybox: clouds from a few white heaps to a closed, dark ceiling, and the haze
// of rain, fog, snow and sand, which would otherwise end at the horizon under a blue sky. Where there is neither, the skybox stays as it is.
//
// A ball around the camera, drawn behind everything. It is in a Resources folder so it is always in a build.
Shader "Hidden/SimpleMovements/Weather Sky"
{
    Properties
    {
        _Clouds ("Cover, storm, detail, sun shining through", Vector) = (0.5, 0, 1, 1)
        _Drift ("How far the clouds have moved", Vector) = (0, 0, 0, 0)
        _CloudLight ("Colour of the clouds in the light", Vector) = (0.8, 0.82, 0.85, 1)
        _CloudDark ("Colour of their undersides", Vector) = (0.3, 0.33, 0.38, 1)
        _SunGlow ("Light of the sun behind them", Vector) = (1, 0.9, 0.8, 1)
        _SunDirection ("Where the sun is", Vector) = (0, 1, 0, 0)
        _Haze ("Colour of the haze, how thick (per m)", Vector) = (0.6, 0.6, 0.6, 0)
        _HazeHeight ("How high the haze reaches (m)", Float) = 150
        _Flash ("Where lightning is, how bright", Vector) = (0, 1, 0, 0)
    }

    SubShader
    {
        PackageRequirements { "com.unity.render-pipelines.universal": "14.0" }
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent-400" "RenderType"="Transparent" "IgnoreProjector"="True" }

        Pass
        {
            Name "Weather Sky"
            Tags { "LightMode"="UniversalForward" }
            Blend One OneMinusSrcAlpha
            ColorMask RGB
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex SkyVertex
            #pragma fragment SkyFragment
            #pragma multi_compile_instancing

            #include "SimpleMovementsWeather.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _Clouds;
                float4 _Drift;
                float4 _CloudLight;
                float4 _CloudDark;
                float4 _SunGlow;
                float4 _SunDirection;
                float4 _Haze;
                float _HazeHeight;
                float4 _Flash;
            CBUFFER_END

            struct Attributes
            {
                float3 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 way : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings SkyVertex(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.way = input.positionOS;
                output.positionCS = TransformWorldToHClip(GetCameraPositionWS() + input.positionOS * 50.0);
                output.positionCS.z = UNITY_RAW_FAR_CLIP_VALUE * output.positionCS.w; // behind everything
                return output;
            }

            #define NOISE(uv) SAMPLE_TEXTURE2D(_SMWeatherNoise, sampler_SMWeatherNoise, uv)

            half4 SkyFragment(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float3 way = normalize(input.way);
                float up = way.y, high = max(up, 0.0);
                half cover = (half)_Clouds.x, storm = (half)_Clouds.y;

                // The clouds are a wide, flat ceiling that sinks towards the horizon. Big heaps, smaller ones on them, and frayed edges.
                float2 at = way.xz / (high + 0.13);
                float2 slow = _Drift.xy, quick = _Drift.zw;
                half big = NOISE(at * 0.052 + slow).b, middle = NOISE(at * 0.137 + slow * 1.9 + 0.31).b, fine = NOISE(at * 0.39 + quick).a;
                half thick = big * 0.52h + middle * 0.3h + fine * 0.18h * (half)_Clouds.z + 0.09h * (1.0h - (half)_Clouds.z);
                // The same a little nearer to the sun: is there more cloud between here and the light?
                float2 toSun = _SunDirection.xz / (abs(_SunDirection.y) + 0.35) * 0.55;
                half before = NOISE((at + toSun) * 0.052 + slow).b * 0.6h + NOISE((at + toSun) * 0.137 + slow * 1.9 + 0.31).b * 0.4h;
                half here = big * 0.6h + middle * 0.4h;

                half from = lerp(0.74h, 0.14h, cover);
                half there = smoothstep(from, from + 0.2h, thick);
                there = lerp(there, 1.0h, smoothstep(0.78h, 0.98h, cover));   // no holes in a closed sky
                there *= (half)smoothstep(-0.02, 0.07, up);

                half lit = saturate(0.62h + (here - before) * 1.6h - 0.45h * saturate((thick - from) * 1.5h));
                lit = lerp(lit, 0.75h - 0.75h * smoothstep(0.25h, 0.8h, thick), max(storm, smoothstep(0.7h, 1.0h, cover)));
                half3 color = lerp((half3)_CloudDark.rgb, (half3)_CloudLight.rgb, lit);
                // The sun behind them: a bright patch, brighter where they are thin.
                half towards = (half)saturate(dot(way, _SunDirection.xyz));
                half glow = pow(towards, 24.0h) * 0.8h + pow(towards, 5.0h) * 0.16h;
                color += (half3)_SunGlow.rgb * (glow * (1.0h - 0.8h * saturate((thick - from) * 2.2h)) * (half)_Clouds.w);
                // Lightning inside.
                half struck = (half)_Flash.w * (0.22h + 2.4h * pow((half)saturate(dot(way, _Flash.xyz) * 0.5 + 0.5), 14.0h)) * (0.45h + thick);
                color += half3(0.75, 0.82, 1.0) * struck;
                half4 sky = half4(color * there, there);

                // The haze: one looks through more of it, the lower one looks.
                float through = _Haze.w * _HazeHeight / max(up + 0.012, 0.004);
                half haze = (half)(1.0 - exp(-through * through));
                sky = lerp(sky, half4((half3)_Haze.rgb, 1.0h), haze);
                return sky;
            }
            ENDHLSL
        }
    }
    Fallback Off
}
