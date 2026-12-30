using System.Collections.Generic;
using UnityEngine;

// The fantasy fungi: a cluster of small mushrooms, a giant mushroom and a mushroom tree (each stands on its own, with no
// moss or small mushrooms round its feet). Stems are wood, caps leaves.
public static partial class LowPolyTreeBuilder
{
    /// <summary>The shapes of mushroom cap.</summary>
    private enum CapKind
    {
        /// <summary>A round red dome with white spots, over a skirt on the stem.</summary>
        Toadstool,
        /// <summary>A thick brown bun on a fat, barrel-shaped stem.</summary>
        Bolete,
        /// <summary>A small, tall bell on a thin stem.</summary>
        Bell,
        /// <summary>A wide, flat cap with a bump in the middle and brown scales, on a tall thin stem with a skirt.</summary>
        Parasol,
    }

    /// <summary>One mushroom: where it stands, how it leans and how big it is.</summary>
    private struct Mushroom
    {
        public Vector3 Foot;
        /// <summary>How far (and which way) the cap stands off the foot, sideways.</summary>
        public Vector3 Lean;
        /// <summary>The stem's length up to the cap's underside.</summary>
        public float Height;
        public float StemRadius;
        public float CapRadius;
        public CapKind Kind;
        /// <summary>0: a young, round cap; 1: an open, flatter one.</summary>
        public float Open;
        /// <summary>A bell cap's other colour (brown instead of tan).</summary>
        public bool Dark;
    }

    // ------------------------------------------------------------------ species

    private static void BuildMushroomCluster(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        // A lead mushroom in the middle and smaller ones round it, of mixed kinds, leaning out.
        int count = rng.Range(5, 9);
        float lead = rng.Range(0.42f, 0.6f);
        float yaw = rng.Range(0f, Mathf.PI * 2f);
        var mushrooms = new List<Mushroom>(count);
        for (int i = 0; i < count; i++)
        {
            Vector3 foot;
            float height;
            CapKind kind;
            if (i == 0)
            {
                foot = rng.OnCircle() * rng.Range(0f, 0.08f);
                height = lead;
                float k = rng.Value;
                kind = k < 0.45f ? CapKind.Toadstool : k < 0.75f ? CapKind.Bolete : CapKind.Parasol;
            }
            else
            {
                yaw += GoldenAngle + rng.Range(-0.35f, 0.35f);
                foot = Horizontal(yaw) * (0.16f + 0.46f * Mathf.Sqrt(i / (float)count) + rng.Range(-0.04f, 0.06f));
                height = lead * rng.Range(0.36f, 0.74f);
                float k = rng.Value;
                kind = k < 0.3f ? CapKind.Toadstool : k < 0.52f ? CapKind.Bolete : k < 0.84f ? CapKind.Bell : CapKind.Parasol;
            }
            Vector3 outward = foot.sqrMagnitude > 1e-6f ? foot.normalized : rng.OnCircle();
            mushrooms.Add(MakeMushroom(rng, foot, outward * (height * rng.Range(0.08f, 0.3f)), height, kind, 1f));
        }
        Centre(mushrooms);
        foreach (Mushroom m in mushrooms)
            AddMushroom(tree, m, false);
        // Nothing round their feet: they stand on whatever ground they are put on.
    }

    private static void BuildGiantMushroom(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        CapKind kind = KindOf(tree, CapKind.Toadstool, CapKind.Parasol, CapKind.Bolete);
        float height, stem, cap;
        switch (kind)
        {
            case CapKind.Bolete:
                height = rng.Range(3.9f, 4.8f);
                stem = rng.Range(0.72f, 0.9f);
                cap = rng.Range(2.4f, 2.95f);
                break;
            case CapKind.Parasol:
                height = rng.Range(6.6f, 8f);
                stem = rng.Range(0.3f, 0.37f);
                cap = rng.Range(3f, 3.7f);
                break;
            default:
                height = rng.Range(5.6f, 7f);
                stem = rng.Range(0.42f, 0.54f);
                cap = rng.Range(2.6f, 3.2f);
                break;
        }
        var giant = new Mushroom
        {
            Foot = Vector3.zero,
            Lean = rng.OnCircle() * rng.Range(0.3f, 0.9f),
            Height = height,
            StemRadius = stem,
            CapRadius = cap,
            Kind = kind,
            Open = rng.Range(0.2f, 0.8f),
            Dark = rng.Chance(0.5f),
        };
        AddMushroom(tree, giant, true);
        RootFlares(tree, Vector3.zero, stem * (kind == CapKind.Bolete ? 1.25f : 1.45f), rng.Range(4, 7), stem * 1.6f + 0.4f, TreeSwatch.MushroomStem, Assembly.Paint.Stem);
    }

    private static void BuildMushroomTree(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        CapKind kind = KindOf(tree, CapKind.Toadstool, CapKind.Parasol, CapKind.Bolete);
        float open = rng.Range(0.6f, 1f);
        float fork = rng.Range(3.1f, 4f);
        float top = rng.Range(6.6f, 8.2f);
        float r0 = rng.Range(0.48f, 0.6f);
        Vector3 lean = rng.OnCircle() * rng.Range(0.2f, 0.5f);

        // A twisted trunk up to the fork, going on as the central stalk to the highest cap.
        var trunk = new List<Vector3> { Vector3.zero, new Vector3(0f, 0.35f, 0f) };
        var radii = new List<float> { r0 * 1.5f, r0 * 1.1f };
        Vector3 drift = Vector3.zero;
        const int segments = 5;
        for (int j = 1; j <= segments; j++)
        {
            float t = j / (float)segments;
            drift += rng.OnCircle() * 0.12f;
            trunk.Add(lean * (t * t) + drift * Mathf.Sin(Mathf.PI * t) + Vector3.up * Mathf.Lerp(0.35f, top, t));
            radii.Add(Mathf.Lerp(r0, r0 * 0.42f, t));
        }
        tree.AddStem(Tube(tree, trunk, radii, 9, 0.06f));
        RootFlares(tree, Vector3.zero, r0 * 1.3f, rng.Range(4, 7), 0.9f, TreeSwatch.MushroomStem, Assembly.Paint.Stem);
        Vector3 crown = trunk[trunk.Count - 1];
        Vector3 crownUp = (TreeShapes.Tangent(trunk, trunk.Count - 1) + Vector3.up * 2f).normalized;
        float crownCap = rng.Range(2f, 2.6f);
        AddMushroomCap(tree, crown, crownUp, crownCap, kind, open, rng.Chance(0.5f), true);

        // Stalks curving out of the trunk, each ending in a cap; lower ones reach further and hold bigger caps.
        int stalks = rng.Range(3, 6);
        float yaw = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < stalks; i++)
        {
            float t = stalks == 1 ? 0.5f : i / (float)(stalks - 1);
            yaw += GoldenAngle + rng.Range(-0.3f, 0.3f);
            Vector3 outward = Horizontal(yaw);
            float y = Mathf.Lerp(fork * 0.8f, Mathf.Min(top - 1.6f, fork + 1.6f), t);
            Vector3 start = TreeShapes.PointAtHeight(trunk, y);
            float reach = Mathf.Lerp(3f, 1.7f, t) * rng.Range(0.88f, 1.12f);
            float rise = Mathf.Lerp(1.6f, 1.2f, t) * rng.Range(0.85f, 1.2f);
            float radius = Mathf.Lerp(r0 * 0.55f, r0 * 0.42f, t);
            Vector3 end = start + outward * reach + Vector3.up * rise;
            var path = new[]
            {
                start - outward * (radius * 0.5f),
                start + outward * (reach * 0.4f) + Vector3.up * (rise * 0.1f),
                start + outward * (reach * 0.85f) + Vector3.up * (rise * 0.45f),
                end,
            };
            tree.AddStem(Tube(tree, path, new[] { radius, radius * 0.8f, radius * 0.68f, radius * 0.6f }, 7, 0.06f));
            Vector3 up = ((end - path[2]).normalized + Vector3.up * 2.5f).normalized;
            AddMushroomCap(tree, end, up, Mathf.Lerp(1.8f, 1.25f, t) * rng.Range(0.88f, 1.1f), kind, open, rng.Chance(0.5f), true);
        }

        // Shelf fungi on the trunk.
        int shelves = rng.Range(3, 7);
        float shelfYaw = rng.Range(0f, Mathf.PI * 2f);
        TreeSwatch shelfColour = kind == CapKind.Bolete ? TreeSwatch.ParasolCap : TreeSwatch.BoleteCap;
        for (int i = 0; i < shelves; i++)
        {
            shelfYaw += GoldenAngle + rng.Range(-0.4f, 0.4f);
            float y = rng.Range(0.7f, fork * 0.85f);
            Vector3 axis = TreeShapes.PointAtHeight(trunk, y);
            float trunkRadius = Mathf.Lerp(r0, r0 * 0.42f, Mathf.Clamp01((y - 0.35f) / (top - 0.35f)));
            float width = rng.Range(0.38f, 0.66f), depth = width * rng.Range(0.6f, 0.8f);
            Vector3 centre = axis + Horizontal(shelfYaw) * (trunkRadius + depth * 0.3f);
            tree.AddCap(TreeShapes.Blob(centre, new Vector3(depth, width * 0.2f, width), tree.Ultra ? 2 : 1, 0.06f, shelfYaw, tree.Fine), shelfColour, tree.GlowHue());
        }
    }

    // ------------------------------------------------------------------ parts

    /// <summary>
    /// Fewer sides for a ring smaller than <paramref name="full"/> (in proportion to the square root of its radius, at
    /// least 7), so the faces of small mushrooms are not slivers.
    /// </summary>
    private static int Smaller(int sides, float radius, float full) =>
        radius >= full ? sides : Mathf.Min(sides, Mathf.Max(7, Mathf.RoundToInt(sides * Mathf.Sqrt(radius / full))));

    /// <summary>
    /// One of three kinds of cap, from the seed alone (one in three each), spread so that the first variants of the
    /// default set (base seed 1) are one of each.
    /// </summary>
    private static CapKind KindOf(Assembly tree, CapKind first, CapKind second, CapKind third)
    {
        uint pick = (uint)TreeRandom.Hash(tree.Seed, 397, 3) % 3u;
        return pick == 0 ? first : pick == 1 ? second : third;
    }

    /// <summary>A small mushroom of a kind, its stem and cap sized for the kind.</summary>
    private static Mushroom MakeMushroom(TreeRandom rng, Vector3 foot, Vector3 lean, float height, CapKind kind, float scale)
    {
        float stem, cap;
        switch (kind)
        {
            case CapKind.Bolete:
                stem = height * rng.Range(0.16f, 0.2f);
                cap = height * rng.Range(0.5f, 0.62f);
                break;
            case CapKind.Bell:
                stem = height * rng.Range(0.045f, 0.06f);
                cap = height * rng.Range(0.2f, 0.26f);
                break;
            case CapKind.Parasol:
                stem = height * rng.Range(0.05f, 0.065f);
                cap = height * rng.Range(0.42f, 0.52f);
                break;
            default:
                stem = height * rng.Range(0.08f, 0.1f);
                cap = height * rng.Range(0.4f, 0.5f);
                break;
        }
        return new Mushroom
        {
            Foot = foot,
            Lean = lean,
            Height = height * scale,
            StemRadius = Mathf.Max(0.012f, stem * scale),
            CapRadius = cap * scale,
            Kind = kind,
            Open = rng.Range(0f, 1f),
            Dark = rng.Chance(0.5f),
        };
    }

    /// <summary>Moves a group of mushrooms so the middle of their feet (weighted by stem size) is the pivot.</summary>
    private static void Centre(List<Mushroom> mushrooms)
    {
        Vector3 sum = Vector3.zero;
        float weight = 0f;
        foreach (Mushroom m in mushrooms)
        {
            float w = m.StemRadius * m.StemRadius;
            sum += m.Foot * w;
            weight += w;
        }
        Vector3 shift = sum / Mathf.Max(1e-6f, weight);
        shift.y = 0f;
        for (int i = 0; i < mushrooms.Count; i++)
        {
            Mushroom m = mushrooms[i];
            m.Foot -= shift;
            mushrooms[i] = m;
        }
    }

    /// <summary>A whole mushroom: its stem (with a skirt on toadstools and parasols), its cap and the spots or scales on it.</summary>
    private static void AddMushroom(Assembly tree, Mushroom m, bool giant)
    {
        TreeRandom rng = tree.Shape;
        float h = m.Height, rs = m.StemRadius;
        Vector3 sway = rng.OnCircle() * (h * rng.Range(0.015f, 0.05f));
        float[] at = { 0f, 0.12f, 0.45f, 0.8f, 1f };
        float[] shape;
        switch (m.Kind)
        {
            case CapKind.Bolete: shape = new[] { 1.25f, 1.45f, 1.3f, 1f, 0.85f }; break;
            case CapKind.Bell: shape = new[] { 1.15f, 1f, 0.92f, 0.85f, 0.8f }; break;
            case CapKind.Parasol: shape = new[] { 1.9f, 1.15f, 0.92f, 0.84f, 0.8f }; break;
            default: shape = new[] { 1.55f, 1.12f, 0.95f, 0.88f, 0.85f }; break;
        }
        var path = new List<Vector3>(at.Length + 1);
        var radii = new List<float>(at.Length + 1);
        for (int i = 0; i < at.Length; i++)
        {
            float t = at[i];
            path.Add(m.Foot + Vector3.up * (h * t) + m.Lean * (t * t) + sway * Mathf.Sin(Mathf.PI * t));
            radii.Add(rs * shape[i]);
        }
        Vector3 capBase = path[path.Count - 1];
        Vector3 capUp = (TreeShapes.Tangent(path, path.Count - 1) + Vector3.up * 1.5f).normalized;
        // The stem goes on into the cap, past its gills (a bell's up into the top of its hollow).
        float into = m.Kind == CapKind.Bell ? 0.62f : m.Kind == CapKind.Toadstool ? 0.24f : m.Kind == CapKind.Bolete ? 0.2f : 0.15f;
        path.Add(capBase + capUp * (m.CapRadius * into));
        radii.Add(rs * shape[shape.Length - 1] * 0.95f);
        // Small stems keep their few rings: more would only make slivers.
        tree.AddStem(Tube(tree, path, radii, giant ? 10 : 6, 0.05f, false, null, h > 0.5f));

        if (m.Kind == CapKind.Toadstool || m.Kind == CapKind.Parasol)
        {
            // A skirt hanging round the stem under the cap.
            float t = m.Kind == CapKind.Parasol ? 0.8f : 0.72f;
            Vector3 centre = m.Foot + Vector3.up * (h * t) + m.Lean * (t * t) + sway * Mathf.Sin(Mathf.PI * t);
            Vector3 axis = (m.Lean * (2f * t) + sway * (Mathf.PI * Mathf.Cos(Mathf.PI * t)) + Vector3.up * h).normalized;
            float r = rs * Mathf.Lerp(shape[2], shape[3], (t - 0.45f) / 0.35f);
            var skirt = new List<Vector2>
            {
                new Vector2(0f, 0f),
                new Vector2(r * 0.95f, 0f),
                new Vector2(r * 1.45f, -r * 0.35f),
                new Vector2(r * 1.75f, -r * 0.95f),
                new Vector2(r * 1.62f, -r * 1.05f),
                new Vector2(r * 1.02f, -r * 0.45f),
                new Vector2(0f, -r * 0.45f),
            };
            int sides = giant ? 12 : 7;
            if (tree.High)
                sides = Smaller(MoreSides(sides, tree.Ultra), r, 0.03f);
            tree.AddStem(TreeShapes.Revolve(centre, axis, skirt, sides, 0.05f, tree.Fine));
        }
        AddMushroomCap(tree, capBase, capUp, m.CapRadius, m.Kind, m.Open, m.Dark, giant);
    }

    /// <summary>
    /// A mushroom cap of radius <paramref name="r"/> whose underside sits at <paramref name="centre"/>, facing
    /// <paramref name="up"/>, with white spots on a toadstool and brown scales on a parasol.
    /// </summary>
    private static void AddMushroomCap(Assembly tree, Vector3 centre, Vector3 up, float r, CapKind kind, float open, bool dark, bool giant)
    {
        TreeRandom rng = tree.Shape;
        TreeSwatch colour = kind == CapKind.Toadstool ? TreeSwatch.ToadstoolRed : kind == CapKind.Bolete ? TreeSwatch.BoleteCap :
            kind == CapKind.Bell && dark ? TreeSwatch.BoleteCap : TreeSwatch.ParasolCap;
        TreeSwatch glow = tree.GlowHue();
        List<Vector2> profile = CapProfile(kind, open, tree.Detail, out float domeBase, out float domeHeight);
        for (int i = 0; i < profile.Count; i++)
            profile[i] *= r;
        int sides = giant ? 12 : 7;
        sides = tree.Ultra ? sides * 3 : tree.High ? sides * 2 : sides;
        tree.AddCap(TreeShapes.Revolve(centre, up, profile, Smaller(sides, r, 0.12f), 0.04f, tree.Fine), colour, glow);

        if (kind != CapKind.Toadstool && kind != CapKind.Parasol)
            return;
        // Spots (or scales) on the top: drawn where they are the same at every detail, built at the tree's detail.
        Vector3 u = TreeShapes.AnyPerpendicular(up), w = Vector3.Cross(up, u);
        bool scales = kind == CapKind.Parasol;
        // As many as a giant cap of 3 m has, fewer on smaller ones.
        int count = giant ? (scales ? rng.Range(18, 28) : rng.Range(14, 22)) : (scales ? rng.Range(4, 8) : rng.Range(3, 7));
        if (giant)
            count = Mathf.Max(5, Mathf.RoundToInt(count * Mathf.Min(1f, r * r / 9f)));
        int buttonSides = tree.Ultra ? 10 : tree.High ? 7 : 4;
        for (int i = 0; i < count; i++)
        {
            float phi = rng.Range(scales ? 0.25f : 0.12f, scales ? 1.2f : 1.3f);
            float angle = rng.Range(0f, Mathf.PI * 2f);
            float size = r * (giant ? rng.Range(0.045f, 0.09f) : rng.Range(0.08f, 0.14f)) * (scales ? 0.8f : 1f);
            // A point on the cap's top (an ellipse of the cap's radius and dome height) and the way it faces there.
            float radial = Mathf.Cos(phi), rise = Mathf.Sin(phi);
            Vector3 outward = u * Mathf.Cos(angle) + w * Mathf.Sin(angle);
            Vector3 surface = centre + up * (r * (domeBase + domeHeight * rise)) + outward * (r * radial * 0.97f);
            Vector3 normal = (outward * (domeHeight * radial) + up * rise).normalized;
            // None too small to see (they would only be slivers).
            if (size < (scales ? 0.008f : 0.006f))
                continue;
            Vector3 foot = surface - normal * (size * 0.35f);
            Vector3 tip = surface + normal * (size * (scales ? 0.12f : 0.28f));
            TreeShell button = TreeShapes.Tube(new[] { foot, tip }, new[] { size, size * 0.72f }, buttonSides, 0.15f, tree.Fine);
            if (scales)
                tree.AddSpot(button, TreeSwatch.BoleteCap, -0.38f);
            else
                tree.AddSpot(button);
        }
    }

    /// <summary>
    /// The outline of a cap (distance from the axis, height above its underside's centre) from the pole under it, round
    /// the rim, to the pole on top, in units of its radius and at the detail asked for; <paramref name="domeBase"/> and
    /// <paramref name="domeHeight"/> give the top as an ellipse (for placing spots).
    /// </summary>
    private static List<Vector2> CapProfile(CapKind kind, float open, TreeDetail detail, out float domeBase, out float domeHeight)
    {
        int under = detail == TreeDetail.Ultra ? 4 : detail == TreeDetail.High ? 3 : 2;
        int top = detail == TreeDetail.Ultra ? 9 : detail == TreeDetail.High ? 6 : 3;
        var p = new List<Vector2>(under + top + 5);
        switch (kind)
        {
            case CapKind.Bolete:
            {
                // A thick bun: a flat underside, a rounded rim, a full top.
                p.Add(new Vector2(0f, 0.06f));
                for (int i = 1; i <= under; i++)
                {
                    float f = i / (float)(under + 1);
                    p.Add(new Vector2(f * 0.92f, Mathf.Lerp(0.06f, 0f, f)));
                }
                p.Add(new Vector2(0.98f, 0.03f));
                p.Add(new Vector2(1f, 0.12f));
                domeBase = 0.12f;
                domeHeight = 0.6f;
                for (int j = 1; j <= top; j++)
                {
                    float phi = j / (float)(top + 1) * Mathf.PI * 0.5f;
                    p.Add(new Vector2(Mathf.Cos(phi), domeBase + domeHeight * Mathf.Pow(Mathf.Sin(phi), 0.75f)));
                }
                p.Add(new Vector2(0f, domeBase + domeHeight));
                break;
            }
            case CapKind.Bell:
            {
                // A tall bell, hollow underneath up to its middle.
                p.Add(new Vector2(0f, 0.55f));
                for (int i = 1; i <= under; i++)
                {
                    float f = i / (float)(under + 1);
                    p.Add(new Vector2(f * 0.9f, Mathf.Lerp(0.55f, 0f, Mathf.Pow(f, 0.8f))));
                }
                p.Add(new Vector2(1f, 0.02f));
                p.Add(new Vector2(0.99f, 0.1f));
                domeBase = 0.1f;
                domeHeight = 1.25f;
                for (int j = 1; j <= top; j++)
                {
                    float t = j / (float)(top + 1);
                    p.Add(new Vector2(0.97f * Mathf.Pow(1f - t, 0.75f), domeBase + domeHeight * Mathf.Pow(t, 0.9f)));
                }
                p.Add(new Vector2(0f, domeBase + domeHeight + 0.03f));
                break;
            }
            case CapKind.Parasol:
            {
                // Wide and flat, with a bump in the middle.
                p.Add(new Vector2(0f, 0.08f));
                for (int i = 1; i <= under; i++)
                {
                    float f = i / (float)(under + 1);
                    p.Add(new Vector2(f * 0.96f, Mathf.Lerp(0.08f, -0.03f, f)));
                }
                p.Add(new Vector2(1f, -0.02f));
                p.Add(new Vector2(0.99f, 0.04f));
                domeBase = 0.04f;
                domeHeight = 0.18f;
                for (int j = 1; j <= top; j++)
                {
                    float t = j / (float)(top + 1);
                    float r = 1f - t;
                    float y = domeBase + 0.16f * Mathf.Pow(t, 0.8f);
                    if (r < 0.22f)
                        y += 0.1f * Mathf.Pow(1f - r / 0.22f, 1.5f);
                    p.Add(new Vector2(r * 0.99f, y));
                }
                p.Add(new Vector2(0f, domeBase + 0.26f));
                break;
            }
            default:
            {
                // A toadstool: gills sloping down to a thin rim, a dome over them, rounder when young.
                p.Add(new Vector2(0f, 0.12f));
                for (int i = 1; i <= under; i++)
                {
                    float f = i / (float)(under + 1);
                    p.Add(new Vector2(f * 0.96f, Mathf.Lerp(0.12f, -0.04f, Mathf.Pow(f, 1.3f))));
                }
                p.Add(new Vector2(1f, -0.02f));
                p.Add(new Vector2(1f, 0.07f));
                domeBase = 0.07f;
                domeHeight = Mathf.Lerp(0.62f, 0.36f, open);
                for (int j = 1; j <= top; j++)
                {
                    float phi = j / (float)(top + 1) * Mathf.PI * 0.5f;
                    p.Add(new Vector2(0.99f * Mathf.Cos(phi), domeBase + domeHeight * Mathf.Pow(Mathf.Sin(phi), 0.9f)));
                }
                p.Add(new Vector2(0f, domeBase + domeHeight));
                break;
            }
        }
        return p;
    }
}
