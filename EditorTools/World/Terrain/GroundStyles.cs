#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// The styles the painted grounds come in: Painted, Faceted... Each ground has the same name in every one of them, with the style behind it: SandDunes,
/// SandDunes_Faceted. So a biome or a whole world can go over from one to another and back, and its layers stay where they are; and one world may have both.
/// A style is a folder in Scenery/PaintedTerrain/Ground/Styles: another one that is put there appears in the menus by itself.
/// </summary>
public static class GroundStyles
{
    /// <summary>The style of the grounds without anything behind their name.</summary>
    public const string Painted = "Painted";

    private const string Prefs = "SimpleMovements.GroundStyle";
    // A ground that is in every style: it tells where they are, and shows what they look like.
    private const string Sample = "SandDunes";

    private static List<string> all;
    private static string chosen;

    /// <summary>All there are, Painted first.</summary>
    public static IReadOnlyList<string> All
    {
        get
        {
            if (all != null)
                return all;
            all = new List<string> { Painted };
            Texture2D sample = BiomeMaker.GroundOf(Sample);
            string path = sample != null ? AssetDatabase.GetAssetPath(sample) : null;
            int end = path != null ? path.LastIndexOf("/Textures/", StringComparison.Ordinal) : -1;
            if (end > 0 && AssetDatabase.IsValidFolder(path.Substring(0, end) + "/Styles"))
                all.AddRange(AssetDatabase.GetSubFolders(path.Substring(0, end) + "/Styles").Select(f => f.Substring(f.LastIndexOf('/') + 1)).OrderBy(n => n, StringComparer.Ordinal));
            return all;
        }
    }

    /// <summary>Looks for them again: some may have been added.</summary>
    public static void Forget() => all = null;

    /// <summary>The style that biomes get which are made now (remembered on this computer).</summary>
    public static string Chosen
    {
        get => All.Contains(chosen ??= EditorPrefs.GetString(Prefs, Painted)) ? chosen : Painted;
        set => EditorPrefs.SetString(Prefs, chosen = value);
    }

    /// <summary>What a ground is called in a style.</summary>
    public static string NameIn(string ground, string style) => string.IsNullOrEmpty(style) || style == Painted ? ground : ground + "_" + style;

    /// <summary>A picture that shows what a style looks like.</summary>
    public static Texture2D SampleOf(string style) => BiomeMaker.GroundOf(Sample, style);

    /// <summary>The style a texture is in. Any other than those of the package counts as Painted.</summary>
    public static string StyleOf(Texture2D texture)
    {
        if (texture != null)
            foreach (string style in All)
                if (style != Painted && texture.name.EndsWith("_" + style, StringComparison.Ordinal))
                    return style;
        return Painted;
    }

    /// <summary>The style of a biome's ground; null: its textures are of several.</summary>
    public static string StyleOf(Biome biome)
    {
        List<string> found = TexturesOf(biome).Where(IsOurs).Select(StyleOf).Distinct().ToList();
        return found.Count == 0 ? Painted : found.Count == 1 ? found[0] : null;
    }

    /// <summary>Whether a biome's ground has any textures that come in styles.</summary>
    public static bool HasStyles(Biome biome) => TexturesOf(biome).Any(IsOurs);

    /// <summary>The style for a new ground of a biome: the one it has now, or the chosen one where it has none yet, or several.</summary>
    public static string StyleFor(Biome biome) => HasStyles(biome) ? StyleOf(biome) ?? Chosen : Chosen;

    /// <summary>Whether something would change if this biome's ground got a style.</summary>
    public static bool WouldChange(Biome biome, string style) => TexturesOf(biome).Any(t => In(t, style) is Texture2D other && other != t);

    /// <summary>The same ground in another style. Null: there is none, as of a texture of your own.</summary>
    public static Texture2D In(Texture2D texture, string style)
    {
        if (texture == null)
            return null;
        string now = StyleOf(texture);
        if (now == style)
            return texture;
        string ground = now == Painted ? texture.name : texture.name.Substring(0, texture.name.Length - now.Length - 1), wanted = NameIn(ground, style);
        Texture2D found = IsOurs(texture) ? BiomeMaker.GroundOf(wanted) : null;
        return found != null && found.name == wanted ? found : null;
    }

    /// <summary>
    /// Gives a biome's ground another style: its first texture, its layers and the others of the same kind. Where they show stays as it is. Textures that there are not in
    /// this style stay, too; <paramref name="kept"/> gets their names. Returns whether anything changed. (Undo is up to the caller.)
    /// </summary>
    public static bool Change(Biome biome, string style, ICollection<string> kept = null)
    {
        bool changed = false;
        Texture2D Other(Texture2D texture)
        {
            Texture2D other = In(texture, style);
            if (other == null)
            {
                if (texture != null && kept != null && !kept.Contains(texture.name))
                    kept.Add(texture.name);
                return texture;
            }
            changed |= other != texture;
            return other;
        }
        biome.texture = Other(biome.texture);
        if (biome.groundLayers != null)
            foreach (GroundLayer layer in biome.groundLayers)
                if (layer != null)
                    layer.texture = Other(layer.texture);
        for (int i = 0; biome.textureVariations != null && i < biome.textureVariations.Length; i++)
            biome.textureVariations[i] = Other(biome.textureVariations[i]);
        return changed;
    }

    private static IEnumerable<Texture2D> TexturesOf(Biome biome)
    {
        if (biome.texture != null)
            yield return biome.texture;
        if (biome.groundLayers != null)
            foreach (GroundLayer layer in biome.groundLayers)
                if (layer?.texture != null)
                    yield return layer.texture;
        if (biome.textureVariations != null)
            foreach (Texture2D texture in biome.textureVariations)
                if (texture != null)
                    yield return texture;
    }

    private static bool IsOurs(Texture2D texture) => AssetDatabase.GetAssetPath(texture).Contains("/PaintedTerrain/Ground/");

    /// <summary>The biomes of a world, each once.</summary>
    public static List<Biome> BiomesOf(TerrainGenerator generator) =>
        (generator.BiomeDefinitions ?? new BiomeInstance[0]).Select(b => b?.BiomePrefab).Where(b => b != null).Distinct().ToList();

    /// <summary>Gives the ground of several biomes another style. Undo brings the old textures back. Returns how many biomes changed.</summary>
    public static int ChangeAll(IReadOnlyCollection<Biome> biomes, string style)
    {
        var kept = new List<string>();
        int count = 0;
        BiomeMaker.Forget();
        Undo.RecordObjects(biomes.ToArray<UnityEngine.Object>(), "Ground Style " + style);
        foreach (Biome biome in biomes)
        {
            if (!Change(biome, style, kept))
                continue;
            EditorUtility.SetDirty(biome);
            count++;
        }
        if (kept.Count > 0)
            Debug.Log($"[Ground Style] There is no {style} version of {string.Join(", ", kept)}: these stay as they are.");
        return count;
    }

    /// <summary>A menu with the styles for some biomes, a tick at the one that all of them have. <paramref name="changed"/> is called when a choice was made.</summary>
    public static void ShowMenu(IReadOnlyCollection<Biome> biomes, Action changed)
    {
        List<string> now = biomes.Where(HasStyles).Select(StyleOf).Distinct().ToList();
        var menu = new GenericMenu();
        foreach (string style in All)
        {
            string wanted = style;
            menu.AddItem(new GUIContent(style), now.Count == 1 && now[0] == style, () =>
            {
                ChangeAll(biomes, wanted);
                changed?.Invoke();
            });
        }
        menu.ShowAsContext();
    }
}
#endif
