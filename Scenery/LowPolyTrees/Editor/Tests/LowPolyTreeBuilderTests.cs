#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// LowPolyTreeBuilder (pure C#): every species in every foliage it comes in, at every detail, builds a valid
/// flat-shaded mesh whose shells are all closed and face outwards (so the mesh is an exact collider for what is drawn),
/// that stands on the ground at its pivot, has a plausible size and triangle count, takes its colours from the palette,
/// is shaded darker where it is hidden, snowy only where snow can fall and glowing only in glowing foliage (and where a
/// magical plant glows of itself), and is deterministic - the same shape in every foliage, the same tree at every
/// detail. The fruit trees and berry bushes also give the spots their fruit hangs from, the same in every foliage and
/// at every detail; so do the small plants (herbs, flowers, mushrooms, vegetables) for their produce, with rules of
/// their own where a plant is not a tree: finer facets, no wood needed, produce facing up or on the ground, and nothing
/// of its own at all where the produce is the whole plant (a mushroom, a row of roots).
/// </summary>
public class LowPolyTreeBuilderTests
{
    private static readonly Dictionary<(TreeSpecies, TreeFoliage, int, TreeDetail), LowPolyTreeMeshData> Built =
        new Dictionary<(TreeSpecies, TreeFoliage, int, TreeDetail), LowPolyTreeMeshData>();

    /// <summary>
    /// Three variants of every species in every foliage at High detail (the default), one at Low detail, and one of
    /// every species at Ultra detail (green: the shape is the same in every foliage).
    /// </summary>
    private static IEnumerable<TestCaseData> AllTrees()
    {
        foreach ((TreeSpecies species, TreeFoliage foliage) in LowPolyTreeCatalog.Pairs())
        {
            for (int variant = 0; variant < 3; variant++)
                yield return new TestCaseData(species, foliage, variant, TreeDetail.High).SetName($"{species}_{foliage}_{variant}");
            yield return new TestCaseData(species, foliage, 0, TreeDetail.Low).SetName($"{species}_{foliage}_0_Low");
            if (foliage == TreeFoliage.Green)
                yield return new TestCaseData(species, foliage, 0, TreeDetail.Ultra).SetName($"{species}_{foliage}_0_Ultra");
        }
    }

    /// <summary>A tree of the default set (built once, shared by the tests).</summary>
    private static LowPolyTreeMeshData Build(TreeSpecies species, TreeFoliage foliage, int variant, TreeDetail detail = TreeDetail.High)
    {
        if (!Built.TryGetValue((species, foliage, variant, detail), out LowPolyTreeMeshData data))
            Built[(species, foliage, variant, detail)] = data = LowPolyTreeBuilder.Build(species, foliage, LowPolyTreeNames.VariantSeed(1, species, variant), detail);
        return data;
    }

    /// <summary>The trees with no leaves at all: wood only (a dead tree, and any tree bare or in winter).</summary>
    private static bool Leafless(TreeSpecies species, TreeFoliage foliage) => species == TreeSpecies.DeadTree || !LowPolyTreeCatalog.HasLeaves(foliage);

    [TestCaseSource(nameof(AllTrees))]
    public void BuildsAValidFlatShadedMesh(TreeSpecies species, TreeFoliage foliage, int variant, TreeDetail detail)
    {
        LowPolyTreeMeshData d = Build(species, foliage, variant, detail);
        Assert.That(d.Detail, Is.EqualTo(detail));
        if (LowPolyTreeCatalog.IsAllProduce(species))
        {
            // A mushroom (a tuft of them, or one alone) or a row of roots is all produce: nothing of its own to draw,
            // only the spots its produce grows at.
            Assert.That(d.Vertices, Is.Empty, "all produce: no mesh of its own");
            Assert.That(d.Normals, Is.Empty);
            Assert.That(d.Uvs, Is.Empty);
            Assert.That(d.Colors, Is.Empty);
            Assert.That(d.Triangles, Is.Empty);
            Assert.That(d.ShellStarts, Is.Empty);
            Assert.That(d.WoodTriangleCount, Is.EqualTo(0));
            Assert.That(d.FruitPoints, Is.Not.Empty, "its produce is all there is of it");
            return;
        }
        int count = d.Vertices.Length;
        Assert.That(count, Is.GreaterThan(0));
        Assert.That(d.Normals.Length, Is.EqualTo(count));
        Assert.That(d.Uvs.Length, Is.EqualTo(count));
        Assert.That(d.Colors.Length, Is.EqualTo(count));
        Assert.That(d.Triangles.Length % 3, Is.EqualTo(0));
        Assert.That(d.Triangles.Length, Is.EqualTo(count), "flat shading: three vertices of its own per triangle");
        if (detail != TreeDetail.Ultra)
            Assert.That(count, Is.LessThan(65536), "fits a 16-bit index buffer (only Ultra trees may need 32-bit indices)");
        // A small plant may be all leaves (a fern, a water lily, a lettuce's outer leaves) or all stalk (a bare one), and a
        // dead stalk is one shell.
        bool small = LowPolyTreeCatalog.IsSmallPlant(species);
        if (Leafless(species, foliage))
            Assert.That(d.WoodTriangleCount, Is.EqualTo(d.TriangleCount), "wood only");
        else if (small)
            Assert.That(d.WoodTriangleCount, Is.InRange(0, d.TriangleCount), "stalks first, then leaves");
        else
            Assert.That(d.WoodTriangleCount, Is.GreaterThan(0).And.LessThan(d.TriangleCount), "wood first, then leaves");
        Assert.That(d.ShellStarts.Length, Is.GreaterThan(small ? 0 : 1));
        Assert.That(d.ShellStarts[0], Is.EqualTo(0));
        // A herb's stalk is a couple of millimetres thick, so its facets are much smaller than a tree's.
        float smallest = small ? 5e-7f : 1e-5f;

        for (int t = 0; t < d.TriangleCount; t++)
        {
            int a = d.Triangles[t * 3], b = d.Triangles[t * 3 + 1], c = d.Triangles[t * 3 + 2];
            Assert.That(a, Is.InRange(0, count - 1));
            Vector3 cross = Vector3.Cross(d.Vertices[b] - d.Vertices[a], d.Vertices[c] - d.Vertices[a]);
            Assert.That(cross.magnitude, Is.GreaterThan(smallest), $"triangle {t} has an area (at least 5 mm², a quarter of one on a small plant, so its direction is well defined)");
            Vector3 n = d.Normals[a];
            Assert.That(n.magnitude, Is.EqualTo(1f).Within(1e-3f));
            // (Divided out here: Unity's normalized gives zero for a vector under 1e-5 long, as a small plant's facets' are.)
            Assert.That(Vector3.Dot(n, cross / cross.magnitude), Is.GreaterThan(0.999f), $"triangle {t}: the normal is the face's (clockwise winding)");
            Assert.That(d.Normals[b], Is.EqualTo(n));
            Assert.That(d.Normals[c], Is.EqualTo(n));
        }
    }

    [TestCaseSource(nameof(AllTrees))]
    public void EveryShellIsClosedAndFacesOutwards(TreeSpecies species, TreeFoliage foliage, int variant, TreeDetail detail)
    {
        LowPolyTreeMeshData d = Build(species, foliage, variant, detail);
        for (int s = 0; s < d.ShellStarts.Length; s++)
        {
            int first = d.ShellStarts[s];
            int end = s + 1 < d.ShellStarts.Length ? d.ShellStarts[s + 1] : d.TriangleCount;
            Assert.That(end, Is.GreaterThan(first), $"shell {s} has faces");

            // Closed and consistently wound: once corners at the same place are merged, every directed edge a -> b
            // is matched by an edge b -> a of a neighbouring face.
            var corners = new Dictionary<(long, long, long), int>();
            var edges = new Dictionary<(int, int), int>();
            double volume = 0;
            for (int t = first; t < end; t++)
            {
                var id = new int[3];
                for (int k = 0; k < 3; k++)
                {
                    Vector3 v = d.Vertices[d.Triangles[t * 3 + k]];
                    var key = ((long)Math.Round(v.x * 1e4), (long)Math.Round(v.y * 1e4), (long)Math.Round(v.z * 1e4));
                    if (!corners.TryGetValue(key, out id[k]))
                        corners[key] = id[k] = corners.Count;
                }
                for (int k = 0; k < 3; k++)
                {
                    var edge = (id[k], id[(k + 1) % 3]);
                    edges[edge] = edges.TryGetValue(edge, out int n) ? n + 1 : 1;
                }
                Vector3 a = d.Vertices[d.Triangles[t * 3]], b = d.Vertices[d.Triangles[t * 3 + 1]], c = d.Vertices[d.Triangles[t * 3 + 2]];
                volume += Vector3.Dot(a, Vector3.Cross(b, c)) / 6.0;
            }
            foreach (KeyValuePair<(int, int), int> edge in edges)
            {
                if (edge.Key.Item1 == edge.Key.Item2)
                    continue;
                edges.TryGetValue((edge.Key.Item2, edge.Key.Item1), out int back);
                Assert.That(back, Is.EqualTo(edge.Value), $"shell {s} ({species}) is open or turned inside out at an edge");
            }
            // With Unity's winding the faces of a closed shell that face out enclose a positive volume.
            Assert.That(volume, Is.GreaterThan(0), $"shell {s} ({species}) faces outwards");
        }
    }

    [TestCaseSource(nameof(AllTrees))]
    public void TheCollisionMeshesAreExactlyTheWoodAndTheLeaves(TreeSpecies species, TreeFoliage foliage, int variant, TreeDetail detail)
    {
        LowPolyTreeMeshData d = Build(species, foliage, variant, detail);
        foreach (TreePart part in new[] { TreePart.Wood, TreePart.Leaves })
        {
            d.PartGeometry(part, out Vector3[] vertices, out int[] triangles);
            int first = part == TreePart.Wood ? 0 : d.WoodTriangleCount;
            Assert.That(triangles.Length, Is.EqualTo(d.TriangleCountOf(part) * 3), $"{part}: every drawn triangle of the part, no other");

            // Triangle for triangle the drawn part: the same corners, in the same order (so the same winding).
            for (int k = 0; k < triangles.Length; k++)
            {
                Vector3 a = vertices[triangles[k]], b = d.Vertices[d.Triangles[first * 3 + k]];
                if (a.x != b.x || a.y != b.y || a.z != b.z)
                    Assert.Fail($"{part}: corner {k % 3} of triangle {k / 3} is at {a}, the drawn one at {b}");
            }

            // Each corner once, shared by the triangles that meet there.
            var seen = new HashSet<(float, float, float)>();
            foreach (Vector3 v in vertices)
                Assert.That(seen.Add((v.x, v.y, v.z)), Is.True, $"{part}: a corner is repeated");
            if (triangles.Length > 0)
                Assert.That(vertices.Length, Is.LessThan(triangles.Length / 2), $"{part}: corners shared");

            // Closed, with no crack to slip through: every edge one way is matched by the same edge the other way.
            var edges = new Dictionary<(int, int), int>();
            for (int t = 0; t < triangles.Length; t += 3)
                for (int k = 0; k < 3; k++)
                {
                    var edge = (triangles[t + k], triangles[t + (k + 1) % 3]);
                    edges[edge] = edges.TryGetValue(edge, out int n) ? n + 1 : 1;
                }
            foreach (KeyValuePair<(int, int), int> edge in edges)
            {
                edges.TryGetValue((edge.Key.Item2, edge.Key.Item1), out int back);
                if (back != edge.Value)
                    Assert.Fail($"{part} ({species}): the edge {vertices[edge.Key.Item1]} - {vertices[edge.Key.Item2]} is used {edge.Value} time(s) " +
                                $"one way and {back} the other: the collider has a crack there");
            }
        }
        // A small plant is walked through: it has a trigger box, not these (and a fern or water lily has no wood).
        if (!LowPolyTreeCatalog.IsSmallPlant(species))
            Assert.That(d.TriangleCountOf(TreePart.Wood), Is.GreaterThan(0), "every tree has wood to collide with");
    }

    [TestCaseSource(nameof(AllTrees))]
    public void StandsOnTheGroundAtItsPivot(TreeSpecies species, TreeFoliage foliage, int variant, TreeDetail detail)
    {
        LowPolyTreeMeshData d = Build(species, foliage, variant, detail);
        if (LowPolyTreeCatalog.IsAllProduce(species))
        {
            // All produce: the mushrooms stand on the ground round the pivot (the roots in it, just under).
            Vector3 middle = Vector3.zero;
            foreach (TreeFruitPoint p in d.FruitPoints)
            {
                Assert.That(p.Position.y, Is.InRange(-0.02f, 0.001f), "on the ground, or just in it");
                Assert.That(p.Hang.y, Is.GreaterThan(0.5f), "standing up");
                middle += p.Position / d.FruitPoints.Length;
            }
            Assert.That(new Vector2(middle.x, middle.z).magnitude, Is.LessThan(0.15f), "round the pivot");
            return;
        }
        Assert.That(d.Min.y, Is.EqualTo(0f).Within(1e-4f), "the lowest point is the ground (y = 0)");
        float height = d.Max.y - d.Min.y;

        // The foot of the trunk is round the pivot: the wood touching the ground is centred on it (on a small plant,
        // whatever touches the ground: a fern's fronds, a water lily's pads).
        Vector3 sum = Vector3.zero;
        int feet = 0;
        for (int t = 0, standing = LowPolyTreeCatalog.IsSmallPlant(species) ? d.TriangleCount : d.WoodTriangleCount; t < standing; t++)
            for (int k = 0; k < 3; k++)
            {
                Vector3 v = d.Vertices[d.Triangles[t * 3 + k]];
                if (v.y < 0.05f * height)
                {
                    sum += v;
                    feet++;
                }
            }
        Assert.That(feet, Is.GreaterThan(0), "wood (a small plant's stalks or leaves) touches the ground");
        Vector3 foot = sum / feet;
        Assert.That(new Vector2(foot.x, foot.z).magnitude, Is.LessThan(0.6f), "the trunk's foot is at the pivot");
    }

    [TestCase(TreeSpecies.Oak, 5f, 8.5f, 2.5f, 2000, 9000, 18500)]
    [TestCase(TreeSpecies.AncientOak, 9f, 16f, 6f, 3000, 18000, 36000)]
    [TestCase(TreeSpecies.Maple, 7f, 10.5f, 3f, 2200, 11000, 24000)]
    [TestCase(TreeSpecies.Birch, 7.5f, 10.5f, 2f, 2200, 10000, 24000)]
    [TestCase(TreeSpecies.Willow, 4.5f, 8f, 4f, 2400, 10000, 18500)]
    [TestCase(TreeSpecies.Acacia, 5f, 8.5f, 5f, 2400, 13500, 29000)]
    [TestCase(TreeSpecies.JungleTree, 10.5f, 16f, 5f, 2600, 14000, 29000)]
    [TestCase(TreeSpecies.Pine, 7.5f, 11.5f, 3f, 1400, 4200, 9000)]
    [TestCase(TreeSpecies.Fir, 9f, 14f, 2f, 1600, 4200, 8500)]
    [TestCase(TreeSpecies.Cypress, 7.5f, 12f, 1.2f, 1600, 8500, 18000)]
    [TestCase(TreeSpecies.Palm, 6.5f, 10f, 4f, 2600, 6000, 10000)]
    [TestCase(TreeSpecies.DeadTree, 4.5f, 9f, 1f, 1400, 5500, 10500)]
    [TestCase(TreeSpecies.Cactus, 3f, 6.5f, 0.5f, 1800, 6500, 16000)]
    [TestCase(TreeSpecies.Bush, 0.8f, 2f, 1f, 1000, 3600, 8000)]
    [TestCase(TreeSpecies.Stump, 0.35f, 1.2f, 0.6f, 800, 2600, 3400)]
    [TestCase(TreeSpecies.FallenLog, 0.4f, 1.3f, 2f, 1000, 3800, 5000)]
    [TestCase(TreeSpecies.Bamboo, 5f, 8f, 3.5f, 5500, 16000, 30000)]
    [TestCase(TreeSpecies.MushroomCluster, 0.4f, 1f, 0.9f, 3000, 7500, 14500)]
    [TestCase(TreeSpecies.GiantMushroom, 5.5f, 9.5f, 4.5f, 3200, 8000, 15500)]
    [TestCase(TreeSpecies.MushroomTree, 7f, 11f, 6.5f, 4500, 11500, 22500)]
    [TestCase(TreeSpecies.Redwood, 28f, 36f, 11f, 3400, 20500, 45000)]
    [TestCase(TreeSpecies.WorldTree, 19f, 26f, 22f, 5000, 21000, 50000)]
    [TestCase(TreeSpecies.GoldenWillow, 6.3f, 9f, 4.5f, 4600, 19500, 36000)]
    [TestCase(TreeSpecies.GiantMorel, 4f, 6f, 2.1f, 900, 4400, 9000)]
    [TestCase(TreeSpecies.InkCap, 4.2f, 6f, 2.2f, 2600, 6400, 11800)]
    [TestCase(TreeSpecies.FunnelMushroom, 3.8f, 5.4f, 3.6f, 1400, 4100, 8200)]
    [TestCase(TreeSpecies.CoralFungus, 2.7f, 3.8f, 2.4f, 2500, 7500, 14800)]
    [TestCase(TreeSpecies.TieredMushroom, 5.8f, 8.6f, 3.5f, 1150, 4000, 8500)]
    [TestCase(TreeSpecies.CubeTree, 5.8f, 8f, 4.3f, 400, 1750, 4100)]
    [TestCase(TreeSpecies.PyramidTree, 5.6f, 8.9f, 2.7f, 260, 780, 1700)]
    [TestCase(TreeSpecies.ColumnTree, 7.4f, 10.4f, 2.1f, 420, 1000, 2500)]
    [TestCase(TreeSpecies.CloudTree, 4.5f, 6.4f, 4.4f, 1100, 2600, 6600)]
    [TestCase(TreeSpecies.CrystalTree, 4.5f, 6.5f, 2.8f, 3900, 10500, 20000)]
    [TestCase(TreeSpecies.AppleTree, 3.3f, 4.8f, 4.3f, 3300, 12000, 25500)]
    [TestCase(TreeSpecies.PearTree, 5.1f, 6.8f, 4f, 3800, 14000, 29000)]
    [TestCase(TreeSpecies.CherryTree, 4.1f, 5.7f, 5.4f, 3500, 14000, 28000)]
    [TestCase(TreeSpecies.PlumTree, 3.3f, 4.5f, 4.1f, 3900, 14500, 30500)]
    [TestCase(TreeSpecies.PeachTree, 2.8f, 3.7f, 4.3f, 3100, 11800, 24500)]
    [TestCase(TreeSpecies.OrangeTree, 3.3f, 4.6f, 4f, 3200, 13300, 27000)]
    [TestCase(TreeSpecies.LemonTree, 2.9f, 4.1f, 3.6f, 2900, 11300, 24000)]
    [TestCase(TreeSpecies.CoconutPalm, 7.5f, 11f, 6.3f, 2200, 5000, 8000)]
    [TestCase(TreeSpecies.BlueberryBush, 0.85f, 1.35f, 1.25f, 1750, 7000, 14800)]
    [TestCase(TreeSpecies.RaspberryBush, 1.15f, 1.75f, 1.05f, 2400, 9900, 21000)]
    [TestCase(TreeSpecies.BlackberryBush, 1.3f, 1.75f, 2.15f, 2100, 8700, 18500)]
    [TestCase(TreeSpecies.RedcurrantBush, 1.1f, 1.55f, 1.25f, 1950, 8000, 17200)]
    [TestCase(TreeSpecies.MoonfruitTree, 4f, 5.6f, 3.5f, 3000, 11000, 22000)]
    [TestCase(TreeSpecies.EmberfruitTree, 3.4f, 4.7f, 4f, 3300, 12500, 25000)]
    [TestCase(TreeSpecies.StarfruitTree, 4.6f, 6.2f, 3.7f, 3700, 14000, 28500)]
    [TestCase(TreeSpecies.GemfruitTree, 3.2f, 4.7f, 4.3f, 3200, 12000, 25000)]
    [TestCase(TreeSpecies.FrostberryBush, 1f, 1.5f, 1.5f, 1800, 7000, 15000)]
    [TestCase(TreeSpecies.GlowberryBush, 0.95f, 1.35f, 1.3f, 1750, 7000, 15000)]
    public void HasAPlausibleSizeAndTriangleCount(TreeSpecies species, float minHeight, float maxHeight, float minWidth, int maxLow, int maxHigh, int maxUltra)
    {
        for (int variant = 0; variant < 8; variant++)
        {
            foreach (TreeDetail detail in new[] { TreeDetail.Low, TreeDetail.High, TreeDetail.Ultra })
            {
                LowPolyTreeMeshData d = LowPolyTreeBuilder.Build(species, TreeFoliage.Green, LowPolyTreeNames.VariantSeed(1, species, variant), detail);
                Vector3 size = d.Max - d.Min;
                Assert.That(size.y, Is.InRange(minHeight, maxHeight), $"variant {variant} {detail} height");
                Assert.That(Mathf.Max(size.x, size.z), Is.GreaterThanOrEqualTo(minWidth), $"variant {variant} {detail} width");
                Assert.That(d.TriangleCount, Is.LessThanOrEqualTo(detail == TreeDetail.Low ? maxLow : detail == TreeDetail.High ? maxHigh : maxUltra),
                    $"variant {variant} {detail} triangles");
            }
        }
    }

    [Test]
    public void SmallPlantsAreSmallAndLight()
    {
        // Herbs, flowers, mushrooms and vegetables: from a lone mushroom a few centimetres high (all produce, with
        // nothing of its own: measured round its produce, where it grows) to corn and reeds taller than a person,
        // never as heavy as a tree.
        int plants = 0;
        foreach (TreeSpecies species in LowPolyTreeCatalog.Species)
        {
            if (!LowPolyTreeCatalog.IsSmallPlant(species))
                continue;
            plants++;
            for (int variant = 0; variant < 8; variant++)
            {
                foreach (TreeDetail detail in new[] { TreeDetail.Low, TreeDetail.High, TreeDetail.Ultra })
                {
                    LowPolyTreeMeshData d = LowPolyTreeBuilder.Build(species, TreeFoliage.Green, LowPolyTreeNames.VariantSeed(1, species, variant), detail);
                    bool allProduce = LowPolyTreeCatalog.IsAllProduce(species);
                    Vector3 size = allProduce ? ProduceSize(d, LowPolyTreeCatalog.Fruit(species)) : d.Max - d.Min;
                    string name = $"{species} variant {variant} {detail}";
                    Assert.That(size.y, Is.InRange(0.03f, 2.6f), $"{name}: height");
                    Assert.That(Mathf.Max(size.x, size.z), Is.InRange(allProduce ? 0.03f : 0.15f, 2.8f), $"{name}: width");
                    Assert.That(d.TriangleCount, Is.LessThanOrEqualTo(detail == TreeDetail.Low ? 3600 : detail == TreeDetail.High ? 6000 : 10000), $"{name}: triangles");
                    // Ferns, grass, reeds and water lilies fill the ground: nothing to pick.
                    if (LowPolyTreeCatalog.BearsFruit(species))
                        Assert.That(d.FruitPoints, Is.Not.Empty, $"{name}: something to pick");
                    else
                        Assert.That(d.FruitPoints, Is.Empty, $"{name}: nothing to pick");
                }
            }
        }
        Assert.That(plants, Is.GreaterThanOrEqualTo(40), "the nature pack's herbs, flowers, mushrooms and vegetables");
    }

    [Test]
    public void TheDetailChangesTheFacetsNotTheTree()
    {
        foreach (TreeSpecies species in LowPolyTreeCatalog.Species)
        {
            for (int variant = 0; variant < 3; variant++)
            {
                int seed = LowPolyTreeNames.VariantSeed(1, species, variant);
                LowPolyTreeMeshData low = LowPolyTreeBuilder.Build(species, TreeFoliage.Green, seed, TreeDetail.Low);
                LowPolyTreeMeshData high = LowPolyTreeBuilder.Build(species, TreeFoliage.Green, seed, TreeDetail.High);
                LowPolyTreeMeshData ultra = LowPolyTreeBuilder.Build(species, TreeFoliage.Green, seed, TreeDetail.Ultra);
                string name = $"{species} variant {variant}";
                if (LowPolyTreeCatalog.IsAllProduce(species))
                {
                    // Nothing of its own at any detail: its produce has the facets (and grows at the same spots).
                    Assert.That(low.TriangleCount + high.TriangleCount + ultra.TriangleCount, Is.EqualTo(0), $"{name}: all produce");
                    continue;
                }
                if (LowPolyTreeCatalog.IsSmallPlant(species))
                {
                    // A small plant is mostly blades, petals and stalks only a few facets round at any detail: more facets
                    // at each step, but not twice as many (and a fern or water lily has no wood to round).
                    Assert.That(high.TriangleCount, Is.GreaterThan(low.TriangleCount * 21 / 20), $"{name}: High has more facets");
                    Assert.That(ultra.TriangleCount, Is.GreaterThan(high.TriangleCount * 21 / 20), $"{name}: Ultra has more facets still");
                    Assert.That(high.WoodTriangleCount, Is.GreaterThanOrEqualTo(low.WoodTriangleCount), $"{name}: rounder stalks");
                    Assert.That(ultra.WoodTriangleCount, Is.GreaterThanOrEqualTo(high.WoodTriangleCount), $"{name}: rounder stalks still");
                }
                else
                {
                    Assert.That(high.TriangleCount, Is.GreaterThanOrEqualTo(low.TriangleCount * 2), $"{name}: High has many more facets");
                    Assert.That(high.WoodTriangleCount, Is.GreaterThan(low.WoodTriangleCount), $"{name}: rounder wood");
                    Assert.That(ultra.TriangleCount, Is.GreaterThanOrEqualTo(high.TriangleCount * 6 / 5), $"{name}: Ultra has more facets still");
                    Assert.That(ultra.WoodTriangleCount, Is.GreaterThan(high.WoodTriangleCount), $"{name}: rounder wood still");
                }
                // The same tree: the same box (within the lumps and points more detail adds) round the same place.
                SameBox(low, high, name + " High");
                SameBox(high, ultra, name + " Ultra");
            }
        }
    }

    [TestCase(TreeDetail.Low)]
    [TestCase(TreeDetail.High)]
    [TestCase(TreeDetail.Ultra)]
    public void IsDeterministicAndSeedsDiffer(TreeDetail detail)
    {
        foreach (TreeSpecies species in Enum.GetValues(typeof(TreeSpecies)))
        {
            LowPolyTreeMeshData a = LowPolyTreeBuilder.Build(species, TreeFoliage.Green, 42, detail);
            LowPolyTreeMeshData b = LowPolyTreeBuilder.Build(species, TreeFoliage.Green, 42, detail);
            LowPolyTreeMeshData c = LowPolyTreeBuilder.Build(species, TreeFoliage.Green, 43, detail);
            Assert.That(b.Vertices, Is.EqualTo(a.Vertices), $"{species}: same seed, same tree");
            Assert.That(b.Colors, Is.EqualTo(a.Colors));
            Assert.That(b.FruitPoints, Is.EqualTo(a.FruitPoints), $"{species}: same seed, same fruit");
            if (LowPolyTreeCatalog.IsAllProduce(species))
            {
                // A mushroom or a root row is all produce (no mesh): another seed puts it in other spots.
                Assert.That(c.FruitPoints, Is.Not.EqualTo(a.FruitPoints), $"{species}: another seed, other produce");
                continue;
            }
            Assert.That(c.Vertices.Length == a.Vertices.Length && SameVertices(a, c), Is.False, $"{species}: another seed, another tree");
        }
    }

    [TestCase(TreeDetail.Low)]
    [TestCase(TreeDetail.High)]
    [TestCase(TreeDetail.Ultra)]
    public void TheFoliageChangesOnlyTheColours(TreeDetail detail)
    {
        foreach (TreeSpecies species in Enum.GetValues(typeof(TreeSpecies)))
        {
            LowPolyTreeMeshData green = LowPolyTreeBuilder.Build(species, TreeFoliage.Green, 7, detail);
            foreach (TreeFoliage foliage in Enum.GetValues(typeof(TreeFoliage)))
            {
                LowPolyTreeMeshData other = LowPolyTreeBuilder.Build(species, foliage, 7, detail);
                Assert.That(other.WoodTriangleCount, Is.EqualTo(green.WoodTriangleCount), $"{species} {foliage}: the same wood");
                if (LowPolyTreeCatalog.HasLeaves(foliage))
                    Assert.That(other.Vertices, Is.EqualTo(green.Vertices), $"{species} {foliage}: same shape as the green tree");
                else
                {
                    // Bare and in winter: the green tree's wood, exactly, and (for the trees that come bare) no leaves.
                    if (LowPolyTreeCatalog.Supports(species, foliage))
                        Assert.That(other.TriangleCount, Is.EqualTo(other.WoodTriangleCount), $"{species} {foliage}: no leaves");
                    var wood = new Vector3[other.WoodTriangleCount * 3];
                    Array.Copy(green.Vertices, wood, wood.Length);
                    Assert.That(other.Vertices.AsSpan(0, wood.Length).ToArray(), Is.EqualTo(wood), $"{species} {foliage}: the green tree's wood");
                }
            }
        }
        Assert.That(Swatches(LowPolyTreeBuilder.Build(TreeSpecies.Oak, TreeFoliage.Autumn, 7), TreePart.Leaves),
            Has.Some.EqualTo(TreeSwatch.AutumnOrange).Or.Some.EqualTo(TreeSwatch.AutumnRed).Or.Some.EqualTo(TreeSwatch.AutumnYellow));
        Assert.That(Swatches(LowPolyTreeBuilder.Build(TreeSpecies.Maple, TreeFoliage.Autumn, 7), TreePart.Leaves), Has.Some.EqualTo(TreeSwatch.MapleRed));
        Assert.That(Swatches(LowPolyTreeBuilder.Build(TreeSpecies.Birch, TreeFoliage.Blossom, 7), TreePart.Leaves), Has.Some.EqualTo(TreeSwatch.Blossom));
        Assert.That(Swatches(LowPolyTreeBuilder.Build(TreeSpecies.Acacia, TreeFoliage.Blossom, 7), TreePart.Leaves), Has.Some.EqualTo(TreeSwatch.AutumnYellow), "yellow acacia flowers");
        Assert.That(Swatches(LowPolyTreeBuilder.Build(TreeSpecies.Cactus, TreeFoliage.Blossom, 7), TreePart.Leaves), Has.Some.EqualTo(TreeSwatch.Flower));
        Assert.That(Swatches(LowPolyTreeBuilder.Build(TreeSpecies.Cactus, TreeFoliage.Green, 7), TreePart.Leaves), Has.None.EqualTo(TreeSwatch.Flower), "green buds");
        Assert.That(Swatches(LowPolyTreeBuilder.Build(TreeSpecies.Pine, TreeFoliage.Autumn, 7), TreePart.Leaves), Has.All.EqualTo(TreeSwatch.PineNeedle), "pines stay green");
        Assert.That(Swatches(LowPolyTreeBuilder.Build(TreeSpecies.GiantMushroom, TreeFoliage.Glowing, 7), TreePart.Leaves), Has.Some.Matches<TreeSwatch>(LowPolyTreePalette.Glows),
            "glowing caps");
        Assert.That(Swatches(LowPolyTreeBuilder.Build(TreeSpecies.WorldTree, TreeFoliage.Autumn, 7), TreePart.Leaves),
            Has.Some.EqualTo(TreeSwatch.AutumnOrange).Or.Some.EqualTo(TreeSwatch.AutumnRed).Or.Some.EqualTo(TreeSwatch.AutumnYellow));
        Assert.That(Swatches(LowPolyTreeBuilder.Build(TreeSpecies.Bamboo, TreeFoliage.Green, 7), TreePart.Leaves), Has.All.EqualTo(TreeSwatch.BambooLeaf));
    }

    [TestCase(TreeDetail.Low)]
    [TestCase(TreeDetail.High)]
    [TestCase(TreeDetail.Ultra)]
    public void SnowLiesOnlyWhereSnowCanFall(TreeDetail detail)
    {
        foreach ((TreeSpecies species, TreeFoliage foliage) in LowPolyTreeCatalog.Pairs())
        {
            if (foliage != TreeFoliage.Snowy && foliage != TreeFoliage.Winter)
                continue;
            LowPolyTreeMeshData d = Build(species, foliage, 0, detail);
            var occlusion = new TreeOcclusion(d.Vertices, d.Triangles);
            // How steep a face can be and still be sure to hold snow: a conifer's tiers and bamboo leaves are steep, so
            // they hold it on steeper faces; wood holds it only on faces turned well up.
            float leaves = species == TreeSpecies.Pine || species == TreeSpecies.Fir || species == TreeSpecies.Bamboo || species == TreeSpecies.PyramidTree ? 0.46f
                : species == TreeSpecies.Cypress ? 0.34f : 0.58f;
            int open = 0, snowy = 0;
            for (int t = 0; t < d.TriangleCount; t++)
            {
                int v = d.Triangles[t * 3];
                TreeSwatch swatch = Swatch(d.Uvs[v]);
                bool snow = swatch == TreeSwatch.Snow;
                bool sky = occlusion.SeesSky(t);
                float up = d.Normals[v].y;
                // What glows with its own light (a moonpetal's flowers, an emberroot's coals) melts the snow off.
                if (LowPolyTreePalette.Glows(swatch))
                    continue;
                if (snow)
                {
                    snowy++;
                    Assert.That(up, Is.GreaterThan(0f), $"{species}: no snow on faces turned down (triangle {t})");
                    Assert.That(sky, Is.True, $"{species}: no snow under cover (triangle {t})");
                }
                if (sky && up > (d.PartOf(t) == TreePart.Wood ? 0.72f : leaves))
                {
                    open++;
                    Assert.That(snow, Is.True, $"{species}: snow on every face turned up to the open sky (triangle {t})");
                }
            }
            Assert.That(open, Is.GreaterThan(0), $"{species}: some faces see the sky");
            Assert.That(snowy, Is.GreaterThan(0), $"{species}: some snow");
            Assert.That(Swatches(Build(species, TreeFoliage.Green, 0, detail), TreePart.Leaves), Has.None.EqualTo(TreeSwatch.Snow));
            Assert.That(Swatches(Build(species, TreeFoliage.Green, 0, detail), TreePart.Wood), Has.None.EqualTo(TreeSwatch.Snow));
        }
    }

    [TestCase(TreeSpecies.Oak, TreeDetail.High)]
    [TestCase(TreeSpecies.Maple, TreeDetail.High)]
    [TestCase(TreeSpecies.Pine, TreeDetail.High)]
    [TestCase(TreeSpecies.JungleTree, TreeDetail.High)]
    [TestCase(TreeSpecies.Redwood, TreeDetail.High)]
    [TestCase(TreeSpecies.WorldTree, TreeDetail.High)]
    [TestCase(TreeSpecies.Oak, TreeDetail.Low)]
    [TestCase(TreeSpecies.Pine, TreeDetail.Low)]
    [TestCase(TreeSpecies.Oak, TreeDetail.Ultra)]
    public void HiddenFacesAreDarkerThanOpenOnes(TreeSpecies species, TreeDetail detail)
    {
        // The baked shading: leaves turned up to the open sky are lighter than leaves turned down under the canopy.
        LowPolyTreeMeshData d = Build(species, TreeFoliage.Green, 0, detail);
        var occlusion = new TreeOcclusion(d.Vertices, d.Triangles);
        float open = 0f, under = 0f;
        int opens = 0, unders = 0;
        for (int t = d.WoodTriangleCount; t < d.TriangleCount; t++)
        {
            int v = d.Triangles[t * 3];
            int shade = (int)(d.Uvs[v].x * LowPolyTreePalette.Width / LowPolyTreePalette.SwatchPixels);
            if (d.Normals[v].y > 0.4f && occlusion.SeesSky(t))
            {
                open += shade;
                opens++;
            }
            else if (d.Normals[v].y < -0.4f)
            {
                under += shade;
                unders++;
            }
        }
        Assert.That(opens, Is.GreaterThan(0));
        Assert.That(unders, Is.GreaterThan(0));
        Assert.That(open / opens, Is.GreaterThan(under / unders + 4f), "lighter on top than underneath");
    }

    [TestCase(TreeDetail.Low)]
    [TestCase(TreeDetail.High)]
    [TestCase(TreeDetail.Ultra)]
    public void CutWoodShowsTreeRings(TreeDetail detail)
    {
        // A stump's cut faces up; a log lies along z (its forward axis) and is cut at both ends.
        Assert.That(Swatches(Faces(Build(TreeSpecies.Stump, TreeFoliage.Green, 0, detail), n => n.y > 0.9f)), Has.Some.EqualTo(TreeSwatch.CutWood));
        LowPolyTreeMeshData log = Build(TreeSpecies.FallenLog, TreeFoliage.Green, 0, detail);
        Vector3 size = log.Max - log.Min;
        Assert.That(size.z, Is.GreaterThan(size.x * 2f), "lengthwise along z");
        Assert.That(Swatches(Faces(log, n => n.z > 0.9f)), Has.Some.EqualTo(TreeSwatch.CutWood), "the far end");
        Assert.That(Swatches(Faces(log, n => n.z < -0.9f)), Has.Some.EqualTo(TreeSwatch.CutWood), "the near end");
        Assert.That(Swatches(Faces(log, n => Mathf.Abs(n.z) < 0.3f && n.y > 0.3f)), Has.None.EqualTo(TreeSwatch.CutWood), "bark along the log");
    }

    [Test]
    public void OcclusionSeesWhatIsAboveAndAround()
    {
        // One face up in the open, one face under a roof, a face at the bottom of a deep box.
        var vertices = new List<Vector3>();
        var triangles = new List<int>();
        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 e)
        {
            int i = vertices.Count;
            vertices.AddRange(new[] { a, b, c, e });
            triangles.AddRange(new[] { i, i + 1, i + 2, i, i + 2, i + 3 });
        }
        // Faces up (clockwise seen from above in Unity's frame: a, b, c, d going x+ then z+ ... turned to face y+).
        Quad(new Vector3(0, 5, 0), new Vector3(0, 5, 1), new Vector3(1, 5, 1), new Vector3(1, 5, 0));
        Quad(new Vector3(10, 1, 0), new Vector3(10, 1, 1), new Vector3(11, 1, 1), new Vector3(11, 1, 0));
        // A roof over the second face, facing down.
        Quad(new Vector3(9, 2, -1), new Vector3(12, 2, -1), new Vector3(12, 2, 2), new Vector3(9, 2, 2));
        var occlusion = new TreeOcclusion(vertices, triangles);
        Assert.That(occlusion.Normal(0).y, Is.EqualTo(1f).Within(1e-4f), "the test quad faces up");
        Assert.That(occlusion.SeesSky(0), Is.True);
        Assert.That(occlusion.Occlusion(0, 2f), Is.EqualTo(0f), "nothing round the open face");
        Assert.That(occlusion.SeesSky(2), Is.False, "the roof hides the sky");
        Assert.That(occlusion.Occlusion(2, 2f), Is.GreaterThan(0.5f), "most of its sky is hidden");
        Assert.That(occlusion.Hits(new Vector3(10.5f, 0.5f, 0.5f), Vector3.up, 10f), Is.True);
        Assert.That(occlusion.Hits(new Vector3(10.5f, 0.5f, 0.5f), Vector3.up, 0.25f), Is.False, "too far");
        Assert.That(occlusion.Hits(new Vector3(20f, 0.5f, 0.5f), Vector3.up, 10f), Is.False, "nothing there");
    }

    [Test]
    public void TheCatalogOnlyListsWhatTheSpeciesComeIn()
    {
        int total = 0;
        foreach (LowPolyTreeCatalog.Entry entry in LowPolyTreeCatalog.Defaults)
        {
            Assert.That(LowPolyTreeCatalog.Supports(entry.Species, entry.Foliage), Is.True, $"{entry.Species} {entry.Foliage}");
            Assert.That(entry.Variants, Is.GreaterThan(0));
            total += entry.Variants;
        }
        Assert.That(LowPolyTreeCatalog.DefaultCount, Is.EqualTo(total));
        foreach (TreeSpecies species in LowPolyTreeCatalog.Species)
        {
            Assert.That(LowPolyTreeCatalog.Supports(species, TreeFoliage.Green), Is.True, $"every species comes green ({species})");
            Assert.That(LowPolyTreeCatalog.DisplayName(species), Is.Not.Empty);
            Assert.That(LowPolyTreeCatalog.Description(species), Is.Not.Empty);
            Assert.That(Array.Exists(LowPolyTreeCatalog.Defaults, e => e.Species == species), Is.True, $"{species} is in the default set");
        }
        Assert.That(LowPolyTreeCatalog.Supports(TreeSpecies.Pine, TreeFoliage.Autumn), Is.False, "evergreen");
        Assert.That(LowPolyTreeCatalog.Supports(TreeSpecies.Cactus, TreeFoliage.Blossom), Is.True);
        Assert.That(LowPolyTreeCatalog.Supports(TreeSpecies.GiantMushroom, TreeFoliage.Glowing), Is.True);
        Assert.That(LowPolyTreeCatalog.Supports(TreeSpecies.WorldTree, TreeFoliage.Glowing), Is.True);
        Assert.That(LowPolyTreeCatalog.Supports(TreeSpecies.Oak, TreeFoliage.Glowing), Is.False, "only fantasy trees glow");
        Assert.That(LowPolyTreeCatalog.Supports(TreeSpecies.Bamboo, TreeFoliage.Autumn), Is.False, "evergreen");
        Assert.That(LowPolyTreeCatalog.Supports(TreeSpecies.MushroomCluster, TreeFoliage.Blossom), Is.False);
        Assert.That(LowPolyTreeCatalog.Supports(TreeSpecies.AppleTree, TreeFoliage.Bare), Is.True, "fruit trees lose their leaves");
        Assert.That(LowPolyTreeCatalog.Supports(TreeSpecies.AppleTree, TreeFoliage.Winter), Is.True);
        Assert.That(LowPolyTreeCatalog.Supports(TreeSpecies.AppleTree, TreeFoliage.Snowy), Is.False, "snow on bare branches: Winter");
        Assert.That(LowPolyTreeCatalog.Supports(TreeSpecies.BlueberryBush, TreeFoliage.Winter), Is.True);
        Assert.That(LowPolyTreeCatalog.Supports(TreeSpecies.BlueberryBush, TreeFoliage.Blossom), Is.False);
        Assert.That(LowPolyTreeCatalog.Supports(TreeSpecies.OrangeTree, TreeFoliage.Bare), Is.False, "evergreen");
        Assert.That(LowPolyTreeCatalog.Supports(TreeSpecies.OrangeTree, TreeFoliage.Snowy), Is.True);
        Assert.That(LowPolyTreeCatalog.Supports(TreeSpecies.Oak, TreeFoliage.Bare), Is.False, "only the fruit trees come bare");
        Assert.That(LowPolyTreeCatalog.HasLeaves(TreeFoliage.Bare), Is.False);
        Assert.That(LowPolyTreeCatalog.HasLeaves(TreeFoliage.Winter), Is.False);
        Assert.That(LowPolyTreeCatalog.HasLeaves(TreeFoliage.Snowy), Is.True);
        var kinds = new HashSet<TreeFruit>();
        int singles = 0;
        foreach (TreeSpecies species in LowPolyTreeCatalog.Species)
        {
            TreeFruit fruit = LowPolyTreeCatalog.Fruit(species);
            Assert.That(LowPolyTreeCatalog.BearsFruit(species), Is.EqualTo(fruit != TreeFruit.None));
            if (fruit == TreeFruit.None)
                continue;
            // One species for each kind of produce, but for the single mushrooms: one alone bears the same mushrooms as
            // its group, which comes first (and is the species SpeciesOf names).
            bool single = species.ToString().EndsWith("Single", StringComparison.Ordinal);
            if (single)
            {
                singles++;
                Assert.That(LowPolyTreeCatalog.Group(species), Is.EqualTo(TreeGroup.Mushrooms), $"{species} is a mushroom");
                Assert.That(LowPolyTreeCatalog.IsAllProduce(species), Is.True, $"{species}: the mushroom is all of it");
                Assert.That(LowPolyTreeCatalog.DisplayName(species), Does.EndWith("(Single)"));
            }
            // What is all produce looks the same in every season (only its produce changes, and the prefab draws that).
            if (LowPolyTreeCatalog.IsAllProduce(species))
                Assert.That(LowPolyTreeCatalog.Foliages(species), Is.EqualTo(new[] { TreeFoliage.Green }), $"{species}: Green only");
            Assert.That(kinds.Add(fruit), Is.EqualTo(!single), single ? $"{species} bears its group's {fruit}" : $"{fruit} grows on {species} alone");
            Assert.That(LowPolyTreeCatalog.SpeciesOf(fruit) == species, Is.EqualTo(!single), $"{fruit} is named for {LowPolyTreeCatalog.SpeciesOf(fruit)}");
        }
        Assert.That(kinds.Count, Is.EqualTo(Enum.GetValues(typeof(TreeFruit)).Length - 1), "something bears every kind of produce");
        Assert.That(singles, Is.EqualTo(8), "every kind of herb-sized mushroom also comes alone");
        foreach (TreeFruit fruit in Enum.GetValues(typeof(TreeFruit)))
            if (fruit != TreeFruit.None)
                Assert.That(LowPolyTreeCatalog.Fruit(LowPolyTreeCatalog.SpeciesOf(fruit)), Is.EqualTo(fruit), $"something bears {fruit}");
    }

    [Test]
    public void FruitTreesHaveFruitSpotsInEveryFoliageAndDetail()
    {
        foreach (TreeSpecies species in LowPolyTreeCatalog.Species)
        {
            for (int variant = 0; variant < 3; variant++)
            {
                LowPolyTreeMeshData green = Build(species, TreeFoliage.Green, variant);
                if (!LowPolyTreeCatalog.BearsFruit(species))
                {
                    Assert.That(green.FruitPoints, Is.Empty, $"{species}: no fruit");
                    continue;
                }
                string name = $"{species} variant {variant}";
                // A small plant's produce - flowers, leaves, roots, mushrooms, pods - grows where it grows: facing up or
                // hanging, on the ground or in the earth, smaller towards a stem's tip, and a tuft of mushrooms or a
                // pair of pods springs from almost one spot.
                bool small = LowPolyTreeCatalog.IsSmallPlant(species);
                int least = small ? 1 : species == TreeSpecies.CoconutPalm ? 6 : 14;
                Assert.That(green.FruitPoints.Length, Is.GreaterThanOrEqualTo(least), $"{name}: fruit to pick");
                Vector3 size = green.Max - green.Min;
                for (int i = 0; i < green.FruitPoints.Length; i++)
                {
                    TreeFruitPoint p = green.FruitPoints[i];
                    Assert.That(p.Hang.magnitude, Is.EqualTo(1f).Within(1e-3f), $"{name} fruit {i}: hangs one way");
                    if (small)
                        Assert.That(p.Size, Is.InRange(0.6f, 1.25f), $"{name} produce {i}: size");
                    else
                    {
                        Assert.That(p.Hang.y, Is.LessThan(-0.3f), $"{name} fruit {i}: hangs down");
                        Assert.That(p.Size, Is.InRange(0.8f, 1.2f), $"{name} fruit {i}: size");
                        Assert.That(p.Position.y, Is.GreaterThan(0.25f), $"{name} fruit {i}: off the ground");
                    }
                    // (All there is of a mushroom or a root row is its produce: nothing for it to be on.)
                    if (!LowPolyTreeCatalog.IsAllProduce(species))
                        for (int axis = 0; axis < 3; axis++)
                            Assert.That(p.Position[axis], Is.InRange(green.Min[axis] - 0.05f * size[axis], green.Max[axis] + 0.05f * size[axis]), $"{name} fruit {i}: on the tree");
                    for (int j = 0; j < i; j++)
                        Assert.That(Vector3.Distance(p.Position, green.FruitPoints[j].Position), Is.GreaterThan(small ? 0.003f : 0.08f), $"{name} fruit {i} and {j}: apart");
                }
                // The same spots whatever the season, so fruit stays put as the tree changes.
                foreach (TreeFoliage foliage in LowPolyTreeCatalog.Foliages(species))
                    Assert.That(Build(species, foliage, variant).FruitPoints, Is.EqualTo(green.FruitPoints), $"{name} {foliage}: the same spots");
                AreTheSameFruit(Build(species, TreeFoliage.Green, variant, TreeDetail.Low).FruitPoints, green.FruitPoints, small, name + " Low");
                if (variant == 0)
                    AreTheSameFruit(Build(species, TreeFoliage.Green, variant, TreeDetail.Ultra).FruitPoints, green.FruitPoints, small, name + " Ultra");
            }
        }
    }

    /// <summary>
    /// At another detail a tree bears the same fruit - as many, in the same order, as large, hanging the same way -, each settled
    /// on the leaves as they are there: most of them within a hand's width. A small plant's produce stays exactly where it is.
    /// </summary>
    private static void AreTheSameFruit(TreeFruitPoint[] there, TreeFruitPoint[] here, bool exactly, string name)
    {
        if (exactly)
        {
            Assert.That(there, Is.EqualTo(here), name + ": the same spots");
            return;
        }
        Assert.That(there.Length, Is.EqualTo(here.Length), name + ": as many");
        var away = new List<float>();
        for (int i = 0; i < here.Length; i++)
        {
            Assert.That(there[i].Size, Is.EqualTo(here[i].Size), $"{name} fruit {i}: as large");
            Assert.That((there[i].Hang - here[i].Hang).magnitude, Is.LessThan(1e-3f), $"{name} fruit {i}: hangs the same way");
            away.Add((there[i].Position - here[i].Position).magnitude);
        }
        away.Sort();
        Assert.That(away[away.Count / 2], Is.LessThan(0.16f), name + ": about the same spots");
        Assert.That(away[away.Count - 1], Is.LessThan(1.5f), name + ": none on the other side of the tree");
    }

    [Test]
    public void FruitTreesHaveTheirOwnColours()
    {
        Assert.That(Swatches(Build(TreeSpecies.CherryTree, TreeFoliage.Green, 0), TreePart.Wood), Does.Contain(TreeSwatch.CherryBark));
        Assert.That(Swatches(Build(TreeSpecies.AppleTree, TreeFoliage.Green, 0), TreePart.Wood), Does.Contain(TreeSwatch.OrchardBark));
        Assert.That(Swatches(Build(TreeSpecies.OrangeTree, TreeFoliage.Green, 0), TreePart.Leaves), Does.Contain(TreeSwatch.CitrusLeaf));
        Assert.That(Swatches(Build(TreeSpecies.LemonTree, TreeFoliage.Green, 0), TreePart.Leaves), Does.Contain(TreeSwatch.CitrusLeaf));
        Assert.That(Swatches(Build(TreeSpecies.CherryTree, TreeFoliage.Blossom, 0), TreePart.Leaves), Does.Contain(TreeSwatch.Blossom), "pink cherry blossom");
        Assert.That(Swatches(Build(TreeSpecies.AppleTree, TreeFoliage.Blossom, 0), TreePart.Leaves), Has.Some.EqualTo(TreeSwatch.BlossomLight).Or.Some.EqualTo(TreeSwatch.Blossom));
        Assert.That(Swatches(Build(TreeSpecies.AppleTree, TreeFoliage.Autumn, 0), TreePart.Leaves),
            Has.Some.EqualTo(TreeSwatch.AutumnOrange).Or.Some.EqualTo(TreeSwatch.AutumnRed).Or.Some.EqualTo(TreeSwatch.AutumnYellow));
        Assert.That(Swatches(Build(TreeSpecies.BlueberryBush, TreeFoliage.Autumn, 0), TreePart.Leaves),
            Has.Some.EqualTo(TreeSwatch.AutumnRed).Or.Some.EqualTo(TreeSwatch.MapleRed), "blueberries turn red");
        Assert.That(Swatches(Build(TreeSpecies.PearTree, TreeFoliage.Winter, 0), TreePart.Wood), Does.Contain(TreeSwatch.Snow), "snow on the bare branches");
    }

    [Test]
    public void OnlyGlowingTreesGlow()
    {
        foreach ((TreeSpecies species, TreeFoliage foliage) in LowPolyTreeCatalog.Pairs())
        {
            LowPolyTreeMeshData d = Build(species, foliage, 0);
            int glowing = 0;
            for (int t = 0; t < d.TriangleCount; t++)
                if (LowPolyTreePalette.Glows(Swatch(d.Uvs[d.Triangles[t * 3]])))
                    glowing++;
            if (foliage == TreeFoliage.Glowing)
                Assert.That(glowing, Is.GreaterThan(d.TriangleCount / 10), $"{species}: a glowing tree glows");
            else if (LowPolyTreeCatalog.GlowsByNature(species))
                Assert.That(glowing, Is.GreaterThan(0).And.LessThan(d.TriangleCount * 3 / 4), $"{species} {foliage}: a magical plant's own glow, in parts of it");
            else
                Assert.That(glowing, Is.EqualTo(0), $"{species} {foliage}: only glowing trees (and magical plants) glow");
        }
    }

    [TestCaseSource(nameof(AllTrees))]
    public void ColoursComeFromThePalette(TreeSpecies species, TreeFoliage foliage, int variant, TreeDetail detail)
    {
        LowPolyTreeMeshData d = Build(species, foliage, variant, detail);
        for (int t = 0; t < d.TriangleCount; t++)
        {
            int a = d.Triangles[t * 3];
            Vector2 uv = d.Uvs[a];
            TreeSwatch swatch = Swatch(uv);
            int shade = (int)(uv.x * LowPolyTreePalette.Width / LowPolyTreePalette.SwatchPixels);
            Vector2 centre = LowPolyTreePalette.Uv(swatch, shade);
            Assert.That(uv.x, Is.EqualTo(centre.x).Within(1e-6f), "UVs sit on the centre of a palette block");
            Assert.That(uv.y, Is.EqualTo(centre.y).Within(1e-6f));
            Color32 colour = LowPolyTreePalette.Color(swatch, shade);
            for (int k = 0; k < 3; k++)
            {
                int v = d.Triangles[t * 3 + k];
                Assert.That(d.Uvs[v], Is.EqualTo(uv), "one flat colour per triangle");
                Assert.That(d.Colors[v].r == colour.r && d.Colors[v].g == colour.g && d.Colors[v].b == colour.b, Is.True,
                    "the vertex colour is the palette colour under the UV");
            }
        }
    }

    [Test]
    public void ThePaletteTextureMatchesItsColours()
    {
        Color32[] pixels = LowPolyTreePalette.Pixels();
        Assert.That(pixels.Length, Is.EqualTo(LowPolyTreePalette.Width * LowPolyTreePalette.Height));
        foreach (TreeSwatch swatch in Enum.GetValues(typeof(TreeSwatch)))
            for (int shade = 0; shade < LowPolyTreePalette.Shades; shade++)
            {
                Vector2 uv = LowPolyTreePalette.Uv(swatch, shade);
                // Every pixel the UV could land on (point filtering, the centre is on a pixel corner) has the colour.
                for (int dx = -1; dx <= 0; dx++)
                    for (int dy = -1; dy <= 0; dy++)
                    {
                        int x = (int)(uv.x * LowPolyTreePalette.Width) + dx;
                        int y = (int)(uv.y * LowPolyTreePalette.Height) + dy;
                        Color32 p = pixels[y * LowPolyTreePalette.Width + x];
                        Color32 c = LowPolyTreePalette.Color(swatch, shade);
                        Assert.That(p.r == c.r && p.g == c.g && p.b == c.b && p.a == 255, Is.True, $"{swatch} shade {shade}");
                    }
            }
    }

    [Test]
    public void TheEmissionMapLightsOnlyTheGlowingColours()
    {
        Color32[] emission = LowPolyTreePalette.EmissionPixels();
        Assert.That(emission.Length, Is.EqualTo(LowPolyTreePalette.Width * LowPolyTreePalette.Height));
        int glows = 0;
        foreach (TreeSwatch swatch in Enum.GetValues(typeof(TreeSwatch)))
        {
            if (LowPolyTreePalette.Glows(swatch))
                glows++;
            for (int shade = 0; shade < LowPolyTreePalette.Shades; shade++)
            {
                Color32 e = LowPolyTreePalette.Emission(swatch, shade);
                bool lit = e.r > 0 || e.g > 0 || e.b > 0;
                Assert.That(lit, Is.EqualTo(LowPolyTreePalette.Glows(swatch)), $"{swatch} shade {shade}: light only from glowing colours");
                if (shade > 0 && lit)
                {
                    Color32 darker = LowPolyTreePalette.Emission(swatch, shade - 1);
                    Assert.That(e.r + e.g + e.b, Is.GreaterThanOrEqualTo(darker.r + darker.g + darker.b), $"{swatch}: lighter shades glow more");
                }
                // The map has the palette's layout: the same UV finds a colour's light.
                Vector2 uv = LowPolyTreePalette.Uv(swatch, shade);
                Color32 p = emission[(int)(uv.y * LowPolyTreePalette.Height) * LowPolyTreePalette.Width + (int)(uv.x * LowPolyTreePalette.Width)];
                Assert.That(p.r == e.r && p.g == e.g && p.b == e.b, Is.True, $"{swatch} shade {shade} in the emission map");
            }
        }
        Assert.That(glows, Is.GreaterThanOrEqualTo(5), "glowing colours to choose from");
    }

    [Test]
    public void NamesAndSeeds()
    {
        Assert.That(LowPolyTreeNames.AssetName(TreeSpecies.Oak, TreeFoliage.Green, 0), Is.EqualTo("Oak_01"));
        Assert.That(LowPolyTreeNames.AssetName(TreeSpecies.Pine, TreeFoliage.Snowy, 1), Is.EqualTo("Pine_Snowy_02"));
        Assert.That(LowPolyTreeNames.AssetName(TreeSpecies.AncientOak, TreeFoliage.Autumn, 11), Is.EqualTo("AncientOak_Autumn_12"));
        Assert.That(LowPolyTreeNames.AssetName(TreeSpecies.GiantMushroom, TreeFoliage.Glowing, 2), Is.EqualTo("GiantMushroom_Glowing_03"));
        Assert.That(LowPolyTreeNames.VariantSeed(1, TreeSpecies.Oak, 0), Is.Not.EqualTo(LowPolyTreeNames.VariantSeed(1, TreeSpecies.Oak, 1)));
        Assert.That(LowPolyTreeNames.VariantSeed(1, TreeSpecies.Oak, 0), Is.Not.EqualTo(LowPolyTreeNames.VariantSeed(2, TreeSpecies.Oak, 0)));
        Assert.That(LowPolyTreeNames.VariantSeed(1, TreeSpecies.Oak, 0), Is.Not.EqualTo(LowPolyTreeNames.VariantSeed(1, TreeSpecies.Pine, 0)));
    }

    // ------------------------------------------------------------------ helpers

    [TestCase(TreeSpecies.GiantMushroom)]
    [TestCase(TreeSpecies.MushroomTree)]
    public void TheGiantMushroomsHaveNoLittleMushroomsAtTheirFoot(TreeSpecies species)
    {
        for (int variant = 0; variant < 8; variant++)
        {
            LowPolyTreeMeshData d = Build(species, TreeFoliage.Green, variant);
            for (int i = d.WoodTriangleCount * 3; i < d.Triangles.Length; i++)
                Assert.That(d.Vertices[d.Triangles[i]].y, Is.GreaterThan(0.45f), $"variant {variant}: only the stem stands on the ground");
        }
    }

    [Test]
    public void TheNewMushroomsHaveTheirOwnColours()
    {
        Assert.That(Swatches(Build(TreeSpecies.GiantMorel, TreeFoliage.Green, 0), TreePart.Leaves), Does.Contain(TreeSwatch.MorelCap));
        List<TreeSwatch> ink = Swatches(Build(TreeSpecies.InkCap, TreeFoliage.Green, 0), TreePart.Leaves);
        // One Does.Contain per assert: Unity's NUnit has no ".And.Contain" for anything but text.
        Assert.That(ink, Does.Contain(TreeSwatch.InkCapWhite), "white caps");
        Assert.That(ink, Does.Contain(TreeSwatch.InkBlack), "with inky rims");
        Assert.That(Swatches(Build(TreeSpecies.FunnelMushroom, TreeFoliage.Green, 0), TreePart.Leaves), Does.Contain(TreeSwatch.Chanterelle));
        Assert.That(Swatches(Build(TreeSpecies.CoralFungus, TreeFoliage.Green, 0), TreePart.Leaves), Does.Contain(TreeSwatch.CoralPink));
        Assert.That(Swatches(Build(TreeSpecies.TieredMushroom, TreeFoliage.Green, 0), TreePart.Leaves), Does.Contain(TreeSwatch.TieredCap));
        Assert.That(Swatches(Build(TreeSpecies.GoldenWillow, TreeFoliage.Green, 0), TreePart.Leaves), Does.Contain(TreeSwatch.GoldenWillowLeaf));
    }

    [Test]
    public void CrystalTreesGrowEitherStone()
    {
        var stones = new HashSet<TreeSwatch>();
        for (int variant = 0; variant < 8; variant++)
            foreach (TreeSwatch swatch in Swatches(Build(TreeSpecies.CrystalTree, TreeFoliage.Green, variant), TreePart.Leaves))
                stones.Add(swatch);
        Assert.That(stones, Does.Contain(TreeSwatch.Amethyst));
        Assert.That(stones, Does.Contain(TreeSwatch.Aquamarine));
    }

    [TestCase(TreeSpecies.CubeTree, 0.9f)]
    [TestCase(TreeSpecies.PyramidTree, 0.9f)]
    [TestCase(TreeSpecies.ColumnTree, 0.6f)]
    [TestCase(TreeSpecies.CloudTree, 0.6f)]
    public void ShapedLeavesAreBigFlatFaces(TreeSpecies species, float share)
    {
        // Most of the leaves' area lies in faces that share their plane with neighbours: the flat sides of blocks,
        // pyramids, columns and pads, not round clumps.
        LowPolyTreeMeshData d = Build(species, TreeFoliage.Green, 0, TreeDetail.Low);
        var planes = new Dictionary<(int, int, int, int), float>();
        float total = 0f;
        for (int t = d.WoodTriangleCount; t < d.TriangleCount; t++)
        {
            Vector3 a = d.Vertices[d.Triangles[t * 3]], b = d.Vertices[d.Triangles[t * 3 + 1]], c = d.Vertices[d.Triangles[t * 3 + 2]];
            Vector3 cross = Vector3.Cross(b - a, c - a);
            float area = cross.magnitude * 0.5f;
            Vector3 n = cross.normalized;
            var key = (Mathf.RoundToInt(n.x * 50f), Mathf.RoundToInt(n.y * 50f), Mathf.RoundToInt(n.z * 50f), Mathf.RoundToInt(Vector3.Dot(n, a) * 20f));
            planes[key] = (planes.TryGetValue(key, out float sum) ? sum : 0f) + area;
            total += area;
        }
        float shared = 0f;
        foreach (float area in planes.Values)
            if (area > total * 0.004f)
                shared += area;
        Assert.That(shared / total, Is.GreaterThan(share), "the leaves are made of large flat faces");
    }

    private static TreeSwatch Swatch(Vector2 uv) => (TreeSwatch)(int)(uv.y * LowPolyTreePalette.Height / LowPolyTreePalette.SwatchPixels);

    private static List<TreeSwatch> Swatches(LowPolyTreeMeshData d, TreePart part)
    {
        var list = new List<TreeSwatch>();
        for (int t = 0; t < d.TriangleCount; t++)
            if (d.PartOf(t) == part)
                list.Add(Swatch(d.Uvs[d.Triangles[t * 3]]));
        return list;
    }

    private static List<TreeSwatch> Swatches(List<int> triangles, LowPolyTreeMeshData d)
    {
        var list = new List<TreeSwatch>();
        foreach (int t in triangles)
            list.Add(Swatch(d.Uvs[d.Triangles[t * 3]]));
        return list;
    }

    /// <summary>The triangles whose normal passes a test, with the tree (for <see cref="Swatches(List{int}, LowPolyTreeMeshData)"/>).</summary>
    private static (List<int>, LowPolyTreeMeshData) Faces(LowPolyTreeMeshData d, Func<Vector3, bool> normal)
    {
        var list = new List<int>();
        for (int t = 0; t < d.TriangleCount; t++)
            if (normal(d.Normals[d.Triangles[t * 3]]))
                list.Add(t);
        return (list, d);
    }

    private static List<TreeSwatch> Swatches((List<int> triangles, LowPolyTreeMeshData data) faces) => Swatches(faces.triangles, faces.data);

    /// <summary>
    /// The size of the box round a plant's produce where it grows (as the plant's trigger box is): each one a cube of its
    /// size round its middle, half its size off its spot the way it grows, above the ground.
    /// </summary>
    private static Vector3 ProduceSize(LowPolyTreeMeshData data, TreeFruit produce)
    {
        float reach = LowPolyFruitBuilder.Size(produce);
        Vector3 min = Vector3.zero, max = Vector3.zero;
        for (int i = 0; i < data.FruitPoints.Length; i++)
        {
            TreeFruitPoint point = data.FruitPoints[i];
            float half = reach * point.Size * 0.5f;
            Vector3 middle = point.Position + point.Hang * half;
            Vector3 low = middle - Vector3.one * half, high = middle + Vector3.one * half;
            low.y = Mathf.Max(low.y, 0f);
            min = i == 0 ? low : Vector3.Min(min, low);
            max = i == 0 ? high : Vector3.Max(max, high);
        }
        return max - min;
    }

    /// <summary>The same tree at two details: the same box (within the lumps and points more detail adds), in the same place.</summary>
    private static void SameBox(LowPolyTreeMeshData coarse, LowPolyTreeMeshData fine, string name)
    {
        Vector3 coarseSize = coarse.Max - coarse.Min, fineSize = fine.Max - fine.Min;
        for (int axis = 0; axis < 3; axis++)
        {
            Assert.That(fineSize[axis], Is.EqualTo(coarseSize[axis]).Within(0.15f * coarseSize[axis] + 0.1f), $"{name}: size along axis {axis}");
            Assert.That((fine.Min[axis] + fine.Max[axis]) * 0.5f, Is.EqualTo((coarse.Min[axis] + coarse.Max[axis]) * 0.5f).Within(0.1f * coarseSize[axis] + 0.1f),
                $"{name}: centre along axis {axis}");
        }
    }

    private static bool SameVertices(LowPolyTreeMeshData a, LowPolyTreeMeshData b)
    {
        for (int i = 0; i < a.Vertices.Length; i++)
            if (!a.Vertices[i].Equals(b.Vertices[i]))
                return false;
        return true;
    }
}
#endif
