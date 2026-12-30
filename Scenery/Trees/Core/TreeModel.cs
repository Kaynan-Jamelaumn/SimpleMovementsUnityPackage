using System;
using System.Collections.Generic;

/// <summary>What a part of a tree is: it decides what bends, what flutters and what falls.</summary>
public enum TreeRole
{
    /// <summary>Found out from the model.</summary>
    Auto,
    Wood,
    Leaves
}

/// <summary>A tree as its prefab has it, in the space of the tree's foot: vertices, and triangles per material.</summary>
public sealed class TreeSource
{
    /// <summary>x, y, z per vertex.</summary>
    public float[] Positions = Array.Empty<float>();
    /// <summary>x, y, z per vertex, or null: they are worked out.</summary>
    public float[] Normals;
    /// <summary>u, v per vertex, or null.</summary>
    public float[] Uvs;
    /// <summary>x, y, z, sign per vertex, or null.</summary>
    public float[] Tangents;
    /// <summary>
    /// Three numbers per vertex, or null: a colour on top of the material's (<see cref="TreeTint"/>), for what the tree's own
    /// shader did with its colours and the tree material cannot.
    /// </summary>
    public byte[] Colours;
    public Part[] Parts = Array.Empty<Part>();

    /// <summary>Everything with one material.</summary>
    public sealed class Part
    {
        public int[] Triangles = Array.Empty<int>();
        public TreeRole Role;
        /// <summary>Has no holes (no alpha cut out): closed shapes of it hide what is inside them.</summary>
        public bool Opaque;
        /// <summary>Which triangles have no hole in them, in a part that has some; null: unknown.</summary>
        public bool[] Solid;
        /// <summary>Which triangles are wood, where somebody knows; else null.</summary>
        public bool[] Wood;
    }

    public int VertexCount => Positions.Length / 3;
}

/// <summary>One level of detail of a tree, ready for a mesh.</summary>
public sealed class TreeLevel
{
    public float[] Positions, Normals, Uvs;
    /// <summary>Null when the source has none.</summary>
    public float[] Tangents;
    /// <summary>
    /// Four numbers per vertex for the wind (see SimpleMovementsTree.hlsl): how much it flutters (0: wood), a number of its
    /// leaf or clump, how far out on the branches it is, how high up the tree.
    /// </summary>
    public byte[] Wind;
    /// <summary>See <see cref="TreeSource.Colours"/>; null when the source has none.</summary>
    public byte[] Colours;
    /// <summary>One list per part of the source.</summary>
    public int[][] Triangles;
    public int VertexCount => Positions.Length / 3;
    public int TriangleCount { get; internal set; }
    /// <summary>
    /// Effective metres (see <see cref="GrassMath"/>) at which the next level takes over, for a tree of its own size: one
    /// twice as large keeps it twice as far. The last level: never.
    /// </summary>
    public float HandOver { get; internal set; } = GrassMath.Never;
}

/// <summary>A straight piece of trunk, for a capsule collider.</summary>
public struct TreeTrunk
{
    public bool Found;
    public float BottomX, BottomY, BottomZ, TopX, TopY, TopZ, Radius;
}

/// <summary>A place in the crown a leaf can fall from.</summary>
public struct TreeLeafPoint
{
    public float X, Y, Z, U, V;
    /// <summary>A vertex of the source there.</summary>
    public int Vertex;
    /// <summary>The part (material) of the leaf there.</summary>
    public int Part;
}

/// <summary>
/// Makes the package's tree out of any tree model: the same look with less to draw, and with what the wind needs to know.
/// <list type="bullet">
/// <item>Finds out what is wood and what is leaves.</item>
/// <item>Takes out the triangles nobody can see, inside the closed clumps of low poly crowns: often half of them.</item>
/// <item>Builds simpler levels: clumps and wood lose triangles where the shape changes least, single leaves and leaf cards
/// become fewer and larger. The crown of every level covers as much of the sky as the original's.</item>
/// <item>Tells every vertex how it moves (<see cref="TreeLevel.Wind"/>).</item>
/// </list>
/// Pure C# (no UnityEngine types), unit-tested outside Unity (see TreeModelTests).
/// </summary>
public sealed class TreeModel
{
    public sealed class Options
    {
        /// <summary>Most levels of detail.</summary>
        public int Levels = 5;
        /// <summary>Triangles of the last one.</summary>
        public int LastTriangles = 340;
        /// <summary>Take out what is inside closed clumps.</summary>
        public bool TakeOutHidden = true;
    }

    /// <summary>
    /// How large a tree is on the screen when a level takes over, in pixels per root of its triangles: at 3 the triangles
    /// are some four pixels wide then, too small to see one go.
    /// </summary>
    public const float PixelsPerRoot = 3f;
    /// <summary>Most triangles of a piece that counts as one leaf, or one card of leaves.</summary>
    public const int LeafTriangles = 16;
    /// <summary>The flutter of a leaf's own foot: more than nothing, by which the shader tells leaves from wood.</summary>
    public const float LeastFlutter = 0.11f;
    /// <summary>Most places kept for falling leaves.</summary>
    public const int LeafPoints = 48;

    /// <summary>Why nothing can be made of it, or null.</summary>
    public string Problem { get; private set; }
    public bool Ok => Problem == null;
    public TreeLevel[] Levels { get; private set; } = Array.Empty<TreeLevel>();
    public int SourceTriangles { get; private set; }
    /// <summary>Triangles of the source nobody can see, which no level has.</summary>
    public int HiddenTriangles { get; private set; }
    /// <summary>The box around it.</summary>
    public float MinX { get; private set; }
    public float MinY { get; private set; }
    public float MinZ { get; private set; }
    public float MaxX { get; private set; }
    public float MaxY { get; private set; }
    public float MaxZ { get; private set; }
    /// <summary>Metres from its foot to its top.</summary>
    public float Height { get; private set; }
    /// <summary>How large it looks: between its height and its width, metres.</summary>
    public float Size { get; private set; }
    /// <summary>The crown: how high it begins and how far it reaches from its middle. 0 without leaves.</summary>
    public float CrownBottom { get; private set; }
    public float CrownRadius { get; private set; }
    public int LeafTriangleCount { get; private set; }
    public TreeTrunk Trunk { get; private set; }
    /// <summary>Places in the crown, spread evenly.</summary>
    public TreeLeafPoint[] Leaves { get; private set; } = Array.Empty<TreeLeafPoint>();

    private readonly TreeSource source;
    private readonly Options options;
    private TreePieces pieces;
    private byte[] wind;
    private float centreX, centreZ, reach;
    private Style[] styles;

    /// <summary>How a part is shaded, which decides which of its vertices may become one.</summary>
    private struct Style
    {
        /// <summary>Every triangle has its own direction (low poly), and its own flat colour from a palette.</summary>
        public bool Flat, FlatColour;
        /// <summary>The vertex each vertex stands for: equal ones share a number.</summary>
        public int[] Same;
    }

    private TreeModel(TreeSource source, Options options)
    {
        this.source = source;
        this.options = options;
    }

    public static TreeModel Build(TreeSource source, Options options = null)
    {
        var model = new TreeModel(source, options ?? new Options());
        model.Problem = Check(source);
        if (model.Ok) model.Make();
        return model;
    }

    private static string Check(TreeSource source)
    {
        if (source == null || source.VertexCount == 0) return "it has no mesh.";
        int triangles = 0;
        foreach (float v in source.Positions)
            if (float.IsNaN(v) || float.IsInfinity(v)) return "its mesh has a vertex that is nowhere.";
        foreach (TreeSource.Part part in source.Parts)
        {
            foreach (int i in part.Triangles)
                if ((uint)i >= (uint)source.VertexCount) return "its mesh is broken (a triangle without a vertex).";
            triangles += part.Triangles.Length / 3;
        }
        return triangles == 0 ? "its mesh has no triangles." : null;
    }

    // ================================================================== the whole way

    private void Make()
    {
        foreach (TreeSource.Part part in source.Parts) SourceTriangles += part.Triangles.Length / 3;
        Measure();
        if (!(Height > 1e-3f))
        {
            Problem = "it has no height.";
            return;
        }
        if (source.Normals == null || source.Normals.Length != source.Positions.Length) source.Normals = SmoothNormals();
        pieces = new TreePieces(source, MinY, Height);
        Trunk = pieces.FindTrunk(out float middleX, out float middleZ);
        centreX = middleX;
        centreZ = middleZ;
        MeasureCrown();
        GiveWind();
        styles = new Style[source.Parts.Length];
        for (int p = 0; p < styles.Length; p++) styles[p] = StyleOf(source.Parts[p]);
        if (options.TakeOutHidden) HiddenTriangles = pieces.Hide(Height * 0.012f);
        pieces.Look();
        BuildLevels();
        FindLeafPoints();
    }

    private void Measure()
    {
        MinX = MinY = MinZ = float.PositiveInfinity;
        MaxX = MaxY = MaxZ = float.NegativeInfinity;
        foreach (TreeSource.Part part in source.Parts)
            foreach (int i in part.Triangles)
            {
                float x = source.Positions[i * 3], y = source.Positions[i * 3 + 1], z = source.Positions[i * 3 + 2];
                MinX = Math.Min(MinX, x);
                MaxX = Math.Max(MaxX, x);
                MinY = Math.Min(MinY, y);
                MaxY = Math.Max(MaxY, y);
                MinZ = Math.Min(MinZ, z);
                MaxZ = Math.Max(MaxZ, z);
            }
        Height = MaxY - Math.Min(0f, MinY);
        // Its foot is its pivot; roots may lie below. A model that hangs over its pivot begins at its lowest point.
        if (MinY > 0.25f * MaxY) Height = MaxY - MinY;
        Size = (float)Math.Sqrt(Math.Max(1e-6f, Height * Math.Max(MaxX - MinX, MaxZ - MinZ)));
    }

    private void MeasureCrown()
    {
        float low = float.PositiveInfinity;
        foreach (TreePieces.Piece piece in pieces.All)
        {
            float own = 0f;
            foreach (int t in piece.Triangles)
                for (int k = 0; k < 3; k++) own = Math.Max(own, Away(pieces.Corner(piece.Part, t, k)));
            reach = Math.Max(reach, own);
            if (!piece.Leaves) continue;
            LeafTriangleCount += piece.Triangles.Length;
            low = Math.Min(low, piece.MinY);
            CrownRadius = Math.Max(CrownRadius, own);
        }
        CrownBottom = LeafTriangleCount > 0 ? Math.Max(0f, low) : 0f;
    }

    /// <summary>How far a vertex is from the line the trunk stands on.</summary>
    private float Away(int v)
    {
        float x = source.Positions[v * 3] - centreX, z = source.Positions[v * 3 + 2] - centreZ;
        return (float)Math.Sqrt(x * x + z * z);
    }

    // ================================================================== wind

    private void GiveWind()
    {
        wind = new byte[source.VertexCount * 4];
        float foot = MaxY - Height;
        for (int v = 0; v < source.VertexCount; v++)
        {
            wind[v * 4 + 2] = Byte(GrassMath.SmoothStep(0.06f, 1f, Away(v) / Math.Max(1e-3f, reach)));
            wind[v * 4 + 3] = Byte((source.Positions[v * 3 + 1] - foot) / Height);
        }
        float[] wood = pieces.WoodPoints(1500);
        for (int i = 0; i < pieces.All.Count; i++)
        {
            TreePieces.Piece piece = pieces.All[i];
            if (!piece.Leaves) continue;
            uint seed = GrassScatter.Hash((uint)i, 71u, 9u);
            byte number = Byte(GrassScatter.Next(ref seed));
            // A leaf or card hangs by the corner that is nearest to the wood; a clump of leaves moves as a whole.
            bool clump = piece.Triangles.Length > LeafTriangles || wood.Length == 0;
            float footX = 0f, footY = 0f, footZ = 0f, far = 0f;
            if (!clump) NearestCorner(piece, wood, out footX, out footY, out footZ, out far);
            foreach (int t in piece.Triangles)
                for (int k = 0; k < 3; k++)
                {
                    int v = pieces.Corner(piece.Part, t, k);
                    float share = 1f;
                    if (!clump && far > 1e-5f)
                    {
                        float x = source.Positions[v * 3] - footX, y = source.Positions[v * 3 + 1] - footY, z = source.Positions[v * 3 + 2] - footZ;
                        share = (float)Math.Sqrt(x * x + y * y + z * z) / far;
                    }
                    wind[v * 4] = Byte(LeastFlutter + (1f - LeastFlutter) * share);
                    wind[v * 4 + 1] = number;
                }
        }
    }

    private void NearestCorner(TreePieces.Piece piece, float[] wood, out float x, out float y, out float z, out float far)
    {
        // The point of the wood nearest to the leaf, then the corner nearest to that.
        float best = float.PositiveInfinity, wx = 0f, wy = 0f, wz = 0f;
        for (int i = 0; i < wood.Length; i += 3)
        {
            float dx = wood[i] - piece.X, dy = wood[i + 1] - piece.Y, dz = wood[i + 2] - piece.Z, d = dx * dx + dy * dy + dz * dz;
            if (d >= best) continue;
            best = d;
            wx = wood[i];
            wy = wood[i + 1];
            wz = wood[i + 2];
        }
        x = piece.X;
        y = piece.Y;
        z = piece.Z;
        best = float.PositiveInfinity;
        foreach (int t in piece.Triangles)
            for (int k = 0; k < 3; k++)
            {
                int v = pieces.Corner(piece.Part, t, k) * 3;
                float dx = source.Positions[v] - wx, dy = source.Positions[v + 1] - wy, dz = source.Positions[v + 2] - wz, d = dx * dx + dy * dy + dz * dz;
                if (d >= best) continue;
                best = d;
                x = source.Positions[v];
                y = source.Positions[v + 1];
                z = source.Positions[v + 2];
            }
        far = 0f;
        foreach (int t in piece.Triangles)
            for (int k = 0; k < 3; k++)
            {
                int v = pieces.Corner(piece.Part, t, k) * 3;
                float dx = source.Positions[v] - x, dy = source.Positions[v + 1] - y, dz = source.Positions[v + 2] - z;
                far = Math.Max(far, (float)Math.Sqrt(dx * dx + dy * dy + dz * dz));
            }
    }

    private static byte Byte(float share) => (byte)Math.Round(255f * GrassMath.Saturate(share));

    // ================================================================== levels

    private void BuildLevels()
    {
        var levels = new List<TreeLevel> { WholeLevel() };
        int first = Math.Max(1, levels[0].TriangleCount);
        // Small trees go further down: a quarter of little is still little.
        double last = Math.Min(options.LastTriangles, Math.Max(150, first / 4));
        double steps = Math.Log(first / last) / Math.Log(2.6);
        int count = Math.Max(1, Math.Min(options.Levels, 1 + (int)Math.Round(steps + 0.25))); // rather one more than a large step
        double ratio = count > 1 ? Math.Pow(last / first, 1.0 / (count - 1)) : 1.0;
        TreeOutline whole = count > 1 ? TreeOutline.Of(levels[0], MinX, MinY, MinZ, MaxX, MaxY, MaxZ) : null;
        for (int l = 1; l < count; l++)
        {
            TreeLevel level = SimplerLevel((int)Math.Round(first * Math.Pow(ratio, l)), whole);
            // Worth another mesh only where there is something to win.
            if (level == null || level.TriangleCount > levels[levels.Count - 1].TriangleCount * 0.75f) continue;
            levels.Add(level);
        }
        for (int l = 0; l + 1 < levels.Count; l++)
            levels[l].HandOver = Size * GrassMath.ReferenceFocal / (PixelsPerRoot * (float)Math.Sqrt(levels[l + 1].TriangleCount));
        Levels = levels.ToArray();
    }

    /// <summary>The first level: every triangle that can be seen, exactly as modelled.</summary>
    private TreeLevel WholeLevel()
    {
        var writer = new Writer(this);
        foreach (TreePieces.Piece piece in pieces.All)
            for (int i = 0; i < piece.Triangles.Length; i++)
            {
                if (piece.Hidden != null && piece.Hidden[i]) continue;
                int t = piece.Triangles[i];
                writer.Triangle(piece.Part, pieces.Corner(piece.Part, t, 0), pieces.Corner(piece.Part, t, 1), pieces.Corner(piece.Part, t, 2), 0f, 0f, 0f, 1f);
            }
        return writer.Finish();
    }

    /// <summary>A level with about this many triangles whose crown covers as much as the whole tree's.</summary>
    private TreeLevel SimplerLevel(int target, TreeOutline whole)
    {
        // ---------------------------------------------------------------- how much of what
        int leafTriangles = 0, shellTriangles = 0;
        var cards = new List<TreePieces.Piece>();
        var shells = new List<TreePieces.Piece>();
        foreach (TreePieces.Piece piece in pieces.All)
        {
            int seen = piece.Seen;
            if (seen == 0) continue;
            if (piece.IsLeaf) cards.Add(piece);
            else shells.Add(piece);
            if (piece.IsLeaf) leafTriangles += seen;
            else shellTriangles += seen;
        }
        double share = target / (double)Math.Max(1, leafTriangles + shellTriangles);
        int cardTarget = (int)Math.Round(leafTriangles * share), shellTarget = Math.Max(Math.Min(24, shellTriangles), (int)Math.Round(shellTriangles * share));

        // ---------------------------------------------------------------- wood and clumps
        // Clumps of a handful of triangles are no clumps any more: rather fewer of them. The ones that show most stay.
        shells.Sort((a, b) => a.Leaves != b.Leaves ? (a.Leaves ? 1 : -1) : b.SeenArea.CompareTo(a.SeenArea));
        const int least = 8;
        int stay = Math.Max(1, shellTarget / least), woodStay = 0;
        foreach (TreePieces.Piece piece in shells)
            if (!piece.Leaves) woodStay++;
        bool crown = woodStay < shells.Count;
        // Of the wood only twigs go: without its trunk and boughs a crown hangs in the air.
        if (crown) woodStay = Boughs(shells, woodStay);
        else woodStay = Math.Min(woodStay, stay);
        var kept = new List<TreePieces.Piece>();
        int wooden = 0, clumps = 0;
        foreach (TreePieces.Piece piece in shells)
            if (piece.Leaves ? clumps++ < Math.Max(1, stay - Math.Min(woodStay, stay / 4)) : wooden++ < woodStay) kept.Add(piece);
        int woodSeen = 0, clumpSeen = 0;
        foreach (TreePieces.Piece piece in kept)
            if (piece.Leaves) clumpSeen += piece.Seen;
            else woodSeen += piece.Seen;
        // Wood is few triangles that show much: it gets its share, and never too few for its shape.
        int woodTarget = (int)Math.Round(woodSeen * share);
        if (crown) woodTarget = Math.Min(woodSeen, Math.Max(woodTarget, Math.Max(48, target / 5)));
        else woodTarget = shellTarget;
        Simplified simple = Simplify(kept, woodTarget, Math.Max(Math.Min(24, clumpSeen), Math.Min(clumpSeen, shellTarget - (int)Math.Round(woodSeen * share))));

        // ---------------------------------------------------------------- leaves and cards
        List<TreePieces.Piece> left = pieces.Thin(cards, cardTarget);

        // ---------------------------------------------------------------- as full a crown as before
        TreeLevel best = Write(simple, left, 1f);
        bool anyLeaves = left.Count > 0;
        foreach (TreePieces.Piece piece in kept) anyLeaves |= piece.Leaves;
        if (!anyLeaves || whole == null) return best;
        // Leaves that are gone leave gaps; a clump of few triangles may also be fatter than it was.
        float low = 0.7f, high = 1f;
        if (Cover(best, whole) < 1f)
        {
            low = 1f;
            high = 3f;
            best = Write(simple, left, high);
            if (Cover(best, whole) < 1f) return best; // the largest there is
        }
        for (int i = 0; i < 6; i++)
        {
            float size = 0.5f * (low + high);
            TreeLevel level = Write(simple, left, size);
            if (Cover(level, whole) >= 1f)
            {
                high = size;
                best = level;
            }
            else low = size;
        }
        return best;
    }

    /// <summary>How many of the first <paramref name="wood"/> pieces (the wood, largest first) make up nearly all of it that is seen.</summary>
    private static int Boughs(List<TreePieces.Piece> shells, int wood)
    {
        double all = 0, sum = 0;
        for (int i = 0; i < wood; i++) all += shells[i].SeenArea;
        for (int i = 0; i < wood; i++)
        {
            sum += shells[i].SeenArea;
            if (sum >= 0.92 * all) return i + 1;
        }
        return wood;
    }

    private float Cover(TreeLevel level, TreeOutline whole) => TreeOutline.Of(level, MinX, MinY, MinZ, MaxX, MaxY, MaxZ).ShareOf(whole);

    /// <summary>What the mesh simplifier left of the wood and the clumps.</summary>
    private struct Simplified
    {
        /// <summary>Three vertices of the source per triangle, the triangle it came from, the vertex with its flat colour.</summary>
        public List<int> Corners, From, Colour;
        /// <summary>Its direction when it is flat.</summary>
        public List<float> Normal;
        public List<TreePieces.Piece> Piece;
    }

    private Simplified Simplify(List<TreePieces.Piece> kept, int woodTarget, int clumpTarget)
    {
        var to = new Simplified { Corners = new List<int>(), From = new List<int>(), Colour = new List<int>(), Normal = new List<float>(), Piece = new List<TreePieces.Piece>() };
        if (kept.Count == 0) return to;
        // One list per part, wood first and then clumps: borders between materials stay closed. Vertices that are only apart
        // because of their flat shading are one here.
        int parts = source.Parts.Length, target = woodTarget + clumpTarget;
        var lists = new List<int>[parts * 2];
        var origin = new List<int>[lists.Length];
        var pieceOf = new List<TreePieces.Piece>[lists.Length];
        int[] total = new int[2], seen = new int[2];
        foreach (TreePieces.Piece piece in kept)
        {
            int kind = piece.Leaves ? 1 : 0, at = kind * parts + piece.Part;
            List<int> list = lists[at] ??= new List<int>(), from = origin[at] ??= new List<int>();
            List<TreePieces.Piece> own = pieceOf[at] ??= new List<TreePieces.Piece>();
            foreach (int t in piece.Triangles)
            {
                for (int k = 0; k < 3; k++) list.Add(styles[piece.Part].Same[pieces.Corner(piece.Part, t, k)]);
                from.Add(t);
                own.Add(piece);
            }
            total[kind] += piece.Triangles.Length;
            seen[kind] += piece.Seen;
        }
        var input = new int[2][][];
        for (int kind = 0; kind < 2; kind++)
        {
            input[kind] = new int[parts][];
            for (int p = 0; p < parts; p++) input[kind][p] = lists[kind * parts + p]?.ToArray();
        }

        // The simplifier works on whole clumps (cut open they would have borders to keep); what is hidden goes afterwards.
        var wanted = new int[2];
        for (int kind = 0; kind < 2; kind++) wanted[kind] = (int)Math.Min(total[kind], (kind == 0 ? woodTarget : clumpTarget) * (long)total[kind] / Math.Max(1, seen[kind]));
        for (int round = 0; ; round++)
        {
            to.Corners.Clear();
            to.From.Clear();
            to.Piece.Clear();
            bool stuck = false;
            for (int kind = 0; kind < 2; kind++)
            {
                if (total[kind] == 0) continue;
                MeshSimplifier.Result done = MeshSimplifier.Simplify(source.Positions, input[kind],
                    new MeshSimplifier.Options { TargetTriangles = Math.Max(4, wanted[kind]), MaxError = 0f, BorderWeight = 2f });
                stuck |= done.TriangleCount > wanted[kind] * 1.05f;
                for (int p = 0; p < parts; p++)
                    for (int i = 0; i < done.Sources[p].Length; i++)
                    {
                        int was = done.Sources[p][i], at = kind * parts + p;
                        for (int k = 0; k < 3; k++) to.Corners.Add(done.Indices[p][i * 3 + k]);
                        to.From.Add(origin[at][was]);
                        to.Piece.Add(pieceOf[at][was]);
                    }
            }
            if (options.TakeOutHidden) TakeOutHidden(to);
            int now = to.From.Count;
            // Simpler clumps hide less, or more: once more with what was learned.
            if (round > 0 || now <= target * 1.15f && now >= target * 0.85f || now == 0 || stuck)
            {
                for (int i = 0; i < now; i++) PaintLike(to, i);
                return to;
            }
            // The clumps make up for it: the wood keeps its shape.
            int clumps = 0;
            foreach (TreePieces.Piece piece in to.Piece) clumps += piece.Leaves ? 1 : 0;
            int kind1 = clumps > 0 ? 1 : 0, had = kind1 == 1 ? clumps : now, should = kind1 == 1 ? clumpTarget : target;
            wanted[kind1] = (int)Math.Min(total[kind1], wanted[kind1] * (long)should / had);
        }
    }

    private void TakeOutHidden(Simplified of)
    {
        bool[] hidden = pieces.FindHidden(of.Corners, of.Piece, Height * 0.004f);
        if (hidden == null) return;
        int n = 0;
        for (int i = 0; i < hidden.Length; i++)
        {
            if (hidden[i]) continue;
            for (int k = 0; k < 3; k++) of.Corners[n * 3 + k] = of.Corners[i * 3 + k];
            of.From[n] = of.From[i];
            of.Piece[n++] = of.Piece[i];
        }
        of.Corners.RemoveRange(n * 3, of.Corners.Count - n * 3);
        of.From.RemoveRange(n, of.From.Count - n);
        of.Piece.RemoveRange(n, of.Piece.Count - n);
    }

    /// <summary>
    /// The colour and the direction of a larger flat triangle: the middle of what was seen around there. (The one it grew
    /// out of may have been a dark one from the inside, and a rough surface is as bright as all its sides together.)
    /// </summary>
    private void PaintLike(Simplified of, int i)
    {
        TreePieces.Piece piece = of.Piece[i];
        Style style = styles[piece.Part];
        int[] triangles = source.Parts[piece.Part].Triangles;
        int own = triangles[of.From[i] * 3];
        float[] p = source.Positions, uv = source.Uvs, n = source.Normals;
        int a = of.Corners[i * 3], b = of.Corners[i * 3 + 1], c = of.Corners[i * 3 + 2];
        TreePieces.Cross(p, a, b, c, out float nx, out float ny, out float nz);
        float size = (float)Math.Sqrt(nx * nx + ny * ny + nz * nz);
        if (style.Flat && size > 0f)
        {
            float side = pieces.FacesInwards(piece.Part) ? -1f / size : 1f / size;
            nx *= side;
            ny *= side;
            nz *= side;
            float x = (p[a * 3] + p[b * 3] + p[c * 3]) / 3f, y = (p[a * 3 + 1] + p[b * 3 + 1] + p[c * 3 + 1]) / 3f, z = (p[a * 3 + 2] + p[b * 3 + 2] + p[c * 3 + 2]) / 3f;
            double u = 0, v = 0, red = 0, green = 0, blue = 0, weight = 0, mx = 0, my = 0, mz = 0;
            for (int k = 0; k < piece.Triangles.Length; k++)
            {
                if (!(piece.Sight[k] > 0f)) continue;
                int q = triangles[piece.Triangles[k] * 3], r = triangles[piece.Triangles[k] * 3 + 1], s = triangles[piece.Triangles[k] * 3 + 2];
                float dx = (p[q * 3] + p[r * 3] + p[s * 3]) / 3f - x, dy = (p[q * 3 + 1] + p[r * 3 + 1] + p[s * 3 + 1]) / 3f - y, dz = (p[q * 3 + 2] + p[r * 3 + 2] + p[s * 3 + 2]) / 3f - z;
                float along = n[q * 3] * nx + n[q * 3 + 1] * ny + n[q * 3 + 2] * nz, near = (dx * dx + dy * dy + dz * dz) / (0.5f * size);
                double w = piece.Sight[k] * Math.Max(0.02, along) / (0.1 + near * near);
                if (style.FlatColour && uv != null)
                {
                    u += w * uv[q * 2];
                    v += w * uv[q * 2 + 1];
                }
                if (source.Colours != null)
                {
                    red += w * source.Colours[q * 3];
                    green += w * source.Colours[q * 3 + 1];
                    blue += w * source.Colours[q * 3 + 2];
                }
                mx += w * n[q * 3];
                my += w * n[q * 3 + 1];
                mz += w * n[q * 3 + 2];
                weight += w;
            }
            if (weight > 0)
            {
                // Half the surface it stands for, half its own side: still a facet.
                double l = Math.Sqrt(mx * mx + my * my + mz * mz) + 1e-20;
                nx += (float)(mx / l);
                ny += (float)(my / l);
                nz += (float)(mz / l);
                if (style.FlatColour && uv != null) own = NearestColour(piece, triangles, (float)(u / weight), (float)(v / weight), (float)(red / weight), (float)(green / weight), (float)(blue / weight), own);
            }
        }
        float length = (float)Math.Sqrt(nx * nx + ny * ny + nz * nz) + 1e-20f;
        of.Colour.Add(own);
        of.Normal.Add(nx / length);
        of.Normal.Add(ny / length);
        of.Normal.Add(nz / length);
    }

    /// <summary>A vertex of the piece whose place in the palette is nearest to this one.</summary>
    private int NearestColour(TreePieces.Piece piece, int[] triangles, float u, float v, float red, float green, float blue, int otherwise)
    {
        float best = float.PositiveInfinity;
        for (int k = 0; k < piece.Triangles.Length; k++)
        {
            if (!(piece.Sight[k] > 0f)) continue;
            int q = triangles[piece.Triangles[k] * 3];
            float du = source.Uvs[q * 2] - u, dv = source.Uvs[q * 2 + 1] - v, d = du * du + dv * dv;
            if (source.Colours != null)
            {
                float r = source.Colours[q * 3] - red, g = source.Colours[q * 3 + 1] - green, b = source.Colours[q * 3 + 2] - blue;
                d += (r * r + g * g + b * b) / 65025f;
            }
            if (d >= best) continue;
            best = d;
            otherwise = q;
        }
        return otherwise;
    }

    private TreeLevel Write(Simplified shells, List<TreePieces.Piece> cards, float size)
    {
        var writer = new Writer(this);
        for (int i = 0; i < shells.From.Count; i++)
        {
            TreePieces.Piece piece = shells.Piece[i];
            int a = shells.Corners[i * 3], b = shells.Corners[i * 3 + 1], c = shells.Corners[i * 3 + 2];
            if (styles[piece.Part].Flat)
                writer.Flat(piece.Part, a, b, c, piece.X, piece.Y, piece.Z, piece.Leaves ? size : 1f, shells.Normal[i * 3], shells.Normal[i * 3 + 1], shells.Normal[i * 3 + 2], shells.Colour[i]);
            else writer.Triangle(piece.Part, a, b, c, piece.X, piece.Y, piece.Z, piece.Leaves ? size : 1f);
        }
        foreach (TreePieces.Piece piece in cards)
            foreach (int t in piece.Triangles)
                writer.Triangle(piece.Part, pieces.Corner(piece.Part, t, 0), pieces.Corner(piece.Part, t, 1), pieces.Corner(piece.Part, t, 2),
                    piece.X, piece.Y, piece.Z, size);
        return writer.Finish();
    }

    /// <summary>Collects triangles, with every vertex once.</summary>
    private sealed class Writer
    {
        private readonly TreeModel model;
        private readonly TreeSource source;
        private readonly List<float> positions = new List<float>(), normals = new List<float>(), uvs = new List<float>(), tangents;
        private readonly List<byte> wind = new List<byte>(), colours;
        private readonly List<int>[] triangles;
        // By source vertex, for those that are written as they are.
        private readonly Dictionary<long, int> known = new Dictionary<long, int>();
        private int count;

        public Writer(TreeModel model)
        {
            this.model = model;
            source = model.source;
            if (source.Tangents != null && source.Tangents.Length == source.VertexCount * 4) tangents = new List<float>();
            if (source.Colours != null && source.Colours.Length == source.VertexCount * 3) colours = new List<byte>();
            triangles = new List<int>[source.Parts.Length];
            for (int p = 0; p < triangles.Length; p++) triangles[p] = new List<int>();
        }

        /// <summary>A triangle of the source's vertices, larger or smaller around a point.</summary>
        public void Triangle(int part, int a, int b, int c, float x, float y, float z, float size)
        {
            Vertex(part, a, x, y, z, size);
            Vertex(part, b, x, y, z, size);
            Vertex(part, c, x, y, z, size);
        }

        /// <summary>One with a direction of its own, and a flat colour (the vertex that has it) where the part has such.</summary>
        public void Flat(int part, int a, int b, int c, float x, float y, float z, float size, float nx, float ny, float nz, int colour)
        {
            bool one = model.styles[part].FlatColour;
            Put(a, x, y, z, size, nx, ny, nz, one ? colour : a);
            Put(b, x, y, z, size, nx, ny, nz, one ? colour : b);
            Put(c, x, y, z, size, nx, ny, nz, one ? colour : c);
            for (int k = 0; k < 3; k++) triangles[part].Add(count++);
        }

        private void Vertex(int part, int v, float x, float y, float z, float size)
        {
            // The same vertex in two pieces of different size stands in two places; pieces share none, parts may.
            long key = (long)part * source.VertexCount + v;
            if (!known.TryGetValue(key, out int at))
            {
                known[key] = at = count++;
                Put(v, x, y, z, size, source.Normals[v * 3], source.Normals[v * 3 + 1], source.Normals[v * 3 + 2], v);
            }
            triangles[part].Add(at);
        }

        private void Put(int v, float x, float y, float z, float size, float nx, float ny, float nz, int colour)
        {
            float[] p = source.Positions;
            positions.Add(x + (p[v * 3] - x) * size);
            positions.Add(y + (p[v * 3 + 1] - y) * size);
            positions.Add(z + (p[v * 3 + 2] - z) * size);
            normals.Add(nx);
            normals.Add(ny);
            normals.Add(nz);
            uvs.Add(source.Uvs != null ? source.Uvs[colour * 2] : 0f);
            uvs.Add(source.Uvs != null ? source.Uvs[colour * 2 + 1] : 0f);
            if (tangents != null)
                for (int k = 0; k < 4; k++) tangents.Add(source.Tangents[v * 4 + k]);
            if (colours != null)
                for (int k = 0; k < 3; k++) colours.Add(source.Colours[colour * 3 + k]);
            for (int k = 0; k < 4; k++) wind.Add(model.wind[v * 4 + k]);
        }

        public TreeLevel Finish()
        {
            var level = new TreeLevel
            {
                Positions = positions.ToArray(), Normals = normals.ToArray(), Uvs = uvs.ToArray(), Tangents = tangents?.ToArray(), Wind = wind.ToArray(), Colours = colours?.ToArray(),
                Triangles = new int[triangles.Length][]
            };
            for (int p = 0; p < triangles.Length; p++)
            {
                level.Triangles[p] = triangles[p].ToArray();
                level.TriangleCount += triangles[p].Count / 3;
            }
            return level;
        }
    }

    // ================================================================== shading

    private Style StyleOf(TreeSource.Part part)
    {
        int flat = 0, colour = 0, count = part.Triangles.Length / 3;
        float[] n = source.Normals, uv = source.Uvs;
        for (int t = 0; t < count; t++)
        {
            int a = part.Triangles[t * 3], b = part.Triangles[t * 3 + 1], c = part.Triangles[t * 3 + 2];
            float ab = n[a * 3] * n[b * 3] + n[a * 3 + 1] * n[b * 3 + 1] + n[a * 3 + 2] * n[b * 3 + 2];
            float ac = n[a * 3] * n[c * 3] + n[a * 3 + 1] * n[c * 3 + 1] + n[a * 3 + 2] * n[c * 3 + 2];
            if (ab > 0.9995f && ac > 0.9995f && Facing(a, b, c) > 0.98f) flat++;
            if ((uv == null || Spread(uv, a, b, c) < 0.004f) && OneColour(a, b, c)) colour++;
        }
        // Flat cards have one direction too, but they are never simplified: this is about clumps and wood.
        var style = new Style { Flat = flat > count * 0.95f, FlatColour = colour > count * 0.95f, Same = new int[source.VertexCount] };
        var first = new Dictionary<VertexKey, int>();
        foreach (int v in part.Triangles)
        {
            var key = new VertexKey
            {
                X = source.Positions[v * 3] + 0f, Y = source.Positions[v * 3 + 1] + 0f, Z = source.Positions[v * 3 + 2] + 0f,
                U = uv == null || style.Flat && style.FlatColour ? 0f : uv[v * 2], V = uv == null || style.Flat && style.FlatColour ? 0f : uv[v * 2 + 1],
                Nx = style.Flat ? 0 : (int)Math.Round(n[v * 3] * 500f), Ny = style.Flat ? 0 : (int)Math.Round(n[v * 3 + 1] * 500f), Nz = style.Flat ? 0 : (int)Math.Round(n[v * 3 + 2] * 500f)
            };
            if (!first.TryGetValue(key, out int same)) first[key] = same = v;
            style.Same[v] = same;
        }
        return style;
    }

    private bool OneColour(int a, int b, int c)
    {
        byte[] of = source.Colours;
        if (of == null) return true;
        for (int k = 0; k < 3; k++)
            if (Math.Max(of[a * 3 + k], Math.Max(of[b * 3 + k], of[c * 3 + k])) - Math.Min(of[a * 3 + k], Math.Min(of[b * 3 + k], of[c * 3 + k])) > 6) return false;
        return true;
    }

    private struct VertexKey : IEquatable<VertexKey>
    {
        public float X, Y, Z, U, V;
        public int Nx, Ny, Nz;
        public bool Equals(VertexKey o) => X == o.X && Y == o.Y && Z == o.Z && U == o.U && V == o.V && Nx == o.Nx && Ny == o.Ny && Nz == o.Nz;
        public override bool Equals(object o) => o is VertexKey other && Equals(other);
        public override int GetHashCode()
        {
            unchecked
            {
                int h = X.GetHashCode();
                h = h * 397 ^ Y.GetHashCode();
                h = h * 397 ^ Z.GetHashCode();
                h = h * 397 ^ U.GetHashCode();
                h = h * 397 ^ V.GetHashCode();
                return ((h * 397 ^ Nx) * 397 ^ Ny) * 397 ^ Nz;
            }
        }
    }

    private static float Spread(float[] uv, int a, int b, int c)
    {
        float u = Math.Max(uv[a * 2], Math.Max(uv[b * 2], uv[c * 2])) - Math.Min(uv[a * 2], Math.Min(uv[b * 2], uv[c * 2]));
        float v = Math.Max(uv[a * 2 + 1], Math.Max(uv[b * 2 + 1], uv[c * 2 + 1])) - Math.Min(uv[a * 2 + 1], Math.Min(uv[b * 2 + 1], uv[c * 2 + 1]));
        return Math.Max(u, v);
    }

    /// <summary>How well a triangle's own direction agrees with its normals: 1 = exactly, whichever way round.</summary>
    private float Facing(int a, int b, int c)
    {
        TreePieces.Cross(source.Positions, a, b, c, out float x, out float y, out float z);
        float length = (float)Math.Sqrt(x * x + y * y + z * z);
        if (!(length > 1e-12f)) return 1f;
        return Math.Abs(x * source.Normals[a * 3] + y * source.Normals[a * 3 + 1] + z * source.Normals[a * 3 + 2]) / length;
    }

    private float[] SmoothNormals()
    {
        var n = new float[source.Positions.Length];
        foreach (TreeSource.Part part in source.Parts)
            for (int t = 0; t + 2 < part.Triangles.Length; t += 3)
            {
                TreePieces.Cross(source.Positions, part.Triangles[t], part.Triangles[t + 1], part.Triangles[t + 2], out float x, out float y, out float z);
                for (int k = 0; k < 3; k++)
                {
                    int v = part.Triangles[t + k] * 3;
                    n[v] += x;
                    n[v + 1] += y;
                    n[v + 2] += z;
                }
            }
        for (int v = 0; v < n.Length; v += 3)
        {
            float length = (float)Math.Sqrt(n[v] * n[v] + n[v + 1] * n[v + 1] + n[v + 2] * n[v + 2]);
            if (length > 1e-20f)
            {
                n[v] /= length;
                n[v + 1] /= length;
                n[v + 2] /= length;
            }
            else n[v + 1] = 1f;
        }
        return n;
    }

    // ================================================================== falling leaves

    private void FindLeafPoints()
    {
        // Every so much leaf surface one point.
        double area = 0;
        foreach (TreePieces.Piece piece in pieces.All)
            if (piece.Leaves) area += piece.SeenArea;
        if (!(area > 0)) return;
        var points = new List<TreeLeafPoint>();
        double step = area / LeafPoints, at = step * 0.5, sum = 0;
        foreach (TreePieces.Piece piece in pieces.All)
        {
            if (!piece.Leaves) continue;
            for (int i = 0; i < piece.Triangles.Length; i++)
            {
                int t = piece.Triangles[i], a = pieces.Corner(piece.Part, t, 0), b = pieces.Corner(piece.Part, t, 1), c = pieces.Corner(piece.Part, t, 2);
                sum += piece.Sight[i];
                if (sum < at || points.Count >= LeafPoints) continue;
                while (sum >= at) at += step;
                float[] p = source.Positions, uv = source.Uvs;
                points.Add(new TreeLeafPoint
                {
                    X = (p[a * 3] + p[b * 3] + p[c * 3]) / 3f, Y = (p[a * 3 + 1] + p[b * 3 + 1] + p[c * 3 + 1]) / 3f, Z = (p[a * 3 + 2] + p[b * 3 + 2] + p[c * 3 + 2]) / 3f,
                    U = uv != null ? (uv[a * 2] + uv[b * 2] + uv[c * 2]) / 3f : 0f, V = uv != null ? (uv[a * 2 + 1] + uv[b * 2 + 1] + uv[c * 2 + 1]) / 3f : 0f,
                    Part = piece.Part, Vertex = a
                });
            }
        }
        Leaves = points.ToArray();
    }

    // ================================================================== for colliders

    /// <summary>
    /// The wood alone, whole and closed, with at most this many triangles: a collider that follows the trunk and every
    /// branch. Null when there is no wood.
    /// </summary>
    public void WoodMesh(int most, out float[] positions, out int[] triangles)
    {
        positions = null;
        triangles = null;
        var list = new List<int>();
        foreach (TreePieces.Piece piece in pieces.All)
            if (!piece.Leaves)
                foreach (int t in piece.Triangles)
                    for (int k = 0; k < 3; k++) list.Add(pieces.Joined(pieces.Corner(piece.Part, t, k)));
        if (list.Count == 0) return;
        int[][] input = { list.ToArray() };
        if (list.Count / 3 > most)
            input = MeshSimplifier.Simplify(source.Positions, input, new MeshSimplifier.Options { TargetTriangles = most, MaxError = 0f }).Indices;
        int[] old = MeshSimplifier.Compact(input, source.VertexCount, out int[][] numbered);
        positions = new float[old.Length * 3];
        for (int i = 0; i < old.Length; i++)
            for (int k = 0; k < 3; k++) positions[i * 3 + k] = source.Positions[old[i] * 3 + k];
        triangles = numbered[0];
    }
}
