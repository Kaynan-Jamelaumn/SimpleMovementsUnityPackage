using System;
using UnityEngine;

/// <summary>Where another texture of a biome shows on its ground (see <see cref="GroundLayer"/>).</summary>
public enum GroundPlace
{
    /// <summary>In patches here and there: bare soil in the grass, moss in a forest.</summary>
    Patches,
    /// <summary>On steep ground: rock on cliffs and mountain sides.</summary>
    Slopes,
    /// <summary>Above a height: snow on the peaks.</summary>
    High,
    /// <summary>Below a height: mud in the hollows, dark sand in the deep sea.</summary>
    Low,
    /// <summary>Near lakes, rivers and the sea, where the ground is wet.</summary>
    Wet,
}

/// <summary>
/// One more texture of a biome's ground (see <see cref="Biome.groundLayers"/>). The first texture lies everywhere; each layer covers a part of
/// what is below it - in patches, on slopes, high up or by the water. The terrain's shader mixes them where they meet: with ragged edges, and never
/// twice the same, because it goes by the place in the world and not by the picture.
/// </summary>
[Serializable]
public sealed class GroundLayer
{
    /// <summary>The shader draws this many of a biome.</summary>
    public const int Most = 5;

    [Tooltip("The texture that shows there. Give it the size and import settings of the other ground textures: then they are copied to the graphics card as they are.")]
    public Texture2D texture;

    [Tooltip("Where it shows.\n\nPatches: here and there, in patches of the Size below.\nSlopes: on ground steeper than From, all of it from To on (degrees).\nHigh: above From, all of it above To (world Y).\nLow: below To, all of it below From (world Y).\nWet: near water. From and To are how wet the ground is: 1 at the water's edge, 0 where it is dry.")]
    public GroundPlace place = GroundPlace.Patches;

    [Tooltip("Patches: the share of the ground that they cover. The other places: how much of it shows at most.")]
    [Range(0f, 1f)] public float amount = 0.35f;

    [Tooltip("Patches: about how far across they are (world units). The other places: the size of the tongues their edge has.")]
    [Range(1f, 120f)] public float size = 14f;

    [Tooltip("How gradually it goes over into what is around it: 0 = with an edge, 1 = slowly.")]
    [Range(0f, 1f)] public float softness = 0.35f;

    [Tooltip("Where it begins: degrees for Slopes, world Y for High and Low, wetness (0-1) for Wet. Not used by Patches.")]
    public float from = 28f;

    [Tooltip("Where all of it is there: degrees for Slopes, world Y for High and Low, wetness (0-1) for Wet. Not used by Patches.")]
    public float to = 40f;

    [Tooltip("How large the picture is, next to the biome's other textures (2 = twice as large).")]
    [Range(0.25f, 4f)] public float scale = 1f;

    /// <summary>It has a texture and shows anywhere.</summary>
    public bool Shows => texture != null && amount > 0.001f;

    /// <summary>Patches of a texture, as the shader shows them.</summary>
    public static GroundLayer Patches(Texture2D texture, float amount, float size, float softness = 0.35f, float scale = 1f) =>
        new GroundLayer { texture = texture, place = GroundPlace.Patches, amount = amount, size = size, softness = softness, scale = scale };

    /// <summary>A texture for one of the other places, between two degrees, heights or grades of wetness.</summary>
    public static GroundLayer At(GroundPlace place, Texture2D texture, float from, float to, float amount = 1f, float size = 6f, float scale = 1f) =>
        new GroundLayer { texture = texture, place = place, from = from, to = to, amount = amount, size = size, scale = scale };
}
