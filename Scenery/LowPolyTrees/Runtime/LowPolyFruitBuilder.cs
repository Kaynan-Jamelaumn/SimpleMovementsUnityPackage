using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The fruit of one tree as a single mesh: flat shaded (three vertices a triangle, each with its face's normal), coloured
/// from the fruit palette (<see cref="LowPolyFruitPalette"/>). The lists are kept and refilled, so building it again as
/// the fruit grows makes no garbage.
/// </summary>
public sealed class LowPolyFruitMesh
{
    public readonly List<Vector3> Vertices = new List<Vector3>();
    public readonly List<Vector3> Normals = new List<Vector3>();
    public readonly List<Vector2> Uvs = new List<Vector2>();
    public readonly List<Color32> Colors = new List<Color32>();
    public readonly List<int> Triangles = new List<int>();

    public int TriangleCount => Triangles.Count / 3;

    public void Clear()
    {
        Vertices.Clear();
        Normals.Clear();
        Uvs.Clear();
        Colors.Clear();
        Triangles.Clear();
    }
}

/// <summary>
/// Builds the fruit of the fruit trees and berry bushes (pure C#, deterministic): apples (red, green or golden), pears,
/// cherries in pairs, plums, peaches, oranges, lemons, coconuts, blueberries in clusters, raspberries, blackberries and
/// strings of redcurrants - and the flowers they come from. Each fruit hangs from its spot
/// (<see cref="TreeFruitPoint"/>: its stalk's top at the spot, its body below along the hang), as big as it has grown and
/// coloured as ripe as it is; a fallen fruit lies on its side on the ground. Low, High and Ultra detail round the fruit
/// as they round the trees.
/// <code>
/// var mesh = new LowPolyFruitMesh();
/// LowPolyFruitBuilder.Build(mesh, TreeFruit.Apple, variety: 0, TreeDetail.High, data.FruitPoints, looks, seed);
/// </code>
/// </summary>
public static partial class LowPolyFruitBuilder
{
    /// <summary>A fruit's shape at full size, its stalk's top at the origin, its body hanging down the y axis.</summary>
    private sealed class Template
    {
        public readonly List<Vector3> Corners = new List<Vector3>();
        public readonly List<Vector3> Normals = new List<Vector3>();
        public readonly List<FruitPart> Parts = new List<FruitPart>();
        /// <summary>How high its body's middle lies off the ground when it lies on its side.</summary>
        public float Rest;
        /// <summary>Where the body's middle is (on the y axis, below the stalk's top).</summary>
        public float Centre;
        /// <summary>Lying down, the axis that turns up: x (one fruit: its blush up), or z (a pair or a bunch spread along x).</summary>
        public bool RestsOnZ;

        public void Add(TreeShell shell, FruitPart part) => Add(shell, (a, b, c) => part);

        public void Add(TreeShell shell, System.Func<Vector3, Vector3, Vector3, FruitPart> partOf)
        {
            for (int f = 0; f < shell.Faces.Count; f += 3)
            {
                Vector3 a = shell.Points[shell.Faces[f]], b = shell.Points[shell.Faces[f + 1]], c = shell.Points[shell.Faces[f + 2]];
                Vector3 n = Vector3.Cross(b - a, c - a);
                if (n.sqrMagnitude < 1e-16f)
                    continue;
                Corners.Add(a);
                Corners.Add(b);
                Corners.Add(c);
                // Not n.normalized: Unity's gives zero for the tiny facets of a small fruit (under 1e-5), which then draw black.
                Normals.Add(n / Mathf.Sqrt(n.sqrMagnitude));
                Parts.Add(partOf(a, b, c));
            }
        }

        public int TriangleCount => Parts.Count;
    }

    private static readonly Dictionary<(TreeFruit, TreeDetail, int), Template> Templates = new Dictionary<(TreeFruit, TreeDetail, int), Template>();
    private const int FormFruit = 0, FormFruitWithLeaf = 1, FormFlower = 2;

    // ------------------------------------------------------------------ what each fruit is like

    /// <summary>
    /// How many looks a fruit comes in (apples: red, green and golden; tulips, roses and gemfruit three; lilies and
    /// peppers two; the rest one).
    /// </summary>
    public static int Varieties(TreeFruit kind) => kind == TreeFruit.Apple ? 3 : IsProduce(kind) ? PlantVarieties(kind) : 1;

    /// <summary>The variety a tree's fruit is, from the tree's seed (apples: half red, a quarter green, a quarter golden).</summary>
    public static int VarietyOf(TreeFruit kind, int seed)
    {
        if (IsProduce(kind))
        {
            int looks = PlantVarieties(kind);
            return looks <= 1 ? 0 : (int)((uint)TreeRandom.Hash(seed, 4111, 17) % (uint)looks);
        }
        if (kind != TreeFruit.Apple)
            return 0;
        int v = (int)((uint)TreeRandom.Hash(seed, 4111, 17) % 4u);
        return v < 2 ? 0 : v - 1;
    }

    /// <summary>A variety's name ("Red", "Green", "Golden"; empty for fruit that come in one look).</summary>
    public static string VarietyName(TreeFruit kind, int variety) =>
        IsProduce(kind) ? PlantVarietyName(kind, variety) : kind != TreeFruit.Apple ? "" : variety == 1 ? "Green" : variety == 2 ? "Golden" : "Red";

    /// <summary>The ramp a part of a fruit takes its colour from.</summary>
    public static FruitRamp RampOf(TreeFruit kind, int variety, FruitPart part)
    {
        if (IsProduce(kind))
            return PlantRampOf(kind, variety, part);
        switch (part)
        {
            case FruitPart.Stem: return FruitRamp.Stem;
            case FruitPart.Leaf: return FruitRamp.Leaf;
            case FruitPart.Calyx: return FruitRamp.Calyx;
            case FruitPart.Heart: return FruitRamp.FlowerHeart;
            case FruitPart.Petal: return PetalOf(kind);
        }
        bool blush = part == FruitPart.Blush;
        switch (kind)
        {
            case TreeFruit.Apple:
                return variety == 1 ? FruitRamp.AppleGreen : variety == 2 ? (blush ? FruitRamp.AppleGoldenBlush : FruitRamp.AppleGolden)
                    : blush ? FruitRamp.AppleRedBlush : FruitRamp.AppleRed;
            case TreeFruit.Pear: return blush ? FruitRamp.PearBlush : FruitRamp.Pear;
            case TreeFruit.Cherry: return FruitRamp.Cherry;
            case TreeFruit.Plum: return FruitRamp.Plum;
            case TreeFruit.Peach: return blush ? FruitRamp.PeachBlush : FruitRamp.Peach;
            case TreeFruit.Orange: return FruitRamp.Orange;
            case TreeFruit.Lemon: return FruitRamp.Lemon;
            case TreeFruit.Coconut: return FruitRamp.Coconut;
            case TreeFruit.Blueberry: return FruitRamp.Blueberry;
            case TreeFruit.Raspberry: return FruitRamp.Raspberry;
            case TreeFruit.Blackberry: return FruitRamp.Blackberry;
            case TreeFruit.Redcurrant: return FruitRamp.Redcurrant;
            default: return FruitRamp.AppleRed;
        }
    }

    /// <summary>The colour of a fruit's flowers: white, white flushed pink, pink, cream or green.</summary>
    public static FruitRamp PetalOf(TreeFruit kind)
    {
        if (IsProduce(kind))
            return PlantPetalOf(kind);
        switch (kind)
        {
            case TreeFruit.Apple:
            case TreeFruit.Blackberry: return FruitRamp.PetalBlush;
            case TreeFruit.Cherry:
            case TreeFruit.Peach: return FruitRamp.PetalPink;
            case TreeFruit.Coconut: return FruitRamp.PetalCream;
            case TreeFruit.Redcurrant: return FruitRamp.PetalGreen;
            default: return FruitRamp.PetalWhite;
        }
    }

    /// <summary>The share of a kind's fruit that hang with a leaf at the stalk.</summary>
    private static float LeafChance(TreeFruit kind)
    {
        if (IsProduce(kind))
            return PlantLeafChance(kind);
        switch (kind)
        {
            case TreeFruit.Apple: return 0.4f;
            case TreeFruit.Pear: return 0.3f;
            case TreeFruit.Peach: return 0.3f;
            case TreeFruit.Plum: return 0.2f;
            case TreeFruit.Cherry: return 0.3f;
            case TreeFruit.Orange:
            case TreeFruit.Lemon: return 0.5f;
            default: return 0f;
        }
    }

    /// <summary>
    /// About how wide a full-size fruit is (a bunch of berries: the bunch), in metres, as drawn: larger than life, so it
    /// reads among the leaves from a few steps away.
    /// </summary>
    public static float Size(TreeFruit kind) => IsProduce(kind) ? PlantSize(kind) : BaseSize(kind) * Enlargement(kind);

    private static float BaseSize(TreeFruit kind)
    {
        switch (kind)
        {
            case TreeFruit.Apple: return 0.12f;
            case TreeFruit.Pear: return 0.11f;
            case TreeFruit.Cherry: return 0.09f;
            case TreeFruit.Plum: return 0.085f;
            case TreeFruit.Peach: return 0.115f;
            case TreeFruit.Orange: return 0.125f;
            case TreeFruit.Lemon: return 0.09f;
            case TreeFruit.Coconut: return 0.24f;
            case TreeFruit.Blueberry: return 0.07f;
            case TreeFruit.Raspberry: return 0.035f;
            case TreeFruit.Blackberry: return 0.036f;
            case TreeFruit.Redcurrant: return 0.06f;
            default: return 0.1f;
        }
    }

    // ------------------------------------------------------------------ building the mesh

    /// <summary>
    /// Fills <paramref name="mesh"/> with a tree's fruit: one fruit (or flower) at each spot of <paramref name="points"/>
    /// as <paramref name="looks"/> says (the same index; spots past the end of either list are left out). The mesh is in
    /// the tree's own space. <paramref name="seed"/> (the tree's) turns each fruit a little and decides which hang with
    /// a leaf, the same every time.
    /// </summary>
    public static void Build(LowPolyFruitMesh mesh, TreeFruit kind, int variety, TreeDetail detail, IReadOnlyList<TreeFruitPoint> points,
        IReadOnlyList<FruitLook> looks, int seed)
    {
        mesh.Clear();
        if (kind == TreeFruit.None || points == null || looks == null)
            return;
        int count = Mathf.Min(points.Count, looks.Count);
        for (int i = 0; i < count; i++)
            Add(mesh, kind, variety, detail, points[i], looks[i], seed, i);
    }

    /// <summary>Adds one spot's fruit or flower to <paramref name="mesh"/> (see <see cref="Build"/>).</summary>
    public static void Add(LowPolyFruitMesh mesh, TreeFruit kind, int variety, TreeDetail detail, TreeFruitPoint point, FruitLook look, int seed, int index)
    {
        if (look.Show == FruitShow.None || kind == TreeFruit.None)
            return;
        float turn = (TreeRandom.Hash(seed, index, 811) & 0xFFFF) / 65535f;
        float pick = (TreeRandom.Hash(seed, index, 812) & 0xFFFF) / 65535f;
        Vector3 hang = point.Hang.sqrMagnitude > 1e-6f ? point.Hang.normalized : Vector3.down;
        // Out from the tree: the way the spot hangs, flat (or a way of its own when it hangs straight down).
        Vector3 outward = new Vector3(hang.x, 0f, hang.z);
        outward = outward.sqrMagnitude > 1e-4f ? outward.normalized : new Vector3(Mathf.Cos(turn * 6.2832f), 0f, Mathf.Sin(turn * 6.2832f));
        float size = Mathf.Max(0.05f, point.Size);
        Vector3 bx, by, bz, origin;
        float scale;
        Template t;
        switch (look.Show)
        {
            case FruitShow.Flower:
            {
                // Faces out and a little up, as blossom does; a closed bud is smaller.
                t = TemplateFor(kind, detail, FormFlower);
                Vector3 face = (outward + Vector3.up * 0.7f).normalized;
                by = -face;
                bx = Perpendicular(by, outward, turn);
                bz = Vector3.Cross(bx, by);
                origin = point.Position;
                scale = size * (0.45f + 0.55f * Mathf.Clamp01(look.Growth));
                break;
            }
            case FruitShow.Fallen:
            {
                // On its side, turned any way: its blush (or a bunch's face) up, its middle a body's height off the ground.
                t = TemplateFor(kind, detail, FormFruit);
                scale = size * Mathf.Clamp(look.Growth, 0.12f, 1f);
                float yaw = turn * Mathf.PI * 2f;
                by = new Vector3(Mathf.Cos(yaw), 0f, Mathf.Sin(yaw));
                if (t.RestsOnZ)
                {
                    bz = Vector3.up;
                    bx = Vector3.Cross(by, bz);
                }
                else
                {
                    bx = Vector3.up;
                    bz = Vector3.Cross(bx, by);
                }
                origin = look.Ground + Vector3.up * (t.Rest * scale) - by * (t.Centre * scale);
                break;
            }
            default:
            {
                t = TemplateFor(kind, detail, FormFor(kind, look.Ripeness, pick));
                by = -hang;
                bx = Perpendicular(by, outward, (turn - 0.5f) * 0.6f);
                bz = Vector3.Cross(bx, by);
                origin = point.Position;
                scale = size * Mathf.Clamp(look.Growth, 0.12f, 1f);
                break;
            }
        }
        int column = LowPolyFruitPalette.Column(look.Ripeness);
        int leafColumn = LowPolyFruitPalette.Column(Mathf.Min(look.Ripeness, 0.8f));
        for (int f = 0; f < t.TriangleCount; f++)
        {
            FruitPart part = t.Parts[f];
            if (look.Show == FruitShow.Fallen && part == FruitPart.Leaf)
                continue;
            Vector3 tn = t.Normals[f];
            Vector3 n = (bx * tn.x + by * tn.y + bz * tn.z).normalized;
            int shade = n.y > 0.45f ? 3 : n.y > -0.15f ? 2 : n.y > -0.6f ? 1 : 0;
            // Petals are thin and lit through: a shade lighter where they turn from the sky (never the darkest).
            if ((part == FruitPart.Petal || part == FruitPart.Skin && IsBloom(kind)) && shade < 2)
                shade++;
            FruitRamp ramp = look.Show == FruitShow.Flower ? FlowerRampOf(kind, part) : RampOf(kind, variety, part);
            Vector2 uv = LowPolyFruitPalette.Uv(ramp, part == FruitPart.Leaf ? leafColumn : column, shade);
            Color32 colour = LowPolyFruitPalette.Color(ramp, part == FruitPart.Leaf ? leafColumn : column, shade);
            for (int k = 0; k < 3; k++)
            {
                Vector3 c = t.Corners[f * 3 + k];
                mesh.Triangles.Add(mesh.Vertices.Count);
                mesh.Vertices.Add(origin + (bx * c.x + by * c.y + bz * c.z) * scale);
                mesh.Normals.Add(n);
                mesh.Uvs.Add(uv);
                mesh.Colors.Add(colour);
            }
        }
    }

    /// <summary>
    /// Triangles one fruit of <paramref name="kind"/> takes at <paramref name="detail"/>: the most it takes at any age (with
    /// a leaf; a bud, open or gone over) - or, with <paramref name="flower"/>, the flowers it comes from.
    /// </summary>
    public static int TrianglesPerFruit(TreeFruit kind, TreeDetail detail, bool flower = false)
    {
        if (kind == TreeFruit.None)
            return 0;
        if (flower)
            return TemplateFor(kind, detail, FormFlower).TriangleCount;
        int most = TemplateFor(kind, detail, LeafChance(kind) > 0f ? FormFruitWithLeaf : FormFruit).TriangleCount;
        int stages = Stages(kind);
        if (stages > 1)
            most = Mathf.Max(most, TemplateFor(kind, detail, FormYoung).TriangleCount);
        if (stages > 2)
            most = Mathf.Max(most, TemplateFor(kind, detail, FormOld).TriangleCount);
        return most;
    }

    /// <summary>The ramp a part of a flower takes its colour from (the blossom a tree or a plant opens before its fruit).</summary>
    private static FruitRamp FlowerRampOf(TreeFruit kind, FruitPart part)
    {
        switch (part)
        {
            case FruitPart.Heart: return FruitRamp.FlowerHeart;
            case FruitPart.Stem: return FruitRamp.Stem;
            case FruitPart.Leaf: return FruitRamp.Leaf;
            case FruitPart.Calyx: return FruitRamp.Calyx;
            default: return PetalOf(kind);
        }
    }

    /// <summary>
    /// How far below its stalk's top a full-size fruit's middle hangs, and how far its body reaches round that middle
    /// (in metres, at a spot's size 1): where to look for it, how far it is from a player's hand.
    /// </summary>
    public static void Body(TreeFruit kind, out float drop, out float radius)
    {
        Template t = TemplateFor(kind == TreeFruit.None ? TreeFruit.Apple : kind, TreeDetail.Low, FormFruit);
        drop = -t.Centre;
        radius = t.Rest;
    }

    /// <summary>
    /// Where a fruit hanging from <paramref name="point"/> at <paramref name="growth"/> has its middle (in the tree's
    /// space): where a player reaches for it, where it starts to fall from.
    /// </summary>
    public static Vector3 FruitCentre(TreeFruit kind, TreeFruitPoint point, float growth)
    {
        Body(kind, out float drop, out _);
        Vector3 hang = point.Hang.sqrMagnitude > 1e-6f ? point.Hang.normalized : Vector3.down;
        return point.Position + hang * (drop * Mathf.Max(0.05f, point.Size) * Mathf.Clamp(growth, 0.12f, 1f));
    }

    /// <summary>A unit vector at right angles to <paramref name="axis"/>, as near <paramref name="towards"/> as it can be, then turned round the axis.</summary>
    private static Vector3 Perpendicular(Vector3 axis, Vector3 towards, float turn)
    {
        Vector3 x = towards - axis * Vector3.Dot(towards, axis);
        if (x.sqrMagnitude < 1e-6f)
            x = TreeShapes.AnyPerpendicular(axis);
        x.Normalize();
        return turn == 0f ? x : TreeShapes.Rotate(x, axis, turn).normalized;
    }

    // ------------------------------------------------------------------ the shapes

    private static Template TemplateFor(TreeFruit kind, TreeDetail detail, int form)
    {
        if (!Templates.TryGetValue((kind, detail, form), out Template t))
            Templates[(kind, detail, form)] = t = Make(kind, detail, form);
        return t;
    }

    private static Template Make(TreeFruit kind, TreeDetail detail, int form)
    {
        var t = new Template();
        var rng = new TreeRandom(TreeRandom.Hash((int)kind * 31 + 7, (int)detail, form));
        int sides = detail == TreeDetail.Low ? 5 : detail == TreeDetail.High ? 8 : 12;
        int small = detail == TreeDetail.Low ? 4 : detail == TreeDetail.High ? 5 : 7;
        if (form == FormFlower)
        {
            Flower(t, kind, detail, rng);
            Enlarge(t, FlowerEnlargement);
            return t;
        }
        if (IsProduce(kind))
        {
            MakePlant(t, kind, detail, form, rng);
            Enlarge(t, Enlargement(kind));
            return t;
        }
        bool leaf = form == FormFruitWithLeaf;
        switch (kind)
        {
            case TreeFruit.Apple:
                Single(t, rng, detail, 0.06f, 0.022f, sides, true, leaf, 0.06f, new[]
                    { V(0f, -0.82f), V(0.55f, -0.88f), V(0.95f, -0.42f), V(1f, 0.12f), V(0.82f, 0.62f), V(0.36f, 0.84f), V(0f, 0.6f) });
                break;
            case TreeFruit.Pear:
                Single(t, rng, detail, 0.052f, 0.03f, sides, true, leaf, 0.055f, new[]
                    { V(0f, -1f), V(0.62f, -1.02f), V(0.98f, -0.5f), V(0.92f, 0.12f), V(0.6f, 0.68f), V(0.36f, 1.22f), V(0f, 1.4f) }, curve: 0.01f);
                break;
            case TreeFruit.Plum:
                Single(t, rng, detail, 0.042f, 0.012f, sides, false, leaf, 0.05f, new[]
                    { V(0f, -1f), V(0.6f, -0.9f), V(0.95f, -0.35f), V(1f, 0.2f), V(0.72f, 0.78f), V(0.26f, 0.98f), V(0f, 0.9f) });
                break;
            case TreeFruit.Peach:
                Single(t, rng, detail, 0.058f, 0.008f, sides + 1, true, leaf, 0.06f, new[]
                    { V(0f, -0.9f), V(0.55f, -0.88f), V(0.95f, -0.4f), V(1f, 0.1f), V(0.85f, 0.6f), V(0.45f, 0.92f), V(0f, 0.8f) }, crease: 0.86f);
                break;
            case TreeFruit.Orange:
                Single(t, rng, detail, 0.062f, 0.012f, sides + 1, false, leaf, 0.065f, new[]
                    { V(0f, -0.96f), V(0.6f, -0.82f), V(0.95f, -0.3f), V(1f, 0.2f), V(0.82f, 0.64f), V(0.42f, 0.92f), V(0f, 0.96f) }, button: true);
                break;
            case TreeFruit.Lemon:
                Single(t, rng, detail, 0.045f, 0.012f, sides, false, leaf, 0.06f, new[]
                    { V(0f, -1.45f), V(0.3f, -1.25f), V(0.8f, -0.7f), V(1f, -0.05f), V(0.82f, 0.62f), V(0.35f, 1.12f), V(0f, 1.25f) }, button: true);
                break;
            case TreeFruit.Coconut:
                Single(t, rng, detail, 0.12f, 0f, Mathf.Max(6, sides - 1), false, false, 0f, new[]
                    { V(0f, -1.15f), V(0.55f, -1f), V(0.92f, -0.45f), V(1f, 0.1f), V(0.85f, 0.6f), V(0.4f, 0.92f), V(0f, 0.95f) }, jitter: 0.05f);
                break;
            case TreeFruit.Cherry:
                Cherries(t, rng, detail, small + 1, leaf);
                break;
            case TreeFruit.Blueberry:
                Bunch(t, rng, detail, small);
                break;
            case TreeFruit.Raspberry:
                Bramble(t, rng, detail, small + 1, 0.0175f, new[]
                    { V(0f, -1.15f), V(0.55f, -1f), V(0.9f, -0.45f), V(1f, 0.15f), V(0.85f, 0.65f), V(0.45f, 0.95f), V(0f, 0.9f) });
                break;
            case TreeFruit.Blackberry:
                Bramble(t, rng, detail, small + 1, 0.018f, new[]
                    { V(0f, -1.2f), V(0.6f, -1.05f), V(0.95f, -0.5f), V(1f, 0.15f), V(0.85f, 0.7f), V(0.4f, 0.98f), V(0f, 0.95f) });
                break;
            case TreeFruit.Redcurrant:
                Strig(t, rng, detail, small);
                break;
            default:
                Single(t, rng, detail, 0.05f, 0.015f, sides, false, false, 0f, new[]
                    { V(0f, -1f), V(0.6f, -0.85f), V(0.95f, -0.3f), V(1f, 0.2f), V(0.8f, 0.65f), V(0.4f, 0.92f), V(0f, 1f) });
                break;
        }
        Enlarge(t, Enlargement(kind));
        return t;
    }

    /// <summary>How much larger than life a fruit is drawn, so it reads among the leaves from a few steps away.</summary>
    private static float Enlargement(TreeFruit kind)
    {
        if (IsProduce(kind))
            return PlantEnlargement(kind);
        switch (kind)
        {
            case TreeFruit.Coconut: return 1.15f;
            case TreeFruit.Cherry: return 1.45f;
            case TreeFruit.Blueberry:
            case TreeFruit.Raspberry:
            case TreeFruit.Blackberry:
            case TreeFruit.Redcurrant: return 1.5f;
            default: return 1.4f;
        }
    }

    private const float FlowerEnlargement = 1.35f;

    private static void Enlarge(Template t, float k)
    {
        for (int i = 0; i < t.Corners.Count; i++)
            t.Corners[i] *= k;
        t.Rest *= k;
        t.Centre *= k;
    }

    private static Vector2 V(float r, float h) => new Vector2(r, h);

    /// <summary>
    /// A profile with fewer rings for Low detail (and for <paramref name="tiny"/> berries at High detail too): its poles
    /// and every other point between.
    /// </summary>
    private static Vector2[] Rings(Vector2[] profile, TreeDetail detail, bool tiny = false)
    {
        if (profile.Length < 7 || detail == TreeDetail.Ultra || detail == TreeDetail.High && !tiny)
            return profile;
        return new[] { profile[0], profile[2], profile[3], profile[4], profile[profile.Length - 1] };
    }

    /// <summary>
    /// One fruit: a body turned from <paramref name="profile"/> (in units of <paramref name="radius"/>, from its bottom
    /// round to its top), a stalk of <paramref name="stalk"/> metres from the origin down into its top, a blush on its
    /// out side, a leaf at the stalk, a crease down one side (a peach), a dark button round the stalk (citrus).
    /// </summary>
    private static void Single(Template t, TreeRandom rng, TreeDetail detail, float radius, float stalk, int sides, bool blush, bool leaf, float leafLength,
        Vector2[] profile, float curve = 0f, float crease = 1f, bool button = false, float jitter = 0f)
    {
        float top = profile[profile.Length - 1].y * radius;
        float centre = -(stalk + top - 0.15f * radius * (stalk > 0f ? 1f : 0f));
        if (stalk <= 0f)
            centre = -top;
        TreeShell body = TreeShapes.Revolve(new Vector3(0f, centre, 0f), Vector3.up, Scale(Rings(profile, detail), radius), sides, jitter, rng);
        if (crease < 1f)
            Crease(body, new Vector3(0f, centre, 0f), crease);
        float blushFrom = 0.3f * radius;
        t.Add(body, (a, b, c) =>
        {
            Vector3 m = (a + b + c) / 3f;
            if (blush && m.x > blushFrom)
                return FruitPart.Blush;
            return FruitPart.Skin;
        });
        if (stalk > 0f)
        {
            Vector3 end = new Vector3(curve, -stalk, 0f);
            float r = Mathf.Max(0.0035f, radius * 0.07f);
            t.Add(TreeShapes.Tube(new[] { new Vector3(0f, 0.004f, 0f), new Vector3(curve * 0.4f, -stalk * 0.5f, 0f), end }, new[] { r * 1.1f, r, r * 0.9f },
                detail == TreeDetail.Ultra ? 4 : 3, 0f, rng), FruitPart.Stem);
        }
        if (button)
        {
            // A little dark star round the stalk's foot.
            Vector3 at = new Vector3(0f, centre + top - 0.01f * radius, 0f);
            t.Add(TreeShapes.Revolve(at, Vector3.up, new[] { V(0f, -0.004f), V(radius * 0.22f, 0.002f), V(radius * 0.14f, 0.01f), V(0f, 0.012f) },
                5, 0f, rng), FruitPart.Calyx);
        }
        if (leaf)
            Leaf(t, new Vector3(0f, -0.004f, 0f), (Vector3.right + Vector3.up * 0.35f + Vector3.forward * 0.2f).normalized, Vector3.up, leafLength, leafLength * 0.42f);
        t.Centre = centre;
        t.Rest = radius;
    }

    private static Vector2[] Scale(Vector2[] profile, float radius)
    {
        var scaled = new Vector2[profile.Length];
        for (int i = 0; i < profile.Length; i++)
            scaled[i] = profile[i] * radius;
        return scaled;
    }

    /// <summary>Pulls the points of one side of a turned body in towards the axis: a peach's crease.</summary>
    private static void Crease(TreeShell shell, Vector3 centre, float pull)
    {
        // The side nearest +z (any side would do: the fruit is turned on the tree).
        for (int i = 1; i < shell.Points.Count - 1; i++)
        {
            Vector3 p = shell.Points[i] - centre;
            float flat = Mathf.Sqrt(p.x * p.x + p.z * p.z);
            if (flat < 1e-4f)
                continue;
            if (p.z / flat > 0.85f)
                shell.Points[i] = centre + new Vector3(p.x * pull, p.y, p.z * pull);
        }
    }

    /// <summary>A leaf: a flat diamond with a raised middle, closed (seen from both sides), from <paramref name="at"/> along <paramref name="along"/>.</summary>
    private static void Leaf(Template t, Vector3 at, Vector3 along, Vector3 up, float length, float width, FruitPart part = FruitPart.Leaf, float thickness = 0.003f)
    {
        Vector3 side = Vector3.Cross(up, along);
        side = side.sqrMagnitude > 1e-6f ? side.normalized : TreeShapes.AnyPerpendicular(along);
        Vector3 n = Vector3.Cross(along, side).normalized;
        var shell = new TreeShell();
        int b = shell.Add(at);
        int l = shell.Add(at + along * (length * 0.42f) + side * (width * 0.5f));
        int tip = shell.Add(at + along * length);
        int r = shell.Add(at + along * (length * 0.42f) - side * (width * 0.5f));
        int u = shell.Add(at + along * (length * 0.45f) + n * thickness);
        int d = shell.Add(at + along * (length * 0.45f) - n * thickness);
        shell.Face(b, l, u);
        shell.Face(l, tip, u);
        shell.Face(tip, r, u);
        shell.Face(r, b, u);
        shell.Face(b, d, l);
        shell.Face(l, d, tip);
        shell.Face(tip, d, r);
        shell.Face(r, d, b);
        shell.FaceOutwards();
        t.Add(shell, part);
    }

    /// <summary>A pair of cherries, each on its own long stalk from the spot, splayed apart (and a leaf now and then).</summary>
    private static void Cherries(Template t, TreeRandom rng, TreeDetail detail, int sides, bool leaf)
    {
        const float radius = 0.02f;
        Vector2[] profile = Rings(new[] { V(0f, -0.95f), V(0.6f, -0.85f), V(1f, -0.25f), V(0.98f, 0.35f), V(0.62f, 0.85f), V(0.2f, 0.82f), V(0f, 0.7f) }, detail, true);
        float centre = 0f;
        for (int k = 0; k < 2; k++)
        {
            float s = k == 0 ? 1f : -1f;
            var bottom = new Vector3(0.024f * s, -0.046f + 0.004f * s, 0.006f * s);
            Vector3 c = bottom + Vector3.down * (0.7f * radius);
            t.Add(TreeShapes.Revolve(c, Vector3.up, Scale(profile, radius), sides, 0f, rng), FruitPart.Skin);
            t.Add(TreeShapes.Tube(new[] { new Vector3(0f, 0.004f, 0f), bottom + Vector3.up * 0.006f }, new[] { 0.0032f, 0.0028f },
                detail == TreeDetail.Ultra ? 4 : 3, 0f, rng), FruitPart.Stem);
            centre += c.y * 0.5f;
        }
        if (leaf)
            Leaf(t, new Vector3(0f, -0.002f, 0f), (Vector3.forward + Vector3.up * 0.3f).normalized, Vector3.up, 0.065f, 0.026f);
        t.Centre = centre;
        t.Rest = radius;
        t.RestsOnZ = true;
    }

    /// <summary>A bunch of blueberries on short stalks round a stem, each with its dark crown at the bottom.</summary>
    private static void Bunch(Template t, TreeRandom rng, TreeDetail detail, int sides)
    {
        Vector3[] spots =
        {
            new Vector3(0.0f, -0.028f, 0.004f), new Vector3(0.019f, -0.036f, -0.006f), new Vector3(-0.018f, -0.04f, -0.008f),
            new Vector3(0.006f, -0.046f, 0.018f), new Vector3(-0.008f, -0.058f, 0.004f),
        };
        float[] sizes = { 0.0145f, 0.013f, 0.0135f, 0.012f, 0.0125f };
        Vector2[] profile = Rings(new[] { V(0f, -0.8f), V(0.62f, -0.88f), V(1f, -0.28f), V(0.96f, 0.36f), V(0.6f, 0.86f), V(0.2f, 0.98f), V(0f, 0.96f) }, detail, true);
        int count = detail == TreeDetail.Low ? 4 : spots.Length;
        float centre = 0f;
        for (int i = 0; i < count; i++)
        {
            float r = sizes[i];
            Vector3 c = spots[i];
            float crown = c.y - 0.75f * r;
            t.Add(TreeShapes.Revolve(c, Vector3.up, Scale(profile, r), sides, 0.04f, rng), (a, b, d) => ((a + b + d) / 3f).y < crown ? FruitPart.Calyx : FruitPart.Skin);
            centre += c.y / count;
        }
        // The bunch's stalk, from the spot into the middle of the berries.
        t.Add(TreeShapes.Tube(new[] { new Vector3(0f, 0.004f, 0f), new Vector3(0f, -0.03f, 0.002f) }, new[] { 0.003f, 0.0026f }, 3, 0f, rng), FruitPart.Stem);
        t.Centre = centre;
        t.Rest = 0.02f;
        t.RestsOnZ = true;
    }

    /// <summary>A raspberry or blackberry: a bumpy body of little drupelets under a green star of sepals.</summary>
    private static void Bramble(Template t, TreeRandom rng, TreeDetail detail, int sides, float radius, Vector2[] profile)
    {
        float top = profile[profile.Length - 1].y * radius;
        float centre = -(0.008f + top);
        Vector2[] rings = Rings(profile, detail);
        TreeShell body = TreeShapes.Revolve(new Vector3(0f, centre, 0f), Vector3.up, Scale(rings, radius), sides, 0f, rng);
        // Every other point of every ring pushed out, the rest in: the berry's drupelets.
        int ringCount = rings.Length - 2;
        for (int i = 0; i < ringCount; i++)
            for (int k = 0; k < sides; k++)
            {
                int index = 1 + i * sides + k;
                Vector3 p = body.Points[index] - new Vector3(0f, centre, 0f);
                float push = (i + k) % 2 == 0 ? 1.12f : 0.93f;
                body.Points[index] = new Vector3(0f, centre, 0f) + new Vector3(p.x * push, p.y, p.z * push);
            }
        t.Add(body, FruitPart.Skin);
        t.Add(TreeShapes.Tube(new[] { new Vector3(0f, 0.004f, 0f), new Vector3(0f, centre + top + 0.002f, 0f) }, new[] { 0.0028f, 0.0026f }, 3, 0f, rng), FruitPart.Stem);
        // The sepals: a little star of leaves spread over the berry's top.
        int sepals = detail == TreeDetail.Low ? 4 : 5;
        for (int s = 0; s < sepals; s++)
        {
            float a = s * Mathf.PI * 2f / sepals;
            var dir = new Vector3(Mathf.Cos(a), -0.35f, Mathf.Sin(a));
            Leaf(t, new Vector3(0f, centre + top + 0.002f, 0f), dir.normalized, Vector3.up, radius * 0.9f, radius * 0.45f, FruitPart.Leaf, 0.0015f);
        }
        t.Centre = centre;
        t.Rest = radius;
    }

    /// <summary>A string of redcurrants: a thin stem hanging in a curve, berries along it getting smaller to its tip.</summary>
    private static void Strig(Template t, TreeRandom rng, TreeDetail detail, int sides)
    {
        var path = new[] { new Vector3(0f, 0.004f, 0f), new Vector3(0.006f, -0.03f, 0f), new Vector3(0.016f, -0.062f, 0.002f), new Vector3(0.03f, -0.088f, 0.004f) };
        t.Add(TreeShapes.Tube(path, new[] { 0.0025f, 0.0023f, 0.002f, 0.0018f }, 3, 0f, rng), FruitPart.Stem);
        Vector2[] profile = Rings(new[] { V(0f, -0.95f), V(0.6f, -0.82f), V(1f, -0.3f), V(1f, 0.3f), V(0.6f, 0.82f), V(0.2f, 0.95f), V(0f, 0.96f) }, detail, true);
        int berries = detail == TreeDetail.Low ? 4 : 6;
        float centre = 0f, rest = 0f;
        for (int i = 0; i < berries; i++)
        {
            float u = (i + 0.6f) / berries;
            Vector3 along = Bezier(path, u);
            float r = Mathf.Lerp(0.011f, 0.0078f, u);
            float s = i % 2 == 0 ? 1f : -1f;
            Vector3 c = along + new Vector3(-0.004f, -0.002f, 0.009f * s) + new Vector3(0.006f, 0f, 0f) * s;
            t.Add(TreeShapes.Revolve(c, Vector3.up, Scale(profile, r), sides, 0f, rng), FruitPart.Skin);
            centre += c.y / berries;
            // Lying down (z up), the berries on the low side touch the ground.
            rest = Mathf.Max(rest, r - c.z);
        }
        t.Centre = centre;
        t.Rest = rest;
        t.RestsOnZ = true;
    }

    private static Vector3 Bezier(Vector3[] path, float u)
    {
        float f = Mathf.Clamp01(u) * (path.Length - 1);
        int i = Mathf.Min(path.Length - 2, (int)f);
        return Vector3.Lerp(path[i], path[i + 1], f - i);
    }

    /// <summary>A flower: five petals round a raised middle, facing down the y axis (turned to face out on the tree).</summary>
    private static void Flower(Template t, TreeFruit kind, TreeDetail detail, TreeRandom rng)
    {
        float petal = IsProduce(kind) ? PlantPetal(kind) : kind == TreeFruit.Coconut ? 0.022f : kind == TreeFruit.Redcurrant ? 0.008f :
            kind == TreeFruit.Blueberry || kind == TreeFruit.Raspberry || kind == TreeFruit.Blackberry ? 0.013f :
            kind == TreeFruit.Cherry ? 0.017f : 0.021f;
        int petals = 5;
        float heart = petal * 0.28f;
        // The middle: a low dome on the face.
        t.Add(TreeShapes.Revolve(Vector3.zero, Vector3.down, new[] { V(0f, -heart * 0.4f), V(heart, 0f), V(heart * 0.7f, heart * 0.5f), V(0f, heart * 0.7f) },
            detail == TreeDetail.Low ? 4 : 5, 0f, rng), FruitPart.Heart);
        float twist = rng.Range(0f, Mathf.PI * 2f);
        for (int p = 0; p < petals; p++)
        {
            float a = twist + p * Mathf.PI * 2f / petals;
            var out_ = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            // Cupped a little: the petals' tips curve forward, the way the flower faces.
            Vector3 along = (out_ - Vector3.up * 0.25f).normalized;
            Leaf(t, out_ * (heart * 0.4f), along, Vector3.down, petal, petal * 0.78f, FruitPart.Petal, 0.0012f);
        }
        t.Centre = 0f;
        t.Rest = heart;
    }
}
