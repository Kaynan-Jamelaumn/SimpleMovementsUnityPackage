// Water for the terrain package's water meshes (see MeshGenerator.GenerateWaterMesh), for URP and the Built-in
// render pipeline (HDRP: assign your own water materials on the TerrainGenerator). It needs no textures - it
// reads everything from the water mesh:
//   vertex color r  = water depth (0 at the shoreline, 1 at 10+ units deep)  -> shallow/deep colour, shore foam,
//                                                                              wave fade near the shore
//   vertex color g  = water type (0.25 ocean, 0.5 lake, 0.75 pond, 1 river, 1.25 waterfall) -> wave size
//   uv2 (TEXCOORD1) = flow direction x speed in world X/Z (rivers; 0 on still water) -> ripples move downstream,
//                                                                              faster and foamier on rapids
// Waves and ripples are computed in world space, so they continue seamlessly across chunks.
// The waves are the same six variations as in "SimpleMovements/Anime Water" (WaveVariation.cs), each with its own switch, direction,
// size and speed, but they only go up and down. The two shortest are off: they need a finer mesh than far chunks have.
// It is in a Resources folder so it is always included in builds; the terrain uses it automatically for
// any water type with no material assigned on the TerrainGenerator.
Shader "SimpleMovements/Water"
{
    Properties
    {
        _ShallowColor ("Shallow Color", Color) = (0.22, 0.58, 0.62, 0.45)
        _DeepColor ("Deep Color", Color) = (0.04, 0.2, 0.36, 0.88)
        _DepthRange ("Depth Colour Range", Range(0.05, 1)) = 0.5
        _FoamColor ("Foam Color", Color) = (0.94, 0.97, 1, 1)
        _ShoreFoam ("Shore Foam Width", Range(0, 0.3)) = 0.06
        _RapidsFoam ("Rapids Foam", Range(0, 1)) = 0.5
        _ForceFoam ("Foam Everywhere (waterfalls)", Range(0, 1)) = 0
        _WaveHeight ("Wave Height", Range(0, 3)) = 0.4
        _WaveLength ("Wave Length", Float) = 22
        _WaveSpeed ("Wave Speed", Float) = 1.1
        _WaveDirection ("Main Wave Direction (degrees)", Range(0, 360)) = 37
        // Six wave variations that overlap (WaterMaterialGUI.cs): A = on, height, length, direction; B = spread, speed, sharpness (not used here), chaos
        _WaveChaos ("Chaos Of All Variations", Range(0, 2)) = 1
        _Wave1A ("Main Swell", Vector) = (1, 0.60, 1.00, 0)
        _Wave1B ("Main Swell", Vector) = (35, 1, 1, 0.6)
        _Wave2A ("Cross Swell", Vector) = (1, 0.42, 0.71, 74)
        _Wave2B ("Cross Swell", Vector) = (50, 1, 1, 0.7)
        _Wave3A ("Back Swell", Vector) = (1, 0.28, 0.53, -105)
        _Wave3B ("Back Swell", Vector) = (60, 1, 1, 0.7)
        _Wave4A ("Wind Waves", Vector) = (1, 0.20, 0.36, -38)
        _Wave4B ("Wind Waves", Vector) = (80, 1, 1, 0.8)
        _Wave5A ("Chop", Vector) = (0, 0.14, 0.21, 152)
        _Wave5B ("Chop", Vector) = (120, 1, 1, 0.9)
        _Wave6A ("Small Waves", Vector) = (0, 0.05, 0.12, 35)
        _Wave6B ("Small Waves", Vector) = (140, 1, 1, 1)
        _RippleScale ("Ripple Scale", Float) = 0.45
        _RippleStrength ("Ripple Strength", Range(0, 1)) = 0.35
        _FlowSpeed ("Flow Speed", Float) = 0.8
        _Smoothness ("Smoothness", Range(0, 1)) = 0.88
        _SkyColor ("Reflected Sky Color", Color) = (0.62, 0.76, 0.9, 1)
        _FresnelPower ("Fresnel Power", Range(1, 8)) = 4
    }

    CGINCLUDE
    #include "UnityCG.cginc"

    fixed4 _ShallowColor, _DeepColor, _FoamColor, _SkyColor;
    float _DepthRange, _ShoreFoam, _RapidsFoam, _ForceFoam;
    float _WaveHeight, _WaveLength, _WaveSpeed, _WaveDirection, _WaveChaos;
    float4 _Wave1A, _Wave1B, _Wave2A, _Wave2B, _Wave3A, _Wave3B, _Wave4A, _Wave4B, _Wave5A, _Wave5B, _Wave6A, _Wave6B;
    // What the player's graphics settings leave out (GameSettings.cs), 0 = nothing.
    // x: 1 = medium water effects, 2 = low. y: 1 = three wave variations, 2 = two simple waves, 3 = none.
    float4 _SMWaterLess;
    float _RippleScale, _RippleStrength, _FlowSpeed;
    float _Smoothness, _FresnelPower;

    // Main (directional) light: URP sets _MainLight*, the Built-in pipeline _WorldSpaceLightPos0/_LightColor0;
    // the other pipeline's values stay zero.
    float4 _MainLightPosition;
    half4 _MainLightColor;
    half4 _LightColor0;

    struct appdata
    {
        float4 vertex : POSITION;
        float4 color : COLOR;
        float2 flow : TEXCOORD1;
    };

    struct v2f
    {
        float4 pos : SV_POSITION;
        float3 worldPos : TEXCOORD0;
        float3 normal : TEXCOORD1;
        float2 flow : TEXCOORD2;
        float2 water : TEXCOORD3; // x = depth (0-1), y = type
        UNITY_FOG_COORDS(4)
    };

    // How big waves are on each water type (from the mesh's type channel).
    float WaveScale(float type)
    {
        float t = type * 4.0;
        if (t < 1.5) return 1.0;   // ocean
        if (t < 2.5) return 0.35;  // lake
        if (t < 3.5) return 0.12;  // pond
        if (t < 4.5) return 0.06;  // river
        return 0.0;                // waterfall
    }

    // The waves in world space; returns the height and its slope (d/dx, d/dz). The variations and their chaos are explained in
    // AnimeWaterWaves.hlsl.
    float3 Waves(float2 p, float time)
    {
        float most = _SMWaterLess.y < 0.5 ? 6.0 : _SMWaterLess.y < 1.5 ? 3.0 : _SMWaterLess.y < 2.5 ? 2.0 : 0.0;
        bool pairs = _SMWaterLess.y < 1.5;
        float4 a[6] = { _Wave1A, _Wave2A, _Wave3A, _Wave4A, _Wave5A, _Wave6A }, b[6] = { _Wave1B, _Wave2B, _Wave3B, _Wave4B, _Wave5B, _Wave6B };
        const float4 bends[6] = { float4(0.05, 0.06, 0.07, 0.08), float4(0.05, -0.06, 0.07, -0.08), float4(-0.05, 0.06, 0.07, -0.08),
            float4(0.05, 0.06, -0.07, -0.08), float4(-0.05, 0.06, -0.07, 0.08), float4(0.05, -0.06, -0.07, 0.08) };
        const float4 groups[6] = { float4(0.6, 0.3, -0.4, 0.3), float4(-0.3, 0.6, 0.3, 0.4), float4(0.4, -0.4, 0.6, 0.2),
            float4(-0.6, 0.2, 0.3, 0.5), float4(0.3, 0.5, 0.4, -0.4), float4(0.5, -0.5, 0.3, -0.3) };
        const float ratios[6] = { 0.77, 0.83, 0.71, 0.79, 0.68, 0.74 };
        const float4 slowX = float4(2.0422274, -1.0734194, -0.8144941, 0.4923325), slowZ = float4(1.1156739, 1.2013856, -0.7716718, -0.5994349);

        float size = max(0.5, _WaveLength);
        // Four slow, long movements that wander over the water: they bend the crests and make waves grow and fade.
        float4 slow = (slowX * p.x + slowZ * p.y) / size - float4(0.12, 0.09, 0.075, 0.05) * (_WaveSpeed * time) + float4(0.0, 1.9, 4.2, 2.7), s = sin(slow), c = cos(slow);
        float3 result = 0;
        [unroll]
        for (int i = 0; i < 6; i++)
        {
            [branch] if (a[i].x * a[i].y > 1e-4 && most > 0.5)
            {
                most -= 1.0;
                float chaos = pairs ? saturate(b[i].w * _WaveChaos) : 0.0, grown = 0.4 * chaos * clamp(dot(groups[i], s), -1.0, 1.0);
                float3 bend = chaos * float3(size * dot(bends[i], s), dot(bends[i], c * slowX), dot(bends[i], c * slowZ));
                [unroll]
                for (int second = 0; second < 2; second++)
                {
                    [branch] if (second == 0 || pairs)
                    {
                        float side = second == 0 ? 1.0 : -1.0, share = max(0.02, a[i].z * (second == 0 ? 1.0 : ratios[i]));
                        float height = a[i].y * (pairs ? (second == 0 ? 0.6 : 0.4) * (1.0 - 0.4 * chaos - side * grown) : 0.65);
                        float angle = radians(_WaveDirection + a[i].w + (pairs ? side * 0.5 * b[i].x : 0.0)), k = 6.2831853 / (size * share), sine, cosine;
                        float2 dir = float2(cos(angle), sin(angle));
                        sincos(k * (dot(dir, p) + bend.x) - _WaveSpeed * b[i].y * time / sqrt(share) + 1.7 * i + 2.4 * second, sine, cosine);
                        result += height * float3(sine, k * cosine * (dir + bend.yz));
                    }
                }
            }
        }
        return result * 0.8;
    }

    v2f vert(appdata v)
    {
        v2f o;
        float3 worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
        float depth = saturate(v.color.r);
        // Full waves from ~2.5 units deep; none at the shoreline, so they never climb the bank.
        float amplitude = _WaveHeight * WaveScale(v.color.g) * saturate(depth * 4.0);
        float3 wave = Waves(worldPos.xz, _Time.y) * amplitude;
        worldPos.y += wave.x;

        o.worldPos = worldPos;
        o.normal = normalize(float3(-wave.y, 1.0, -wave.z));
        o.pos = mul(UNITY_MATRIX_VP, float4(worldPos, 1.0));
        o.flow = v.flow;
        o.water = float2(depth, v.color.g);
        UNITY_TRANSFER_FOG(o, o.pos);
        return o;
    }

    float Hash(float2 p)
    {
        p = frac(p * float2(123.34, 456.21));
        p += dot(p, p + 45.32);
        return frac(p.x * p.y);
    }

    float Noise(float2 p)
    {
        float2 i = floor(p), f = frac(p);
        float2 u = f * f * (3.0 - 2.0 * f);
        return lerp(lerp(Hash(i), Hash(i + float2(1, 0)), u.x), lerp(Hash(i + float2(0, 1)), Hash(i + float2(1, 1)), u.x), u.y);
    }

    float Ripples(float2 p)
    {
        float r = Noise(p) * 0.65;
        [branch] if (_SMWaterLess.x < 0.5)
            r += Noise(p * 2.3 + 17.0) * 0.35;
        else
            r += 0.175; // the player's Water Quality below High: only the coarse ripples
        return r;
    }

    // Slope of the ripple pattern at p (finite differences).
    float2 RippleSlope(float2 p)
    {
        const float e = 0.15;
        float h = Ripples(p);
        return float2(Ripples(p + float2(e, 0)) - h, Ripples(p + float2(0, e)) - h) / e;
    }

    fixed4 frag(v2f i) : SV_Target
    {
        float depth = i.water.x;
        float isFall = max(step(1.1, i.water.y), _ForceFoam);
        float speed = length(i.flow);

        // Flow mapping: two copies of the ripples drift downstream half a cycle apart and cross-fade,
        // so the pattern moves with the current without stretching. Still water drifts slowly.
        float2 flow = i.flow * _FlowSpeed + float2(0.05, 0.03);
        float cycle = 2.0;
        float phase0 = frac(_Time.y / cycle);
        float phase1 = frac(_Time.y / cycle + 0.5);
        float weight0 = 1.0 - abs(1.0 - 2.0 * phase0);
        float2 p = i.worldPos.xz * _RippleScale;
        // On Low still water has one layer that drifts on and on.
        bool still = _SMWaterLess.x > 1.5 && speed < 0.01;
        float2 drift = float2(0.05, 0.03) * _Time.y, slope;
        [branch] if (still)
            slope = RippleSlope(p - drift * _RippleScale);
        else
            slope = RippleSlope(p - flow * phase0 * cycle * _RippleScale) * weight0
                  + RippleSlope(p - flow * phase1 * cycle * _RippleScale + 0.37) * (1.0 - weight0);
        float rippleStrength = _RippleStrength * (1.0 + 0.5 * saturate(speed * 0.5));
        float3 normal = normalize(i.normal + float3(-slope.x, 0, -slope.y) * rippleStrength * 0.35);

        // Shallow-to-deep colour and opacity.
        float deep = saturate(depth / max(0.05, _DepthRange));
        fixed4 color = lerp(_ShallowColor, _DeepColor, deep);

        // Lighting: main light diffuse + specular, sky reflection by Fresnel.
        bool urpLight = any(_MainLightColor.rgb > 0);
        float3 lightDir = normalize(urpLight ? _MainLightPosition.xyz : _WorldSpaceLightPos0.xyz + float3(0, 1e-4, 0));
        float3 lightColor = urpLight ? _MainLightColor.rgb : _LightColor0.rgb;
        float3 viewDir = normalize(_WorldSpaceCameraPos - i.worldPos);
        float diffuse = saturate(dot(normal, lightDir)) * 0.6 + 0.4;
        float3 halfDir = normalize(lightDir + viewDir);
        float specPower = exp2(10.0 * _Smoothness + 1.0);
        float specular = pow(saturate(dot(normal, halfDir)), specPower) * _Smoothness;
        float fresnel = pow(1.0 - saturate(dot(normal, viewDir)), _FresnelPower);

        float3 ambient = max(unity_AmbientSky.rgb, 0.25);
        float3 rgb = color.rgb * (lightColor * diffuse + ambient * 0.5);
        rgb = lerp(rgb, _SkyColor.rgb * max(ambient, lightColor * 0.8), fresnel * 0.6);
        rgb += lightColor * specular;
        float alpha = saturate(color.a + fresnel * 0.25 + specular);

        // Foam: a band along the shore, on fast water (rapids) and all over waterfalls.
        // (moved by the same two-phase flow offsets as the ripples, which stay small however long the game runs)
        float shore = 1.0 - smoothstep(0.0, max(0.001, _ShoreFoam), depth);
        float rapids = saturate((speed - 1.2) * 0.5) * _RapidsFoam;
        float wanted = max(shore * 0.8, max(rapids, isFall)), foam = 0.0;
        [branch] if (wanted > 0.0)
        {
            float2 q = i.worldPos.xz * 0.9;
            float foamNoise;
            [branch] if (still)
                foamNoise = Ripples(q - drift * 0.9);
            else
                foamNoise = Ripples(q - flow * phase0 * cycle * 0.9) * weight0
                          + Ripples(q - flow * phase1 * cycle * 0.9 + 0.37) * (1.0 - weight0);
            foam = saturate(wanted * smoothstep(0.35, 0.75, foamNoise + max(rapids, isFall) * 0.4));
        }
        rgb = lerp(rgb, _FoamColor.rgb * (diffuse * 0.8 + 0.3), foam * _FoamColor.a);
        alpha = max(alpha, foam * 0.9);

        fixed4 result = fixed4(rgb, alpha);
        UNITY_APPLY_FOG(i.fogCoord, result);
        return result;
    }
    ENDCG

    // Universal Render Pipeline
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Back
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_fog
            ENDCG
        }
    }

    // Built-in render pipeline
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Pass
        {
            Tags { "LightMode"="ForwardBase" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Back
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_fog
            ENDCG
        }
    }

    CustomEditor "WaterMaterialGUI"
    Fallback Off
}
