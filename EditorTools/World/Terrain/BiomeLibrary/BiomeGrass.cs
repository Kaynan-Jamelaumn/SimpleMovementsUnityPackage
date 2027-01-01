#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>How the tufts of a kind of grass are built.</summary>
public enum TuftShape { Short, Meadow, Tall, Broad }

/// <summary>A kind of grass of the biome library: the shape of its tufts, and colours that go with the ground it stands on.</summary>
public sealed class GrassLook
{
    public string Name;
    public TuftShape Shape;
    /// <summary>At the tips, at the roots, and in patches here and there.</summary>
    public Color Tip, Root, Patch;
}

/// <summary>
/// The grass of the ready-made biomes. Its tufts are made here, blade by blade, as the Grass Painter wants them (<see cref="GrassBlades"/>): some eighty
/// triangles near by and a few far away, where a tuft from a modelling tool keeps all of its thousand. Each kind is two <see cref="GrassType"/>s with one
/// material, in the project's grass folder - for the Grass Painter as well. One that is there already is used as it is.
/// </summary>
public static class BiomeGrass
{
    private const int Versions = 2;

    public static readonly IReadOnlyList<GrassLook> All = new[]
    {
        New("Meadow Grass", TuftShape.Meadow, 0xa3c864, 0x4f7d3f, 0x7fae4a),
        New("Prairie Grass", TuftShape.Tall, 0xdccb72, 0x7d7f3a, 0xb9b054),
        New("Savanna Grass", TuftShape.Tall, 0xe2c673, 0x937a3a, 0xc9a85a),
        New("Woodland Grass", TuftShape.Meadow, 0x7fa64e, 0x35572f, 0x5c8a40),
        New("Autumn Grass", TuftShape.Meadow, 0xcf9f4a, 0x6b4f28, 0xb0682f),
        New("Alpine Grass", TuftShape.Short, 0xa3ad66, 0x55683f, 0x7d8d4e),
        New("Dry Grass", TuftShape.Tall, 0xdcc78a, 0xa08650, 0xc2a868),
        New("Dune Grass", TuftShape.Tall, 0xd0cf8c, 0x8c8f55, 0xb4b06c),
        New("Frosted Grass", TuftShape.Short, 0xeef6fb, 0x8fa7b5, 0xc3d7e3),
        New("Marsh Grass", TuftShape.Tall, 0x8a9449, 0x3a4424, 0x5f6c34),
        New("Jungle Grass", TuftShape.Broad, 0x62a046, 0x274d28, 0x3f7a38),
        New("Enchanted Grass", TuftShape.Meadow, 0x86d8c4, 0x2f6673, 0x8f83d8),
        New("Fungal Grass", TuftShape.Short, 0x86b3a6, 0x4a4f5c, 0x7a6f96),
        New("Corrupted Grass", TuftShape.Meadow, 0x7d4a96, 0x21152b, 0x4b2a5f),
        New("Crystal Grass", TuftShape.Short, 0xb5d8f5, 0x4f62a0, 0x8a8fd9),
        New("Seagrass", TuftShape.Tall, 0x93b86a, 0x3f6b45, 0x5f8f55),
    };

    private static GrassLook New(string name, TuftShape shape, int tip, int root, int patch) =>
        new GrassLook { Name = name, Shape = shape, Tip = Rgb(tip), Root = Rgb(root), Patch = Rgb(patch) };

    private static Color Rgb(int hex) => new Color((hex >> 16 & 255) / 255f, (hex >> 8 & 255) / 255f, (hex & 255) / 255f, 1f);

    /// <summary>The kinds of grass of a look, made if there are none yet. Empty: there is no such look, or no shader for grass.</summary>
    public static List<GrassType> Of(string name)
    {
        var types = new List<GrassType>();
        GrassLook look = null;
        foreach (GrassLook one in All)
            if (one.Name == name)
                look = one;
        if (look == null || GrassMaterials.Shader == null)
            return types;
        string folder = SMAssetsEditor.Folder(SMAssets.Grass);
        for (int v = 0; v < Versions; v++)
        {
            string path = $"{folder}/{name} {v + 1}.asset";
            var type = AssetDatabase.LoadAssetAtPath<GrassType>(path);
            if (type == null)
            {
                type = ScriptableObject.CreateInstance<GrassType>();
                GrassBlades.Result tuft = Tuft(look.Shape, v);
                type.SetShape(tuft, tuft.Levels[0].TriangleCount, "", 1f);
                type.material = MaterialOf(look, folder);
                AssetDatabase.CreateAsset(type, path);
            }
            types.Add(type);
        }
        return types;
    }

    private static Material MaterialOf(GrassLook look, string folder)
    {
        string path = $"{folder}/{look.Name}.mat";
        var there = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (GrassMaterials.IsGrass(there))
            return there;
        var made = new Material(GrassMaterials.Shader) { name = look.Name, enableInstancing = true };
        GrassMaterials.Convert(null, made);
        made.SetColor("_TopColor", look.Tip);
        made.SetColor("_BottomColor", look.Root);
        made.SetColor("_VariationColor", new Color(look.Patch.r, look.Patch.g, look.Patch.b, 0.6f));
        made.SetFloat("_VariationScale", 0.02f);
        made.SetFloat("_Gradient", 1f);
        made.SetFloat("_RootShade", 0.25f);
        made.SetFloat("_Translucency", 0.3f);
        made.SetFloat("_WindStrength", 0.6f);
        Color gust = Color.Lerp(look.Tip, Color.white, 0.25f);
        made.SetColor("_WindColor", new Color(gust.r, gust.g, gust.b, 0.35f));
        AssetDatabase.CreateAsset(made, AssetDatabase.GenerateUniqueAssetPath(path));
        return made;
    }

    // ------------------------------------------------------------------ the tufts

    /// <summary>A tuft of curved, pointed blades that spread from its middle. Always the same for a shape and version.</summary>
    public static GrassBlades.Result Tuft(TuftShape shape, int version)
    {
        int blades;
        float height, spread, width, leastBend, mostBend;
        switch (shape)
        {
            case TuftShape.Short: (blades, height, spread, width, leastBend, mostBend) = (14, 0.24f, 0.15f, 0.026f, 0.25f, 0.8f); break;
            case TuftShape.Tall: (blades, height, spread, width, leastBend, mostBend) = (16, 0.78f, 0.17f, 0.03f, 0.12f, 0.5f); break;
            case TuftShape.Broad: (blades, height, spread, width, leastBend, mostBend) = (11, 0.52f, 0.14f, 0.07f, 0.35f, 0.9f); break;
            default: (blades, height, spread, width, leastBend, mostBend) = (16, 0.44f, 0.17f, 0.036f, 0.15f, 0.65f); break;
        }
        // Along a blade: how far up, and how wide it is there.
        float[] at = { 0f, 0.36f, 0.72f, 1f }, wide = { 0.65f, 1f, 0.62f, 0f };
        const float Root = 0.03f; // so far in the ground
        var random = new System.Random(7919 * (int)shape + 104729 * version + 17);
        float Next(float from, float to) => from + (to - from) * (float)random.NextDouble();

        var positions = new List<float>();
        var uvs = new List<float>();
        var triangles = new List<int>();
        for (int b = 0; b < blades; b++)
        {
            float around = b * 2.39996f + Next(-0.4f, 0.4f), from = spread * Mathf.Sqrt((b + 0.5f) / blades) * Next(0.7f, 1.1f);
            float leans = around + Next(-0.6f, 0.6f), bend = Next(leastBend, mostBend), length = height * Next(0.68f, 1.08f), half = 0.5f * width * Next(0.8f, 1.2f);
            var foot = new Vector3(Mathf.Cos(around) * from, -Root, Mathf.Sin(around) * from);
            var outward = new Vector3(Mathf.Cos(leans), 0f, Mathf.Sin(leans));
            var side = new Vector3(-outward.z, 0f, outward.x);
            int first = positions.Count / 3;
            for (int r = 0; r < at.Length; r++)
            {
                float t = at[r];
                // It stands up from the ground and leans over more and more, and is lower the more it does.
                Vector3 middle = foot + outward * (length * bend * t * t) + Vector3.up * ((length + Root) * t * (1f - 0.35f * bend * bend * t));
                if (wide[r] <= 0f)
                {
                    Add(positions, uvs, middle, 0.5f, 1f);
                    continue;
                }
                Add(positions, uvs, middle - side * (half * wide[r]), 0f, t);
                Add(positions, uvs, middle + side * (half * wide[r]), 1f, t);
            }
            for (int r = 0; r + 2 < at.Length; r++)
            {
                int a = first + 2 * r;
                triangles.AddRange(new[] { a, a + 2, a + 1, a + 1, a + 2, a + 3 });
            }
            int top = first + 2 * (at.Length - 2);
            triangles.AddRange(new[] { top, top + 2, top + 1 });
        }
        GrassBlades.Result tuft = GrassBlades.Build(positions.ToArray(), uvs.ToArray(), triangles.ToArray());
        if (!tuft.Ok)
            throw new InvalidOperationException($"The {shape} tuft: {tuft.Problem}");
        return tuft;
    }

    private static void Add(List<float> positions, List<float> uvs, Vector3 at, float u, float v)
    {
        positions.Add(at.x);
        positions.Add(at.y);
        positions.Add(at.z);
        uvs.Add(u);
        uvs.Add(v);
    }
}
#endif
