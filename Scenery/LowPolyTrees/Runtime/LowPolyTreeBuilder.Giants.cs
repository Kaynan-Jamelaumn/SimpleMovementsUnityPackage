using System.Collections.Generic;
using UnityEngine;

// The giants: a redwood and a fantasy world tree.
public static partial class LowPolyTreeBuilder
{
    private static void BuildRedwood(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        float height = rng.Range(28f, 35f);
        float r0 = rng.Range(1.1f, 1.4f);
        Vector3 lean = rng.OnCircle() * rng.Range(0.2f, 0.7f);

        // A massive fluted trunk: a wide flared foot, then nearly straight, tapering to a thin leader.
        float[] at = { 0f, 0.035f, 0.12f, 0.3f, 0.55f, 0.78f, 0.93f, 1f };
        float[] width = { 1.9f, 1.35f, 1.05f, 0.86f, 0.62f, 0.36f, 0.16f };
        var trunk = new Vector3[at.Length];
        var radii = new float[width.Length];
        for (int i = 0; i < at.Length; i++)
        {
            float t = at[i];
            trunk[i] = lean * (t * t) + Vector3.up * (height * t) + (i > 1 && i < at.Length - 1 ? rng.OnCircle() * 0.15f : Vector3.zero);
            if (i < width.Length)
                radii[i] = r0 * width[i];
        }
        float[] flutes = Flutes(tree.Detail);
        tree.AddWood(Tube(tree, trunk, radii, flutes.Length, 0.03f, true, flutes), TreeSwatch.RedwoodBark);
        RootFlares(tree, Vector3.zero, r0 * 1.7f, rng.Range(6, 9), 2.4f, TreeSwatch.RedwoodBark);

        // Short, drooping branches all round the upper half, each holding flat sprays of needles; shorter towards the top.
        float crownStart = height * rng.Range(0.44f, 0.52f);
        int branches = rng.Range(13, 17);
        float yaw = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < branches; i++)
        {
            float t = i / (float)(branches - 1);
            yaw += GoldenAngle + rng.Range(-0.35f, 0.35f);
            Vector3 outward = Horizontal(yaw);
            float y = Mathf.Lerp(crownStart, height * 0.9f, Mathf.Pow(t, 0.9f)) * rng.Range(0.98f, 1.02f);
            Vector3 axis = TreeShapes.PointAtHeight(trunk, y);
            float length = Mathf.Lerp(5.2f, 2f, t) * rng.Range(0.85f, 1.15f);
            float droop = rng.Range(0.1f, 0.22f);
            float thick = Mathf.Lerp(0.24f, 0.1f, t);
            Vector3 start = axis - outward * (r0 * 0.2f);
            Vector3 mid = axis + outward * (length * 0.5f) - Vector3.up * (length * droop);
            Vector3 end = axis + outward * length - Vector3.up * (length * droop * 0.7f);
            tree.AddWood(Tube(tree, new[] { start, mid, end }, new[] { thick, thick * 0.6f }, 5, 0.06f, true), TreeSwatch.RedwoodBark);
            float pad = Mathf.Lerp(2.2f, 1.25f, t) * rng.Range(0.9f, 1.1f);
            AddClump(tree, end + Vector3.up * (pad * 0.12f), new Vector3(pad, pad * 0.42f, pad), TreeSwatch.RedwoodNeedle, 3, 0.2f, 0.14f);
            if (length > 4.1f)
                AddClump(tree, mid + outward * (length * 0.05f) + Vector3.up * (pad * 0.15f), new Vector3(pad * 0.78f, pad * 0.36f, pad * 0.78f), TreeSwatch.RedwoodNeedle, 2, 0.2f, 0.14f, -0.04f);
        }
        // A narrow, rounded top.
        Vector3 top = trunk[trunk.Length - 1];
        AddClump(tree, top - Vector3.up * 1.6f, new Vector3(1.35f, 2f, 1.35f), TreeSwatch.RedwoodNeedle, 2, 0.2f, 0.12f, 0.05f);
        AddClump(tree, top - Vector3.up * 4.2f, new Vector3(1.9f, 1.6f, 1.9f), TreeSwatch.RedwoodNeedle, 3, 0.2f, 0.12f);

        // Dead branch stubs on the bare trunk.
        int stubs = rng.Range(3, 7);
        float stubYaw = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < stubs; i++)
        {
            stubYaw += GoldenAngle + rng.Range(-0.4f, 0.4f);
            float y = rng.Range(height * 0.15f, crownStart - 1f);
            Vector3 axis = TreeShapes.PointAtHeight(trunk, y);
            Vector3 direction = (Horizontal(stubYaw) + Vector3.up * rng.Range(-0.15f, 0.25f)).normalized;
            float length = r0 + rng.Range(0.4f, 0.9f);
            tree.AddWood(Tube(tree, new[] { axis, axis + direction * (length * 0.6f), axis + direction * length }, new[] { 0.12f, 0.07f }, 4, 0.08f, true), TreeSwatch.RedwoodBark);
        }
    }

    /// <summary>
    /// A redwood's cross-section: deep furrows between rounded ridges (ten of them, each two sides at Low detail, three at
    /// High, five at Ultra).
    /// </summary>
    private static float[] Flutes(TreeDetail detail)
    {
        float[] ridge = detail == TreeDetail.Ultra ? new[] { 1f, 0.97f, 0.9f, 0.9f, 0.97f }
            : detail == TreeDetail.High ? new[] { 1f, 0.92f, 0.92f } : new[] { 1f, 0.9f };
        var profile = new float[10 * ridge.Length];
        for (int k = 0; k < profile.Length; k++)
            profile[k] = ridge[k % ridge.Length];
        return profile;
    }

    private static void BuildWorldTree(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        float trunkTop = rng.Range(8.5f, 10f);
        float strandRadius = rng.Range(0.85f, 1.05f);
        int strands = rng.Range(3, 5);
        float turns = rng.Range(0.45f, 0.75f) * (rng.Chance(0.5f) ? 1f : -1f);
        float spiral = rng.Range(0.8f, 1f);
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);

        // The trunk: strands twisting round each other, splaying out over the ground at the foot.
        const int steps = 7;
        for (int s = 0; s < strands; s++)
        {
            var path = new Vector3[steps + 1];
            var radii = new float[steps + 1];
            for (int j = 0; j <= steps; j++)
            {
                float t = j / (float)steps;
                float angle = yaw0 + s * Mathf.PI * 2f / strands + turns * Mathf.PI * 2f * t;
                float out_ = spiral * (1f + 1.4f * Mathf.Pow(1f - t, 3f));
                path[j] = Horizontal(angle) * out_ + Vector3.up * (trunkTop * t);
                radii[j] = strandRadius * Mathf.Lerp(1.3f, 0.78f, t);
            }
            path[0].y = -0.2f;
            tree.AddWood(Tube(tree, path, radii, 6, 0.06f), TreeSwatch.WorldBark);
        }
        Vector3 crown = Vector3.up * trunkTop;
        // A knot where the strands meet, at the top of the trunk.
        tree.AddWood(Tube(tree, new[] { crown - Vector3.up * 1.6f, crown, crown + Vector3.up * 1.8f }, new[] { spiral + strandRadius * 0.7f, spiral + strandRadius * 0.6f, strandRadius * 0.9f }, 8, 0.06f), TreeSwatch.WorldBark);

        // Great roots arching out over the ground; the highest make arches to walk under.
        int roots = rng.Range(5, 8);
        float rootYaw = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < roots; i++)
        {
            rootYaw += Mathf.PI * 2f / roots + rng.Range(-0.25f, 0.25f);
            Vector3 outward = Horizontal(rootYaw);
            bool arch = rng.Chance(0.4f);
            float reach = rng.Range(6f, 8.5f) + (arch ? 1.2f : 0f);
            float lift = arch ? rng.Range(2.6f, 3.4f) : rng.Range(1.2f, 1.9f);
            float thick = rng.Range(0.6f, 0.8f);
            var path = new[]
            {
                outward * (spiral * 0.6f) + Vector3.up * 3.2f,
                outward * (spiral + 1.9f) + Vector3.up * (lift + 0.4f),
                outward * (spiral + reach * 0.55f) + Vector3.up * lift,
                outward * (spiral + reach * 0.85f) + Vector3.up * (lift * 0.35f),
                outward * (spiral + reach) - Vector3.up * 0.25f,
            };
            tree.AddWood(Tube(tree, path, new[] { thick, thick * 0.85f, thick * 0.66f, thick * 0.5f, thick * 0.34f }, 5, 0.07f), TreeSwatch.WorldBark);
            if (rng.Chance(0.6f))
            {
                Vector3 centre = path[1] + Vector3.up * (thick * 0.75f) + outward * rng.Range(0f, 1f);
                float size = thick * rng.Range(0.8f, 1.1f);
                tree.AddMoss(TreeShapes.Blob(centre, new Vector3(size * 1.4f, size * 0.35f, size), tree.Ultra ? 2 : 1, 0.15f, rootYaw, tree.Fine));
            }
        }
        RootFlares(tree, Vector3.zero, spiral + strandRadius, rng.Range(5, 8), 2.2f, TreeSwatch.WorldBark);

        // Huge limbs spreading from the top of the trunk, steep and short or low and long by turns, each forking in two: a
        // leaf cluster on the fork and one on the branch that climbs on; the other branch reaches out under them.
        int limbs = rng.Range(5, 7);
        float limbYaw = rng.Range(0f, Mathf.PI * 2f);
        var hangs = new List<Vector3>();
        for (int i = 0; i < limbs; i++)
        {
            limbYaw += Mathf.PI * 2f / limbs + rng.Range(-0.3f, 0.3f);
            Vector3 outward = Horizontal(limbYaw);
            bool steep = i % 2 == 0;
            float length = steep ? rng.Range(5.8f, 7.2f) : rng.Range(8f, 10f);
            float rise = steep ? rng.Range(4f, 5.4f) : rng.Range(1.5f, 2.6f);
            float thick = rng.Range(0.62f, 0.8f);
            Vector3 start = crown + Vector3.up * rng.Range(-1f, 0.6f) - outward * 0.4f;
            Vector3 fork = start + outward * length + Vector3.up * rise;
            var limb = new[]
            {
                start,
                start + outward * (length * 0.35f) + Vector3.up * (rise * 0.7f),
                start + outward * (length * 0.7f) + Vector3.up * (rise * 1.02f),
                fork,
            };
            tree.AddWood(Tube(tree, limb, new[] { thick, thick * 0.78f, thick * 0.6f, thick * 0.48f }, 6, 0.06f), TreeSwatch.WorldBark);
            hangs.Add(limb[2]);
            float cluster = rng.Range(3.7f, 4.5f);
            AddClump(tree, fork + Vector3.up * (cluster * 0.3f), new Vector3(cluster, cluster * 0.6f, cluster), TreeSwatch.WorldLeaf, 3, 0.2f, 0.12f, 0f, 8);
            float turn = (rng.Chance(0.5f) ? -1f : 1f) * rng.Range(0.4f, 0.75f);
            Vector3 climb = (TreeShapes.Rotate(outward, Vector3.up, turn) + Vector3.up * rng.Range(0.7f, 1.05f)).normalized;
            float twig = rng.Range(3.2f, 4.2f);
            Vector3 tip = fork + climb * twig;
            tree.AddWood(Tube(tree, new[] { fork - outward * 0.3f, fork + climb * (twig * 0.5f), tip }, new[] { thick * 0.42f, thick * 0.26f }, 4, 0.06f, true), TreeSwatch.WorldBark);
            float c = rng.Range(3.1f, 3.9f);
            AddClump(tree, tip + Vector3.up * (c * 0.2f), new Vector3(c, c * 0.6f, c), TreeSwatch.WorldLeaf, 3, 0.2f, 0.12f, 0.03f, 8);
            Vector3 reach = (TreeShapes.Rotate(outward, Vector3.up, -turn) - Vector3.up * rng.Range(0.05f, 0.25f)).normalized;
            float far = rng.Range(2.6f, 3.6f);
            tree.AddWood(Tube(tree, new[] { fork - outward * 0.3f, fork + reach * (far * 0.5f), fork + reach * far }, new[] { thick * 0.36f, thick * 0.22f }, 4, 0.06f, true), TreeSwatch.WorldBark);
            hangs.Add(fork + reach * (far * 0.7f));
            hangs.Add(fork + climb * (twig * 0.4f));
        }
        // The crown over the middle: the highest layer of clusters, on thick branches climbing from the trunk.
        int crowns = rng.Range(2, 4);
        float crownYaw = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < crowns; i++)
        {
            crownYaw += Mathf.PI * 2f / crowns + rng.Range(-0.4f, 0.4f);
            Vector3 centre = crown + Horizontal(crownYaw) * rng.Range(1.2f, 3f) + Vector3.up * rng.Range(9.4f, 10.8f);
            float c = rng.Range(4.3f, 5.1f);
            AddClump(tree, centre, new Vector3(c, c * 0.62f, c), TreeSwatch.WorldLeaf, 3, 0.2f, 0.12f, 0.05f, 8);
            Vector3 direction = (centre - c * 0.3f * Vector3.up - crown).normalized;
            float climb = Vector3.Distance(crown, centre) - c * 0.3f;
            tree.AddWood(Tube(tree, new[] { crown, crown + direction * (climb * 0.5f), crown + direction * climb }, new[] { 0.6f, 0.4f }, 5, 0.06f, true), TreeSwatch.WorldBark);
        }

        // Vines hanging from the limbs, and golden fruit.
        int vines = rng.Range(8, 13);
        for (int i = 0; i < vines; i++)
        {
            Vector3 from = hangs[i % hangs.Count] + rng.OnCircle() * rng.Range(0.3f, 1.6f);
            float length = rng.Range(3f, Mathf.Max(3.2f, Mathf.Min(7f, from.y - 2.5f)));
            Vector3 sway = rng.OnCircle() * rng.Range(0.2f, 0.6f);
            var path = new[]
            {
                from + Vector3.up * 0.3f,
                from + sway * 0.5f + Vector3.down * (length * 0.4f),
                from + sway + Vector3.down * (length * 0.75f),
                from + sway * 0.8f + Vector3.down * length,
            };
            tree.AddVine(Tube(tree, path, new[] { 0.09f, 0.08f, 0.06f }, 3, 0.1f, true));
        }
        int fruit = rng.Range(8, 13);
        for (int i = 0; i < fruit; i++)
        {
            Vector3 from = hangs[(i * 3 + 1) % hangs.Count] + rng.OnCircle() * rng.Range(0.5f, 2.2f);
            float drop = rng.Range(0.6f, 1.4f);
            float size = rng.Range(0.26f, 0.36f);
            Vector3 centre = from + Vector3.down * drop;
            tree.AddVine(Tube(tree, new[] { from + Vector3.up * 0.3f, centre + Vector3.up * (size * 0.5f) }, new[] { 0.035f }, 3, 0.05f, true));
            tree.AddGoldenFruit(TreeShapes.Blob(centre, new Vector3(size, size * 1.15f, size), tree.Ultra ? 2 : 1, 0.06f, tree.Fine.Range(0f, Mathf.PI * 2f), tree.Fine));
        }
    }
}
