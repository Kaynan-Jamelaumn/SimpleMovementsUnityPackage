#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// A picture of a biome's ground from above, with all its layers where they show: a plain with a pond on the left, a hill on the right. It is mixed by
/// the same sums as the terrain's shader (<see cref="GroundTable"/>), so what is seen here is what the ground gets.
/// </summary>
public static class GroundPreview
{
    private const int Wide = 264, High = 132, Detail = 64;
    private const float Units = 66f; // how much of the world is seen from left to right

    private sealed class Entry
    {
        public Texture2D Picture;
        public int Settings;
    }

    private static readonly Dictionary<Biome, Entry> Pictures = new Dictionary<Biome, Entry>();
    private static readonly Dictionary<Texture2D, Color[]> Small = new Dictionary<Texture2D, Color[]>();

    /// <summary>The picture of a biome's ground. Drawn again when its layers have changed; null while it has no texture.</summary>
    /// <param name="unitsPerPicture">How large one picture of a ground is in the world.</param>
    public static Texture2D Of(Biome biome, float unitsPerPicture)
    {
        if (biome == null || biome.texture == null)
            return null;
        List<GroundLayer> layers = GroundTable.LayersOf(biome);
        int settings = SettingsOf(biome.texture, layers, unitsPerPicture);
        if (Pictures.TryGetValue(biome, out Entry entry) && entry.Picture != null && entry.Settings == settings)
            return entry.Picture;
        if (entry == null)
            Pictures[biome] = entry = new Entry();
        if (entry.Picture == null)
            entry.Picture = new Texture2D(Wide, High, TextureFormat.RGB24, false) { name = "Ground Preview", hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
        entry.Picture.SetPixels(Draw(biome.texture, layers, unitsPerPicture));
        entry.Picture.Apply(false);
        entry.Settings = settings;
        return entry.Picture;
    }

    private static int SettingsOf(Texture2D first, List<GroundLayer> layers, float units)
    {
        int hash = first.GetHashCode() * 397 ^ units.GetHashCode();
        foreach (GroundLayer l in layers)
        {
            hash = (hash * 31 + l.texture.GetHashCode()) * 31 + (int)l.place;
            foreach (float number in new[] { l.amount, l.size, l.softness, l.from, l.to, l.scale })
                hash = hash * 31 + number.GetHashCode();
        }
        return hash;
    }

    /// <summary>The land of the picture: a hill with a flat top on the right, a pond at the lower left.</summary>
    private static void Land(float x, float z, out float hill, out float slope, out float wet)
    {
        // How high: 0 on the plain, 1 on the hill. Its sides get as steep as a cliff in the middle.
        float fromHill = new Vector2((x - 48f) / 1.15f, z - 17f).magnitude + 2.2f * (GroundTable.Value(x / 9f + 3f, z / 9f) - 0.5f);
        float side = Mathf.Clamp01((15.5f - fromHill) / 11f);
        hill = side * side * (3f - 2f * side);
        slope = 4f + 56f * Mathf.Clamp01(4f * side * (1f - side));
        float fromPond = new Vector2(x - 12f, (z - 9f) * 1.25f).magnitude + 1.6f * (GroundTable.Value(x / 5f, z / 5f + 7f) - 0.5f);
        wet = fromPond < 5f ? 2f : Mathf.Clamp01(1f - (fromPond - 5f) / 6f); // (2 = in the pond)
    }

    private static Color[] Draw(Texture2D first, List<GroundLayer> layers, float unitsPerPicture)
    {
        var all = new Color[Wide * High];
        // The hill reaches from below what is Low to above what is High.
        float bottom = 0f, top = 20f;
        foreach (GroundLayer l in layers)
        {
            if (l.place == GroundPlace.High)
                top = Mathf.Max(top, l.to + 8f);
            if (l.place == GroundPlace.Low)
                bottom = Mathf.Min(bottom, l.from - 6f);
        }
        Color[] ground = Read(first);
        var pictures = new Color[layers.Count][];
        for (int i = 0; i < layers.Count; i++)
            pictures[i] = Read(layers[i].texture);
        float unit = Units / Wide;
        for (int py = 0; py < High; py++)
            for (int px = 0; px < Wide; px++)
            {
                float x = (px + 0.5f) * unit, z = (py + 0.5f) * unit;
                Land(x, z, out float hill, out float slope, out float wet);
                Land(x + 0.4f, z - 0.4f, out float next, out _, out _);
                if (wet > 1f)
                {
                    all[py * Wide + px] = new Color(0.23f, 0.47f, 0.60f);
                    continue;
                }
                Color color = At(ground, x / unitsPerPicture, z / unitsPerPicture);
                var place = new Vector3(x, Mathf.Lerp(bottom, top, hill), z);
                for (int i = 0; i < layers.Count; i++)
                {
                    float share = GroundTable.ShareOf(layers[i], place, slope, wet, 0, i);
                    if (share <= 0.004f)
                        continue;
                    float size = unitsPerPicture * Mathf.Max(0.05f, layers[i].scale);
                    Color over = At(pictures[i], x / size, z / size);
                    color = Color.Lerp(color, over, GroundTable.Meet(share, color, over));
                }
                float light = Mathf.Clamp(1f + (hill - next) * 7f, 0.62f, 1.22f);
                all[py * Wide + px] = new Color(color.r * light, color.g * light, color.b * light);
            }
        return all;
    }

    private static Color At(Color[] picture, float u, float v)
    {
        int x = (int)((u - Mathf.Floor(u)) * Detail) & (Detail - 1), y = (int)((v - Mathf.Floor(v)) * Detail) & (Detail - 1);
        return picture[y * Detail + x];
    }

    /// <summary>A small copy of a texture that can be read, whatever its import settings are.</summary>
    private static Color[] Read(Texture2D texture)
    {
        if (Small.TryGetValue(texture, out Color[] known))
            return known;
        RenderTexture target = RenderTexture.GetTemporary(Detail, Detail, 0, RenderTextureFormat.ARGB32), before = RenderTexture.active;
        var copy = new Texture2D(Detail, Detail, TextureFormat.RGBA32, false);
        Graphics.Blit(texture, target);
        RenderTexture.active = target;
        copy.ReadPixels(new Rect(0, 0, Detail, Detail), 0, 0);
        copy.Apply();
        RenderTexture.active = before;
        RenderTexture.ReleaseTemporary(target);
        Color[] pixels = copy.GetPixels();
        Object.DestroyImmediate(copy);
        Small[texture] = pixels;
        return pixels;
    }
}
#endif
