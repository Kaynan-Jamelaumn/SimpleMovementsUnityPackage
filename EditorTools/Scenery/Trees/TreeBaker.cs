#if UNITY_EDITOR
using System;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Makes the one texture the tree material has (colours, with the holes in its alpha) for shaders that put theirs together
/// from several: a colour and a separate alpha map, layers, tints. It is saved next to the material.
/// </summary>
internal static class TreeBaker
{
    private const int MostSize = 2048;
    private static readonly string[] AlphaNames =
    {
        "_Alpha", "_AlphaMap", "_Alpha_Map", "_AlphaTex", "_AlphaTexture", "_Alpha_Texture", "_AlphaMask", "_Alpha_Mask", "_Opacity", "_OpacityMap", "_Opacity_Map", "_OpacityTexture",
        "_Opacity_Texture", "_OpacityMask", "_Opacity_Mask", "_CutoutMap", "_Cutout_Map", "_CutoutTexture"
    };

    /// <summary>How large a picture of a material has to be to lose nothing: as its largest colour texture.</summary>
    public static int SizeFor(Material from)
    {
        int size = 64;
        foreach (string name in from.GetTexturePropertyNames())
            if (from.GetTexture(name) is Texture2D texture && texture != null && (!TreeMaterials.IsNoColour(name) || Array.IndexOf(AlphaNames, name) >= 0)) size = Mathf.Max(size, Mathf.Max(texture.width, texture.height));
        return Mathf.Min(MostSize, Mathf.NextPowerOfTwo(size));
    }

    /// <summary>
    /// Where the holes are in a texture of their own: puts them into the tree material's. Does nothing for a material that
    /// has no such texture.
    /// </summary>
    public static void Combine(Material from, Material to)
    {
        if (from == null || !TreeMaterials.HasHoles(to) || TreeMaterials.IsPlain(from)) return;
        Texture holes = null, colours = to.GetTexture("_BaseMap");
        foreach (string name in AlphaNames)
            if (holes == null && from.HasTexture(name)) holes = from.GetTexture(name);
        if (holes == null || holes == colours || !(holes is Texture2D)) return;
        int size = Mathf.Min(MostSize, Mathf.NextPowerOfTwo(Mathf.Max(holes.width, holes.height)));
        if (colours != null) size = Mathf.Max(size, Mathf.Min(MostSize, Mathf.NextPowerOfTwo(Mathf.Max(colours.width, colours.height))));
        Color32[] mask = TreePixels.All(holes, false, size, size), pixels = colours != null ? TreePixels.All(colours, true, size, size) : null;
        if (mask == null || colours != null && pixels == null) return;
        pixels ??= Array.ConvertAll(mask, _ => new Color32(255, 255, 255, 255));
        // In the alpha channel, or, where that says nothing, as black and white.
        bool alpha = Array.Exists(mask, m => m.a < 200);
        for (int i = 0; i < pixels.Length; i++) pixels[i].a = alpha ? mask[i].a : mask[i].r;
        Texture2D made = Picture(pixels, size);
        try
        {
            to.SetTexture("_BaseMap", Save(made, to));
        }
        catch (Exception problem) when (problem is IOException || problem is UnauthorizedAccessException)
        {
            // The file is locked or write-protected: the tree is converted all the same, and the message says why it looks wrong.
            Debug.LogException(problem, to);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(made);
        }
    }

    /// <summary>A texture of these colours (sRGB); holes (alpha) get the colour of what is beside them, or they would shine through at the edges.</summary>
    public static Texture2D Picture(Color32[] pixels, int size)
    {
        Bleed(pixels, size);
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, true, false) { name = "Tree Colours", wrapMode = TextureWrapMode.Repeat, hideFlags = HideFlags.HideAndDontSave };
        texture.SetPixels32(pixels);
        texture.Apply(true);
        return texture;
    }

    private static void Bleed(Color32[] pixels, int size)
    {
        double r = 0, g = 0, b = 0;
        int count = 0;
        var known = new bool[pixels.Length];
        for (int i = 0; i < pixels.Length; i++)
        {
            if (pixels[i].a < 128) continue;
            known[i] = true;
            r += pixels[i].r;
            g += pixels[i].g;
            b += pixels[i].b;
            count++;
        }
        if (count == 0 || count == pixels.Length) return;
        var average = new Color32((byte)(r / count), (byte)(g / count), (byte)(b / count), 0);
        for (int i = 0; i < pixels.Length; i++)
            if (!known[i]) pixels[i] = new Color32(average.r, average.g, average.b, pixels[i].a);
        var next = new bool[pixels.Length];
        for (int round = 0; round < 6; round++)
        {
            known.CopyTo(next, 0);
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    int i = y * size + x;
                    if (known[i]) continue;
                    int left = y * size + (x + size - 1) % size, right = y * size + (x + 1) % size, below = (y + size - 1) % size * size + x, above = (y + 1) % size * size + x;
                    int from = known[left] ? left : known[right] ? right : known[below] ? below : known[above] ? above : -1;
                    if (from < 0) continue;
                    pixels[i] = new Color32(pixels[from].r, pixels[from].g, pixels[from].b, pixels[i].a);
                    next[i] = true;
                }
            (known, next) = (next, known);
        }
    }

    /// <summary>Writes a texture into a file next to a material (over the one from before), and returns that asset.</summary>
    public static Texture2D Save(Texture2D texture, Material beside)
    {
        string path = AssetDatabase.GetAssetPath(beside);
        if (string.IsNullOrEmpty(path)) throw new InvalidOperationException("the new material is not saved");
        path = path.Substring(0, path.Length - Path.GetExtension(path).Length) + " Colours.png";
        File.WriteAllBytes(path, texture.EncodeToPNG());
        AssetDatabase.ImportAsset(path);
        if (AssetImporter.GetAtPath(path) is TextureImporter importer)
        {
            importer.sRGBTexture = true;
            importer.alphaIsTransparency = false; // the colours in the holes are right already
            importer.mipmapEnabled = true;
            // Else leaves would get thinner the farther away they are.
            importer.mipMapsPreserveCoverage = true;
            importer.alphaTestReferenceValue = 0.5f;
            importer.wrapMode = TextureWrapMode.Repeat;
            importer.maxTextureSize = MostSize;
            importer.SaveAndReimport();
        }
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }
}
#endif
