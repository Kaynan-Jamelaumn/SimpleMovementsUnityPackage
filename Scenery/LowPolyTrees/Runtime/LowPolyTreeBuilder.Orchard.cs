using UnityEngine;

// The fruit trees and berry bushes: apple, pear, cherry, plum, peach, orange and lemon trees, and blueberry, raspberry,
// blackberry and redcurrant bushes (the coconut palm is the palm's twin). Their fruit is not part of the mesh: each tree
// records where its fruit hangs (LowPolyTreeMeshData.FruitPoints) - on the outside of its leaf clusters, mostly low and to
// the side, at the end of a thin twig - so the fruit can be drawn on its own, grow, ripen, be picked and fall. The thin
// twigs inside the clusters, hidden by the leaves, give the trees that shed their leaves a twiggy crown when bare.
public static partial class LowPolyTreeBuilder
{
    /// <summary>The radius of the thin twigs that fan out inside a fruit tree's clusters and hold its fruit.</summary>
    private const float FruitTwig = 0.012f;

    /// <summary>How an orchard tree grows: the shared plan of the apple, pear, cherry, plum and peach trees.</summary>
    private struct OrchardPlan
    {
        public TreeSwatch Bark, Leaf;
        /// <summary>The height of the fork (the first tier of branches on a tree with a leader).</summary>
        public float TrunkMin, TrunkMax;
        public float RadiusMin, RadiusMax;
        /// <summary>The number of scaffold limbs (the upper bound is not included).</summary>
        public int LimbsMin, LimbsMax;
        public float LimbMin, LimbMax;
        /// <summary>How steeply the limbs climb: height gained per metre out.</summary>
        public float RiseMin, RiseMax;
        /// <summary>How far apart (radians) the two branches at the end of each limb fork.</summary>
        public float SpreadMin, SpreadMax;
        public float BranchMin, BranchMax;
        public float ClusterMin, ClusterMax;
        /// <summary>A cluster's height as a share of its width.</summary>
        public float Squash;
        /// <summary>How far the outer branch of each pair may bow down under its crop (per metre out).</summary>
        public float Droop;
        /// <summary>A trunk running on up through the crown with tiers of branches round it (a pear), to this height.</summary>
        public float LeaderMin, LeaderMax;
        /// <summary>No cluster over the fork: an open vase of limbs (a peach).</summary>
        public bool OpenCentre;
        /// <summary>A second, smaller cluster half way along each branch (long, leafy shoots).</summary>
        public bool Double;
        /// <summary>The extra clusters filling the crown.</summary>
        public int Fillers;
        public int Fruit;
        public float Spacing;
        public float LeafShade;
        /// <summary>Glowing embers set in the trunk's bark (a fantasy tree's), in <see cref="Glow"/>.</summary>
        public int Embers;
        public TreeSwatch Glow;
    }

    private static void BuildAppleTree(Assembly tree) => BuildOrchard(tree, new OrchardPlan
    {
        Bark = TreeSwatch.OrchardBark, Leaf = TreeSwatch.Leaf,
        TrunkMin = 1.0f, TrunkMax = 1.3f, RadiusMin = 0.14f, RadiusMax = 0.18f,
        LimbsMin = 3, LimbsMax = 6, LimbMin = 1.1f, LimbMax = 1.4f, RiseMin = 0.85f, RiseMax = 1.2f,
        SpreadMin = 0.35f, SpreadMax = 0.75f, BranchMin = 0.7f, BranchMax = 0.95f,
        ClusterMin = 0.76f, ClusterMax = 0.88f, Squash = 0.82f, Droop = 0.3f,
        Fillers = 2, Fruit = 36, Spacing = 0.3f,
    });

    private static void BuildPearTree(Assembly tree) => BuildOrchard(tree, new OrchardPlan
    {
        Bark = TreeSwatch.OrchardBark, Leaf = TreeSwatch.Leaf,
        TrunkMin = 1.1f, TrunkMax = 1.4f, RadiusMin = 0.14f, RadiusMax = 0.17f,
        LimbsMin = 7, LimbsMax = 10, LimbMin = 0.95f, LimbMax = 1.3f, RiseMin = 0.8f, RiseMax = 1.25f,
        SpreadMin = 0.3f, SpreadMax = 0.6f, BranchMin = 0.6f, BranchMax = 0.85f,
        ClusterMin = 0.62f, ClusterMax = 0.74f, Squash = 0.95f, Droop = 0.12f,
        LeaderMin = 4.6f, LeaderMax = 5.4f,
        Fillers = 2, Fruit = 32, Spacing = 0.28f, LeafShade = -0.03f,
    });

    private static void BuildCherryTree(Assembly tree) => BuildOrchard(tree, new OrchardPlan
    {
        Bark = TreeSwatch.CherryBark, Leaf = TreeSwatch.Leaf,
        TrunkMin = 1.3f, TrunkMax = 1.7f, RadiusMin = 0.16f, RadiusMax = 0.2f,
        LimbsMin = 4, LimbsMax = 6, LimbMin = 1.5f, LimbMax = 1.85f, RiseMin = 0.8f, RiseMax = 1.1f,
        SpreadMin = 0.45f, SpreadMax = 0.85f, BranchMin = 0.85f, BranchMax = 1.1f,
        ClusterMin = 0.82f, ClusterMax = 0.95f, Squash = 0.78f, Droop = 0.22f,
        Fillers = 3, Fruit = 40, Spacing = 0.22f,
    });

    private static void BuildPlumTree(Assembly tree) => BuildOrchard(tree, new OrchardPlan
    {
        Bark = TreeSwatch.DarkBark, Leaf = TreeSwatch.Leaf,
        TrunkMin = 0.9f, TrunkMax = 1.2f, RadiusMin = 0.12f, RadiusMax = 0.16f,
        LimbsMin = 4, LimbsMax = 7, LimbMin = 1.0f, LimbMax = 1.35f, RiseMin = 0.95f, RiseMax = 1.3f,
        SpreadMin = 0.4f, SpreadMax = 0.8f, BranchMin = 0.65f, BranchMax = 0.9f,
        ClusterMin = 0.68f, ClusterMax = 0.8f, Squash = 0.88f, Droop = 0.28f,
        Fillers = 3, Fruit = 34, Spacing = 0.25f, LeafShade = -0.04f,
    });

    private static void BuildPeachTree(Assembly tree) => BuildOrchard(tree, new OrchardPlan
    {
        Bark = TreeSwatch.CherryBark, Leaf = TreeSwatch.Leaf,
        TrunkMin = 0.65f, TrunkMax = 0.9f, RadiusMin = 0.12f, RadiusMax = 0.15f,
        LimbsMin = 3, LimbsMax = 5, LimbMin = 1.25f, LimbMax = 1.55f, RiseMin = 0.75f, RiseMax = 1.0f,
        SpreadMin = 0.4f, SpreadMax = 0.8f, BranchMin = 0.75f, BranchMax = 1.0f,
        ClusterMin = 0.6f, ClusterMax = 0.7f, Squash = 0.74f, Droop = 0.3f,
        OpenCentre = true, Double = true,
        Fillers = 3, Fruit = 28, Spacing = 0.27f, LeafShade = 0.04f,
    });

    /// <summary>
    /// An orchard tree: a short trunk forking into scaffold limbs (or, with a leader, a trunk on up through the crown with
    /// tiers of limbs round it), each limb forking into two branches - one climbing, one reaching out and bowing a little
    /// under its crop - with a cluster at every branch tip; a cluster over the fork, a few filling the gaps, and fruit hung
    /// round the low and outer sides of the clusters.
    /// </summary>
    private static void BuildOrchard(Assembly tree, OrchardPlan plan)
    {
        TreeRandom rng = tree.Shape;
        float trunkHeight = rng.Range(plan.TrunkMin, plan.TrunkMax);
        float r0 = rng.Range(plan.RadiusMin, plan.RadiusMax);
        Vector3 lean = rng.OnCircle() * rng.Range(0.04f, 0.18f);
        float cluster = rng.Range(plan.ClusterMin, plan.ClusterMax);
        bool leader = plan.LeaderMax > 0f;
        float leaderHeight = leader ? rng.Range(plan.LeaderMin, plan.LeaderMax) : 0f;

        Vector3 fork = new Vector3(lean.x, trunkHeight, lean.z);
        Vector3[] trunk;
        if (leader)
        {
            // A straight trunk on up through the crown to a point.
            trunk = new[]
            {
                Vector3.zero,
                new Vector3(0f, trunkHeight * 0.2f, 0f),
                fork + rng.OnCircle() * 0.04f,
                new Vector3(lean.x * 1.3f, Mathf.Lerp(trunkHeight, leaderHeight, 0.45f), lean.z * 1.3f) + rng.OnCircle() * 0.06f,
                new Vector3(lean.x * 1.5f, leaderHeight, lean.z * 1.5f),
            };
            tree.AddWood(Tube(tree, trunk, new[] { r0 * 1.5f, r0 * 1.1f, r0 * 0.92f, r0 * 0.55f, r0 * 0.3f }, 7, 0.07f, true), plan.Bark);
        }
        else
        {
            // A short, slightly crooked trunk up to the fork, and a stub on into the crown.
            trunk = new[]
            {
                Vector3.zero,
                new Vector3(0f, trunkHeight * 0.18f, 0f),
                new Vector3(lean.x * 0.4f, trunkHeight * 0.6f, lean.z * 0.4f) + rng.OnCircle() * 0.04f,
                fork,
                fork + Vector3.up * 0.45f + lean * 0.4f,
            };
            tree.AddWood(Tube(tree, trunk, new[] { r0 * 1.5f, r0 * 1.12f, r0, r0 * 0.86f, r0 * 0.5f }, 7, 0.07f, true), plan.Bark);
        }
        RootFlares(tree, Vector3.zero, r0 * 1.15f, rng.Range(4, 6), 0.45f, plan.Bark);
        Vector3 top = trunk[trunk.Length - 1];

        int limbs = rng.Range(plan.LimbsMin, plan.LimbsMax);
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < limbs; i++)
        {
            float t = (i + rng.Range(0.25f, 0.75f)) / limbs;
            // Round the fork evenly, or up a leader in a spiral, shorter towards the top.
            Vector3 outward = leader ? Horizontal(yaw0 + i * GoldenAngle + rng.Range(-0.2f, 0.2f))
                : Horizontal(yaw0 + i * Mathf.PI * 2f / limbs + rng.Range(-0.3f, 0.3f));
            float length = rng.Range(plan.LimbMin, plan.LimbMax) * (leader ? 1.15f - 0.6f * t : 1f);
            // Up a leader the lowest tiers reach out flatter and the top ones climb.
            float rise = rng.Range(plan.RiseMin, plan.RiseMax) * (leader ? 0.6f + 0.8f * t : 1f);
            Vector3 start = leader
                ? TreeShapes.PointAtHeight(trunk, Mathf.Lerp(trunkHeight, leaderHeight * 0.8f, t)) - outward * (r0 * 0.2f)
                : fork + Vector3.up * rng.Range(-0.12f, 0.2f) - outward * (r0 * 0.3f);
            float thick = leader ? r0 * (0.5f - 0.2f * t) : r0 * 0.6f;
            Vector3 mid = start + outward * (length * 0.5f) + Vector3.up * (length * rise * 0.55f);
            Vector3 end = start + outward * length + Vector3.up * (length * rise * 0.85f);
            tree.AddWood(Tube(tree, new[] { start, mid, end }, new[] { thick, thick * 0.74f, thick * 0.5f }, 6, 0.06f), plan.Bark);

            Vector3 along = (end - mid).normalized;
            if (!leader && !plan.OpenCentre)
            {
                // The dome's top: a cluster over each limb, pulled in towards the middle, on a branch from the limb's end.
                float c = cluster * rng.Range(0.85f, 1f);
                Vector3 over = Vector3.Lerp(end, new Vector3(top.x, end.y, top.z), rng.Range(0.3f, 0.45f)) + Vector3.up * (cluster * rng.Range(1.05f, 1.3f));
                Vector3 twigBase = Vector3.Lerp(end, over, 0.65f);
                tree.AddWood(Tube(tree, new[] { end - along * 0.04f, Vector3.Lerp(end, twigBase, 0.5f), twigBase }, new[] { thick * 0.4f, thick * 0.25f }, 5, 0.05f, true), plan.Bark);
                FruitClump(tree, twigBase, over, c, plan.Squash, plan.Leaf, plan.Bark, 0.5f, -0.8f, 0.25f, plan.LeafShade + 0.03f);
            }
            for (int k = 0; k < 2; k++)
            {
                float spread = (k == 0 ? -1f : 1f) * rng.Range(plan.SpreadMin, plan.SpreadMax);
                Vector3 direction = TreeShapes.Rotate(along, Vector3.up, spread);
                // One branch climbs; the other reaches out and bows under its crop.
                direction = (direction + Vector3.up * (k == 0 ? rng.Range(0.25f, 0.55f) : rng.Range(-plan.Droop, 0.2f))).normalized;
                float branch = rng.Range(plan.BranchMin, plan.BranchMax) * (leader ? 1.1f - 0.4f * t : 1f);
                Vector3 tip = end + direction * branch;
                Vector3 bend = end + direction * (branch * 0.5f) + Vector3.up * (branch * 0.1f);
                tree.AddWood(Tube(tree, new[] { end - along * 0.04f, bend, tip }, new[] { thick * 0.46f, thick * 0.28f }, 5, 0.05f, true), plan.Bark);
                float c = cluster * rng.Range(0.85f, 1.05f) * (leader ? 1.08f - 0.3f * t : 1f);
                FruitClump(tree, tip, tip + Vector3.up * (c * 0.15f), c, plan.Squash, plan.Leaf, plan.Bark, 1f, -0.8f, 0.25f, plan.LeafShade);
                if (plan.Double)
                {
                    // A long shoot: a second cluster half way along, a little out to the side.
                    Vector3 side = Vector3.Cross(Vector3.up, direction).normalized * (k == 0 ? 1f : -1f);
                    float c2 = c * rng.Range(0.8f, 0.92f);
                    FruitClump(tree, bend, bend + side * (c2 * 0.4f) + Vector3.up * (c2 * 0.3f), c2, plan.Squash, plan.Leaf, plan.Bark, 1f, -0.8f, 0.25f, plan.LeafShade);
                }
            }
        }

        // The crown: a cluster over the fork (the top of a leader), a few filling its gaps, each on a branch from the
        // trunk's top. The cluster over the fork is too deep in the crown to show fruit.
        if (leader)
            FruitClump(tree, top - Vector3.up * 0.3f, top + Vector3.up * (cluster * 0.35f), cluster * 0.95f, plan.Squash * 1.15f, plan.Leaf, plan.Bark, 0.4f, -0.8f, 0.25f, plan.LeafShade + 0.05f);
        else if (!plan.OpenCentre)
            FruitClump(tree, top, top + Vector3.up * (cluster * 0.9f), cluster * 1.3f, plan.Squash, plan.Leaf, plan.Bark, 0f, shadeOffset: plan.LeafShade);
        for (int i = 0; i < plan.Fillers; i++)
        {
            float y = leader ? rng.Range(trunkHeight + 1f, leaderHeight - 0.5f) : top.y + cluster * rng.Range(0.5f, 1.15f);
            Vector3 from = leader ? TreeShapes.PointAtHeight(trunk, y - 0.4f) : top;
            float reach = leader ? cluster * rng.Range(0.8f, 1.1f) : cluster * rng.Range(plan.OpenCentre ? 1.3f : 0.9f, plan.OpenCentre ? 1.6f : 1.3f);
            Vector3 centre = new Vector3(from.x, y, from.z) + rng.OnCircle() * reach;
            Vector3 twigBase = Vector3.Lerp(from, centre, 0.7f);
            tree.AddWood(Tube(tree, new[] { from, Vector3.Lerp(from, twigBase, 0.5f) + Vector3.up * 0.1f, twigBase }, new[] { r0 * 0.24f, r0 * 0.14f }, 5, 0.05f, true), plan.Bark);
            float c = cluster * rng.Range(0.78f, 0.92f);
            FruitClump(tree, twigBase, centre, c, plan.Squash, plan.Leaf, plan.Bark, 0.6f, -0.8f, 0.25f, plan.LeafShade);
        }
        tree.Fruit(plan.Fruit, plan.Spacing, FruitTwig, plan.Bark, plan.Fruit * 3 / 4);
        if (plan.Embers > 0)
        {
            // Glowing cracks: long beads half sunk into the trunk, round it and up it to the fork.
            float yaw = rng.Range(0f, Mathf.PI * 2f);
            for (int i = 0; i < plan.Embers; i++)
            {
                float y = Mathf.Lerp(0.15f, trunkHeight * 0.95f, (i + rng.Range(0.2f, 0.8f)) / plan.Embers);
                Vector3 axis = TreeShapes.PointAtHeight(trunk, y);
                float radius = r0 * Mathf.Lerp(1.4f, 0.9f, y / trunkHeight);
                Vector3 outward = Horizontal(yaw + i * GoldenAngle);
                GlowBead(tree, axis + outward * (radius * 0.88f), rng.Range(0.025f, 0.035f), plan.Glow, rng.Range(2.2f, 3.2f));
            }
        }
    }

    /// <summary>
    /// An orange tree, or a <paramref name="lemon"/> tree: a short trunk under an evergreen dome of dense clusters reaching
    /// almost to the ground (a lemon's smaller, looser and lighter, with gaps and a few branches poking out), and fruit
    /// all round its outside - low and high: citrus fruit hangs on the outside of the crown.
    /// </summary>
    private static void BuildCitrus(Assembly tree, bool lemon)
    {
        TreeRandom rng = tree.Shape;
        TreeSwatch bark = TreeSwatch.OrchardBark, leaf = TreeSwatch.CitrusLeaf;
        float shade = lemon ? 0.08f : 0f;
        float height = rng.Range(3.9f, 4.4f) * (lemon ? 0.86f : 1f);
        float halfWidth = rng.Range(1.75f, 2.05f) * (lemon ? 0.88f : 1f);
        float forkY = rng.Range(0.6f, 0.8f);
        float halfHeight = (height - 0.8f) * 0.5f * 0.9f;
        float r0 = rng.Range(0.11f, 0.14f);
        Vector3 lean = rng.OnCircle() * rng.Range(0.03f, 0.12f);
        var centre = new Vector3(lean.x, height - halfHeight * 1.32f, lean.z);

        // A short trunk forking into three or four limbs that climb into the dome.
        Vector3 fork = new Vector3(lean.x * 0.5f, forkY, lean.z * 0.5f);
        tree.AddWood(Tube(tree, new[] { Vector3.zero, new Vector3(0f, forkY * 0.3f, 0f), fork, fork + Vector3.up * 0.35f },
            new[] { r0 * 1.45f, r0 * 1.1f, r0 * 0.95f, r0 * 0.6f }, 7, 0.07f, true), bark);
        RootFlares(tree, Vector3.zero, r0 * 1.1f, rng.Range(4, 6), 0.38f, bark);
        int limbs = rng.Range(3, 5);
        float limbYaw = rng.Range(0f, Mathf.PI * 2f);
        var limbEnds = new Vector3[limbs];
        for (int i = 0; i < limbs; i++)
        {
            Vector3 outward = Horizontal(limbYaw + i * Mathf.PI * 2f / limbs + rng.Range(-0.3f, 0.3f));
            Vector3 end = centre + outward * (halfWidth * rng.Range(0.35f, 0.5f)) + Vector3.up * (halfHeight * rng.Range(-0.1f, 0.25f));
            Vector3 mid = Vector3.Lerp(fork, end, 0.5f) + outward * 0.12f;
            tree.AddWood(Tube(tree, new[] { fork + Vector3.up * 0.1f, mid, end }, new[] { r0 * 0.6f, r0 * 0.45f, r0 * 0.3f }, 6, 0.06f), bark);
            limbEnds[i] = end;
        }

        // The dome: clusters spread over an ellipsoid (a golden spiral from low on its side to its top), each on a branch
        // from the nearest limb, and two filling its heart.
        int count = lemon ? rng.Range(11, 14) : rng.Range(14, 18);
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);
        for (int j = 0; j < count; j++)
        {
            float v = Mathf.Lerp(-0.62f, 0.95f, (j + 0.5f) / count);
            float ring = Mathf.Sqrt(Mathf.Max(0f, 1f - v * v));
            float yaw = yaw0 + j * GoldenAngle;
            var direction = new Vector3(Mathf.Cos(yaw) * ring, v, Mathf.Sin(yaw) * ring);
            Vector3 at = centre + Vector3.Scale(direction, new Vector3(halfWidth, halfHeight, halfWidth)) * rng.Range(lemon ? 0.74f : 0.7f, lemon ? 0.9f : 0.82f);
            float c = rng.Range(0.78f, 0.95f) * (lemon ? 0.84f : 1f) * (1f - 0.12f * v);
            Vector3 from = limbEnds[0];
            foreach (Vector3 end in limbEnds)
                if ((end - at).sqrMagnitude < (from - at).sqrMagnitude)
                    from = end;
            Vector3 twigBase = Vector3.Lerp(from, at, 0.75f);
            tree.AddWood(Tube(tree, new[] { from, Vector3.Lerp(from, twigBase, 0.5f) + Vector3.up * 0.06f, twigBase }, new[] { r0 * 0.24f, r0 * 0.14f }, 5, 0.05f, true), bark);
            FruitClump(tree, twigBase, at, c, 0.88f, leaf, bark, 1f, -0.7f, 0.8f, shade + rng.Range(-0.03f, 0.03f));
        }
        FruitClump(tree, fork + Vector3.up * 0.35f, centre + Vector3.up * (halfHeight * 0.2f), halfWidth * 0.62f, 1.05f, leaf, bark, 0f, shadeOffset: shade - 0.04f, twigs: 0);
        FruitClump(tree, fork + Vector3.up * 0.35f, centre - Vector3.up * (halfHeight * 0.3f), halfWidth * 0.58f, 0.85f, leaf, bark, 0f, shadeOffset: shade - 0.06f, twigs: 0);
        if (lemon)
        {
            // A few long shoots poking out of the crown.
            int shoots = rng.Range(2, 4);
            for (int i = 0; i < shoots; i++)
            {
                Vector3 from = limbEnds[rng.Range(0, limbs)];
                Vector3 outward = Horizontal(rng.Range(0f, Mathf.PI * 2f));
                Vector3 tip = centre + outward * (halfWidth * rng.Range(1.05f, 1.2f)) + Vector3.up * (halfHeight * rng.Range(0.1f, 0.7f));
                tree.AddWood(Tube(tree, new[] { from, Vector3.Lerp(from, tip, 0.55f) + Vector3.up * 0.15f, tip }, new[] { r0 * 0.2f, r0 * 0.12f }, 4, 0.05f, true), bark);
                FruitClump(tree, tip, tip + Vector3.up * 0.05f, rng.Range(0.3f, 0.38f), 0.85f, leaf, bark, 0.5f, -0.7f, 0.5f, shade + 0.03f, twigs: 0);
            }
        }
        tree.Fruit(lemon ? 26 : 30, lemon ? 0.28f : 0.3f, FruitTwig, bark, lemon ? 26 : 32);
    }

    // ------------------------------------------------------------------ berry bushes

    private static void BuildBlueberryBush(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        TreeSwatch bark = TreeSwatch.CherryBark, leaf = TreeSwatch.CypressLeaf;
        // Many thin reddish stems leaning out from the crown, leafy from a third of the way up: a cluster on every tip and
        // half way up every other stem, and a mound in the middle.
        int stems = rng.Range(6, 9);
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);
        float height = rng.Range(0.9f, 1.1f);
        for (int i = 0; i < stems; i++)
        {
            Vector3 outward = Horizontal(yaw0 + i * GoldenAngle + rng.Range(-0.2f, 0.2f));
            float h = height * rng.Range(0.75f, 1f);
            float lean = rng.Range(0.3f, 0.6f);
            Vector3 foot = outward * rng.Range(0.02f, 0.08f);
            Vector3 mid = foot + outward * (h * lean * 0.45f) + Vector3.up * (h * 0.48f);
            Vector3 tip = foot + outward * (h * lean) + Vector3.up * (h * 0.82f);
            tree.AddWood(Tube(tree, new[] { foot, mid, tip }, new[] { 0.024f, 0.017f }, 4, 0.06f, true), bark);
            float c = rng.Range(0.25f, 0.3f);
            FruitClump(tree, tip, tip + Vector3.up * (c * 0.12f), c, 0.85f, leaf, bark, 1f, -0.6f, 0.6f, 0f, 4, 1, 0.009f);
            if (i % 2 == 0)
            {
                Vector3 side = TreeShapes.Rotate(outward, Vector3.up, rng.Range(-0.8f, 0.8f));
                Vector3 at = mid + side * (c * 0.7f) + Vector3.up * 0.04f;
                FruitClump(tree, mid, at, c * rng.Range(0.85f, 0.95f), 0.85f, leaf, bark, 1f, -0.6f, 0.6f, -0.03f, 4, 1, 0.009f);
            }
        }
        FruitClump(tree, new Vector3(0f, 0.25f, 0f), new Vector3(0f, height * 0.5f, 0f), rng.Range(0.34f, 0.4f), 0.85f, leaf, bark, 0.4f, -0.3f, 0.6f, -0.06f, 4, 0);
        tree.Fruit(20, 0.13f, 0.009f, bark, 20);
    }

    private static void BuildRaspberryBush(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        TreeSwatch bark = TreeSwatch.OrchardBark, leaf = TreeSwatch.BushLeaf;
        // A thicket of upright canes from a small patch, their tops arching out a little, leafy from a third of the way up:
        // clusters on alternate sides up each cane.
        int canes = rng.Range(5, 8);
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);
        float height = rng.Range(1.35f, 1.7f);
        for (int i = 0; i < canes; i++)
        {
            Vector3 outward = Horizontal(yaw0 + i * GoldenAngle + rng.Range(-0.25f, 0.25f));
            float h = height * rng.Range(0.78f, 1f);
            Vector3 foot = outward * rng.Range(0.04f, 0.2f) + Horizontal(rng.Range(0f, Mathf.PI * 2f)) * 0.05f;
            Vector3 low = foot + outward * (h * 0.05f) + Vector3.up * (h * 0.45f);
            Vector3 high = foot + outward * (h * rng.Range(0.14f, 0.2f)) + Vector3.up * (h * 0.85f);
            Vector3 tip = foot + outward * (h * rng.Range(0.28f, 0.36f)) + Vector3.up * (h * rng.Range(0.9f, 0.96f));
            var cane = new[] { foot, low, high, tip };
            tree.AddWood(Tube(tree, cane, new[] { 0.022f, 0.019f, 0.014f }, 4, 0.05f, true), bark, Assembly.Paint.Bark, 0.12f);
            Vector3 side = Vector3.Cross(Vector3.up, outward);
            int clusters = rng.Range(2, 4);
            for (int k = 0; k < clusters; k++)
            {
                // From a third of the way up to the tip, on alternate sides.
                float t = Mathf.Lerp(0.38f, 0.92f, (k + 0.5f) / clusters);
                Vector3 at = TreeShapes.PointAtHeight(cane, foot.y + h * t);
                float c = rng.Range(0.19f, 0.23f) * (1.1f - 0.2f * t);
                Vector3 offset = (side * (k % 2 == 0 ? 1f : -1f) + outward * 0.6f).normalized * (c * 0.55f);
                FruitClump(tree, at, at + offset, c, 0.95f, leaf, bark, 1f, -0.85f, 0.1f, -0.02f * k, 4, 1, 0.009f);
            }
        }
        tree.Fruit(18, 0.12f, 0.008f, bark, 18);
    }

    private static void BuildBlackberryBush(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        TreeSwatch bark = TreeSwatch.CherryBark, leaf = TreeSwatch.BushLeaf;
        // Long canes rising from a leafy mound in the middle, arching out over and back down towards the ground, leafy all
        // along the arch to their tips.
        int canes = rng.Range(5, 7);
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < canes; i++)
        {
            Vector3 outward = Horizontal(yaw0 + i * Mathf.PI * 2f / canes + rng.Range(-0.3f, 0.3f));
            float h = rng.Range(0.95f, 1.25f);
            float reach = rng.Range(0.95f, 1.2f);
            Vector3 foot = outward * rng.Range(0.02f, 0.1f);
            var path = new[]
            {
                foot,
                foot + outward * (reach * 0.1f) + Vector3.up * (h * 0.55f),
                foot + outward * (reach * 0.4f) + Vector3.up * h,
                foot + outward * (reach * 0.75f) + Vector3.up * (h * 0.72f),
                foot + outward * reach + Vector3.up * rng.Range(0.3f, 0.38f),
            };
            tree.AddWood(Tube(tree, path, new[] { 0.026f, 0.023f, 0.019f, 0.014f }, 4, 0.05f, true), bark);
            float c = rng.Range(0.26f, 0.31f);
            FruitClump(tree, path[2], path[2] + Vector3.up * (c * 0.2f), c, 0.85f, leaf, bark, 1f, -0.7f, 0.45f, -0.04f, 4, 1, 0.009f);
            FruitClump(tree, path[3], path[3] + Vector3.up * (c * 0.1f), c * rng.Range(0.85f, 0.95f), 0.85f, leaf, bark, 1f, -0.7f, 0.45f, -0.02f, 4, 1, 0.009f);
            float tipCluster = c * rng.Range(0.75f, 0.85f);
            if (i % 2 == 0)
                FruitClump(tree, path[4], path[4] + Vector3.up * (c * 0.05f), tipCluster, 0.85f, leaf, bark, 1f, -0.5f, 0.6f, 0f, 4, 0);
        }
        FruitClump(tree, new Vector3(0f, 0.3f, 0f), new Vector3(0f, 0.55f, 0f), rng.Range(0.48f, 0.56f), 0.8f, leaf, bark, 0.4f, -0.4f, 0.6f, -0.06f, 5, 0);
        tree.Fruit(24, 0.13f, 0.009f, bark, 20);
    }

    private static void BuildRedcurrantBush(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        TreeSwatch bark = TreeSwatch.OrchardBark, leaf = TreeSwatch.Leaf;
        // An upright vase of stems from one crown, each with a side branch, leafy from a third of the way up; currants
        // hang in strings under the clusters.
        int stems = rng.Range(5, 8);
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < stems; i++)
        {
            Vector3 outward = Horizontal(yaw0 + i * Mathf.PI * 2f / stems + rng.Range(-0.3f, 0.3f));
            float h = rng.Range(1.0f, 1.25f);
            Vector3 foot = outward * rng.Range(0.02f, 0.08f);
            Vector3 mid = foot + outward * rng.Range(0.14f, 0.22f) + Vector3.up * (h * 0.48f);
            Vector3 tip = foot + outward * rng.Range(0.32f, 0.45f) + Vector3.up * (h * 0.88f);
            tree.AddWood(Tube(tree, new[] { foot, mid, tip }, new[] { 0.026f, 0.019f }, 4, 0.05f, true), bark, Assembly.Paint.Bark, 0.06f);
            Vector3 side = TreeShapes.Rotate(outward, Vector3.up, (i % 2 == 0 ? 1f : -1f) * rng.Range(0.5f, 0.9f));
            Vector3 sideTip = mid + side * rng.Range(0.26f, 0.34f) + Vector3.up * rng.Range(0.1f, 0.18f);
            tree.AddWood(Tube(tree, new[] { mid, Vector3.Lerp(mid, sideTip, 0.5f) + Vector3.up * 0.03f, sideTip }, new[] { 0.017f, 0.012f }, 3, 0.05f, true), bark, Assembly.Paint.Bark, 0.06f);
            float c = rng.Range(0.24f, 0.29f);
            FruitClump(tree, tip, tip + Vector3.up * (c * 0.1f), c, 0.82f, leaf, bark, 1f, -0.95f, -0.1f, 0.04f, 4, 1, 0.009f);
            FruitClump(tree, sideTip, sideTip + Vector3.up * 0.02f, c * rng.Range(0.85f, 0.95f), 0.82f, leaf, bark, 1f, -0.95f, -0.1f, 0.06f, 4, 1, 0.009f);
        }
        FruitClump(tree, new Vector3(0f, 0.3f, 0f), new Vector3(0f, 0.55f, 0f), rng.Range(0.34f, 0.4f), 0.85f, leaf, bark, 0.4f, -0.95f, -0.2f, 0.02f, 4, 0);
        tree.Fruit(16, 0.15f, 0.009f, bark, 18);
    }

    /// <summary>
    /// A cluster of a fruit tree or bush round <paramref name="centre"/>, radius <paramref name="r"/> (its height
    /// <paramref name="squash"/> times that), recorded for the fruit (<see cref="Assembly.Cluster"/>: fruit hangs from it
    /// with <paramref name="weight"/> above 0, between the heights <paramref name="low"/> and <paramref name="high"/>),
    /// and <paramref name="twigs"/> thin twigs fanning out through it from <paramref name="twigBase"/>: hidden by the
    /// leaves, they hold the tree's shape when it is bare.
    /// </summary>
    private static void FruitClump(Assembly tree, Vector3 twigBase, Vector3 centre, float r, float squash, TreeSwatch leaf, TreeSwatch bark, float weight,
        float low = -0.75f, float high = 0.12f, float shadeOffset = 0f, int maxBunch = 10, int twigs = 2, float twigRadius = FruitTwig)
    {
        var radii = new Vector3(r, r * squash, r);
        AddClump(tree, centre, radii, leaf, 3, 0.22f, 0.12f, shadeOffset, maxBunch);
        tree.Cluster(centre, radii, weight, twigBase, low, high);
        TreeRandom rng = tree.Shape;
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < twigs; i++)
        {
            float yaw = yaw0 + i * Mathf.PI * 2f / twigs + rng.Range(-0.5f, 0.5f);
            float v = rng.Range(-0.1f, 0.75f);
            float ring = Mathf.Sqrt(1f - v * v);
            Vector3 tip = centre + Vector3.Scale(new Vector3(Mathf.Cos(yaw) * ring, v, Mathf.Sin(yaw) * ring), radii) * rng.Range(0.72f, 0.88f);
            Vector3 mid = Vector3.Lerp(twigBase, tip, 0.5f) + Vector3.up * (Vector3.Distance(twigBase, tip) * 0.06f);
            tree.AddWood(Tube(tree, new[] { twigBase, mid, tip }, new[] { twigRadius, twigRadius * 0.65f }, 3, 0.04f, true, smooth: false), bark);
        }
    }
}
