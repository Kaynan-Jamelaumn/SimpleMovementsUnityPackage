using System.Collections.Generic;
using UnityEngine;

// The palm, the cactus and the dead wood: dead tree, stump and fallen log.
public static partial class LowPolyTreeBuilder
{
    /// <summary>
    /// A palm; a <paramref name="coconut"/> palm is a little taller and carries its coconuts in bunches under the crown as
    /// fruit points (drawn on their own, to grow and fall), not as part of its mesh.
    /// </summary>
    private static void BuildPalm(Assembly tree, bool coconut)
    {
        TreeRandom rng = tree.Shape;
        float height = rng.Range(6.2f, 8.2f) * (coconut ? 1.08f : 1f);
        Vector3 bendDir = rng.OnCircle();
        float bend = rng.Range(0.8f, 1.8f);
        int segments = rng.Range(8, 11);
        const float foot = 0.03f;

        // A curved trunk of stacked segments, each swelling towards its top and stepping in to the next.
        var path = new List<Vector3> { Vector3.zero, new Vector3(0f, height * foot, 0f) };
        var radii = new List<float> { 0.4f, 0.27f };
        for (int j = 0; j < segments; j++)
        {
            float t0 = Mathf.Lerp(foot, 1f, j / (float)segments);
            float t1 = Mathf.Lerp(foot, 1f, (j + 1) / (float)segments);
            float r = Mathf.Lerp(0.26f, 0.16f, t0);
            if (j > 0)
            {
                path.Add(PalmAxis(bendDir, bend, height, t0));
                radii.Add(r);
            }
            if (tree.High)
            {
                // A rounder swelling.
                path.Add(PalmAxis(bendDir, bend, height, Mathf.Lerp(t0, t1, 0.45f)));
                radii.Add(r * 1.08f);
            }
            path.Add(PalmAxis(bendDir, bend, height, Mathf.Lerp(t0, t1, 0.85f)));
            radii.Add(r * 1.16f);
        }
        path.Add(PalmAxis(bendDir, bend, height, 1f));
        radii.Add(0.15f);
        tree.AddWood(Tube(tree, path, radii, 8, 0.05f, smooth: false), TreeSwatch.PalmBark, Assembly.Paint.PalmBark);
        RootFlares(tree, Vector3.zero, 0.3f, rng.Range(5, 8), 0.3f, TreeSwatch.PalmBark);

        // The crown: a knot of leaf bases, arching fronds all round, a few young ones standing up, coconuts underneath.
        Vector3 crown = path[path.Count - 1];
        Vector3 crownUp = (bendDir * (2f * bend) + Vector3.up * height).normalized;
        AddClump(tree, crown, new Vector3(0.42f, 0.34f, 0.42f), TreeSwatch.PalmLeaf, 0, 0.25f, 0.1f, -0.15f);
        int fronds = rng.Range(9, 13);
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);
        for (int f = 0; f < fronds; f++)
        {
            Vector3 outward = Horizontal(yaw0 + f * Mathf.PI * 2f / fronds + rng.Range(-0.2f, 0.2f));
            float length = rng.Range(3.7f, 4.7f);
            float lift = rng.Range(12f, 40f) * Mathf.Deg2Rad;
            float droop = rng.Range(50f, 78f) * Mathf.Deg2Rad;
            tree.AddLeaves(Frond(crown + outward * 0.12f + crownUp * 0.05f, outward, length, lift, droop, rng.Range(0.6f, 0.78f), rng.Range(0.25f, 0.4f), rng.Range(11, 14), tree.Detail), TreeSwatch.PalmLeaf);
        }
        int young = rng.Range(3, 5);
        float youngYaw = rng.Range(0f, Mathf.PI * 2f);
        for (int f = 0; f < young; f++)
        {
            Vector3 outward = Horizontal(youngYaw + f * Mathf.PI * 2f / young + rng.Range(-0.3f, 0.3f));
            float lift = rng.Range(55f, 72f) * Mathf.Deg2Rad;
            float droop = rng.Range(-5f, 20f) * Mathf.Deg2Rad;
            tree.AddLeaves(Frond(crown + crownUp * 0.2f, outward, rng.Range(1.5f, 2.1f), lift, droop, rng.Range(0.3f, 0.4f), 0.45f, 8, tree.Detail), TreeSwatch.PalmLeaf, 0.05f);
        }
        if (coconut)
        {
            CoconutBunches(tree, crown, crownUp);
            return;
        }
        int nuts = rng.Range(3, 7);
        float nutYaw = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < nuts; i++)
        {
            Vector3 around = Horizontal(nutYaw + i * Mathf.PI * 2f / nuts + rng.Range(-0.3f, 0.3f));
            Vector3 centre = crown - crownUp * rng.Range(0.25f, 0.42f) + around * rng.Range(0.2f, 0.28f);
            float size = rng.Range(0.12f, 0.15f);
            tree.AddFruit(TreeShapes.Blob(centre, Vector3.one * size, tree.Ultra ? 2 : tree.High ? 1 : 0, 0.08f, tree.Fine.Range(0f, Mathf.PI * 2f), tree.Fine));
        }
    }

    /// <summary>
    /// A coconut palm's bunches: two to four short, stout stalks arching out and down from under the crown, each holding
    /// three to five coconuts round its end (fruit points), and leaf bases closing the crown above them.
    /// </summary>
    private static void CoconutBunches(Assembly tree, Vector3 crown, Vector3 crownUp)
    {
        TreeRandom rng = tree.Shape;
        int bunches = rng.Range(2, 5);
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);
        for (int b = 0; b < bunches; b++)
        {
            Vector3 outward = Horizontal(yaw0 + b * Mathf.PI * 2f / bunches + rng.Range(-0.35f, 0.35f));
            Vector3 start = crown - crownUp * 0.2f + outward * 0.12f;
            Vector3 end = start + outward * rng.Range(0.42f, 0.55f) - crownUp * rng.Range(0.3f, 0.42f);
            Vector3 mid = Vector3.Lerp(start, end, 0.5f) + outward * 0.08f + crownUp * 0.06f;
            tree.AddWood(Tube(tree, new[] { start, mid, end }, new[] { 0.05f, 0.035f, 0.025f }, 5, 0.05f), TreeSwatch.PalmBark, Assembly.Paint.PalmBark);
            int nuts = rng.Range(3, 6);
            float nutYaw = rng.Range(0f, Mathf.PI * 2f);
            for (int n = 0; n < nuts; n++)
            {
                Vector3 around = TreeShapes.Rotate(outward, crownUp, nutYaw + n * Mathf.PI * 2f / nuts);
                Vector3 at = end + around * 0.1f + crownUp * rng.Range(-0.05f, 0.08f);
                tree.FruitAt(at, -crownUp + around * 0.4f, rng.Range(0.9f, 1.1f));
            }
        }
    }

    /// <summary>
    /// A palm frond: a blade folded into a shallow V along its rib (with a little thickness underneath, so it is closed),
    /// rising from the crown and drooping to its tip, its edges serrated into leaflets (twice as many, finer ones at High
    /// detail, three times as many at Ultra).
    /// </summary>
    private static TreeShell Frond(Vector3 start, Vector3 outward, float length, float lift, float droop, float maxWidth, float fold, int rings, TreeDetail detail)
    {
        rings *= detail == TreeDetail.Ultra ? 3 : detail == TreeDetail.High ? 2 : 1;
        float step = length / rings;
        Vector3 side = Vector3.Cross(Vector3.up, outward).normalized;
        var sections = new List<Vector3[]>(rings);
        var centres = new List<Vector3>(rings);
        Vector3 p = start;
        for (int i = 0; i < rings; i++)
        {
            float s = i / (float)rings;
            float elevation = Mathf.Lerp(lift, -droop, Mathf.Pow(s, 1.3f));
            Vector3 dir = outward * Mathf.Cos(elevation) + Vector3.up * Mathf.Sin(elevation);
            Vector3 normal = Vector3.Cross(dir, side).normalized;
            if (normal.y < 0f)
                normal = -normal;
            float width = maxWidth * Mathf.Pow(Mathf.Sin(Mathf.PI * Mathf.Lerp(0.06f, 1f, s)), 0.75f);
            if (i % 2 == 1)
                width *= 0.62f;
            float thickness = Mathf.Lerp(0.06f, 0.02f, s);
            sections.Add(new[]
            {
                p - side * width + normal * (width * fold),
                p,
                p + side * width + normal * (width * fold),
                p - normal * thickness,
            });
            centres.Add(p - normal * (thickness * 0.5f));
            p += dir * step;
        }
        return TreeShapes.Loft(sections, centres, true, false, p);
    }

    private static Vector3 PalmAxis(Vector3 bendDir, float bend, float height, float t) =>
        bendDir * (bend * t * t) + Vector3.up * (height * t);

    private static void BuildCactus(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        float height = rng.Range(3.6f, 5.6f);
        float r = rng.Range(0.28f, 0.36f);
        Vector3 lean = rng.OnCircle() * rng.Range(0f, 0.15f);

        // A ribbed column with a rounded top.
        var column = new List<Vector3> { Vector3.zero };
        var radii = new List<float> { r * 1.06f };
        float shaft = height - r;
        int rings = tree.Ultra ? 15 : tree.High ? 10 : 5;
        for (int j = 1; j <= rings; j++)
        {
            float t = j / (float)rings;
            column.Add(lean * t + Vector3.up * (shaft * t));
            radii.Add(r * (1f - 0.04f * t));
        }
        AddDome(column, radii, lean + Vector3.up * shaft, Vector3.up, r * 0.96f, tree.Detail);
        float[] ribs = Ribs(10, tree.Detail);
        tree.AddWood(Tube(tree, column, radii, ribs.Length, 0.02f, true, ribs, false), TreeSwatch.CactusSkin, Assembly.Paint.Cactus);
        Buds(tree, column[column.Count - 1], Vector3.up, r, rng.Range(3, 6));

        // Arms: out from the column, round an elbow, then up, each with its own buds.
        int arms = rng.Range(1, 4);
        float yaw = rng.Range(0f, Mathf.PI * 2f);
        float[] armRibs = Ribs(7, tree.Detail);
        for (int a = 0; a < arms; a++)
        {
            yaw += Mathf.PI * 2f / arms + rng.Range(-0.5f, 0.5f);
            Vector3 outward = Horizontal(yaw);
            float y = rng.Range(1.3f, Mathf.Max(1.4f, shaft * 0.6f));
            float ra = r * rng.Range(0.6f, 0.72f);
            float bendRadius = ra + rng.Range(0.18f, 0.3f);
            // (Arms stay below the top of the column.)
            float rise = rng.Range(0.7f, Mathf.Max(0.75f, Mathf.Min(1.8f, shaft - y - bendRadius - 0.2f)));
            Vector3 axis = TreeShapes.PointAtHeight(column, y);
            Vector3 elbowStart = axis + outward * (r + 0.08f);
            Vector3 centre = elbowStart + Vector3.up * bendRadius;
            var path = new List<Vector3> { axis + outward * (r * 0.2f), elbowStart };
            var armRadii = new List<float> { ra * 0.95f, ra };
            int elbow = tree.Ultra ? 9 : tree.High ? 6 : 3;
            for (int k = 1; k <= elbow; k++)
            {
                float phi = k * Mathf.PI * 0.5f / elbow;
                path.Add(centre + outward * (bendRadius * Mathf.Sin(phi)) - Vector3.up * (bendRadius * Mathf.Cos(phi)));
                armRadii.Add(ra);
            }
            Vector3 riseStart = centre + outward * bendRadius;
            int steps = tree.Ultra ? 6 : tree.High ? 4 : 2;
            for (int k = 1; k <= steps; k++)
            {
                float t = k / (float)steps;
                path.Add(riseStart + Vector3.up * (rise * t));
                armRadii.Add(ra * (1f - 0.04f * t));
            }
            AddDome(path, armRadii, riseStart + Vector3.up * rise, Vector3.up, ra * 0.96f, tree.Detail);
            tree.AddWood(Tube(tree, path, armRadii, armRibs.Length, 0.02f, true, armRibs, false), TreeSwatch.CactusSkin, Assembly.Paint.Cactus);
            Buds(tree, path[path.Count - 1], Vector3.up, ra, rng.Range(1, 4));
        }
    }

    /// <summary>
    /// The cross-section of a cactus stem with <paramref name="ribs"/> ribs: alternating full and sunken sides, at High
    /// detail rounded ribs (a crest, two flanks and a groove each), at Ultra rounder still.
    /// </summary>
    private static float[] Ribs(int ribs, TreeDetail detail)
    {
        float[] rib = detail == TreeDetail.Ultra ? new[] { 1f, 0.97f, 0.9f, 0.81f, 0.9f, 0.97f }
            : detail == TreeDetail.High ? new[] { 1f, 0.94f, 0.81f, 0.94f } : new[] { 1f, 0.82f };
        var profile = new float[ribs * rib.Length];
        for (int k = 0; k < profile.Length; k++)
            profile[k] = rib[k % rib.Length];
        return profile;
    }

    /// <summary>
    /// Rounds off a tube path: shrinking rings above <paramref name="top"/> (two, four at High detail, six at Ultra) and
    /// the tip.
    /// </summary>
    private static void AddDome(List<Vector3> path, List<float> radii, Vector3 top, Vector3 up, float r, TreeDetail detail)
    {
        int rings = detail == TreeDetail.Ultra ? 6 : detail == TreeDetail.High ? 4 : 2;
        for (int i = 1; i <= rings; i++)
        {
            float angle = i * Mathf.PI * 0.5f / (rings + 1);
            path.Add(top + up * (r * Mathf.Sin(angle)));
            radii.Add(r * Mathf.Cos(angle));
        }
        path.Add(top + up * r);
    }

    /// <summary>Buds round the top of a cactus stem: green, flowers in blossom (the same shape either way).</summary>
    private static void Buds(Assembly tree, Vector3 tip, Vector3 up, float r, int count)
    {
        TreeRandom rng = tree.Shape;
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < count; i++)
        {
            Vector3 around = Horizontal(yaw0 + i * Mathf.PI * 2f / count + rng.Range(-0.3f, 0.3f));
            float ring = rng.Range(0.25f, 0.55f);
            Vector3 centre = tip - up * (r * (1f - Mathf.Sqrt(1f - ring * ring)) + 0.01f) + around * (r * ring);
            float size = rng.Range(0.09f, 0.13f);
            tree.AddBud(TreeShapes.Blob(centre, new Vector3(size, size * 0.75f, size), tree.Ultra ? 2 : tree.High ? 1 : 0, 0.12f, tree.Fine.Range(0f, Mathf.PI * 2f), tree.Fine));
        }
    }

    private static void BuildDeadTree(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        float height = rng.Range(5.4f, 7.6f);
        float r0 = rng.Range(0.2f, 0.27f);
        Vector3 lean = rng.OnCircle() * rng.Range(0.2f, 0.6f);

        // A wobbly trunk tapering to a broken point.
        var trunk = new List<Vector3> { Vector3.zero, new Vector3(0f, 0.4f, 0f) };
        var radii = new List<float> { r0 * 1.5f, r0 * 1.05f };
        Vector3 drift = Vector3.zero;
        const int segments = 6;
        for (int j = 1; j <= segments; j++)
        {
            float t = j / (float)segments;
            drift += rng.OnCircle() * 0.12f;
            trunk.Add(lean * (t * t) + drift + Vector3.up * Mathf.Lerp(0.4f, height, t));
            if (j < segments)
                radii.Add(Mathf.Lerp(r0, 0.05f, Mathf.Pow(t, 0.9f)));
        }
        tree.AddWood(Tube(tree, trunk, radii, 7, 0.1f, true), TreeSwatch.DeadWood);
        RootFlares(tree, Vector3.zero, r0 * 1.25f, rng.Range(4, 6), 0.8f, TreeSwatch.DeadWood);

        // Crooked bare branches, forking into twigs.
        int branches = rng.Range(4, 8);
        float yaw = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < branches; i++)
        {
            float t = i / (float)(branches - 1);
            yaw += GoldenAngle + rng.Range(-0.4f, 0.4f);
            float y = height * Mathf.Lerp(0.35f, 0.8f, t) * rng.Range(0.95f, 1.05f);
            Vector3 start = TreeShapes.PointAtHeight(trunk, y);
            float trunkRadius = Mathf.Lerp(r0, 0.05f, Mathf.Clamp01((y - 0.4f) / (height - 0.4f)));
            Vector3 direction = (Horizontal(yaw) + Vector3.up * rng.Range(0.3f, 0.9f)).normalized;
            DeadBranch(tree, start, direction, Mathf.Lerp(2.2f, 1.1f, t) * rng.Range(0.85f, 1.15f), Mathf.Min(trunkRadius * 0.8f, r0 * 0.55f), 1);
        }
    }

    /// <summary>A crooked, pointed bare branch in three kinked segments; level 1 and 2 branches fork again.</summary>
    private static void DeadBranch(Assembly tree, Vector3 start, Vector3 direction, float length, float radius, int level)
    {
        TreeRandom rng = tree.Shape;
        var path = new Vector3[4];
        path[0] = start - direction * Mathf.Min(radius, 0.1f);
        Vector3 p = start;
        Vector3 d = direction;
        for (int s = 1; s <= 3; s++)
        {
            d = (d + TreeShapes.RandomDirection(rng) * 0.35f + Vector3.up * 0.06f).normalized;
            p += d * (length / 3f);
            path[s] = p;
        }
        tree.AddWood(Tube(tree, path, new[] { radius, radius * 0.68f, radius * 0.42f }, level == 1 ? 5 : 4, 0.08f, true), TreeSwatch.DeadWood);
        Vector3[] line = { start, path[1], path[2], path[3] };
        float[] thickness = { radius, radius * 0.68f, radius * 0.42f, 0f };
        if (tree.High && level >= 2)
        {
            // High detail: a few short spurs on the smaller branches.
            TreeRandom fine = tree.Fine;
            int spurs = fine.Range(1, 3);
            for (int k = 0; k < spurs; k++)
            {
                float t = fine.Range(0.3f, 0.8f) * 3f;
                int segment = Mathf.Min(2, (int)t);
                float f = t - segment;
                Vector3 at = Vector3.Lerp(line[segment], line[segment + 1], f);
                Vector3 along = (line[segment + 1] - line[segment]).normalized;
                float local = Mathf.Lerp(thickness[segment], thickness[segment + 1], f);
                Vector3 spurDirection = (along + TreeShapes.RandomDirection(fine) * 0.9f + Vector3.up * 0.2f).normalized;
                float spur = length * fine.Range(0.18f, 0.32f);
                float spurRadius = Mathf.Max(0.012f, local * 0.6f);
                tree.AddWood(Tube(tree, new[] { at - spurDirection * Mathf.Min(spurRadius, 0.05f), at + spurDirection * (spur * 0.5f), at + spurDirection * spur }, new[] { spurRadius, spurRadius * 0.6f }, 4, 0.08f, true), TreeSwatch.DeadWood);
            }
        }
        if (level >= 3)
            return;

        // Twigs fork off somewhere along the middle; each is thinner than the branch where it starts.
        int twigs = level == 1 ? rng.Range(1, 4) : rng.Chance(0.4f) ? 1 : 0;
        for (int k = 0; k < twigs; k++)
        {
            float t = rng.Range(0.3f, 0.75f) * 3f;
            int segment = Mathf.Min(2, (int)t);
            float f = t - segment;
            Vector3 at = Vector3.Lerp(line[segment], line[segment + 1], f);
            Vector3 along = (line[segment + 1] - line[segment]).normalized;
            float local = Mathf.Lerp(thickness[segment], thickness[segment + 1], f);
            Vector3 twigDirection = (along + TreeShapes.RandomDirection(rng) * 0.9f + Vector3.up * 0.3f).normalized;
            DeadBranch(tree, at, twigDirection, length * rng.Range(0.4f, 0.6f), Mathf.Max(0.018f, local * 0.75f), level + 1);
        }
    }

    private static void BuildStump(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        float r = rng.Range(0.3f, 0.42f);
        float height = r * rng.Range(1.35f, 1.9f);
        Vector3 tiltDir = rng.OnCircle();
        Vector3 normal = (Vector3.up + tiltDir * rng.Range(0.08f, 0.22f)).normalized;
        Vector3 top = new Vector3(0f, height, 0f);
        int sides = tree.Ultra ? 36 : tree.High ? 26 : 13;
        float twist = rng.Range(0f, Mathf.PI * 2f);
        TreeRandom fine = tree.Fine;

        // The bark sides, from a flared foot up to the cut, which is a little slanted.
        var rings = new List<Vector3[]>();
        var centres = new List<Vector3>();
        float[] heights = tree.High ? new[] { 0f, 0.05f, 0.1f, 0.2f, 0.32f, 0.45f, 0.62f, 0.8f, 0.9f } : new[] { 0f, 0.1f, 0.45f, 0.8f };
        float[] spread = tree.High ? new[] { 1.32f, 1.19f, 1.1f, 1.06f, 1.035f, 1.02f, 1.01f, 1f, 1f } : new[] { 1.32f, 1.1f, 1.02f, 1f };
        var bark = new float[sides];
        for (int k = 0; k < sides; k++)
            bark[k] = fine.Range(0.94f, 1.06f);
        for (int i = 0; i < heights.Length; i++)
        {
            var ring = new Vector3[sides];
            for (int k = 0; k < sides; k++)
            {
                Vector3 dir = Horizontal(twist + k * Mathf.PI * 2f / sides);
                float y = OnPlane(dir * r, top, normal) * heights[i];
                ring[k] = dir * (r * spread[i] * bark[k] * fine.Range(0.97f, 1.03f)) + Vector3.up * y;
            }
            rings.Add(ring);
            centres.Add(new Vector3(0f, height * heights[i], 0f));
        }

        // The cut: the rim, then rings of wood closing on the heart.
        float[] annuli = tree.High ? new[] { 1f, 0.93f, 0.8f, 0.66f, 0.53f, 0.4f, 0.28f, 0.16f } : new[] { 1f, 0.9f, 0.66f, 0.4f, 0.16f };
        foreach (float a in annuli)
        {
            var ring = new Vector3[sides];
            for (int k = 0; k < sides; k++)
            {
                Vector3 dir = Horizontal(twist + k * Mathf.PI * 2f / sides);
                Vector3 flat = dir * (r * a * (a >= 1f ? bark[k] : 1f));
                ring[k] = flat + Vector3.up * OnPlane(flat, top, normal);
            }
            rings.Add(ring);
            centres.Add(top);
        }
        tree.AddCutWood(TreeShapes.Loft(rings, centres, true, false, top), TreeSwatch.Bark, 0.04f, new Cut(top, normal, r));
        // (Smaller than the trunk, so the roots stay under the cut even on its low side.)
        RootFlares(tree, Vector3.zero, r * 0.8f, rng.Range(4, 6), 0.45f, TreeSwatch.Bark);

        // Splinters left standing on the cut where the trunk tore off.
        int splinters = rng.Range(0, 3);
        for (int i = 0; i < splinters; i++)
        {
            Vector3 dir = Horizontal(twist + rng.Range(0f, Mathf.PI * 2f));
            Vector3 foot = dir * (r * 0.78f);
            foot.y = OnPlane(foot, top, normal) - 0.03f;
            Vector3 tip = foot - dir * 0.05f + Vector3.up * rng.Range(0.14f, 0.3f);
            tree.AddWood(Tube(tree, new[] { foot, tip }, new[] { 0.06f }, 3, 0.1f, true), TreeSwatch.CutWood);
        }

        // Moss growing up one side.
        int moss = rng.Range(2, 4);
        Vector3 mossSide = rng.OnCircle();
        for (int i = 0; i < moss; i++)
        {
            Vector3 dir = TreeShapes.RotateY(mossSide, rng.Range(-0.7f, 0.7f));
            float y = rng.Range(0.05f, height * 0.6f);
            Vector3 centre = dir * (r * 1.02f) + Vector3.up * y;
            float size = rng.Range(0.14f, 0.22f);
            tree.AddMoss(TreeShapes.Blob(centre, new Vector3(size, size * 0.8f, size), tree.High ? 2 : 1, 0.15f, fine.Range(0f, Mathf.PI * 2f), fine));
        }
    }

    /// <summary>The height of the plane through <paramref name="origin"/> with <paramref name="normal"/> above a point.</summary>
    private static float OnPlane(Vector3 point, Vector3 origin, Vector3 normal) =>
        origin.y - (normal.x * (point.x - origin.x) + normal.z * (point.z - origin.z)) / normal.y;

    private static void BuildFallenLog(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        float r = rng.Range(0.28f, 0.4f);
        float length = rng.Range(2.6f, 3.8f);
        float sag = rng.Range(0f, 0.05f);
        float bend = rng.Range(-0.25f, 0.25f);
        float taper = rng.Range(0.8f, 0.92f);
        // Built well above the ground, then lowered onto it: the log rests on its lowest corners. (Not pushed into the
        // ground and flattened: that would fold the rings of its cut ends onto one line.)
        float y = r * 1.1f;
        int sides = tree.Ultra ? 36 : tree.High ? 26 : 13;
        float twist = rng.Range(0f, Mathf.PI * 2f);
        TreeRandom fine = tree.Fine;
        var bark = new float[sides];
        for (int k = 0; k < sides; k++)
            bark[k] = fine.Range(0.94f, 1.06f);

        Vector3 startNormal = new Vector3(-1f, 0f, rng.Range(-0.2f, 0.2f)).normalized;
        Vector3 endNormal = new Vector3(1f, 0f, rng.Range(-0.2f, 0.2f)).normalized;
        // The axis drops with the taper, so the log lies along its whole length (an arch of `sag` in the middle).
        float farRadius = r * taper;
        Vector3 startCentre = new Vector3(-length * 0.5f, y, 0f);
        Vector3 endCentre = new Vector3(length * 0.5f, y - (r - farRadius), 0f);

        var rings = new List<Vector3[]>();
        var centres = new List<Vector3>();
        // The near cut: from the heart out to the rim.
        float[] annuli = tree.High ? new[] { 0.16f, 0.28f, 0.4f, 0.53f, 0.66f, 0.8f, 0.93f, 1f } : new[] { 0.16f, 0.4f, 0.66f, 0.9f, 1f };
        foreach (float a in annuli)
        {
            rings.Add(CutRing(startCentre, Vector3.right, startNormal, r * a, twist, sides, a >= 1f ? bark : null));
            centres.Add(startCentre);
        }
        // The body, sagging and bending a little along its length.
        int body = tree.High ? 11 : 5;
        for (int j = 1; j <= body; j++)
        {
            float s = j / (float)(body + 1);
            float x = Mathf.Lerp(-length * 0.5f, length * 0.5f, s);
            float wave = Mathf.Sin(Mathf.PI * s);
            float radius = r * Mathf.Lerp(1f, taper, s) * fine.Range(0.97f, 1.03f);
            Vector3 centre = new Vector3(x, y - (r - radius) + sag * wave, bend * wave);
            rings.Add(CutRing(centre, Vector3.right, Vector3.right, radius, twist, sides, bark));
            centres.Add(centre);
        }
        // The far cut: from the rim in to the heart, closed by a point.
        for (int i = annuli.Length - 1; i >= 0; i--)
        {
            float a = annuli[i];
            rings.Add(CutRing(endCentre, Vector3.right, endNormal, farRadius * a, twist, sides, a >= 1f ? bark : null));
            centres.Add(endCentre);
        }
        float lowest = float.MaxValue;
        foreach (Vector3[] ring in rings)
            foreach (Vector3 p in ring)
                lowest = Mathf.Min(lowest, p.y);
        Vector3 drop = Vector3.down * lowest;
        foreach (Vector3[] ring in rings)
            for (int k = 0; k < ring.Length; k++)
                ring[k] += drop;
        for (int i = 0; i < centres.Count; i++)
            centres[i] += drop;
        startCentre += drop;
        endCentre += drop;
        y -= lowest;
        tree.AddCutWood(TreeShapes.Loft(rings, centres, true, false, endCentre), TreeSwatch.Bark, 0.08f,
            new Cut(startCentre, startNormal, r), new Cut(endCentre, endNormal, farRadius));

        // Sawn-off branch stubs.
        int stubs = rng.Range(1, 4);
        for (int i = 0; i < stubs; i++)
        {
            float s = rng.Range(0.2f, 0.8f);
            float wave = Mathf.Sin(Mathf.PI * s);
            Vector3 axis = new Vector3(Mathf.Lerp(-length * 0.5f, length * 0.5f, s), y - r * (1f - taper) * s + sag * wave, bend * wave);
            float angle = rng.Range(-1.3f, 1.3f);
            var outward = new Vector3(rng.Range(-0.35f, 0.35f), Mathf.Cos(angle), Mathf.Sin(angle)).normalized;
            float stub = rng.Range(0.12f, 0.32f);
            float thick = rng.Range(0.08f, 0.12f);
            Vector3 foot = axis + outward * (r * 0.5f);
            tree.AddWood(Tube(tree, new[] { foot, foot + outward * (r * 0.5f + stub * 0.5f), foot + outward * (r * 0.5f + stub) }, new[] { thick, thick * 0.9f, thick * 0.82f }, 6, 0.08f), TreeSwatch.Bark, Assembly.Paint.Bark, 0.08f);
        }

        // Moss on the top of the log.
        int moss = rng.Range(2, 5);
        for (int i = 0; i < moss; i++)
        {
            float s = rng.Range(0.15f, 0.85f);
            float wave = Mathf.Sin(Mathf.PI * s);
            float radius = r * Mathf.Lerp(1f, taper, s);
            float angle = rng.Range(-0.6f, 0.6f);
            Vector3 centre = new Vector3(Mathf.Lerp(-length * 0.5f, length * 0.5f, s), y - (r - radius) + sag * wave + Mathf.Cos(angle) * radius, bend * wave + Mathf.Sin(angle) * radius);
            float size = rng.Range(0.25f, 0.45f);
            tree.AddMoss(TreeShapes.Blob(centre, new Vector3(size, 0.1f, size * 0.55f), tree.High ? 2 : 1, 0.15f, fine.Range(-0.3f, 0.3f), fine));
        }
    }

    /// <summary>
    /// A ring of <paramref name="sides"/> points round a log's <paramref name="axis"/> at <paramref name="centre"/>, in
    /// the plane facing <paramref name="normal"/> (a slanted cut). Every ring of a log goes round the same way, whichever
    /// way its plane faces, so the faces between them are not twisted.
    /// </summary>
    private static Vector3[] CutRing(Vector3 centre, Vector3 axis, Vector3 normal, float radius, float twist, int sides, float[] bark)
    {
        Vector3 u = Vector3.up;
        Vector3 w = Vector3.Cross(axis, u).normalized;
        float along = Vector3.Dot(axis, normal);
        var ring = new Vector3[sides];
        for (int k = 0; k < sides; k++)
        {
            float angle = twist + k * Mathf.PI * 2f / sides;
            Vector3 offset = (u * Mathf.Cos(angle) + w * Mathf.Sin(angle)) * (radius * (bark != null ? bark[k] : 1f));
            // Slide along the axis onto the plane.
            ring[k] = centre + offset - axis * (Vector3.Dot(offset, normal) / along);
        }
        return ring;
    }
}
