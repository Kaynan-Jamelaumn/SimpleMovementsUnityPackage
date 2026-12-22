using System.Collections.Generic;
using UnityEngine;

// The bamboo cluster: jointed culms arching out of one clump, with fans of narrow leaves.
public static partial class LowPolyTreeBuilder
{
    private static void BuildBamboo(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        int culms = rng.Range(8, 13);
        float tallest = rng.Range(6.4f, 8f);
        float yaw = rng.Range(0f, Mathf.PI * 2f);
        for (int c = 0; c < culms; c++)
        {
            // The tallest, thickest culms stand in the middle; the outer ones are shorter and lean out further.
            yaw += GoldenAngle + rng.Range(-0.3f, 0.3f);
            float spread = Mathf.Sqrt((c + 0.5f) / culms);
            Vector3 outward = Horizontal(yaw);
            Vector3 foot = outward * (0.06f + 0.5f * spread + rng.Range(-0.04f, 0.04f));
            float height = tallest * Mathf.Lerp(1f, 0.6f, spread) * rng.Range(0.9f, 1.05f);
            float radius = Mathf.Lerp(0.068f, 0.045f, spread) * rng.Range(0.9f, 1.1f);
            float lean = Mathf.Lerp(0.04f, 0.2f, spread) + rng.Range(0f, 0.05f);
            float arch = rng.Range(0.04f, 0.12f);
            Culm(tree, foot, outward, height, radius, lean, arch);
        }
    }

    /// <summary>
    /// One culm: a tube jointed at its nodes (a ring at every node at Low detail, a swollen node and the cane above it at
    /// High, a waist under it too at Ultra), leaning out by <paramref name="lean"/> and arching by <paramref name="arch"/>
    /// (shares of its height), with fans of leaves on the upper nodes and a tuft at its tip.
    /// </summary>
    private static void Culm(Assembly tree, Vector3 foot, Vector3 outward, float height, float radius, float lean, float arch)
    {
        TreeRandom rng = tree.Shape;
        int nodes = rng.Range(9, 13);
        // Nodes closer together near the ground, the last span tapering to the tip.
        var path = new List<Vector3>();
        var radii = new List<float>();
        for (int j = 0; j <= nodes; j++)
        {
            float t = Mathf.Pow(j / (float)(nodes + 1), 1.12f);
            float r = radius * Mathf.Lerp(1f, 0.45f, t * t);
            Vector3 node = CulmPoint(foot, outward, height, lean, arch, t);
            if (tree.Ultra && j > 0)
            {
                // A waist just under the node.
                float below = Mathf.Max(0f, t - 0.012f);
                path.Add(CulmPoint(foot, outward, height, lean, arch, below));
                radii.Add(r * 0.97f);
            }
            path.Add(node);
            radii.Add(tree.High && j > 0 ? r * 1.13f : r);
            if (tree.High)
            {
                // The cane just above the node.
                path.Add(CulmPoint(foot, outward, height, lean, arch, t + 0.014f));
                radii.Add(r);
            }
        }
        path.Add(CulmPoint(foot, outward, height, lean, arch, 1f));
        tree.AddWood(Tube(tree, path, radii, 5, 0.04f, true, null, false), TreeSwatch.BambooCulm);

        // Fans of leaves on the upper nodes, on alternate sides (on the top nodes both sides), and a tuft at the tip.
        float side = rng.Range(0f, Mathf.PI * 2f);
        int first = nodes * 2 / 5;
        for (int j = first; j <= nodes; j++)
        {
            side += Mathf.PI + rng.Range(-0.5f, 0.5f);
            if (!rng.Chance(0.85f))
                continue;
            float t = Mathf.Pow(j / (float)(nodes + 1), 1.12f);
            Vector3 at = CulmPoint(foot, outward, height, lean, arch, t);
            // Fans lean towards the outside of the clump, longer on the middle nodes.
            float twig = Mathf.Lerp(0.5f, 0.25f, (j - first) / (float)Mathf.Max(1, nodes - first)) * rng.Range(0.8f, 1.2f);
            Vector3 direction = (Horizontal(side) + outward * 0.8f).normalized;
            LeafFan(tree, at, direction, twig, rng.Range(3, 6), radius);
            if (j >= nodes - 1)
            {
                Vector3 other = (Horizontal(side + Mathf.PI + rng.Range(-0.6f, 0.6f)) + outward * 0.5f).normalized;
                LeafFan(tree, at, other, twig * 0.8f, rng.Range(3, 6), radius);
            }
        }
        Vector3 tip = CulmPoint(foot, outward, height, lean, arch, 1f);
        Vector3 tipDirection = (CulmPoint(foot, outward, height, lean, arch, 1f) - CulmPoint(foot, outward, height, lean, arch, 0.95f)).normalized;
        LeafFan(tree, tip - tipDirection * 0.05f, (tipDirection + outward * 0.6f).normalized, 0.05f, rng.Range(4, 6), radius * 0.5f);
    }

    /// <summary>The point at <paramref name="t"/> (0 the foot, 1 the tip) along a culm.</summary>
    private static Vector3 CulmPoint(Vector3 foot, Vector3 outward, float height, float lean, float arch, float t) =>
        foot + Vector3.up * (height * t) + outward * (height * (lean * Mathf.Pow(t, 1.5f) + arch * t * t * t));

    /// <summary>
    /// A fan of narrow, drooping leaves at the end of a short twig (none when <paramref name="twig"/> is very short): the
    /// leaves spread round <paramref name="direction"/>.
    /// </summary>
    private static void LeafFan(Assembly tree, Vector3 node, Vector3 direction, float twig, int leaves, float culmRadius)
    {
        TreeRandom rng = tree.Shape;
        Vector3 rise = (direction + Vector3.up * rng.Range(0.35f, 0.8f)).normalized;
        Vector3 end = node + rise * twig;
        if (twig > 0.1f)
            tree.AddWood(Tube(tree, new[] { node - rise * culmRadius, end }, new[] { 0.014f }, 3, 0.05f, true), TreeSwatch.BambooCulm);
        float spreadAngle = rng.Range(1.6f, 2.4f);
        float yaw = Mathf.Atan2(direction.z, direction.x);
        for (int i = 0; i < leaves; i++)
        {
            float f = leaves == 1 ? 0.5f : i / (float)(leaves - 1);
            float angle = yaw + (f - 0.5f) * spreadAngle + rng.Range(-0.15f, 0.15f);
            Vector3 along = Horizontal(angle);
            float length = rng.Range(0.48f, 0.7f);
            float width = rng.Range(0.07f, 0.1f);
            float lift = rng.Range(0.1f, 0.45f);
            float droop = rng.Range(0.45f, 0.85f);
            tree.AddLeaves(Blade(tree, end, along, length, width, lift, droop), TreeSwatch.BambooLeaf, rng.Range(-0.06f, 0.06f));
        }
    }

    /// <summary>
    /// A narrow leaf: a closed, thin blade from <paramref name="start"/> along <paramref name="along"/> (horizontal),
    /// rising by <paramref name="lift"/> and drooping by <paramref name="droop"/> (shares of its length) towards its point,
    /// widest a third of the way. One ring between its ends at Low detail, three at High, five at Ultra.
    /// </summary>
    private static TreeShell Blade(Assembly tree, Vector3 start, Vector3 along, float length, float width, float lift, float droop)
    {
        TreeRandom rng = tree.Fine;
        int rings = tree.Ultra ? 5 : tree.High ? 3 : 1;
        Vector3 side = Vector3.Cross(Vector3.up, along).normalized;
        var sections = new List<Vector3[]>(rings);
        for (int i = 1; i <= rings; i++)
        {
            float f = rings == 1 ? 0.38f : Mathf.Lerp(0.12f, 0.82f, (i - 1) / (float)(rings - 1));
            Vector3 c = BladePoint(start, along, length, lift, droop, f);
            float w = width * Mathf.Sin(Mathf.PI * Mathf.Pow(f, 0.62f)) * rng.Range(0.9f, 1.1f);
            Vector3 forward = (BladePoint(start, along, length, lift, droop, f + 0.02f) - c).normalized;
            Vector3 normal = Vector3.Cross(forward, side).normalized;
            if (normal.y < 0f)
                normal = -normal;
            float thickness = Mathf.Max(0.006f, w * 0.14f);
            // A raised midrib between the two edges, flat underneath.
            sections.Add(new[] { c - side * w, c + normal * thickness, c + side * w });
        }
        return Spindle(start, sections, BladePoint(start, along, length, lift, droop, 1f));
    }

    private static Vector3 BladePoint(Vector3 start, Vector3 along, float length, float lift, float droop, float f) =>
        start + along * (length * f) + Vector3.up * (length * (lift * f - droop * f * f));

    /// <summary>A closed shell from a point, through rings of points (all with the same count), to a point.</summary>
    private static TreeShell Spindle(Vector3 start, IList<Vector3[]> rings, Vector3 end)
    {
        var shell = new TreeShell();
        int sides = rings[0].Length;
        int first = shell.Add(start);
        var index = new int[rings.Count, sides];
        for (int i = 0; i < rings.Count; i++)
            for (int k = 0; k < sides; k++)
                index[i, k] = shell.Add(rings[i][k]);
        int last = shell.Add(end);
        for (int k = 0; k < sides; k++)
        {
            int k1 = (k + 1) % sides;
            shell.Face(first, index[0, k1], index[0, k]);
            for (int i = 0; i < rings.Count - 1; i++)
            {
                shell.Face(index[i, k], index[i, k1], index[i + 1, k1]);
                shell.Face(index[i, k], index[i + 1, k1], index[i + 1, k]);
            }
            shell.Face(last, index[rings.Count - 1, k], index[rings.Count - 1, k1]);
        }
        shell.FaceOutwards();
        return shell;
    }
}
