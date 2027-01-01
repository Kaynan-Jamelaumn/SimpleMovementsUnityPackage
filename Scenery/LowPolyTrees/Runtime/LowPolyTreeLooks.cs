using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>How a low poly tree is drawn: the same faceted tree each time.</summary>
public enum TreeLook
{
    /// <summary>Lit like everything else in the scene.</summary>
    Classic,
    /// <summary>A few flat tones, hard shadows and black ink lines.</summary>
    Comic,
    /// <summary>Bright colours, from teal shadows to a warm light, and fine lines.</summary>
    Anime,
}

/// <summary>
/// The comic and the anime look of the trees, and comic fruit: their colours, their materials and the mesh their ink lines are
/// drawn with. A tree in another look is the same tree - the same mesh in every season, the same colliders and fruit - with the
/// look's material on it, which reads the look's own palette, and a mesh of lines on the child "Ink" (<see cref="LowPolyTreeInk"/>).
/// </summary>
public static class LowPolyTreeLooks
{
    public const string TreeShaderName = "Low Poly Trees/Comic", InkShaderName = "Low Poly Trees/Ink", FruitShaderName = "Low Poly Trees/Comic Fruit";

    /// <summary>The looks besides the classic one.</summary>
    public static readonly TreeLook[] Drawn = { TreeLook.Comic, TreeLook.Anime };

    // ------------------------------------------------------------------ colours

    /// <summary>
    /// The trees' palette in a look, laid out like the classic one (<see cref="LowPolyTreePalette.Pixels"/>): made from it, so a
    /// colour painted over there can be carried over by <see cref="Restyle"/>.
    /// </summary>
    public static Color32[] PalettePixels(TreeLook look) => Restyle(LowPolyTreePalette.Pixels(), look);

    /// <summary>A palette of the trees' layout in another look: each row of sixteen shades, from the darkest to the lightest.</summary>
    public static Color32[] Restyle(Color32[] classic, TreeLook look)
    {
        var pixels = new Color32[classic.Length];
        for (int i = 0; i < classic.Length; i++)
        {
            int shade = i % LowPolyTreePalette.Width / LowPolyTreePalette.SwatchPixels;
            pixels[i] = Restyle(classic[i], shade / (float)(LowPolyTreePalette.Shades - 1), look);
        }
        return pixels;
    }

    /// <summary>One colour in another look; <paramref name="light"/>: how light a shade of its row it is (0-1).</summary>
    public static Color32 Restyle(Color32 classic, float light, TreeLook look)
    {
        if (look == TreeLook.Classic)
            return classic;
        ToHsv(classic, out float h, out float s, out float v);
        // (Greys and whites have no hue to turn.)
        float colourful = Mathf.Min(1f, s * 2.2f), dark = 1f - light;
        if (look == TreeLook.Comic)
        {
            // Inkier in the dark, a little stronger all over.
            h = Towards(h, 235f, 14f * dark * colourful);
            s = Mathf.Min(1f, s * 1.08f + 0.03f * colourful);
            v = Mathf.Min(1f, v * (0.86f + 0.2f * light) + 0.02f);
        }
        else
        {
            // The shadows turn to teal and violet (reds less far: they would go pink), the light to a warm yellow (yellow greens
            // hardly: they would lose their green; nor a toadstool's red).
            float red = Mathf.Max(0f, 1f - Mathf.Abs(Mathf.DeltaAngle(h, 15f)) / 45f), lime = Mathf.Max(0f, 1f - Mathf.Abs(Mathf.DeltaAngle(h, 70f)) / 26f);
            float scarlet = Mathf.Max(0f, 1f - Mathf.Abs(Mathf.DeltaAngle(h, 2f)) / 14f);
            h = Towards(h, 265f, (40f - 24f * red) * Mathf.Pow(dark, 1.4f) * colourful);
            h = Towards(h, 56f, (13f - 13f * lime - 11f * scarlet) * light * light * colourful);
            h = Towards(h, 104f, 12f * lime * colourful);
            s = Mathf.Min(1f, s * (1.02f + 0.12f * dark) + 0.05f * colourful);
            v = Mathf.Min(1f, v * 0.8f + 0.17f * (0.35f + 0.65f * colourful) + 0.05f * light);
        }
        return FromHsv(h, s, v);
    }

    /// <summary>
    /// The palette of comic fruit, laid out like the fruit's own (<see cref="LowPolyFruitPalette.Pixels"/>). A comic drawing has its
    /// light and shade from the sun alone: the shades of stalks and leaves lie closer together, and are fresher.
    /// </summary>
    public static Color32[] FruitPalettePixels()
    {
        Color32[] pixels = LowPolyFruitPalette.Pixels();
        for (int i = 0; i < pixels.Length; i++)
        {
            int row = i / LowPolyFruitPalette.Width / LowPolyFruitPalette.BlockPixels, shade = row % LowPolyFruitPalette.Shades;
            var ramp = (FruitRamp)(row / LowPolyFruitPalette.Shades);
            if ((int)ramp >= LowPolyFruitPalette.Ramps)
                continue;
            if (!LowPolyFruitPalette.IsSkin(ramp))
            {
                int column = i % LowPolyFruitPalette.Width / LowPolyFruitPalette.BlockPixels;
                pixels[i] = Scale(LowPolyFruitPalette.Color(ramp, column, 2), FruitShades[Mathf.Clamp(shade, 0, FruitShades.Length - 1)]);
            }
            ToHsv(pixels[i], out float h, out float s, out float v);
            pixels[i] = FromHsv(h, Mathf.Min(1f, s * 1.06f), v);
        }
        return pixels;
    }

    /// <summary>The palette of comic fruit as a texture: smooth, for the skins run from shade to shade.</summary>
    public static Texture2D CreateFruitPalette()
    {
        var texture = new Texture2D(LowPolyFruitPalette.Width, LowPolyFruitPalette.Height, TextureFormat.RGBA32, false)
        {
            name = "LowPolyFruitComicPalette", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp,
        };
        texture.SetPixels32(FruitPalettePixels());
        texture.Apply();
        return texture;
    }

    private static readonly float[] FruitShades = { 0.98f, 1.06f, 1.14f, 1.24f };

    private static Color32 Scale(Color32 c, float k) =>
        new Color32((byte)Mathf.Clamp(Mathf.RoundToInt(c.r * k), 0, 255), (byte)Mathf.Clamp(Mathf.RoundToInt(c.g * k), 0, 255), (byte)Mathf.Clamp(Mathf.RoundToInt(c.b * k), 0, 255), 255);

    /// <summary>Turns a hue (degrees) towards another, by <paramref name="most"/> degrees and not past it.</summary>
    private static float Towards(float hue, float target, float most) => Mathf.Repeat(hue + Mathf.Clamp(Mathf.DeltaAngle(hue, target), -most, most), 360f);

    private static void ToHsv(Color32 c, out float h, out float s, out float v)
    {
        float r = c.r / 255f, g = c.g / 255f, b = c.b / 255f, most = Mathf.Max(r, Mathf.Max(g, b)), least = Mathf.Min(r, Mathf.Min(g, b)), d = most - least;
        v = most;
        s = most > 0f ? d / most : 0f;
        if (d <= 0f)
            h = 0f;
        else if (most == r)
            h = 60f * Mathf.Repeat((g - b) / d, 6f);
        else if (most == g)
            h = 60f * ((b - r) / d + 2f);
        else
            h = 60f * ((r - g) / d + 4f);
    }

    private static Color32 FromHsv(float h, float s, float v)
    {
        float sector = Mathf.Repeat(h, 360f) / 60f, c = v * s, x = c * (1f - Mathf.Abs(sector % 2f - 1f)), m = v - c;
        float r = sector < 1f || sector >= 5f ? c : sector < 2f || sector >= 4f ? x : 0f;
        float g = sector >= 1f && sector < 3f ? c : sector < 4f ? x : 0f;
        float b = sector >= 3f && sector < 5f ? c : sector >= 2f ? x : 0f;
        return new Color32((byte)Mathf.RoundToInt(Mathf.Clamp01(r + m) * 255f), (byte)Mathf.RoundToInt(Mathf.Clamp01(g + m) * 255f), (byte)Mathf.RoundToInt(Mathf.Clamp01(b + m) * 255f), 255);
    }

    // ------------------------------------------------------------------ materials

    /// <summary>The trees' material in a look (null: its shader is not there, or the project does not use URP).</summary>
    public static Material TreeMaterial(TreeLook look, Texture palette, Texture emission)
    {
        Material material = Make(TreeShaderName, "LowPolyTree " + look);
        if (material == null)
            return null;
        material.SetTexture("_BaseMap", palette);
        material.SetTexture("_EmissionMap", emission);
        material.SetColor("_EmissionColor", emission != null ? new Color(1.6f, 1.6f, 1.6f, 1f) : Color.black);
        bool anime = look == TreeLook.Anime;
        material.SetFloat("_Steps", anime ? 0f : 7f);
        material.SetFloat("_Own", anime ? 0.46f : 0.5f);
        material.SetFloat("_InShade", anime ? 0.08f : 0.03f);
        material.SetFloat("_InSun", anime ? 0.26f : 0.24f);
        material.SetFloat("_Facing", anime ? 0.32f : 0.4f);
        material.SetFloat("_Rim", anime ? 0.9f : 0f);
        material.SetColor("_SunTint", anime ? new Color(1f, 0.98f, 0.91f) : new Color(1f, 0.98f, 0.92f));
        material.SetColor("_ShadeTint", anime ? new Color(0.89f, 0.96f, 1f) : new Color(0.84f, 0.91f, 1f));
        material.SetFloat("_Brightness", 1f);
        return material;
    }

    /// <summary>The ink of a look's trees: black and as broad as a brush for a comic, fine and dark violet for an anime.</summary>
    public static Material InkMaterial(TreeLook look)
    {
        bool anime = look == TreeLook.Anime;
        return Ink("LowPolyTree " + look + " Ink", anime ? new Color(0.20f, 0.15f, 0.26f) : new Color(0.07f, 0.07f, 0.10f), anime ? 0.012f : 0.022f, anime ? 1.7f : 3f);
    }

    /// <summary>The material of comic fruit.</summary>
    public static Material FruitMaterial(Texture palette, Texture emission)
    {
        Material material = Make(FruitShaderName, "LowPolyFruit Comic");
        if (material == null)
            return null;
        material.SetTexture("_BaseMap", palette);
        material.SetTexture("_EmissionMap", emission);
        material.SetColor("_EmissionColor", emission != null ? new Color(1.4f, 1.4f, 1.4f, 1f) : Color.black);
        return material;
    }

    /// <summary>The line round comic fruit: finer than the trees'.</summary>
    public static Material FruitInkMaterial() => Ink("LowPolyFruit Ink", new Color(0.13f, 0.05f, 0.06f), FruitInkWidth, 2.6f);

    /// <summary>How wide the line round a fruit is, in metres.</summary>
    public const float FruitInkWidth = 0.006f;

    private static Material Ink(string name, Color colour, float width, float pixels)
    {
        Material material = Make(InkShaderName, name);
        if (material == null)
            return null;
        material.SetColor("_BaseColor", colour);
        material.SetFloat("_Width", width);
        material.SetFloat("_MostPixels", pixels);
        return material;
    }

    private static Material Make(string shader, string name)
    {
        Shader found = Shader.Find(shader);
        if (found == null)
            return null;
        return new Material(found) { name = name, enableInstancing = true };
    }

    // ------------------------------------------------------------------ the mesh of the lines

    /// <summary>
    /// Fills <paramref name="mesh"/> with what the lines of a tree are drawn with: the tree's own facets, sharing their corners,
    /// with one smooth normal a corner - the wood in the first sub-mesh, the leaves in the second. The shader pushes it out along
    /// the normals and shows its far side.
    /// </summary>
    /// <param name="corners">The tree's mesh: three corners a facet, the wood first (<see cref="LowPolyTree.WoodTriangles"/>).</param>
    public static void FillInk(Mesh mesh, IReadOnlyList<Vector3> corners, int woodTriangles)
    {
        var points = new List<Vector3>();
        var normals = new List<Vector3>();
        var wood = new List<int>();
        var leaves = new List<int>();
        BuildInk(corners, woodTriangles, points, normals, wood, leaves);
        mesh.Clear();
        mesh.indexFormat = points.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
        mesh.SetVertices(points);
        mesh.SetNormals(normals);
        mesh.subMeshCount = 2;
        mesh.SetTriangles(wood, 0);
        mesh.SetTriangles(leaves, 1);
        mesh.RecalculateBounds();
    }

    /// <summary>The points of the lines lie on a grid of this many steps a metre.</summary>
    private const float InkGrid = 1024f;

    /// <summary>The points, normals and triangles of the lines of a tree (see <see cref="FillInk"/>).</summary>
    public static void BuildInk(IReadOnlyList<Vector3> corners, int woodTriangles, List<Vector3> points, List<Vector3> normals, List<int> wood, List<int> leaves)
    {
        int split = Mathf.Clamp(woodTriangles * 3, 0, corners.Count);
        AddInk(corners, 0, split, points, normals, wood);
        AddInk(corners, split, corners.Count - corners.Count % 3, points, normals, leaves);
    }

    private static void AddInk(IReadOnlyList<Vector3> corners, int from, int to, List<Vector3> points, List<Vector3> normals, List<int> triangles)
    {
        var known = new Dictionary<Vector3Int, int>();
        int first = points.Count;
        for (int t = from; t + 2 < to; t += 3)
        {
            Vector3 a = corners[t], b = corners[t + 1], c = corners[t + 2];
            Vector3 face = Vector3.Cross(b - a, c - a);
            float size = Mathf.Sqrt(face.sqrMagnitude);
            if (size < 1e-12f)
                continue;
            face /= size;
            int ia = Corner(a), ib = Corner(b), ic = Corner(c);
            if (ia == ib || ib == ic || ic == ia)
                continue;
            // (Each face counts by its angle there, so it does not matter into how many triangles a side is cut.)
            normals[ia] += face * Angle(b - a, c - a);
            normals[ib] += face * Angle(c - b, a - b);
            normals[ic] += face * Angle(a - c, b - c);
            triangles.Add(ia);
            triangles.Add(ib);
            triangles.Add(ic);
        }
        for (int i = first; i < normals.Count; i++)
        {
            float length = Mathf.Sqrt(normals[i].sqrMagnitude);
            normals[i] = length > 1e-6f ? normals[i] / length : Vector3.up;
        }

        int Corner(Vector3 p)
        {
            var key = new Vector3Int(Mathf.RoundToInt(p.x * 5000f), Mathf.RoundToInt(p.y * 5000f), Mathf.RoundToInt(p.z * 5000f));
            if (known.TryGetValue(key, out int there))
                return there;
            known[key] = points.Count;
            // (On a grid of a millimetre: nobody sees it, and the file packs to half the size.)
            points.Add(new Vector3(Mathf.Round(p.x * InkGrid) / InkGrid, Mathf.Round(p.y * InkGrid) / InkGrid, Mathf.Round(p.z * InkGrid) / InkGrid));
            normals.Add(Vector3.zero);
            return points.Count - 1;
        }
    }

    private static float Angle(Vector3 a, Vector3 b)
    {
        float both = Mathf.Sqrt(a.sqrMagnitude * b.sqrMagnitude);
        return both > 1e-12f ? Mathf.Acos(Mathf.Clamp(Vector3.Dot(a, b) / both, -1f, 1f)) : 0f;
    }
}
