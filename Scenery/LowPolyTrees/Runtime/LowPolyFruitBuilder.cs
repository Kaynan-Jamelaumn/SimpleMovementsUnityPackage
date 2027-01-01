using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The fruit of one tree as a single mesh, coloured from the fruit palette (<see cref="LowPolyFruitPalette"/>). The bodies of
/// tree and bush fruit are smooth (their faces share points, which have normals of their own); stalks, leaves, flowers and the
/// produce of the small plants are flat shaded (three vertices a triangle, each with its face's normal). The lists are kept
/// and refilled, so building it again as the fruit grows makes no garbage.
/// </summary>
public sealed class LowPolyFruitMesh
{
    public readonly List<Vector3> Vertices = new List<Vector3>();
    public readonly List<Vector3> Normals = new List<Vector3>();
    public readonly List<Vector2> Uvs = new List<Vector2>();
    /// <summary>The colours of the palette. Their alpha says what mirrors the sun: <see cref="Skin"/>, <see cref="CutSkin"/>; 0: stalk and leaves.</summary>
    public readonly List<Color32> Colors = new List<Color32>();
    public readonly List<int> Triangles = new List<int>();

    /// <summary>In the alpha of a colour: the skin of a fruit, and one cut like a gem (its facets flat, its normals smooth).</summary>
    public const byte Skin = 255, CutSkin = 178;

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
/// cherries in pairs, plums, peaches, oranges, lemons, coconuts, bunches of blueberries, trusses of raspberries and
/// blackberries and strings of redcurrants - and the flowers they come from. Each fruit hangs from its spot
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
        // Flat facets: three corners each, one normal, one part.
        public readonly List<Vector3> Corners = new List<Vector3>();
        public readonly List<Vector3> Normals = new List<Vector3>();
        public readonly List<FruitPart> Parts = new List<FruitPart>();
        // A fruit cut like a gem: the smooth normals of its flat facets' corners, too, for the line round it (null: none).
        public Vector3[] CornerNormals;
        // The smooth skin: points shared by the faces round them. Paint: how much riper than the fruit a point looks (x), and
        // where it lies between the skin's sun side (0) and its shade side (1) (y).
        public readonly List<Vector3> Points = new List<Vector3>();
        public readonly List<Vector3> PointNormals = new List<Vector3>();
        public readonly List<Vector2> Paint = new List<Vector2>();
        public readonly List<int> Faces = new List<int>();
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

        public int TriangleCount => Parts.Count + Faces.Count / 3;

        /// <summary>Works out the smooth normals of the skin's flat facets: the mean of the facets that meet at a corner.</summary>
        public void CutLikeAGem()
        {
            var met = new Dictionary<Vector3Int, Vector3>();
            Vector3Int Key(Vector3 p) => new Vector3Int(Mathf.RoundToInt(p.x * 50000f), Mathf.RoundToInt(p.y * 50000f), Mathf.RoundToInt(p.z * 50000f));
            for (int i = 0; i < Corners.Count; i++)
                if (Parts[i / 3] == FruitPart.Skin)
                    met[Key(Corners[i])] = (met.TryGetValue(Key(Corners[i]), out Vector3 sum) ? sum : Vector3.zero) + Normals[i / 3];
            CornerNormals = new Vector3[Corners.Count];
            for (int i = 0; i < Corners.Count; i++)
            {
                Vector3 n = Parts[i / 3] == FruitPart.Skin ? met[Key(Corners[i])] : Normals[i / 3];
                float length = Mathf.Sqrt(n.sqrMagnitude);
                CornerNormals[i] = length > 1e-4f ? n / length : Normals[i / 3];
            }
        }

        // The skin painted in each colour and ripeness it was asked for: the same for every fruit of a kind that is as ripe.
        private readonly Dictionary<int, (Vector2[] uvs, Color32[] colours)> painted = new Dictionary<int, (Vector2[], Color32[])>();

        public void Painted(FruitRamp skin, int column, out Vector2[] uvs, out Color32[] colours)
        {
            int key = (int)skin * LowPolyFruitPalette.Columns + column;
            lock (painted)
            {
                if (!painted.TryGetValue(key, out (Vector2[] uvs, Color32[] colours) p))
                {
                    p = (new Vector2[Paint.Count], new Color32[Paint.Count]);
                    for (int i = 0; i < Paint.Count; i++)
                    {
                        float at = Mathf.Clamp(column + Paint[i].x * (LowPolyFruitPalette.Columns - 1), 0f, LowPolyFruitPalette.Columns - 1);
                        p.uvs[i] = LowPolyFruitPalette.Uv(skin, at, Paint[i].y);
                        p.colours[i] = LowPolyFruitPalette.Color(skin, at, Paint[i].y);
                    }
                    painted[key] = p;
                }
                uvs = p.uvs;
                colours = p.colours;
            }
        }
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
        switch (kind)
        {
            case TreeFruit.Apple: return variety == 1 ? FruitRamp.SkinAppleGreen : variety == 2 ? FruitRamp.SkinAppleGolden : FruitRamp.SkinAppleRed;
            case TreeFruit.Pear: return FruitRamp.SkinPear;
            case TreeFruit.Cherry: return FruitRamp.SkinCherry;
            case TreeFruit.Plum: return FruitRamp.SkinPlum;
            case TreeFruit.Peach: return FruitRamp.SkinPeach;
            case TreeFruit.Orange: return FruitRamp.SkinOrange;
            case TreeFruit.Lemon: return FruitRamp.SkinLemon;
            case TreeFruit.Coconut: return FruitRamp.SkinCoconut;
            case TreeFruit.Blueberry: return FruitRamp.SkinBlueberry;
            case TreeFruit.Raspberry: return FruitRamp.SkinRaspberry;
            case TreeFruit.Blackberry: return FruitRamp.SkinBlackberry;
            case TreeFruit.Redcurrant: return FruitRamp.SkinRedcurrant;
            default: return FruitRamp.SkinAppleRed;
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
            case TreeFruit.Orange:
            case TreeFruit.Lemon:
            case TreeFruit.Peach: return 0.65f;
            case TreeFruit.Coconut: return 0f;
            default: return 0.55f;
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
            case TreeFruit.Cherry: return 0.082f;
            case TreeFruit.Plum: return 0.085f;
            case TreeFruit.Peach: return 0.112f;
            case TreeFruit.Orange: return 0.122f;
            case TreeFruit.Lemon: return 0.09f;
            case TreeFruit.Coconut: return 0.23f;
            case TreeFruit.Blueberry: return 0.068f;
            case TreeFruit.Raspberry: return 0.07f;
            case TreeFruit.Blackberry: return 0.072f;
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
        Place(mesh, t, kind, variety, bx, by, bz, origin, scale, look.Ripeness, look.Show);
    }

    /// <summary>Adds a shape to <paramref name="mesh"/>: its axes, where its stalk's top is, how large, how ripe.</summary>
    private static void Place(LowPolyFruitMesh mesh, Template t, TreeFruit kind, int variety, Vector3 bx, Vector3 by, Vector3 bz, Vector3 origin, float scale,
        float ripeness, FruitShow show)
    {
        int column = LowPolyFruitPalette.Column(ripeness);
        int leafColumn = LowPolyFruitPalette.Column(Mathf.Min(ripeness, 0.8f));
        // (Written out: this runs for every corner of every fruit in sight.)
        float xx = bx.x * scale, xy = bx.y * scale, xz = bx.z * scale, yx = by.x * scale, yy = by.y * scale, yz = by.z * scale, zx = bz.x * scale, zy = bz.y * scale, zz = bz.z * scale;
        for (int f = 0; f < t.Parts.Count; f++)
        {
            FruitPart part = t.Parts[f];
            if (show == FruitShow.Fallen && part == FruitPart.Leaf)
                continue;
            Vector3 tn = t.Normals[f];
            var n = new Vector3(bx.x * tn.x + by.x * tn.y + bz.x * tn.z, bx.y * tn.x + by.y * tn.y + bz.y * tn.z, bx.z * tn.x + by.z * tn.y + bz.z * tn.z);
            int shade = n.y > 0.45f ? 3 : n.y > -0.15f ? 2 : n.y > -0.6f ? 1 : 0;
            // Petals are thin and lit through: a shade lighter where they turn from the sky (never the darkest).
            if ((part == FruitPart.Petal || part == FruitPart.Skin && IsBloom(kind)) && shade < 2)
                shade++;
            FruitRamp ramp = show == FruitShow.Flower ? FlowerRampOf(kind, part) : RampOf(kind, variety, part);
            Vector2 uv = LowPolyFruitPalette.Uv(ramp, part == FruitPart.Leaf ? leafColumn : column, shade);
            Color32 colour = LowPolyFruitPalette.Color(ramp, part == FruitPart.Leaf ? leafColumn : column, shade);
            // (Comic fruit: only the skin mirrors the sun.)
            bool cut = t.CornerNormals != null && part == FruitPart.Skin;
            colour.a = cut ? LowPolyFruitMesh.CutSkin : part == FruitPart.Skin ? LowPolyFruitMesh.Skin : (byte)0;
            for (int k = 0; k < 3; k++)
            {
                Vector3 c = t.Corners[f * 3 + k];
                mesh.Triangles.Add(mesh.Vertices.Count);
                mesh.Vertices.Add(new Vector3(origin.x + xx * c.x + yx * c.y + zx * c.z, origin.y + xy * c.x + yy * c.y + zy * c.z, origin.z + xz * c.x + yz * c.y + zz * c.z));
                if (cut)
                {
                    Vector3 cn = t.CornerNormals[f * 3 + k];
                    mesh.Normals.Add(new Vector3(bx.x * cn.x + by.x * cn.y + bz.x * cn.z, bx.y * cn.x + by.y * cn.y + bz.y * cn.z, bx.z * cn.x + by.z * cn.y + bz.z * cn.z));
                }
                else
                    mesh.Normals.Add(n);
                mesh.Uvs.Add(uv);
                mesh.Colors.Add(colour);
            }
        }
        if (t.Faces.Count == 0)
            return;
        int first = mesh.Vertices.Count;
        t.Painted(RampOf(kind, variety, FruitPart.Skin), column, out Vector2[] uvs, out Color32[] colours);
        for (int i = 0; i < uvs.Length; i++)
        {
            Vector3 c = t.Points[i], tn = t.PointNormals[i];
            mesh.Vertices.Add(new Vector3(origin.x + xx * c.x + yx * c.y + zx * c.z, origin.y + xy * c.x + yy * c.y + zy * c.z, origin.z + xz * c.x + yz * c.y + zz * c.z));
            mesh.Normals.Add(new Vector3(bx.x * tn.x + by.x * tn.y + bz.x * tn.z, bx.y * tn.x + by.y * tn.y + bz.y * tn.z, bx.z * tn.x + by.z * tn.y + bz.z * tn.z));
        }
        mesh.Uvs.AddRange(uvs);
        mesh.Colors.AddRange(colours);
        for (int i = 0; i < t.Faces.Count; i++)
            mesh.Triangles.Add(first + t.Faces[i]);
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
        // (Trees are built on several threads at once, and ask how large their fruit is.)
        lock (Templates)
        {
            if (!Templates.TryGetValue((kind, detail, form), out Template t))
                Templates[(kind, detail, form)] = t = Make(kind, detail, form);
            return t;
        }
    }

    private static Template Make(TreeFruit kind, TreeDetail detail, int form)
    {
        var t = new Template();
        var rng = new TreeRandom(TreeRandom.Hash((int)kind * 31 + 7, (int)detail, form));
        if (form == FormFlower)
        {
            Flower(t, kind, detail, rng);
            Enlarge(t, FlowerEnlargement);
            return t;
        }
        if (IsTreeFruit(kind))
            MakeTreeFruit(t, kind, detail, form == FormFruitWithLeaf, rng);
        else
            MakePlant(t, kind, detail, form, rng);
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
            case TreeFruit.Coconut: return 1.2f;
            case TreeFruit.Cherry: return 2.1f;
            case TreeFruit.Blueberry:
            case TreeFruit.Raspberry:
            case TreeFruit.Blackberry:
            case TreeFruit.Redcurrant: return 1.6f;
            default: return 1.52f;
        }
    }

    private const float FlowerEnlargement = 1.35f;

    private static void Enlarge(Template t, float k)
    {
        for (int i = 0; i < t.Corners.Count; i++)
            t.Corners[i] *= k;
        for (int i = 0; i < t.Points.Count; i++)
            t.Points[i] *= k;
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

    private static Vector2[] Scale(Vector2[] profile, float radius)
    {
        var scaled = new Vector2[profile.Length];
        for (int i = 0; i < profile.Length; i++)
            scaled[i] = profile[i] * radius;
        return scaled;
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
