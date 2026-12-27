#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using NUnit.Framework;

/// <summary>TreeGrove and PlacedTree (pure C#): new trees keep their distance, stand on the ground, and the brushes only change what is under them.</summary>
public class TreeGroveTests
{
    private static bool Flat(float x, float z, out float y, out float nx, out float nz)
    {
        y = 1f;
        nx = nz = 0f;
        return true;
    }

    private static TreeGrove Grove(float spacing = 5f)
    {
        var grove = new TreeGrove(new List<PlacedTree>()) { Spacing = spacing, Sink = 0f };
        grove.Seeds.Add(new TreeSeed { Kind = 0, Weight = 3f, SizeMin = 0.8f, SizeMax = 1.2f });
        grove.Seeds.Add(new TreeSeed { Kind = 1, Weight = 1f, SizeMin = 1f, SizeMax = 1f });
        return grove;
    }

    [Test]
    public void Plant_KeepsTheSpacing_AndASecondStrokeAddsNothing()
    {
        TreeGrove grove = Grove();
        int planted = grove.Plant(0, 0, 60, 0, 1, Flat);
        // Between a loose and the tightest packing of that spacing.
        Assert.That(planted, Is.InRange((int)(Math.PI * 3600 / 25 * 0.55), (int)(Math.PI * 3600 / 25 * 1.2)));
        for (int i = 0; i < grove.Trees.Count; i++)
        {
            PlacedTree a = grove.Trees[i];
            Assert.That(a.x * a.x + a.z * a.z, Is.LessThanOrEqualTo(60.01f * 60.01f));
            Assert.That(a.y, Is.EqualTo(1f));
            for (int j = 0; j < i; j++)
            {
                float dx = a.x - grove.Trees[j].x, dz = a.z - grove.Trees[j].z;
                Assert.That(Math.Sqrt(dx * dx + dz * dz), Is.GreaterThan(5f * 0.77f));
            }
        }
        Assert.That(grove.Plant(0, 0, 60, 0, 1, Flat), Is.EqualTo(0));
        Assert.That(grove.Plant(10, 5, 30, 0, 1, Flat), Is.EqualTo(0));
        int first = 0;
        foreach (PlacedTree tree in grove.Trees) first += tree.kind == 0 ? 1 : 0;
        Assert.That(first / (double)grove.Trees.Count, Is.EqualTo(0.75).Within(0.08), "as often as asked for");
    }

    [Test]
    public void Plant_ChoosesHeightAndWidthApart()
    {
        TreeGrove grove = Grove();
        grove.Seeds.Clear();
        grove.Seeds.Add(new TreeSeed { Kind = 0, Weight = 1f, SizeMin = 0.5f, SizeMax = 2f, Apart = true, WidthMin = 0.9f, WidthMax = 1.1f });
        grove.Plant(0, 0, 100, 0, 1, Flat);
        IsBetween(grove, 0.5f, 2f, 0.9f, 1.1f);
    }

    [Test]
    public void Vary_GivesEveryTreeAHeightAndAWidthOfItsOwn_AlwaysTheSame()
    {
        TreeGrove grove = Grove();
        grove.Plant(0, 0, 100, 0, 1, Flat);
        for (int i = 0; i < 40; i++) grove.Vary(0, 0, 200, 0, 0.5f, 0.5f, 2f, 0.9f, 1.1f, null);
        IsBetween(grove, 0.5f, 2f, 0.9f, 1.1f);
        var before = new List<PlacedTree>(grove.Trees);
        grove.Vary(0, 0, 200, 0, 1f, 0.5f, 2f, 0.9f, 1.1f, null);
        for (int i = 0; i < before.Count; i++) Assert.That(grove.Trees[i].sizeY, Is.EqualTo(before[i].sizeY).Within(1e-3f), "another pass changes nothing");
    }

    private static void IsBetween(TreeGrove grove, float tallMin, float tallMax, float wideMin, float wideMax)
    {
        float low = 99f, high = 0f, thin = 99f, thick = 0f;
        double both = 0, tall = 0, wide = 0;
        foreach (PlacedTree tree in grove.Trees)
        {
            Assert.That(tree.sizeX, Is.EqualTo(tree.sizeZ).Within(1e-4f), "round");
            low = Math.Min(low, tree.sizeY);
            high = Math.Max(high, tree.sizeY);
            thin = Math.Min(thin, tree.sizeX);
            thick = Math.Max(thick, tree.sizeX);
            double t = (tree.sizeY - tallMin) / (tallMax - tallMin) - 0.5, w = (tree.sizeX - wideMin) / (wideMax - wideMin) - 0.5;
            both += t * w;
            tall += t * t;
            wide += w * w;
        }
        Assert.That(low, Is.InRange(tallMin - 1e-3f, tallMin + 0.05f));
        Assert.That(high, Is.InRange(tallMax - 0.05f, tallMax + 1e-3f));
        Assert.That(thin, Is.InRange(wideMin - 1e-3f, wideMin + 0.01f));
        Assert.That(thick, Is.InRange(wideMax - 0.01f, wideMax + 1e-3f));
        Assert.That(both / Math.Sqrt(tall * wide), Is.InRange(-0.12, 0.12), "one says nothing about the other");
    }

    [Test]
    public void Plant_StandsWhereThereIsGround()
    {
        TreeGrove grove = Grove();
        grove.Plant(-40, -40, 40, 40, (x, z) => x > 0 ? 1f : 0f, (float x, float z, out float y, out float nx, out float nz) =>
        {
            y = nx = nz = 0f;
            return z > 0f;
        });
        Assert.That(grove.Trees.Count, Is.GreaterThan(20));
        foreach (PlacedTree tree in grove.Trees) Assert.That(tree.x > 0f && tree.z > 0f);
    }

    [Test]
    public void Trees_StandAlongTheDirectionTheyAreGiven()
    {
        uint state = 9;
        for (int i = 0; i < 200; i++)
        {
            double a = GrassScatter.Next(ref state) * Math.PI, b = GrassScatter.Next(ref state) * 2 * Math.PI, yaw = GrassScatter.Next(ref state) * 7;
            float x = (float)(Math.Sin(a) * Math.Cos(b)), y = (float)Math.Cos(a), z = (float)(Math.Sin(a) * Math.Sin(b));
            var tree = new PlacedTree();
            tree.Stand(x * 3f, y * 3f, z * 3f, (float)yaw);
            tree.Up(out float ux, out float uy, out float uz);
            Assert.That(ux, Is.EqualTo(x).Within(2e-3f));
            Assert.That(uy, Is.EqualTo(y).Within(2e-3f));
            Assert.That(uz, Is.EqualTo(z).Within(2e-3f));
            Assert.That(tree.turnX * tree.turnX + tree.turnY * tree.turnY + tree.turnZ * tree.turnZ + tree.turnW * tree.turnW, Is.EqualTo(1f).Within(1e-4f));
        }
        var upright = new PlacedTree();
        upright.Stand(0, 1, 0, 1f);
        Assert.That(upright.turnY, Is.EqualTo(Math.Sin(0.5)).Within(1e-5));
        Assert.That(upright.turnX, Is.EqualTo(0f).Within(1e-6f));
        upright.Stand(0, 0, 0, 1f);
        Assert.That(upright.turnW, Is.EqualTo(Math.Cos(0.5)).Within(1e-5), "no direction: upright");
    }

    [Test]
    public void OnASlope_TreesStandUprightUnlessAsked()
    {
        foreach (float follow in new[] { 0f, 1f })
        {
            TreeGrove grove = Grove();
            grove.FollowSlope = follow;
            grove.Plant(0, 0, 20, 0, 1, (float x, float z, out float y, out float nx, out float nz) =>
            {
                y = nz = 0f;
                nx = 0.5f;
                return true;
            });
            foreach (PlacedTree tree in grove.Trees)
            {
                tree.Up(out float ux, out float _, out float _);
                Assert.That(ux, Is.EqualTo(0.5f * follow).Within(1e-3f));
            }
        }
    }

    [Test]
    public void Brushes_ChangeWhatIsUnderThem()
    {
        TreeGrove grove = Grove();
        grove.Plant(0, 0, 50, 0, 1, Flat);
        int all = grove.Trees.Count;
        Assert.That(grove.Tint(0, 0, 10, 0, 1, 1f, 0.5f, 0f, 1f, null), Is.GreaterThan(0));
        foreach (PlacedTree tree in grove.Trees)
        {
            bool under = tree.x * tree.x + tree.z * tree.z <= 100f;
            Assert.That(tree.tint, Is.EqualTo(under ? PlacedTree.Colour(1f, 0.5f, 0f, 1f) : 0u));
        }
        for (int i = 0; i < 40; i++) grove.Tint(0, 0, 10, 0, 0.4f, 0, 0, 0, 0f, null);
        foreach (PlacedTree tree in grove.Trees) Assert.That(tree.tint >> 24, Is.LessThan(3u), "washed off again");

        for (int i = 0; i < 40; i++) grove.Resize(0, 0, 10, 0, 0.3f, 2f, new[] { 1 });
        foreach (PlacedTree tree in grove.Trees)
            if (tree.kind == 1 && tree.x * tree.x + tree.z * tree.z <= 100f) Assert.That(tree.sizeX, Is.EqualTo(2f).Within(0.01f));
            else Assert.That(tree.sizeX, Is.LessThanOrEqualTo(1.2001f));

        int gone = grove.Erase(0, 0, 10, 1, new[] { 0 }, 1);
        Assert.That(gone, Is.GreaterThan(0));
        Assert.That(grove.Trees.Count, Is.EqualTo(all - gone));
        foreach (PlacedTree tree in grove.Trees) Assert.That(tree.kind == 1 || tree.x * tree.x + tree.z * tree.z > 100f);
        Assert.That(grove.Nearest(0, 0, 100), Is.GreaterThanOrEqualTo(0), "the squares still know the trees");
        Assert.That(grove.RemoveAll(tree => tree.kind == 1), Is.GreaterThan(0));
        foreach (PlacedTree tree in grove.Trees) Assert.That(tree.kind, Is.EqualTo(0));
    }

    [Test]
    public void Settle_PutsTreesBackOnTheGround()
    {
        TreeGrove grove = Grove();
        grove.Plant(0, 0, 20, 0, 1, Flat);
        GrassGround lower = (float x, float z, out float y, out float nx, out float nz) =>
        {
            y = -2f;
            nx = nz = 0f;
            return x < 0f;
        };
        Assert.That(grove.Settle(0, 0, 50, lower), Is.GreaterThan(0));
        foreach (PlacedTree tree in grove.Trees) Assert.That(tree.y, Is.EqualTo(tree.x < 0f ? -2f : 1f));
    }

    [Test]
    public void Settle_LeavesTreesAloneThatJustWerePlanted()
    {
        TreeGrove grove = Grove();
        grove.Sink = 0.5f;
        Assert.That(grove.Plant(0, 0, 40, 0, 1, Flat), Is.GreaterThan(20));
        Assert.That(grove.Settle(0, 0, 50, Flat), Is.EqualTo(0));
    }
}
#endif
