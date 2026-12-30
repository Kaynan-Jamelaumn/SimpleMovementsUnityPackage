#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// The fruit of the fruit trees and berry bushes (<see cref="LowPolyFruitBuilder"/>, <see cref="LowPolyFruitPalette"/>):
/// every fruit and flower is built at every detail, facing out, about its drawn size; it grows by getting bigger and ripens
/// by its colour alone (its UVs move along its ramp, its shape stays); a windfall lies on the ground without its leaf; the
/// same spot gives the same fruit every time; apples come red, green and golden; and the palette's UVs, colours and ramps
/// agree.
/// </summary>
public class LowPolyFruitBuilderTests
{
    private static readonly TreeFruit[] Kinds = Array.FindAll((TreeFruit[])Enum.GetValues(typeof(TreeFruit)), k => k != TreeFruit.None);
    private static readonly TreeDetail[] Details = { TreeDetail.Low, TreeDetail.High, TreeDetail.Ultra };
    private static readonly TreeFruitPoint Spot = new TreeFruitPoint(new Vector3(1f, 3f, 0.5f), new Vector3(0.3f, -1f, 0.1f), 1f);

    private static LowPolyFruitMesh One(TreeFruit kind, FruitLook look, TreeDetail detail = TreeDetail.High, int variety = 0, int index = 0, int seed = 7)
    {
        var mesh = new LowPolyFruitMesh();
        LowPolyFruitBuilder.Add(mesh, kind, variety, detail, Spot, look, seed, index);
        return mesh;
    }

    private static FruitLook Ripe(float growth = 1f, float ripeness = 0.8f) => new FruitLook(FruitShow.Fruit, growth, ripeness);

    private static void Extent(LowPolyFruitMesh mesh, out Vector3 min, out Vector3 max)
    {
        min = Vector3.one * float.MaxValue;
        max = Vector3.one * float.MinValue;
        foreach (Vector3 v in mesh.Vertices)
        {
            min = Vector3.Min(min, v);
            max = Vector3.Max(max, v);
        }
    }

    private static float Width(LowPolyFruitMesh mesh)
    {
        Extent(mesh, out Vector3 min, out Vector3 max);
        Vector3 size = max - min;
        return Mathf.Max(size.x, Mathf.Max(size.y, size.z));
    }

    [Test]
    public void EveryFruitAndFlowerIsBuiltAtEveryDetailFacingOut()
    {
        foreach (TreeFruit kind in Kinds)
        {
            int coarser = 0;
            foreach (TreeDetail detail in Details)
            {
                foreach (FruitLook look in new[] { Ripe(), new FruitLook(FruitShow.Flower, 1f, 0.5f), new FruitLook(FruitShow.Fallen, 1f, 0.9f, new Vector3(1f, 0f, 0.5f)) })
                {
                    string name = $"{kind} {detail} {look.Show}";
                    LowPolyFruitMesh mesh = One(kind, look, detail);
                    Assert.That(mesh.TriangleCount, Is.GreaterThan(4), name);
                    Assert.That(mesh.TriangleCount, Is.LessThanOrEqualTo(LowPolyFruitBuilder.TrianglesPerFruit(kind, detail, look.Show == FruitShow.Flower)), name);
                    Assert.That(mesh.Vertices.Count, Is.EqualTo(mesh.TriangleCount * 3), name + ": flat shaded, three corners a facet");
                    Assert.That(mesh.Normals.Count, Is.EqualTo(mesh.Vertices.Count));
                    Assert.That(mesh.Uvs.Count, Is.EqualTo(mesh.Vertices.Count));
                    Assert.That(mesh.Colors.Count, Is.EqualTo(mesh.Vertices.Count));
                    for (int t = 0; t < mesh.TriangleCount; t++)
                    {
                        Vector3 a = mesh.Vertices[mesh.Triangles[t * 3]], b = mesh.Vertices[mesh.Triangles[t * 3 + 1]], c = mesh.Vertices[mesh.Triangles[t * 3 + 2]];
                        Vector3 face = Vector3.Cross(b - a, c - a);
                        Assert.That(face.magnitude, Is.GreaterThan(1e-9f), $"{name} facet {t}: not degenerate");
                        Vector3 n = mesh.Normals[mesh.Triangles[t * 3]];
                        Assert.That(n.magnitude, Is.EqualTo(1f).Within(1e-3f), $"{name} facet {t}");
                        Assert.That(Vector3.Dot(n, face) / face.magnitude, Is.GreaterThan(0.99f), $"{name} facet {t}: its normal is its face's (the front is drawn)");
                    }
                }
                int per = LowPolyFruitBuilder.TrianglesPerFruit(kind, detail);
                Assert.That(per, Is.GreaterThanOrEqualTo(coarser), $"{kind} {detail}: no coarser than the detail below");
                coarser = per;
            }
            Assert.That(LowPolyFruitBuilder.TrianglesPerFruit(kind, TreeDetail.Ultra), Is.GreaterThan(LowPolyFruitBuilder.TrianglesPerFruit(kind, TreeDetail.Low)),
                kind + ": rounder at Ultra than at Low");
        }
        Assert.That(One(TreeFruit.None, Ripe()).TriangleCount, Is.Zero, "no fruit");
        Assert.That(One(TreeFruit.Apple, FruitLook.Nothing).TriangleCount, Is.Zero, "nothing to show");
    }

    [Test]
    public void AFruitIsAboutItsSizeAndGrowsIntoIt()
    {
        foreach (TreeFruit kind in Kinds)
        {
            float full = Width(One(kind, Ripe(1f)));
            float size = LowPolyFruitBuilder.Size(kind);
            Assert.That(full, Is.InRange(size * 0.7f, size * 3.2f), $"{kind}: drawn about {size:0.00} m wide (with its stalk and leaf)");
            // (Flowers and mushrooms change shape as they ripen: compare them at one ripeness.)
            float young = Width(One(kind, Ripe(0.4f, LowPolyFruitBuilder.ChangesShape(kind) ? 0.8f : 0.2f)));
            Assert.That(young, Is.LessThan(full * 0.65f), kind + ": a young fruit is small");
            Assert.That(young, Is.GreaterThan(full * 0.25f), kind + ": but there");
            Assert.That(Width(One(kind, Ripe(0f, 0f))), Is.GreaterThan(0f), kind + ": a fruitlet just set shows");

            // A bigger spot (a well-placed fruit), a bigger fruit.
            var big = new TreeFruitPoint(Spot.Position, Spot.Hang, 1.3f);
            var mesh = new LowPolyFruitMesh();
            LowPolyFruitBuilder.Add(mesh, kind, 0, TreeDetail.High, big, Ripe(), 7, 0);
            Assert.That(Width(mesh), Is.EqualTo(full * 1.3f).Within(full * 0.02f), kind + ": the spot's size");
        }
        Assert.That(LowPolyFruitBuilder.Size(TreeFruit.Coconut), Is.GreaterThan(LowPolyFruitBuilder.Size(TreeFruit.Apple)));
        Assert.That(LowPolyFruitBuilder.Size(TreeFruit.Apple), Is.GreaterThan(LowPolyFruitBuilder.Size(TreeFruit.Raspberry)));
    }

    [Test]
    public void AFruitHangsFromItsSpotWithItsMiddleBelow()
    {
        foreach (TreeFruit kind in Kinds)
        {
            foreach (float growth in new[] { 0.3f, 1f })
            {
                LowPolyFruitMesh mesh = One(kind, Ripe(growth));
                Extent(mesh, out Vector3 min, out Vector3 max);
                Vector3 centre = LowPolyFruitBuilder.FruitCentre(kind, Spot, growth);
                Assert.That(centre.y, Is.LessThan(Spot.Position.y), $"{kind} {growth}: its middle hangs below the spot");
                Assert.That(centre.x, Is.InRange(min.x, max.x), $"{kind} {growth}: its middle is in it");
                Assert.That(centre.y, Is.InRange(min.y, max.y), $"{kind} {growth}");
                Assert.That(centre.z, Is.InRange(min.z, max.z), $"{kind} {growth}");
                float nearest = float.MaxValue;
                foreach (Vector3 v in mesh.Vertices)
                    nearest = Mathf.Min(nearest, Vector3.Distance(v, Spot.Position));
                Assert.That(nearest, Is.LessThan(0.03f), $"{kind} {growth}: its stalk meets the twig at the spot");
            }
            LowPolyFruitBuilder.Body(kind, out float drop, out float radius);
            Assert.That(drop, Is.GreaterThan(0f), kind.ToString());
            Assert.That(radius, Is.GreaterThan(0f), kind.ToString());
        }
    }

    [Test]
    public void AFruitRipensByItsColourAlone()
    {
        foreach (TreeFruit kind in Kinds)
        {
            // A flower or a mushroom keeps its shape from opening to going over (a bud's is its own: see below).
            float early = LowPolyFruitBuilder.ChangesShape(kind) ? 0.65f : 0.1f;
            for (int variety = 0; variety < LowPolyFruitBuilder.Varieties(kind); variety++)
            {
                LowPolyFruitMesh green = One(kind, Ripe(1f, early), variety: variety), ripe = One(kind, Ripe(1f, 0.8f), variety: variety);
                string name = kind + " " + LowPolyFruitBuilder.VarietyName(kind, variety);
                Assert.That(ripe.Vertices, Is.EqualTo(green.Vertices), name + ": the same shape");
                Assert.That(ripe.Uvs, Is.Not.EqualTo(green.Uvs), name + ": other colours");
                FruitRamp skin = LowPolyFruitBuilder.RampOf(kind, variety, FruitPart.Skin);
                bool hasSkin = false;
                foreach (LowPolyFruitMesh mesh in new[] { green, ripe })
                {
                    int column = LowPolyFruitPalette.Column(mesh == green ? early : 0.8f);
                    for (int i = 0; i < mesh.Uvs.Count; i++)
                    {
                        LowPolyFruitPalette.At(mesh.Uvs[i], out FruitRamp ramp, out int c, out int shade);
                        Assert.That(c, Is.EqualTo(column), $"{name}: the ripeness's column");
                        Color32 expected = LowPolyFruitPalette.Color(ramp, c, shade), got = mesh.Colors[i];
                        Assert.That((got.r, got.g, got.b), Is.EqualTo((expected.r, expected.g, expected.b)), name + ": the vertex colour is the palette's under its UV");
                        hasSkin |= ramp == skin;
                    }
                }
                Assert.That(hasSkin, Is.True, $"{name}: its skin is on {skin}");
            }
        }
    }

    [Test]
    public void FlowersAndMushroomsOpenAndGoOverAsTheyRipen()
    {
        foreach (TreeFruit kind in Kinds)
        {
            int stages = LowPolyFruitBuilder.Stages(kind);
            Assert.That(stages, Is.InRange(1, 3), kind.ToString());
            Assert.That(LowPolyFruitBuilder.ChangesShape(kind), Is.EqualTo(stages > 1), kind.ToString());
            LowPolyFruitMesh bud = One(kind, Ripe(1f, 0.3f)), open = One(kind, Ripe(1f, 0.75f)), over = One(kind, Ripe(1f, 0.97f));
            foreach (LowPolyFruitMesh mesh in new[] { bud, open, over })
                Assert.That(mesh.TriangleCount, Is.InRange(5, LowPolyFruitBuilder.TrianglesPerFruit(kind, TreeDetail.High)), kind + ": within its count at every age");
            if (stages == 1)
            {
                Assert.That(bud.Vertices, Is.EqualTo(open.Vertices), kind + ": it only grows and colours");
                Assert.That(over.Vertices, Is.EqualTo(open.Vertices), kind.ToString());
                continue;
            }
            Assert.That(bud.Vertices.SequenceEqualTo(open.Vertices), Is.False, kind + ": the bud opens");
            Assert.That(Width(bud), Is.LessThan(Width(open)), kind + ": a bud (a button) is smaller than the open flower (cap)");
            if (stages == 3)
                Assert.That(over.Vertices.SequenceEqualTo(open.Vertices), Is.False, kind + ": then it goes over");
            else
                Assert.That(over.Vertices, Is.EqualTo(open.Vertices), kind + ": and stays open");
        }
        Assert.That(LowPolyFruitBuilder.ChangesShape(TreeFruit.Apple), Is.False, "an apple only grows and colours");
        Assert.That(LowPolyFruitBuilder.Stages(TreeFruit.Rose), Is.EqualTo(3), "a rose: a bud, a flower, a hip");
        Assert.That(LowPolyFruitBuilder.IsProduce(TreeFruit.Redcurrant), Is.False);
        Assert.That(LowPolyFruitBuilder.IsProduce(TreeFruit.Chamomile), Is.True);
    }

    [Test]
    public void AWindfallLiesOnTheGroundWithoutItsLeaf()
    {
        var ground = new Vector3(2f, 0.4f, -1f);
        foreach (TreeFruit kind in Kinds)
        {
            LowPolyFruitMesh lying = One(kind, new FruitLook(FruitShow.Fallen, 1f, 0.9f, ground));
            Extent(lying, out Vector3 min, out Vector3 max);
            float size = LowPolyFruitBuilder.Size(kind);
            Assert.That(min.y, Is.InRange(ground.y - 0.01f, ground.y + size * 0.15f), kind + ": on the ground, not in it");
            Assert.That(new Vector2((min.x + max.x) * 0.5f - ground.x, (min.z + max.z) * 0.5f - ground.z).magnitude, Is.LessThan(size * 1.5f),
                kind + ": where it fell");
            Assert.That(max.y - min.y, Is.LessThan(size * 1.6f), kind + ": lying down");
            // The leaf stays on the tree.
            for (int index = 0; index < 30; index++)
                Assert.That(One(kind, new FruitLook(FruitShow.Fallen, 1f, 0.9f, ground), index: index).TriangleCount,
                    Is.LessThanOrEqualTo(LowPolyFruitBuilder.TrianglesPerFruit(kind, TreeDetail.High)), kind.ToString());
        }
        int withLeaf = 0;
        for (int index = 0; index < 40; index++)
        {
            int hanging = One(TreeFruit.Apple, Ripe(), index: index).TriangleCount;
            int lying = One(TreeFruit.Apple, new FruitLook(FruitShow.Fallen, 1f, 0.8f, ground), index: index).TriangleCount;
            Assert.That(lying, Is.LessThanOrEqualTo(hanging));
            if (lying < hanging)
                withLeaf++;
        }
        Assert.That(withLeaf, Is.InRange(6, 28), "some apples hang with a leaf (it stays on the tree when they fall)");
    }

    [Test]
    public void AFlowerOpensFromABud()
    {
        foreach (TreeFruit kind in Kinds)
        {
            float bud = Width(One(kind, new FruitLook(FruitShow.Flower, 0f, 0f)));
            float open = Width(One(kind, new FruitLook(FruitShow.Flower, 1f, 0.5f)));
            Assert.That(bud, Is.LessThan(open * 0.8f), kind + ": a closed bud is smaller than the open flower");
            bool petals = false;
            foreach (Vector2 uv in One(kind, new FruitLook(FruitShow.Flower, 1f, 0.5f)).Uvs)
            {
                LowPolyFruitPalette.At(uv, out FruitRamp ramp, out _, out _);
                petals |= ramp == LowPolyFruitBuilder.PetalOf(kind);
            }
            Assert.That(petals, Is.True, kind + ": petals of its own colour");
        }
        Assert.That(LowPolyFruitBuilder.PetalOf(TreeFruit.Cherry), Is.EqualTo(FruitRamp.PetalPink), "cherry blossom is pink");
    }

    [Test]
    public void TheSameSpotGivesTheSameFruit()
    {
        foreach (TreeFruit kind in Kinds)
        {
            LowPolyFruitMesh a = One(kind, Ripe(0.7f, 0.6f), index: 3), b = One(kind, Ripe(0.7f, 0.6f), index: 3);
            Assert.That(a.Vertices, Is.EqualTo(b.Vertices), kind.ToString());
            Assert.That(a.Uvs, Is.EqualTo(b.Uvs), kind.ToString());
            bool turned = false;
            for (int index = 4; index < 8 && !turned; index++)
                turned = !One(kind, Ripe(0.7f, 0.6f), index: index).Vertices.SequenceEqualTo(a.Vertices);
            Assert.That(turned, Is.True, kind + ": the next spots' fruit are turned their own way");
        }

        // Build: every spot as its look says, the same as adding them one by one.
        var spots = new[] { Spot, new TreeFruitPoint(new Vector3(-1f, 2f, 0f), Vector3.down, 0.9f), new TreeFruitPoint(new Vector3(0f, 2.5f, 1f), Vector3.down, 1.1f) };
        var looks = new[] { Ripe(), new FruitLook(FruitShow.Flower, 1f, 0.5f), FruitLook.Nothing };
        var all = new LowPolyFruitMesh();
        LowPolyFruitBuilder.Build(all, TreeFruit.Plum, 0, TreeDetail.Low, spots, looks, 21);
        var oneByOne = new LowPolyFruitMesh();
        for (int i = 0; i < spots.Length; i++)
            LowPolyFruitBuilder.Add(oneByOne, TreeFruit.Plum, 0, TreeDetail.Low, spots[i], looks[i], 21, i);
        Assert.That(all.Vertices, Is.EqualTo(oneByOne.Vertices));
        Assert.That(all.Triangles, Is.EqualTo(oneByOne.Triangles));
    }

    [Test]
    public void ApplesComeRedGreenAndGolden()
    {
        Assert.That(LowPolyFruitBuilder.Varieties(TreeFruit.Apple), Is.EqualTo(3));
        Assert.That(LowPolyFruitBuilder.Varieties(TreeFruit.Pear), Is.EqualTo(1));
        var counts = new int[3];
        for (int seed = 0; seed < 2000; seed++)
        {
            int v = LowPolyFruitBuilder.VarietyOf(TreeFruit.Apple, seed);
            Assert.That(v, Is.InRange(0, 2));
            Assert.That(LowPolyFruitBuilder.VarietyOf(TreeFruit.Apple, seed), Is.EqualTo(v), "the same tree, the same apples");
            counts[v]++;
            Assert.That(LowPolyFruitBuilder.VarietyOf(TreeFruit.Cherry, seed), Is.Zero);
        }
        Assert.That(counts[0], Is.InRange(850, 1150), "about half red");
        Assert.That(counts[1], Is.InRange(380, 620), "a quarter green");
        Assert.That(counts[2], Is.InRange(380, 620), "a quarter golden");
        Assert.That(LowPolyFruitBuilder.RampOf(TreeFruit.Apple, 1, FruitPart.Skin), Is.EqualTo(FruitRamp.AppleGreen));
        Assert.That(LowPolyFruitBuilder.RampOf(TreeFruit.Apple, 2, FruitPart.Blush), Is.EqualTo(FruitRamp.AppleGoldenBlush));
        Assert.That(LowPolyFruitBuilder.VarietyName(TreeFruit.Apple, 2), Is.EqualTo("Golden"));
    }

    [Test]
    public void ThePaletteRunsFromGreenToRotten()
    {
        Color32[] pixels = LowPolyFruitPalette.Pixels();
        Assert.That(pixels.Length, Is.EqualTo(LowPolyFruitPalette.Width * LowPolyFruitPalette.Height));
        Assert.That(LowPolyFruitPalette.Ramps, Is.LessThanOrEqualTo(LowPolyFruitPalette.Rows), "room for every ramp");
        for (int r = 0; r < LowPolyFruitPalette.Ramps; r++)
            for (int c = 0; c < LowPolyFruitPalette.Columns; c++)
                for (int s = 0; s < LowPolyFruitPalette.Shades; s++)
                {
                    var ramp = (FruitRamp)r;
                    Vector2 uv = LowPolyFruitPalette.Uv(ramp, c, s);
                    LowPolyFruitPalette.At(uv, out FruitRamp rr, out int cc, out int ss);
                    Assert.That((rr, cc, ss), Is.EqualTo((ramp, c, s)), "a UV finds its colour again");
                    int x = (int)(uv.x * LowPolyFruitPalette.Width), y = (int)(uv.y * LowPolyFruitPalette.Height);
                    Color32 pixel = pixels[y * LowPolyFruitPalette.Width + x], colour = LowPolyFruitPalette.Color(ramp, c, s);
                    Assert.That((pixel.r, pixel.g, pixel.b), Is.EqualTo((colour.r, colour.g, colour.b)), $"{ramp} {c} {s}: the texture holds the colour");
                }

        float Luminance(Color32 c) => 0.299f * c.r + 0.587f * c.g + 0.114f * c.b;
        for (FruitRamp ramp = FruitRamp.AppleRed; ramp <= FruitRamp.Redcurrant; ramp++)
        {
            Color32 young = LowPolyFruitPalette.Color(ramp, 0, 2), ripe = LowPolyFruitPalette.Color(ramp, LowPolyFruitPalette.Column(0.8f), 2);
            Color32 rotten = LowPolyFruitPalette.Color(ramp, LowPolyFruitPalette.Columns - 1, 2);
            Assert.That(young.g, Is.GreaterThan(young.r), ramp + ": a fruit starts green");
            Assert.That(young.g, Is.GreaterThan(young.b), ramp.ToString());
            Assert.That(Luminance(rotten), Is.LessThan(Luminance(ripe)), ramp + ": rotten is darker than ripe");
            Assert.That(Luminance(LowPolyFruitPalette.Color(ramp, 10, 3)), Is.GreaterThan(Luminance(LowPolyFruitPalette.Color(ramp, 10, 0))), ramp + ": lit tops, dark undersides");
        }
        Color32 redApple = LowPolyFruitPalette.Color(FruitRamp.AppleRed, LowPolyFruitPalette.Column(0.8f), 2);
        Assert.That(redApple.r, Is.GreaterThan(redApple.g * 2), "a ripe red apple is red");
        Color32 orange = LowPolyFruitPalette.Color(FruitRamp.Orange, LowPolyFruitPalette.Column(0.85f), 2);
        Assert.That(orange.r, Is.GreaterThan(orange.g), "a ripe orange is orange");
        Assert.That(orange.g, Is.GreaterThan(orange.b * 2));
    }
}

internal static class FruitTestLists
{
    public static bool SequenceEqualTo(this List<Vector3> a, List<Vector3> b)
    {
        if (a.Count != b.Count)
            return false;
        for (int i = 0; i < a.Count; i++)
            if (a[i] != b[i])
                return false;
        return true;
    }
}
#endif
