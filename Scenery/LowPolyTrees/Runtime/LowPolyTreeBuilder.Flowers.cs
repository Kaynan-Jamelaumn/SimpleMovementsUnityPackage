using System.Collections.Generic;
using UnityEngine;

// The flowers - daisies, poppies, sunflowers, tulips, bluebells, roses, lilies, foxgloves and dandelions, whose flower
// heads are their produce - and the wild plants that fill the ground and the water's edge, with nothing to pick: ferns,
// tufts of grass, reeds and water lilies.
public static partial class LowPolyTreeBuilder
{
    private static void BuildDaisy(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        TreeSwatch leaf = TreeSwatch.HerbLeaf;
        // A cushion: two or three rosettes of spoon-shaped leaves, and a crowd of daisies on short stalks fanning out over
        // them, their faces turned up and out so they show from the side too.
        int clumps = rng.Range(2, 4);
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);
        for (int c = 0; c < clumps; c++)
        {
            Vector3 centre = c == 0 ? Vector3.zero : Horizontal(yaw0 + c * Mathf.PI * 2f / (clumps - 1) + rng.Range(-0.4f, 0.4f)) * rng.Range(0.07f, 0.1f);
            Rosette(tree, centre, rng.Range(10, 14), 0.085f, 0.032f, 0.22f, 0.95f, 0.22f, LeafShape.Spoon, leaf, 0.12f);
            int flowers = rng.Range(4, 7);
            float turn = rng.Range(0f, Mathf.PI * 2f);
            for (int f = 0; f < flowers; f++)
            {
                Vector3 outward = Horizontal(turn + f * GoldenAngle + rng.Range(-0.3f, 0.3f));
                Vector3[] path = Fountain(centre + outward * 0.006f, outward, rng.Range(0.08f, 0.16f), rng.Range(0.03f, 0.08f), Vector3.zero);
                Stalk(tree, path, 0.0024f, 0.0018f);
                tree.FruitAt(path[3], Vector3.up + outward * rng.Range(0.5f, 0.85f), rng.Range(0.9f, 1.1f));
            }
        }
    }

    private static void BuildPoppy(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        TreeSwatch leaf = TreeSwatch.HerbLeaf;
        // A rosette of deeply lobed leaves, and wiry stalks wavering up and out of it, a poppy facing up and out on each.
        int leaves = rng.Range(8, 12);
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < leaves; i++)
        {
            Vector3 outward = Horizontal(yaw0 + i * GoldenAngle + rng.Range(-0.2f, 0.2f));
            float t = i / (float)(leaves - 1);
            tree.AddLeaves(SerratedBlade(tree, outward * 0.01f + Vector3.up * 0.004f, outward, rng.Range(0.14f, 0.19f) * Mathf.Lerp(1f, 0.75f, t),
                Mathf.Lerp(0.45f, 1.05f, t) + rng.Range(-0.1f, 0.1f), rng.Range(0.3f, 0.6f), rng.Range(0.045f, 0.055f), 0.15f, 5, 0.003f), leaf, rng.Range(-0.12f, -0.04f));
        }
        int stalks = rng.Range(6, 10);
        float turn = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < stalks; i++)
        {
            Vector3 outward = Horizontal(turn + i * GoldenAngle + rng.Range(-0.2f, 0.2f));
            Vector3 side = Vector3.Cross(Vector3.up, outward);
            Vector3[] path = Fountain(outward * 0.012f, outward, rng.Range(0.22f, 0.36f), rng.Range(0.05f, 0.13f), side * rng.Range(-0.02f, 0.02f));
            Stalk(tree, path, 0.0026f, 0.0019f, TreeSwatch.PlantStem, 0.04f);
            if (rng.Chance(0.5f))
            {
                Vector3 at = TreeShapes.Bezier(path[0], path[1], path[2], 0.4f);
                tree.AddLeaves(SerratedBlade(tree, at, TreeShapes.Rotate(outward, Vector3.up, rng.Range(-1f, 1f)), rng.Range(0.05f, 0.07f), 0.6f, 0.4f, 0.022f, 0.12f, 3, 0.002f),
                    leaf, -0.04f);
            }
            tree.FruitAt(path[3], Vector3.up + outward * rng.Range(0.45f, 0.7f), rng.Range(0.9f, 1.15f));
        }
    }

    private static void BuildSunflower(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        TreeSwatch leaf = TreeSwatch.HerbLeaf;
        // One to three tall, stout stalks clothed in big heart-shaped leaves, each topped by a broad head, all facing about
        // the same way (the sun); the tallest often with a smaller head on a side shoot.
        int stalks = rng.Range(1, 4);
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);
        float facing = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < stalks; i++)
        {
            Vector3 foot = i == 0 ? Vector3.zero : Horizontal(yaw0 + i * 2.2f) * rng.Range(0.2f, 0.28f);
            float h = rng.Range(1.3f, 1.7f) * (i == 0 ? 1f : 0.85f);
            Vector3 face = Horizontal(facing + rng.Range(-0.7f, 0.7f));
            Vector3 top = foot + face * rng.Range(0.1f, 0.16f) + Vector3.up * h;
            var path = new[] { foot, foot + Vector3.up * (h * 0.45f) + face * 0.01f, foot + Vector3.up * (h * 0.85f) + face * 0.03f, top };
            Stalk(tree, path, 0.028f, 0.015f, TreeSwatch.PlantStem, 0.02f);
            LeavesUp(tree, path, rng.Range(8, 11), 0.08f, 0.86f, false, 0.36f, 0.3f, 0.2f, 0.4f, LeafShape.Heart, leaf, -0.1f, 0.5f);
            tree.FruitAt(top, face + Vector3.up * 0.35f, rng.Range(0.95f, 1.1f));
            if (i == 0 && rng.Chance(0.7f))
            {
                Vector3 from = TreeShapes.PointAtHeight(path, foot.y + h * rng.Range(0.62f, 0.72f));
                Vector3 way = Horizontal(facing + (rng.Chance(0.5f) ? 1f : -1f) * rng.Range(0.7f, 1.1f));
                Vector3 to = from + way * rng.Range(0.16f, 0.22f) + Vector3.up * rng.Range(0.18f, 0.26f);
                Stalk(tree, Arc(from, to, 0.02f), 0.01f, 0.007f, TreeSwatch.PlantStem, 0.02f);
                tree.FruitAt(to, face + way * 0.4f + Vector3.up * 0.45f, rng.Range(0.55f, 0.65f));
            }
        }
    }

    private static void BuildTulip(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        TreeSwatch leaf = TreeSwatch.HerbLeaf;
        // A clump of tulips close together: two or three broad leaves curving out from the foot of each, and a straight
        // stalk with its cup, leaning a little out of the clump.
        int count = rng.Range(4, 8);
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < count; i++)
        {
            Vector3 at = Horizontal(yaw0 + i * GoldenAngle) * (0.11f * Mathf.Sqrt(i / (float)count));
            Vector3 away = at.sqrMagnitude > 1e-6f ? at.normalized : Horizontal(yaw0);
            int pair = rng.Range(2, 4);
            float yaw = rng.Range(0f, Mathf.PI * 2f);
            for (int k = 0; k < pair; k++)
            {
                Vector3 outward = Horizontal(yaw + k * Mathf.PI * 2f / pair + rng.Range(-0.3f, 0.3f));
                tree.AddLeaves(PlantLeaf(tree, at + Vector3.up * 0.004f, Lean(outward, rng.Range(0.8f, 1.15f)), rng.Range(0.15f, 0.21f), rng.Range(0.05f, 0.064f),
                    rng.Range(0.3f, 0.5f), LeafShape.Lance, 0.3f), leaf, rng.Range(-0.04f, 0.04f));
            }
            float h = rng.Range(0.24f, 0.36f);
            Vector3 lean = away * rng.Range(0.015f, 0.04f) + rng.OnCircle() * 0.012f;
            Vector3 top = at + lean + Vector3.up * h;
            Stalk(tree, Arc(at, top, 0.006f), 0.0042f, 0.0034f, TreeSwatch.PlantStem, 0.02f);
            tree.FruitAt(top, Vector3.up + lean * 6f, rng.Range(0.95f, 1.1f));
        }
    }

    private static void BuildBluebell(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        TreeSwatch leaf = TreeSwatch.HerbLeaf;
        // A fountain of glossy strap leaves, and stalks that arch over at the top with bells hanging along their outer side.
        Rosette(tree, Vector3.zero, rng.Range(10, 14), 0.25f, 0.026f, 0.55f, 1.1f, 0.6f, LeafShape.Strap, leaf, 0.2f);
        int stalks = rng.Range(4, 7);
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < stalks; i++)
        {
            Vector3 outward = Horizontal(yaw0 + i * GoldenAngle + rng.Range(-0.2f, 0.2f));
            Vector3 side = Vector3.Cross(Vector3.up, outward);
            float h = rng.Range(0.22f, 0.3f);
            Vector3 foot = outward * 0.01f;
            var path = new[]
            {
                foot,
                foot + Vector3.up * (h * 0.55f) + outward * 0.02f,
                foot + Vector3.up * h + outward * 0.06f,
                foot + Vector3.up * (h * 0.9f) + outward * 0.11f,
            };
            Stalk(tree, path, 0.0028f, 0.0017f);
            int bells = rng.Range(6, 9);
            for (int b = 0; b < bells; b++)
            {
                float t = Mathf.Lerp(0.05f, 1f, b / (float)(bells - 1));
                Vector3 at = TreeShapes.Bezier(path[1], path[2], path[3], t);
                float s = b % 2 == 0 ? 1f : -1f;
                tree.FruitAt(at + side * (0.006f * s) - Vector3.up * 0.004f, Vector3.down + outward * 0.4f + side * (0.3f * s), Mathf.Lerp(1.05f, 0.72f, t));
            }
        }
    }

    private static void BuildRose(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        TreeSwatch leaf = TreeSwatch.HerbLeaf;
        // A rounded shrub: green canes arching up and out from the crown, densely leafy (leaves of three broad leaflets on
        // both sides), a rose on every tip and on short side shoots, so the roses dot the whole dome.
        int canes = rng.Range(7, 10);
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < canes; i++)
        {
            Vector3 outward = Horizontal(yaw0 + i * Mathf.PI * 2f / canes + rng.Range(-0.3f, 0.3f));
            Vector3 side = Vector3.Cross(Vector3.up, outward);
            float h = rng.Range(0.42f, 0.62f);
            float reach = rng.Range(0.2f, 0.34f);
            Vector3 foot = outward * 0.025f;
            // Out from low down and arching over: the canes together make a dome, not a vase.
            var cane = new[]
            {
                foot,
                foot + outward * (reach * 0.38f) + Vector3.up * (h * 0.48f),
                foot + outward * (reach * 0.76f) + Vector3.up * (h * 0.92f),
                foot + outward * reach + Vector3.up * (h * 0.8f),
            };
            tree.AddStalk(Tube(tree, cane, new[] { 0.0085f, 0.0068f, 0.0052f, 0.004f }, 4, 0.05f), TreeSwatch.PlantStem, -0.1f);
            if (tree.High)
            {
                // Thorns: little hooked cones (High detail's small extras, from its own draws).
                TreeRandom fine = tree.Fine;
                for (int k = 0; k < 4; k++)
                {
                    Vector3 at = OnPolyline(cane, fine.Range(0.1f, 0.8f));
                    Vector3 dir = (Horizontal(fine.Range(0f, Mathf.PI * 2f)) + Vector3.down * 0.3f).normalized;
                    tree.AddStalk(TreeShapes.Tube(new[] { at - dir * 0.005f, at + dir * 0.012f }, new[] { 0.003f }, 3, 0f, fine, true), TreeSwatch.CherryBark);
                }
            }
            int leaves = rng.Range(6, 9);
            for (int k = 0; k < leaves; k++)
            {
                float t = Mathf.Lerp(0.22f, 0.96f, k / (float)(leaves - 1)) + rng.Range(-0.03f, 0.03f);
                float s = k % 2 == 0 ? 1f : -1f;
                RoseLeaf(tree, OnPolyline(cane, t), (side * s + outward * 0.4f + Vector3.up * 0.3f).normalized, rng.Range(0.058f, 0.072f), leaf);
            }
            tree.FruitAt(cane[3] + Vector3.up * 0.008f, Vector3.up + outward * 0.5f, rng.Range(0.95f, 1.1f));
            // Side shoots ending in roses, out of the dome's face.
            int shoots = rng.Range(1, 3);
            for (int k = 0; k < shoots; k++)
            {
                Vector3 from = OnPolyline(cane, rng.Range(0.35f, 0.7f));
                float s = k % 2 == 0 ? 1f : -1f;
                Vector3 way = (outward + side * (0.8f * s)).normalized;
                Vector3 to = from + way * rng.Range(0.07f, 0.11f) + Vector3.up * rng.Range(0.05f, 0.09f);
                tree.AddStalk(TreeShapes.Tube(new[] { from, to }, new[] { 0.0035f, 0.0028f }, tree.High ? 4 : 3, 0f, tree.Fine), TreeSwatch.PlantStem, -0.1f);
                RoseLeaf(tree, Vector3.Lerp(from, to, 0.5f), (Vector3.Cross(Vector3.up, way) * -s + way * 0.3f + Vector3.up * 0.3f).normalized, rng.Range(0.05f, 0.06f), leaf);
                tree.FruitAt(to + Vector3.up * 0.004f, Vector3.up + way * 0.7f, rng.Range(0.85f, 1f));
            }
        }
    }

    /// <summary>
    /// A rose's leaf off its cane at <paramref name="at"/>, pointing <paramref name="dir"/>: a pair of broad leaflets and
    /// one on the end, <paramref name="size"/> long, tipped every which way.
    /// </summary>
    private static void RoseLeaf(Assembly tree, Vector3 at, Vector3 dir, float size, TreeSwatch swatch)
    {
        TreeRandom rng = tree.Shape;
        for (int l = 0; l < 3; l++)
        {
            float spread = l == 2 ? 0f : (l == 0 ? 0.9f : -0.9f);
            Vector3 from = at + dir * (size * (l < 2 ? 0.3f : 0.75f));
            Vector3 way = TreeShapes.Rotate(dir, Vector3.up, spread + rng.Range(-0.15f, 0.15f));
            tree.AddLeaves(PlantLeaf(tree, from, way + Vector3.up * rng.Range(0f, 0.3f), size * (l < 2 ? 0.85f : 1f), size * 0.68f, 0.12f, LeafShape.Oval, 0.15f,
                rng.Range(-0.5f, 0.5f)), swatch, rng.Range(-0.07f, 0f));
        }
    }

    /// <summary>The point <paramref name="t"/> of the way along <paramref name="points"/>, by segment (each an equal share).</summary>
    private static Vector3 OnPolyline(IList<Vector3> points, float t)
    {
        float s = Mathf.Clamp01(t) * (points.Count - 1);
        int k = Mathf.Min(points.Count - 2, (int)s);
        return Vector3.Lerp(points[k], points[k + 1], s - k);
    }

    /// <summary>
    /// A flower's stalk from <paramref name="foot"/>, <paramref name="height"/> high, curving out by
    /// <paramref name="reach"/> along <paramref name="outward"/> (more towards its top, like a fountain's jet) and wavering
    /// by <paramref name="waver"/> at its upper middle: four points, its top last.
    /// </summary>
    private static Vector3[] Fountain(Vector3 foot, Vector3 outward, float height, float reach, Vector3 waver) => new[]
    {
        foot,
        foot + Vector3.up * (height * 0.38f) + outward * (reach * 0.1f) + waver * 0.5f,
        foot + Vector3.up * (height * 0.74f) + outward * (reach * 0.42f) + waver,
        foot + Vector3.up * height + outward * reach,
    };

    private static void BuildLily(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        TreeSwatch leaf = TreeSwatch.HerbLeaf;
        // A few stems clothed all the way up in narrow leaves, two to four trumpets on short stalks facing out from each top.
        int stems = rng.Range(3, 6);
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < stems; i++)
        {
            Vector3 foot = i == 0 ? Vector3.zero : Horizontal(yaw0 + i * GoldenAngle) * rng.Range(0.06f, 0.12f);
            Vector3 away = foot.sqrMagnitude > 1e-6f ? foot.normalized : Horizontal(yaw0 + Mathf.PI);
            float h = rng.Range(0.55f, 0.8f) * (i == 0 ? 1f : 0.9f);
            Vector3 top = foot + away * rng.Range(0.03f, 0.07f) + Vector3.up * h;
            Vector3[] path = Arc(foot, top, 0.015f);
            Stalk(tree, path, 0.006f, 0.0042f, TreeSwatch.PlantStem, 0.02f);
            LeavesUp(tree, path, rng.Range(9, 13), 0.06f, 0.86f, false, 0.12f, 0.034f, 0.65f, 0.32f, LeafShape.Lance, leaf, 0.15f, 0.6f);
            int blooms = rng.Range(2, 5);
            float yaw = rng.Range(0f, Mathf.PI * 2f);
            for (int b = 0; b < blooms; b++)
            {
                Vector3 outward = Horizontal(yaw + b * Mathf.PI * 2f / blooms + rng.Range(-0.3f, 0.3f));
                Vector3 from = top - Vector3.up * (0.035f * b);
                Vector3 at = from + outward * 0.045f + Vector3.up * 0.022f;
                Stalk(tree, new[] { from, at }, 0.003f, 0.0025f);
                tree.FruitAt(at, outward + Vector3.up * 0.35f, rng.Range(0.92f, 1.08f));
            }
        }
    }

    private static void BuildFoxglove(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        TreeSwatch leaf = TreeSwatch.HerbLeaf;
        // A mound of big soft leaves and one to three tall spikes, crowded with bells from half way up, smaller towards
        // the tip, hanging out all round.
        Rosette(tree, Vector3.zero, rng.Range(10, 14), 0.27f, 0.1f, 0.22f, 0.95f, 0.3f, LeafShape.Oval, leaf, 0.12f, -0.02f);
        int spikes = rng.Range(1, 4);
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);
        for (int s = 0; s < spikes; s++)
        {
            Vector3 foot = s == 0 ? Vector3.zero : Horizontal(yaw0 + s * 2.4f) * rng.Range(0.05f, 0.09f);
            Vector3 away = foot.sqrMagnitude > 1e-6f ? foot.normalized : Horizontal(yaw0);
            float h = rng.Range(0.75f, 1.0f) * (s == 0 ? 1f : 0.82f);
            Vector3 top = foot + away * rng.Range(0.03f, 0.07f) + Vector3.up * h;
            Vector3[] path = Arc(foot, top, 0.02f);
            Stalk(tree, path, 0.0075f, 0.0032f);
            LeavesUp(tree, path, 4, 0.06f, 0.4f, false, 0.11f, 0.045f, 0.6f, 0.25f, LeafShape.Lance, leaf, 0.05f, 0.5f);
            Vector3 face = Horizontal(rng.Range(0f, Mathf.PI * 2f));
            int bells = rng.Range(12, 18);
            for (int b = 0; b < bells; b++)
            {
                float t = Mathf.Lerp(0.42f, 0.96f, b / (float)(bells - 1));
                Vector3 at = TreeShapes.PointAtHeight(path, foot.y + h * t);
                Vector3 dir = TreeShapes.Rotate(face, Vector3.up, b * 2.4f + rng.Range(-0.3f, 0.3f));
                tree.FruitAt(at + dir * 0.008f, dir + Vector3.down * 0.55f, Mathf.Lerp(1.1f, 0.62f, (t - 0.42f) / 0.54f));
            }
        }
    }

    private static void BuildDandelion(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        TreeSwatch leaf = TreeSwatch.HerbLeaf;
        // A flat rosette of deeply toothed leaves and hollow stalks fanning out of it, each with a head (yellow, then a
        // seed clock).
        int leaves = rng.Range(9, 13);
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < leaves; i++)
        {
            Vector3 outward = Horizontal(yaw0 + i * GoldenAngle + rng.Range(-0.2f, 0.2f));
            float t = i / (float)(leaves - 1);
            tree.AddLeaves(SerratedBlade(tree, outward * 0.008f + Vector3.up * 0.004f, outward, rng.Range(0.1f, 0.15f) * Mathf.Lerp(1f, 0.8f, t),
                Mathf.Lerp(0.2f, 0.6f, t) + rng.Range(-0.08f, 0.08f), rng.Range(0.05f, 0.25f), rng.Range(0.032f, 0.04f), 0.1f, 5, 0.0025f), leaf, rng.Range(-0.05f, 0.05f));
        }
        int heads = rng.Range(4, 8);
        float turn = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < heads; i++)
        {
            Vector3 outward = Horizontal(turn + i * GoldenAngle + rng.Range(-0.3f, 0.3f));
            Vector3[] path = Fountain(outward * 0.008f, outward, rng.Range(0.08f, 0.2f), rng.Range(0.025f, 0.07f), Vector3.zero);
            Stalk(tree, path, 0.0028f, 0.0022f);
            tree.FruitAt(path[3], Vector3.up + outward * rng.Range(0.4f, 0.7f), rng.Range(0.9f, 1.1f));
        }
    }

    // ------------------------------------------------------------------ wild plants

    private static void BuildFern(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        TreeSwatch leaf = TreeSwatch.FernFrond;
        // A rosette of arching fronds, each lined with leaflets (its saw-toothed edge), and a curled fiddlehead or two.
        int fronds = rng.Range(7, 11);
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < fronds; i++)
        {
            Vector3 outward = Horizontal(yaw0 + i * GoldenAngle + rng.Range(-0.2f, 0.2f));
            float length = rng.Range(0.75f, 1.05f);
            Vector3 start = outward * 0.03f + Vector3.up * 0.02f;
            tree.AddLeaves(SerratedBlade(tree, start, outward, length, rng.Range(0.8f, 1.15f), rng.Range(0.3f, 0.7f), rng.Range(0.2f, 0.26f), 0.12f, 8, 0.006f), leaf,
                rng.Range(-0.05f, 0.05f));
        }
        int heads = rng.Range(1, 3);
        for (int k = 0; k < heads; k++)
        {
            Vector3 outward = Horizontal(rng.Range(0f, Mathf.PI * 2f));
            Vector3 foot = outward * 0.02f;
            float h = rng.Range(0.14f, 0.2f);
            // Up, then curling over and back on itself.
            var path = new[]
            {
                foot,
                foot + Vector3.up * (h * 0.6f),
                foot + Vector3.up * h + outward * 0.02f,
                foot + Vector3.up * (h * 0.95f) + outward * 0.045f,
                foot + Vector3.up * (h * 0.82f) + outward * 0.035f,
            };
            tree.AddLeaves(Tube(tree, path, new[] { 0.006f, 0.0055f, 0.007f, 0.008f, 0.006f }, 4, 0.05f, true, smooth: false), leaf, 0.1f);
        }
    }

    private static void BuildGrassTuft(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        TreeSwatch blade = TreeSwatch.GrassBlade;
        // Thin blades arching out of one crown, and a few seed heads on straw-coloured stalks.
        int blades = rng.Range(20, 30);
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < blades; i++)
        {
            Vector3 outward = Horizontal(yaw0 + i * GoldenAngle + rng.Range(-0.2f, 0.2f));
            Vector3 start = outward * rng.Range(0.005f, 0.04f);
            tree.AddLeaves(PlantLeaf(tree, start, Lean(outward, rng.Range(0.95f, 1.45f)), rng.Range(0.25f, 0.5f), rng.Range(0.012f, 0.018f), rng.Range(0.25f, 0.7f), LeafShape.Strap),
                blade, rng.Range(-0.08f, 0.06f));
        }
        int heads = rng.Range(2, 5);
        for (int k = 0; k < heads; k++)
        {
            Vector3 outward = Horizontal(rng.Range(0f, Mathf.PI * 2f));
            Vector3 foot = outward * 0.01f;
            Vector3 top = foot + outward * rng.Range(0.05f, 0.12f) + Vector3.up * rng.Range(0.4f, 0.6f);
            Vector3[] path = Arc(foot, top, 0.02f);
            Stalk(tree, path, 0.0018f, 0.0014f, TreeSwatch.Straw);
            Vector3 dir = (top - path[1]).normalized;
            Spike(tree, top - dir * 0.05f, dir, 0.07f, 0.007f, 4, TreeSwatch.Straw, false);
        }
    }

    private static void BuildReeds(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        TreeSwatch blade = TreeSwatch.GrassBlade;
        // Tall strap leaves and stalks with cattails: a brown velvet head under the top and a thin spike above it.
        int leaves = rng.Range(14, 20);
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < leaves; i++)
        {
            Vector3 outward = Horizontal(yaw0 + i * GoldenAngle + rng.Range(-0.2f, 0.2f));
            Vector3 start = outward * rng.Range(0.01f, 0.12f) + Horizontal(rng.Range(0f, Mathf.PI * 2f)) * 0.03f;
            tree.AddLeaves(PlantLeaf(tree, start, Lean(outward, rng.Range(1.25f, 1.5f)), rng.Range(0.9f, 1.5f), rng.Range(0.025f, 0.035f), rng.Range(0.12f, 0.35f), LeafShape.Strap),
                blade, rng.Range(-0.1f, 0.04f));
        }
        int stalks = rng.Range(4, 7);
        for (int k = 0; k < stalks; k++)
        {
            Vector3 outward = Horizontal(rng.Range(0f, Mathf.PI * 2f));
            float h = rng.Range(1.4f, 1.9f);
            Vector3 foot = outward * rng.Range(0.01f, 0.1f);
            Vector3 top = foot + outward * rng.Range(0.04f, 0.12f) + Vector3.up * h;
            Vector3[] path = Arc(foot, top, 0.03f);
            Stalk(tree, path, 0.0065f, 0.004f, TreeSwatch.PlantStem);
            Vector3 dir = (top - path[1]).normalized;
            Vector3 a = top - dir * 0.2f, b = top - dir * 0.04f;
            tree.AddPetals(Tube(tree, new[] { a, Vector3.Lerp(a, b, 0.5f), b }, new[] { 0.02f, 0.022f, 0.019f }, 6, 0.04f), TreeSwatch.Cattail);
            Stalk(tree, new[] { b, top + dir * 0.08f }, 0.003f, 0.0015f, TreeSwatch.Cattail);
        }
    }

    private static void BuildWaterLily(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        TreeSwatch leaf = TreeSwatch.LilyPad;
        // Round, notched pads floating on the water (y = 0 is its surface) and a flower or two sitting on it.
        int pads = rng.Range(5, 8);
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < pads; i++)
        {
            // Spread on a sunflower spiral, so they touch but do not stack.
            float reach = 0.62f * Mathf.Sqrt((i + 0.5f) / pads);
            Vector3 at = Horizontal(yaw0 + i * GoldenAngle) * reach;
            float r = rng.Range(0.13f, 0.2f) * (i == 0 ? 1.1f : 1f);
            tree.AddLeaves(Pad(tree, at, r, rng.Range(0f, Mathf.PI * 2f), rng.Range(0.35f, 0.6f)), leaf, rng.Range(-0.06f, 0.06f));
        }
        int flowers = rng.Range(1, 3);
        for (int f = 0; f < flowers; f++)
        {
            Vector3 at = (f == 0 ? Vector3.zero : rng.OnCircle() * rng.Range(0.25f, 0.4f)) + Vector3.up * 0.015f;
            TreeSwatch petal = rng.Chance(0.5f) ? TreeSwatch.MushroomSpot : TreeSwatch.BlossomLight;
            float twist = rng.Range(0f, Mathf.PI * 2f);
            // Two rings of pointed petals: the outer spread wide, the inner standing up; a yellow heart.
            for (int ringIndex = 0; ringIndex < 2; ringIndex++)
            {
                int petals = 8;
                float lift = ringIndex == 0 ? 0.35f : 0.95f;
                float length = ringIndex == 0 ? 0.07f : 0.055f;
                for (int p = 0; p < petals; p++)
                {
                    Vector3 outward = Horizontal(twist + (p + 0.5f * ringIndex) * Mathf.PI * 2f / petals);
                    tree.AddPetals(Petal(tree, at + outward * 0.008f, Lean(outward, lift), Vector3.up, length, length * 0.42f), petal, ringIndex * 0.06f);
                }
            }
            tree.AddPetals(TreeShapes.Blob(at + Vector3.up * 0.012f, new Vector3(0.014f, 0.01f, 0.014f), 0, 0f, 0f, tree.Fine), TreeSwatch.PetalYellow);
        }
    }

    /// <summary>
    /// A water lily's pad: a thin disc of <paramref name="r"/> on the water round <paramref name="centre"/>, with a wedge of
    /// <paramref name="notch"/> radians cut out at <paramref name="yaw"/>.
    /// </summary>
    private static TreeShell Pad(Assembly tree, Vector3 centre, float r, float yaw, float notch)
    {
        TreeRandom rng = tree.Fine;
        int points = tree.Ultra ? 20 : tree.High ? 14 : 9;
        const float thickness = 0.012f;
        var shell = new TreeShell();
        int ct = shell.Add(centre + Vector3.up * thickness);
        int cb = shell.Add(centre);
        var top = new int[points];
        var bottom = new int[points];
        for (int i = 0; i < points; i++)
        {
            float a = yaw + notch * 0.5f + (Mathf.PI * 2f - notch) * i / (points - 1);
            Vector3 p = centre + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * (r * rng.Range(0.95f, 1.03f));
            // The rim curls up a little.
            top[i] = shell.Add(p + Vector3.up * (thickness + 0.006f));
            bottom[i] = shell.Add(p + Vector3.up * 0.004f);
        }
        for (int i = 0; i < points - 1; i++)
        {
            shell.Face(ct, top[i + 1], top[i]);
            shell.Face(cb, bottom[i], bottom[i + 1]);
            shell.Face(top[i], top[i + 1], bottom[i + 1]);
            shell.Face(top[i], bottom[i + 1], bottom[i]);
        }
        // The notch's two straight edges.
        int last = points - 1;
        shell.Face(ct, top[0], bottom[0]);
        shell.Face(ct, bottom[0], cb);
        shell.Face(ct, cb, bottom[last]);
        shell.Face(ct, bottom[last], top[last]);
        shell.FaceOutwards();
        return shell;
    }
}
