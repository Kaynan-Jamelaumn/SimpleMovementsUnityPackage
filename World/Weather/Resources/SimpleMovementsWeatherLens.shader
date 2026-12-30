// What the weather leaves on the glass of the player's camera (WeatherLens.cs): drops that sit there, run down and bend the picture, melting
// flakes, frost growing in from the edges, sand, shimmering heat, and the colours of the weather over everything. Under the HUD.
//
// Pass 1 takes the finished picture and bends it; it needs URP's render graph (WaterUrp.cs draws it). Pass 0 is for everything else: it
// lies over the picture and only shades the drops. It is in a Resources folder so it is always in a build.
Shader "Hidden/SimpleMovements/Weather Lens"
{
    Properties
    {
        _Water ("Drops, running drops, flakes, how far they bend", Vector) = (0, 0, 0, 1)
        _Edge ("Frost, sand, heat, flash", Vector) = (0, 0, 0, 0)
        _Blow ("Which way the wind blows over the picture", Vector) = (1, 0, 0, 0)
        _Clock ("Seconds; for the running drops", Vector) = (0, 0, 0, 0)
        _Bright ("Light from above", Vector) = (0.8, 0.85, 0.9, 1)
        _Dark ("Light from below", Vector) = (0.12, 0.13, 0.12, 1)
        _FrostColor ("Frost", Vector) = (0.8, 0.88, 1, 1)
        _SandColor ("Sand", Vector) = (0.6, 0.45, 0.28, 1)
        _Grade ("Tint of the picture, and how much colour it keeps", Vector) = (1, 1, 1, 1)
    }

    SubShader
    {
        PackageRequirements { "com.unity.render-pipelines.universal": "14.0" }
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent+950" "RenderType"="Transparent" "IgnoreProjector"="True" }

        HLSLINCLUDE
        #include "SimpleMovementsWeather.hlsl"

        TEXTURE2D(_SMUnderwaterScene); SAMPLER(sampler_SMUnderwaterScene); // the picture so far (WaterUrp.cs)

        CBUFFER_START(UnityPerMaterial)
            float4 _Water;
            float4 _Edge;
            float4 _Blow;
            float4 _Clock;
            float4 _Bright;
            float4 _Dark;
            float4 _FrostColor;
            float4 _SandColor;
            float4 _Grade;
        CBUFFER_END

        struct Attributes { float4 positionOS : POSITION; };
        struct Varyings { float4 positionCS : SV_POSITION; };

        Varyings LensVertex(Attributes input)
        {
            Varyings output = (Varyings)0;
            output.positionCS = float4(input.positionOS.xy, UNITY_NEAR_CLIP_VALUE, 1.0);
            return output;
        }

        float4 Chance(int2 cell, int what)
        {
            uint h = (uint)cell.x * 0x8DA6B343u ^ (uint)cell.y * 0xD8163841u ^ (uint)what * 0xCB1AB31Fu;
            h ^= h >> 15; h *= 0x2C1B3C6Du; h ^= h >> 12; h *= 0x297A2D39u; h ^= h >> 15;
            return float4(h & 255u, (h >> 8) & 255u, (h >> 16) & 255u, h >> 24) / 255.0;
        }

        half4 Noise(float2 at) { return SAMPLE_TEXTURE2D_LOD(_SMWeatherNoise, sampler_SMWeatherNoise, at, 0); }

        // How far from the middle of a drop, 1 = its edge: round, but no two are quite the same.
        float Round(float2 off, float radius, float4 own)
        {
            float d = length(off) / radius;
            float2 to = off / max(d * radius, 1e-5);
            float two = to.x * to.x - to.y * to.y, three = to.x * (1.0 - 4.0 * to.y * to.y);
            return d * (1.0 + (own.x - 0.5) * 0.22 * two + (own.y - 0.5) * 0.2 * three + 0.07 * to.y);
        }

        // Drops that hit the glass, sit there and dry. xy: which way the glass is bent there, z: how much of a drop there is.
        // One drop in each square of the picture, every few seconds another one at another place.
        float3 Beads(float2 p, float size, float amount, int what, float slowness)
        {
            float2 at = p / size;
            int2 cell = (int2)floor(at);
            float4 own = Chance(cell, what);
            float clock = _Clock.x / (slowness * (0.7 + 0.8 * own.x)) + own.y, turn = floor(clock), age = clock - turn;
            float4 now = Chance(cell + (int)turn * int2(7, 13), what + 1);
            float there = step(now.z * 1.02, amount) * smoothstep(0.0, 0.02, age) * (1.0 - smoothstep(0.45 + 0.45 * own.z, 1.0, age));
            float radius = lerp(0.08, 0.27, now.w * now.w) * (0.7 + 0.3 * there);
            float2 off = at - floor(at) - 0.5 - (now.xy - 0.5) * (0.9 - 2.0 * radius);
            float d = Round(off, radius, own);
            float shape = smoothstep(1.0, 0.8, d) * step(0.01, there);
            return float3(off / radius * (0.3 + 0.7 * d * d) * shape, shape * saturate(there * 1.6));
        }

        // Flakes that hit the glass and melt within a second or two.
        float Melting(float2 p, float size, float amount, int what)
        {
            float2 at = p / size;
            int2 cell = (int2)floor(at);
            float4 own = Chance(cell, what);
            float clock = _Clock.x / (1.1 + 1.6 * own.x) + own.y, turn = floor(clock), age = clock - turn;
            float4 now = Chance(cell + (int)turn * int2(7, 13), what + 1);
            float there = step(now.z * 1.02, amount) * smoothstep(0.0, 0.03, age) * (1.0 - smoothstep(0.25, 0.95, age));
            float radius = lerp(0.1, 0.3, now.w) * (1.0 - 0.35 * age);
            float2 off = at - floor(at) - 0.5 - (now.xy - 0.5) * (0.9 - 2.0 * radius);
            float d = length(off) / radius, turned = atan2(off.y, off.x + 1e-5) + own.w * 6.2831853;
            float star = 0.6 + 0.4 * pow(abs(cos(turned * 3.0)), 1.5);
            return smoothstep(1.0, 0.1, d / star) * there;
        }

        // Drops that run down, each in a lane of its own, and the wet track they leave.
        float3 Runs(float2 p, float width, float amount, int what)
        {
            int lane = (int)floor(p.x / width);
            float4 own = Chance(int2(lane, what), 3);
            float seconds = lerp(3.2, 8.5, own.x), clock = _Clock.y / seconds + own.y * 9.0, turn = floor(clock), s = clock - turn;
            float4 now = Chance(int2(lane, (int)turn), what + 4);
            float runs = step(now.x * 1.02, amount);
            // It sticks, gives way, sticks again.
            float down = s + 0.021 * sin(s * 34.0 + now.y * 6.0) + 0.03 * sin(s * 11.0 + now.z * 6.0);
            float head = 1.12 - 1.3 * down;
            float wander = 0.18 * sin(p.y * 7.0 + now.w * 20.0) + 0.09 * sin(p.y * 19.0 + now.y * 30.0) + _Blow.x * 0.12 * (1.0 - p.y);
            float x = frac(p.x / width) - 0.5 - (now.z - 0.5) * 0.4 - wander, radius = lerp(0.075, 0.13, now.w);
            float2 off = float2(x, (p.y - head) / width);
            float up = max(off.y, 0.0);
            float2 body = float2(off.x, off.y < 0.0 ? off.y : off.y * 0.55);  // pointed towards where it came from
            float d = length(body) / radius, shape = smoothstep(1.0, 0.78, d);
            float3 drop = float3(body / radius * (0.4 + 0.6 * d * d) * shape, shape);
            // The track gets narrower, breaks up into beads and dries.
            float old = saturate(up / 6.0), wide = radius * lerp(0.62, 0.2, old);
            float track = smoothstep(wide, wide * 0.4, abs(off.x)) * step(0.0, off.y) * (1.0 - smoothstep(0.5, 1.0, old)) * (1.0 - shape);
            track *= smoothstep(0.25, 0.45, frac(p.y * 26.0 + now.x * 5.0) * lerp(1.0, 0.55, old) + 0.35 * (1.0 - old));
            return (drop + float3(off.x / max(wide, 1e-3) * 0.5 * track, 0.0, track * 0.75)) * runs;
        }

        // How far out in the picture (0 = the middle, about 1 at the sides, 1.3 in the corners).
        float Rim(float2 uv)
        {
            float2 c = abs(uv * 2.0 - 1.0);
            return pow(pow(c.x, 3.0) + pow(c.y, 3.0), 1.0 / 3.0);
        }

        // Everything on the glass: which way the picture is bent (xy), how much water there is (z). The middle of the picture, where one
        // looks, stays clearer.
        float3 OnGlass(float2 uv, float2 p)
        {
            float3 water = 0.0;
            float clear = lerp(0.3, 1.0, smoothstep(0.25, 0.95, Rim(uv)));
            [branch] if (_Water.x > 0.01)
            {
                water += Beads(p, 0.12, _Water.x * 0.42 * clear, 11, 5.5);
                water += Beads(p + 0.037, 0.055, _Water.x * 0.45 * clear, 21, 4.0) * (1.0 - water.z);
                water += Beads(p + 0.013, 0.024, _Water.x * 0.5 * clear, 31, 3.0) * (1.0 - water.z);
            }
            [branch] if (_Water.y > 0.01)
            {
                float3 runs = Runs(p, 0.13, _Water.y * 0.8, 40);
                water = lerp(water, runs, saturate(runs.z));
            }
            return water;
        }

        // Frost and sand over a colour.
        half3 Edges(half3 color, float2 uv, float2 p, out half covers)
        {
            float rim = Rim(uv);
            covers = 0.0h;
            [branch] if (_Water.z > 0.01)
            {
                float amount = _Water.z * lerp(0.12, 0.42, smoothstep(0.3, 1.0, rim));
                half white = (half)saturate(Melting(p + 0.4, 0.06, amount, 61) + Melting(p + 0.21, 0.028, amount * 1.3, 71)) * 0.5h;
                color = lerp(color, (half3)_FrostColor.rgb, white);
                covers = max(covers, white);
            }
            [branch] if (_Edge.x > 0.01)
            {
                float n = Noise(p * 0.55).b * 0.6 + Noise(p * 1.7).a * 0.4;
                float grown = rim + (n - 0.5) * 0.55, from = lerp(1.5, 0.62, _Edge.x);
                half frost = (half)smoothstep(from, from + 0.42, grown);
                // Needles of ice in three directions.
                float2 q = p * 1.15, a = float2(q.x * 1.3, q.y * 8.5), b = float2(q.x * 0.5 + q.y * 0.866, (q.y * 0.5 - q.x * 0.866) * 6.5), c = float2(q.x * 0.5 - q.y * 0.866, (q.y * 0.5 + q.x * 0.866) * 6.5);
                half needles = max(Noise(a * float2(1.0, 0.8)).a, max(Noise(b * float2(1.3, 1.0) + 0.3).a, Noise(c * float2(1.3, 1.0) + 0.7).a));
                half ice = frost * saturate(0.3h + 0.75h * smoothstep(0.52h, 0.82h, needles) + 0.35h * smoothstep(0.5h, 1.0h, frost));
                color = lerp(color, (half3)_FrostColor.rgb * (0.8h + 0.35h * needles), ice * 0.88h);
                covers = max(covers, ice * 0.88h);
            }
            [branch] if (_Edge.y > 0.01)
            {
                float2 to = _Blow.xy;
                float2 along = float2(dot(p, to), dot(p, float2(-to.y, to.x)));
                half streaks = Noise(float2(along.x * 0.42 - _Clock.x * 1.15, along.y * 1.9 + 0.05 * sin(_Clock.x * 1.3))).a;
                half grains = Noise(float2(along.x * 1.7 - _Clock.x * 3.1, along.y * 2.6 + _Clock.x * 0.21)).g;
                half veil = (half)_Edge.y * ((half)smoothstep(0.45, 1.35, rim + (streaks - 0.5) * 0.3) * 0.62h + 0.07h) * (0.6h + 0.75h * streaks);
                color = lerp(color, (half3)_SandColor.rgb, saturate(veil));
                color = lerp(color, (half3)_SandColor.rgb * 0.45h, grains * (half)_Edge.y * 0.5h);
                covers = max(covers, saturate(veil + grains * (half)_Edge.y * 0.5h));
            }
            return color;
        }

        // The light a drop collects: like a small ball of glass it shows the world upside down, bright below, dark above.
        half3 Shine(float3 water)
        {
            half up = (half)smoothstep(-0.9, 0.9, water.y);
            half3 light = lerp((half3)_Bright.rgb, (half3)_Dark.rgb, up);
            half glint = (half)smoothstep(0.34, 0.1, length(water.xy - float2(-0.26, 0.3)));
            return light + (half3)_Bright.rgb * glint * 0.7h;
        }
        ENDHLSL

        Pass
        {
            Name "Weather Lens"
            Tags { "LightMode"="UniversalForward" }
            Blend One OneMinusSrcAlpha
            ColorMask RGB
            ZWrite Off
            ZTest Always
            Cull Off

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex LensVertex
            #pragma fragment LensFragment

            half4 LensFragment(Varyings input) : SV_Target
            {
                float2 uv = GetNormalizedScreenSpaceUV(input.positionCS), p = float2(uv.x * _ScreenParams.x / _ScreenParams.y, uv.y);
                float3 water = OnGlass(uv, p);
                half rim = (half)saturate(dot(water.xy, water.xy));
                half drop = (half)saturate(water.z) * (0.16h + 0.4h * rim);
                half4 result = half4(Shine(water) * drop, drop);
                half covers;
                half3 over = Edges(half3(0.0, 0.0, 0.0), uv, p, covers); // on black: the colour with its share already in it
                result = half4(over + result.rgb * (1.0h - covers), covers + result.a * (1.0h - covers));
                result.rgb += (half)_Edge.w;
                return result;
            }
            ENDHLSL
        }

        Pass
        {
            Name "Weather Lens Bend"
            Tags { "LightMode"="SMWeatherLens" }
            ColorMask RGB
            ZWrite Off
            ZTest Always
            Cull Off

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex LensVertex
            #pragma fragment LensFragment

            half4 LensFragment(Varyings input) : SV_Target
            {
                float2 uv = GetNormalizedScreenSpaceUV(input.positionCS), p = float2(uv.x * _ScreenParams.x / _ScreenParams.y, uv.y), at = uv;
                // Heat makes the air dance, most of all over the ground; still at the sides of the picture, where there is nothing to bend.
                [branch] if (_Edge.z > 0.01)
                {
                    float2 dance = Noise(float2(p.x * 1.1, p.y * 2.3 - _Clock.x * 0.16)).ba + Noise(float2(p.x * 2.7 + 0.4, p.y * 5.1 - _Clock.x * 0.31)).ab * 0.6 - 0.8;
                    float2 side = saturate(min(uv, 1.0 - uv) * 14.0);
                    at += dance * float2(0.0035, 0.006) * _Edge.z * side.x * side.y * smoothstep(1.0, 0.35, uv.y);
                }
                float3 water = OnGlass(uv, p);
                float2 bent = at - water.xy * float2(_ScreenParams.y / _ScreenParams.x, 1.0) * (0.085 * _Water.w * saturate(water.z));
                bent = clamp(bent, 0.002, 0.998);
                half3 color = (half3)SAMPLE_TEXTURE2D_LOD(_SMUnderwaterScene, sampler_SMUnderwaterScene, bent, 0).rgb;
                half rim = (half)saturate(dot(water.xy, water.xy)), drop = (half)saturate(water.z);
                color = lerp(color, color * (1.04h - 0.5h * rim) + Shine(water) * (0.06h + 0.16h * rim), drop);
                // The weather takes some of the colour away and tints the rest.
                half grey = dot(color, half3(0.2126h, 0.7152h, 0.0722h));
                color = lerp(half3(grey, grey, grey), color, (half)_Grade.w) * (half3)_Grade.rgb;
                half covers;
                color = Edges(color, uv, p, covers);
                return half4(color + (half)_Edge.w, 1.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
