#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// The fruit of the fruit trees and berry bushes (<see cref="LowPolyFruitBuilder"/>, <see cref="LowPolyFruitPalette"/>):
/// every fruit and flower is built at every detail, facing out, about its drawn size; it grows by getting bigger and ripens
/// by its colour alone (its UVs move along its ramp, its shape stays); a windfall lies on the ground without its leaf; the
/// same spot gives the same fruit every time; apples come red, green and golden; the palette's UVs, colours and ramps
/// agree; tree and bush fruit have a smooth skin that mirrors the sun; and each is there on its own, as an item.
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

    /// <summary>The fruit of trees and bushes have a smooth skin; flowers and what small plants bear are flat shaded.</summary>
    private static bool IsSmooth(TreeFruit kind, FruitShow show) => LowPolyFruitBuilder.IsTreeFruit(kind) && show != FruitShow.Flower;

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
                    bool smooth = IsSmooth(kind, look.Show);
                    if (smooth)
                        Assert.That(mesh.Vertices.Count, Is.LessThanOrEqualTo(mesh.TriangleCount * 3), name + ": its faces share their points");
                    else
                        Assert.That(mesh.Vertices.Count, Is.EqualTo(mesh.TriangleCount * 3), name + ": flat shaded, three corners a facet");
                    Assert.That(mesh.Normals.Count, Is.EqualTo(mesh.Vertices.Count));
                    Assert.That(mesh.Uvs.Count, Is.EqualTo(mesh.Vertices.Count));
                    Assert.That(mesh.Colors.Count, Is.EqualTo(mesh.Vertices.Count));
                    for (int t = 0; t < mesh.TriangleCount; t++)
                    {
                        Vector3 a = mesh.Vertices[mesh.Triangles[t * 3]], b = mesh.Vertices[mesh.Triangles[t * 3 + 1]], c = mesh.Vertices[mesh.Triangles[t * 3 + 2]];
                        Vector3 face = Vector3.Cross(b - a, c - a);
                        Assert.That(face.magnitude, Is.GreaterThan(1e-9f), $"{name} facet {t}: not degenerate");
                        float front = 0f;
                        for (int k = 0; k < 3; k++)
                        {
                            Vector3 n = mesh.Normals[mesh.Triangles[t * 3 + k]];
                            Assert.That(n.magnitude, Is.EqualTo(1f).Within(1e-3f), $"{name} facet {t}");
                            front += Vector3.Dot(n, face) / face.magnitude / 3f;
                        }
                        Assert.That(front, Is.GreaterThan(smooth ? 0.2f : 0.99f), $"{name} facet {t}: its normal is its face's (the front is drawn)");
                    }
                }
                int per = LowPolyFruitBuilder.TrianglesPerFruit(kind, detail);
                Assert.That(per, Is.GreaterThanOrEqualTo(coarser), $"{kind} {detail}: no coarser than the detail below");
                coarser = per;
            }
            Assert.That(LowPolyFruitBuilder.TrianglesPerFruit(kind, TreeDetail.Ultra), Is.GreaterThan(LowPolyFruitBuilder.TrianglesPerFruit(kind, TreeDetail.Low)),
                kind + ": rounder at Ultra than at Low");
        }
        LowPolyFruitMesh apple = One(TreeFruit.Apple, Ripe());
        Assert.That(apple.Vertices.Count, Is.LessThan(apple.TriangleCount * 2), "an apple is round: its faces share their points");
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
        Color32[] palette = LowPolyFruitPalette.Pixels();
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
                        hasSkin |= ramp == skin;
                        Color32 got = mesh.Colors[i];
                        if (LowPolyFruitPalette.IsSkin(ramp))
                        {
                            // A smooth skin runs from colour to colour: a little riper where the sun reached it.
                            Assert.That(c, Is.InRange(column - 6, column + 6), $"{name}: about the ripeness's column");
                            Color32 there = Smoothly(palette, mesh.Uvs[i]);
                            Assert.That(Mathf.Max(Mathf.Abs(got.r - there.r), Mathf.Max(Mathf.Abs(got.g - there.g), Mathf.Abs(got.b - there.b))), Is.LessThanOrEqualTo(16),
                                name + ": the vertex colour is the palette's under its UV");
                            continue;
                        }
                        Assert.That(c, Is.EqualTo(column), $"{name}: the ripeness's column");
                        Color32 expected = LowPolyFruitPalette.Color(ramp, c, shade);
                        Assert.That((got.r, got.g, got.b), Is.EqualTo((expected.r, expected.g, expected.b)), name + ": the vertex colour is the palette's under its UV");
                    }
                }
                Assert.That(hasSkin, Is.True, $"{name}: its skin is on {skin}");
            }
        }
    }

    /// <summary>A colour of the palette as a texture that is filtered shows it: mixed of the four pixels round the point.</summary>
    private static Color32 Smoothly(Color32[] pixels, Vector2 uv)
    {
        float x = uv.x * LowPolyFruitPalette.Width - 0.5f, y = uv.y * LowPolyFruitPalette.Height - 0.5f;
        int x0 = Mathf.FloorToInt(x), y0 = Mathf.FloorToInt(y);
        Color At(int px, int py) => pixels[Mathf.Clamp(py, 0, LowPolyFruitPalette.Height - 1) * LowPolyFruitPalette.Width + Mathf.Clamp(px, 0, LowPolyFruitPalette.Width - 1)];
        return Color.Lerp(Color.Lerp(At(x0, y0), At(x0 + 1, y0), x - x0), Color.Lerp(At(x0, y0 + 1), At(x0 + 1, y0 + 1), x - x0), y - y0);
    }

    [Test]
    public void AFruitsSkinMirrorsTheSunAndItsLeavesDoNot()
    {
        foreach (TreeFruit kind in Kinds)
        {
            if (!LowPolyFruitBuilder.IsTreeFruit(kind))
                continue;
            LowPolyFruitMesh mesh = One(kind, Ripe());
            float skin = 0f, plain = 0f;
            for (int t = 0; t < mesh.Triangles.Count; t += 3)
            {
                int a = mesh.Triangles[t], b = mesh.Triangles[t + 1], c = mesh.Triangles[t + 2];
                float area = Vector3.Cross(mesh.Vertices[b] - mesh.Vertices[a], mesh.Vertices[c] - mesh.Vertices[a]).magnitude;
                LowPolyFruitPalette.At(mesh.Uvs[a], out FruitRamp ramp, out _, out _);
                bool shines = mesh.Colors[a].a == LowPolyFruitMesh.Skin || mesh.Colors[a].a == LowPolyFruitMesh.CutSkin;
                if (ramp == FruitRamp.Stem || ramp == FruitRamp.Leaf)
                    Assert.That(shines, Is.False, kind + ": no light mirrored by a stalk or a leaf");
                if (shines)
                    skin += area;
                else
                    plain += area;
            }
            Assert.That(skin, Is.GreaterThan(plain), kind + ": most of a fruit is its skin");
        }
    }

    [Test]
    public void EveryFruitIsThereOnItsOwnAsAnItem()
    {
        foreach (TreeFruit kind in Kinds)
        {
            for (int variety = 0; variety < LowPolyFruitBuilder.Varieties(kind); variety++)
            {
                string name = kind + " " + LowPolyFruitBuilder.VarietyName(kind, variety);
                var mesh = new LowPolyFruitMesh();
                LowPolyFruitBuilder.BuildItem(mesh, kind, variety);
                Assert.That(mesh.TriangleCount, Is.InRange(5, 12000), name);
                Extent(mesh, out Vector3 min, out Vector3 max);
                Assert.That(min.y, Is.EqualTo(0f).Within(1e-3f), name + ": it stands on the ground");
                if (LowPolyFruitBuilder.IsTreeFruit(kind))
                {
                    float skin = float.MaxValue;
                    for (int i = 0; i < mesh.Vertices.Count; i++)
                        if (mesh.Colors[i].a > 0)
                            skin = Mathf.Min(skin, mesh.Vertices[i].y);
                    Assert.That(skin, Is.EqualTo(0f).Within(1e-3f), name + ": the fruit itself, not held up by its leaf");
                    var picture = new LowPolyFruitMesh();
                    LowPolyFruitBuilder.BuildItem(picture, kind, variety, onGround: false);
                    Assert.That(picture.Triangles, Is.EqualTo(mesh.Triangles), name + ": the same fruit for its picture");
                }
                Assert.That(new Vector2(min.x + max.x, min.z + max.z).magnitude, Is.LessThan(0.02f), name + ": over its pivot");
                Assert.That(Width(mesh), Is.InRange(0.03f, 0.6f), name + ": as large as a fruit");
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
        Assert.That(LowPolyFruitBuilder.RampOf(TreeFruit.Apple, 0, FruitPart.Skin), Is.EqualTo(FruitRamp.SkinAppleRed));
        Assert.That(LowPolyFruitBuilder.RampOf(TreeFruit.Apple, 1, FruitPart.Skin), Is.EqualTo(FruitRamp.SkinAppleGreen));
        Assert.That(LowPolyFruitBuilder.RampOf(TreeFruit.Apple, 2, FruitPart.Skin), Is.EqualTo(FruitRamp.SkinAppleGolden));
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
        var ramps = new List<FruitRamp>();
        for (FruitRamp ramp = FruitRamp.AppleRed; ramp <= FruitRamp.Redcurrant; ramp++)
            ramps.Add(ramp);
        for (FruitRamp ramp = FruitRamp.SkinAppleRed; ramp <= FruitRamp.SkinRedcurrant; ramp++)
            ramps.Add(ramp);
        foreach (FruitRamp ramp in ramps)
        {
            Color32 young = LowPolyFruitPalette.Color(ramp, 0, 2), ripe = LowPolyFruitPalette.Color(ramp, LowPolyFruitPalette.Column(0.8f), 2);
            Color32 rotten = LowPolyFruitPalette.Color(ramp, LowPolyFruitPalette.Columns - 1, 2);
            Assert.That(young.g, Is.GreaterThan(young.r), ramp + ": a fruit starts green");
            Assert.That(young.g, Is.GreaterThan(young.b), ramp.ToString());
            Assert.That(Luminance(rotten), Is.LessThan(Luminance(ripe)), ramp + ": rotten is darker than ripe");
            Assert.That(Luminance(LowPolyFruitPalette.Color(ramp, 10, 3)), Is.GreaterThan(Luminance(LowPolyFruitPalette.Color(ramp, 10, 0))), ramp + ": lit tops, dark undersides");
        }
        // (A smooth skin is reddest where the sun reached it: its first shade.)
        foreach ((FruitRamp red, int side) in new[] { (FruitRamp.AppleRed, 2), (FruitRamp.SkinAppleRed, 0) })
        {
            Color32 redApple = LowPolyFruitPalette.Color(red, LowPolyFruitPalette.Column(0.8f), side);
            Assert.That(redApple.r, Is.GreaterThan(redApple.g * 2), "a ripe red apple is red");
        }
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
