#if UNITY_EDITOR
using System.Collections.Generic;
using System.Diagnostics;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Finds the nearest place of a biome in a generator's world, without generating any of it: where is the next swamp, where the next beach? It asks the
/// same layout that the terrain is made from.
/// </summary>
public static class BiomeFinder
{
    /// <summary>
    /// Searches in growing rings around a place (world x, z). False: there is none within <paramref name="farthest"/>, or none was found
    /// within <paramref name="seconds"/>.
    /// </summary>
    public static bool Nearest(TerrainGenerator generator, Biome biome, Vector2 from, out Vector2 place, float farthest = 15000f, double seconds = 1.5)
    {
        place = from;
        if (generator == null || biome == null)
            return false;
        var sampler = new TerrainHeightSampler(generator, generator.EnableWater ? WaterSettings.From(generator) : null);
        var blend = new List<VoronoiBiomeGenerator.BiomeWeight>(8);
        var watch = Stopwatch.StartNew();
        // A beach is a narrow strip: smaller steps, or they go over it.
        bool strip = biome.placement == BiomePlacement.Beach;
        float step = strip ? 18f : biome.placement == BiomePlacement.Volcanic ? 60f : 45f;
        for (float r = 0f; r <= farthest; r += step)
        {
            int count = Mathf.Max(1, Mathf.CeilToInt(2f * Mathf.PI * r / step));
            for (int i = 0; i < count; i++)
            {
                float a = 2f * Mathf.PI * i / count;
                var at = new Vector2(from.x + r * Mathf.Cos(a), from.y + r * Mathf.Sin(a));
                // Far along the rings only every other place needs the whole answer: the sea's side of a coast is quick to tell.
                if (strip && sampler.LandSideAt(at.x, at.y) < 0f)
                    continue;
                if (ShareOf(sampler, biome, at, blend) < 0.5f)
                    continue;
                place = Inside(sampler, biome, at, strip ? 10f : 40f, blend);
                return true;
            }
            if (watch.Elapsed.TotalSeconds > seconds)
                return false;
        }
        return false;
    }

    /// <summary>Shows the nearest place of a biome in the Scene view. Says so when there is none.</summary>
    public static void Show(TerrainGenerator generator, Biome biome)
    {
        SceneView view = SceneView.lastActiveSceneView;
        Vector2 from = view != null ? new Vector2(view.pivot.x, view.pivot.z) : Vector2.zero;
        if (Nearest(generator, biome, from, out Vector2 place))
            WorldInScene.Show(generator, place);
        else
            EditorUtility.DisplayDialog("No " + biome.name + " Near Here", WhyNot(generator, biome), "OK");
    }

    /// <summary>What may keep a biome out of a world.</summary>
    public static string WhyNot(TerrainGenerator generator, Biome biome)
    {
        switch (biome.placement)
        {
            case BiomePlacement.Beach:
            case BiomePlacement.Ocean:
                if (!generator.EnableOceans)
                    return $"{biome.name} needs a sea: turn on Water and Oceans in the Water section of the Terrain Generator.";
                break;
            case BiomePlacement.Volcanic:
                return $"{biome.name} is only on volcanoes. Turn them on in the Volcanoes section of the Terrain Generator, or make them more frequent there.";
        }
        return $"No {biome.name} was found in the wider surroundings of the place the Scene view looks at. The climate decides where a biome is: another one may suit the climate here better. " +
               "Give it a higher Weight or a wider climate, or look from another place.";
    }

    private static float ShareOf(TerrainHeightSampler sampler, Biome biome, Vector2 at, List<VoronoiBiomeGenerator.BiomeWeight> blend)
    {
        blend.Clear();
        sampler.GetTextureBlend(at.x, at.y, blend);
        float share = 0f;
        foreach (VoronoiBiomeGenerator.BiomeWeight b in blend)
            if (b.Biome == biome)
                share += b.Weight;
        return share;
    }

    /// <summary>A few steps from its edge into it.</summary>
    private static Vector2 Inside(TerrainHeightSampler sampler, Biome biome, Vector2 at, float step, List<VoronoiBiomeGenerator.BiomeWeight> blend)
    {
        for (int k = 0; k < 6; k++)
        {
            Vector2 best = at;
            float most = Around(at);
            for (int i = 0; i < 8; i++)
            {
                Vector2 next = at + new Vector2(Mathf.Cos(i * Mathf.PI / 4f), Mathf.Sin(i * Mathf.PI / 4f)) * step;
                float share = Around(next);
                if (share > most + 0.01f)
                {
                    most = share;
                    best = next;
                }
            }
            if (best == at)
                break;
            at = best;
        }
        return at;

        float Around(Vector2 p) => ShareOf(sampler, biome, p, blend) + ShareOf(sampler, biome, p + new Vector2(step, 0f), blend) + ShareOf(sampler, biome, p - new Vector2(step, 0f), blend) +
                                   ShareOf(sampler, biome, p + new Vector2(0f, step), blend) + ShareOf(sampler, biome, p - new Vector2(0f, step), blend);
    }
}
#endif
