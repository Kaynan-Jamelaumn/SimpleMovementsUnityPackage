// Puffs of fire, venom, web and dust for the creatures' special attacks (CreatureEffect.cs): little low-poly lumps thrown,
// turned, coloured and shrunk here, so they need no particle system and look like the creatures.
//
// _Age: seconds since it started. A puff lives _Life seconds; new ones come for _Emit seconds. A stream is an _Emit longer than
// _Life, a burst a short one.
Shader "SimpleMovements/Creature Effect"
{
    Properties
    {
        [Enum(Breath, 0, Ring, 1, Burst, 2, Trail, 3)] _Shape ("Thrown As", Float) = 0
        [HDR] _ColorA ("Young", Color) = (1, 0.9, 0.5, 1)
        [HDR] _ColorB ("Grown", Color) = (1, 0.4, 0.1, 1)
        [HDR] _ColorC ("Old", Color) = (0.2, 0.12, 0.1, 1)
        _Glow ("Glows (0 = lit by the scene)", Range(0, 1)) = 1
        _Life ("Seconds A Puff Lives", Float) = 0.5
        _Emit ("Seconds New Ones Come", Float) = 0.8
        _Reach ("How Far They Fly (metres; Breath: × the object's length)", Float) = 1
        _Spread ("How Wide (metres)", Float) = 1
        _Fall ("Fall (metres in their life; negative = rise)", Float) = 0
        _SizeA ("Size When Young", Float) = 0.08
        _SizeB ("Size When Old", Float) = 0.35
        [HideInInspector] _Age ("Age", Float) = 0
    }

    SubShader
    {
        PackageRequirements { "com.unity.render-pipelines.universal": "12.0" }
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" "IgnoreProjector"="True" "DisableBatching"="True" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForwardOnly" }
            Cull Off

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex EffectVertex
            #pragma fragment EffectFragment
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
            half4 _ColorA;
            half4 _ColorB;
            half4 _ColorC;
            float _Shape;
            half _Glow;
            float _Life;
            float _Emit;
            float _Reach;
            float _Spread;
            float _Fall;
            float _SizeA;
            float _SizeB;
            float _Age;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float4 seed : TEXCOORD0;    // three random numbers; when in the stream it comes
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float4 fromCamera : TEXCOORD0;  // w: fog
                nointerpolation half3 color : TEXCOORD1;
            };

            float3 Turn(float3 p, float a, float b)
            {
                float2 s, c;
                sincos(float2(a, b), s, c);
                p.xz = float2(c.x * p.x + s.x * p.z, c.x * p.z - s.x * p.x);
                p.xy = float2(c.y * p.x - s.y * p.y, s.y * p.x + c.y * p.y);
                return p;
            }

            Varyings EffectVertex(Attributes input)
            {
                Varyings output = (Varyings)0;
                float4 seed = input.seed;
                float late = seed.w * min(_Life, _Emit);
                float turns = (_Age - late) / max(_Life, 1e-3);
                float born = floor(turns) * _Life + late;
                float t = frac(turns);
                bool there = turns >= 0.0 && born <= _Emit;

                float3 origin = float3(unity_ObjectToWorld._m03, unity_ObjectToWorld._m13, unity_ObjectToWorld._m23);
                float3 right = float3(unity_ObjectToWorld._m00, unity_ObjectToWorld._m10, unity_ObjectToWorld._m20);
                float3 up = float3(unity_ObjectToWorld._m01, unity_ObjectToWorld._m11, unity_ObjectToWorld._m21);
                float3 ahead = float3(unity_ObjectToWorld._m02, unity_ObjectToWorld._m12, unity_ObjectToWorld._m22);
                float wide = length(right);
                right /= max(wide, 1e-4);
                up = normalize(up);

                float angle = seed.x * 6.2831853, out01 = sqrt(seed.y), slowing = 1.0 - pow(1.0 - t, 1.6);
                float3 at;
                if (_Shape < 0.5) // breath: a cone as long as the object
                    at = ahead * (_Reach * slowing * (0.72 + 0.36 * seed.z)) + (right * cos(angle) + up * sin(angle)) * (out01 * _Spread * wide * pow(t, 0.85));
                else if (_Shape < 1.5) // ring: outwards over the ground
                    at = (right * cos(angle) + normalize(ahead) * sin(angle)) * ((0.25 + 0.75 * slowing) * _Reach * (0.8 + 0.3 * seed.z)) + float3(0, 4.0 * t * (1.0 - t) * _Spread * seed.y, 0);
                else if (_Shape < 2.5) // burst: up and out
                {
                    float rise = seed.y;
                    at = (float3(cos(angle), 0, sin(angle)) * sqrt(1.0 - rise * rise) * _Spread + float3(0, rise * _Reach, 0)) * (slowing * (0.6 + 0.5 * seed.z));
                }
                else // trail: left behind by what flies ahead
                    at = -normalize(ahead) * (_Reach * t) + (right * cos(angle) + up * sin(angle)) * (out01 * _Spread * (0.35 + 0.65 * t));
                at.y -= _Fall * t * t;

                float size = lerp(_SizeA, _SizeB, t) * (0.7 + 0.6 * seed.z) * smoothstep(0.0, 0.12, t + (_Shape > 2.5 ? 0.12 : 0.0)) * (1.0 - t * t * t);
                float3 corner = Turn(input.positionOS.xyz, seed.x * 9.0 + t * (3.0 + 5.0 * seed.y), seed.z * 7.0 + t * 4.0) * size;
                float3 positionWS = origin + at + corner;
                output.positionCS = there ? TransformWorldToHClip(positionWS) : float4(0, 0, -10, 1);
                output.fromCamera = float4(positionWS - _WorldSpaceCameraPos.xyz, ComputeFogFactor(output.positionCS.z));
                float shade = 0.85 + 0.3 * seed.z;
                output.color = (half3)((t < 0.45 ? lerp(_ColorA.rgb, _ColorB.rgb, (half)(t / 0.45)) : lerp(_ColorB.rgb, _ColorC.rgb, (half)((t - 0.45) / 0.55))) * shade);
                return output;
            }

            half4 EffectFragment(Varyings input) : SV_Target
            {
                half3 n = (half3)SafeNormalize(cross(ddy(input.fromCamera.xyz), ddx(input.fromCamera.xyz)));
                half3 v = (half3)SafeNormalize(-input.fromCamera.xyz);
                if (dot(n, v) < 0.0h) n = -n;
                Light sun = GetMainLight();
                half3 lit = max(0.0h, SampleSH(n)) + sun.color * (sun.distanceAttenuation * saturate(dot(n, sun.direction)));
                half3 own = (0.72h + 0.28h * dot(n, v)).xxx;
                half3 color = input.color * lerp(lit, own, _Glow);
                return half4(MixFog(color, input.fromCamera.w), 1);
            }
            ENDHLSL
        }
    }
}
