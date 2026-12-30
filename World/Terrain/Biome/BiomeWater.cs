using System;
using UnityEngine;

/// <summary>
/// How the lakes, or the ponds, of one biome differ from those of the rest of the world (see <see cref="Biome.lakeWater"/>). The start
/// values change nothing. Oceans and rivers run through many biomes, so they look the same everywhere.
/// </summary>
[Serializable]
public sealed class BiomeWater
{
    [Tooltip("Material of these waters in this biome, e.g. a green, murky one for a swamp or a clear one for the mountains. Empty = the material of the whole world (Terrain Generator > Water).")]
    public Material look;

    [Tooltip("How big they are compared with the sizes set in the Terrain Generator (1 = as set there). A water that would leave its place in the world's grid is made as big as fits.")]
    [Range(0.25f, 2f)] public float size = 1f;

    [Tooltip("How deep they are compared with the depth set in the Terrain Generator (1 = as set there).")]
    [Range(0.25f, 3f)] public float depth = 1f;

    [Tooltip("How big their waves are compared with the wave size set in the Terrain Generator (1 = as set there, 0 = still water). Only for looks with waves, e.g. Water_NaturalLake.")]
    [Range(0f, 2f)] public float waves = 1f;

    /// <summary>Do they look like those of the rest of the world?</summary>
    public bool LooksUsual => look == null && Mathf.Approximately(waves, 1f);

    /// <summary>Everything as in the rest of the world.</summary>
    public bool IsUsual => LooksUsual && Mathf.Approximately(size, 1f) && Mathf.Approximately(depth, 1f);

    public BiomeWater Copy() => (BiomeWater)MemberwiseClone();
}
