using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Paints a book's icon in its own colours. The pictures in ReadableBooks/Icons say how bright each part is: red = the cover, green = the metal and the
/// lines, blue = the paper.
/// </summary>
public static class BookIcon
{
    public static Sprite Make(string model, Color cover, Color trim, Color paper, string path)
    {
        string from = $"{BookTools.PackFolder}/Icons/{model}_Parts.png";
        if (!File.Exists(from)) return null;
        var picture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        try
        {
            if (!picture.LoadImage(File.ReadAllBytes(from))) return null;
            Color32[] p = picture.GetPixels32();
            for (int i = 0; i < p.Length; i++) p[i] = Paint(p[i], cover, trim, paper);
            picture.SetPixels32(p);
            picture.Apply();
            File.WriteAllBytes(path, picture.EncodeToPNG());
        }
        finally { Object.DestroyImmediate(picture); }
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
        if (AssetImporter.GetAtPath(path) is TextureImporter importer)
        {
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.SaveAndReimport();
        }
        return AssetDatabase.LoadAssetAtPath<Sprite>(path);
    }

    /// <summary>One dot of the picture: how bright each part is there, in the colours of the book.</summary>
    public static Color32 Paint(Color32 part, Color cover, Color trim, Color paper)
    {
        Color c = cover * (part.r / 200f) + trim * (part.g / 200f) + paper * (part.b / 200f);
        return new Color(Mathf.Clamp01(c.r), Mathf.Clamp01(c.g), Mathf.Clamp01(c.b), part.a / 255f);
    }
}
