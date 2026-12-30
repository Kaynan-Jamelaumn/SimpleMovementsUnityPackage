using System;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>Water that can have a place in the <see cref="WaterWaveTable"/>: a <see cref="WaterBasin"/>, or a look of the generated terrain's water.</summary>
internal interface IWaveSource
{
    /// <summary>Its waves as they are drawn now; false = it has none.</summary>
    bool ReadWaves(out WaterWaves.Settings settings);
}

/// <summary>
/// What the shaders need of the waves of every <see cref="WaterBasin"/> and of the generated terrain's water, worked out once in a frame
/// instead of again for every pixel: direction, length and speed of each wave. The picture is the same with and without it. There is
/// room for a few waters; any more, and other water, work it out in the shader (AnimeWaterWaves.hlsl). Works by itself.
/// </summary>
internal static class WaterWaveTable
{
    /// <summary>How many waters have a place, and how many rows each takes: SM_WAVE_SLOTS and SM_WAVE_ROWS in AnimeWaterWaveSettings.hlsl.</summary>
    internal const int Slots = 8, Rows = 27;

    private static readonly int Table = Shader.PropertyToID("_SMWaveTable");
    private static readonly IWaveSource[] owners = new IWaveSource[Slots];
    private static readonly Vector4[] rows = new Vector4[Slots * Rows];
    private static int used, filledAt = -1;

    /// <summary>How many places are free.</summary>
    internal static int Free => Slots - used;

    /// <summary>A place for this water: 1 and up, or 0 when all are taken.</summary>
    internal static int Take(IWaveSource water)
    {
        int free = Array.IndexOf(owners, water);
        if (free < 0)
        {
            free = Array.IndexOf(owners, null);
            if (free < 0)
                return 0;
            owners[free] = water;
            if (used++ == 0)
                RenderPipelineManager.beginCameraRendering += Fill;
        }
        filledAt = -1;
        return free + 1;
    }

    /// <summary>Gives the place back.</summary>
    internal static void Leave(IWaveSource water)
    {
        int at = Array.IndexOf(owners, water);
        if (at < 0)
            return;
        owners[at] = null;
        Array.Clear(rows, at * Rows, Rows);
        filledAt = -1;
        if (--used == 0)
            RenderPipelineManager.beginCameraRendering -= Fill;
    }

    private static void Fill(ScriptableRenderContext context, Camera camera)
    {
        if (Application.isPlaying && filledAt == Time.frameCount)
            return;
        filledAt = Time.frameCount;
        for (int i = 0; i < Slots; i++)
            if (owners[i] != null && owners[i].ReadWaves(out WaterWaves.Settings waves))
                WaterWaves.Prepare(waves, rows, i * Rows);
            else
                rows[i * Rows] = Vector4.zero; // nothing in it: the shader works it out
        Shader.SetGlobalVectorArray(Table, rows);
    }
}
