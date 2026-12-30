using System;
using UnityEngine;

/// <summary>What an object (or a kind of grass) does in the clearings of its biome (see <see cref="VegetationPattern"/>).</summary>
public enum ClearingResponse
{
    /// <summary>Stays out of clearings (the default) - trees, bushes: what makes a clearing a clearing.</summary>
    StaysOut,
    /// <summary>Clearings don't matter to it: as common there as anywhere (rocks, short grass).</summary>
    Ignores,
    /// <summary>Likes them: twice as common inside, half as common elsewhere (flowers, berry bushes, lone trees).</summary>
    Prefers,
    /// <summary>Grows nowhere else.</summary>
    OnlyThere,
}

/// <summary>How one object or kind of grass follows the clearings and thick patches of its biome.</summary>
[Serializable]
public class PatternRules
{
    [Tooltip("What this does in the biome's clearings (see Clearings & Patches on the biome).\n\nStays Out: none in clearings.\nIgnores: as common there as anywhere (rocks).\nPrefers: twice as common inside, half as common elsewhere (flowers, berry bushes).\nOnly There: grows nowhere else.")]
    public ClearingResponse clearings = ClearingResponse.StaysOut;
    [Tooltip("How it follows the biome's thick and thin patches: 1 = thick where the biome is thick, 0 = spreads evenly over them, -1 = the other way round (fills the thin parts).")]
    [Range(-1f, 1f)] public float patches = 1f;
}

/// <summary>
/// The open and the thick places of a biome, set per biome in the Terrain Generator (Biomes > Clearings &amp; Patches):
/// clearings most things stay out of, and between them growth that goes from thick to thin. Everything the biome lists
/// follows the same pattern, so a clearing is one for the trees, the bushes and the ferns alike and a thicket is thick
/// with all of them - each in its own way (<see cref="PatternRules"/>). Every object's own Density Noise and Clusters
/// work on top of it.
/// </summary>
[Serializable]
public class VegetationPattern
{
    [Tooltip("Share of the biome that is open: clearings, glades, bare spots. 0 = none, 0.15 = natural woodland, 0.5 = as much open as grown over.")]
    [Range(0f, 0.9f)] public float clearings = 0.15f;
    [Tooltip("About how far across a clearing is (world units). Above about 25% Clearings, neighbouring ones join into bigger open areas.")]
    public float clearingSize = 35f;
    [Tooltip("How gradually growth thins out toward a clearing: 0 = a sharp edge, 1 = a wide, loose edge.")]
    [Range(0f, 1f)] public float clearingEdge = 0.35f;
    [Tooltip("How much the growth varies between thick and thin outside the clearings: 0 = the same everywhere, 0.5 = from half to one and a half times the density, 1 = from none to double. The average stays the same.")]
    [Range(0f, 1f)] public float patchiness = 0.5f;
    [Tooltip("About how far it is from a thick patch to a thin one (world units).")]
    public float patchSize = 45f;
}

/// <summary>
/// A biome's <see cref="VegetationPattern"/>, compiled for the worker threads: a pure function of the world position
/// and the seed, so every chunk, every machine and every visit sees the same clearings.
/// </summary>
public sealed class BiomePattern
{
    /// <summary>How much more common something that <see cref="ClearingResponse.Prefers"/> clearings is inside one, and elsewhere.</summary>
    public const float PreferredInside = 2f, PreferredOutside = 0.5f;

    // Value of PlacementRandom.Noise with two octaves below which a share of i/32 of the world lies (measured once over
    // six million spots): turns "15% of the area" into a noise value, and a noise value into an evenly spread 0-1.
    private static readonly float[] Quantiles =
    {
        0.0130f, 0.2091f, 0.2524f, 0.2831f, 0.3079f, 0.3295f, 0.3489f, 0.3667f, 0.3835f, 0.3995f, 0.4148f,
        0.4296f, 0.4441f, 0.4583f, 0.4723f, 0.4861f, 0.4999f, 0.5137f, 0.5277f, 0.5417f, 0.5559f, 0.5703f,
        0.5851f, 0.6005f, 0.6165f, 0.6332f, 0.6511f, 0.6705f, 0.6920f, 0.7169f, 0.7477f, 0.7909f, 0.9891f,
    };

    /// <summary>Share of the biome that is open (0 = the pattern has no clearings).</summary>
    public readonly float Clearings;
    /// <summary>How much the density varies between thick and thin (0 = not at all).</summary>
    public readonly float Patchiness;

    private readonly int salt;
    private readonly float clearingCell, clearingAt, clearingEdge, patchCell;

    /// <param name="settings">Null = no clearings and the same density everywhere.</param>
    /// <param name="biomeName">Gives each biome its own pattern.</param>
    public BiomePattern(VegetationPattern settings, string biomeName)
    {
        salt = PlacementRandom.StableHash("pattern/" + (biomeName ?? ""));
        if (settings == null)
            return;
        Clearings = Mathf.Clamp(settings.clearings, 0f, 0.9f);
        Patchiness = Mathf.Clamp01(settings.patchiness);
        // How far across an open spot is, in cells of the noise, grows with the share that is open (measured).
        clearingCell = Mathf.Max(2f, settings.clearingSize) / Mathf.Min(2.6f, 0.55f + 7f * Clearings);
        clearingAt = ValueAt(Clearings);
        clearingEdge = Mathf.Lerp(0.01f, 0.15f, Mathf.Clamp01(settings.clearingEdge));
        patchCell = Mathf.Max(2f, settings.patchSize);
    }

    /// <summary>How open a spot is: 0 = grown over, 1 = inside a clearing.</summary>
    public float Clearing(float x, float z, int seed)
    {
        if (Clearings <= 0f)
            return 0f;
        float value = PlacementRandom.Noise(x / clearingCell, z / clearingCell, seed, salt, 2);
        return WaterGenerator.SmoothStep01((clearingAt + clearingEdge - value) / (2f * clearingEdge));
    }

    /// <summary>How thick the growth is, 0 (thinnest) to 1 (thickest). Evenly spread: half of the biome lies below 0.5.</summary>
    public float Thickness(float x, float z, int seed)
    {
        if (Patchiness <= 0f)
            return 0.5f;
        return ShareBelow(PlacementRandom.Noise(x / patchCell, z / patchCell, seed, salt ^ 0x2F6B1D3, 2));
    }

    /// <summary>Density multiplier at a spot for something that follows the pattern by <paramref name="rules"/>.</summary>
    public float Factor(PatternRules rules, float x, float z, int seed)
    {
        if (rules == null)
            return 1f;
        float factor = ClearingFactor(rules.clearings, x, z, seed);
        if (factor > 0f && Patchiness > 0f && rules.patches != 0f)
            factor *= 1f + Mathf.Clamp(rules.patches, -1f, 1f) * Patchiness * (2f * Thickness(x, z, seed) - 1f);
        return factor;
    }

    /// <summary>The clearings' part of <see cref="Factor"/>.</summary>
    public float ClearingFactor(ClearingResponse response, float x, float z, int seed)
    {
        if (response == ClearingResponse.Ignores)
            return 1f;
        if (Clearings <= 0f)
            return response == ClearingResponse.OnlyThere ? 0f : 1f;
        float open = Clearing(x, z, seed);
        switch (response)
        {
            case ClearingResponse.Prefers: return Mathf.Lerp(PreferredOutside, PreferredInside, open);
            case ClearingResponse.OnlyThere: return open;
            default: return 1f - open;
        }
    }

    /// <summary>The highest <see cref="Factor"/> any spot can have.</summary>
    public float HighestFactor(PatternRules rules)
    {
        if (rules == null)
            return 1f;
        float clearing = Clearings > 0f && rules.clearings == ClearingResponse.Prefers ? PreferredInside : 1f;
        return clearing * (1f + Mathf.Abs(Mathf.Clamp(rules.patches, -1f, 1f)) * Patchiness);
    }

    /// <summary>The average <see cref="Factor"/> over the biome - for estimates such as "about 40 per chunk".</summary>
    public float AverageFactor(PatternRules rules)
    {
        if (rules == null)
            return 1f;
        switch (rules.clearings)
        {
            case ClearingResponse.StaysOut: return 1f - Clearings;
            case ClearingResponse.Prefers: return Clearings > 0f ? Mathf.Lerp(PreferredOutside, PreferredInside, Clearings) : 1f;
            case ClearingResponse.OnlyThere: return Clearings;
            default: return 1f;
        }
    }

    private static float ValueAt(float share)
    {
        float at = Mathf.Clamp01(share) * (Quantiles.Length - 1);
        int i = Mathf.Min(Quantiles.Length - 2, (int)at);
        return Mathf.Lerp(Quantiles[i], Quantiles[i + 1], at - i);
    }

    private static float ShareBelow(float value)
    {
        int last = Quantiles.Length - 1;
        if (value <= Quantiles[0])
            return 0f;
        if (value >= Quantiles[last])
            return 1f;
        int low = 0, high = last;
        while (high - low > 1)
        {
            int middle = (low + high) / 2;
            if (Quantiles[middle] <= value)
                low = middle;
            else
                high = middle;
        }
        return (low + (value - Quantiles[low]) / (Quantiles[high] - Quantiles[low])) / last;
    }
}
