#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;

/// <summary>
/// How much of a world each of its biomes gets, and how to give every one its part. The climate decides where a biome is, and most of a world has a
/// medium climate: between ten biomes a desert, which wants the hottest and driest of all, is hardly ever chosen. A higher
/// <see cref="Biome.weight"/> makes up for that; how much higher depends on all the others, so it is measured.
/// </summary>
public static class BiomeBalance
{
    private const float LeastWeight = 0.02f, MostWeight = 1000f;

    /// <summary>
    /// The part of the land that each Land biome gets, and of the sea each Ocean biome (0-1), in the surroundings of a place. Biomes of coasts and volcanoes are
    /// not in it: where these are is not a matter of weight.
    /// </summary>
    /// <param name="side">Places that are looked at along each side of the area.</param>
    /// <param name="reach">How far it reaches to each side (world units).</param>
    public static Dictionary<Biome, float> Shares(TerrainGenerator generator, Vector2 around = default, int side = 64, float reach = 9000f)
    {
        VoronoiBiomeGenerator.ClearCache(); // (it remembers what was chosen with the weights of before)
        var sampler = new TerrainHeightSampler(generator, generator.EnableWater ? WaterSettings.From(generator) : null);
        var found = new Dictionary<Biome, int>();
        Parallel.For(0, side, j =>
        {
            var blend = new List<VoronoiBiomeGenerator.BiomeWeight>(8);
            var own = new Dictionary<Biome, int>();
            for (int i = 0; i < side; i++)
            {
                blend.Clear();
                sampler.GetTextureBlend(around.x + (2f * (i + 0.5f) / side - 1f) * reach, around.y + (2f * (j + 0.5f) / side - 1f) * reach, blend);
                if (blend.Count > 0)
                    own[blend[0].Biome] = own.TryGetValue(blend[0].Biome, out int n) ? n + 1 : 1;
            }
            lock (found)
                foreach (KeyValuePair<Biome, int> b in own)
                    found[b.Key] = found.TryGetValue(b.Key, out int n) ? n + b.Value : b.Value;
        });
        var shares = new Dictionary<Biome, float>();
        foreach (IGrouping<BiomePlacement, Biome> group in Weighed(generator).GroupBy(b => b.placement))
        {
            float all = Mathf.Max(1f, group.Sum(b => found.TryGetValue(b, out int n) ? n : 0));
            foreach (Biome biome in group)
                shares[biome] = (found.TryGetValue(biome, out int n) ? n : 0) / all;
        }
        return shares;
    }

    private static List<Biome> Weighed(TerrainGenerator generator) =>
        (generator.BiomeDefinitions ?? new BiomeInstance[0]).Where(d => d?.BiomePrefab != null).Select(d => d.BiomePrefab)
            .Where(b => b.placement == BiomePlacement.Land || b.placement == BiomePlacement.Ocean).Distinct().ToList();

    /// <summary>
    /// Changes the weights of some biomes of a world until each of them gets its part of it. <paramref name="parts"/>: how large that is, next to the others: 1 = as much
    /// as each of the others, 0.5 = half of that. Biomes that are not in it keep their weight, and count as 1. Undo brings the old weights back.
    /// </summary>
    /// <param name="step">Is told how far it is (0-1), and stops it by returning false: the weights stay as they are then.</param>
    /// <returns>The shares they have in the end (see <see cref="Shares"/>).</returns>
    public static Dictionary<Biome, float> Balance(TerrainGenerator generator, IReadOnlyDictionary<Biome, float> parts, Func<float, bool> step = null, int rounds = 8)
    {
        List<Biome> all = Weighed(generator);
        float PartOf(Biome b) => parts.TryGetValue(b, out float p) ? Mathf.Max(0.01f, p) : 1f;
        var changing = all.Where(parts.ContainsKey).ToList();
        foreach (Biome biome in changing)
            Undo.RecordObject(biome, "Balance Biomes");
        Dictionary<Biome, float> shares = Shares(generator);
        for (int round = 0; round < rounds && changing.Count > 0; round++)
        {
            if (step != null && !step(round / (float)rounds))
                break;
            var more = new Dictionary<Biome, float>();
            foreach (Biome biome in changing)
            {
                float wanted = PartOf(biome) / all.Where(b => b.placement == biome.placement).Sum(PartOf);
                more[biome] = Mathf.Clamp(wanted / Mathf.Max(0.0008f, shares[biome]), 0.1f, 10f);
            }
            if (more.Values.All(m => m > 0.75f && m < 1.35f))
                break;
            // (Not all the way: what one biome gets it takes from the others, and all of them move at once.)
            foreach (Biome biome in changing)
                biome.weight = Mathf.Clamp(biome.weight * Mathf.Pow(more[biome], 0.75f), LeastWeight, MostWeight);
            shares = Shares(generator);
        }
        foreach (Biome biome in changing)
        {
            biome.weight = (float)Math.Round(biome.weight, biome.weight < 1f ? 3 : 2);
            EditorUtility.SetDirty(biome);
        }
        VoronoiBiomeGenerator.ClearCache();
        return shares;
    }
}
#endif
