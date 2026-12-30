// Cartoon / anime water for URP (Unity 6 and newer): real 3D waves, ripples, a net of light on the surface, shallow-to-deep
// colour, foam that rolls to the shore and around everything that stands in the water, refraction, moving light on the ground
// (caustics), sun glints and a view from below. The waves are up to six variations that overlap, each with its own direction,
// size and speed, and each can be switched off. Large, soft areas make the water lighter and darker, calmer and livelier, so
// that a wide lake or sea does not look the same everywhere ("Large Areas"). The player's graphics settings can leave out waves and effects.
// "Realistic (0) to Anime (1)" turns the soft, realistic drawing into crisp cartoon shapes.
//
// Works on:
//  - water made with WaterBasin (Tools > Painted Terrain > Fill a Hole With Water): the mesh knows the depth and the distance to the shore (TEXCOORD2),
//    and the current of a river (TEXCOORD1)
//  - the generated terrain's water meshes (TerrainGenerator > Water Material): depth and water type in the vertex colour, current in TEXCOORD1
//  - any flat mesh, such as a Unity Plane.
// Refraction needs "Opaque Texture" and foam around objects needs "Depth Texture" on the URP asset; without them it still works, drawn simply
// see-through and with what the mesh knows about its depth.
Shader "SimpleMovements/Anime Water"
{
    Properties
    {
        [Header(Look)]
        _Anime ("Realistic (0) to Anime (1)", Range(0, 1)) = 0.8
        _ShallowColor ("Shallow Color", Color) = (0.25, 0.80, 0.76, 1)
        _DeepColor ("Deep Color", Color) = (0.03, 0.29, 0.53, 1)
        _DeepAt ("Deep Color From Depth (m)", Range(0.2, 40)) = 5
        _ClearTo ("See Through To (m)", Range(0.1, 40)) = 5
        _Refraction ("Refraction (bending)", Range(0, 1)) = 0.4

        [Header(Waves)]
        _WaveHeight ("Wave Height (m)", Range(0, 3)) = 0.35
        _WaveLength ("Wave Length (m)", Range(0.5, 80)) = 8
        _WaveSpeed ("Wave Speed", Range(0, 3)) = 0.8
        _WaveSharpness ("Wave Sharpness", Range(0, 2)) = 1.2
        _WaveDirection ("Direction (degrees)", Range(0, 360)) = 35
        _WaveFade ("Calm In Water Shallower Than (m)", Range(0.05, 10)) = 1.2
        _Swell ("Waterline Creep (m)", Range(0, 0.2)) = 0.03

        // Six wave variations that overlap (WaveVariation.cs, WaterMaterialGUI.cs): A = on, height, length, direction; B = spread, speed, sharpness, chaos
        _WaveChaos ("Chaos Of All Variations", Range(0, 2)) = 1
        _Wave1A ("Main Swell", Vector) = (1, 0.60, 1.00, 0)
        _Wave1B ("Main Swell", Vector) = (35, 1, 1, 0.6)
        _Wave2A ("Cross Swell", Vector) = (1, 0.42, 0.71, 74)
        _Wave2B ("Cross Swell", Vector) = (50, 1, 1, 0.7)
        _Wave3A ("Back Swell", Vector) = (1, 0.28, 0.53, -105)
        _Wave3B ("Back Swell", Vector) = (60, 1, 1, 0.7)
        _Wave4A ("Wind Waves", Vector) = (1, 0.24, 0.31, -38)
        _Wave4B ("Wind Waves", Vector) = (80, 1, 1.1, 0.8)
        _Wave5A ("Chop", Vector) = (1, 0.14, 0.21, 152)
        _Wave5B ("Chop", Vector) = (120, 1, 1, 0.9)
        _Wave6A ("Small Waves", Vector) = (1, 0.05, 0.12, 35)
        _Wave6B ("Small Waves", Vector) = (140, 1, 1, 1)

        [Header(Large Areas)]
        _Variety ("Variety", Range(0, 1)) = 0.65
        _VarietySize ("Size Of The Areas (m)", Range(4, 300)) = 45
        _WindStreaks ("Wind Streaks", Range(0, 1)) = 0.3

        [Header(Ripples)]
        [Normal][NoScaleOffset] _RippleMap ("Ripples (normal map)", 2D) = "bump" {}
        _RippleSize ("Ripple Size (m)", Range(0.2, 40)) = 6
        _RippleStrength ("Ripple Strength", Range(0, 2)) = 0.7
        _DriftSpeed ("Drift Speed (m per s)", Range(0, 3)) = 0.35

        [Header(Light Net on the Surface)]
        [NoScaleOffset] _NetMap ("Light Net", 2D) = "black" {}
        _NetColor ("Net Color", Color) = (0.72, 0.98, 0.95, 1)
        _NetSize ("Net Size (m)", Range(0.5, 60)) = 10
        _NetStrength ("Net Strength", Range(0, 1)) = 0.45
        _NetThickness ("Net Thickness", Range(0, 1)) = 0.35
        [Enum(Everywhere, 0, In Patches, 1)] _NetStyle ("Net Shows", Float) = 0
        _NetPatches ("In Patches: How Much", Range(0, 1)) = 0.75
        _NetDeep ("In Patches: Less Over Deep Water", Range(0, 1)) = 0.6
        _NetFar ("In Patches: Fades Out From (m)", Range(5, 500)) = 60

        [Header(Foam)]
        [NoScaleOffset] _FoamMap ("Foam", 2D) = "gray" {}
        _FoamColor ("Foam Color", Color) = (0.95, 1, 1, 1)
        _FoamSize ("Foam Size (m)", Range(0.3, 40)) = 4
        _FoamWidth ("Shore Foam Width (m)", Range(0, 12)) = 2
        _FoamLines ("Rolling Lines", Range(0, 6)) = 2
        _FoamSpeed ("Rolling Speed", Range(0, 2)) = 0.22
        _ObjectFoam ("Foam Around Objects (m)", Range(0, 1.5)) = 0.22
        _CrestFoam ("Foam On Wave Crests", Range(0, 1)) = 0
        _RapidsFoam ("Foam On Fast Rivers", Range(0, 1)) = 0.6

        [Header(Light)]
        [NoScaleOffset] _CausticsMap ("Caustics", 2D) = "black" {}
        _CausticsSize ("Caustics Size (m)", Range(0.3, 40)) = 5
        _CausticsStrength ("Caustics Strength", Range(0, 3)) = 1
        _CausticsDepth ("Caustics Fade With Depth (m)", Range(0.2, 40)) = 4
        _SkyColor ("Sky Color On The Water", Color) = (0.62, 0.86, 1, 1)
        _SkyReflection ("Real Sky Reflection", Range(0, 1)) = 0.5
        _Reflection ("Reflection Strength", Range(0, 1)) = 0.6
        _Glints ("Sun Glints", Range(0, 3)) = 1
        _Smoothness ("Glint Sharpness", Range(0, 1)) = 0.8

        [Header(Rivers)]
        [Toggle(_FLOW)] _Flow ("Follow The Current", Float) = 0
        _FlowSpeed ("Current Speed", Range(0, 4)) = 1

        [Header(Below the Surface)]
        _UnderwaterColor ("Underwater Color", Color) = (0.05, 0.42, 0.55, 1)
        _UnderwaterRange ("Underwater View Range (m)", Range(1, 100)) = 16
        _LightBeams ("Light Beams Under Water", Range(0, 2)) = 0.6
        // 0 = off. Drawn by Underwater.shader in the water of a WaterBasin.
        _BeamShadows ("Objects Block The Beams", Range(0, 1)) = 0
        _DepthLight ("Darker And Bluer With The Depth", Range(0, 1)) = 0
        _UnderwaterWobble ("Wobble", Range(0, 1)) = 0
        _Specks ("Floating Specks", Range(0, 1)) = 0
        _Bubbles ("Bubbles", Range(0, 1)) = 0

        // Only used by "SimpleMovements/Anime Water Tessellated", which has the same settings: the Inspector switches between the two.
        [HideInInspector] _TessSpacing ("Finest Spacing (m)", Range(0.1, 2)) = 0.3
    }

    SubShader
    {
        PackageRequirements { "com.unity.render-pipelines.universal": "14.0" }
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent-20" "RenderType"="Transparent" "IgnoreProjector"="True" "DisableBatching"="True" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }
            Blend One OneMinusSrcAlpha
            ZWrite On
            Cull Off
            // Marks where the water is seen from above, so the underwater view (Underwater.shader) stays below the waterline.
            Stencil
            {
                Ref 1
                WriteMask 1
                CompFront Always
                PassFront Replace
                CompBack Always
                PassBack Zero
            }

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex WaterVert
            #pragma fragment WaterFrag
            #pragma shader_feature_local _FLOW
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #if UNITY_VERSION >= 600010
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #else
            #pragma multi_compile _ _FORWARD_PLUS
            #endif
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            #define _SURFACE_TYPE_TRANSPARENT 1
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"
            #include "AnimeWaterWaveSettings.hlsl"
            #include "AnimeWater.hlsl"
            ENDHLSL
        }
    }

    CustomEditor "WaterMaterialGUI"

    // Not URP: the terrain package's simpler water.
    Fallback "SimpleMovements/Water"
}
