// The light on a creature and the three ways of drawing it. Included by the ForwardLit pass only.
#ifndef SIMPLEMOVEMENTS_CREATURE_STYLES_INCLUDED
#define SIMPLEMOVEMENTS_CREATURE_STYLES_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
#include "SimpleMovementsCreature.hlsl"

#if defined(USE_CLUSTER_LIGHT_LOOP)
#define CREATURE_CLUSTERED USE_CLUSTER_LIGHT_LOOP
#define CREATURE_SUBTRACTIVE_CHECK CLUSTER_LIGHT_LOOP_SUBTRACTIVE_LIGHT_CHECK
#else
#define CREATURE_CLUSTERED USE_FORWARD_PLUS
#define CREATURE_SUBTRACTIVE_CHECK FORWARD_PLUS_SUBTRACTIVE_LIGHT_CHECK
#endif

// What the light does at one point.
struct CreatureLight
{
    half3 sun;          // colour of the sun (or moon)
    half3 sunDirection;
    half facing;        // -1..1: how far the surface faces it
    half shadow;        // 0 in shadow .. 1
    half3 sky;          // light from around that reaches this side
    half3 around;       // the same, averaged over all sides: flat tones use it
    half3 lamps;        // lamps, shaded softly
    half3 lampTones;    // lamps, one flat tone each
    half3 lampPower;    // lamps, whichever way the surface faces
};

void CreatureAddLamp(inout CreatureLight l, Light lamp, half3 n)
{
    half3 power = lamp.color * (lamp.distanceAttenuation * lamp.shadowAttenuation);
    half facing = dot(n, lamp.direction);
    l.lamps += power * saturate(facing);
    l.lampTones += power * CreatureRamp(0.06h, 0.13h, facing);
    l.lampPower += power;
}

CreatureLight CreatureGetLight(InputData inputData, half3 vertexLight)
{
    CreatureLight l = (CreatureLight)0;
    half3 n = inputData.normalWS;
    half4 shadowMask = half4(1, 1, 1, 1);
    Light sun = GetMainLight(inputData.shadowCoord, inputData.positionWS, shadowMask);
    l.sun = sun.color * sun.distanceAttenuation;
    l.sunDirection = sun.direction;
    l.facing = dot(n, sun.direction);
    l.shadow = sun.shadowAttenuation;
    l.sky = max(_MinLight.xxx, SampleSH(n));
    l.around = max(_MinLight.xxx, SampleSH(half3(0.0h, 0.15h, 0.0h)));
    l.lamps = l.lampTones = l.lampPower = vertexLight;
#if defined(_ADDITIONAL_LIGHTS)
    uint lights = GetAdditionalLightsCount();
    #if CREATURE_CLUSTERED
    [loop] for (uint lightIndex = 0; lightIndex < min(URP_FP_DIRECTIONAL_LIGHTS_COUNT, MAX_VISIBLE_LIGHTS); lightIndex++)
    {
        CREATURE_SUBTRACTIVE_CHECK
        Light lamp = GetAdditionalLight(lightIndex, inputData.positionWS, shadowMask);
        CreatureAddLamp(l, lamp, n);
    }
    #endif
    LIGHT_LOOP_BEGIN(lights)
        Light lamp = GetAdditionalLight(lightIndex, inputData.positionWS, shadowMask);
        CreatureAddLamp(l, lamp, n);
    LIGHT_LOOP_END
#endif
    return l;
}

// ------------------------------------------------------------------ A: Faceted
// One flat colour for every polygon; the sun and the sky fall on its own flat side.
half3 CreatureFaceted(half3 paint, half3 n, half3 v, half open, half gloss, CreatureLight l)
{
    half occlusion = open * lerp(1.0h, open, 0.15h); // about open ^ 1.15
    half3 color = paint * (l.sun * (saturate(l.facing) * l.shadow * (0.55h + 0.45h * occlusion)) + l.sky * occlusion + l.lamps * (0.4h + 0.6h * occlusion));
    half3 h = SafeNormalize(l.sunDirection + v);
    half shine = pow(saturate(dot(n, h)), 40.0h) * gloss * l.shadow * 0.55h * _Gloss;
    half back = 1.0h - saturate(dot(n, v));
    half rim = back * back * back * saturate(0.4h + 0.6h * n.y) * 0.30h * open;
    return color + (l.sun * shine + l.around * rim) * half3(0.9h, 0.97h, 1.0h);
}

// ------------------------------------------------------------------ C: Inked
// Two flat tones, a light on hard parts, ink lines. edge: pixels to the nearest line; width: of the line, in pixels.
half3 CreatureInked(half3 paint, half3 n, half3 v, half open, half gloss, half thin, float edge, float width, CreatureLight l)
{
    half grey = dot(paint, half3(0.3333h, 0.3333h, 0.3333h));
    paint = saturate(grey + (paint - grey) * 1.12h);
    half3 full = l.around + 0.61h * l.sun;
    half lit = CreatureRamp(0.06h, 0.13h, l.facing) * CreatureRamp(0.40h, 0.55h, l.shadow) * CreatureRamp(0.16h, 0.26h, open);
    half dark = CreatureRamp(0.12h, 0.06h, grey);
    half3 tint = lerp(_ShadeColor.rgb, _ShadeColor.rgb + (1.0h - _ShadeColor.rgb) * 0.32h, dark); // dark coats keep some drawing in their shadows
    half3 shade = paint * tint * (1.0h - 0.35h * CreatureRamp(0.30h, 0.20h, open)) * min(full, 3.0h * l.around);
    half3 color = lerp(shade, paint * full, lit) + paint * l.lampTones * 0.61h;
    half3 h = SafeNormalize(l.sunDirection + v);
    half shine = CreatureRamp(0.955h, 0.97h, dot(n, h)) * lit * step(0.2h, gloss) * _Gloss;
    color = lerp(color, min(paint * 1.35h + 0.18h, 1.0h) * full, shine);
    half3 behind = SafeNormalize(half3(-l.sunDirection.x, 0.62h, -l.sunDirection.z));
    half rim = (1.0h - lit) * CreatureRamp(0.34h, 0.26h, dot(n, v)) * CreatureRamp(0.40h, 0.50h, dot(n, behind)) * (1.0h - thin);
    color = lerp(color, paint * full, rim * 0.9h);
    return lerp(color, _InkColor.rgb, (half)saturate(width - edge + 0.5));
}

// ------------------------------------------------------------------ H: Dark ink
// As many lines as the picture has room for: twice as many each time the creature comes closer.
half CreatureLines(float u, float spacing)
{
    float g = max(length(float2(ddx(u), ddy(u))), 1e-6);
    float f = log2(1.0 / (g * spacing)), low = floor(f);
    float2 wave = abs(frac(u * exp2(float2(low, low + 1.0))) - 0.5) * 2.0;
    return (half)lerp(wave.x, wave.y, f - low);
}

// Black shadows, hatching that follows the coat, a grim palette. spacing: pixels between hatch lines.
half3 CreatureDarkInk(half3 paint, half3 n, half3 v, half open, half gloss, half thin, float edge, float width, float2 hatch, float spacing, CreatureLight l)
{
    half grey = CreatureLuma(paint);
    paint = (grey + (paint - grey) * 0.62h) * half3(0.90h, 0.84h, 0.78h);
    half sun = CreatureLuma(l.sun), around = CreatureLuma(l.around), lamps = CreatureLuma(l.lamps), power = CreatureLuma(l.lampPower);
    // Brightness as an eye used to this light sees it: a night or a cave is drawn like a day, only darker.
    half used = max(max((sun + around + power) / 1.395h, 2.2h * around), 1e-3h);
    half light = (0.977h * (sun * saturate(l.facing) * l.shadow + lamps) + around * (0.94h + 0.50h * n.y) * open) / used;
    half paper = CreatureNoise(hatch * 17.0);
    half y = 0.90h * light - 0.03h + 0.05h * paper + 0.03h * CreatureNoise(hatch * 58.0);
    half first = CreatureLines(hatch.x + 0.004 * CreatureNoise(hatch * 9.0), spacing);
    half second = CreatureLines(hatch.y, spacing);
    half wide = CreatureLine4(half4(0.20h, 0.34h, 0.50h, 0.68h), half4(1.15h, 0.62h, 0.27h, 0.0h), y);
    half cross = CreatureLine4(half4(0.18h, 0.28h, 0.36h, 1.0h), half4(0.6h, 0.3h, 0.0h, 0.0h), y);
    half ink = CreatureRamp(-0.10h, 0.10h, wide * (1.0h + 0.25h * paper) - first);
    ink = max(ink, CreatureRamp(-0.10h, 0.10h, cross - second));
    ink = max(ink, CreatureRamp(0.215h, 0.185h, y));
    ink *= step(gloss, 0.75h); // eyes stay clear
    half3 full = l.around + 0.61h * (l.sun + l.lampPower);
    half tone = CreatureLine4(half4(0.0h, 0.45h, 0.80h, 1.2h), half4(0.55h, 0.72h, 1.0h, 1.16h), y);
    half3 color = paint * (tone * (0.94h + 0.14h * CreatureNoise(hatch * 19.0 + 7.3)) * (1.0h + 0.22h * CreatureRamp(0.92h, 0.98h, y))) * full;
    color = lerp(color, _InkColor.rgb + paint * full * 0.03h, ink);
    half3 h = SafeNormalize(l.sunDirection + v);
    color = lerp(color, half3(0.82h, 0.74h, 0.60h) * full, CreatureRamp(0.95h, 0.97h, dot(n, h)) * step(0.2h, gloss) * l.shadow * 0.8h * _Gloss);
    half3 behind = SafeNormalize(half3(-l.sunDirection.x, 0.95h, -l.sunDirection.z));
    half rim = CreatureRamp(0.30h, 0.20h, dot(n, v)) * CreatureRamp(0.45h, 0.60h, dot(n, behind)) * (1.0h - thin);
    color = lerp(color, _RimColor.rgb * full, rim * 0.85h);
    return lerp(color, _InkColor.rgb, (half)saturate(width - edge + 0.5));
}

#endif
