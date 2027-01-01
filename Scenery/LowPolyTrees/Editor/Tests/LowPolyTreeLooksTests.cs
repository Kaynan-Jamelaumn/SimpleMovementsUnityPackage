#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// The comic and the anime look of the trees (<see cref="LowPolyTreeLooks"/>): their palettes keep the trees' own layout, light
/// above dark and each colour its own; the lines are drawn with the tree's shape, closed, its corners shared, wood and leaves
/// apart; and they follow what the tree wears.
/// </summary>
public class LowPolyTreeLooksTests
{
    private readonly List<Object> created = new List<Object>();

    [TearDown]
    public void TearDown()
    {
        foreach (Object o in created)
            if (o != null)
                Object.DestroyImmediate(o);
        created.Clear();
    }

    private static float Luminance(Color32 c) => 0.299f * c.r + 0.587f * c.g + 0.114f * c.b;

    [Test]
    public void ALooksPaletteIsLaidOutLikeTheTreesOwn()
    {
        Color32[] classic = LowPolyTreePalette.Pixels();
        Assert.That(LowPolyTreeLooks.Restyle(classic, TreeLook.Classic), Is.EqualTo(classic), "the classic look is the palette as it is");
        foreach (TreeLook look in LowPolyTreeLooks.Drawn)
        {
            Color32[] pixels = LowPolyTreeLooks.PalettePixels(look);
            Assert.That(pixels.Length, Is.EqualTo(classic.Length));
            int row = LowPolyTreePalette.SwatchPixels * LowPolyTreePalette.Width;
            for (int first = 0; first < pixels.Length; first += row)
                for (int shade = 0; shade < LowPolyTreePalette.Shades; shade++)
                {
                    int at = first + shade * LowPolyTreePalette.SwatchPixels;
                    Assert.That(pixels[at].a, Is.EqualTo(255));
                    Color32 whole = pixels[at + row / 2 + 1];
                    Assert.That((whole.r, whole.g, whole.b), Is.EqualTo((pixels[at].r, pixels[at].g, pixels[at].b)), "one colour a swatch");
                    // Where the tree's own shades grow lighter, so do the look's (a hair's breadth apart where they hardly do).
                    if (shade > 0 && Luminance(classic[at]) > Luminance(classic[at - LowPolyTreePalette.SwatchPixels]) + 6f)
                        Assert.That(Luminance(pixels[at]), Is.GreaterThan(Luminance(pixels[at - LowPolyTreePalette.SwatchPixels]) - 1f), $"{look} row {first / row} shade {shade}: light above dark");
                }
        }
    }

    [Test]
    public void ColoursStayThemselvesInEveryLook()
    {
        foreach (TreeLook look in LowPolyTreeLooks.Drawn)
        {
            foreach (float light in new[] { 0.5f, 0.8f, 1f })
            {
                Color32 leaf = LowPolyTreeLooks.Restyle(new Color32(80, 150, 50, 255), light, look);
                Assert.That(leaf.g, Is.GreaterThan(leaf.r).And.GreaterThan(leaf.b), $"{look} {light}: a green leaf is green");
                Color32 cap = LowPolyTreeLooks.Restyle(new Color32(215, 45, 35, 255), light, look);
                Assert.That(cap.r, Is.GreaterThan(cap.g * 2).And.GreaterThan(cap.b * 2), $"{look} {light}: a toadstool is red");
                Color32 lime = LowPolyTreeLooks.Restyle(new Color32(150, 170, 60, 255), light, look);
                Assert.That(lime.g, Is.GreaterThan(lime.r), $"{look} {light}: a willow is green, not yellow");
                Color32 snow = LowPolyTreeLooks.Restyle(new Color32(240, 243, 248, 255), light, look);
                Assert.That(Mathf.Min(snow.r, Mathf.Min(snow.g, snow.b)), Is.GreaterThan(195), $"{look} {light}: snow is white");
            }
        }
        // An anime's shadows are teal: bluer than the leaf's own.
        Color32 own = new Color32(30, 70, 25, 255), dark = LowPolyTreeLooks.Restyle(own, 0f, TreeLook.Anime);
        Assert.That(dark.b / (float)dark.g, Is.GreaterThan(own.b / (float)own.g + 0.2f), "teal in the dark");
        Assert.That(Luminance(dark), Is.GreaterThan(Luminance(own)), "and never black");
    }

    private static readonly TreeSpecies[] SomeTrees = { TreeSpecies.Oak, TreeSpecies.Pine, TreeSpecies.AppleTree, TreeSpecies.GiantMushroom, TreeSpecies.CrystalTree, TreeSpecies.CoconutPalm };

    [Test]
    public void TheLinesAreDrawnWithTheTreesShape()
    {
        foreach (TreeSpecies species in SomeTrees)
        {
            LowPolyTreeMeshData data = LowPolyTreeBuilder.Build(species, TreeFoliage.Green, 5, TreeDetail.Low);
            var corners = new Vector3[data.Triangles.Length];
            for (int i = 0; i < corners.Length; i++)
                corners[i] = data.Vertices[data.Triangles[i]];
            var points = new List<Vector3>();
            var normals = new List<Vector3>();
            var wood = new List<int>();
            var leaves = new List<int>();
            LowPolyTreeLooks.BuildInk(corners, data.WoodTriangleCount, points, normals, wood, leaves);
            Assert.That(normals.Count, Is.EqualTo(points.Count));
            Assert.That(points.Count, Is.LessThan(corners.Length / 2), species + ": corners shared");
            Assert.That(wood.Count / 3, Is.InRange(data.WoodTriangleCount * 0.98f, data.WoodTriangleCount), species + ": the wood's faces");
            Assert.That(leaves.Count / 3, Is.InRange((data.TriangleCount - data.WoodTriangleCount) * 0.98f, data.TriangleCount - data.WoodTriangleCount), species + ": the leaves' faces");
            foreach (Vector3 n in normals)
                Assert.That(n.magnitude, Is.EqualTo(1f).Within(1e-3f), species.ToString());

            // Pushed out along the normals it stays round the tree: a face's corners go the way the face looks.
            int against = 0;
            foreach (List<int> part in new[] { wood, leaves })
                for (int t = 0; t < part.Count; t += 3)
                {
                    Vector3 a = points[part[t]], b = points[part[t + 1]], c = points[part[t + 2]];
                    Vector3 face = Vector3.Cross(b - a, c - a);
                    if (Vector3.Dot(normals[part[t]] + normals[part[t + 1]] + normals[part[t + 2]], face) < 0f)
                        against++;
                }
            Assert.That(against, Is.LessThanOrEqualTo((wood.Count + leaves.Count) / 3 / 100), species + ": out, not in");
            for (int t = 0, i = 0; t < corners.Length && i < 50; t += Mathf.Max(3, corners.Length / 150 * 3), i++)
            {
                float nearest = float.MaxValue;
                foreach (Vector3 p in points)
                    nearest = Mathf.Min(nearest, (p - corners[t]).magnitude);
                Assert.That(nearest, Is.LessThan(0.0012f), species + ": a line's point is at the tree's corner");
            }
        }
    }

    [Test]
    public void TheLinesFollowWhatTheTreeWears()
    {
        var tree = new GameObject("Tree");
        created.Add(tree);
        var child = new GameObject(LowPolyTreeInk.ChildName);
        child.transform.SetParent(tree.transform, false);
        var renderer = child.AddComponent<MeshRenderer>();
        var material = new Material(LowPolyTreeFactory.LitShader());
        created.Add(material);
        var ink = tree.AddComponent<LowPolyTreeInk>();
        ink.Configure(TreeLook.Comic, renderer, material);
        Assert.That(ink.HasLeaves, Is.True);
        Assert.That(renderer.sharedMaterials, Is.EqualTo(new[] { material, material }), "round the wood and round the leaves");
        ink.ShowLeaves(false);
        Assert.That(renderer.sharedMaterials, Is.EqualTo(new[] { material }), "a bare tree: round its branches only");
        ink.ShowLeaves(true);
        Assert.That(renderer.sharedMaterials.Length, Is.EqualTo(2));
    }

    [Test]
    public void ComicFruitKeepsThePalettesLayoutAndIsFresher()
    {
        Color32[] own = LowPolyFruitPalette.Pixels(), comic = LowPolyTreeLooks.FruitPalettePixels();
        Assert.That(comic.Length, Is.EqualTo(own.Length));
        int column = LowPolyFruitPalette.Column(0.8f);
        Color32 At(Color32[] pixels, FruitRamp ramp, int shade)
        {
            Vector2 uv = LowPolyFruitPalette.Uv(ramp, column, shade);
            return pixels[(int)(uv.y * LowPolyFruitPalette.Height) * LowPolyFruitPalette.Width + (int)(uv.x * LowPolyFruitPalette.Width)];
        }
        Color32 apple = At(comic, FruitRamp.SkinAppleRed, 1);
        Assert.That(apple.r, Is.GreaterThan(apple.g * 2), "a red apple is red");
        Color32 dark = At(comic, FruitRamp.Leaf, 0), light = At(comic, FruitRamp.Leaf, LowPolyFruitPalette.Shades - 1);
        Assert.That(light.g, Is.GreaterThan(dark.g), "a leaf's shades are there");
        Assert.That(Luminance(light) - Luminance(dark), Is.LessThan(Luminance(At(own, FruitRamp.Leaf, LowPolyFruitPalette.Shades - 1)) - Luminance(At(own, FruitRamp.Leaf, 0))), "but closer together");
    }
}
#endif
