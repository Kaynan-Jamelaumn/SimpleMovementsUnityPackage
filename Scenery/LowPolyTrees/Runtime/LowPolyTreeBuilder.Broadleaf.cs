using System.Collections.Generic;
using UnityEngine;

// The broadleaf trees and the bush: oak, ancient oak, maple, birch, willow, acacia, jungle tree.
public static partial class LowPolyTreeBuilder
{
    private const float GoldenAngle = 2.39996323f;

    private static void BuildOak(Assembly tree, bool ancient)
    {
        TreeRandom rng = tree.Shape;
        float scale = ancient ? 1.9f : 1f;
        float trunkHeight = rng.Range(2.0f, 2.6f) * (ancient ? 1.6f : 1f);
        float r0 = rng.Range(0.3f, 0.37f) * (ancient ? 2.3f : 1f);
        int sides = ancient ? 10 : 8;
        TreeSwatch bark = ancient ? TreeSwatch.DarkBark : TreeSwatch.Bark;
        Vector3 lean = rng.OnCircle() * (rng.Range(0.1f, 0.35f) * scale);

        // Trunk: a flared foot, a leaning, tapering column up to the fork, and a stub that ends inside the canopy.
        Vector3 fork = new Vector3(lean.x, trunkHeight, lean.z);
        var trunk = new[]
        {
            Vector3.zero,
            new Vector3(0f, trunkHeight * 0.14f, 0f),
            new Vector3(lean.x * 0.35f, trunkHeight * 0.55f, lean.z * 0.35f) + rng.OnCircle() * (0.05f * scale),
            fork,
            fork + Vector3.up * (0.75f * scale) + lean * 0.15f,
        };
        tree.AddWood(Tube(tree, trunk, new[] { r0 * 1.55f, r0 * 1.05f, r0 * 0.9f, r0 * 0.74f, r0 * 0.5f }, sides, 0.08f, true), bark);
        Vector3 top = trunk[4];

        if (ancient)
        {
            // Buttress roots spreading over the ground.
            int roots = rng.Range(4, 6);
            float rootYaw = rng.Range(0f, Mathf.PI * 2f);
            for (int i = 0; i < roots; i++)
            {
                Vector3 outward = Horizontal(rootYaw + i * Mathf.PI * 2f / roots + rng.Range(-0.25f, 0.25f));
                float reach = r0 + rng.Range(1.2f, 1.9f);
                var path = new[]
                {
                    outward * (r0 * 0.3f) + Vector3.up * (r0 * 1.4f),
                    outward * (r0 + 0.5f) + Vector3.up * 0.4f,
                    outward * reach + Vector3.up * 0.08f,
                };
                tree.AddWood(Tube(tree, path, new[] { r0 * 0.42f, r0 * 0.26f, 0.12f }, 5, 0.06f), bark);
            }
        }
        else
        {
            RootFlares(tree, Vector3.zero, r0 * 1.2f, rng.Range(4, 6), 0.75f, bark);
        }

        // Limbs fan out round the fork; each forks into two twigs, and every twig holds a cluster.
        float cluster = rng.Range(1.05f, 1.2f) * scale;
        int limbs = ancient ? rng.Range(5, 7) : rng.Range(3, 5);
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);
        var clusters = new List<Vector3>();
        for (int i = 0; i < limbs; i++)
        {
            Vector3 outward = Horizontal(yaw0 + i * Mathf.PI * 2f / limbs + rng.Range(-0.3f, 0.3f));
            float length = rng.Range(1.2f, 1.7f) * scale;
            float rise = rng.Range(0.7f, 1.15f);
            Vector3 start = Vector3.Lerp(trunk[2], fork, rng.Range(0.6f, 1f)) - outward * (r0 * 0.25f);
            Vector3 mid = start + outward * (length * 0.55f) + Vector3.up * (length * rise * 0.35f);
            Vector3 end = start + outward * length + Vector3.up * (length * rise);
            tree.AddWood(Tube(tree, new[] { start, mid, end }, new[] { r0 * 0.5f, r0 * 0.34f, r0 * 0.22f }, ancient ? 6 : 5, 0.06f), bark);

            Vector3 along = (end - mid).normalized;
            for (int k = 0; k < 2; k++)
            {
                float spread = (k == 0 ? -1f : 1f) * rng.Range(0.45f, 0.85f);
                Vector3 direction = (TreeShapes.Rotate(along, Vector3.up, spread) + Vector3.up * rng.Range(0.15f, 0.55f)).normalized;
                float twig = rng.Range(0.6f, 0.95f) * scale;
                Vector3 tip = end + direction * twig;
                tree.AddWood(Tube(tree, new[] { end - along * 0.05f, end + direction * (twig * 0.5f), tip }, new[] { r0 * 0.2f, r0 * 0.12f }, 4, 0.05f, true), bark);
                clusters.Add(tip + Vector3.up * (cluster * 0.3f));
            }
        }

        // Canopy: a big cluster over the fork, one on every twig, a crown on top and a few filling the gaps.
        AddClump(tree, top + Vector3.up * (cluster * 0.45f), cluster * 1.3f, TreeSwatch.Leaf, 0.85f, 4);
        foreach (Vector3 centre in clusters)
            AddClump(tree, centre, cluster * rng.Range(0.82f, 1.02f), TreeSwatch.Leaf);
        Vector3 crown = top + rng.OnCircle() * (cluster * 0.3f) + Vector3.up * (cluster * 2.0f);
        AddClump(tree, crown, cluster * rng.Range(0.9f, 1.05f), TreeSwatch.Leaf, 0.8f);
        int fillers = ancient ? rng.Range(3, 5) : rng.Range(2, 4);
        for (int i = 0; i < fillers; i++)
        {
            Vector3 centre = top + rng.OnCircle() * (cluster * rng.Range(0.9f, 1.3f)) + Vector3.up * (cluster * rng.Range(0.5f, 1.2f));
            AddClump(tree, centre, cluster * rng.Range(0.75f, 0.9f), TreeSwatch.Leaf);
        }
    }

    private static void BuildMaple(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        float height = rng.Range(8.2f, 9.8f);
        float r0 = rng.Range(0.22f, 0.28f);
        Vector3 lean = rng.OnCircle() * rng.Range(0.05f, 0.22f);
        float halfHeight = rng.Range(2.5f, 2.9f);
        float halfWidth = rng.Range(2.0f, 2.4f);
        float crownY = height - halfHeight - 0.75f;

        // A central trunk running up into the crown.
        var leader = new[]
        {
            Vector3.zero,
            new Vector3(0f, 0.5f, 0f),
            new Vector3(lean.x * 0.4f, crownY * 0.6f, lean.z * 0.4f) + rng.OnCircle() * 0.06f,
            new Vector3(lean.x * 0.8f, crownY, lean.z * 0.8f),
            new Vector3(lean.x, crownY + halfHeight * 0.75f, lean.z),
        };
        tree.AddWood(Tube(tree, leader, new[] { r0 * 1.5f, r0 * 1.05f, r0 * 0.85f, r0 * 0.6f, r0 * 0.3f }, 7, 0.07f), TreeSwatch.Bark);
        RootFlares(tree, Vector3.zero, r0 * 1.25f, rng.Range(4, 6), 0.6f, TreeSwatch.Bark);

        // A tall oval crown: clusters spread over an egg shape (none on its underside), two more filling its heart.
        Vector3 crown = new Vector3(lean.x, crownY, lean.z);
        int count = rng.Range(11, 15);
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);
        var low = new List<Vector3>();
        for (int j = 0; j < count; j++)
        {
            float v = Mathf.Lerp(-0.55f, 0.92f, (j + 0.5f) / count);
            float ring = Mathf.Sqrt(Mathf.Max(0f, 1f - v * v));
            float yaw = yaw0 + j * GoldenAngle;
            Vector3 offset = new Vector3(Mathf.Cos(yaw) * ring * halfWidth, v * halfHeight, Mathf.Sin(yaw) * ring * halfWidth) * rng.Range(0.74f, 0.86f);
            Vector3 centre = crown + offset;
            AddClump(tree, centre, rng.Range(0.95f, 1.18f) * (1f - 0.18f * v), TreeSwatch.Leaf, 0.9f, 3, 0.2f);
            if (v < 0.25f)
                low.Add(centre);
        }
        AddClump(tree, crown + Vector3.up * (halfHeight * 0.3f), halfWidth * 0.62f, TreeSwatch.Leaf, 1.1f, 2);
        AddClump(tree, crown - Vector3.up * (halfHeight * 0.25f), halfWidth * 0.58f, TreeSwatch.Leaf, 0.9f, 2);

        // Branches climb from the trunk to the lower clusters.
        foreach (Vector3 target in low)
        {
            float y = Mathf.Clamp(target.y - rng.Range(0.6f, 1.2f), crownY - halfHeight * 0.6f, crownY + halfHeight * 0.4f);
            Vector3 start = TreeShapes.PointAtHeight(leader, y);
            Vector3 mid = Vector3.Lerp(start, target, 0.5f) + Vector3.up * 0.25f;
            tree.AddWood(Tube(tree, new[] { start, mid, target }, new[] { r0 * 0.36f, r0 * 0.22f }, 5, 0.06f, true), TreeSwatch.Bark);
        }
    }

    private static void BuildBirch(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        float height = rng.Range(8f, 9.6f);
        float r0 = rng.Range(0.13f, 0.17f);
        float top = height * 0.9f;
        Vector3 swayA = rng.OnCircle() * rng.Range(0.15f, 0.35f);
        Vector3 swayB = rng.OnCircle() * rng.Range(0.05f, 0.15f);

        // A slender trunk with a gentle S-curve.
        var trunk = new List<Vector3> { Vector3.zero, new Vector3(0f, 0.4f, 0f) };
        var radii = new List<float> { r0 * 1.35f, r0 };
        const int segments = 7;
        for (int j = 1; j <= segments; j++)
        {
            float t = j / (float)segments;
            Vector3 offset = swayA * Mathf.Sin(t * Mathf.PI * 1.1f) + swayB * Mathf.Sin(t * Mathf.PI * 2.3f);
            trunk.Add(new Vector3(offset.x, Mathf.Lerp(0.4f, top, t), offset.z));
            radii.Add(Mathf.Lerp(r0, 0.04f, Mathf.Pow(t, 1.1f)));
        }
        tree.AddWood(Tube(tree, trunk, radii, 6, 0.07f), TreeSwatch.BirchBark, Assembly.Paint.BirchBark);
        RootFlares(tree, Vector3.zero, r0 * 1.25f, rng.Range(3, 5), 0.4f, TreeSwatch.BirchBark, Assembly.Paint.BirchBark);

        // Thin branches rising from the upper trunk, each holding a cluster.
        var tips = new List<Vector3>();
        int branches = rng.Range(3, 6);
        float yaw = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < branches; i++)
        {
            yaw += GoldenAngle + rng.Range(-0.3f, 0.3f);
            Vector3 start = TreeShapes.PointAtHeight(trunk, height * rng.Range(0.42f, 0.72f));
            Vector3 outward = Horizontal(yaw);
            float length = rng.Range(1.1f, 1.6f);
            Vector3 tip = start + outward * length + Vector3.up * (length * rng.Range(0.6f, 0.95f));
            var path = new[] { start - outward * 0.04f, start + outward * (length * 0.5f) + Vector3.up * (length * 0.3f), tip };
            tree.AddWood(Tube(tree, path, new[] { 0.05f, 0.032f }, 4, 0.05f, true), TreeSwatch.BirchBark, Assembly.Paint.BirchBark);
            tips.Add(tip);
        }

        // A loose oval crown of drooping clusters on a spiral round the upper trunk, widest low down.
        int clusters = rng.Range(11, 15);
        float spiral = rng.Range(0f, Mathf.PI * 2f);
        float bottom = height * 0.4f, crownTop = top + 0.2f;
        for (int j = 0; j < clusters; j++)
        {
            float t = j / (float)(clusters - 1);
            spiral += GoldenAngle + rng.Range(-0.25f, 0.25f);
            float y = Mathf.Lerp(bottom + 0.6f, crownTop - 0.4f, t);
            float width = 1.7f * Mathf.Pow(Mathf.Max(0f, Mathf.Sin(Mathf.PI * Mathf.Lerp(0.2f, 0.97f, t))), 0.7f) * (1f - 0.35f * t);
            Vector3 centre = TreeShapes.PointAtHeight(trunk, y) + Horizontal(spiral) * (width * rng.Range(0.7f, 1.05f));
            float r = Mathf.Lerp(0.85f, 0.55f, t) * rng.Range(0.88f, 1.12f);
            AddClump(tree, centre, r, TreeSwatch.BirchLeaf, 1.15f, 2, 0.2f, 0.14f);
        }
        foreach (Vector3 tip in tips)
            AddClump(tree, tip + Vector3.down * 0.1f, rng.Range(0.55f, 0.72f), TreeSwatch.BirchLeaf, 1.15f, 2, 0.2f, 0.14f);
        AddClump(tree, TreeShapes.PointAtHeight(trunk, top) + Vector3.up * 0.35f, 0.5f, TreeSwatch.BirchLeaf, 1.45f, 1, 0.15f, 0.1f);
    }

    private static void BuildWillow(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        float trunkHeight = rng.Range(1.8f, 2.4f);
        float r0 = rng.Range(0.3f, 0.38f);
        Vector3 lean = rng.OnCircle() * rng.Range(0.25f, 0.55f);
        Vector3 fork = new Vector3(lean.x, trunkHeight, lean.z);
        var trunk = new[]
        {
            Vector3.zero,
            new Vector3(0f, trunkHeight * 0.15f, 0f),
            lean * 0.45f + Vector3.up * (trunkHeight * 0.55f),
            fork,
        };
        tree.AddWood(Tube(tree, trunk, new[] { r0 * 1.55f, r0 * 1.05f, r0 * 0.92f, r0 * 0.75f }, 8, 0.08f), TreeSwatch.Bark);
        RootFlares(tree, Vector3.zero, r0 * 1.25f, rng.Range(4, 6), 0.7f, TreeSwatch.Bark);

        // Limbs arching up from the fork into a wide dome.
        Vector3 dome = fork + Vector3.up * rng.Range(1.6f, 2.0f);
        float reach = rng.Range(2.6f, 3.1f);
        int limbs = rng.Range(3, 6);
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < limbs; i++)
        {
            Vector3 outward = Horizontal(yaw0 + i * Mathf.PI * 2f / limbs + rng.Range(-0.3f, 0.3f));
            float length = rng.Range(1.6f, 2.2f);
            var path = new[]
            {
                fork - outward * 0.1f,
                fork + outward * (length * 0.4f) + Vector3.up * (length * 0.55f),
                fork + outward * (length * 0.85f) + Vector3.up * (length * 0.9f),
            };
            tree.AddWood(Tube(tree, path, new[] { r0 * 0.55f, r0 * 0.36f, r0 * 0.2f }, 6, 0.06f), TreeSwatch.Bark);
        }
        AddClump(tree, dome + Vector3.up * 0.55f, 1.75f, TreeSwatch.WillowLeaf, 0.6f, 3, 0.2f);
        int ring = rng.Range(5, 7);
        float ringYaw = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < ring; i++)
        {
            Vector3 outward = Horizontal(ringYaw + i * Mathf.PI * 2f / ring + rng.Range(-0.2f, 0.2f));
            Vector3 centre = dome + outward * (reach * rng.Range(0.55f, 0.66f)) + Vector3.up * rng.Range(-0.15f, 0.3f);
            AddClump(tree, centre, rng.Range(1.25f, 1.5f), TreeSwatch.WillowLeaf, 0.7f, 2, 0.2f);
        }

        // Curtains of leaf strands hanging from the dome almost to the ground.
        int strands = rng.Range(26, 35);
        float strandYaw = rng.Range(0f, Mathf.PI * 2f);
        for (int s = 0; s < strands; s++)
        {
            Vector3 outward = Horizontal(strandYaw + s * GoldenAngle + rng.Range(-0.15f, 0.15f));
            float distance = reach * Mathf.Lerp(0.4f, 0.9f, Mathf.Sqrt(rng.Value));
            Vector3 anchor = dome + outward * distance + Vector3.up * (-0.15f - 0.2f * distance / reach);
            float length = Mathf.Min(rng.Range(2.3f, 3.7f), anchor.y - 0.45f);
            float width = rng.Range(0.26f, 0.34f);
            tree.AddLeaves(Strand(tree, anchor, outward, length, width, rng.Range(0.2f, 0.45f)), TreeSwatch.WillowLeaf);
        }
    }

    private static void BuildGoldenWillow(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        float forkHeight = rng.Range(3.0f, 3.6f);
        float leaderHeight = rng.Range(6.3f, 7.1f);
        float r0 = rng.Range(0.26f, 0.32f);
        Vector3 lean = rng.OnCircle() * rng.Range(0.05f, 0.2f);

        // A tall, nearly straight trunk going on as a leader up into the top of the crown.
        var trunk = new[]
        {
            Vector3.zero,
            new Vector3(0f, 0.4f, 0f),
            lean * 0.4f + Vector3.up * (forkHeight * 0.6f),
            lean + Vector3.up * forkHeight,
            lean * 1.3f + Vector3.up * Mathf.Lerp(forkHeight, leaderHeight, 0.55f),
            lean * 1.45f + Vector3.up * leaderHeight,
        };
        tree.AddWood(Tube(tree, trunk, new[] { r0 * 1.5f, r0 * 1.08f, r0 * 0.95f, r0 * 0.8f, r0 * 0.5f }, 8, 0.07f, true), TreeSwatch.Bark);
        RootFlares(tree, Vector3.zero, r0 * 1.2f, rng.Range(4, 6), 0.65f, TreeSwatch.Bark);

        // Long limbs rising steeply all round the trunk, arching over and down at their ends: a fountain. Each carries
        // leaves along its arch and curtains of strands hanging from it almost to the ground.
        int limbs = rng.Range(6, 9);
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < limbs; i++)
        {
            Vector3 outward = Horizontal(yaw0 + i * Mathf.PI * 2f / limbs + rng.Range(-0.25f, 0.25f));
            // Low limbs reach furthest; those higher up the leader are shorter.
            float t = (i % 3 + rng.Range(0f, 0.8f)) / 3f;
            Vector3 start = Vector3.Lerp(trunk[3], trunk[4], t * 0.9f) - outward * (r0 * 0.3f);
            float rise = rng.Range(1.7f, 2.3f) * (1f - 0.3f * t);
            float reach = rng.Range(2.7f, 3.4f) * (1f - 0.25f * t);
            Vector3 apex = start + outward * (reach * 0.45f) + Vector3.up * rise;
            Vector3 end = start + outward * reach + Vector3.up * (rise * 0.5f);
            var path = new[]
            {
                start,
                start + outward * (reach * 0.16f) + Vector3.up * (rise * 0.62f),
                apex,
                start + outward * (reach * 0.78f) + Vector3.up * (rise * 0.9f),
                end,
            };
            float limb = r0 * (0.55f - 0.15f * t);
            tree.AddWood(Tube(tree, path, new[] { limb, limb * 0.8f, limb * 0.6f, limb * 0.42f }, 6, 0.06f, true), TreeSwatch.Bark);

            AddClump(tree, apex + Vector3.up * 0.22f, new Vector3(0.78f, 0.4f, 0.78f) * rng.Range(0.85f, 1.05f), TreeSwatch.GoldenWillowLeaf, 2, 0.2f, 0.12f);
            AddClump(tree, Vector3.Lerp(apex, end, 0.55f) + Vector3.up * 0.12f, new Vector3(0.58f, 0.34f, 0.58f) * rng.Range(0.85f, 1.05f), TreeSwatch.GoldenWillowLeaf, 2, 0.2f, 0.12f);

            // A curtain of narrow strands from the rising part of the limb, over its arch, out to its end; the outer ones
            // hang almost to the ground, the inner ones end higher.
            int strands = rng.Range(8, 12);
            Vector3 side = Vector3.Cross(Vector3.up, outward);
            for (int s = 0; s < strands; s++)
            {
                float along = Mathf.Lerp(-0.3f, 1f, (s + rng.Range(0f, 0.8f)) / strands);
                Vector3 onArch = along < 0f ? Vector3.Lerp(apex, path[1], -along / 0.3f * 0.6f)
                    : TreeShapes.Bezier(apex, Vector3.Lerp(apex, end, 0.5f) + Vector3.up * (rise * 0.18f), end, along);
                Vector3 anchor = onArch + side * rng.Range(-0.4f, 0.4f) + Vector3.up * 0.04f;
                float hang = along < 0f ? rng.Range(1.8f, 3.4f) : rng.Range(3.2f, 5.8f);
                float length = Mathf.Min(hang, anchor.y - rng.Range(0.3f, 0.9f));
                if (length < 0.8f)
                    continue;
                tree.AddLeaves(Strand(tree, anchor, outward, length, rng.Range(0.13f, 0.19f), rng.Range(0.12f, 0.35f)), TreeSwatch.GoldenWillowLeaf);
            }
        }
        // The top of the leader in a small crown.
        AddClump(tree, trunk[5] + Vector3.up * 0.1f, new Vector3(0.85f, 0.6f, 0.85f), TreeSwatch.GoldenWillowLeaf, 3, 0.2f, 0.12f);
    }

    /// <summary>
    /// A hanging willow strand: a narrow, flat blade of leaves bowing outwards by <paramref name="bow"/> and ending in a
    /// point. At High detail it is rounder and more finely cut (more finely still at Ultra), every other ring narrower,
    /// like bunches of leaves.
    /// </summary>
    private static TreeShell Strand(Assembly tree, Vector3 anchor, Vector3 outward, float length, float width, float bow)
    {
        TreeRandom rng = tree.Fine;
        Vector3 side = Vector3.Cross(Vector3.up, outward).normalized;
        int rings = tree.Ultra ? 12 : tree.High ? 8 : 3;
        const float thickness = 0.07f;
        var sections = new List<Vector3[]>(rings);
        var centres = new List<Vector3>(rings);
        for (int i = 0; i < rings; i++)
        {
            float s = i / (float)rings;
            Vector3 p = anchor + outward * (bow * Mathf.Pow(s, 0.7f)) + Vector3.down * (length * s);
            float w = width * Mathf.Lerp(1f, 0.45f, s) * rng.Range(0.9f, 1.1f);
            if (tree.High)
            {
                if (i % 2 == 1)
                    w *= 0.62f;
                Vector3 front = outward * thickness, inner = side * (w * 0.45f);
                sections.Add(new[] { p + side * w, p + inner + front, p - inner + front, p - side * w, p - inner - front, p + inner - front });
            }
            else
            {
                sections.Add(new[] { p + side * w, p + outward * thickness, p - side * w, p - outward * thickness });
            }
            centres.Add(p);
        }
        Vector3 tip = anchor + outward * bow + Vector3.down * length;
        return TreeShapes.Loft(sections, centres, true, false, tip);
    }

    private static void BuildAcacia(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        float split = rng.Range(1.5f, 2.2f);
        float r0 = rng.Range(0.2f, 0.26f);
        Vector3 lean = rng.OnCircle() * rng.Range(0.2f, 0.5f);
        Vector3 fork = new Vector3(lean.x, split, lean.z);
        var trunk = new[] { Vector3.zero, new Vector3(0f, split * 0.12f, 0f), lean * 0.5f + Vector3.up * (split * 0.55f), fork };
        tree.AddWood(Tube(tree, trunk, new[] { r0 * 1.45f, r0 * 1.05f, r0 * 0.95f, r0 * 0.85f }, 7, 0.08f), TreeSwatch.Bark);
        RootFlares(tree, Vector3.zero, r0 * 1.3f, rng.Range(3, 5), 0.55f, TreeSwatch.Bark);

        // Two or three limbs lean out from the fork and split again; every branch ends under a flat pad of leaves,
        // all at about the same height: a wide, flat-topped umbrella.
        float canopy = rng.Range(5.2f, 6.0f);
        int primaries = rng.Range(2, 4);
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);
        for (int p = 0; p < primaries; p++)
        {
            float yaw = yaw0 + p * Mathf.PI * 2f / primaries + rng.Range(-0.35f, 0.35f);
            Vector3 outward = Horizontal(yaw);
            Vector3 end = fork + outward * rng.Range(0.9f, 1.4f) + Vector3.up * rng.Range(1.3f, 1.8f);
            var limb = new[] { fork - outward * 0.05f, Vector3.Lerp(fork, end, 0.5f) + outward * 0.12f, end };
            tree.AddWood(Tube(tree, limb, new[] { r0 * 0.72f, r0 * 0.58f, r0 * 0.45f }, 6, 0.07f), TreeSwatch.Bark);
            for (int k = 0; k < 2; k++)
            {
                Vector3 direction = Horizontal(yaw + (k == 0 ? -1f : 1f) * rng.Range(0.3f, 0.65f));
                Vector3 tip = end + direction * rng.Range(1.1f, 1.7f);
                tip.y = canopy - rng.Range(0.2f, 0.45f);
                Vector3 mid = Vector3.Lerp(end, tip, 0.5f) + Vector3.up * 0.18f;
                tree.AddWood(Tube(tree, new[] { end, mid, tip }, new[] { r0 * 0.42f, r0 * 0.3f, r0 * 0.18f }, 5, 0.06f), TreeSwatch.Bark);
                float pad = rng.Range(1.6f, 2.1f);
                Pad(tree, tip + Vector3.up * 0.25f, pad);
                Pad(tree, tip + direction * (pad * 0.55f) + Vector3.up * 0.1f, pad * 0.7f);
                Pad(tree, tip - direction * (pad * 0.2f) + Vector3.up * 0.55f, pad * 0.66f);
            }
        }
        Pad(tree, new Vector3(fork.x, canopy + 0.3f, fork.z), rng.Range(1.9f, 2.3f));
    }

    /// <summary>A flat, wide pad of leaves with a ragged edge (an acacia's umbrella).</summary>
    private static void Pad(Assembly tree, Vector3 centre, float r) =>
        AddClump(tree, centre, new Vector3(r, r * 0.3f, r), TreeSwatch.AcaciaLeaf, 4, 0.2f, 0.1f);

    private static void BuildJungleTree(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        float height = rng.Range(11.5f, 14.5f);
        float r0 = rng.Range(0.36f, 0.46f);
        Vector3 lean = rng.OnCircle() * rng.Range(0.1f, 0.4f);
        float crownBase = height * rng.Range(0.68f, 0.74f);

        // A tall, straight trunk.
        var trunk = new[]
        {
            Vector3.zero,
            new Vector3(0f, 1.2f, 0f),
            lean * 0.3f + Vector3.up * (crownBase * 0.45f) + rng.OnCircle() * 0.1f,
            lean * 0.7f + Vector3.up * (crownBase * 0.8f),
            lean + Vector3.up * crownBase,
            lean * 1.1f + Vector3.up * (crownBase + 1.6f),
        };
        tree.AddWood(Tube(tree, trunk, new[] { r0 * 1.35f, r0 * 1.08f, r0, r0 * 0.88f, r0 * 0.74f, r0 * 0.42f }, 8, 0.06f), TreeSwatch.JungleBark);

        // Plank buttresses: thin fins running from the trunk down to the ground.
        int fins = rng.Range(4, 7);
        float finYaw = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < fins; i++)
        {
            Vector3 outward = Horizontal(finYaw + i * Mathf.PI * 2f / fins + rng.Range(-0.25f, 0.25f));
            tree.AddWood(Fin(outward, r0, rng.Range(1.8f, 2.9f), r0 + rng.Range(0.9f, 1.6f), rng.Range(0.09f, 0.14f), tree.High), TreeSwatch.JungleBark);
        }

        // A wide, layered crown: thick branches spreading from the top of the trunk, each under two broad clusters.
        int branches = rng.Range(5, 8);
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);
        var hangs = new List<Vector3>();
        for (int i = 0; i < branches; i++)
        {
            Vector3 outward = Horizontal(yaw0 + i * Mathf.PI * 2f / branches + rng.Range(-0.3f, 0.3f));
            Vector3 start = TreeShapes.PointAtHeight(trunk, rng.Range(crownBase - 0.6f, crownBase + 1.2f));
            float length = rng.Range(2.6f, 3.6f);
            Vector3 end = start + outward * length + Vector3.up * rng.Range(0.8f, 1.6f);
            Vector3 mid = Vector3.Lerp(start, end, 0.5f) + Vector3.up * 0.35f;
            tree.AddWood(Tube(tree, new[] { start, mid, end }, new[] { r0 * 0.42f, r0 * 0.3f, r0 * 0.18f }, 6, 0.06f), TreeSwatch.JungleBark);
            float r = rng.Range(1.6f, 2.1f);
            AddClump(tree, end + Vector3.up * 0.45f, r, TreeSwatch.JungleLeaf, 0.48f, 3, 0.2f);
            AddClump(tree, Vector3.Lerp(start, end, 0.55f) + Vector3.up * 0.95f, r * 0.8f, TreeSwatch.JungleLeaf, 0.45f, 3, 0.2f);
            hangs.Add(Vector3.Lerp(start, end, rng.Range(0.55f, 0.95f)));
        }
        AddClump(tree, trunk[5] + Vector3.up * 0.7f, rng.Range(2.1f, 2.5f), TreeSwatch.JungleLeaf, 0.5f, 4, 0.2f);

        // Vines hanging from some of the branches.
        int vines = Mathf.Min(rng.Range(3, 7), hangs.Count);
        for (int i = 0; i < vines; i++)
        {
            Vector3 from = hangs[i];
            float length = Mathf.Min(rng.Range(2f, 4.5f), from.y - 1f);
            Vector3 sway = rng.OnCircle() * 0.25f;
            var path = new[]
            {
                from + Vector3.up * 0.1f,
                from + sway * 0.5f + Vector3.down * (length * 0.4f),
                from + sway + Vector3.down * (length * 0.75f),
                from + sway * 0.8f + Vector3.down * length,
            };
            tree.AddVine(Tube(tree, path, new[] { 0.05f, 0.045f, 0.035f }, 3, 0.1f, true));
            if (!tree.High)
                continue;
            // High detail: small leaves along the vine.
            TreeRandom fine = tree.Fine;
            int leaves = fine.Range(3, 6);
            for (int k = 0; k < leaves; k++)
            {
                float f = (k + fine.Range(0.3f, 0.8f)) / leaves * 0.9f * (path.Length - 1);
                int segment = Mathf.Min((int)f, path.Length - 2);
                Vector3 at = Vector3.Lerp(path[segment], path[segment + 1], f - segment) + TreeShapes.RandomDirection(fine) * 0.05f;
                float size = fine.Range(0.1f, 0.16f);
                tree.AddVine(TreeShapes.Blob(at, new Vector3(size, size * 0.55f, size * 1.3f), 0, 0.12f, fine.Range(0f, Mathf.PI * 2f), fine));
            }
        }
    }

    /// <summary>
    /// A plank buttress: a thin fin from high on the trunk down to the ground, curving out like a ramp (in twice as many
    /// steps at High detail).
    /// </summary>
    private static TreeShell Fin(Vector3 outward, float trunkRadius, float height, float reach, float thickness, bool high)
    {
        Vector3 side = Vector3.Cross(Vector3.up, outward).normalized;
        var sections = new List<Vector3[]>();
        var centres = new List<Vector3>();
        float[] steps = high ? new[] { 0f, 0.15f, 0.3f, 0.45f, 0.6f, 0.72f, 0.85f, 0.93f, 1f } : new[] { 0f, 0.3f, 0.6f, 0.85f, 1f };
        foreach (float s in steps)
        {
            float x = Mathf.Lerp(trunkRadius * 0.3f, reach, s);
            float top = height * Mathf.Pow(1f - s, 1.7f) + 0.06f;
            float th = thickness * Mathf.Lerp(1f, 0.6f, s);
            Vector3 foot = outward * x;
            sections.Add(new[] { foot + side * th, foot + side * (th * 0.6f) + Vector3.up * top, foot - side * (th * 0.6f) + Vector3.up * top, foot - side * th });
            centres.Add(foot + Vector3.up * (top * 0.5f));
        }
        return TreeShapes.Loft(sections, centres, true, true, null);
    }

    private static void BuildBush(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        // A few stems in the middle (hidden by the leaves, they hold the bush to the ground).
        for (int i = 0; i < 3; i++)
        {
            Vector3 foot = rng.OnCircle() * rng.Range(0.05f, 0.15f);
            Vector3 tip = foot * 2.2f + Vector3.up * rng.Range(0.35f, 0.6f);
            tree.AddWood(Tube(tree, new[] { foot, tip }, new[] { 0.05f }, 4, 0.05f, true), TreeSwatch.Bark);
        }
        // A mound of lumpy clusters, flattened where they meet the ground.
        float main = rng.Range(0.62f, 0.78f);
        AddClump(tree, new Vector3(0f, main * 0.8f, 0f), main, TreeSwatch.BushLeaf, 0.85f, 3, 0.22f);
        int count = rng.Range(4, 7);
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < count; i++)
        {
            Vector3 outward = Horizontal(yaw0 + i * Mathf.PI * 2f / count + rng.Range(-0.3f, 0.3f));
            Vector3 centre = outward * rng.Range(0.45f, 0.75f) + Vector3.up * rng.Range(0.28f, 0.5f);
            AddClump(tree, centre, rng.Range(0.42f, 0.6f), TreeSwatch.BushLeaf, 0.82f, 2, 0.22f);
        }
    }
}
