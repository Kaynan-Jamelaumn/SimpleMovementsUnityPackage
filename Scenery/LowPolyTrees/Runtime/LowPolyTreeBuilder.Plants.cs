using System.Collections.Generic;
using UnityEngine;

// The small plants - herbs, flowers, wild plants, herb-sized mushrooms and vegetables, each group in its own file - and
// the parts they share: thin leaves of many outlines, green stalks that die back to straw, little flowers. Most of them record where their produce grows (Assembly.FruitAt): a flower head on its stalk's
// tip, a sprig, a mushroom, a root, a head, a pod. The produce is drawn on its own (LowPolyFruitBuilder), so it can grow,
// ripen and be picked like fruit; produce that stands on its spot (a flower, a mushroom, a carrot) has its hang pointing up.
public static partial class LowPolyTreeBuilder
{
    /// <summary>The outline of a small plant's leaf: its width along its length.</summary>
    private enum LeafShape
    {
        /// <summary>Pointed, widest a third of the way along (most leaves).</summary>
        Lance,
        /// <summary>Widest in the middle, rounded at both ends.</summary>
        Oval,
        /// <summary>Broad and round from a narrow base (a water lily's pad, a pumpkin's leaf).</summary>
        Round,
        /// <summary>Broad at the base, tapering to a point (a sunflower's, a bean's leaflet).</summary>
        Heart,
        /// <summary>Long and even, tapering at the tip (grass, a tulip's, a reed's).</summary>
        Strap,
        /// <summary>Narrow at the base, widest near the tip (a daisy's, a foxglove's).</summary>
        Spoon,
        /// <summary>Very narrow (rosemary, lavender): pass a small width.</summary>
        Needle,
    }

    /// <summary>The share of its full width a leaf of <paramref name="shape"/> has at <paramref name="f"/> of its length.</summary>
    private static float LeafWidth(LeafShape shape, float f)
    {
        switch (shape)
        {
            case LeafShape.Oval: return Mathf.Pow(Mathf.Sin(Mathf.PI * f), 0.8f);
            case LeafShape.Round: return Mathf.Pow(Mathf.Sin(Mathf.PI * Mathf.Pow(f, 0.8f)), 0.5f);
            case LeafShape.Heart: return Mathf.Pow(Mathf.Sin(Mathf.PI * Mathf.Pow(f, 0.5f)), 0.7f);
            case LeafShape.Strap: return Mathf.Min(1f, f * 8f) * (1f - f * f * f);
            case LeafShape.Spoon: return Mathf.Sin(Mathf.PI * Mathf.Pow(f, 1.6f));
            case LeafShape.Needle: return Mathf.Sin(Mathf.PI * Mathf.Pow(f, 0.7f));
            default: return Mathf.Sin(Mathf.PI * Mathf.Pow(f, 0.62f));
        }
    }

    // Where the rings of a small plant's leaf sit along it: 2 at Low detail, 3 at High, 5 at Ultra.
    private static readonly float[] LowLeafRings = { 0.3f, 0.68f };
    private static readonly float[] HighLeafRings = { 0.18f, 0.45f, 0.74f };
    private static readonly float[] UltraLeafRings = { 0.1f, 0.27f, 0.45f, 0.63f, 0.81f };

    /// <summary>
    /// A small plant's leaf: a thin, closed blade from <paramref name="start"/> along <paramref name="along"/> (any
    /// direction; up is fine), <paramref name="length"/> long and at most <paramref name="width"/> across, bending down
    /// by <paramref name="droop"/> (a share of its length, more towards the tip), its outline <paramref name="shape"/>.
    /// Its width lies flat (across the way it leans); a raised midrib on top, or with <paramref name="cup"/> its edges
    /// curled up by that share of its half-width (a basil leaf, a cabbage's), or down when negative. With
    /// <paramref name="roll"/> the blade is turned about its length by that many radians (tipped sideways), so a bush's
    /// leaves show their faces from the side too.
    /// </summary>
    private static TreeShell PlantLeaf(Assembly tree, Vector3 start, Vector3 along, float length, float width, float droop, LeafShape shape, float cup = 0f,
        float roll = 0f)
    {
        TreeRandom rng = tree.Fine;
        along = along.sqrMagnitude > 1e-8f ? along.normalized : Vector3.up;
        var flat = new Vector3(along.x, 0f, along.z);
        if (flat.sqrMagnitude < 1e-6f)
            flat = Vector3.right;
        Vector3 side = Vector3.Cross(Vector3.up, flat).normalized;
        if (roll != 0f)
            side = TreeShapes.Rotate(side, along, roll);
        float[] rings = tree.Ultra ? UltraLeafRings : tree.High ? HighLeafRings : LowLeafRings;
        var sections = new List<Vector3[]>(rings.Length);
        foreach (float f in rings)
        {
            Vector3 c = LeafPoint(start, along, length, droop, f);
            Vector3 forward = (LeafPoint(start, along, length, droop, f + 0.02f) - c).normalized;
            Vector3 normal = Vector3.Cross(forward, side).normalized;
            if (normal.y < 0f)
                normal = -normal;
            float half = width * 0.5f * LeafWidth(shape, f) * rng.Range(0.92f, 1.08f);
            float thickness = Mathf.Max(0.0022f, half * 0.16f);
            Vector3 curl = normal * (cup * half);
            // Cupped, the middle is the trough's bottom; otherwise the midrib stands up. Every ring of a leaf the same way
            // round, so the blade never twists.
            Vector3 middle = cup > 0f ? c - normal * thickness : c + normal * thickness;
            sections.Add(new[] { c - side * half + curl, middle, c + side * half + curl });
        }
        return Spindle(start, sections, LeafPoint(start, along, length, droop, 1f));
    }

    private static Vector3 LeafPoint(Vector3 start, Vector3 along, float length, float droop, float f) =>
        start + along * (length * f) + Vector3.down * (length * droop * f * f);

    /// <summary>The direction <paramref name="elevation"/> radians up from the horizontal <paramref name="outward"/>.</summary>
    private static Vector3 Lean(Vector3 outward, float elevation) => outward * Mathf.Cos(elevation) + Vector3.up * Mathf.Sin(elevation);

    /// <summary>
    /// A thin stalk along <paramref name="path"/>, tapering from <paramref name="radius"/> to <paramref name="tip"/>: three
    /// sides at Low detail, four at High, six at Ultra (where its path is also smoothed). Closed at both ends.
    /// </summary>
    private static TreeShell StalkShell(Assembly tree, IList<Vector3> path, float radius, float tip)
    {
        int sides = tree.Ultra ? 6 : tree.High ? 4 : 3;
        var radii = new float[path.Count];
        for (int i = 0; i < radii.Length; i++)
            radii[i] = Mathf.Lerp(radius, tip, radii.Length == 1 ? 0f : i / (float)(radii.Length - 1));
        IList<Vector3> points = path;
        IList<float> sizes = radii;
        if (tree.Ultra && path.Count > 2)
            SmoothPath(path, radii, false, false, out points, out sizes);
        return TreeShapes.Tube(points, sizes, sides, 0f, tree.Fine);
    }

    /// <summary>A green stalk (<see cref="Assembly.AddStalk"/>) along <paramref name="path"/>.</summary>
    private static void Stalk(Assembly tree, IList<Vector3> path, float radius, float tip, TreeSwatch swatch = TreeSwatch.PlantStem, float shadeOffset = 0f) =>
        tree.AddStalk(StalkShell(tree, path, radius, tip), swatch, shadeOffset);

    /// <summary>
    /// A stalk from <paramref name="foot"/> rising to <paramref name="top"/>, bowing out by <paramref name="bow"/> metres
    /// at its middle (towards the way its top leans), as three points.
    /// </summary>
    private static Vector3[] Arc(Vector3 foot, Vector3 top, float bow)
    {
        Vector3 lean = new Vector3(top.x - foot.x, 0f, top.z - foot.z);
        lean = lean.sqrMagnitude > 1e-8f ? lean.normalized : Vector3.zero;
        return new[] { foot, Vector3.Lerp(foot, top, 0.5f) + lean * bow, top };
    }

    /// <summary>
    /// A rosette: <paramref name="count"/> leaves from round <paramref name="centre"/>, turning by the golden angle, leaning
    /// up between <paramref name="lowElevation"/> and <paramref name="highElevation"/> radians, the inner ones (later)
    /// shorter and steeper.
    /// </summary>
    private static void Rosette(Assembly tree, Vector3 centre, int count, float length, float width, float lowElevation, float highElevation, float droop,
        LeafShape shape, TreeSwatch swatch, float cup = 0f, float shadeOffset = 0f)
    {
        TreeRandom rng = tree.Shape;
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < count; i++)
        {
            float t = count == 1 ? 0f : i / (float)(count - 1);
            Vector3 outward = Horizontal(yaw0 + i * GoldenAngle + rng.Range(-0.2f, 0.2f));
            float elevation = Mathf.Lerp(lowElevation, highElevation, t) + rng.Range(-0.1f, 0.1f);
            float l = length * Mathf.Lerp(1f, 0.72f, t) * rng.Range(0.88f, 1.1f);
            Vector3 start = centre + outward * (width * 0.15f) + Vector3.up * 0.004f;
            tree.AddLeaves(PlantLeaf(tree, start, Lean(outward, elevation), l, width * rng.Range(0.88f, 1.1f), droop * rng.Range(0.8f, 1.2f), shape, cup),
                swatch, shadeOffset + rng.Range(-0.05f, 0.05f) - 0.06f * (1f - t));
        }
    }

    /// <summary>
    /// Leaves up a stalk's <paramref name="path"/>: <paramref name="nodes"/> nodes between the shares
    /// <paramref name="from"/> and <paramref name="to"/> of its height, a pair at each (crossed with the next pair: mint,
    /// basil) when <paramref name="paired"/>, else one, turning by the golden angle. They get smaller up the stalk, by
    /// <paramref name="shrink"/> at the top.
    /// </summary>
    private static void LeavesUp(Assembly tree, IList<Vector3> path, int nodes, float from, float to, bool paired, float length, float width, float elevation,
        float droop, LeafShape shape, TreeSwatch swatch, float cup = 0f, float shrink = 0.5f, float shadeOffset = 0f)
    {
        TreeRandom rng = tree.Shape;
        float bottom = path[0].y, top = path[path.Count - 1].y;
        float yaw = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < nodes; i++)
        {
            float t = nodes == 1 ? 0.5f : i / (float)(nodes - 1);
            Vector3 at = TreeShapes.PointAtHeight(path, Mathf.Lerp(bottom, top, Mathf.Lerp(from, to, t)));
            float size = Mathf.Lerp(1f, shrink, t) * rng.Range(0.9f, 1.1f);
            yaw += paired ? Mathf.PI * 0.5f : GoldenAngle;
            for (int k = 0; k < (paired ? 2 : 1); k++)
            {
                Vector3 outward = Horizontal(yaw + k * Mathf.PI + rng.Range(-0.15f, 0.15f));
                float e = elevation + rng.Range(-0.12f, 0.12f);
                tree.AddLeaves(PlantLeaf(tree, at, Lean(outward, e), length * size, width * size, droop, shape, cup), swatch, shadeOffset + 0.08f * t + rng.Range(-0.04f, 0.04f));
            }
        }
    }

    /// <summary>
    /// A little flower of a plant's own (not its produce): <paramref name="petals"/> petals round a heart, facing
    /// <paramref name="facing"/>, <paramref name="radius"/> across, in <paramref name="swatch"/> (none in the bare foliages).
    /// </summary>
    private static void SmallFlower(Assembly tree, Vector3 at, Vector3 facing, float radius, int petals, TreeSwatch swatch, TreeSwatch heart = TreeSwatch.PetalYellow)
    {
        facing = facing.normalized;
        Vector3 u = TreeShapes.AnyPerpendicular(facing);
        float twist = tree.Shape.Range(0f, Mathf.PI * 2f);
        for (int p = 0; p < petals; p++)
        {
            Vector3 outward = TreeShapes.Rotate(u, facing, twist + p * Mathf.PI * 2f / petals);
            Vector3 along = (outward + facing * 0.3f).normalized;
            tree.AddPetals(Petal(tree, at, along, facing, radius, radius * 0.75f), swatch);
        }
        tree.AddPetals(TreeShapes.Blob(at + facing * (radius * 0.12f), Vector3.one * (radius * 0.28f), 0, 0f, 0f, tree.Fine), heart);
    }

    /// <summary>A small flat diamond of a petal, closed, from <paramref name="at"/> along <paramref name="along"/>, its face towards <paramref name="up"/>.</summary>
    private static TreeShell Petal(Assembly tree, Vector3 at, Vector3 along, Vector3 up, float length, float width)
    {
        Vector3 side = Vector3.Cross(up, along);
        side = side.sqrMagnitude > 1e-8f ? side.normalized : TreeShapes.AnyPerpendicular(along);
        Vector3 n = Vector3.Cross(along, side).normalized;
        float thickness = Mathf.Max(0.0015f, width * 0.08f);
        var shell = new TreeShell();
        int b = shell.Add(at);
        int l = shell.Add(at + along * (length * 0.45f) + side * (width * 0.5f));
        int tip = shell.Add(at + along * length);
        int r = shell.Add(at + along * (length * 0.45f) - side * (width * 0.5f));
        int top = shell.Add(at + along * (length * 0.5f) + n * thickness);
        int under = shell.Add(at + along * (length * 0.5f) - n * thickness);
        shell.Face(b, l, top);
        shell.Face(l, tip, top);
        shell.Face(tip, r, top);
        shell.Face(r, b, top);
        shell.Face(b, under, l);
        shell.Face(l, under, tip);
        shell.Face(tip, under, r);
        shell.Face(r, under, b);
        shell.FaceOutwards();
        return shell;
    }

    /// <summary>
    /// A spike of little blobs up from <paramref name="foot"/> along <paramref name="along"/> (a sage's flowers, a grass's
    /// seed head, a reed's tassel): <paramref name="count"/> blobs of <paramref name="radius"/>, smaller to the tip.
    /// </summary>
    private static void Spike(Assembly tree, Vector3 foot, Vector3 along, float length, float radius, int count, TreeSwatch swatch, bool petals = true)
    {
        along = along.normalized;
        TreeRandom rng = tree.Shape;
        for (int i = 0; i < count; i++)
        {
            float t = (i + 0.5f) / count;
            Vector3 at = foot + along * (length * t) + rng.OnCircle() * (radius * 0.5f);
            float r = radius * Mathf.Lerp(1.1f, 0.55f, t);
            TreeShell blob = TreeShapes.Blob(at, new Vector3(r, r * 1.3f, r), 0, 0.15f, rng.Range(0f, Mathf.PI), tree.Fine);
            if (petals)
                tree.AddPetals(blob, swatch);
            else
                tree.AddStalk(blob, swatch);
        }
    }

    /// <summary>
    /// A fern's frond or a big serrated leaf: a long blade from <paramref name="start"/> out along the horizontal
    /// <paramref name="outward"/>, rising at <paramref name="lift"/> radians and arching over to <paramref name="droop"/>
    /// radians down at its tip, at most <paramref name="maxWidth"/> across, its edges saw-toothed (every other ring
    /// narrower) and folded up by <paramref name="fold"/>. <paramref name="rings"/> rings at Low detail, twice as many at
    /// High, three times at Ultra.
    /// </summary>
    private static TreeShell SerratedBlade(Assembly tree, Vector3 start, Vector3 outward, float length, float lift, float droop, float maxWidth, float fold, int rings, float thickness)
    {
        rings *= tree.Ultra ? 3 : tree.High ? 2 : 1;
        float step = length / rings;
        Vector3 side = Vector3.Cross(Vector3.up, outward).normalized;
        var sections = new List<Vector3[]>(rings);
        var centres = new List<Vector3>(rings);
        Vector3 p = start;
        for (int i = 0; i < rings; i++)
        {
            float s = i / (float)rings;
            float elevation = Mathf.Lerp(lift, -droop, Mathf.Pow(s, 1.2f));
            Vector3 dir = Lean(outward, elevation);
            Vector3 normal = Vector3.Cross(dir, side).normalized;
            if (normal.y < 0f)
                normal = -normal;
            float half = maxWidth * 0.5f * Mathf.Pow(Mathf.Sin(Mathf.PI * Mathf.Lerp(0.12f, 1f, s)), 0.8f);
            if (i % 2 == 1)
                half *= 0.55f;
            float thick = Mathf.Lerp(thickness, thickness * 0.4f, s);
            sections.Add(new[]
            {
                p - side * half + normal * (half * fold),
                p + normal * thick,
                p + side * half + normal * (half * fold),
                p - normal * thick,
            });
            centres.Add(p);
            p += dir * step;
        }
        return TreeShapes.Loft(sections, centres, true, false, p);
    }

    /// <summary>
    /// A leaf of three leaflets (a bean's, a strawberry's) on a stalk from <paramref name="foot"/> to
    /// <paramref name="top"/>: the middle leaflet on, the side ones turned out from it.
    /// </summary>
    private static void Trefoil(Assembly tree, Vector3 foot, Vector3 top, float leaflet, LeafShape shape, TreeSwatch swatch, float stalkRadius = 0.003f, float cup = 0.1f)
    {
        Stalk(tree, Arc(foot, top, (top - foot).magnitude * 0.12f), stalkRadius, stalkRadius * 0.7f);
        var flat = new Vector3(top.x - foot.x, 0f, top.z - foot.z);
        Vector3 outward = flat.sqrMagnitude > 1e-8f ? flat.normalized : Horizontal(tree.Shape.Range(0f, Mathf.PI * 2f));
        TreeRandom rng = tree.Shape;
        for (int k = -1; k <= 1; k++)
        {
            Vector3 dir = TreeShapes.Rotate(outward, Vector3.up, k * 0.95f + rng.Range(-0.12f, 0.12f));
            float size = k == 0 ? 1f : 0.86f;
            tree.AddLeaves(PlantLeaf(tree, top, Lean(dir, rng.Range(0.05f, 0.35f)), leaflet * size, leaflet * 0.62f * size, 0.18f, shape, cup), swatch, rng.Range(-0.04f, 0.04f));
        }
    }

    /// <summary>A small glowing blob (a coal, a bud, a drop of light) round <paramref name="at"/>.</summary>
    private static void GlowBead(Assembly tree, Vector3 at, float radius, TreeSwatch swatch, float squash = 1f) =>
        tree.AddGlow(TreeShapes.Blob(at, new Vector3(radius, radius * squash, radius), tree.High ? 1 : 0, 0.15f, tree.Shape.Range(0f, Mathf.PI), tree.Fine), swatch);
}
