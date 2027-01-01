using UnityEngine;

// The fantasy fruit trees and berry bushes: the moonfruit tree (weeping, silver), the emberfruit tree (charred, with
// glowing embers in its bark), the starfruit tree (tiers of teal clusters), the gemfruit tree (crystals at its roots),
// and the frostberry and glowberry bushes. Their fruit hangs from their clusters like an orchard tree's, and most of it
// glows.
public static partial class LowPolyTreeBuilder
{
    private static void BuildMoonfruitTree(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        TreeSwatch bark = TreeSwatch.MoonBark, leaf = TreeSwatch.MoonLeaf;
        // A slender silver trunk with a gentle sway, limbs arching up and over, clusters along them and leafy strands
        // weeping from their ends; glowing buds on the limbs.
        float h = rng.Range(3.3f, 3.8f);
        float r0 = rng.Range(0.1f, 0.13f);
        Vector3 lean = rng.OnCircle() * 0.25f;
        var trunk = new[]
        {
            Vector3.zero,
            new Vector3(0f, h * 0.25f, 0f) + lean * 0.25f,
            new Vector3(0f, h * 0.62f, 0f) - lean * 0.1f,
            new Vector3(0f, h, 0f) + lean * 0.5f,
        };
        tree.AddWood(Tube(tree, trunk, new[] { r0 * 1.4f, r0 * 1.05f, r0 * 0.85f, r0 * 0.6f }, 7, 0.06f), bark);
        RootFlares(tree, Vector3.zero, r0 * 1.1f, rng.Range(4, 6), 0.4f, bark);
        int limbs = rng.Range(5, 8);
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < limbs; i++)
        {
            Vector3 outward = Horizontal(yaw0 + i * Mathf.PI * 2f / limbs + rng.Range(-0.3f, 0.3f));
            Vector3 start = TreeShapes.PointAtHeight(trunk, h * rng.Range(0.58f, 0.95f));
            float reach = rng.Range(1.3f, 1.8f);
            Vector3 rise = start + outward * (reach * 0.45f) + Vector3.up * rng.Range(0.6f, 0.9f);
            Vector3 end = start + outward * reach + Vector3.up * rng.Range(0.1f, 0.4f);
            tree.AddWood(Tube(tree, new[] { start, rise, end }, new[] { r0 * 0.45f, r0 * 0.3f, r0 * 0.16f }, 5, 0.05f), bark);
            FruitClump(tree, rise, rise + Vector3.up * 0.15f, rng.Range(0.5f, 0.62f), 0.7f, leaf, bark, 0.8f, -0.9f, 0.1f, 0.05f, 6);
            FruitClump(tree, end, end - Vector3.up * 0.05f, rng.Range(0.45f, 0.55f), 0.75f, leaf, bark, 1f, -0.9f, 0.1f, 0.02f, 6);
            int strands = rng.Range(3, 5);
            for (int k = 0; k < strands; k++)
            {
                Vector3 from = end + rng.OnCircle() * rng.Range(0.15f, 0.35f) - Vector3.up * 0.1f;
                float drop = Mathf.Min(rng.Range(1.1f, 1.9f), from.y - 0.7f);
                if (drop < 0.3f)
                    continue;
                var path = new[] { from, from + Vector3.down * (drop * 0.5f) + outward * 0.06f, from + Vector3.down * drop + outward * 0.08f };
                tree.AddLeaves(Tube(tree, path, new[] { 0.05f, 0.04f, 0.025f }, 4, 0.2f, true), leaf, rng.Range(-0.04f, 0.08f));
            }
            GlowBead(tree, Vector3.Lerp(start, rise, rng.Range(0.4f, 0.7f)) + Vector3.up * (r0 * 0.3f), 0.025f, TreeSwatch.GlowMoon);
        }
        FruitClump(tree, trunk[3], trunk[3] + Vector3.up * 0.45f, rng.Range(0.75f, 0.9f), 0.75f, leaf, bark, 0.3f, -0.8f, 0.2f, 0.06f, 6);
        tree.Fruit(20, 0.3f, FruitTwig, bark, 12);
    }

    private static void BuildEmberfruitTree(Assembly tree) => BuildOrchard(tree, new OrchardPlan
    {
        Bark = TreeSwatch.CharBark, Leaf = TreeSwatch.EmberLeaf,
        TrunkMin = 0.9f, TrunkMax = 1.2f, RadiusMin = 0.15f, RadiusMax = 0.19f,
        LimbsMin = 4, LimbsMax = 6, LimbMin = 1.0f, LimbMax = 1.3f, RiseMin = 0.9f, RiseMax = 1.25f,
        SpreadMin = 0.4f, SpreadMax = 0.8f, BranchMin = 0.6f, BranchMax = 0.85f,
        ClusterMin = 0.66f, ClusterMax = 0.78f, Squash = 0.9f, Droop = 0.2f,
        Fillers = 2, Fruit = 22, Spacing = 0.3f, LeafShade = 0.02f,
        Embers = 7, Glow = TreeSwatch.GlowEmber,
    });

    private static void BuildStarfruitTree(Assembly tree) => BuildOrchard(tree, new OrchardPlan
    {
        Bark = TreeSwatch.OrchardBark, Leaf = TreeSwatch.StarLeaf,
        TrunkMin = 1.1f, TrunkMax = 1.4f, RadiusMin = 0.12f, RadiusMax = 0.15f,
        LimbsMin = 7, LimbsMax = 10, LimbMin = 0.9f, LimbMax = 1.2f, RiseMin = 0.45f, RiseMax = 0.7f,
        SpreadMin = 0.4f, SpreadMax = 0.8f, BranchMin = 0.55f, BranchMax = 0.8f,
        ClusterMin = 0.6f, ClusterMax = 0.72f, Squash = 0.55f, Droop = 0.1f,
        LeaderMin = 4.3f, LeaderMax = 4.9f,
        Fillers = 2, Fruit = 24, Spacing = 0.27f, LeafShade = 0.03f,
    });

    private static void BuildGemfruitTree(Assembly tree)
    {
        BuildOrchard(tree, new OrchardPlan
        {
            Bark = TreeSwatch.DarkBark, Leaf = TreeSwatch.JadeLeaf,
            TrunkMin = 1.0f, TrunkMax = 1.3f, RadiusMin = 0.14f, RadiusMax = 0.17f,
            LimbsMin = 4, LimbsMax = 6, LimbMin = 1.1f, LimbMax = 1.4f, RiseMin = 0.8f, RiseMax = 1.15f,
            SpreadMin = 0.45f, SpreadMax = 0.85f, BranchMin = 0.65f, BranchMax = 0.9f,
            ClusterMin = 0.7f, ClusterMax = 0.82f, Squash = 0.84f, Droop = 0.25f,
            Fillers = 2, Fruit = 20, Spacing = 0.3f, LeafShade = -0.04f,
        });
        // Crystals breaking through the ground round its roots.
        TreeRandom rng = tree.Shape;
        int crystals = rng.Range(3, 6);
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < crystals; i++)
        {
            Vector3 outward = Horizontal(yaw0 + i * Mathf.PI * 2f / crystals + rng.Range(-0.3f, 0.3f));
            Vector3 foot = outward * rng.Range(0.35f, 0.65f);
            Vector3 dir = (outward * rng.Range(0.3f, 0.6f) + Vector3.up).normalized;
            float l = rng.Range(0.18f, 0.32f);
            tree.AddCrystal(TreeShapes.Tube(new[] { foot - dir * 0.05f, foot + dir * l }, new[] { l * 0.24f }, 6, 0.05f, tree.Fine, true),
                rng.Chance(0.5f) ? TreeSwatch.Amethyst : TreeSwatch.Aquamarine, TreeSwatch.GlowViolet);
        }
    }

    private static void BuildFrostberryBush(Assembly tree)
    {
        RoundBush(tree, TreeSwatch.MoonBark, TreeSwatch.FrostLeaf, 1.15f, 0.06f);
        // Shards of ice among the stems.
        TreeRandom rng = tree.Shape;
        for (int i = 0; i < 3; i++)
        {
            Vector3 outward = Horizontal(rng.Range(0f, Mathf.PI * 2f));
            Vector3 foot = outward * rng.Range(0.25f, 0.4f);
            Vector3 dir = (outward * 0.5f + Vector3.up).normalized;
            float l = rng.Range(0.1f, 0.18f);
            tree.AddCrystal(TreeShapes.Tube(new[] { foot - dir * 0.02f, foot + dir * l }, new[] { l * 0.22f }, 5, 0.05f, tree.Fine, true), TreeSwatch.Aquamarine, TreeSwatch.GlowFrost);
        }
    }

    private static void BuildGlowberryBush(Assembly tree) => RoundBush(tree, TreeSwatch.CharBark, TreeSwatch.NightLeaf, 1.05f, -0.02f);

    /// <summary>
    /// A round berry bush (a blueberry's shape): thin stems leaning out from the crown, leafy from a third of the way up,
    /// a cluster on every tip and half way up every other stem, a mound in the middle, berries hanging round them.
    /// </summary>
    private static void RoundBush(Assembly tree, TreeSwatch bark, TreeSwatch leaf, float heightScale, float shade)
    {
        TreeRandom rng = tree.Shape;
        int stems = rng.Range(6, 9);
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);
        float height = rng.Range(0.9f, 1.1f) * heightScale;
        for (int i = 0; i < stems; i++)
        {
            Vector3 outward = Horizontal(yaw0 + i * GoldenAngle + rng.Range(-0.2f, 0.2f));
            float h = height * rng.Range(0.75f, 1f);
            float lean = rng.Range(0.3f, 0.6f);
            Vector3 foot = outward * rng.Range(0.02f, 0.08f);
            Vector3 mid = foot + outward * (h * lean * 0.45f) + Vector3.up * (h * 0.48f);
            Vector3 tip = foot + outward * (h * lean) + Vector3.up * (h * 0.82f);
            tree.AddWood(Tube(tree, new[] { foot, mid, tip }, new[] { 0.024f, 0.017f }, 4, 0.06f, true), bark);
            float c = rng.Range(0.25f, 0.3f) * heightScale;
            FruitClump(tree, tip, tip + Vector3.up * (c * 0.12f), c, 0.85f, leaf, bark, 1f, -0.6f, 0.6f, shade, 4, 1, 0.009f);
            if (i % 2 == 0)
            {
                Vector3 side = TreeShapes.Rotate(outward, Vector3.up, rng.Range(-0.8f, 0.8f));
                FruitClump(tree, mid, mid + side * (c * 0.7f) + Vector3.up * 0.04f, c * rng.Range(0.85f, 0.95f), 0.85f, leaf, bark, 1f, -0.6f, 0.6f, shade - 0.03f, 4, 1, 0.009f);
            }
        }
        FruitClump(tree, new Vector3(0f, 0.25f, 0f), new Vector3(0f, height * 0.5f, 0f), rng.Range(0.34f, 0.4f) * heightScale, 0.85f, leaf, bark, 0.4f, -0.3f, 0.6f, shade - 0.06f, 4, 0);
        tree.Fruit(20, 0.13f, 0.009f, bark, 18);
    }
}
