using UnityEngine;

/// <summary>
/// Reads the waves of a look - a material with the "SimpleMovements/Anime Water" shader - as they are drawn now: for the
/// <see cref="WaterWaveTable"/>, for the view below the surface and for what floats. Every <see cref="WaterBasin"/> has one, and every
/// look of the generated terrain's water (<see cref="WaterLooks"/>).
/// </summary>
internal sealed class WaveReader
{
    private readonly WaveVariation[] variations = new WaveVariation[WaveVariation.Count];
    private Shader seen;
    private bool tessellated;

    /// <summary>Does this material have such waves? Then its shader also reads what a mesh knows about its water (TEXCOORD2).</summary>
    internal static bool Has(Material look) => look != null && look.HasProperty(Ids.WaveSharpness) && WaveVariation.Has(look);

    /// <summary>Does the graphics card make the mesh of this look finer near the camera?</summary>
    internal static bool IsTessellated(Material look) => look != null && look.shader != null && look.shader.name == WaterBasin.TessellatedShader;

    /// <summary>
    /// The waves of a look in water of this wave size, less what the player's graphics settings leave out. False when it has none.
    /// </summary>
    /// <param name="cell">Metres between the points of the water's mesh.</param>
    /// <param name="own">Waves of its own that this water has instead of the material's; null = none.</param>
    /// <param name="nearCell">Metres between the points that are drawn close to the camera.</param>
    internal bool Read(Material look, float size, float cell, WaterWaveVariations own, out WaterWaves.Settings settings, out float nearCell)
    {
        settings = default;
        nearCell = cell;
        if (look == null || !look.HasProperty(Ids.WaveSharpness))
            return false;
        settings.Height = look.GetFloat(Ids.WaveHeight);
        settings.Length = WaterWaves.LengthIn(look.GetFloat(Ids.WaveLength), size);
        settings.Speed = look.GetFloat(Ids.WaveSpeed);
        settings.Sharpness = look.GetFloat(Ids.WaveSharpness);
        settings.Direction = look.GetFloat(Ids.WaveDirection);
        settings.CalmDepth = look.GetFloat(Ids.WaveFade);
        settings.Swell = look.GetFloat(Ids.Swell);
        settings.Less = Application.isPlaying ? GameSettings.WaterWavesLess : 0;
        settings.Variations = variations;
        if (own != null && own.isActiveAndEnabled)
            own.ReadShown(variations, out settings.Chaos);
        else if (WaveVariation.Has(look))
        {
            settings.Chaos = look.GetFloat(Ids.WaveChaos);
            for (int i = 0; i < variations.Length; i++)
                variations[i] = WaveVariation.Read(look, (WaveKind)i);
        }
        else
            return false;
        if (look.shader != seen)
        {
            seen = look.shader;
            tessellated = IsTessellated(look);
        }
        if (tessellated && Shader.GetGlobalVector(Ids.Less).x < 0.5f) // the same as in AnimeWaterTessellation.hlsl
            nearCell = Mathf.Clamp(look.GetFloat(Ids.TessSpacing), cell / 48f, cell);
        return true;
    }

    private static class Ids
    {
        public static readonly int WaveHeight = Shader.PropertyToID("_WaveHeight"), WaveLength = Shader.PropertyToID("_WaveLength"),
            WaveSpeed = Shader.PropertyToID("_WaveSpeed"), WaveSharpness = Shader.PropertyToID("_WaveSharpness"),
            WaveDirection = Shader.PropertyToID("_WaveDirection"), WaveFade = Shader.PropertyToID("_WaveFade"),
            WaveChaos = Shader.PropertyToID("_WaveChaos"), Swell = Shader.PropertyToID("_Swell"),
            TessSpacing = Shader.PropertyToID("_TessSpacing"), Less = Shader.PropertyToID("_SMWaterLess");
    }
}
