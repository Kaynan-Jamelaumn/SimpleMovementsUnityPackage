using UnityEngine;

// The vegetables: carrots, onions and beetroot in rows (their roots and leaves are the produce, pulled up together),
// a potato plant, tomatoes on a cane, cabbages and lettuces in a row, a pumpkin patch, corn, wheat, climbing beans on a
// pole, a pepper plant and strawberries. None has earth under it: they stand on whatever ground they are put on (a
// field's tilled soil, a garden's bed).
public static partial class LowPolyTreeBuilder
{
    /// <summary>
    /// A row of roots - carrots, onions or beetroot - whose leafy tops and roots are the produce, their shoulders just out
    /// of the ground: there is nothing else to them, so nothing is left where one has been pulled.
    /// </summary>
    private static void BuildRootRow(Assembly tree, TreeFruit kind)
    {
        TreeRandom rng = tree.Shape;
        float half = rng.Range(0.4f, 0.5f);
        float yaw = rng.Range(-0.15f, 0.15f);
        Vector3 along = Horizontal(yaw);
        Vector3 across = Vector3.Cross(Vector3.up, along);
        int count = kind == TreeFruit.Beetroot ? rng.Range(4, 6) : rng.Range(5, 8);
        for (int i = 0; i < count; i++)
        {
            float t = Mathf.Lerp(-half, half, (i + 0.5f) / count) * 0.92f + rng.Range(-0.025f, 0.025f);
            float off = rng.Range(-0.025f, 0.025f);
            tree.FruitAt(along * t + across * off - Vector3.up * 0.006f, Vector3.up, rng.Range(0.85f, 1.1f));
        }
    }

    private static void BuildPotato(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        TreeSwatch leaf = TreeSwatch.Leaf;
        // A low, bushy mound of leafy stems, white or violet flowers on top, potatoes peeking out of the ground round its
        // foot.
        TreeSwatch flower = rng.Chance(0.5f) ? TreeSwatch.PetalViolet : TreeSwatch.MushroomSpot;
        int stems = rng.Range(8, 12);
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < stems; i++)
        {
            Vector3 outward = Horizontal(yaw0 + i * GoldenAngle + rng.Range(-0.2f, 0.2f));
            Vector3[] path = Fountain(outward * rng.Range(0.01f, 0.05f), outward, rng.Range(0.24f, 0.38f), rng.Range(0.1f, 0.2f), Vector3.zero);
            Stalk(tree, path, 0.007f, 0.004f);
            LeavesUp(tree, path, 5, 0.15f, 0.92f, false, 0.14f, 0.08f, 0.3f, 0.3f, LeafShape.Oval, leaf, 0.12f, 0.65f, 0.02f);
            if (rng.Chance(0.5f))
                for (int k = 0; k < 3; k++)
                    SmallFlower(tree, path[3] + rng.OnCircle() * 0.025f + Vector3.up * 0.015f, Vector3.up + Horizontal(rng.Range(0f, Mathf.PI * 2f)) * 0.3f, 0.012f, 5, flower);
        }
        int tubers = rng.Range(4, 7);
        for (int k = 0; k < tubers; k++)
        {
            Vector3 outward = Horizontal(yaw0 + 0.4f + k * Mathf.PI * 2f / tubers + rng.Range(-0.3f, 0.3f));
            float d = rng.Range(0.12f, 0.2f);
            tree.FruitAt(outward * d - Vector3.up * 0.012f, Vector3.up + outward * 0.6f, rng.Range(0.85f, 1.15f));
        }
    }

    private static void BuildTomato(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        TreeSwatch leaf = TreeSwatch.Leaf;
        // A stem tied to a cane, side branches of jagged leaflets, trusses of tomatoes hanging from them.
        Vector3 cane = Horizontal(rng.Range(0f, Mathf.PI * 2f)) * 0.035f;
        float caneHeight = rng.Range(1.25f, 1.45f);
        tree.AddWood(Tube(tree, new[] { cane - Vector3.up * 0.05f, cane + Vector3.up * caneHeight }, new[] { 0.011f, 0.009f }, 5, 0.02f, smooth: false), TreeSwatch.Stake);
        float h = rng.Range(1.05f, 1.2f);
        var stem = new[]
        {
            Vector3.zero,
            rng.OnCircle() * 0.02f + Vector3.up * (h * 0.33f),
            rng.OnCircle() * 0.02f + Vector3.up * (h * 0.66f),
            rng.OnCircle() * 0.025f + Vector3.up * h,
        };
        Stalk(tree, stem, 0.012f, 0.006f);
        // Ties round the cane and the stem.
        for (int k = 1; k <= 3; k++)
        {
            Vector3 at = Vector3.Lerp(TreeShapes.PointAtHeight(stem, h * 0.28f * k), cane + Vector3.up * (h * 0.28f * k), 0.5f);
            tree.AddWood(TreeShapes.Blob(at, new Vector3(0.024f, 0.006f, 0.024f), 0, 0f, 0f, tree.Fine), TreeSwatch.Straw);
        }
        int leaves = rng.Range(16, 20);
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < leaves; i++)
        {
            // Big, jagged compound leaves straight off the stem, turning round it.
            float t = Mathf.Lerp(0.06f, 0.97f, i / (float)(leaves - 1));
            Vector3 from = TreeShapes.PointAtHeight(stem, h * t);
            Vector3 outward = Horizontal(yaw0 + i * GoldenAngle);
            float l = rng.Range(0.34f, 0.42f) * (1.1f - 0.4f * t);
            tree.AddLeaves(SerratedBlade(tree, from, outward, l, rng.Range(0.6f, 1.1f), rng.Range(0.5f, 0.9f), l * 0.75f, 0.3f, 4, 0.004f), leaf,
                rng.Range(-0.03f, 0.07f));
            if (i % 3 == 1 && t < 0.85f)
            {
                // A truss: a short stalk out from the stem between the leaves and three or four tomatoes hanging from it.
                Vector3 dir = Horizontal(yaw0 + i * GoldenAngle + 1.3f);
                Vector3 side = Vector3.Cross(Vector3.up, dir);
                Vector3 a0 = TreeShapes.PointAtHeight(stem, h * (t + 0.04f));
                Vector3 end = a0 + dir * 0.09f - Vector3.up * 0.02f;
                Stalk(tree, new[] { a0, a0 + dir * 0.05f + Vector3.up * 0.01f, end }, 0.003f, 0.0025f);
                int fruit = rng.Range(3, 5);
                for (int k = 0; k < fruit; k++)
                {
                    Vector3 at = Vector3.Lerp(a0 + dir * 0.04f, end, k / (float)(fruit - 1)) + side * ((k % 2 == 0 ? 1f : -1f) * 0.02f) - Vector3.up * 0.012f;
                    tree.FruitAt(at, Vector3.down + dir * 0.2f, rng.Range(0.85f, 1.1f));
                }
            }
        }
    }

    private static void BuildCabbage(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        // Two or three cabbages in a row: big, round, cupped outer leaves spreading low round each head (the produce).
        float yaw = rng.Range(0f, Mathf.PI);
        Vector3 along = Horizontal(yaw);
        int count = rng.Range(2, 4);
        for (int i = 0; i < count; i++)
        {
            Vector3 at = along * ((i - (count - 1) * 0.5f) * 0.36f) + Vector3.Cross(Vector3.up, along) * rng.Range(-0.05f, 0.05f);
            Rosette(tree, at, rng.Range(7, 10), 0.22f, 0.18f, 0.25f, 0.8f, 0.2f, LeafShape.Round, TreeSwatch.CabbageLeaf, 0.35f);
            tree.FruitAt(at + Vector3.up * 0.015f, Vector3.up, rng.Range(0.9f, 1.1f));
        }
    }

    private static void BuildLettuce(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        // Three or four lettuces in a row (the produce), loose outer leaves spreading under each.
        float yaw = rng.Range(0f, Mathf.PI);
        Vector3 along = Horizontal(yaw);
        int count = rng.Range(3, 5);
        for (int i = 0; i < count; i++)
        {
            Vector3 at = along * ((i - (count - 1) * 0.5f) * 0.24f) + Vector3.Cross(Vector3.up, along) * rng.Range(-0.06f, 0.06f);
            Rosette(tree, at, 6, 0.12f, 0.1f, 0.15f, 0.45f, 0.15f, LeafShape.Round, TreeSwatch.LettuceLeaf, 0.25f, -0.04f);
            tree.FruitAt(at + Vector3.up * 0.01f, Vector3.up, rng.Range(0.85f, 1.1f));
        }
    }

    private static void BuildPumpkin(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        TreeSwatch leaf = TreeSwatch.HerbLeaf;
        // Vines snaking over the ground from the crown, big round leaves standing on stalks along them, curly tendrils, and
        // a pumpkin on the ground beside most vines. The vines lie on the ground, pressed flat on it underneath.
        int vines = rng.Range(3, 5);
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < vines; i++)
        {
            Vector3 outward = Horizontal(yaw0 + i * Mathf.PI * 2f / vines + rng.Range(-0.4f, 0.4f));
            Vector3 side = Vector3.Cross(Vector3.up, outward);
            float reach = rng.Range(0.9f, 1.3f);
            float phase = rng.Range(0f, Mathf.PI * 2f);
            var path = new Vector3[5];
            for (int k = 0; k < path.Length; k++)
            {
                float t = k / (float)(path.Length - 1);
                path[k] = outward * (reach * t) + side * (Mathf.Sin(t * Mathf.PI * 2f + phase) * 0.08f * t) + Vector3.up * (k == 0 ? 0.012f : 0.006f);
            }
            Stalk(tree, path, 0.014f, 0.008f);
            for (int k = 0; k < 5; k++)
            {
                Vector3 at = Vector3.Lerp(path[k * 3 / 4 + 0], path[k * 3 / 4 + 1], rng.Range(0.2f, 0.9f));
                Vector3 top = at + Vector3.up * rng.Range(0.14f, 0.3f) + rng.OnCircle() * 0.06f;
                Stalk(tree, Arc(at, top, 0.03f), 0.006f, 0.005f);
                Vector3 dir = Horizontal(rng.Range(0f, Mathf.PI * 2f));
                tree.AddLeaves(PlantLeaf(tree, top, Lean(dir, rng.Range(-0.1f, 0.35f)), rng.Range(0.28f, 0.38f), rng.Range(0.3f, 0.4f), 0.15f, LeafShape.Round, -0.15f),
                    leaf, rng.Range(-0.05f, 0.05f));
            }
            if (tree.High)
            {
                // A curly tendril or two (High detail's small extras, from its own draws).
                TreeRandom fine = tree.Fine;
                Vector3 from = Vector3.Lerp(path[2], path[3], fine.Range(0f, 1f));
                Vector3 c = from + side * 0.04f + Vector3.up * 0.06f;
                var curl = new Vector3[6];
                for (int k = 0; k < curl.Length; k++)
                {
                    float a = k * 1.3f;
                    float rr = 0.03f * (1f - k / 7f);
                    curl[k] = k == 0 ? from : c + (side * Mathf.Cos(a) + Vector3.up * Mathf.Sin(a)) * rr + outward * (0.01f * k);
                }
                tree.AddStalk(TreeShapes.Tube(curl, new[] { 0.0025f, 0.0022f, 0.002f, 0.0018f, 0.0015f, 0.0012f }, 3, 0f, fine));
            }
            if (i < 3 || rng.Chance(0.5f))
            {
                Vector3 at = Vector3.Lerp(path[2], path[4], rng.Range(0.2f, 0.7f)) + side * (rng.Chance(0.5f) ? 0.13f : -0.13f);
                at.y = 0f;
                tree.FruitAt(at, Vector3.up, rng.Range(0.85f, 1.1f));
            }
        }
    }

    private static void BuildCorn(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        TreeSwatch leaf = TreeSwatch.GrassBlade;
        // A few tall stalks, long arching leaves on alternate sides, a tassel on top and cobs leaning out half way up.
        int stalks = rng.Range(3, 5);
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < stalks; i++)
        {
            Vector3 foot = i == 0 ? Vector3.zero : Horizontal(yaw0 + i * Mathf.PI * 2f / (stalks - 1)) * rng.Range(0.18f, 0.28f);
            float h = rng.Range(1.7f, 2.2f);
            Vector3 top = foot + rng.OnCircle() * 0.06f + Vector3.up * h;
            Vector3[] path = Arc(foot, top, 0.03f);
            Stalk(tree, path, 0.02f, 0.01f, TreeSwatch.PlantStem, 0.05f);
            int leaves = rng.Range(9, 13);
            float yaw = rng.Range(0f, Mathf.PI * 2f);
            for (int k = 0; k < leaves; k++)
            {
                float t = Mathf.Lerp(0.06f, 0.84f, k / (float)(leaves - 1));
                Vector3 at = TreeShapes.PointAtHeight(path, foot.y + h * t);
                yaw += Mathf.PI + rng.Range(-0.4f, 0.4f);
                tree.AddLeaves(PlantLeaf(tree, at, Lean(Horizontal(yaw), rng.Range(0.45f, 0.8f)), rng.Range(0.7f, 1f) * (1.1f - 0.4f * t), rng.Range(0.08f, 0.1f),
                    rng.Range(0.25f, 0.4f), LeafShape.Strap, 0.15f, rng.Range(-0.5f, 0.5f)), leaf, rng.Range(-0.05f, 0.05f));
            }
            for (int k = 0; k < 5; k++)
            {
                Vector3 dir = (Vector3.up + Horizontal(rng.Range(0f, Mathf.PI * 2f)) * rng.Range(0.3f, 0.7f)).normalized;
                Stalk(tree, new[] { top - Vector3.up * 0.02f, top + dir * rng.Range(0.12f, 0.2f) }, 0.003f, 0.0015f, TreeSwatch.Straw);
            }
            int cobs = rng.Range(1, 3);
            for (int c = 0; c < cobs; c++)
            {
                Vector3 at = TreeShapes.PointAtHeight(path, foot.y + h * rng.Range(0.4f, 0.6f));
                Vector3 outward = Horizontal(rng.Range(0f, Mathf.PI * 2f));
                tree.FruitAt(at + outward * 0.02f, Vector3.up + outward * 0.55f, rng.Range(0.9f, 1.1f));
            }
        }
    }

    private static void BuildWheat(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        TreeSwatch leaf = TreeSwatch.GrassBlade;
        // A patch of slender stalks, two thin leaves low on each, an ear on every top (the produce).
        int stalks = rng.Range(18, 28);
        for (int i = 0; i < stalks; i++)
        {
            Vector3 foot = rng.OnCircle() * (0.22f * Mathf.Sqrt(rng.Value));
            float h = rng.Range(0.7f, 0.95f);
            Vector3 top = foot + rng.OnCircle() * rng.Range(0.02f, 0.08f) + Vector3.up * h;
            Vector3[] path = Arc(foot, top, 0.02f);
            Stalk(tree, path, 0.0028f, 0.002f);
            LeavesUp(tree, path, 2, 0.15f, 0.45f, false, 0.18f, 0.012f, 0.9f, 0.45f, LeafShape.Strap, leaf, 0f, 0.8f);
            tree.FruitAt(top, (top - path[1]).normalized * 0.3f + Vector3.up, rng.Range(0.85f, 1.1f));
        }
    }

    private static void BuildBean(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        TreeSwatch leaf = TreeSwatch.HerbLeaf;
        // A pole with one or two vines twining up it, leaves of three leaflets on stalks out from the vines, pods hanging.
        float poleHeight = rng.Range(1.8f, 2f);
        Vector3 lean = rng.OnCircle() * 0.05f;
        Vector3 poleTop = lean + Vector3.up * poleHeight;
        tree.AddWood(Tube(tree, new[] { -Vector3.up * 0.05f, poleTop }, new[] { 0.016f, 0.012f }, 5, 0.03f, smooth: false), TreeSwatch.Stake);
        int vines = rng.Range(2, 3);
        for (int v = 0; v < vines; v++)
        {
            float phase = rng.Range(0f, Mathf.PI * 2f) + v * Mathf.PI;
            float turns = rng.Range(3.2f, 4.2f);
            float reach = rng.Range(0.85f, 0.97f);
            Vector3 Helix(float t) => Vector3.Lerp(Vector3.zero, poleTop, t * reach) + Horizontal(phase + t * turns * Mathf.PI * 2f) * 0.028f;
            int points = Mathf.CeilToInt(turns * 4f) + 1;
            var path = new Vector3[points];
            for (int k = 0; k < points; k++)
                path[k] = Helix(k / (float)(points - 1));
            Stalk(tree, path, 0.0042f, 0.003f);
            int leaves = rng.Range(20, 25);
            for (int k = 0; k < leaves; k++)
            {
                float t = Mathf.Lerp(0.04f, 0.98f, k / (float)(leaves - 1)) + rng.Range(-0.015f, 0.015f);
                Vector3 at = Helix(t);
                Vector3 outward = Horizontal(phase + t * turns * Mathf.PI * 2f);
                Vector3 tip = at + outward * rng.Range(0.12f, 0.2f) + Vector3.up * rng.Range(-0.03f, 0.06f);
                Trefoil(tree, at, tip, rng.Range(0.12f, 0.155f), LeafShape.Heart, leaf, 0.0025f, 0.1f);
            }
            int pods = rng.Range(4, 7);
            for (int k = 0; k < pods; k++)
            {
                // One to each stretch of the vine, so no two hang from the same spot.
                float t = Mathf.Lerp(0.18f, 0.9f, (k + rng.Range(0.15f, 0.85f)) / pods);
                Vector3 outward = Horizontal(phase + t * turns * Mathf.PI * 2f + 0.6f);
                tree.FruitAt(Helix(t) + outward * 0.035f, Vector3.down + outward * 0.15f, rng.Range(0.85f, 1.1f));
            }
        }
    }

    private static void BuildPepper(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        TreeSwatch leaf = TreeSwatch.Leaf;
        // A short stem forking into a bushy head of leafy branches, peppers hanging under the leaves.
        float h = rng.Range(0.55f, 0.7f);
        Vector3 fork = rng.OnCircle() * 0.02f + Vector3.up * (h * 0.3f);
        Stalk(tree, new[] { Vector3.zero, Vector3.up * (h * 0.15f), fork }, 0.011f, 0.009f);
        int branches = rng.Range(5, 7);
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < branches; i++)
        {
            Vector3 outward = Horizontal(yaw0 + i * Mathf.PI * 2f / branches + rng.Range(-0.3f, 0.3f));
            Vector3 tip = fork + outward * rng.Range(0.14f, 0.24f) + Vector3.up * (h * rng.Range(0.45f, 0.7f));
            Vector3[] path = Arc(fork, tip, 0.03f);
            Stalk(tree, path, 0.0075f, 0.004f);
            LeavesUp(tree, path, 7, 0.1f, 1f, false, 0.17f, 0.09f, 0.4f, 0.25f, LeafShape.Oval, leaf, 0.15f, 0.7f, 0.04f);
            if (i == 0 || rng.Chance(0.75f))
                tree.FruitAt(TreeShapes.PointAtHeight(path, Mathf.Lerp(fork.y, tip.y, rng.Range(0.35f, 0.7f))), Vector3.down + outward * 0.2f, rng.Range(0.9f, 1.1f));
            if (rng.Chance(0.25f))
                tree.FruitAt(TreeShapes.PointAtHeight(path, Mathf.Lerp(fork.y, tip.y, rng.Range(0.75f, 0.95f))), Vector3.down + outward * 0.3f, rng.Range(0.8f, 1f));
        }
    }

    private static void BuildStrawberry(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        TreeSwatch leaf = TreeSwatch.HerbLeaf;
        // Low clumps of leaves in threes, berries on arching stalks hanging near the ground, a runner to a young plant.
        int clumps = rng.Range(2, 4);
        for (int c = 0; c < clumps; c++)
        {
            Vector3 centre = c == 0 ? Vector3.zero : rng.OnCircle() * rng.Range(0.2f, 0.28f);
            int leaves = rng.Range(5, 8);
            float yaw0 = rng.Range(0f, Mathf.PI * 2f);
            for (int k = 0; k < leaves; k++)
            {
                Vector3 outward = Horizontal(yaw0 + k * GoldenAngle);
                Vector3 top = centre + outward * rng.Range(0.04f, 0.09f) + Vector3.up * rng.Range(0.09f, 0.15f);
                Trefoil(tree, centre, top, rng.Range(0.045f, 0.06f), LeafShape.Oval, leaf, 0.0022f, 0.15f);
            }
            int berries = rng.Range(3, 5);
            for (int k = 0; k < berries; k++)
            {
                Vector3 outward = Horizontal(rng.Range(0f, Mathf.PI * 2f));
                Vector3 tip = centre + outward * rng.Range(0.08f, 0.14f) + Vector3.up * rng.Range(0.035f, 0.06f);
                Stalk(tree, new[] { centre + Vector3.up * 0.01f, centre + outward * 0.04f + Vector3.up * 0.08f, tip }, 0.0018f, 0.0015f);
                tree.FruitAt(tip, Vector3.down + outward * 0.5f, rng.Range(0.85f, 1.1f));
            }
            if (c == 0)
            {
                Vector3 outward = Horizontal(rng.Range(0f, Mathf.PI * 2f));
                Vector3 end = centre + outward * rng.Range(0.32f, 0.4f);
                Stalk(tree, new[] { centre + Vector3.up * 0.01f, centre + outward * 0.18f + Vector3.up * 0.035f, end + Vector3.up * 0.005f }, 0.0018f, 0.0015f);
                Rosette(tree, end, 3, 0.035f, 0.025f, 0.4f, 0.9f, 0.1f, LeafShape.Oval, leaf, 0.15f, 0.05f);
            }
        }
    }
}
