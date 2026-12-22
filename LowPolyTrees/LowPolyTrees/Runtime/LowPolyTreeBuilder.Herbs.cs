using UnityEngine;

// The herbs - chamomile, lavender, mint, sage, rosemary and basil - and the fantasy herbs - mandrake, nightshade,
// moonpetal, emberroot, frostbloom and twilight bloom. What is picked (a flower head, a spike, a leafy tip, a root, a
// berry) is their produce, drawn on its own at the spots they record; the rest is the plant: full, leafy mounds with no
// earth under them.
public static partial class LowPolyTreeBuilder
{
    private static void BuildChamomile(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        TreeSwatch leaf = TreeSwatch.HerbLeaf;
        // A soft mound of feathery leaves, and slender stems fanning out of it that branch once, a small daisy head on
        // every tip, so the heads make a dome over the leaves.
        int tuft = rng.Range(10, 14);
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < tuft; i++)
        {
            Vector3 outward = Horizontal(yaw0 + i * GoldenAngle + rng.Range(-0.2f, 0.2f));
            float t = i / (float)(tuft - 1);
            tree.AddLeaves(SerratedBlade(tree, outward * 0.008f + Vector3.up * 0.004f, outward, rng.Range(0.09f, 0.13f) * Mathf.Lerp(1f, 0.75f, t),
                Mathf.Lerp(0.5f, 1.2f, t) + rng.Range(-0.1f, 0.1f), rng.Range(0.3f, 0.6f), rng.Range(0.024f, 0.03f), 0.12f, 4, 0.0022f), leaf, rng.Range(-0.04f, 0.05f));
        }
        int stems = rng.Range(8, 12);
        float turn = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < stems; i++)
        {
            Vector3 outward = Horizontal(turn + i * GoldenAngle + rng.Range(-0.2f, 0.2f));
            Vector3[] path = Fountain(outward * rng.Range(0.005f, 0.02f), outward, rng.Range(0.17f, 0.27f), rng.Range(0.04f, 0.1f), Vector3.zero);
            Stalk(tree, path, 0.003f, 0.002f);
            Vector3 low = TreeShapes.Bezier(path[0], path[1], path[2], 0.45f);
            tree.AddLeaves(SerratedBlade(tree, low, TreeShapes.Rotate(outward, Vector3.up, rng.Range(-1.2f, 1.2f)), rng.Range(0.05f, 0.07f), 0.7f, 0.4f, 0.018f, 0.1f, 3,
                0.0018f), leaf, 0.04f);
            tree.FruitAt(path[3], Vector3.up + outward * rng.Range(0.35f, 0.6f), rng.Range(0.9f, 1.1f));
            if (rng.Chance(0.65f))
            {
                Vector3 from = TreeShapes.Bezier(path[1], path[2], path[3], rng.Range(0.1f, 0.35f));
                Vector3 side = TreeShapes.Rotate(outward, Vector3.up, (i % 2 == 0 ? 1f : -1f) * rng.Range(0.6f, 1.1f));
                Vector3 tip = from + side * rng.Range(0.04f, 0.07f) + Vector3.up * rng.Range(0.04f, 0.07f);
                Stalk(tree, Arc(from, tip, 0.006f), 0.0022f, 0.0017f);
                tree.FruitAt(tip, Vector3.up + side * 0.5f, rng.Range(0.78f, 0.95f));
            }
        }
    }

    private static void BuildLavender(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        TreeSwatch leaf = TreeSwatch.SageLeaf;
        float r = rng.Range(0.22f, 0.28f);
        // A woody base: short grey-brown stems spreading from the foot, hidden in the leaves.
        int woody = rng.Range(4, 6);
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < woody; i++)
        {
            Vector3 outward = Horizontal(yaw0 + i * Mathf.PI * 2f / woody + rng.Range(-0.3f, 0.3f));
            Vector3 end = outward * (r * rng.Range(0.35f, 0.5f)) + Vector3.up * rng.Range(0.07f, 0.1f);
            tree.AddWood(Tube(tree, new[] { Vector3.zero, outward * 0.03f + Vector3.up * 0.04f, end }, new[] { 0.011f, 0.007f }, 4, 0.08f, true), TreeSwatch.DeadWood);
        }
        // The mound: short, narrow silver-green leaves all over a dome, each pointing up and out of it.
        int needles = rng.Range(70, 90);
        for (int i = 0; i < needles; i++)
        {
            // An even spread over the dome (a sunflower spiral on its cap).
            float u = (i + 0.5f) / needles;
            float polar = Mathf.Acos(1f - u * 0.9f);
            Vector3 dir = Lean(Horizontal(yaw0 + i * GoldenAngle), Mathf.PI * 0.5f - polar);
            Vector3 at = new Vector3(dir.x * r * 0.6f, 0.015f + dir.y * r * 0.45f, dir.z * r * 0.6f);
            Vector3 along = (dir * 0.6f + Vector3.up * 0.8f + rng.OnCircle() * 0.25f).normalized;
            tree.AddLeaves(PlantLeaf(tree, at, along, rng.Range(0.08f, 0.12f), 0.014f, 0.12f, LeafShape.Needle), leaf, rng.Range(0.04f, 0.16f));
        }
        // Flower stems rising out of the mound and fanning a little, the violet spikes on their tips (the produce) making a
        // dome over it.
        int stems = rng.Range(18, 26);
        var centre = new Vector3(0f, r * 0.3f, 0f);
        for (int i = 0; i < stems; i++)
        {
            float u = (i + 0.5f) / stems;
            float polar = Mathf.Acos(1f - u * 0.35f) + rng.Range(-0.06f, 0.06f);
            Vector3 dir = Lean(Horizontal(yaw0 + 0.7f + i * GoldenAngle), Mathf.PI * 0.5f - polar);
            float length = rng.Range(0.17f, 0.23f);
            Vector3 foot = centre + new Vector3(dir.x, 0f, dir.z) * (r * 0.3f);
            Vector3 top = foot + dir * length;
            Stalk(tree, Arc(foot, top, 0.008f), 0.0026f, 0.002f, TreeSwatch.PlantStem, 0.06f);
            tree.FruitAt(top, dir + Vector3.up * 0.5f, rng.Range(0.9f, 1.1f));
        }
    }

    private static void BuildMint(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        TreeSwatch leaf = TreeSwatch.HerbLeaf;
        // A lush, spreading clump of stems leaning out from the middle, clothed in pairs of broad oval leaves (each pair
        // crossed with the next) that stay big to the top; the leafy tips are picked.
        int stems = rng.Range(9, 14);
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < stems; i++)
        {
            Vector3 outward = Horizontal(yaw0 + i * GoldenAngle + rng.Range(-0.2f, 0.2f));
            Vector3 foot = outward * rng.Range(0.005f, 0.06f);
            Vector3[] path = Fountain(foot, outward, rng.Range(0.13f, 0.24f), rng.Range(0.04f, 0.1f), Vector3.zero);
            Stalk(tree, path, 0.0042f, 0.003f, TreeSwatch.PlantStem, 0.05f);
            LeavesUp(tree, path, rng.Range(3, 5), 0.2f, 0.86f, true, 0.062f, 0.042f, 0.3f, 0.25f, LeafShape.Oval, leaf, 0.15f, 0.78f, 0.02f);
            tree.FruitAt(path[3], Vector3.up + outward * 0.35f, rng.Range(0.9f, 1.1f));
        }
    }

    private static void BuildSage(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        TreeSwatch leaf = TreeSwatch.SageLeaf;
        // A low, soft mound: shoots spreading out and up from a woody crown, thick with soft silver-green leaves in pairs;
        // the shoots' tips are picked. A few violet flower spikes stand out of it.
        int shoots = rng.Range(8, 12);
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < shoots; i++)
        {
            Vector3 outward = Horizontal(yaw0 + i * Mathf.PI * 2f / shoots + rng.Range(-0.3f, 0.3f));
            float reach = rng.Range(0.1f, 0.2f);
            float h = rng.Range(0.14f, 0.24f);
            Vector3 foot = outward * 0.015f;
            var path = new[] { foot, foot + outward * (reach * 0.55f) + Vector3.up * (h * 0.4f), foot + outward * reach + Vector3.up * h };
            tree.AddWood(Tube(tree, new[] { path[0], Vector3.Lerp(path[0], path[1], 0.6f) }, new[] { 0.008f, 0.006f }, 4, 0.06f), TreeSwatch.DeadWood);
            Stalk(tree, path, 0.0055f, 0.0035f, TreeSwatch.SageLeaf, -0.1f);
            LeavesUp(tree, path, 5, 0.18f, 0.9f, true, 0.085f, 0.042f, 0.35f, 0.2f, LeafShape.Oval, leaf, 0.2f, 0.7f, 0.04f);
            tree.FruitAt(path[2], Vector3.up + outward * 0.35f, rng.Range(0.9f, 1.1f));
        }
        int spikes = rng.Range(2, 5);
        for (int k = 0; k < spikes; k++)
        {
            Vector3 outward = Horizontal(yaw0 + k * GoldenAngle + 1f);
            Vector3 foot = outward * 0.04f + Vector3.up * 0.1f;
            Vector3 top = foot + outward * rng.Range(0.03f, 0.07f) + Vector3.up * rng.Range(0.18f, 0.24f);
            Stalk(tree, Arc(foot, top, 0.01f), 0.003f, 0.002f, TreeSwatch.SageLeaf, -0.1f);
            Spike(tree, Vector3.Lerp(foot, top, 0.5f), top - foot, (top - foot).magnitude * 0.55f, 0.01f, 6, TreeSwatch.PetalViolet);
        }
    }

    private static void BuildRosemary(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        TreeSwatch leaf = TreeSwatch.RosemaryLeaf;
        // Upright woody stems from a woody crown, thick with short needles all the way up, a few pale blue flowers among
        // them; the sprigs on the tips are picked.
        int stems = rng.Range(7, 10);
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < stems; i++)
        {
            Vector3 outward = Horizontal(yaw0 + i * GoldenAngle + rng.Range(-0.2f, 0.2f));
            float h = rng.Range(0.3f, 0.44f);
            Vector3 foot = outward * rng.Range(0.01f, 0.05f);
            Vector3 top = foot + outward * rng.Range(0.07f, 0.15f) + Vector3.up * h;
            Vector3[] path = Arc(foot, top, 0.02f);
            // Woody low down, green and soft higher up.
            Vector3 woodTop = TreeShapes.PointAtHeight(path, foot.y + h * 0.4f);
            tree.AddWood(Tube(tree, new[] { foot, Vector3.Lerp(foot, woodTop, 0.5f), woodTop }, new[] { 0.0075f, 0.0058f, 0.0048f }, 4, 0.06f), TreeSwatch.DeadWood);
            Stalk(tree, new[] { woodTop - (woodTop - foot).normalized * 0.01f, Vector3.Lerp(woodTop, top, 0.5f), top }, 0.0045f, 0.003f, TreeSwatch.PlantStem, -0.08f);
            int needles = rng.Range(16, 20);
            float yaw = rng.Range(0f, Mathf.PI * 2f);
            for (int k = 0; k < needles; k++)
            {
                float u = (k + 0.5f) / needles;
                Vector3 at = TreeShapes.PointAtHeight(path, foot.y + h * Mathf.Lerp(0.12f, 0.93f, u));
                Vector3 dir = Lean(Horizontal(yaw + k * GoldenAngle), Mathf.Lerp(0.7f, 1.25f, u) + rng.Range(-0.1f, 0.1f));
                tree.AddLeaves(PlantLeaf(tree, at, dir, Mathf.Lerp(0.07f, 0.05f, u) * rng.Range(0.9f, 1.1f), 0.019f, 0.06f, LeafShape.Lance, 0.2f), leaf, 0.12f + 0.12f * u);
            }
            tree.FruitAt(top, Vector3.up + outward * 0.3f, rng.Range(0.9f, 1.1f));
            if (rng.Chance(0.6f))
            {
                Vector3 side = Horizontal(rng.Range(0f, Mathf.PI * 2f));
                Vector3 at = TreeShapes.PointAtHeight(path, foot.y + h * rng.Range(0.5f, 0.85f)) + side * 0.022f;
                SmallFlower(tree, at, side + Vector3.up * 0.5f, 0.011f, 5, TreeSwatch.PetalBlue, TreeSwatch.PetalViolet);
            }
        }
    }

    private static void BuildBasil(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        TreeSwatch leaf = TreeSwatch.HerbLeaf;
        // A compact, bushy herb: a central stem and side stems from low on it, all clothed in big cupped glossy leaves in
        // crossed pairs; the leafy tops are picked.
        float h = rng.Range(0.24f, 0.32f);
        Vector3[] main = Arc(Vector3.zero, rng.OnCircle() * 0.02f + Vector3.up * h, 0.01f);
        Stalk(tree, main, 0.0065f, 0.004f, TreeSwatch.PlantStem, 0.06f);
        LeavesUp(tree, main, 5, 0.14f, 0.86f, true, 0.09f, 0.062f, 0.3f, 0.3f, LeafShape.Oval, leaf, 0.35f, 0.65f, 0.1f);
        tree.FruitAt(main[2], Vector3.up, rng.Range(0.95f, 1.1f));
        int sides = rng.Range(5, 8);
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < sides; i++)
        {
            Vector3 outward = Horizontal(yaw0 + i * Mathf.PI * 2f / sides + rng.Range(-0.3f, 0.3f));
            Vector3 from = TreeShapes.PointAtHeight(main, h * rng.Range(0.12f, 0.4f));
            float l = rng.Range(0.13f, 0.2f);
            Vector3 tip = from + outward * (l * 0.7f) + Vector3.up * (l * 0.7f);
            Vector3[] path = Arc(from, tip, 0.012f);
            Stalk(tree, path, 0.0048f, 0.003f, TreeSwatch.PlantStem, 0.06f);
            LeavesUp(tree, path, 3, 0.25f, 0.86f, true, 0.085f, 0.058f, 0.3f, 0.3f, LeafShape.Oval, leaf, 0.35f, 0.72f, 0.1f);
            tree.FruitAt(tip, Vector3.up + outward * 0.4f, rng.Range(0.85f, 1f));
        }
    }

    private static void BuildMandrake(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        // Two or three mandrakes close together, each a rosette of broad, crinkled dark leaves flat on the ground round its
        // middle; the middle - a tuft of leaves, purple bells and the root under them - is the produce (pulled up whole).
        int count = rng.Range(2, 4);
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < count; i++)
        {
            Vector3 at = i == 0 ? Vector3.zero : Horizontal(yaw0 + i * Mathf.PI * 2f / (count - 1)) * rng.Range(0.15f, 0.2f);
            Rosette(tree, at, rng.Range(8, 11), 0.16f, 0.07f, 0.25f, 0.85f, 0.32f, LeafShape.Oval, TreeSwatch.HerbLeaf, 0.25f, -0.1f);
            tree.FruitAt(at, Vector3.up, rng.Range(0.9f, 1.1f));
        }
    }

    private static void BuildNightshade(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        TreeSwatch leaf = TreeSwatch.HerbLeaf;
        // A bushy herb of purple-tinged stems and big dark leaves, purple star flowers, and black berries hanging under the
        // leaves (the produce).
        int stems = rng.Range(4, 6);
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < stems; i++)
        {
            Vector3 outward = Horizontal(yaw0 + i * Mathf.PI * 2f / stems + rng.Range(-0.3f, 0.3f));
            float h = rng.Range(0.42f, 0.6f);
            Vector3 foot = outward * 0.02f;
            Vector3 top = foot + outward * rng.Range(0.12f, 0.2f) + Vector3.up * h;
            Vector3[] path = Arc(foot, top, 0.03f);
            Stalk(tree, path, 0.0065f, 0.004f, TreeSwatch.BeetStem, -0.12f);
            LeavesUp(tree, path, 6, 0.15f, 0.95f, false, 0.13f, 0.07f, 0.3f, 0.3f, LeafShape.Oval, leaf, 0.1f, 0.6f, -0.06f);
            Vector3 from = TreeShapes.PointAtHeight(path, foot.y + h * 0.5f);
            Vector3 side = TreeShapes.Rotate(outward, Vector3.up, (i % 2 == 0 ? 1f : -1f) * rng.Range(0.7f, 1.1f));
            Vector3 tip = from + side * rng.Range(0.12f, 0.16f) + Vector3.up * rng.Range(0.12f, 0.16f);
            Vector3[] branch = Arc(from, tip, 0.02f);
            Stalk(tree, branch, 0.0045f, 0.003f, TreeSwatch.BeetStem, -0.12f);
            LeavesUp(tree, branch, 3, 0.3f, 0.92f, false, 0.11f, 0.06f, 0.3f, 0.3f, LeafShape.Oval, leaf, 0.1f, 0.7f, -0.06f);
            for (int k = 0; k < 2; k++)
            {
                Vector3 at = TreeShapes.PointAtHeight(path, foot.y + h * rng.Range(0.42f, 0.85f)) + Horizontal(rng.Range(0f, Mathf.PI * 2f)) * 0.02f;
                tree.FruitAt(at, Vector3.down + outward * 0.3f, rng.Range(0.85f, 1.1f));
            }
            tree.FruitAt(TreeShapes.PointAtHeight(branch, Mathf.Lerp(from.y, tip.y, 0.7f)), Vector3.down + side * 0.3f, rng.Range(0.85f, 1.05f));
            if (rng.Chance(0.8f))
                SmallFlower(tree, top + outward * 0.015f, outward + Vector3.up * 0.4f, 0.018f, 5, TreeSwatch.PetalViolet);
        }
    }

    private static void BuildMoonpetal(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        TreeSwatch leaf = TreeSwatch.MoonLeaf;
        // A fountain of silvery-blue leaves, slender stalks arching out of it with the pale glowing flowers (the produce),
        // and drops of light among the leaves.
        Rosette(tree, Vector3.zero, rng.Range(12, 17), 0.18f, 0.04f, 0.45f, 1.1f, 0.42f, LeafShape.Lance, leaf, 0.15f, 0.04f);
        int stalks = rng.Range(6, 10);
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < stalks; i++)
        {
            Vector3 outward = Horizontal(yaw0 + i * GoldenAngle + rng.Range(-0.2f, 0.2f));
            Vector3[] path = Fountain(outward * 0.015f, outward, rng.Range(0.22f, 0.36f), rng.Range(0.06f, 0.14f), Vector3.zero);
            Stalk(tree, path, 0.003f, 0.0021f, TreeSwatch.MoonLeaf, 0.1f);
            tree.FruitAt(path[3], Vector3.up + outward * rng.Range(0.45f, 0.75f), rng.Range(0.9f, 1.1f));
            if (rng.Chance(0.5f))
                GlowBead(tree, TreeShapes.Bezier(path[0], path[1], path[2], rng.Range(0.4f, 0.8f)) + outward * 0.006f, 0.006f, TreeSwatch.GlowMoon);
        }
        for (int k = 0; k < 4; k++)
            GlowBead(tree, rng.OnCircle() * rng.Range(0.03f, 0.08f) + Vector3.up * rng.Range(0.05f, 0.1f), 0.007f, TreeSwatch.GlowMoon);
    }

    private static void BuildEmberroot(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        // Two or three emberroots close together, each a ring of flame-red leaves curling up round a glowing coal of a
        // heart sitting on the ground; the root under it and its tongue of leaves are the produce. (The leaves spring
        // from just under the ground, so they end flat on it.)
        int roots = rng.Range(2, 4);
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < roots; i++)
        {
            Vector3 at = i == 0 ? Vector3.zero : Horizontal(yaw0 + i * Mathf.PI * 2f / (roots - 1)) * rng.Range(0.12f, 0.17f);
            int leaves = rng.Range(6, 9);
            float yaw = rng.Range(0f, Mathf.PI * 2f);
            for (int k = 0; k < leaves; k++)
            {
                Vector3 outward = Horizontal(yaw + k * Mathf.PI * 2f / leaves + rng.Range(-0.2f, 0.2f));
                // Turned on edge and curling, like a fire's tongues.
                tree.AddLeaves(PlantLeaf(tree, at + outward * 0.012f - Vector3.up * 0.004f, Lean(outward, rng.Range(0.55f, 1.05f)), rng.Range(0.08f, 0.12f), 0.036f,
                    rng.Range(-0.2f, 0.1f), LeafShape.Lance, 0.3f, rng.Range(0.4f, 0.9f)), TreeSwatch.EmberLeaf, rng.Range(-0.04f, 0.08f));
            }
            GlowBead(tree, at + Vector3.up * 0.008f, 0.012f, TreeSwatch.GlowEmber, 0.8f);
            tree.FruitAt(at + Vector3.up * 0.004f, Vector3.up, rng.Range(0.9f, 1.1f));
        }
    }

    private static void BuildFrostbloom(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        TreeSwatch leaf = TreeSwatch.FrostLeaf;
        // A fountain of icy, pointed leaves round a few shards of ice, and stalks of crystalline flowers arching out of
        // it (the produce).
        Rosette(tree, Vector3.zero, rng.Range(12, 16), 0.17f, 0.036f, 0.6f, 1.2f, 0.25f, LeafShape.Lance, leaf, 0.1f, 0.06f);
        int shards = rng.Range(2, 4);
        for (int k = 0; k < shards; k++)
        {
            Vector3 outward = Horizontal(rng.Range(0f, Mathf.PI * 2f));
            Vector3 foot = outward * rng.Range(0.01f, 0.04f);
            Vector3 dir = (outward * 0.35f + Vector3.up).normalized;
            float l = rng.Range(0.06f, 0.1f);
            tree.AddCrystal(TreeShapes.Tube(new[] { foot - dir * 0.01f, foot + dir * l }, new[] { l * 0.2f }, 5, 0.05f, tree.Fine, true), TreeSwatch.Aquamarine, TreeSwatch.GlowFrost);
        }
        int stalks = rng.Range(5, 9);
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < stalks; i++)
        {
            Vector3 outward = Horizontal(yaw0 + i * GoldenAngle + rng.Range(-0.2f, 0.2f));
            Vector3[] path = Fountain(outward * 0.015f, outward, rng.Range(0.22f, 0.34f), rng.Range(0.05f, 0.12f), Vector3.zero);
            Stalk(tree, path, 0.003f, 0.002f, TreeSwatch.FrostLeaf, 0.1f);
            tree.FruitAt(path[3], Vector3.up + outward * rng.Range(0.4f, 0.7f), rng.Range(0.9f, 1.1f));
        }
    }

    private static void BuildTwilightBloom(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        // A clump of dark leaves, purple and green, and arching stems with glowing trumpets facing out and up (the produce).
        Rosette(tree, Vector3.zero, rng.Range(6, 9), 0.22f, 0.055f, 0.4f, 1.0f, 0.4f, LeafShape.Lance, TreeSwatch.NightLeaf, 0.15f, 0.06f);
        Rosette(tree, Vector3.zero, rng.Range(4, 7), 0.2f, 0.05f, 0.5f, 1.05f, 0.4f, LeafShape.Lance, TreeSwatch.HerbLeaf, 0.15f, -0.08f);
        int stems = rng.Range(4, 7);
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < stems; i++)
        {
            Vector3 outward = Horizontal(yaw0 + i * GoldenAngle + rng.Range(-0.2f, 0.2f));
            Vector3[] path = Fountain(outward * 0.02f, outward, rng.Range(0.38f, 0.56f), rng.Range(0.08f, 0.16f), Vector3.zero);
            Stalk(tree, path, 0.0042f, 0.003f, TreeSwatch.NightLeaf, 0.15f);
            LeavesUp(tree, path, 3, 0.2f, 0.6f, false, 0.12f, 0.035f, 0.5f, 0.3f, LeafShape.Lance, TreeSwatch.NightLeaf, 0.1f, 0.7f, 0.08f);
            tree.FruitAt(path[3], Vector3.up + outward * 0.8f, rng.Range(0.9f, 1.1f));
        }
    }
}
