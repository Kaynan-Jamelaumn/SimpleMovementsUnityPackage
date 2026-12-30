using System;
using System.Collections.Generic;

/// <summary>
/// Reads the blades out of a tuft's mesh and builds its simpler levels of detail. A general mesh simplifier does badly on
/// grass - a blade is a few triangles, and losing one loses the blade - so this one knows what a blade is: rows of
/// vertices from the root to the tip. The levels are
/// <list type="number">
/// <item>the tuft as modelled;</item>
/// <item>every blade as a flat ribbon with all its rows (the ridge along its middle goes);</item>
/// <item>every blade as three triangles: base, widest place, tip;</item>
/// <item>a part of the blades, one triangle each, wider so the tuft covers as much as before.</item>
/// </list>
/// Every vertex also carries where it lies in the <b>next</b> level's shape. The shader slides it there over the last part
/// of a level's range, so the next mesh takes over when both are the same shape: nothing pops, and nothing has to be drawn
/// twice or dithered to hide it. Blades that the next level drops narrow to nothing on the way.
/// <para>Every vertex knows how far it is from the middle of its blade (its side), so the shader can widen blades without
/// spreading the tuft. All levels keep the width the tuft shows on average from every side.</para>
/// Pure C# (no UnityEngine types), unit-tested outside Unity (see GrassBladesTests).
/// </summary>
public static class GrassBlades
{
    public sealed class Options
    {
        /// <summary>How far the points of the blades may be from their true places (root mean square) when a simpler mesh takes over, in pixels (1080 lines, 60 degrees).</summary>
        public float PixelError = 1f;
        /// <summary>Share of the blades the last level keeps.</summary>
        public float FarBlades = 0.4f;
        /// <summary>Widest a widened blade may look when the last level takes over, in pixels.</summary>
        public float FarPixels = 1.25f;
    }

    /// <summary>One level of detail, as plain lists for a mesh.</summary>
    public sealed class Level
    {
        /// <summary>x, y, z per vertex.</summary>
        public float[] Positions;
        /// <summary>From the middle of the blade to the vertex: x, y, z per vertex.</summary>
        public float[] Sides;
        /// <summary>The same two for the vertex's place in the next level's shape (its own place on the last level).</summary>
        public float[] NextPositions, NextSides;
        /// <summary>u, v, height along the blade 0..1, a number 0..1 for the blade.</summary>
        public float[] Coords;
        public int[] Triangles;
        public int Blades;
        /// <summary>Average width of a blade seen from all sides, metres.</summary>
        public float BladeWidth;
        /// <summary>Effective distance (see <see cref="GrassMath"/>) at which the next level takes over; 0 on the last one.</summary>
        public float HandOver;

        public int VertexCount => Positions.Length / 3;
        public int TriangleCount => Triangles.Length / 3;
    }

    public sealed class Result
    {
        /// <summary>Why the mesh is not a tuft of blades; null when it is.</summary>
        public string Problem;
        public Level[] Levels;
        /// <summary>Top of the tuft above its origin, and its farthest point from the vertical axis, metres.</summary>
        public float Height, Radius;
        /// <summary>Lowest point (blades often start a little below the ground).</summary>
        public float Bottom;
        public bool Ok => Problem == null;
        /// <summary>
        /// Surely grass: several blades that are open at their sides, pointed, and rise from the ground. Posts, pipes and
        /// planks are long and thin too: a search through a scene must not take them for tufts.
        /// </summary>
        public bool LikeGrass;
    }

    private const int MaxRowVertices = 6;
    private const int Directions = 24;

    private struct Row
    {
        public double T;             // 0 at the root, 1 at the tip
        public double X, Y, Z;       // the middle of the blade
        public double SX, SY, SZ;    // from there to one edge (zero: a point)
        public double V;             // height coordinate
        public double Half => Math.Sqrt(SX * SX + SY * SY + SZ * SZ);
    }

    private sealed class Blade
    {
        public int[] Vertices;       // welded vertices
        public double[] VertexT, Across;
        public Row[] VertexRow;
        public int[] Triangles;      // indices into Vertices
        public Row[] Rows;
        public double Length, Coverage, U;
        public float Random;
        public bool Open, Pointed;
    }

    /// <summary>
    /// Builds the levels of a tuft. <paramref name="positions"/> are x, y, z per vertex with the ground at y = 0 and up
    /// +y; <paramref name="uvs"/> are u, v per vertex, or null.
    /// </summary>
    public static Result Build(float[] positions, float[] uvs, int[] triangles, Options options = null)
    {
        options = options ?? new Options();
        var result = new Result();
        result.Problem = Read(positions, uvs, triangles, out List<Blade> blades, out double[] points, out double[] heights);
        if (result.Problem != null) return result;

        double height = 0, radius = 0, bottom = double.MaxValue;
        for (int i = 0; i < points.Length; i += 3)
        {
            height = Math.Max(height, points[i + 1]);
            bottom = Math.Min(bottom, points[i + 1]);
            radius = Math.Max(radius, Math.Sqrt(points[i] * points[i] + points[i + 2] * points[i + 2]));
        }
        result.Height = (float)height;
        result.Radius = (float)radius;
        result.Bottom = (float)bottom;
        int like = 0;
        foreach (Blade b in blades)
        {
            double top = 0, root = b.Rows[0].Y;
            foreach (Row r in b.Rows) top = Math.Max(top, r.Y - root);
            if (b.Pointed && top > b.Length * 0.25 && root < bottom + (height - bottom) * 0.3) like++;
        }
        result.LikeGrass = blades.Count >= 3 && like >= blades.Count * 0.8 && blades.TrueForAll(b => b.Open);

        // The shapes of every blade, one per level (null: the blade is not in that level).
        var all = new List<Row[][]> { null, Shapes(blades, Ribbon), Shapes(blades, Bent) };
        List<int> kept = Spread(blades, options.FarBlades);
        double coverage = 0, keptCoverage = 0;
        foreach (Blade b in blades) coverage += b.Coverage;
        foreach (int i in kept) keptCoverage += blades[i].Coverage;
        double wider = keptCoverage > 0 ? coverage / keptCoverage : 1;
        Row[][] straight = Shapes(blades, Straight), last = new Row[blades.Count][];
        foreach (int i in kept) last[i] = Scaled(straight[i], wider);
        all.Add(last);

        // Levels that save less than a quarter of the triangles are not worth another draw call.
        var use = new List<int> { 0 };
        int before = 0;
        foreach (Blade b in blades) before += b.Triangles.Length / 3;
        for (int l = 1; l < all.Count; l++)
        {
            int count = 0;
            foreach (Row[] rows in all[l]) count += RibbonTriangles(rows);
            if (count <= 0 || count > before * 0.75) continue;
            use.Add(l);
            before = count;
        }

        // Where level a may hand over to level b: as soon as nobody can tell their shapes apart.
        double HandOver(int a, int b)
        {
            bool drops = b == all.Count - 1;
            // Without the extra width that stands in for the dropped blades: that is no error.
            double error = Difference(blades, points, a == 0 ? null : all[a], drops ? straight : all[b], all[b]);
            double at = error * GrassMath.ReferenceFocal / Math.Max(0.05f, options.PixelError);
            if (drops && wider > 1.01) at = Math.Max(at, Width(blades, last) * GrassMath.ReferenceFocal / Math.Max(0.1f, options.FarPixels));
            return Math.Max(1.0, at);
        }

        // Nor are levels that would be in use for a few steps only.
        for (int i = 1; i < use.Count - 1;)
            if (HandOver(use[i], use[i + 1]) < 1.5 * HandOver(use[i - 1], use[i])) use.RemoveAt(i);
            else i++;

        result.Levels = new Level[use.Count];
        double handOver = 0;
        for (int i = 0; i < use.Count; i++)
        {
            Row[][] next = i + 1 < use.Count ? all[use[i + 1]] : null;
            Level level = i == 0 ? Original(blades, points, heights, next) : Ribbons(blades, all[use[i]], next);
            level.BladeWidth = (float)Width(blades, i == 0 ? null : all[use[i]]);
            if (next != null) level.HandOver = (float)(handOver = Math.Max(HandOver(use[i], use[i + 1]), handOver * 1.3));
            result.Levels[i] = level;
        }
        return result;
    }

    /// <summary>The average width of a blade of these shapes (null: as modelled), seen from all sides.</summary>
    private static double Width(List<Blade> blades, Row[][] shapes)
    {
        double total = 0;
        int count = 0;
        for (int b = 0; b < blades.Count; b++)
        {
            if (shapes != null && shapes[b] == null) continue;
            total += (shapes == null ? blades[b].Coverage : Coverage(shapes[b], blades[b].Length)) / blades[b].Length;
            count++;
        }
        return total / Math.Max(1, count);
    }

    // ------------------------------------------------------------------ reading the blades

    private static string Read(float[] positions, float[] uvs, int[] triangles, out List<Blade> blades, out double[] points, out double[] heights)
    {
        blades = new List<Blade>();
        points = null;
        heights = null;
        if (positions == null || positions.Length < 9 || triangles == null || triangles.Length < 3) return "the mesh is empty";
        int n = positions.Length / 3;
        if (uvs != null && uvs.Length < n * 2) uvs = null;

        // Vertices split only for their UV, normal or colour are one point of the blade.
        var weld = new Dictionary<(float, float, float), int>();
        var remap = new int[n];
        var px = new List<double>();
        var uvSum = new List<double>();
        var uvCount = new List<int>();
        for (int i = 0; i < n; i++)
        {
            float x = positions[i * 3] + 0f, y = positions[i * 3 + 1] + 0f, z = positions[i * 3 + 2] + 0f;
            if (float.IsNaN(x + y + z) || float.IsInfinity(x + y + z)) return "the mesh has a vertex that is not a number";
            var key = (x, y, z);
            if (!weld.TryGetValue(key, out int at))
            {
                at = uvCount.Count;
                weld[key] = at;
                px.Add(x); px.Add(y); px.Add(z);
                uvSum.Add(0); uvSum.Add(0);
                uvCount.Add(0);
            }
            remap[i] = at;
            if (uvs != null)
            {
                uvSum[at * 2] += uvs[i * 2];
                uvSum[at * 2 + 1] += uvs[i * 2 + 1];
            }
            uvCount[at]++;
        }
        points = px.ToArray();
        int count = uvCount.Count;
        var u = new double[count];
        var v = new double[count];
        for (int i = 0; i < count; i++)
        {
            u[i] = uvSum[i * 2] / uvCount[i];
            v[i] = uvSum[i * 2 + 1] / uvCount[i];
        }

        // Every blade is a piece of its own.
        var parent = new int[count];
        for (int i = 0; i < count; i++) parent[i] = i;
        int Find(int i)
        {
            while (parent[i] != i) i = parent[i] = parent[parent[i]];
            return i;
        }
        var seen = new HashSet<(int, int, int)>();
        var kept = new List<int>();
        for (int i = 0; i + 2 < triangles.Length; i += 3)
        {
            int a = triangles[i], b = triangles[i + 1], c = triangles[i + 2];
            if (a < 0 || b < 0 || c < 0 || a >= n || b >= n || c >= n) return "the mesh has a triangle without a vertex";
            a = remap[a]; b = remap[b]; c = remap[c];
            if (a == b || b == c || a == c) continue;
            int lo = Math.Min(a, Math.Min(b, c)), hi = Math.Max(a, Math.Max(b, c)), mid = a + b + c - lo - hi;
            if (!seen.Add((lo, mid, hi))) continue; // back faces modelled as a second sheet: the shader draws both sides
            kept.Add(a); kept.Add(b); kept.Add(c);
            parent[Find(a)] = Find(b);
            parent[Find(b)] = Find(c);
        }
        var pieces = new Dictionary<int, List<int>>();
        var order = new List<int>();
        for (int i = 0; i < kept.Count; i += 3)
        {
            int root = Find(kept[i]);
            if (!pieces.TryGetValue(root, out List<int> list))
            {
                pieces[root] = list = new List<int>();
                order.Add(root);
            }
            list.Add(kept[i]); list.Add(kept[i + 1]); list.Add(kept[i + 2]);
        }
        if (order.Count == 0) return "the mesh has no triangles";

        bool vIsHeight = uvs != null;
        double longest = 0;
        for (int i = 0; i < order.Count; i++)
        {
            string problem = ReadBlade(pieces[order[i]], points, u, v, out Blade blade);
            if (problem != null) return problem;
            blade.Random = (float)((i * 0.6180339887 + 0.5) % 1.0);
            blades.Add(blade);
            longest = Math.Max(longest, blade.Length);
            // The texture's v runs up the blade: the height the artist meant. Otherwise the length is used.
            for (int r = 1; r < blade.Rows.Length; r++)
                if (blade.Rows[r].V < blade.Rows[r - 1].V + 1e-3) vIsHeight = false;
            if (blade.Rows[blade.Rows.Length - 1].V - blade.Rows[0].V < 0.3) vIsHeight = false;
            if (blade.Rows[0].V < -0.1 || blade.Rows[blade.Rows.Length - 1].V > 1.1) vIsHeight = false;
        }
        heights = new double[count];
        foreach (Blade b in blades)
        {
            if (!vIsHeight)
                for (int r = 0; r < b.Rows.Length; r++) b.Rows[r].V = b.Rows[r].T * b.Length / longest;
            for (int i = 0; i < b.Vertices.Length; i++)
                heights[b.Vertices[i]] = vIsHeight ? v[b.Vertices[i]] : b.VertexT[i] * b.Length / longest;
        }
        return null;
    }

    private static string ReadBlade(List<int> piece, double[] points, double[] u, double[] v, out Blade blade)
    {
        blade = null;
        var vertices = new List<int>();
        var local = new Dictionary<int, int>();
        foreach (int i in piece)
            if (!local.ContainsKey(i))
            {
                local[i] = vertices.Count;
                vertices.Add(i);
            }
        int n = vertices.Count;
        var next = new HashSet<int>[n];
        for (int i = 0; i < n; i++) next[i] = new HashSet<int>();
        var tris = new int[piece.Count];
        var edges = new Dictionary<(int, int), int>(); // how many triangles share an edge
        void Edge(int a, int b)
        {
            next[a].Add(b);
            next[b].Add(a);
            var key = a < b ? (a, b) : (b, a);
            edges.TryGetValue(key, out int shared);
            edges[key] = shared + 1;
        }
        for (int i = 0; i < piece.Count; i += 3)
        {
            int a = local[piece[i]], b = local[piece[i + 1]], c = local[piece[i + 2]];
            tris[i] = a; tris[i + 1] = b; tris[i + 2] = c;
            Edge(a, b);
            Edge(b, c);
            Edge(c, a);
        }

        // Rows: the root (the lowest point, and its neighbours at the same height), then everything one edge farther on.
        int lowest = 0;
        double low = double.MaxValue, high = double.MinValue;
        for (int i = 0; i < n; i++)
        {
            double y = points[vertices[i] * 3 + 1];
            high = Math.Max(high, y);
            if (y < low) { low = y; lowest = i; }
        }
        var depth = new int[n];
        for (int i = 0; i < n; i++) depth[i] = -1;
        var queue = new Queue<int>();
        depth[lowest] = 0;
        var front = new Queue<int>();
        front.Enqueue(lowest);
        queue.Enqueue(lowest);
        while (front.Count > 0)
            foreach (int j in next[front.Dequeue()])
                if (depth[j] < 0 && points[vertices[j] * 3 + 1] - low <= (high - low) * 0.06)
                {
                    depth[j] = 0;
                    front.Enqueue(j);
                    queue.Enqueue(j);
                }
        int rows = 0;
        while (queue.Count > 0)
        {
            int i = queue.Dequeue();
            rows = Math.Max(rows, depth[i] + 1);
            foreach (int j in next[i])
                if (depth[j] < 0)
                {
                    depth[j] = depth[i] + 1;
                    queue.Enqueue(j);
                }
        }
        if (rows < 2) return "a part of the mesh lies flat on the ground: not a blade";

        blade = new Blade { Vertices = vertices.ToArray(), Triangles = tris, Rows = new Row[rows], VertexT = new double[n], Across = new double[n], VertexRow = new Row[n] };
        var members = new List<int>[rows];
        for (int r = 0; r < rows; r++) members[r] = new List<int>();
        for (int i = 0; i < n; i++) members[depth[i]].Add(i);
        double widest = 0;
        for (int r = 0; r < rows; r++)
        {
            List<int> row = members[r];
            if (row.Count > MaxRowVertices) return "a part of the mesh is too wide or too detailed to be a blade";
            int a = row[0], b = row[0];
            double far = 0, vSum = 0;
            foreach (int i in row)
            {
                vSum += v[vertices[i]];
                foreach (int j in row)
                {
                    double d = Distance(points, vertices[i], vertices[j]);
                    if (d > far) { far = d; a = i; b = j; }
                }
            }
            int pa = vertices[a] * 3, pb = vertices[b] * 3;
            var at = new Row
            {
                X = (points[pa] + points[pb]) * 0.5, Y = (points[pa + 1] + points[pb + 1]) * 0.5, Z = (points[pa + 2] + points[pb + 2]) * 0.5,
                SX = (points[pb] - points[pa]) * 0.5, SY = (points[pb + 1] - points[pa + 1]) * 0.5, SZ = (points[pb + 2] - points[pa + 2]) * 0.5,
                V = vSum / row.Count
            };
            if (r > 0)
            {
                // The same edge stays on the same side all the way up.
                for (int q = r - 1; q >= 0; q--)
                {
                    Row p = blade.Rows[q];
                    if (p.Half <= 1e-9) continue;
                    if (p.SX * at.SX + p.SY * at.SY + p.SZ * at.SZ < 0) { at.SX = -at.SX; at.SY = -at.SY; at.SZ = -at.SZ; }
                    break;
                }
                Row prev = blade.Rows[r - 1];
                blade.Length += Math.Sqrt(Sq(at.X - prev.X) + Sq(at.Y - prev.Y) + Sq(at.Z - prev.Z));
            }
            at.T = blade.Length;
            widest = Math.Max(widest, far);
            blade.Rows[r] = at;
        }
        if (!(blade.Length > 0) || blade.Length < widest * 2) return "a part of the mesh is as wide as it is long: not a blade";
        for (int r = 0; r < rows; r++) blade.Rows[r].T /= blade.Length;

        // A sheet has edges of its own along both sides, all the way up; a post has none.
        int along = 0;
        foreach (KeyValuePair<(int, int), int> edge in edges)
            if (edge.Value == 1 && depth[edge.Key.Item1] != depth[edge.Key.Item2]) along++;
        blade.Open = along >= rows - 1;
        blade.Pointed = blade.Rows[rows - 1].Half * 2 <= widest * 0.6;

        double uSum = 0;
        for (int i = 0; i < n; i++)
        {
            Row r = blade.Rows[depth[i]];
            int p = vertices[i] * 3;
            double half2 = r.SX * r.SX + r.SY * r.SY + r.SZ * r.SZ;
            double across = half2 > 1e-14 ? ((points[p] - r.X) * r.SX + (points[p + 1] - r.Y) * r.SY + (points[p + 2] - r.Z) * r.SZ) / half2 : 0;
            blade.VertexT[i] = r.T;
            blade.Across[i] = Math.Max(-1, Math.Min(1, across));
            blade.VertexRow[i] = r;
            uSum += u[vertices[i]];
        }
        blade.U = uSum / n;

        // The width it shows from the side, over all directions around it: a ridge keeps a blade from vanishing edge-on.
        double before = 0;
        for (int r = 0; r < rows; r++)
        {
            double width = 0;
            for (int d = 0; d < Directions; d++)
            {
                double angle = Math.PI * d / Directions, cos = Math.Cos(angle), sin = Math.Sin(angle), min = double.MaxValue, max = double.MinValue;
                foreach (int i in members[r])
                {
                    double at = points[vertices[i] * 3] * cos + points[vertices[i] * 3 + 2] * sin;
                    min = Math.Min(min, at);
                    max = Math.Max(max, at);
                }
                width += max - min;
            }
            width /= Directions;
            if (r > 0) blade.Coverage += (before + width) * 0.5 * (blade.Rows[r].T - blade.Rows[r - 1].T) * blade.Length;
            before = width;
        }
        return blade.Coverage > 0 ? null : "a part of the mesh has no width";
    }

    private static double Distance(double[] points, int a, int b) =>
        Math.Sqrt(Sq(points[a * 3] - points[b * 3]) + Sq(points[a * 3 + 1] - points[b * 3 + 1]) + Sq(points[a * 3 + 2] - points[b * 3 + 2]));

    private static double Sq(double v) => v * v;

    // ------------------------------------------------------------------ the simpler shapes

    private static Row[][] Shapes(List<Blade> blades, Func<Blade, Row[]> shape)
    {
        var rows = new Row[blades.Count][];
        for (int i = 0; i < blades.Count; i++)
        {
            Row[] made = shape(blades[i]);
            double coverage = Coverage(made, blades[i].Length);
            rows[i] = coverage > 0 ? Scaled(made, blades[i].Coverage / coverage) : made;
        }
        return rows;
    }

    private static Row[] Scaled(Row[] rows, double by)
    {
        var scaled = (Row[])rows.Clone();
        for (int i = 0; i < scaled.Length; i++) { scaled[i].SX *= by; scaled[i].SY *= by; scaled[i].SZ *= by; }
        return scaled;
    }

    /// <summary>The average width a flat ribbon shows from all sides, times its length.</summary>
    private static double Coverage(Row[] rows, double length)
    {
        if (rows == null) return 0;
        double sum = 0;
        for (int r = 1; r < rows.Length; r++) sum += (Seen(rows[r - 1]) + Seen(rows[r])) * 0.5 * (rows[r].T - rows[r - 1].T);
        return sum * length;
    }

    private static double Seen(in Row r) => 2 * Math.Sqrt(r.SX * r.SX + r.SZ * r.SZ) * 2 / Math.PI;

    private static Row[] Ribbon(Blade b) => (Row[])b.Rows.Clone();

    /// <summary>Base, one place in between, tip: the place that keeps the blade nearest to its real shape.</summary>
    private static Row[] Bent(Blade b)
    {
        Row[] rows = b.Rows;
        int last = rows.Length - 1;
        if (last < 2) return (Row[])rows.Clone();
        Row[] best = null;
        double bestError = double.MaxValue;
        for (int m = 1; m < last; m++)
        {
            double t = rows[m].T;
            if (t < 0.15 || t > 0.85) if (last > 2 && best != null) continue;
            double below = 0, above = 0;
            for (int r = 1; r <= last; r++)
            {
                double area = (rows[r - 1].Half + rows[r].Half) * 0.5 * (rows[r].T - rows[r - 1].T);
                if (r <= m) below += area; else above += area;
            }
            double middle = 2 * above / Math.Max(1e-6, 1 - t), foot = Math.Max(0.25 * middle, 2 * below / Math.Max(1e-6, t) - middle);
            var made = new[] { rows[0], rows[m], rows[last] };
            Direct(ref made[1], rows, m, middle);
            Direct(ref made[0], rows, m, foot);
            made[2].SX = made[2].SY = made[2].SZ = 0;
            double error = 0;
            foreach (Row r in rows)
            {
                Row at = Along(made, r.T);
                error = Math.Max(error, Math.Sqrt(Sq(at.X - r.X) + Sq(at.Y - r.Y) + Sq(at.Z - r.Z)) + 0.5 * Math.Abs(at.Half - r.Half));
            }
            if (error < bestError) { bestError = error; best = made; }
        }
        return best ?? (Row[])rows.Clone();
    }

    /// <summary>One triangle: a base and a tip.</summary>
    private static Row[] Straight(Blade b)
    {
        Row[] rows = b.Rows;
        int last = rows.Length - 1, wide = 0;
        double area = 0;
        for (int r = 0; r <= last; r++)
        {
            if (rows[r].Half > rows[wide].Half) wide = r;
            if (r > 0) area += (rows[r - 1].Half + rows[r].Half) * 0.5 * (rows[r].T - rows[r - 1].T);
        }
        var made = new[] { rows[0], rows[last] };
        Direct(ref made[0], rows, wide, 2 * area);
        made[1].SX = made[1].SY = made[1].SZ = 0;
        return made;
    }

    /// <summary>Gives a row the direction of row <paramref name="from"/> (or the nearest one with a width) and a half width.</summary>
    private static void Direct(ref Row row, Row[] rows, int from, double half)
    {
        int at = from;
        for (int step = 0; step < rows.Length && rows[at].Half <= 1e-9; step++) at = (at + 1) % rows.Length;
        double h = rows[at].Half;
        double k = h > 1e-9 ? half / h : 0;
        row.SX = rows[at].SX * k;
        row.SY = rows[at].SY * k;
        row.SZ = rows[at].SZ * k;
    }

    /// <summary>The shape at <paramref name="t"/>: straight lines between the rows.</summary>
    private static Row Along(Row[] rows, double t)
    {
        int r = 1;
        while (r < rows.Length - 1 && rows[r].T < t) r++;
        Row a = rows[r - 1], b = rows[r];
        double k = b.T > a.T ? Math.Max(0, Math.Min(1, (t - a.T) / (b.T - a.T))) : 0;
        return new Row
        {
            T = t, X = a.X + (b.X - a.X) * k, Y = a.Y + (b.Y - a.Y) * k, Z = a.Z + (b.Z - a.Z) * k,
            SX = a.SX + (b.SX - a.SX) * k, SY = a.SY + (b.SY - a.SY) * k, SZ = a.SZ + (b.SZ - a.SZ) * k, V = a.V + (b.V - a.V) * k
        };
    }

    /// <summary>The blades to keep, spread over the tuft: each next one is far from the ones before it, wide ones first.</summary>
    private static List<int> Spread(List<Blade> blades, float share)
    {
        int n = blades.Count, count = Math.Max(Math.Min(3, n), (int)Math.Round(n * GrassMath.Clamp(share, 0.05f, 1f, 0.4f)));
        var kept = new List<int>();
        double widest = 0;
        int first = 0;
        for (int i = 0; i < n; i++)
            if (blades[i].Coverage > widest) { widest = blades[i].Coverage; first = i; }
        kept.Add(first);
        while (kept.Count < count)
        {
            int best = -1;
            double bestScore = -1;
            for (int i = 0; i < n; i++)
            {
                if (kept.Contains(i)) continue;
                Row a = Along(blades[i].Rows, 0.6);
                double near = double.MaxValue;
                foreach (int k in kept)
                {
                    Row b = Along(blades[k].Rows, 0.6);
                    near = Math.Min(near, Sq(a.X - b.X) + Sq(a.Z - b.Z));
                }
                double score = Math.Sqrt(near) * Math.Sqrt(blades[i].Coverage / widest);
                if (score > bestScore) { bestScore = score; best = i; }
            }
            kept.Add(best);
        }
        kept.Sort();
        return kept;
    }

    /// <summary>
    /// How far this level's points are from their places in the next one, over the blades both have: the root of the mean
    /// square, which is what the eye gets of a tuft whose every blade is off by a little and one by more.
    /// </summary>
    private static double Difference(List<Blade> blades, double[] points, Row[][] now, Row[][] next, Row[][] present)
    {
        double sum = 0;
        int count = 0;
        for (int b = 0; b < blades.Count; b++)
        {
            if (present[b] == null) continue;
            Blade blade = blades[b];
            if (now == null)
                for (int i = 0; i < blade.Vertices.Length; i++)
                {
                    int p = blade.Vertices[i] * 3;
                    if (points[p + 1] < 0) continue; // under the ground
                    Row to = Along(next[b], blade.VertexT[i]);
                    double s = blade.Across[i];
                    sum += Sq(points[p] - to.X - to.SX * s) + Sq(points[p + 1] - to.Y - to.SY * s) + Sq(points[p + 2] - to.Z - to.SZ * s);
                    count++;
                }
            else
                foreach (Row r in now[b])
                {
                    if (r.Y < 0) continue;
                    Row to = Along(next[b], r.T);
                    for (int s = -1; s <= 1; s += 2)
                        sum += Sq(r.X + r.SX * s - to.X - to.SX * s) + Sq(r.Y + r.SY * s - to.Y - to.SY * s) + Sq(r.Z + r.SZ * s - to.Z - to.SZ * s);
                    count += 2;
                }
        }
        return count > 0 ? Math.Sqrt(sum / count) : 0;
    }

    // ------------------------------------------------------------------ meshes

    private sealed class Writer
    {
        public readonly List<float> Positions = new List<float>(), Sides = new List<float>(), NextPositions = new List<float>(), NextSides = new List<float>(), Coords = new List<float>();
        public readonly List<int> Triangles = new List<int>();
        public int Count;

        /// <summary>A vertex of the shape at <paramref name="row"/>, <paramref name="ox"/>.. from its middle, going to <paramref name="across"/> on the next shape.</summary>
        public int Add(in Row row, double ox, double oy, double oz, double across, Row[] next, bool hasNext, double u, double height, float random)
        {
            Positions.Add((float)(row.X + ox)); Positions.Add((float)(row.Y + oy)); Positions.Add((float)(row.Z + oz));
            Sides.Add((float)ox); Sides.Add((float)oy); Sides.Add((float)oz);
            Row to = row;
            double nx = ox, ny = oy, nz = oz;
            if (next != null)
            {
                to = Along(next, row.T);
                nx = to.SX * across; ny = to.SY * across; nz = to.SZ * across;
            }
            else if (hasNext) nx = ny = nz = 0; // the next level does without this blade: it narrows to a line
            NextPositions.Add((float)(to.X + nx)); NextPositions.Add((float)(to.Y + ny)); NextPositions.Add((float)(to.Z + nz));
            NextSides.Add((float)nx); NextSides.Add((float)ny); NextSides.Add((float)nz);
            Coords.Add((float)u); Coords.Add((float)height); Coords.Add((float)row.T); Coords.Add(random);
            return Count++;
        }

        public Level Finish(int blades) => new Level
        {
            Positions = Positions.ToArray(), Sides = Sides.ToArray(), NextPositions = NextPositions.ToArray(), NextSides = NextSides.ToArray(),
            Coords = Coords.ToArray(), Triangles = Triangles.ToArray(), Blades = blades
        };
    }

    private static Level Original(List<Blade> blades, double[] points, double[] heights, Row[][] next)
    {
        var w = new Writer();
        for (int b = 0; b < blades.Count; b++)
        {
            Blade blade = blades[b];
            int first = w.Count;
            for (int i = 0; i < blade.Vertices.Length; i++)
            {
                Row r = blade.VertexRow[i];
                int p = blade.Vertices[i] * 3;
                w.Add(r, points[p] - r.X, points[p + 1] - r.Y, points[p + 2] - r.Z, blade.Across[i], next?[b], next != null, blade.U, heights[blade.Vertices[i]], blade.Random);
            }
            foreach (int t in blade.Triangles) w.Triangles.Add(first + t);
        }
        return w.Finish(blades.Count);
    }

    private static Level Ribbons(List<Blade> blades, Row[][] shapes, Row[][] next)
    {
        var w = new Writer();
        int count = 0;
        for (int b = 0; b < blades.Count; b++)
        {
            Row[] rows = shapes[b];
            if (rows == null) continue;
            count++;
            Row[] to = next?[b];
            double u = blades[b].U;
            float random = blades[b].Random;
            int left = -1, right = -1;
            for (int r = 0; r < rows.Length; r++)
            {
                Row at = rows[r];
                // A pointed root is still two vertices when the next shape opens it into an edge.
                bool point = at.Half <= 1e-9 && !(to != null && Along(to, at.T).Half > 1e-9);
                int l = w.Add(at, -at.SX, -at.SY, -at.SZ, -1, to, next != null, u, at.V, random);
                int k = point ? l : w.Add(at, at.SX, at.SY, at.SZ, 1, to, next != null, u, at.V, random);
                if (r > 0)
                {
                    if (left != right) { w.Triangles.Add(left); w.Triangles.Add(right); w.Triangles.Add(k); }
                    if (l != k) { w.Triangles.Add(left); w.Triangles.Add(k); w.Triangles.Add(l); }
                }
                left = l;
                right = k;
            }
        }
        return w.Finish(count);
    }

    private static int RibbonTriangles(Row[] rows)
    {
        if (rows == null) return 0;
        int count = 0;
        for (int r = 1; r < rows.Length; r++) count += (rows[r - 1].Half > 1e-9 ? 1 : 0) + (rows[r].Half > 1e-9 ? 1 : 0);
        return count;
    }
}
