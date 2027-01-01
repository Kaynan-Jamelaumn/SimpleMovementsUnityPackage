using System;
using UnityEngine;

/// <summary>
/// How far a beach reaches: only for a <see cref="Biome"/> whose placement is <see cref="BiomePlacement.Beach"/>. It lies along the sea,
/// wherever the coast is no cliff, from the shallow water up to where the land behind it begins (see <see cref="Beaches"/>). All
/// distances are in world units and approximate, as those of the coast are (Terrain Generator > Water).
/// </summary>
[Serializable]
public sealed class BiomeBeach
{
    [Tooltip("How far the beach reaches inland from the water's edge, on average. The ground rises from the sea over the Beach Width of the Terrain Generator (Water > Oceans); a beach that is wider goes on nearly level behind that. The land starts to climb only where the beach ends. (Where the land rises fast from the sea, everything along the coast is narrower, the beach too.)")]
    [Range(5f, 200f)] public float width = 40f;

    [Tooltip("How much that changes along the coast: 0 = as wide everywhere, 0.5 = from half to one and a half times the width, 1 = from next to nothing to double.")]
    [Range(0f, 1f)] public float widthVariation = 0.5f;

    [Tooltip("How far out its ground goes on under the water, before the seabed of the Ocean biomes takes over. 0 = it ends at the water's edge.")]
    [Range(0f, 80f)] public float underWater = 30f;

    [Tooltip("How rocky a shore may be for it. Coasts change between sand, rocks and cliffs along their length (Terrain Generator > Water > Coasts, Cliff Frequency): 0 = only where there is no rock at all, 0.35 = beaches between rocky stretches, 1 = everywhere, below cliffs too.")]
    [Range(0f, 1f)] public float rockyShores = 0.35f;

    [Tooltip("How gradually it goes over into the land behind it and the seabed before it.")]
    [Range(2f, 60f)] public float edge = 14f;

    [Tooltip("Also round the islands in the open sea, with a land biome on their higher ground. Without it islands keep the ground of the seabed they rise from.")]
    public bool islands = true;

    public BiomeBeach Copy() => (BiomeBeach)MemberwiseClone();
}
