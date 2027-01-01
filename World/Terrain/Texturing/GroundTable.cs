using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Tells the terrain's shader what the ground of every biome is made of: which textures of the texture array, and where each of them shows
/// (see <see cref="GroundLayer"/>). One column per biome, in the order of the generator's list:
/// <code>
/// row 0       the first texture | number of layers | its scale | -
/// row 1 + 2i  a layer's texture | where (GroundPlace) | patches: the noise above which they lie, else how much shows | size
/// row 2 + 2i  softness | from | to | scale
/// </code>
/// SimpleMovementsTerrain.hlsl reads it: change both together.
/// </summary>
public static class GroundTable
{
    public const int Rows = 1 + 2 * GroundLayer.Most;

    // Value of Noise below which a share of i/16 of the world lies (measured over four million places).
    private static readonly float[] Quantiles =
    {
        0.0112f, 0.2543f, 0.3099f, 0.3507f, 0.3851f, 0.4159f, 0.4448f, 0.4726f, 0.4998f, 0.5270f, 0.5547f, 0.5837f, 0.6146f, 0.6489f, 0.6898f, 0.7450f, 0.9842f,
    };

    /// <summary>The noise above which this share of the ground lies.</summary>
    public static float ThresholdFor(float share)
    {
        float at = (1f - Mathf.Clamp01(share)) * (Quantiles.Length - 1);
        int i = Mathf.Min((int)at, Quantiles.Length - 2);
        // (Nothing at all, and all of it: also beyond the soft edges of the patches.)
        return share <= 0f ? 2f : share >= 1f ? -1f : Mathf.Lerp(Quantiles[i], Quantiles[i + 1], at - i);
    }

    /// <summary>The layers of a biome that are drawn: its <see cref="Biome.textureVariations"/> as patches with equal shares, then its own layers.</summary>
    public static List<GroundLayer> LayersOf(Biome biome)
    {
        var layers = new List<GroundLayer>();
        if (biome == null)
            return layers;
        if (biome.textureVariations != null)
        {
            // Each lies on top of the ones before it: the second texture takes half of the ground, the third a third of that...
            // and in the end all of them have the same share.
            int textures = 1;
            foreach (Texture2D texture in biome.textureVariations)
                if (texture != null && texture != biome.texture)
                    layers.Add(GroundLayer.Patches(texture, 1f / ++textures, 16f, 0.6f));
        }
        if (biome.groundLayers != null)
            foreach (GroundLayer layer in biome.groundLayers)
                if (layer != null && layer.Shows)
                    layers.Add(layer);
        if (layers.Count > GroundLayer.Most)
            layers.RemoveRange(GroundLayer.Most, layers.Count - GroundLayer.Most);
        return layers;
    }

    /// <summary>
    /// The textures of the array, every one once, and the table that goes with them. <paramref name="mixed"/>: with the layers; without them every
    /// biome has only its first texture.
    /// </summary>
    public static List<Texture2D> Collect(IReadOnlyList<BiomeInstance> biomes, bool mixed, out Color[] table)
    {
        var textures = new List<Texture2D>();
        int width = Mathf.Max(1, biomes.Count);
        table = new Color[width * Rows];
        int Slice(Texture2D texture)
        {
            int at = textures.FindIndex(t => ReferenceEquals(t, texture));
            if (at >= 0)
                return at;
            textures.Add(texture);
            return textures.Count - 1;
        }
        // The first textures first, as the array always had them.
        for (int b = 0; b < biomes.Count; b++)
        {
            Biome biome = biomes[b]?.BiomePrefab;
            table[b] = new Color(Slice(biome != null ? biome.texture : null), 0f, 1f, 0f);
        }
        for (int b = 0; b < biomes.Count && mixed; b++)
        {
            List<GroundLayer> layers = LayersOf(biomes[b]?.BiomePrefab);
            table[b].g = layers.Count;
            for (int i = 0; i < layers.Count; i++)
            {
                GroundLayer layer = layers[i];
                bool patches = layer.place == GroundPlace.Patches;
                table[(1 + 2 * i) * width + b] = new Color(Slice(layer.texture), (int)layer.place, patches ? ThresholdFor(layer.amount) : Mathf.Clamp01(layer.amount), Mathf.Max(0.5f, layer.size));
                table[(2 + 2 * i) * width + b] = new Color(Mathf.Clamp01(layer.softness), layer.from, layer.to, Mathf.Clamp(layer.scale, 0.05f, 20f));
            }
        }
        return textures;
    }

    // ------------------------------------------------------------------ the shader's sums, for previews and tests

    /// <summary>The noise that mixes the ground, 0 to 1: GroundNoise of SimpleMovementsTerrain.hlsl.</summary>
    public static float Noise(float x, float y) => 0.65f * Value(x, y) + 0.35f * Value(x * 2.7f + 31.7f, y * 2.7f + 31.7f);

    /// <summary>The same with one size of blobs: the shader's GroundValue.</summary>
    public static float Value(float x, float y)
    {
        float i = Mathf.Floor(x), j = Mathf.Floor(y), u = x - i, v = y - j;
        u = u * u * (3f - 2f * u);
        v = v * v * (3f - 2f * v);
        return Mathf.Lerp(Mathf.Lerp(Hash(i, j), Hash(i + 1f, j), u), Mathf.Lerp(Hash(i, j + 1f), Hash(i + 1f, j + 1f), u), v);
    }

    private static float Hash(float x, float y)
    {
        float a = Fraction(x * 0.1031f), b = Fraction(y * 0.1031f), c = a;
        float d = a * (b + 33.33f) + b * (c + 33.33f) + c * (a + 33.33f);
        return Fraction((a + d + b + d) * (c + d));
    }

    private static float Fraction(float x) => x - Mathf.Floor(x);

    /// <summary>
    /// How much of a layer shows at a place, 0 to 1: the shader's GroundShare. <paramref name="biome"/> and <paramref name="number"/>: which biome of
    /// the list, and which of its <see cref="LayersOf"/>; they give every layer patches of its own.
    /// </summary>
    /// <param name="at">The place in the world.</param>
    /// <param name="slope">How steep it is there, degrees.</param>
    /// <param name="wet">How wet it is there, 0 to 1.</param>
    public static float ShareOf(GroundLayer layer, Vector3 at, float slope, float wet, int biome, int number)
    {
        // (The height counts, too, or there would be nothing but stripes on a cliff.)
        float size = Mathf.Max(0.5f, layer.size), salt = biome * 7.31f + number * 17.17f, noise = Noise((at.x + 0.73f * at.y) / size + salt, (at.z - 0.61f * at.y) / size + salt);
        if (layer.place == GroundPlace.Patches)
        {
            float edge = 0.012f + 0.16f * Mathf.Clamp01(layer.softness), threshold = ThresholdFor(layer.amount);
            return Step(threshold - edge, threshold + edge, noise);
        }
        float ragged = noise - 0.5f, amount = Mathf.Clamp01(layer.amount), high = at.y + (2f + 14f * Mathf.Clamp01(layer.softness)) * ragged;
        switch (layer.place)
        {
            case GroundPlace.Slopes: return amount * Step(layer.from, Mathf.Max(layer.to, layer.from + 0.1f), slope + 16f * ragged);
            case GroundPlace.High: return amount * Step(layer.from, Mathf.Max(layer.to, layer.from + 0.01f), high);
            case GroundPlace.Low: return amount * (1f - Step(layer.from, Mathf.Max(layer.to, layer.from + 0.01f), high));
            default: return amount * Step(layer.from, Mathf.Max(layer.to, layer.from + 0.01f), wet + 0.5f * ragged);
        }
    }

    /// <summary>What a share becomes where a layer meets what is below it: what is lighter there comes through first (as in the shader's BiomeGround).</summary>
    public static float Meet(float share, Color below, Color over)
    {
        float lighter = (over.r - below.r) * 0.3f + (over.g - below.g) * 0.59f + (over.b - below.b) * 0.11f;
        return Mathf.Clamp01(share + 5f * share * (1f - share) * lighter);
    }

    private static float Step(float from, float to, float x)
    {
        x = Mathf.Clamp01((x - from) / (to - from));
        return x * x * (3f - 2f * x);
    }

    /// <summary>The table as a texture for the shader.</summary>
    public static Texture2D ToTexture(Color[] table)
    {
        var texture = new Texture2D(table.Length / Rows, Rows, TextureFormat.RGBAFloat, false, true)
        {
            name = "Ground Layers", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave,
        };
        texture.SetPixels(table);
        texture.Apply(false, true);
        return texture;
    }
}
