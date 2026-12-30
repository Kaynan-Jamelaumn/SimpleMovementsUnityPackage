using System.Collections.Generic;
using UnityEngine;

// The stylized trees, whose leaves are shapes instead of lumpy clusters: blocks (a cube tree), stacked square pyramids (a
// pyramid tree), hexagonal columns (a column tree), flat octagonal pads (a cloud tree) and pointed crystals (a crystal
// tree, whose crystals are solid and collide by default). At High and Ultra detail the shapes get bevelled edges and
// rounder corners; they fill the same space at every detail.
public static partial class LowPolyTreeBuilder
{
    // ------------------------------------------------------------------ cube tree

    private static void BuildCubeTree(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        float trunkHeight = rng.Range(2.4f, 3.0f);
        float r0 = rng.Range(0.26f, 0.32f);
        Vector3 lean = rng.OnCircle() * rng.Range(0.05f, 0.25f);
        Vector3 fork = new Vector3(lean.x, trunkHeight, lean.z);
        var trunk = new[]
        {
            Vector3.zero,
            new Vector3(0f, trunkHeight * 0.15f, 0f),
            lean * 0.4f + Vector3.up * (trunkHeight * 0.6f),
            fork,
            fork + Vector3.up * 0.9f,
        };
        tree.AddWood(Tube(tree, trunk, new[] { r0 * 1.45f, r0 * 1.05f, r0 * 0.9f, r0 * 0.75f, r0 * 0.55f }, 6, 0.05f), TreeSwatch.Bark);
        RootFlares(tree, Vector3.zero, r0 * 1.15f, rng.Range(3, 5), 0.6f, TreeSwatch.Bark);

        // A big block over the fork, a block at the end of every branch and one on top.
        float big = rng.Range(1.2f, 1.4f);
        Vector3 core = fork + Vector3.up * (big * 0.85f);
        AddBlock(tree, core, big, TreeSwatch.LimeLeaf);
        int branches = rng.Range(3, 5);
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < branches; i++)
        {
            Vector3 outward = Horizontal(yaw0 + i * Mathf.PI * 2f / branches + rng.Range(-0.3f, 0.3f));
            float length = rng.Range(1.5f, 2.0f);
            float rise = rng.Range(0.5f, 1.2f);
            Vector3 start = Vector3.Lerp(trunk[2], fork, rng.Range(0.5f, 1f));
            Vector3 end = start + outward * length + Vector3.up * rise;
            Vector3 elbow = start + outward * (length * 0.5f) + Vector3.up * (rise * 0.25f);
            tree.AddWood(Tube(tree, new[] { start - outward * (r0 * 0.3f), elbow, end }, new[] { r0 * 0.5f, r0 * 0.35f, r0 * 0.25f }, 5, 0.05f), TreeSwatch.Bark);
            float size = rng.Range(0.75f, 1.0f);
            AddBlock(tree, end + Vector3.up * (size * 0.55f), size, TreeSwatch.LimeLeaf);
        }
        float crown = rng.Range(0.8f, 0.95f);
        AddBlock(tree, core + rng.OnCircle() * (big * 0.25f) + Vector3.up * (big + crown * 0.75f), crown, TreeSwatch.LimeLeaf);
    }

    /// <summary>
    /// A block of leaves: a box of about <paramref name="size"/> half-size round <paramref name="centre"/>, turned about
    /// the vertical and tipped a little; sharp at Low detail, its edges rounded at High (more finely at Ultra).
    /// </summary>
    private static void AddBlock(Assembly tree, Vector3 centre, float size, TreeSwatch green)
    {
        TreeRandom rng = tree.Shape;
        float yaw = rng.Range(0f, Mathf.PI * 2f);
        Vector3 y = (Vector3.up + rng.OnCircle() * rng.Range(0f, 0.16f)).normalized;
        Vector3 x = Horizontal(yaw);
        x = (x - y * Vector3.Dot(x, y)).normalized;
        Vector3 z = Vector3.Cross(x, y);
        var half = new Vector3(size * rng.Range(0.92f, 1.08f), size * rng.Range(0.82f, 0.98f), size * rng.Range(0.92f, 1.08f));
        int steps = tree.Ultra ? 2 : tree.High ? 1 : 0;
        tree.AddLeaves(TreeShapes.RoundedBox(centre, x, y, z, half, size * 0.17f, steps), green);
    }

    // ------------------------------------------------------------------ pyramid tree

    private static void BuildPyramidTree(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        float r0 = rng.Range(0.2f, 0.26f);
        int tiers = rng.Range(4, 6);
        float bottom = rng.Range(1.1f, 1.5f);
        float width = rng.Range(2.1f, 2.5f);
        float tall = rng.Range(1.9f, 2.3f);
        float yaw = rng.Range(0f, Mathf.PI * 2f);
        float turn = rng.Range(0.55f, 0.85f) * (rng.Chance(0.5f) ? 1f : -1f);
        Vector3 lean = rng.OnCircle() * rng.Range(0f, 0.15f);

        // Square pyramids stacked up the trunk, each turned against the one below and overlapping it, smaller towards the
        // pointed top.
        var feet = new Vector3[tiers];
        var halves = new float[tiers];
        var heights = new float[tiers];
        float y = bottom;
        for (int i = 0; i < tiers; i++)
        {
            float f = i / (float)(tiers - 1);
            halves[i] = width * Mathf.Lerp(1f, 0.36f, f);
            heights[i] = tall * Mathf.Lerp(1f, 0.8f, f) * (i == tiers - 1 ? 1.25f : 1f);
            feet[i] = lean * (y / (bottom + tall * tiers * 0.5f)) + Vector3.up * y;
            y += heights[i] * 0.5f;
        }
        var trunk = new[] { Vector3.zero, Vector3.up * (bottom * 0.5f), feet[0], feet[tiers - 1] + Vector3.up * 0.3f };
        tree.AddWood(Tube(tree, trunk, new[] { r0 * 1.4f, r0 * 1.05f, r0 * 0.9f, r0 * 0.5f }, 6, 0.05f), TreeSwatch.Bark);
        RootFlares(tree, Vector3.zero, r0 * 1.1f, rng.Range(3, 5), 0.5f, TreeSwatch.Bark);
        for (int i = 0; i < tiers; i++)
            AddPyramidTier(tree, feet[i], halves[i], heights[i], yaw + i * turn, TreeSwatch.JadeLeaf);
    }

    /// <summary>
    /// A square pyramid of leaves standing on <paramref name="foot"/>: its corners <paramref name="half"/> from its axis,
    /// <paramref name="height"/> tall, turned by <paramref name="yaw"/>. Its corners are cut at Low detail; at High they
    /// are rounded and it gets a rim (a short skirt); at Ultra rounder corners still and slightly full faces.
    /// </summary>
    private static void AddPyramidTier(Assembly tree, Vector3 foot, float half, float height, float yaw, TreeSwatch green)
    {
        float skirt = Mathf.Min(0.16f, height * 0.08f);
        Vector2[] outline;
        Vector2[] rings;
        if (tree.Ultra)
        {
            outline = TreeShapes.Polygon(4, yaw, 0.12f, 3);
            rings = new[] { new Vector2(half * 0.93f, 0f), new Vector2(half, skirt * 0.6f), new Vector2(half, skirt), new Vector2(half * 0.515f, skirt + (height - skirt) * 0.5f) };
        }
        else if (tree.High)
        {
            outline = TreeShapes.Polygon(4, yaw, 0.12f, 2);
            rings = new[] { new Vector2(half * 0.94f, 0f), new Vector2(half, skirt) };
        }
        else
        {
            outline = TreeShapes.Polygon(4, yaw, 0.12f, 1);
            rings = new[] { new Vector2(half, 0f) };
        }
        tree.AddLeaves(TreeShapes.Stack(foot, Vector3.up, Vector3.right, outline, rings, height), green);
    }

    // ------------------------------------------------------------------ column tree

    private static void BuildColumnTree(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        float r0 = rng.Range(0.18f, 0.23f);
        float crownBase = rng.Range(1.5f, 2.0f);
        float top = rng.Range(8.2f, 9.2f);
        Vector3 lean = rng.OnCircle() * rng.Range(0f, 0.15f);
        var trunk = new[] { Vector3.zero, Vector3.up * 0.3f, lean * 0.5f + Vector3.up * crownBase, lean + Vector3.up * (crownBase + 1.6f) };
        tree.AddWood(Tube(tree, trunk, new[] { r0 * 1.45f, r0 * 1.05f, r0 * 0.9f, r0 * 0.6f }, 6, 0.05f), TreeSwatch.Bark);
        RootFlares(tree, Vector3.zero, r0 * 1.1f, rng.Range(3, 5), 0.45f, TreeSwatch.Bark);

        // The tallest column in the middle, shorter ones round it, leaning out a little.
        Vector3 middle = lean * 0.5f + Vector3.up * crownBase;
        AddColumn(tree, middle, Vector3.up, rng.Range(0.6f, 0.72f), top - crownBase, rng.Range(0f, Mathf.PI), TreeSwatch.Leaf);
        int count = rng.Range(5, 9);
        float yaw = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < count; i++)
        {
            yaw += GoldenAngle + rng.Range(-0.25f, 0.25f);
            Vector3 outward = Horizontal(yaw);
            float distance = rng.Range(0.55f, 0.85f);
            float radius = rng.Range(0.38f, 0.55f);
            float foot = crownBase + rng.Range(0.15f, 1.3f);
            float length = (top - crownBase) * rng.Range(0.5f, 0.85f) - (foot - crownBase) * 0.5f;
            Vector3 axis = (Vector3.up + outward * rng.Range(0.02f, 0.08f)).normalized;
            AddColumn(tree, middle + outward * distance + Vector3.up * (foot - crownBase), axis, radius, length, rng.Range(0f, Mathf.PI), TreeSwatch.Leaf);
        }
    }

    /// <summary>
    /// A hexagonal column of leaves from <paramref name="foot"/> along <paramref name="axis"/>, <paramref name="length"/>
    /// long, its corners <paramref name="radius"/> from the axis. Flat-ended at Low detail; at High its ends are bevelled
    /// and its top rises to a low point; at Ultra its edges are chamfered too and its ends bevelled twice.
    /// </summary>
    private static void AddColumn(Assembly tree, Vector3 foot, Vector3 axis, float radius, float length, float twist, TreeSwatch green)
    {
        Vector3 right = TreeShapes.AnyPerpendicular(axis);
        float bevel = Mathf.Min(0.14f, length * 0.05f);
        Vector2[] outline;
        Vector2[] rings;
        float? tip = null;
        if (tree.Ultra)
        {
            outline = TreeShapes.Polygon(6, twist, 0.08f, 1);
            rings = new[]
            {
                new Vector2(radius * 0.8f, 0f), new Vector2(radius * 0.95f, bevel * 0.3f), new Vector2(radius, bevel),
                new Vector2(radius, length - bevel * 1.2f), new Vector2(radius * 0.96f, length - bevel * 0.55f), new Vector2(radius * 0.84f, length - bevel * 0.15f),
            };
            tip = length;
        }
        else if (tree.High)
        {
            outline = TreeShapes.Polygon(6, twist);
            rings = new[] { new Vector2(radius * 0.82f, 0f), new Vector2(radius, bevel), new Vector2(radius, length - bevel), new Vector2(radius * 0.86f, length - bevel * 0.25f) };
            tip = length;
        }
        else
        {
            outline = TreeShapes.Polygon(6, twist);
            rings = new[] { new Vector2(radius, 0f), new Vector2(radius, length) };
        }
        tree.AddLeaves(TreeShapes.Stack(foot, axis, right, outline, rings, tip), green);
    }

    // ------------------------------------------------------------------ cloud tree

    private static void BuildCloudTree(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        float height = rng.Range(4.2f, 4.8f);
        float r0 = rng.Range(0.22f, 0.28f);
        Vector3 swayA = rng.OnCircle() * rng.Range(0.4f, 0.65f), swayB = rng.OnCircle() * rng.Range(0.2f, 0.35f);
        // A trunk twisting up in an S.
        const int segments = 6;
        var trunk = new List<Vector3>(segments + 1);
        var radii = new List<float>(segments + 1);
        for (int j = 0; j <= segments; j++)
        {
            float t = j / (float)segments;
            trunk.Add(Vector3.up * (height * t) + swayA * Mathf.Sin(Mathf.PI * t) + swayB * Mathf.Sin(2f * Mathf.PI * t));
            radii.Add(r0 * Mathf.Lerp(1.5f, 0.45f, t));
        }
        tree.AddWood(Tube(tree, trunk, radii, 7, 0.06f), TreeSwatch.Bark);
        RootFlares(tree, Vector3.zero, r0 * 1.2f, rng.Range(4, 6), 0.6f, TreeSwatch.Bark);

        // Branches reaching out level from along the trunk, each holding a cloud of pads; another cloud on top.
        int branches = rng.Range(4, 6);
        float yaw = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < branches; i++)
        {
            yaw += GoldenAngle + rng.Range(-0.3f, 0.3f);
            Vector3 outward = Horizontal(yaw);
            float t = Mathf.Lerp(0.38f, 0.82f, (i + rng.Range(0f, 0.6f)) / branches);
            int at = Mathf.Clamp(Mathf.RoundToInt(t * segments), 1, segments - 1);
            Vector3 start = trunk[at];
            float length = rng.Range(1.5f, 2.2f) * (1f - 0.3f * t);
            Vector3 end = start + outward * length + Vector3.up * rng.Range(0.15f, 0.55f);
            Vector3 elbow = start + outward * (length * 0.45f) + Vector3.up * rng.Range(0.25f, 0.5f);
            float branch = radii[at] * 0.55f;
            tree.AddWood(Tube(tree, new[] { start - outward * (radii[at] * 0.5f), elbow, end }, new[] { branch, branch * 0.72f, branch * 0.5f }, 5, 0.06f), TreeSwatch.Bark);
            AddCloud(tree, end + Vector3.up * 0.18f, rng.Range(1.2f, 1.6f) * (1f - 0.25f * t), TreeSwatch.BushLeaf);
        }
        AddCloud(tree, trunk[segments] + Vector3.up * 0.2f, rng.Range(1.45f, 1.75f), TreeSwatch.BushLeaf);
    }

    /// <summary>A cloud of leaves: a flat pad round <paramref name="centre"/> with one or two smaller pads overlapping it, a little higher or lower.</summary>
    private static void AddCloud(Assembly tree, Vector3 centre, float radius, TreeSwatch green)
    {
        TreeRandom rng = tree.Shape;
        AddPad(tree, centre, radius, radius * rng.Range(0.4f, 0.48f), rng.Range(0f, Mathf.PI), green);
        int extra = rng.Range(1, 3);
        float yaw = rng.Range(0f, Mathf.PI * 2f);
        for (int k = 0; k < extra; k++)
        {
            Vector3 offset = Horizontal(yaw + k * Mathf.PI * rng.Range(0.8f, 1.2f)) * (radius * rng.Range(0.45f, 0.7f)) + Vector3.up * (radius * rng.Range(-0.1f, 0.25f));
            float size = radius * rng.Range(0.55f, 0.75f);
            AddPad(tree, centre + offset, size, size * rng.Range(0.42f, 0.5f), rng.Range(0f, Mathf.PI), green);
        }
    }

    /// <summary>
    /// A flat octagonal pad of leaves round <paramref name="centre"/>, its corners <paramref name="radius"/> from its
    /// middle, <paramref name="thickness"/> thick. Straight-sided at Low detail; bevelled top and bottom under a low dome
    /// at High; at Ultra its corners are rounded and its edges bevelled twice.
    /// </summary>
    private static void AddPad(Assembly tree, Vector3 centre, float radius, float thickness, float twist, TreeSwatch green)
    {
        Vector3 foot = centre - Vector3.up * (thickness * 0.5f);
        Vector2[] outline;
        Vector2[] rings;
        float? tip = null;
        if (tree.Ultra)
        {
            outline = TreeShapes.Polygon(8, twist, 0.14f, 1);
            rings = new[]
            {
                new Vector2(radius * 0.78f, 0f), new Vector2(radius * 0.93f, thickness * 0.1f), new Vector2(radius, thickness * 0.32f),
                new Vector2(radius, thickness * 0.6f), new Vector2(radius * 0.95f, thickness * 0.8f), new Vector2(radius * 0.82f, thickness * 0.95f),
            };
            tip = thickness * 1.04f;
        }
        else if (tree.High)
        {
            outline = TreeShapes.Polygon(8, twist);
            rings = new[] { new Vector2(radius * 0.8f, 0f), new Vector2(radius, thickness * 0.3f), new Vector2(radius, thickness * 0.65f), new Vector2(radius * 0.84f, thickness * 0.95f) };
            tip = thickness * 1.04f;
        }
        else
        {
            outline = TreeShapes.Polygon(8, twist);
            rings = new[] { new Vector2(radius, 0f), new Vector2(radius, thickness) };
        }
        tree.AddLeaves(TreeShapes.Stack(foot, Vector3.up, Vector3.right, outline, rings, tip), green);
    }

    // ------------------------------------------------------------------ crystal tree

    private static void BuildCrystalTree(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        // Amethyst or aquamarine, from the seed (so a variant has the same stone in every foliage).
        bool amethyst = (uint)TreeRandom.Hash(tree.Seed, 1543, 7) % 2u == 0u;
        TreeSwatch stone = amethyst ? TreeSwatch.Amethyst : TreeSwatch.Aquamarine;
        TreeSwatch glow = amethyst ? TreeSwatch.GlowViolet : TreeSwatch.GlowCyan;
        float trunkHeight = rng.Range(2.3f, 2.9f);
        float r0 = rng.Range(0.24f, 0.3f);

        // A dark trunk twisting up to a fork, going on a little into the middle cluster of crystals.
        var trunk = new List<Vector3> { Vector3.zero, new Vector3(0f, 0.3f, 0f) };
        var radii = new List<float> { r0 * 1.5f, r0 * 1.1f };
        Vector3 drift = Vector3.zero;
        for (int j = 1; j <= 3; j++)
        {
            drift += rng.OnCircle() * rng.Range(0.1f, 0.22f);
            trunk.Add(drift + Vector3.up * (trunkHeight * j / 3f));
            radii.Add(r0 * Mathf.Lerp(1f, 0.72f, j / 3f));
        }
        Vector3 fork = trunk[trunk.Count - 1];
        trunk.Add(fork + Vector3.up * 0.6f + drift * 0.2f);
        radii.Add(r0 * 0.5f);
        tree.AddWood(Tube(tree, trunk, radii, 7, 0.08f), TreeSwatch.DarkBark);
        RootFlares(tree, Vector3.zero, r0 * 1.2f, rng.Range(4, 6), 0.7f, TreeSwatch.DarkBark);
        AddCrystals(tree, trunk[trunk.Count - 1], Vector3.up, rng.Range(1.8f, 2.2f), stone, glow);

        // Limbs fanning out round the fork, each with crystals where it forks into two twigs and more at their ends.
        int limbs = rng.Range(3, 5);
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < limbs; i++)
        {
            Vector3 outward = Horizontal(yaw0 + i * Mathf.PI * 2f / limbs + rng.Range(-0.3f, 0.3f));
            float length = rng.Range(1.0f, 1.35f);
            float rise = rng.Range(0.7f, 1.1f);
            Vector3 start = Vector3.Lerp(trunk[3], fork, rng.Range(0.4f, 1f)) - outward * (r0 * 0.25f);
            Vector3 end = start + outward * length + Vector3.up * (length * rise);
            Vector3 mid = start + outward * (length * 0.55f) + Vector3.up * (length * rise * 0.3f);
            tree.AddWood(Tube(tree, new[] { start, mid, end }, new[] { r0 * 0.6f, r0 * 0.45f, r0 * 0.32f }, 5, 0.07f), TreeSwatch.DarkBark);
            Vector3 along = (end - mid).normalized;
            AddCrystals(tree, end, (outward + Vector3.up * 0.5f).normalized, rng.Range(0.75f, 0.95f), stone, glow);
            for (int k = 0; k < 2; k++)
            {
                float spread = (k == 0 ? -1f : 1f) * rng.Range(0.4f, 0.8f);
                Vector3 direction = (TreeShapes.Rotate(along, Vector3.up, spread) + Vector3.up * rng.Range(0.2f, 0.5f)).normalized;
                float twig = rng.Range(0.45f, 0.7f);
                Vector3 tip = end + direction * twig;
                tree.AddWood(Tube(tree, new[] { end - along * 0.05f, end + direction * (twig * 0.5f), tip }, new[] { r0 * 0.3f, r0 * 0.22f, r0 * 0.16f }, 4, 0.05f), TreeSwatch.DarkBark);
                AddCrystals(tree, tip, direction, rng.Range(1.15f, 1.5f), stone, glow);
            }
        }
    }

    /// <summary>
    /// A cluster of crystals growing out of <paramref name="centre"/> round <paramref name="direction"/>: four to six
    /// pointed hexagonal prisms, the longest about <paramref name="size"/> long.
    /// </summary>
    private static void AddCrystals(Assembly tree, Vector3 centre, Vector3 direction, float size, TreeSwatch stone, TreeSwatch glow)
    {
        TreeRandom rng = tree.Shape;
        int count = rng.Range(4, 7);
        for (int k = 0; k < count; k++)
        {
            Vector3 axis = k == 0 ? direction : (direction + TreeShapes.RandomDirection(rng) * rng.Range(0.5f, 0.9f) + Vector3.up * 0.25f).normalized;
            float length = size * (k == 0 ? 1f : rng.Range(0.45f, 0.85f));
            float radius = length * rng.Range(0.16f, 0.22f);
            AddCrystal(tree, centre - axis * (length * 0.12f), axis, radius, length, rng.Range(0f, Mathf.PI), stone, glow);
        }
    }

    /// <summary>
    /// One crystal from <paramref name="foot"/> along <paramref name="axis"/>: a hexagonal prism ending in a point. At
    /// High detail its edges are chamfered and its point steps in at a shoulder first; at Ultra its edges are rounder
    /// and the point steps in twice.
    /// </summary>
    private static void AddCrystal(Assembly tree, Vector3 foot, Vector3 axis, float radius, float length, float twist, TreeSwatch stone, TreeSwatch glow)
    {
        Vector3 right = TreeShapes.AnyPerpendicular(axis);
        Vector2[] outline;
        Vector2[] rings;
        if (tree.Ultra)
        {
            outline = TreeShapes.Polygon(6, twist, 0.1f, 2);
            rings = new[]
            {
                new Vector2(radius * 0.72f, 0f), new Vector2(radius, length * 0.1f), new Vector2(radius, length * 0.6f),
                new Vector2(radius * 0.86f, length * 0.7f), new Vector2(radius * 0.62f, length * 0.8f),
            };
        }
        else if (tree.High)
        {
            outline = TreeShapes.Polygon(6, twist, 0.1f, 1);
            rings = new[] { new Vector2(radius * 0.72f, 0f), new Vector2(radius, length * 0.1f), new Vector2(radius, length * 0.62f), new Vector2(radius * 0.7f, length * 0.77f) };
        }
        else
        {
            outline = TreeShapes.Polygon(6, twist);
            rings = new[] { new Vector2(radius * 0.72f, 0f), new Vector2(radius, length * 0.12f), new Vector2(radius, length * 0.66f) };
        }
        tree.AddCrystal(TreeShapes.Stack(foot, axis, right, outline, rings, length), stone, glow);
    }
}
