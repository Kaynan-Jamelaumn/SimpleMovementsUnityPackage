// The weather around the camera (WeatherView.cs): drops, splashes, flakes, hailstones, clouds of sand and mist, leaves, lightning, tornadoes.
//
// Nothing here is an object of the scene. One mesh of many small squares, each with a random place (0-1), is drawn once for every kind of
// weather. The vertex shader puts the squares into a box around the camera that goes on and on in all directions: what leaves it on one
// side comes in on the other, so it is as dense everywhere and stays where it is in the world when the camera moves. Where it ends below
// says the map of WeatherCover.cs: on the ground, on water, on a roof - and never under it.
//
// It is in a Resources folder so it is always in a build.
Shader "Hidden/SimpleMovements/Weather"
{
    Properties
    {
        _BoxMin ("Corner of the box, and kind", Vector) = (0, 0, 0, 0)
        _Box ("Size of the box, and share that is there", Vector) = (20, 20, 20, 1)
        _Phase ("How far everything has moved, and time", Vector) = (0, 0, 0, 0)
        _Extra ("An eighth of it", Vector) = (0, 0, 0, 0)
        _Velocity ("Speed (m per s)", Vector) = (0, -9, 0, 0)
        _Passing ("Speed of the camera", Vector) = (0, 0, 0, 0)
        _Size ("Size, by kind", Vector) = (0.01, 0.03, 1, 0)
        _Fade ("Shows from, fully from, end of the box, softness", Vector) = (0.3, 1, 6, 1)
        _ColorA ("Colour", Color) = (1, 1, 1, 1)
        _ColorB ("Other colour", Color) = (1, 1, 1, 1)
    }

    SubShader
    {
        PackageRequirements { "com.unity.render-pipelines.universal": "14.0" }
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent+100" "RenderType"="Transparent" "IgnoreProjector"="True" }

        Pass
        {
            Name "Weather"
            Tags { "LightMode"="UniversalForward" }
            Blend One OneMinusSrcAlpha
            ColorMask RGB
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex WeatherVertex
            #pragma fragment WeatherFragment
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            #include "SimpleMovementsWeather.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _BoxMin;   // w: which kind
                float4 _Box;      // w: how many of the pieces are there (0-1)
                float4 _Phase;    // in boxes; w: seconds
                float4 _Extra;    // for those that move a little faster
                float4 _Velocity; // w: how much they are thrown about
                float4 _Passing;
                float4 _Size;
                float4 _Fade;
                half4 _ColorA;    // with the light in it; a: how much it covers
                half4 _ColorB;
            CBUFFER_END

            #include "SimpleMovementsWeatherPieces.hlsl"
            ENDHLSL
        }
    }
    Fallback Off
}
