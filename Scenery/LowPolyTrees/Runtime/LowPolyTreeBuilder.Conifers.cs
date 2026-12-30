using System.Collections.Generic;
using UnityEngine;

// The conifers: pine, fir and cypress.
public static partial class LowPolyTreeBuilder
{
    private static void BuildPine(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        float height = rng.Range(8.5f, 10.5f);
        float r0 = rng.Range(0.21f, 0.27f);
        var trunk = new[]
        {
            Vector3.zero,
            new Vector3(0f, 0.5f, 0f),
            new Vector3(0f, height * 0.4f, 0f) + rng.OnCircle() * 0.08f,
            new Vector3(0f, height * 0.86f, 0f) + rng.OnCircle() * 0.12f,
        };
        tree.AddWood(Tube(tree, trunk, new[] { r0 * 1.5f, r0, r0 * 0.72f, 0.07f }, 7, 0.08f), TreeSwatch.Bark);
        RootFlares(tree, Vector3.zero, r0 * 1.25f, rng.Range(4, 6), 0.6f, TreeSwatch.Bark);

        // Tiers of needles, each a jagged, drooping cone whose top hides under the next one.
        int tiers = rng.Range(5, 8);
        float firstRim = rng.Range(1.9f, 2.4f);
        float lastRim = height * rng.Range(0.7f, 0.75f);
        float baseRadius = rng.Range(2.3f, 2.8f);
        for (int i = 0; i < tiers; i++)
        {
            float t = i / (float)(tiers - 1);
            float rimY = Mathf.Lerp(firstRim, lastRim, t);
            float radius = Mathf.Lerp(baseRadius, baseRadius * 0.34f, t) * rng.Range(0.92f, 1.08f);
            float apexY = i == tiers - 1 ? height : rimY + Mathf.Lerp(2.4f, 1.8f, t) * rng.Range(0.95f, 1.05f);
            Vector3 axis = TreeShapes.PointAtHeight(trunk, rimY);
            axis.y = 0f;
            int points = rng.Range(8, 12);
            if (tree.Ultra)
                points = points * 3 / 2;
            tree.AddLeaves(PineTier(tree, axis, rimY, apexY, radius, points, 0.16f), TreeSwatch.PineNeedle);
        }

        // Dead branch stubs on the bare trunk below the needles.
        int stubs = rng.Range(2, 5);
        float yaw = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < stubs; i++)
        {
            yaw += GoldenAngle + rng.Range(-0.4f, 0.4f);
            Vector3 start = TreeShapes.PointAtHeight(trunk, rng.Range(0.9f, firstRim - 0.25f));
            Vector3 direction = (Horizontal(yaw) + Vector3.up * rng.Range(-0.1f, 0.35f)).normalized;
            float length = r0 + rng.Range(0.2f, 0.45f);
            tree.AddWood(Tube(tree, new[] { start, start + direction * (length * 0.6f), start + direction * length }, new[] { 0.06f, 0.04f }, 4, 0.08f, true), TreeSwatch.Bark);
        }
    }

    private static void BuildFir(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        float height = rng.Range(10f, 12.5f);
        float r0 = rng.Range(0.2f, 0.26f);
        var trunk = new[]
        {
            Vector3.zero,
            new Vector3(0f, 0.5f, 0f),
            new Vector3(0f, height * 0.45f, 0f) + rng.OnCircle() * 0.06f,
            new Vector3(0f, height * 0.9f, 0f) + rng.OnCircle() * 0.08f,
        };
        tree.AddWood(Tube(tree, trunk, new[] { r0 * 1.5f, r0, r0 * 0.7f, 0.06f }, 7, 0.07f), TreeSwatch.Bark);
        RootFlares(tree, Vector3.zero, r0 * 1.25f, rng.Range(4, 6), 0.5f, TreeSwatch.Bark);

        // Many narrow tiers from near the ground to a spire: a dense, slender cone.
        int tiers = rng.Range(8, 11);
        float firstRim = rng.Range(0.9f, 1.25f);
        float lastRim = height * rng.Range(0.8f, 0.84f);
        float baseRadius = rng.Range(1.6f, 2.0f);
        for (int i = 0; i < tiers; i++)
        {
            float t = i / (float)(tiers - 1);
            float rimY = Mathf.Lerp(firstRim, lastRim, Mathf.Pow(t, 0.92f));
            float radius = Mathf.Lerp(baseRadius, 0.36f, t) * rng.Range(0.93f, 1.07f);
            float apexY = i == tiers - 1 ? height : rimY + Mathf.Lerp(1.9f, 1.2f, t) * rng.Range(0.95f, 1.05f);
            Vector3 axis = TreeShapes.PointAtHeight(trunk, rimY);
            axis.y = 0f;
            int points = rng.Range(6, 9);
            if (tree.Ultra)
                points = points * 3 / 2;
            tree.AddLeaves(PineTier(tree, axis, rimY, apexY, radius, points, 0.22f), TreeSwatch.FirNeedle);
        }
    }

    private static void BuildCypress(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        float height = rng.Range(8.5f, 11f);
        float r0 = rng.Range(0.16f, 0.2f);
        float width = rng.Range(0.95f, 1.15f);
        Vector3 lean = rng.OnCircle() * rng.Range(0.05f, 0.18f);
        var trunk = new[]
        {
            Vector3.zero,
            new Vector3(0f, 0.4f, 0f),
            lean * 0.5f + Vector3.up * (height * 0.5f),
            lean + Vector3.up * (height * 0.85f),
        };
        tree.AddWood(Tube(tree, trunk, new[] { r0 * 1.4f, r0, r0 * 0.7f, 0.05f }, 6, 0.07f), TreeSwatch.Bark);
        RootFlares(tree, Vector3.zero, r0 * 1.2f, rng.Range(3, 5), 0.35f, TreeSwatch.Bark);

        // A tall flame of foliage: a faceted column, widest a third of the way up, narrowing to a point...
        float bottom = rng.Range(0.55f, 0.85f);
        int sides = tree.Ultra ? 26 : tree.High ? 18 : 10;
        int rings = tree.Ultra ? 24 : tree.High ? 16 : 9;
        float twist = rng.Range(0f, Mathf.PI * 2f);
        TreeRandom fine = tree.Fine;
        float bump = tree.Ultra ? 0.06f : tree.High ? 0.08f : 0.12f;
        var sections = new List<Vector3[]>(rings);
        var centres = new List<Vector3>(rings);
        for (int i = 0; i < rings; i++)
        {
            float t = i / (float)rings;
            Vector3 centre = TreeShapes.PointAtHeight(trunk, Mathf.Lerp(bottom, height, t));
            float r = CypressRadius(width, t);
            var ring = new Vector3[sides];
            for (int k = 0; k < sides; k++)
            {
                // Every other ring turned half a step: the faces become long diamonds instead of a grid.
                Vector3 dir = Horizontal(twist + (k + (i % 2) * 0.5f) * Mathf.PI * 2f / sides);
                ring[k] = centre + dir * (r * fine.Range(0.86f, 1.12f)) + Vector3.up * fine.Range(-bump, bump);
            }
            sections.Add(ring);
            centres.Add(centre);
        }
        Vector3 spire = TreeShapes.PointAtHeight(trunk, height) + fine.OnCircle() * 0.05f;
        tree.AddLeaves(TreeShapes.Loft(sections, centres, true, false, spire), TreeSwatch.CypressLeaf);

        // ...with lumps of foliage bulging out of it all the way up.
        int lumps = rng.Range(8, 12);
        float yaw = rng.Range(0f, Mathf.PI * 2f);
        for (int j = 0; j < lumps; j++)
        {
            float t = Mathf.Lerp(0.06f, 0.78f, (j + rng.Range(0.2f, 0.8f)) / lumps);
            yaw += GoldenAngle + rng.Range(-0.4f, 0.4f);
            float r = CypressRadius(width, t);
            Vector3 centre = TreeShapes.PointAtHeight(trunk, Mathf.Lerp(bottom, height, t)) + Horizontal(yaw) * (r * rng.Range(0.5f, 0.62f));
            float size = r * rng.Range(0.42f, 0.55f);
            AddClump(tree, centre, new Vector3(size, size * 1.7f, size), TreeSwatch.CypressLeaf, 2, 0.15f, 0.1f);
        }
        if (!tree.High)
            return;

        // High detail: small tufts all over the flame (more at Ultra).
        int tufts = tree.Ultra ? fine.Range(28, 38) : fine.Range(16, 23);
        for (int j = 0; j < tufts; j++)
        {
            float t = fine.Range(0.04f, 0.86f);
            float r = CypressRadius(width, t);
            Vector3 centre = TreeShapes.PointAtHeight(trunk, Mathf.Lerp(bottom, height, t)) + fine.OnCircle() * (r * fine.Range(0.78f, 0.92f));
            float size = Mathf.Max(0.12f, r * fine.Range(0.2f, 0.28f));
            tree.AddLeaves(TreeShapes.Blob(centre, new Vector3(size, size * 1.6f, size), 1, 0.1f, fine.Range(0f, Mathf.PI * 2f), fine, 1, 0.15f), TreeSwatch.CypressLeaf);
        }
    }

    /// <summary>The radius of a cypress's flame at <paramref name="t"/> (0 its foot, 1 its point).</summary>
    private static float CypressRadius(float width, float t) =>
        width * (0.42f + 0.58f * Mathf.Sin(Mathf.PI * Mathf.Min(1.5f * t + 0.1f, 1f))) * (1f - Mathf.Pow(t, 2.2f)) + 0.06f;

    /// <summary>
    /// One tier of a conifer: a jagged rim of <paramref name="points"/> drooping tips (drooping by
    /// <paramref name="droopShare"/> of the radius), a shoulder and rings above it running up in ridges from the tips, a
    /// point on top and a hollow underside. At High detail a shorter tip stands between every two, each tip has a lip
    /// above it (so the tips are thick, drooping wedges) and the ridges run up through two more rings (four more at Ultra
    /// detail, whose tiers also have half as many tips again: see the callers).
    /// </summary>
    private static TreeShell PineTier(Assembly tree, Vector3 axis, float rimY, float apexY, float radius, int points, float droopShare)
    {
        TreeRandom rng = tree.Fine;
        bool high = tree.High;
        int step = high ? 4 : 2;
        int count = points * step;
        float twist = rng.Range(0f, Mathf.PI * 2f);
        float height = apexY - rimY;
        float droop = Mathf.Min(0.5f, radius * droopShare);
        // Each ring: radius (a share of the tier's) at a tip / a notch, and height (a share of the tier's) above the rim.
        float[] tipRadius, notchRadius, tipHeight, notchHeight;
        if (tree.Ultra)
        {
            tipRadius = new[] { 1f, 0.9f, 0.81f, 0.7f, 0.6f, 0.49f, 0.38f };
            notchRadius = new[] { 0.64f, 0.62f, 0.57f, 0.5f, 0.45f, 0.38f, 0.3f };
            tipHeight = new[] { 0f, 0.06f, 0.14f, 0.24f, 0.34f, 0.46f, 0.59f };
            notchHeight = new[] { 0f, 0.08f, 0.19f, 0.3f, 0.38f, 0.49f, 0.6f };
        }
        else if (high)
        {
            tipRadius = new[] { 1f, 0.84f, 0.7f, 0.53f, 0.38f };
            notchRadius = new[] { 0.64f, 0.6f, 0.5f, 0.4f, 0.3f };
            tipHeight = new[] { 0f, 0.1f, 0.24f, 0.41f, 0.59f };
            notchHeight = new[] { 0f, 0.14f, 0.3f, 0.45f, 0.6f };
        }
        else
        {
            tipRadius = new[] { 1f, 0.7f, 0.38f };
            notchRadius = new[] { 0.65f, 0.5f, 0.3f };
            tipHeight = new[] { 0f, 0.24f, 0.59f };
            notchHeight = new[] { 0f, 0.3f, 0.59f };
        }
        int ringCount = tipRadius.Length;
        var rings = new Vector3[ringCount][];
        for (int i = 0; i < ringCount; i++)
            rings[i] = new Vector3[count];
        for (int k = 0; k < count; k++)
        {
            float angle = twist + (k + rng.Range(-0.15f, 0.15f)) * Mathf.PI * 2f / count;
            var dir = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
            int phase = k % step;
            bool tip = phase == 0;
            // At High detail the tips between the long ones (phase 2) are shorter and droop less.
            bool shortTip = high && phase == 2;
            float length = tip ? rng.Range(0.92f, 1.08f) : shortTip ? rng.Range(0.78f, 0.88f) : rng.Range(0.92f, 1.08f);
            for (int i = 0; i < ringCount; i++)
            {
                float r, y;
                if (tip || shortTip)
                {
                    r = radius * (i == 0 ? length : tipRadius[i] * (shortTip ? 0.93f : 1f) * rng.Range(0.95f, 1.05f));
                    y = i == 0 ? rimY - droop * (shortTip ? rng.Range(0.4f, 0.75f) : rng.Range(0.7f, 1.2f)) : rimY + height * tipHeight[i];
                }
                else
                {
                    r = radius * notchRadius[i] * (i == 0 ? rng.Range(0.94f, 1.06f) : rng.Range(0.95f, 1.05f));
                    y = i == 0 ? rimY + droop * 0.3f : rimY + height * notchHeight[i];
                }
                if (i == ringCount - 1)
                    y = rimY + height * rng.Range(0.56f, 0.62f);
                rings[i][k] = axis + dir * r + Vector3.up * y;
            }
        }
        // The underside closes on a point above the rim (the tier is hollow underneath). Loft takes the tier's way up
        // from its centres, so the ones above the first only need to climb.
        var centres = new Vector3[ringCount];
        for (int i = 0; i < ringCount; i++)
            centres[i] = axis + Vector3.up * (rimY + height * (0.22f + 0.1f * i));
        Vector3 apex = axis + rng.OnCircle() * 0.06f + Vector3.up * apexY;
        return TreeShapes.Loft(rings, centres, true, false, apex);
    }
}
