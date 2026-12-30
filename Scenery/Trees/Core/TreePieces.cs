using System;
using System.Collections.Generic;

/// <summary>
/// The pieces a tree model is put together from - trunk, branches, clumps of leaves, single leaves and cards - which of
/// them are wood, and which of their triangles nobody can see. Part of <see cref="TreeModel"/>.
/// </summary>
internal sealed class TreePieces
{
    /// <summary>Triangles that hang together.</summary>
    public sealed class Piece
    {
        public int Part;
        /// <summary>Numbers in the triangle list of the part.</summary>
        public int[] Triangles;
        public bool Leaves;
        /// <summary>One leaf or card, that comes and goes as a whole.</summary>
        public bool IsLeaf;
        /// <summary>Without holes: it has an inside, and hides what is there.</summary>
        public bool Closed;
        /// <summary>The middle of its surface.</summary>
        public float X, Y, Z;
        public float MinX, MinY, MinZ, MaxX, MaxY, MaxZ;
        public float Area;
        /// <summary>How much of each of its triangles is seen from around the tree, square metres (see <see cref="Look"/>), and the sum.</summary>
        public float[] Sight;
        public float SeenArea;
        /// <summary>Which of its triangles nobody can see, or null: all can be.</summary>
        public bool[] Hidden;
        public int Seen;

        public float Largest => Math.Max(MaxX - MinX, Math.Max(MaxY - MinY, MaxZ - MinZ));
        /// <summary>How many times longer than thick, as if it were a round stick.</summary>
        public float Slender => Largest * Largest * 6.2832f / Math.Max(1e-12f, Area);
    }

    public readonly List<Piece> All = new List<Piece>();

    private readonly TreeSource source;
    private readonly float foot, height;
    private readonly int[] joined;
    private readonly bool[] inwards;

    public TreePieces(TreeSource source, float lowest, float height)
    {
        this.source = source;
        this.height = height;
        foot = lowest;
        joined = Join(source.Positions, height * 1e-5f);
        inwards = new bool[source.Parts.Length];
        for (int p = 0; p < source.Parts.Length; p++)
        {
            Split(p);
            inwards[p] = MostlyInwards(source.Parts[p]);
        }
        Tell();
        float leafArea = 0f;
        foreach (Piece piece in All)
            if (piece.Leaves) leafArea += piece.Area;
        foreach (Piece piece in All)
            piece.IsLeaf = piece.Leaves && piece.Triangles.Length <= TreeModel.LeafTriangles && !(piece.Closed && piece.Area > 0.01f * leafArea);
    }

    public int Corner(int part, int triangle, int k) => source.Parts[part].Triangles[triangle * 3 + k];

    /// <summary>One vertex for all that are in the same place.</summary>
    public int Joined(int vertex) => joined[vertex];

    /// <summary>Do the triangles of a part go round the other way than their normals say?</summary>
    public bool FacesInwards(int part) => inwards[part];

    internal static void Cross(float[] p, int a, int b, int c, out float x, out float y, out float z)
    {
        float ux = p[b * 3] - p[a * 3], uy = p[b * 3 + 1] - p[a * 3 + 1], uz = p[b * 3 + 2] - p[a * 3 + 2];
        float vx = p[c * 3] - p[a * 3], vy = p[c * 3 + 1] - p[a * 3 + 1], vz = p[c * 3 + 2] - p[a * 3 + 2];
        x = uy * vz - uz * vy;
        y = uz * vx - ux * vz;
        z = ux * vy - uy * vx;
    }

    internal static float AreaOf(float[] p, int a, int b, int c)
    {
        Cross(p, a, b, c, out float x, out float y, out float z);
        return 0.5f * (float)Math.Sqrt(x * x + y * y + z * z);
    }

    // ================================================================== finding them

    private static int[] Join(float[] p, float step)
    {
        var first = new Dictionary<(long, long, long), int>();
        var joined = new int[p.Length / 3];
        double scale = 1.0 / Math.Max(1e-9, step);
        for (int v = 0; v < joined.Length; v++)
        {
            var key = ((long)Math.Round(p[v * 3] * scale), (long)Math.Round(p[v * 3 + 1] * scale), (long)Math.Round(p[v * 3 + 2] * scale));
            if (!first.TryGetValue(key, out int at)) first[key] = at = v;
            joined[v] = at;
        }
        return joined;
    }

    private void Split(int part)
    {
        int[] triangles = source.Parts[part].Triangles;
        int count = triangles.Length / 3;
        var parent = new Dictionary<int, int>();
        int Root(int v)
        {
            if (!parent.TryGetValue(v, out int up)) return parent[v] = v;
            while (up != parent[up]) up = parent[up] = parent[parent[up]];
            return parent[v] = up;
        }
        for (int t = 0; t < count; t++)
        {
            int a = Root(joined[triangles[t * 3]]), b = Root(joined[triangles[t * 3 + 1]]);
            parent[a] = b;
            int c = Root(joined[triangles[t * 3 + 2]]);
            parent[Root(b)] = c;
        }
        var lists = new Dictionary<int, List<int>>();
        var order = new List<List<int>>();
        for (int t = 0; t < count; t++)
        {
            int root = Root(joined[triangles[t * 3]]);
            if (!lists.TryGetValue(root, out List<int> list))
            {
                lists[root] = list = new List<int>();
                order.Add(list);
            }
            list.Add(t);
        }
        foreach (List<int> list in order) All.Add(Measure(part, list));
    }

    private Piece Measure(int part, List<int> list)
    {
        var piece = new Piece
        {
            Part = part, Triangles = list.ToArray(), Seen = list.Count,
            MinX = float.PositiveInfinity, MinY = float.PositiveInfinity, MinZ = float.PositiveInfinity,
            MaxX = float.NegativeInfinity, MaxY = float.NegativeInfinity, MaxZ = float.NegativeInfinity
        };
        float[] p = source.Positions;
        double x = 0, y = 0, z = 0, area = 0;
        // Closed: every edge has one neighbour that goes along it the other way.
        var edges = new HashSet<long>();
        bool closed = true;
        foreach (int t in list)
        {
            int a = Corner(part, t, 0), b = Corner(part, t, 1), c = Corner(part, t, 2);
            float size = AreaOf(p, a, b, c);
            area += size;
            x += size * (p[a * 3] + p[b * 3] + p[c * 3]) / 3.0;
            y += size * (p[a * 3 + 1] + p[b * 3 + 1] + p[c * 3 + 1]) / 3.0;
            z += size * (p[a * 3 + 2] + p[b * 3 + 2] + p[c * 3 + 2]) / 3.0;
            for (int k = 0; k < 3; k++)
            {
                int v = Corner(part, t, k), next = Corner(part, t, (k + 1) % 3);
                piece.MinX = Math.Min(piece.MinX, p[v * 3]);
                piece.MaxX = Math.Max(piece.MaxX, p[v * 3]);
                piece.MinY = Math.Min(piece.MinY, p[v * 3 + 1]);
                piece.MaxY = Math.Max(piece.MaxY, p[v * 3 + 1]);
                piece.MinZ = Math.Min(piece.MinZ, p[v * 3 + 2]);
                piece.MaxZ = Math.Max(piece.MaxZ, p[v * 3 + 2]);
                int from = joined[v], to = joined[next];
                if (from == to) continue;
                closed &= edges.Add(Key(from, to));
            }
        }
        if (closed)
            foreach (long edge in edges)
                if (!edges.Contains(Key((int)(edge & 0xffffffffL), (int)(edge >> 32))))
                {
                    closed = false;
                    break;
                }
        piece.Closed = closed && list.Count >= 4;
        piece.Area = (float)area;
        if (area > 0)
        {
            piece.X = (float)(x / area);
            piece.Y = (float)(y / area);
            piece.Z = (float)(z / area);
        }
        else
        {
            piece.X = 0.5f * (piece.MinX + piece.MaxX);
            piece.Y = 0.5f * (piece.MinY + piece.MaxY);
            piece.Z = 0.5f * (piece.MinZ + piece.MaxZ);
        }
        return piece;
    }

    private static long Key(int a, int b) => ((long)a << 32) | (uint)b;

    private bool MostlyInwards(TreeSource.Part part)
    {
        int against = 0, count = part.Triangles.Length / 3;
        float[] n = source.Normals;
        for (int t = 0; t < count; t++)
        {
            int a = part.Triangles[t * 3];
            Cross(source.Positions, a, part.Triangles[t * 3 + 1], part.Triangles[t * 3 + 2], out float x, out float y, out float z);
            if (x * n[a * 3] + y * n[a * 3 + 1] + z * n[a * 3 + 2] < 0f) against++;
        }
        return against * 2 > count;
    }

    // ================================================================== wood or leaves

    private void Tell()
    {
        var unknown = new List<Piece>();
        bool wood = false;
        foreach (Piece piece in All)
        {
            TreeSource.Part part = source.Parts[piece.Part];
            if (part.Wood != null && part.Role == TreeRole.Auto)
            {
                int wooden = 0;
                foreach (int t in piece.Triangles)
                    if (part.Wood[t]) wooden++;
                piece.Leaves = wooden * 2 < piece.Triangles.Length;
            }
            else if (part.Role == TreeRole.Auto && (part.Opaque || IsSolid(piece, part)))
            {
                unknown.Add(piece);
                continue;
            }
            else piece.Leaves = part.Role != TreeRole.Wood; // cut out of a texture: leaves
            wood |= !piece.Leaves;
        }
        if (unknown.Count == 0) return;

        // Trunk, branches and leaves with one material. Sticks are wood, and so is what stands on the ground and is no clump.
        foreach (Piece piece in unknown)
        {
            bool stick = piece.Slender > 14f && (piece.Closed || piece.Triangles.Length > TreeModel.LeafTriangles);
            bool stands = piece.MinY - foot < 0.08f * height && piece.Slender > 6f && piece.Largest > 0.2f * height;
            piece.Leaves = !(stick || stands);
            wood |= !piece.Leaves;
        }
        // All of it in one piece: the trunk ends where it becomes much wider.
        if (!wood)
            foreach (Piece piece in unknown)
                if (piece.MinY - foot < 0.08f * height && piece.Largest > 0.6f * height && Cut(piece, out Piece trunk, out Piece crown))
                {
                    All.Remove(piece);
                    All.Add(trunk);
                    All.Add(crown);
                    return;
                }
    }

    /// <summary>Has it no holes, though others with its material do? A trunk may share the leaves' shader.</summary>
    private static bool IsSolid(Piece piece, TreeSource.Part part)
    {
        if (part.Solid == null) return false;
        int solid = 0;
        foreach (int t in piece.Triangles)
            if (part.Solid[t]) solid++;
        return solid > 0.9f * piece.Triangles.Length;
    }

    /// <summary>Cuts a tree that is one piece where its crown begins. False when there is no such place.</summary>
    private bool Cut(Piece piece, out Piece trunk, out Piece crown)
    {
        trunk = crown = null;
        const int slices = 24;
        var reach = new float[slices];
        float[] p = source.Positions;
        // The line it stands on: the middle of its lowest tenth.
        double x = 0, z = 0;
        int low = 0;
        foreach (int t in piece.Triangles)
            for (int k = 0; k < 3; k++)
            {
                int v = Corner(piece.Part, t, k) * 3;
                if (p[v + 1] - foot > 0.1f * height) continue;
                x += p[v];
                z += p[v + 2];
                low++;
            }
        if (low == 0) return false;
        x /= low;
        z /= low;
        foreach (int t in piece.Triangles)
            for (int k = 0; k < 3; k++)
            {
                int v = Corner(piece.Part, t, k) * 3, s = Math.Max(0, Math.Min(slices - 1, (int)((p[v + 1] - foot) / height * slices)));
                reach[s] = Math.Max(reach[s], (float)Math.Sqrt((p[v] - x) * (p[v] - x) + (p[v + 2] - z) * (p[v + 2] - z)));
            }
        float thin = float.PositiveInfinity;
        int start = -1;
        for (int s = 1; s < slices * 4 / 5; s++)
        {
            if (reach[s] <= 0f) continue;
            if (s > 2 && reach[s] > 2.2f * thin)
            {
                start = s;
                break;
            }
            thin = Math.Min(thin, reach[s]);
        }
        if (start < 0) return false;
        float at = foot + start * height / slices;
        List<int> below = new List<int>(), above = new List<int>();
        foreach (int t in piece.Triangles)
            (p[Corner(piece.Part, t, 0) * 3 + 1] + p[Corner(piece.Part, t, 1) * 3 + 1] + p[Corner(piece.Part, t, 2) * 3 + 1] < 3f * at ? below : above).Add(t);
        if (below.Count == 0 || above.Count == 0) return false;
        trunk = Measure(piece.Part, below);
        crown = Measure(piece.Part, above);
        crown.Leaves = true;
        return true;
    }

    /// <summary>Up to so many points of the wood, x, y, z each.</summary>
    public float[] WoodPoints(int most)
    {
        var seen = new HashSet<int>();
        var points = new List<int>();
        foreach (Piece piece in All)
            if (!piece.Leaves)
                foreach (int t in piece.Triangles)
                    for (int k = 0; k < 3; k++)
                        if (seen.Add(joined[Corner(piece.Part, t, k)])) points.Add(joined[Corner(piece.Part, t, k)]);
        int count = Math.Min(most, points.Count);
        var to = new float[count * 3];
        for (int i = 0; i < count; i++)
            for (int k = 0; k < 3; k++) to[i * 3 + k] = source.Positions[points[(int)((long)i * points.Count / count)] * 3 + k];
        return to;
    }

    // ================================================================== the trunk

    /// <summary>
    /// The straight part of the trunk, and the middle of its foot. Without wood: the middle of what stands on the ground.
    /// </summary>
    public TreeTrunk FindTrunk(out float middleX, out float middleZ)
    {
        var wood = new List<Piece>();
        float crown = float.PositiveInfinity, top = foot;
        foreach (Piece piece in All)
            if (!piece.Leaves && piece.MinY - foot < 0.12f * height) wood.Add(piece);
            else if (piece.Leaves) crown = Math.Min(crown, piece.MinY);
        foreach (Piece piece in wood) top = Math.Max(top, piece.MaxY);
        middleX = middleZ = 0f;
        var trunk = new TreeTrunk();
        if (wood.Count == 0) return trunk;

        // Its cross-sections, from the ground up.
        const int slices = 16;
        float from = foot + 0.02f * height, to = Math.Min(top, foot + 0.75f * height);
        var xs = new List<float>();
        var ys = new List<float>();
        var zs = new List<float>();
        var radii = new List<float>();
        for (int s = 0; s <= slices; s++)
        {
            float y = from + (to - from) * s / slices;
            if (!Slice(wood, y, out float x, out float z, out float radius)) continue;
            xs.Add(x);
            ys.Add(y);
            zs.Add(z);
            radii.Add(radius);
        }
        if (radii.Count == 0) return trunk;
        middleX = xs[0];
        middleZ = zs[0];
        // It goes on while the sections stay about as wide: roots are wider, and where it forks they are far apart.
        var sorted = new List<float>(radii);
        sorted.Sort();
        float typical = sorted[sorted.Count / 2];
        int first = 0;
        while (first + 1 < radii.Count && radii[first] > 1.8f * typical) first++;
        int last = first;
        while (last + 1 < radii.Count && radii[last + 1] < 1.8f * typical && (ys[last + 1] < crown || last - first < 3)) last++;
        double sum = 0;
        for (int i = first; i <= last; i++) sum += radii[i];
        trunk.Found = true;
        trunk.Radius = (float)(sum / (last - first + 1));
        // The line through its lower end and its upper end, down to the ground.
        float dy = ys[last] - ys[first];
        float sx = dy > 1e-4f ? (xs[last] - xs[first]) / dy : 0f, sz = dy > 1e-4f ? (zs[last] - zs[first]) / dy : 0f;
        trunk.BottomY = foot;
        trunk.BottomX = xs[first] + sx * (foot - ys[first]);
        trunk.BottomZ = zs[first] + sz * (foot - ys[first]);
        trunk.TopX = xs[last];
        trunk.TopY = ys[last];
        trunk.TopZ = zs[last];
        return trunk;
    }

    /// <summary>The middle and the radius of what a flat cut through these pieces shows.</summary>
    private bool Slice(List<Piece> of, float y, out float x, out float z, out float radius)
    {
        double sx = 0, sz = 0, length = 0;
        var ends = new List<float>();
        float[] p = source.Positions;
        foreach (Piece piece in of)
        {
            if (piece.MinY > y || piece.MaxY < y) continue;
            foreach (int t in piece.Triangles)
            {
                int found = 0;
                float ax = 0f, az = 0f, bx = 0f, bz = 0f;
                for (int k = 0; k < 3; k++)
                {
                    int a = Corner(piece.Part, t, k) * 3, b = Corner(piece.Part, t, (k + 1) % 3) * 3;
                    if (p[a + 1] < y == p[b + 1] < y) continue;
                    float at = (y - p[a + 1]) / (p[b + 1] - p[a + 1]), cx = p[a] + (p[b] - p[a]) * at, cz = p[a + 2] + (p[b + 2] - p[a + 2]) * at;
                    if (found++ == 0)
                    {
                        ax = cx;
                        az = cz;
                    }
                    else
                    {
                        bx = cx;
                        bz = cz;
                    }
                }
                if (found < 2) continue;
                double l = Math.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
                sx += l * 0.5 * (ax + bx);
                sz += l * 0.5 * (az + bz);
                length += l;
                ends.Add(0.5f * (ax + bx));
                ends.Add(0.5f * (az + bz));
                ends.Add((float)l);
            }
        }
        x = z = radius = 0f;
        if (!(length > 0)) return false;
        x = (float)(sx / length);
        z = (float)(sz / length);
        double r = 0;
        for (int i = 0; i < ends.Count; i += 3)
            r += ends[i + 2] * Math.Sqrt((ends[i] - x) * (ends[i] - x) + (ends[i + 1] - z) * (ends[i + 1] - z));
        radius = (float)(r / length);
        return radius > 0f;
    }

    // ================================================================== fewer leaves

    /// <summary>
    /// Of many leaves some, spread evenly over the crown, with about so many triangles. Fewer are always a part of more,
    /// so that no leaf comes back farther away.
    /// </summary>
    public List<Piece> Thin(List<Piece> leaves, int triangles)
    {
        var stay = new List<Piece>();
        if (leaves.Count == 0 || triangles <= 0) return stay;
        // Along a line that visits near places one after the other; then every second one goes, and again.
        var keys = new ulong[leaves.Count];
        var sorted = new Piece[leaves.Count];
        float x0 = float.PositiveInfinity, y0 = float.PositiveInfinity, z0 = float.PositiveInfinity, size = 1e-6f;
        foreach (Piece leaf in leaves)
        {
            x0 = Math.Min(x0, leaf.X);
            y0 = Math.Min(y0, leaf.Y);
            z0 = Math.Min(z0, leaf.Z);
        }
        foreach (Piece leaf in leaves) size = Math.Max(size, Math.Max(leaf.X - x0, Math.Max(leaf.Y - y0, leaf.Z - z0)));
        for (int i = 0; i < sorted.Length; i++)
        {
            sorted[i] = leaves[i];
            keys[i] = Curve((leaves[i].X - x0) / size) | Curve((leaves[i].Y - y0) / size) << 1 | Curve((leaves[i].Z - z0) / size) << 2;
        }
        Array.Sort(keys, sorted);
        int bits = 0;
        while (1 << bits < sorted.Length) bits++;
        for (int i = 0; i < 1 << bits && triangles > 0; i++)
        {
            int at = 0;
            for (int b = 0; b < bits; b++) at |= (i >> b & 1) << (bits - 1 - b);
            if (at >= sorted.Length) continue;
            stay.Add(sorted[at]);
            triangles -= sorted[at].Triangles.Length;
        }
        return stay;
    }

    /// <summary>Ten bits, with two empty ones after each.</summary>
    private static ulong Curve(float share)
    {
        ulong v = (ulong)Math.Max(0, Math.Min(1023, (int)(share * 1023f))), to = 0;
        for (int b = 0; b < 10; b++) to |= (v >> b & 1UL) << (b * 3);
        return to;
    }

    // ================================================================== what nobody sees

    /// <summary>
    /// Finds the triangles inside other closed, opaque pieces, at least <paramref name="margin"/> below their surface: the
    /// wind may move the pieces a little against each other. Returns how many there are.
    /// </summary>
    public int Hide(float margin)
    {
        var corners = new List<int>();
        var of = new List<Piece>();
        foreach (Piece piece in All)
            foreach (int t in piece.Triangles)
            {
                for (int k = 0; k < 3; k++) corners.Add(Corner(piece.Part, t, k));
                of.Add(piece);
            }
        bool[] hidden = FindHidden(corners, of, margin);
        if (hidden == null) return 0;
        int at = 0, count = 0;
        foreach (Piece piece in All)
        {
            var own = new bool[piece.Triangles.Length];
            int gone = 0;
            for (int i = 0; i < own.Length; i++, at++)
            {
                if (!hidden[at]) continue;
                own[i] = true;
                gone++;
            }
            if (gone == 0) continue;
            piece.Hidden = own;
            piece.Seen -= gone;
            count += gone;
        }
        return count;
    }

    /// <summary>
    /// Looks at the tree from all around, a little from above and below, and measures how much of every triangle is seen:
    /// what lies deep between the clumps counts for little, whatever its size.
    /// </summary>
    public void Look()
    {
        const int side = 160, views = 18;
        float x0 = float.PositiveInfinity, y0 = float.PositiveInfinity, z0 = float.PositiveInfinity, x1 = float.NegativeInfinity, y1 = float.NegativeInfinity, z1 = float.NegativeInfinity;
        int total = 0;
        foreach (Piece piece in All)
        {
            x0 = Math.Min(x0, piece.MinX);
            y0 = Math.Min(y0, piece.MinY);
            z0 = Math.Min(z0, piece.MinZ);
            x1 = Math.Max(x1, piece.MaxX);
            y1 = Math.Max(y1, piece.MaxY);
            z1 = Math.Max(z1, piece.MaxZ);
            total += piece.Triangles.Length;
        }
        float cx = 0.5f * (x0 + x1), cy = 0.5f * (y0 + y1), cz = 0.5f * (z0 + z1);
        float reach = Math.Max(1e-6f, 0.5f * (float)Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0) + (z1 - z0) * (z1 - z0))), scale = side * 0.5f / reach;
        var pixels = new int[total];
        var depth = new float[side * side];
        var seen = new int[side * side];
        var at = new float[9];
        float[] p = source.Positions;
        for (int view = 0; view < views; view++)
        {
            double turn = view * 2.39996, tilt = -0.25 + 1.35 * view / (views - 1);
            float ux = (float)Math.Cos(turn), uz = (float)Math.Sin(turn), wx = (float)(-Math.Sin(turn) * Math.Cos(tilt)), wy = (float)Math.Sin(tilt), wz = (float)(Math.Cos(turn) * Math.Cos(tilt));
            // u to the right, v up, w towards the eye.
            float vx = wy * uz, vy = wz * ux - wx * uz, vz = -wy * ux;
            for (int i = 0; i < depth.Length; i++)
            {
                depth[i] = float.NegativeInfinity;
                seen[i] = -1;
            }
            int number = 0;
            foreach (Piece piece in All)
                for (int i = 0; i < piece.Triangles.Length; i++, number++)
                {
                    if (piece.Hidden != null && piece.Hidden[i]) continue;
                    for (int k = 0; k < 3; k++)
                    {
                        int q = Corner(piece.Part, piece.Triangles[i], k) * 3;
                        float x = p[q] - cx, y = p[q + 1] - cy, z = p[q + 2] - cz;
                        at[k * 3] = (x * ux + z * uz) * scale + side * 0.5f;
                        at[k * 3 + 1] = (x * vx + y * vy + z * vz) * scale + side * 0.5f;
                        at[k * 3 + 2] = x * wx + y * wy + z * wz;
                    }
                    Fill(at, side, depth, seen, number);
                }
            foreach (int s in seen)
                if (s >= 0) pixels[s]++;
        }
        float each = 1f / (scale * scale * views);
        int n = 0;
        foreach (Piece piece in All)
        {
            piece.Sight = new float[piece.Triangles.Length];
            piece.SeenArea = 0f;
            for (int i = 0; i < piece.Sight.Length; i++) piece.SeenArea += piece.Sight[i] = pixels[n++] * each;
        }
    }

    private static void Fill(float[] at, int side, float[] depth, int[] seen, int number)
    {
        float ax = at[0], ay = at[1], bx = at[3], by = at[4], cx = at[6], cy = at[7], area = (bx - ax) * (cy - ay) - (by - ay) * (cx - ax);
        if (area == 0f) return;
        int x0 = Math.Max(0, (int)Math.Ceiling(Math.Min(ax, Math.Min(bx, cx)) - 0.5f)), x1 = Math.Min(side - 1, (int)Math.Floor(Math.Max(ax, Math.Max(bx, cx)) - 0.5f));
        int y0 = Math.Max(0, (int)Math.Ceiling(Math.Min(ay, Math.Min(by, cy)) - 0.5f)), y1 = Math.Min(side - 1, (int)Math.Floor(Math.Max(ay, Math.Max(by, cy)) - 0.5f));
        for (int j = y0; j <= y1; j++)
            for (int i = x0; i <= x1; i++)
            {
                float x = i + 0.5f, y = j + 0.5f;
                float a = ((bx - x) * (cy - y) - (by - y) * (cx - x)) / area, b = ((cx - x) * (ay - y) - (cy - y) * (ax - x)) / area, c = 1f - a - b;
                if (a < 0f || b < 0f || c < 0f) continue;
                float z = a * at[2] + b * at[5] + c * at[8];
                if (z <= depth[j * side + i]) continue;
                depth[j * side + i] = z;
                seen[j * side + i] = number;
            }
    }

    /// <summary>
    /// The same for any triangles of these pieces (three corners each), with the pieces' own shapes as these triangles
    /// make them. Null when there is nothing that could hide anything.
    /// </summary>
    public bool[] FindHidden(List<int> corners, List<Piece> of, float margin)
    {
        var solids = new Dictionary<Piece, Solid>();
        for (int i = 0; i < of.Count; i++)
        {
            Piece piece = of[i];
            if (!piece.Closed || piece.IsLeaf || !source.Parts[piece.Part].Opaque) continue;
            if (!solids.TryGetValue(piece, out Solid solid)) solids[piece] = solid = new Solid();
            solid.Corners.Add(joined[corners[i * 3]]);
            solid.Corners.Add(joined[corners[i * 3 + 1]]);
            solid.Corners.Add(joined[corners[i * 3 + 2]]);
        }
        var list = new List<Solid>();
        foreach (Solid solid in solids.Values)
            if (solid.Prepare(source.Positions, margin)) list.Add(solid);
        if (list.Count < 2) return null;
        var hidden = new bool[of.Count];
        var near = new List<Solid>();
        float[] p = source.Positions;
        for (int i = 0; i < hidden.Length; i++)
        {
            int a = corners[i * 3] * 3, b = corners[i * 3 + 1] * 3, c = corners[i * 3 + 2] * 3;
            solids.TryGetValue(of[i], out Solid own);
            float x0 = Math.Min(p[a], Math.Min(p[b], p[c])), x1 = Math.Max(p[a], Math.Max(p[b], p[c]));
            float y0 = Math.Min(p[a + 1], Math.Min(p[b + 1], p[c + 1])), y1 = Math.Max(p[a + 1], Math.Max(p[b + 1], p[c + 1]));
            float z0 = Math.Min(p[a + 2], Math.Min(p[b + 2], p[c + 2])), z1 = Math.Max(p[a + 2], Math.Max(p[b + 2], p[c + 2]));
            near.Clear();
            foreach (Solid solid in list)
                if (solid != own && solid.Touches(x0, y0, z0, x1, y1, z1)) near.Add(solid);
            if (near.Count == 0) continue;

            Cross(p, corners[i * 3], corners[i * 3 + 1], corners[i * 3 + 2], out float nx, out float ny, out float nz);
            float length = (float)Math.Sqrt(nx * nx + ny * ny + nz * nz);
            if (!(length > 0f)) continue;
            if (inwards[of[i].Part]) length = -length;
            nx *= margin / length;
            ny *= margin / length;
            nz *= margin / length;
            // Points all over it, closer together than anything could look through between them.
            double e0 = Apart(p, a, b), e1 = Apart(p, b, c), e2 = Apart(p, c, a);
            int steps = (int)Math.Max(2, Math.Min(16, Math.Ceiling(Math.Max(e0, Math.Max(e1, e2)) / Math.Max(1e-6, 0.8 * margin))));
            bool all = true;
            for (int u = 0; u <= steps && all; u++)
                for (int v = 0; u + v <= steps && all; v++)
                {
                    float s = u / (float)steps, t = v / (float)steps, r = 1f - s - t;
                    float x = p[a] * r + p[b] * s + p[c] * t, y = p[a + 1] * r + p[b + 1] * s + p[c + 1] * t, z = p[a + 2] * r + p[b + 2] * s + p[c + 2] * t;
                    all = false;
                    foreach (Solid solid in near)
                    {
                        if (!solid.Holds(x, y, z) || !solid.Holds(x + nx, y + ny, z + nz)) continue;
                        all = true;
                        break;
                    }
                }
            hidden[i] = all;
        }
        return hidden;
    }

    private static double Apart(float[] p, int a, int b)
    {
        double x = p[a] - p[b], y = p[a + 1] - p[b + 1], z = p[a + 2] - p[b + 2];
        return Math.Sqrt(x * x + y * y + z * z);
    }

    /// <summary>A closed piece, and the question whether a point is inside it.</summary>
    private sealed class Solid
    {
        public readonly List<int> Corners = new List<int>();
        private float x0, y0, z0, x1, y1, z1;
        private readonly Side[] sides = { new Side(0.267, 0.931, 0.249), new Side(-0.624, 0.351, 0.698) };

        /// <summary>False when it is too small to hide anything.</summary>
        public bool Prepare(float[] p, float margin)
        {
            x0 = y0 = z0 = float.PositiveInfinity;
            x1 = y1 = z1 = float.NegativeInfinity;
            foreach (int v in Corners)
            {
                x0 = Math.Min(x0, p[v * 3]);
                x1 = Math.Max(x1, p[v * 3]);
                y0 = Math.Min(y0, p[v * 3 + 1]);
                y1 = Math.Max(y1, p[v * 3 + 1]);
                z0 = Math.Min(z0, p[v * 3 + 2]);
                z1 = Math.Max(z1, p[v * 3 + 2]);
            }
            if (Math.Min(x1 - x0, Math.Min(y1 - y0, z1 - z0)) < 2f * margin) return false;
            foreach (Side side in sides) side.Prepare(p, Corners);
            return true;
        }

        public bool Touches(float ax, float ay, float az, float bx, float by, float bz) =>
            ax < x1 && bx > x0 && ay < y1 && by > y0 && az < z1 && bz > z0;

        /// <summary>Asked from two sides: a ray that grazes an edge must not make a hole in a tree.</summary>
        public bool Holds(float x, float y, float z)
        {
            if (x <= x0 || x >= x1 || y <= y0 || y >= y1 || z <= z0 || z >= z1) return false;
            return sides[0].Inside(x, y, z) && sides[1].Inside(x, y, z);
        }

        /// <summary>The piece as seen along one direction: a point is inside when an odd number of its triangles lies in front of it.</summary>
        private sealed class Side
        {
            private readonly double dx, dy, dz, ux, uy, uz, vx, vy, vz;
            private double[] flat; // u, v, depth of the three corners
            private double u0, v0, cellU, cellV;
            private int count;
            private List<int>[] cells;

            public Side(double x, double y, double z)
            {
                double l = Math.Sqrt(x * x + y * y + z * z);
                dx = x / l;
                dy = y / l;
                dz = z / l;
                // Two directions across it.
                double ax = dy, ay = -dx, a = Math.Sqrt(ax * ax + ay * ay);
                ux = ax / a;
                uy = ay / a;
                uz = 0;
                vx = dy * uz - dz * uy;
                vy = dz * ux - dx * uz;
                vz = dx * uy - dy * ux;
            }

            public void Prepare(float[] p, List<int> corners)
            {
                int triangles = corners.Count / 3;
                flat = new double[triangles * 9];
                u0 = v0 = double.PositiveInfinity;
                double u1 = double.NegativeInfinity, v1 = double.NegativeInfinity;
                for (int i = 0; i < corners.Count; i++)
                {
                    double x = p[corners[i] * 3], y = p[corners[i] * 3 + 1], z = p[corners[i] * 3 + 2];
                    double u = flat[i * 3] = x * ux + y * uy + z * uz, v = flat[i * 3 + 1] = x * vx + y * vy + z * vz;
                    flat[i * 3 + 2] = x * dx + y * dy + z * dz;
                    u0 = Math.Min(u0, u);
                    u1 = Math.Max(u1, u);
                    v0 = Math.Min(v0, v);
                    v1 = Math.Max(v1, v);
                }
                count = Math.Max(1, Math.Min(32, (int)Math.Sqrt(triangles / 2.0)));
                cellU = Math.Max(1e-12, (u1 - u0) / count);
                cellV = Math.Max(1e-12, (v1 - v0) / count);
                cells = new List<int>[count * count];
                for (int t = 0; t < triangles; t++)
                {
                    int o = t * 9;
                    int i0 = Cell(Math.Min(flat[o], Math.Min(flat[o + 3], flat[o + 6])) - u0, cellU), i1 = Cell(Math.Max(flat[o], Math.Max(flat[o + 3], flat[o + 6])) - u0, cellU);
                    int j0 = Cell(Math.Min(flat[o + 1], Math.Min(flat[o + 4], flat[o + 7])) - v0, cellV), j1 = Cell(Math.Max(flat[o + 1], Math.Max(flat[o + 4], flat[o + 7])) - v0, cellV);
                    for (int j = j0; j <= j1; j++)
                        for (int i = i0; i <= i1; i++) (cells[j * count + i] ??= new List<int>()).Add(t);
                }
            }

            private int Cell(double at, double size) => Math.Max(0, Math.Min(count - 1, (int)(at / size)));

            public bool Inside(float x, float y, float z)
            {
                double u = x * ux + y * uy + z * uz, v = x * vx + y * vy + z * vz, depth = x * dx + y * dy + z * dz;
                List<int> here = cells[Cell(v - v0, cellV) * count + Cell(u - u0, cellU)];
                if (here == null) return false;
                bool inside = false;
                foreach (int t in here)
                {
                    int o = t * 9;
                    if (!Under(o, u, v)) continue;
                    // Where the ray goes through the triangle.
                    double au = flat[o + 3] - flat[o], av = flat[o + 4] - flat[o + 1], bu = flat[o + 6] - flat[o], bv = flat[o + 7] - flat[o + 1];
                    double area = au * bv - av * bu;
                    if (area == 0) continue;
                    double s = ((u - flat[o]) * bv - (v - flat[o + 1]) * bu) / area, r = (au * (v - flat[o + 1]) - av * (u - flat[o])) / area;
                    if (flat[o + 2] + s * (flat[o + 5] - flat[o + 2]) + r * (flat[o + 8] - flat[o + 2]) > depth) inside = !inside;
                }
                return inside;
            }

            /// <summary>Is a point in the triangle, seen flat? On an edge of two triangles it is in exactly one.</summary>
            private bool Under(int o, double u, double v)
            {
                bool inside = false;
                for (int k = 0; k < 3; k++)
                {
                    int a = o + k * 3, b = o + (k + 1) % 3 * 3;
                    double av = flat[a + 1], bv = flat[b + 1];
                    if (av > v == bv > v) continue;
                    // The same end first for both triangles of an edge, so that both get the same answer.
                    if (av > bv)
                    {
                        int swap = a;
                        a = b;
                        b = swap;
                    }
                    if (u < flat[a] + (v - flat[a + 1]) / (flat[b + 1] - flat[a + 1]) * (flat[b] - flat[a])) inside = !inside;
                }
                return inside;
            }
        }
    }
}

/// <summary>
/// How much of the sky a level of a tree covers: its shape on small pictures from several sides. What a level loses in
/// leaves, the ones that stay have to make up for.
/// </summary>
internal sealed class TreeOutline
{
    private const int Side = 160;

    private const int Views = 4;
    /// <summary>Covered pixels of every picture.</summary>
    private readonly int[] covered = new int[Views];

    /// <summary>
    /// How much it covers of what <paramref name="whole"/> does, 1: as much. Trees are mostly seen from the ground: the
    /// pictures from there (the even ones) count most.
    /// </summary>
    public float ShareOf(TreeOutline whole)
    {
        float sum = 0f, weight = 0f;
        for (int v = 0; v < Views; v++)
        {
            float much = v % 2 == 0 ? 8f : 1f;
            sum += much * covered[v] / Math.Max(1, whole.covered[v]);
            weight += much;
        }
        return sum / weight;
    }

    public static TreeOutline Of(TreeLevel level, float minX, float minY, float minZ, float maxX, float maxY, float maxZ)
    {
        var outline = new TreeOutline();
        float cx = 0.5f * (minX + maxX), cy = 0.5f * (minY + maxY), cz = 0.5f * (minZ + maxZ);
        float reach = 0.5f * (float)Math.Sqrt((maxX - minX) * (maxX - minX) + (maxY - minY) * (maxY - minY) + (maxZ - minZ) * (maxZ - minZ));
        if (!(reach > 0f)) return outline;
        // A little room around it: larger leaves may stick out.
        float scale = Side * 0.5f / (reach * 1.15f);
        var points = new float[level.VertexCount * 2];
        for (int view = 0; view < Views; view++)
        {
            double turn = view * 0.785 + 0.2, tilt = view % 2 == 0 ? 0.1 : 0.55;
            double ux = Math.Cos(turn), uz = Math.Sin(turn), vx = Math.Sin(turn) * Math.Sin(tilt), vy = Math.Cos(tilt), vz = -Math.Cos(turn) * Math.Sin(tilt);
            for (int v = 0; v < level.VertexCount; v++)
            {
                float x = level.Positions[v * 3] - cx, y = level.Positions[v * 3 + 1] - cy, z = level.Positions[v * 3 + 2] - cz;
                points[v * 2] = (float)(x * ux + z * uz) * scale + Side * 0.5f;
                points[v * 2 + 1] = (float)(x * vx + y * vy + z * vz) * scale + Side * 0.5f;
            }
            var picture = new bool[Side * Side];
            foreach (int[] triangles in level.Triangles)
                for (int i = 0; i + 2 < triangles.Length; i += 3) outline.Fill(picture, view, points, triangles[i], triangles[i + 1], triangles[i + 2]);
        }
        return outline;
    }

    private void Fill(bool[] picture, int view, float[] p, int a, int b, int c)
    {
        float ax = p[a * 2], ay = p[a * 2 + 1], bx = p[b * 2], by = p[b * 2 + 1], cx = p[c * 2], cy = p[c * 2 + 1];
        float area = (bx - ax) * (cy - ay) - (by - ay) * (cx - ax);
        if (area == 0f) return;
        if (area < 0f)
        {
            float x = bx, y = by;
            bx = cx;
            by = cy;
            cx = x;
            cy = y;
        }
        int x0 = Math.Max(0, (int)Math.Ceiling(Math.Min(ax, Math.Min(bx, cx)) - 0.5f)), x1 = Math.Min(Side - 1, (int)Math.Floor(Math.Max(ax, Math.Max(bx, cx)) - 0.5f));
        int y0 = Math.Max(0, (int)Math.Ceiling(Math.Min(ay, Math.Min(by, cy)) - 0.5f)), y1 = Math.Min(Side - 1, (int)Math.Floor(Math.Max(ay, Math.Max(by, cy)) - 0.5f));
        for (int j = y0; j <= y1; j++)
            for (int i = x0; i <= x1; i++)
            {
                if (picture[j * Side + i]) continue;
                float x = i + 0.5f, y = j + 0.5f;
                if ((bx - ax) * (y - ay) - (by - ay) * (x - ax) < 0f || (cx - bx) * (y - by) - (cy - by) * (x - bx) < 0f || (ax - cx) * (y - cy) - (ay - cy) * (x - cx) < 0f) continue;
                picture[j * Side + i] = true;
                covered[view]++;
            }
    }
}
