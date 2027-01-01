#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// The pictures of the ready-made biomes, from the folder Pictures beside this script: a file with the name of the biome, and for the other styles of the ground
/// (<see cref="GroundStyles"/>) one of the same name in a folder with the name of the style. A biome without one is shown by its ground.
/// </summary>
public static class BiomePictures
{
    private static readonly Dictionary<string, Texture2D> pictures = new Dictionary<string, Texture2D>();
    private static string folder;

    /// <summary>Looks for them again: some may have been added.</summary>
    public static void Forget()
    {
        pictures.Clear();
        folder = null;
    }

    /// <summary>The picture of a biome with its ground in the chosen style, or null.</summary>
    public static Texture2D Of(BiomeRecipe recipe) => Of(recipe, GroundStyles.Chosen);

    /// <summary>The picture of a biome with its ground in a style, or null.</summary>
    public static Texture2D Of(BiomeRecipe recipe, string style)
    {
        string key = GroundStyles.NameIn(recipe.Name, style);
        if (pictures.TryGetValue(key, out Texture2D known) && known != null)
            return known;
        Texture2D found = style == GroundStyles.Painted ? null : In($"{style}/{recipe.Name}");
        found = found != null ? found : In(recipe.Name);
        found = found != null ? found : BiomeMaker.GroundOf(recipe.Ground, style);
        pictures[key] = found;
        return found;
    }

    private static Texture2D In(string file)
    {
        if (Folder == null)
            return null;
        var picture = AssetDatabase.LoadAssetAtPath<Texture2D>($"{Folder}/{file}.jpg");
        return picture != null ? picture : AssetDatabase.LoadAssetAtPath<Texture2D>($"{Folder}/{file}.png");
    }

    /// <summary>Beside this script, wherever the package was put in the project.</summary>
    private static string Folder
    {
        get
        {
            if (folder != null)
                return folder;
            foreach (string guid in AssetDatabase.FindAssets(nameof(BiomePictures) + " t:MonoScript"))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (Path.GetFileNameWithoutExtension(path) == nameof(BiomePictures))
                    return folder = path.Substring(0, path.LastIndexOf('/')) + "/Pictures";
            }
            return null;
        }
    }

    /// <summary>Draws a picture so that it fills a rectangle; what is too much of it is cut off at its edges. <paramref name="part"/>: how much of it is shown, from its middle.</summary>
    public static void Fill(Rect r, Texture2D picture, float dark = 0f, float part = 1f)
    {
        if (Event.current.type != EventType.Repaint)
            return;
        if (picture == null)
        {
            EditorGUI.DrawRect(r, SMEditorGUI.GrooveColor);
            return;
        }
        float have = (float)picture.width / picture.height, want = r.width / Mathf.Max(1f, r.height);
        Rect shown = want > have ? new Rect(0f, 0.5f - 0.5f * have / want, 1f, have / want) : new Rect(0.5f - 0.5f * want / have, 0f, want / have, 1f);
        shown = new Rect(shown.center - 0.5f * part * shown.size, part * shown.size);
        GUI.DrawTextureWithTexCoords(r, picture, shown, false);
        if (dark > 0f)
            EditorGUI.DrawRect(r, new Color(0.03f, 0.06f, 0.06f, dark));
    }
}
#endif
