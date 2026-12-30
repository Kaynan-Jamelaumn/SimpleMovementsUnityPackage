#if UNITY_EDITOR
using UnityEngine;

/// <summary>A small copy of a texture whose colours can be read, whatever its import settings say.</summary>
internal sealed class TreePixels
{
    private const int MostSize = 512;

    private readonly Color32[] pixels;
    private readonly int width, height;

    private TreePixels(Color32[] pixels, int width, int height)
    {
        this.pixels = pixels;
        this.width = width;
        this.height = height;
        double r = 0, g = 0, b = 0, a = 0;
        foreach (Color32 p in pixels)
        {
            r += p.r * p.a;
            g += p.g * p.a;
            b += p.b * p.a;
            a += p.a;
        }
        Average = a > 0 ? new Color((float)(r / a / 255.0), (float)(g / a / 255.0), (float)(b / a / 255.0), (float)(a / pixels.Length / 255.0)) : Color.white;
    }

    /// <summary>Its colour as a whole, without its holes; a: how much of it is there.</summary>
    public Color Average { get; }

    /// <summary>Null when it cannot be read. <paramref name="colours"/>: false for a texture of numbers (smoothness).</summary>
    public static TreePixels Read(Texture texture, bool colours = true)
    {
        if (texture == null) return null;
        int w = Mathf.Min(MostSize, texture.width), h = Mathf.Min(MostSize, texture.height);
        Color32[] all = All(texture, colours, w, h);
        return all != null ? new TreePixels(all, w, h) : null;
    }

    /// <summary>A texture's pixels at another size. Null when it cannot be read.</summary>
    public static Color32[] All(Texture texture, bool colours, int w, int h)
    {
        if (!(texture is Texture2D) || texture.width < 1 || texture.height < 1) return null;
        RenderTexture before = RenderTexture.active;
        RenderTexture target = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, colours ? RenderTextureReadWrite.sRGB : RenderTextureReadWrite.Linear);
        var copy = new Texture2D(w, h, TextureFormat.RGBA32, false, !colours);
        try
        {
            Graphics.Blit(texture, target);
            RenderTexture.active = target;
            copy.ReadPixels(new Rect(0f, 0f, w, h), 0, 0, false);
            return copy.GetPixels32();
        }
        finally
        {
            RenderTexture.active = before;
            RenderTexture.ReleaseTemporary(target);
            Object.DestroyImmediate(copy);
        }
    }

    /// <summary>The colour around a point of the texture. Where it is a hole: that of the texture as a whole.</summary>
    public Color At(float u, float v)
    {
        int x = Mathf.FloorToInt((u - Mathf.Floor(u)) * width), y = Mathf.FloorToInt((v - Mathf.Floor(v)) * height);
        float r = 0f, g = 0f, b = 0f, a = 0f;
        for (int i = -1; i <= 1; i++)
            for (int j = -1; j <= 1; j++)
            {
                Color32 p = pixels[(y + i + height) % height * width + (x + j + width) % width];
                float much = (i == 0 && j == 0 ? 4f : 1f) * p.a;
                r += p.r * much;
                g += p.g * much;
                b += p.b * much;
                a += much;
            }
        if (a < 12f * 40f) return new Color(Average.r, Average.g, Average.b, 1f);
        return new Color(r / a / 255f, g / a / 255f, b / a / 255f, 1f);
    }
}
#endif
