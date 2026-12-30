using System;
using System.Collections.Generic;

/// <summary>
/// Pure C# mesh simplifier used to build LOD meshes. It uses no UnityEngine
/// types, so it is unit-tested outside Unity (see MeshSimplifierTests).
///
/// How it works: every vertex keeps a quadric (the sum of the planes of the
/// triangles around it, weighted by area). The cheapest edges are collapsed
/// first, where a collapse moves one vertex onto a neighbouring vertex
/// ("half-edge collapse"). Because vertices only ever move onto other existing
/// vertices, the result references a subset of the original vertices: no new
/// vertices are made and UVs, normals, colours, bone weights and blend shapes
/// are never blended.
///
/// What it protects:
/// - Open borders, UV or normal seams and material (submesh) borders. Their
///   vertices only slide along their own border or seam, and extra planes hold
///   the border's shape, so seams do not tear and holes do not close.
/// - Vertices where more than two attribute sets meet, and vertices on an edge
///   that more than two triangles share, never move.
/// - A collapse is refused when it would flip or squash a triangle, make an
///   edge that more than two triangles share, or duplicate a triangle.
///
/// The error is measured in a copy of the mesh scaled so its largest bounds
/// side is 1, so <see cref="Options.MaxError"/> is a fraction of the mesh size.
/// </summary>
public static class MeshSimplifier
{
    public sealed class Options
    {
        /// <summary>Wanted triangle count as a fraction of the input. Used when TargetTriangles is 0.</summary>
        public float TargetRatio = 0.5f;

        /// <summary>Wanted triangle count. 0 means use TargetRatio.</summary>
        public int TargetTriangles;

        /// <summary>
        /// Largest allowed error, as a fraction of the mesh's largest bounds side
        /// (0.02 = 2%). Simplification stops early rather than go above it.
        /// 0 or less means no limit.
        /// </summary>
        public float MaxError = 0.02f;

        /// <summary>When true, vertices on open borders never move.</summary>
        public bool LockBorders;

        /// <summary>How strongly borders and seams keep their shape.</summary>
        public float BorderWeight = 10f;
    }

    public sealed class Result
    {
        /// <summary>Triangle lists per submesh. They index the ORIGINAL vertex array.</summary>
        public int[][] Indices;
        /// <summary>
        /// Per submesh, for every triangle of <see cref="Indices"/>: which triangle of the input submesh it was. For meshes
        /// that keep something per triangle (flat colours).
        /// </summary>
        public int[][] Sources;
        public int OriginalTriangleCount;
        public int TriangleCount;
        /// <summary>Largest accepted collapse error, as a fraction of the largest bounds side.</summary>
        public double Error;
        public int Collapses;
        /// <summary>Positions on an open border (or a material border, when vertices are shared).</summary>
        public int BorderVertices;
        /// <summary>Positions on a UV, normal or material seam (two attribute sets).</summary>
        public int SeamVertices;
        /// <summary>Positions that can never move (more than two attribute sets, corners, non-manifold edges).</summary>
        public int LockedVertices;
        /// <summary>Distinct positions the input triangles use.</summary>
        public int Positions;
    }

    /// <summary>
    /// Simplifies a triangle mesh.
    /// </summary>
    /// <param name="positions">x, y, z per vertex.</param>
    /// <param name="submeshTriangles">Triangle index lists, one per submesh. A null entry is an empty submesh.</param>
    /// <param name="options">Settings; null uses the defaults.</param>
    public static Result Simplify(float[] positions, int[][] submeshTriangles, Options options = null)
    {
        if (positions == null) throw new ArgumentNullException(nameof(positions));
        if (submeshTriangles == null) throw new ArgumentNullException(nameof(submeshTriangles));
        if (positions.Length % 3 != 0)
            throw new ArgumentException("Positions must hold x, y and z for each vertex.", nameof(positions));
        if (options == null) options = new Options();

        int vertexCount = positions.Length / 3;
        int originalTriangles = 0;
        for (int s = 0; s < submeshTriangles.Length; s++)
        {
            var ids = submeshTriangles[s];
            if (ids == null) continue;
            if (ids.Length % 3 != 0)
                throw new ArgumentException("Submesh " + s + " has an index count that is not a multiple of 3.", nameof(submeshTriangles));
            for (int i = 0; i < ids.Length; i++)
                if ((uint)ids[i] >= (uint)vertexCount)
                    throw new ArgumentOutOfRangeException(nameof(submeshTriangles),
                        "Submesh " + s + " index " + i + " (" + ids[i] + ") is outside the " + vertexCount + " vertices.");
            originalTriangles += ids.Length / 3;
        }

        var result = new Result { OriginalTriangleCount = originalTriangles };
        int target = TargetCount(originalTriangles, options);
        if (target >= originalTriangles)
        {
            result.Indices = CopyIndices(submeshTriangles);
            result.Sources = AllSources(submeshTriangles);
            result.TriangleCount = originalTriangles;
            return result;
        }

        var work = new Work(positions, submeshTriangles, options);
        work.Run(target, result);
        return result;
    }

    /// <summary>The triangle count <see cref="Simplify"/> aims for.</summary>
    public static int TargetCount(int triangles, Options options)
    {
        if (triangles <= 0) return 0;
        if (options == null) options = new Options();
        if (options.TargetTriangles > 0) return Math.Min(options.TargetTriangles, triangles);
        float ratio = options.TargetRatio;
        if (float.IsNaN(ratio)) ratio = 1f;
        if (ratio < 0f) ratio = 0f;
        if (ratio > 1f) ratio = 1f;
        long target = (long)Math.Floor(triangles * (double)ratio);
        return (int)Math.Max(0, Math.Min(target, triangles));
    }

    /// <summary>
    /// Renumbers the vertices that <paramref name="indices"/> use so they are
    /// contiguous, in the order they are first used. Returns new-to-old: the
    /// original vertex of each new vertex. <paramref name="remapped"/> gets the
    /// index lists rewritten to the new numbering.
    /// </summary>
    public static int[] Compact(int[][] indices, int vertexCount, out int[][] remapped)
    {
        if (indices == null) throw new ArgumentNullException(nameof(indices));
        var oldToNew = new int[Math.Max(0, vertexCount)];
        for (int i = 0; i < oldToNew.Length; i++) oldToNew[i] = -1;
        var newToOld = new List<int>();
        remapped = new int[indices.Length][];
        for (int s = 0; s < indices.Length; s++)
        {
            var src = indices[s] ?? Array.Empty<int>();
            var dst = new int[src.Length];
            for (int i = 0; i < src.Length; i++)
            {
                int v = src[i];
                if ((uint)v >= (uint)oldToNew.Length)
                    throw new ArgumentOutOfRangeException(nameof(indices), "Index " + v + " is outside the " + vertexCount + " vertices.");
                int n = oldToNew[v];
                if (n < 0)
                {
                    n = newToOld.Count;
                    oldToNew[v] = n;
                    newToOld.Add(v);
                }
                dst[i] = n;
            }
            remapped[s] = dst;
        }
        return newToOld.ToArray();
    }

    static int[][] CopyIndices(int[][] source)
    {
        var copy = new int[source.Length][];
        for (int s = 0; s < source.Length; s++)
            copy[s] = source[s] == null ? Array.Empty<int>() : (int[])source[s].Clone();
        return copy;
    }

    static int[][] AllSources(int[][] submeshes)
    {
        var sources = new int[submeshes.Length][];
        for (int s = 0; s < submeshes.Length; s++)
        {
            sources[s] = new int[submeshes[s] == null ? 0 : submeshes[s].Length / 3];
            for (int t = 0; t < sources[s].Length; t++) sources[s][t] = t;
        }
        return sources;
    }

    /// <summary>
    /// Hashes 64-bit keys well. Edge keys are (a &lt;&lt; 32) | b, and long's own hash
    /// (low half XOR high half) gives every pair with the same a ^ b the same
    /// hash, which makes dictionaries of nearby vertex pairs slow.
    /// </summary>
    sealed class KeyComparer : IEqualityComparer<long>
    {
        public static readonly KeyComparer Instance = new KeyComparer();

        public bool Equals(long a, long b) => a == b;

        public int GetHashCode(long key)
        {
            ulong x = (ulong)key;
            x ^= x >> 33;
            x *= 0xff51afd7ed558ccdUL;
            x ^= x >> 33;
            x *= 0xc4ceb9fe1a85ec53UL;
            x ^= x >> 33;
            return (int)x ^ (int)(x >> 32);
        }
    }

    struct Candidate
    {
        public int From, To;
        public double Cost;
        public int VersionFrom, VersionTo;
    }

    sealed class Work
    {
        const byte Manifold = 0, BorderKind = 1, SeamKind = 2, LockedKind = 3;

        // A moved triangle's new normal must stay within about 75 degrees of its
        // old normal (cosine 0.25), otherwise the collapse is refused.
        const double MinNormalDot = 0.25;

        readonly Options opt;
        readonly int subCount;

        // A wedge is one (vertex, submesh) pair that a triangle uses. Several
        // wedges can share one position (UV seams, hard normals, material borders).
        int[] wedgeVertex;
        int[] wedgeCanon;

        // A canonical vertex is one distinct position.
        int canonCount;
        double[] pos;      // x, y, z per canonical vertex, scaled to the unit cube
        double[] quadric;  // 10 per canonical vertex
        double[] area;     // triangle area per canonical vertex
        byte[] kind;
        int[] chainA, chainB; // border or seam neighbours, -1 when none
        bool[] dead;
        List<int>[] vertexTriangles;

        int[] tri;         // 3 wedges per triangle
        int[] triSub;
        int[] triSource;   // the triangle's number in its submesh's list
        bool[] triAlive;
        int triCount, alive;

        int[] stampA, stampB, version, fanSeen, refusedHead;
        int stamp, fanStamp;
        readonly List<Candidate> refused = new List<Candidate>();
        readonly List<bool> refusedLive = new List<bool>();
        readonly List<int> refusedNodeRecord = new List<int>();
        readonly List<int> refusedNodeNext = new List<int>();
        Candidate[] heap;
        int heapCount;
        readonly List<int> neighbours = new List<int>(16);
        readonly List<int> mapFrom = new List<int>(4);
        readonly List<int> mapTo = new List<int>(4);
        readonly List<int> thirds = new List<int>(2);
        readonly HashSet<long> toEdges = new HashSet<long>(KeyComparer.Instance);

        int borders, seams, locked, positionsInUse;

        public Work(float[] positions, int[][] subs, Options options)
        {
            opt = options;
            subCount = subs.Length;
            int vertexCount = positions.Length / 3;

            // Bounds of the vertices triangles use, to scale the mesh to a unit cube.
            float minX = float.PositiveInfinity, minY = float.PositiveInfinity, minZ = float.PositiveInfinity;
            float maxX = float.NegativeInfinity, maxY = float.NegativeInfinity, maxZ = float.NegativeInfinity;
            for (int s = 0; s < subCount; s++)
            {
                var ids = subs[s];
                if (ids == null) continue;
                for (int i = 0; i < ids.Length; i++)
                {
                    int v = ids[i];
                    float x = positions[3 * v], y = positions[3 * v + 1], z = positions[3 * v + 2];
                    if (!IsFinite(x) || !IsFinite(y) || !IsFinite(z))
                        throw new ArgumentException("Vertex " + v + " has a position that is not a finite number.", nameof(positions));
                    if (x < minX) minX = x;
                    if (y < minY) minY = y;
                    if (z < minZ) minZ = z;
                    if (x > maxX) maxX = x;
                    if (y > maxY) maxY = y;
                    if (z > maxZ) maxZ = z;
                }
            }
            double extent = Math.Max((double)maxX - minX, Math.Max((double)maxY - minY, (double)maxZ - minZ));
            double scale = extent > 0 ? 1.0 / extent : 1.0;

            var vertexCanon = new int[vertexCount];
            for (int i = 0; i < vertexCount; i++) vertexCanon[i] = -1;
            var canonByPosition = new Dictionary<(float, float, float), int>();
            var positionList = new List<double>();
            var wedgeByKey = new Dictionary<long, int>(KeyComparer.Instance);
            var wedgeVertexList = new List<int>();
            var wedgeCanonList = new List<int>();
            var triangleList = new List<int>();
            var submeshList = new List<int>();
            var sourceList = new List<int>();

            int WedgeOf(int v, int s)
            {
                long key = (long)v * subCount + s;
                if (wedgeByKey.TryGetValue(key, out int w)) return w;
                int c = vertexCanon[v];
                if (c < 0)
                {
                    // Exact weld by position; -0 and +0 count as the same.
                    var p = (Zero(positions[3 * v]), Zero(positions[3 * v + 1]), Zero(positions[3 * v + 2]));
                    if (!canonByPosition.TryGetValue(p, out c))
                    {
                        c = canonByPosition.Count;
                        canonByPosition.Add(p, c);
                        positionList.Add(((double)p.Item1 - minX) * scale);
                        positionList.Add(((double)p.Item2 - minY) * scale);
                        positionList.Add(((double)p.Item3 - minZ) * scale);
                    }
                    vertexCanon[v] = c;
                }
                w = wedgeVertexList.Count;
                wedgeVertexList.Add(v);
                wedgeCanonList.Add(c);
                wedgeByKey.Add(key, w);
                return w;
            }

            for (int s = 0; s < subCount; s++)
            {
                var ids = subs[s];
                if (ids == null) continue;
                for (int i = 0; i + 2 < ids.Length; i += 3)
                {
                    int w0 = WedgeOf(ids[i], s), w1 = WedgeOf(ids[i + 1], s), w2 = WedgeOf(ids[i + 2], s);
                    int c0 = wedgeCanonList[w0], c1 = wedgeCanonList[w1], c2 = wedgeCanonList[w2];
                    // Two corners at one position: the triangle has no area and draws nothing.
                    if (c0 == c1 || c1 == c2 || c0 == c2) continue;
                    triangleList.Add(w0);
                    triangleList.Add(w1);
                    triangleList.Add(w2);
                    submeshList.Add(s);
                    sourceList.Add(i / 3);
                }
            }

            wedgeVertex = wedgeVertexList.ToArray();
            wedgeCanon = wedgeCanonList.ToArray();
            canonCount = canonByPosition.Count;
            pos = positionList.ToArray();
            tri = triangleList.ToArray();
            triSub = submeshList.ToArray();
            triSource = sourceList.ToArray();
            triCount = triSub.Length;
            alive = triCount;
            triAlive = new bool[triCount];
            for (int t = 0; t < triCount; t++) triAlive[t] = true;

            vertexTriangles = new List<int>[canonCount];
            for (int c = 0; c < canonCount; c++) vertexTriangles[c] = new List<int>(6);
            for (int t = 0; t < triCount; t++)
                for (int k = 0; k < 3; k++)
                    vertexTriangles[wedgeCanon[tri[3 * t + k]]].Add(t);

            dead = new bool[canonCount];
            stampA = new int[canonCount];
            stampB = new int[canonCount];
            ClassifyAndBuildQuadrics();
        }

        static bool IsFinite(float f) => !float.IsNaN(f) && !float.IsInfinity(f);
        static float Zero(float f) => f == 0f ? 0f : f;
        static long Key(int a, int b) => ((long)a << 32) | (uint)b;

        static void Increment(Dictionary<long, int> map, long key)
        {
            map.TryGetValue(key, out int n);
            map[key] = n + 1;
        }

        void ClassifyAndBuildQuadrics()
        {
            int wedgeCount = wedgeVertex.Length;
            var attributeEdges = new Dictionary<long, int>(triCount * 3, KeyComparer.Instance);
            var positionEdges = new Dictionary<long, int>(triCount * 3, KeyComparer.Instance);
            for (int t = 0; t < triCount; t++)
                for (int k = 0; k < 3; k++)
                {
                    int a = tri[3 * t + k], b = tri[3 * t + (k + 1) % 3];
                    Increment(attributeEdges, Key(a, b));
                    Increment(positionEdges, Key(wedgeCanon[a], wedgeCanon[b]));
                }

            // Open half-edges per wedge: no matching opposite half-edge with the
            // same two wedges (so a different UV, normal or submesh counts as open).
            var openOut = new int[wedgeCount];
            var openIn = new int[wedgeCount];
            var openOutTo = new int[wedgeCount];
            var openInFrom = new int[wedgeCount];
            foreach (var pair in attributeEdges)
            {
                int a = (int)(pair.Key >> 32), b = (int)(pair.Key & 0xffffffffL);
                if (attributeEdges.ContainsKey(Key(b, a))) continue;
                openOut[a] += pair.Value;
                openOutTo[a] = wedgeCanon[b];
                openIn[b] += pair.Value;
                openInFrom[b] = wedgeCanon[a];
            }

            // Open half-edges by position, and edges more than two triangles share.
            var positionOut = new int[canonCount];
            var positionIn = new int[canonCount];
            var nonManifold = new bool[canonCount];
            foreach (var pair in positionEdges)
            {
                int a = (int)(pair.Key >> 32), b = (int)(pair.Key & 0xffffffffL);
                if (pair.Value > 1) nonManifold[a] = nonManifold[b] = true;
                if (positionEdges.ContainsKey(Key(b, a))) continue;
                positionOut[a] += pair.Value;
                positionIn[b] += pair.Value;
            }

            // Wedges in use at each position.
            var ringCount = new int[canonCount];
            var ring0 = new int[canonCount];
            var ring1 = new int[canonCount];
            var wedgeUsed = new bool[wedgeCount];
            for (int t = 0; t < triCount; t++)
                for (int k = 0; k < 3; k++)
                {
                    int w = tri[3 * t + k];
                    if (wedgeUsed[w]) continue;
                    wedgeUsed[w] = true;
                    int c = wedgeCanon[w];
                    if (ringCount[c] == 0) ring0[c] = w;
                    else if (ringCount[c] == 1) ring1[c] = w;
                    ringCount[c]++;
                }

            kind = new byte[canonCount];
            chainA = new int[canonCount];
            chainB = new int[canonCount];
            for (int c = 0; c < canonCount; c++)
            {
                chainA[c] = chainB[c] = -1;
                byte k = LockedKind;
                if (ringCount[c] == 0 || nonManifold[c] || ringCount[c] > 2)
                {
                    k = LockedKind;
                }
                else if (ringCount[c] == 1)
                {
                    int w = ring0[c];
                    if (openOut[w] == 0 && openIn[w] == 0)
                    {
                        k = positionOut[c] == 0 && positionIn[c] == 0 ? Manifold : LockedKind;
                    }
                    else if (openOut[w] == 1 && openIn[w] == 1 && positionOut[c] == 1 && positionIn[c] == 1
                             && openOutTo[w] != openInFrom[w])
                    {
                        k = opt.LockBorders ? LockedKind : BorderKind;
                        chainA[c] = openInFrom[w];
                        chainB[c] = openOutTo[w];
                    }
                }
                else
                {
                    int w0 = ring0[c], w1 = ring1[c];
                    // A seam: closed by position, and each side has one open edge
                    // in and one out, running to the same two neighbours.
                    if (positionOut[c] == 0 && positionIn[c] == 0
                        && openOut[w0] == 1 && openIn[w0] == 1 && openOut[w1] == 1 && openIn[w1] == 1
                        && openOutTo[w0] == openInFrom[w1] && openInFrom[w0] == openOutTo[w1]
                        && openOutTo[w0] != openInFrom[w0])
                    {
                        k = SeamKind;
                        chainA[c] = openOutTo[w0];
                        chainB[c] = openInFrom[w0];
                    }
                }
                kind[c] = k;
                if (ringCount[c] == 0) continue;
                positionsInUse++;
                if (k == BorderKind) borders++;
                else if (k == SeamKind) seams++;
                else if (k == LockedKind) locked++;
            }

            // Quadrics: the plane of every triangle, weighted by area, plus a
            // plane along every open edge (at right angles to its triangle) that
            // keeps borders and seams in shape.
            quadric = new double[canonCount * 10];
            area = new double[canonCount];
            double borderWeight = Math.Max(0.0, opt.BorderWeight);
            for (int t = 0; t < triCount; t++)
            {
                int c0 = wedgeCanon[tri[3 * t]], c1 = wedgeCanon[tri[3 * t + 1]], c2 = wedgeCanon[tri[3 * t + 2]];
                Normal(c0, c1, c2, out double nx, out double ny, out double nz);
                double length = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                if (length <= 0) continue;
                nx /= length; ny /= length; nz /= length;
                double d = -(nx * pos[3 * c0] + ny * pos[3 * c0 + 1] + nz * pos[3 * c0 + 2]);
                double triangleArea = length * 0.5;
                AddPlane(c0, nx, ny, nz, d, triangleArea);
                AddPlane(c1, nx, ny, nz, d, triangleArea);
                AddPlane(c2, nx, ny, nz, d, triangleArea);
                area[c0] += triangleArea;
                area[c1] += triangleArea;
                area[c2] += triangleArea;

                if (borderWeight <= 0) continue;
                for (int k = 0; k < 3; k++)
                {
                    int a = tri[3 * t + k], b = tri[3 * t + (k + 1) % 3];
                    if (attributeEdges.ContainsKey(Key(b, a))) continue;
                    int ca = wedgeCanon[a], cb = wedgeCanon[b];
                    double ex = pos[3 * cb] - pos[3 * ca];
                    double ey = pos[3 * cb + 1] - pos[3 * ca + 1];
                    double ez = pos[3 * cb + 2] - pos[3 * ca + 2];
                    double edgeLength2 = ex * ex + ey * ey + ez * ez;
                    // Plane containing the edge, at right angles to the triangle.
                    double mx = ey * nz - ez * ny, my = ez * nx - ex * nz, mz = ex * ny - ey * nx;
                    double m = Math.Sqrt(mx * mx + my * my + mz * mz);
                    if (m <= 0) continue;
                    mx /= m; my /= m; mz /= m;
                    double md = -(mx * pos[3 * ca] + my * pos[3 * ca + 1] + mz * pos[3 * ca + 2]);
                    double weight = edgeLength2 * borderWeight;
                    AddPlane(ca, mx, my, mz, md, weight);
                    AddPlane(cb, mx, my, mz, md, weight);
                }
            }
        }

        void Normal(int c0, int c1, int c2, out double nx, out double ny, out double nz)
        {
            double ax = pos[3 * c1] - pos[3 * c0], ay = pos[3 * c1 + 1] - pos[3 * c0 + 1], az = pos[3 * c1 + 2] - pos[3 * c0 + 2];
            double bx = pos[3 * c2] - pos[3 * c0], by = pos[3 * c2 + 1] - pos[3 * c0 + 1], bz = pos[3 * c2 + 2] - pos[3 * c0 + 2];
            nx = ay * bz - az * by;
            ny = az * bx - ax * bz;
            nz = ax * by - ay * bx;
        }

        void AddPlane(int c, double a, double b, double cc, double d, double w)
        {
            int o = c * 10;
            quadric[o] += w * a * a;
            quadric[o + 1] += w * a * b;
            quadric[o + 2] += w * a * cc;
            quadric[o + 3] += w * a * d;
            quadric[o + 4] += w * b * b;
            quadric[o + 5] += w * b * cc;
            quadric[o + 6] += w * b * d;
            quadric[o + 7] += w * cc * cc;
            quadric[o + 8] += w * cc * d;
            quadric[o + 9] += w * d * d;
        }

        /// <summary>
        /// Error of moving <paramref name="from"/> onto <paramref name="to"/>: the
        /// summed quadric of both, evaluated at to's position, divided by their
        /// triangle area. This is an area-weighted mean squared distance.
        /// </summary>
        double CollapseError(int from, int to)
        {
            double x = pos[3 * to], y = pos[3 * to + 1], z = pos[3 * to + 2];
            int a = from * 10, b = to * 10;
            double q0 = quadric[a] + quadric[b], q1 = quadric[a + 1] + quadric[b + 1];
            double q2 = quadric[a + 2] + quadric[b + 2], q3 = quadric[a + 3] + quadric[b + 3];
            double q4 = quadric[a + 4] + quadric[b + 4], q5 = quadric[a + 5] + quadric[b + 5];
            double q6 = quadric[a + 6] + quadric[b + 6], q7 = quadric[a + 7] + quadric[b + 7];
            double q8 = quadric[a + 8] + quadric[b + 8], q9 = quadric[a + 9] + quadric[b + 9];
            double e = q0 * x * x + 2 * q1 * x * y + 2 * q2 * x * z + 2 * q3 * x
                     + q4 * y * y + 2 * q5 * y * z + 2 * q6 * y
                     + q7 * z * z + 2 * q8 * z + q9;
            if (e < 0) e = 0;
            double w = area[from] + area[to];
            return w > 1e-300 ? e / w : e;
        }

        bool Allowed(int from, int to)
        {
            switch (kind[from])
            {
                case Manifold: return true;
                case BorderKind:
                case SeamKind: return to == chainA[from] || to == chainB[from];
                default: return false;
            }
        }

        public void Run(int target, Result result)
        {
            // Strict cheapest-first order: a binary heap of collapses. Entries
            // carry the version of both vertices when they were pushed; a
            // collapse bumps the versions around it and pushes fresh entries, so
            // stale ones are skipped when they come up.
            double limit = opt.MaxError > 0 ? (double)opt.MaxError * opt.MaxError : double.PositiveInfinity;
            double worst = 0;
            int collapses = 0;
            version = new int[canonCount];
            fanSeen = new int[canonCount];
            refusedHead = new int[canonCount];
            for (int c = 0; c < canonCount; c++) refusedHead[c] = -1;
            heap = new Candidate[Math.Max(16, triCount * 3)];
            heapCount = 0;

            var seen = new HashSet<long>(KeyComparer.Instance);
            for (int t = 0; t < triCount; t++)
                for (int k = 0; k < 3; k++)
                {
                    int a = wedgeCanon[tri[3 * t + k]], b = wedgeCanon[tri[3 * t + (k + 1) % 3]];
                    if (seen.Add(a < b ? Key(a, b) : Key(b, a))) PushEdge(a, b);
                }

            while (alive > target && heapCount > 0)
            {
                var candidate = Pop();
                if (candidate.Cost > limit) break;
                if (dead[candidate.From] || dead[candidate.To]) continue;
                if (candidate.VersionFrom != version[candidate.From] || candidate.VersionTo != version[candidate.To]) continue;
                if (!TryCollapse(candidate.From, candidate.To))
                {
                    Refuse(candidate);
                    continue;
                }
                if (candidate.Cost > worst) worst = candidate.Cost;
                collapses++;
                Refresh(candidate.To);
            }

            var lists = new List<int>[subCount];
            var sources = new List<int>[subCount];
            for (int s = 0; s < subCount; s++)
            {
                lists[s] = new List<int>();
                sources[s] = new List<int>();
            }
            for (int t = 0; t < triCount; t++)
            {
                if (!triAlive[t]) continue;
                var list = lists[triSub[t]];
                list.Add(wedgeVertex[tri[3 * t]]);
                list.Add(wedgeVertex[tri[3 * t + 1]]);
                list.Add(wedgeVertex[tri[3 * t + 2]]);
                sources[triSub[t]].Add(triSource[t]);
            }
            result.Indices = new int[subCount][];
            result.Sources = new int[subCount][];
            for (int s = 0; s < subCount; s++)
            {
                result.Indices[s] = lists[s].ToArray();
                result.Sources[s] = sources[s].ToArray();
            }
            result.TriangleCount = alive;
            result.Error = Math.Sqrt(worst);
            result.Collapses = collapses;
            result.BorderVertices = borders;
            result.SeamVertices = seams;
            result.LockedVertices = locked;
            result.Positions = positionsInUse;
        }

        void PushEdge(int a, int b)
        {
            if (Allowed(a, b)) Push(new Candidate { From = a, To = b, Cost = CollapseError(a, b), VersionFrom = version[a], VersionTo = version[b] });
            if (Allowed(b, a)) Push(new Candidate { From = b, To = a, Cost = CollapseError(b, a), VersionFrom = version[b], VersionTo = version[a] });
        }

        /// <summary>
        /// After a collapse onto <paramref name="center"/>. Only center's quadric
        /// changed, so only its edges get new costs: its version is bumped (its
        /// old entries go stale) and its edges are pushed again. The triangle fans
        /// of center and its neighbours changed too, so collapses refused there
        /// earlier are pushed again to be re-checked.
        /// </summary>
        void Refresh(int center)
        {
            version[center]++;
            var fan = vertexTriangles[center];
            RemoveDeadTriangles(fan);
            fanStamp++;
            fanSeen[center] = fanStamp;
            neighbours.Clear();
            for (int i = 0; i < fan.Count; i++)
            {
                int t = fan[i];
                for (int k = 0; k < 3; k++)
                {
                    int u = wedgeCanon[tri[3 * t + k]];
                    if (fanSeen[u] == fanStamp) continue;
                    fanSeen[u] = fanStamp;
                    neighbours.Add(u);
                    PushEdge(center, u);
                }
            }
            Revive(center);
            for (int i = 0; i < neighbours.Count; i++) Revive(neighbours[i]);
        }

        /// <summary>Remembers a refused collapse on both of its vertices.</summary>
        void Refuse(Candidate c)
        {
            int id = refused.Count;
            refused.Add(c);
            refusedLive.Add(true);
            AddRefusedNode(c.From, id);
            AddRefusedNode(c.To, id);
        }

        void AddRefusedNode(int v, int id)
        {
            refusedNodeRecord.Add(id);
            refusedNodeNext.Add(refusedHead[v]);
            refusedHead[v] = refusedNodeRecord.Count - 1;
        }

        /// <summary>Pushes again the refused collapses that touch v (each record only once).</summary>
        void Revive(int v)
        {
            for (int n = refusedHead[v]; n >= 0; n = refusedNodeNext[n])
            {
                int id = refusedNodeRecord[n];
                if (!refusedLive[id]) continue;
                refusedLive[id] = false;
                var c = refused[id];
                if (dead[c.From] || dead[c.To] || !Allowed(c.From, c.To)) continue;
                Push(new Candidate { From = c.From, To = c.To, Cost = CollapseError(c.From, c.To), VersionFrom = version[c.From], VersionTo = version[c.To] });
            }
            refusedHead[v] = -1;
        }

        static bool Less(in Candidate a, in Candidate b)
        {
            if (a.Cost != b.Cost) return a.Cost < b.Cost;
            if (a.From != b.From) return a.From < b.From;
            return a.To < b.To;
        }

        void Push(Candidate c)
        {
            if (heapCount == heap.Length) Array.Resize(ref heap, heap.Length * 2);
            int i = heapCount++;
            while (i > 0)
            {
                int parent = (i - 1) >> 1;
                if (!Less(c, heap[parent])) break;
                heap[i] = heap[parent];
                i = parent;
            }
            heap[i] = c;
        }

        Candidate Pop()
        {
            var top = heap[0];
            var last = heap[--heapCount];
            if (heapCount == 0) return top;
            int i = 0;
            while (true)
            {
                int left = 2 * i + 1;
                if (left >= heapCount) break;
                int right = left + 1;
                int smaller = right < heapCount && Less(heap[right], heap[left]) ? right : left;
                if (!Less(heap[smaller], last)) break;
                heap[i] = heap[smaller];
                i = smaller;
            }
            heap[i] = last;
            return top;
        }

        int CornerOf(int t, int c)
        {
            if (wedgeCanon[tri[3 * t]] == c) return 0;
            if (wedgeCanon[tri[3 * t + 1]] == c) return 1;
            if (wedgeCanon[tri[3 * t + 2]] == c) return 2;
            return -1;
        }

        void RemoveDeadTriangles(List<int> list)
        {
            int n = 0;
            for (int i = 0; i < list.Count; i++)
                if (triAlive[list[i]]) list[n++] = list[i];
            if (n < list.Count) list.RemoveRange(n, list.Count - n);
        }

        bool TryCollapse(int from, int to)
        {
            var fromTris = vertexTriangles[from];
            var toTris = vertexTriangles[to];
            RemoveDeadTriangles(fromTris);
            RemoveDeadTriangles(toTris);

            // Triangles on the edge: they map from's wedges to to's wedges, and
            // their third corners are the only neighbours both may share.
            mapFrom.Clear();
            mapTo.Clear();
            thirds.Clear();
            int shared = 0;
            for (int i = 0; i < fromTris.Count; i++)
            {
                int t = fromTris[i];
                int kf = CornerOf(t, from), kt = CornerOf(t, to);
                if (kt < 0) continue;
                shared++;
                int wf = tri[3 * t + kf], wt = tri[3 * t + kt];
                // Two wedges of from may map to one wedge of to: that only happens
                // where a seam ends at to (both sides already share to's wedge).
                int at = mapFrom.IndexOf(wf);
                if (at >= 0)
                {
                    if (mapTo[at] != wt) return false;
                }
                else
                {
                    mapFrom.Add(wf);
                    mapTo.Add(wt);
                }
                int third = wedgeCanon[tri[3 * t + (3 - kf - kt)]];
                if (thirds.Contains(third)) return false;
                thirds.Add(third);
            }
            if (shared == 0 || shared > 2) return false;

            // Link condition: from and to may only share the neighbours of the
            // triangles on the edge, or the collapse would fold the surface.
            stamp++;
            for (int i = 0; i < toTris.Count; i++)
            {
                int t = toTris[i];
                for (int k = 0; k < 3; k++) stampA[wedgeCanon[tri[3 * t + k]]] = stamp;
            }
            int common = 0;
            for (int i = 0; i < fromTris.Count; i++)
            {
                int t = fromTris[i];
                for (int k = 0; k < 3; k++)
                {
                    int c = wedgeCanon[tri[3 * t + k]];
                    if (c == from || c == to || stampA[c] != stamp || stampB[c] == stamp) continue;
                    stampB[c] = stamp;
                    common++;
                }
            }
            if (common != shared) return false;

            // Moved triangles must keep their facing, must not become slivers and
            // must not duplicate a triangle to already has.
            toEdges.Clear();
            for (int i = 0; i < toTris.Count; i++)
            {
                int t = toTris[i];
                int kt = CornerOf(t, to);
                if (CornerOf(t, from) >= 0) continue;
                int b = wedgeCanon[tri[3 * t + (kt + 1) % 3]], c = wedgeCanon[tri[3 * t + (kt + 2) % 3]];
                toEdges.Add(b < c ? Key(b, c) : Key(c, b));
            }
            double tx = pos[3 * to], ty = pos[3 * to + 1], tz = pos[3 * to + 2];
            double fx = pos[3 * from], fy = pos[3 * from + 1], fz = pos[3 * from + 2];
            for (int i = 0; i < fromTris.Count; i++)
            {
                int t = fromTris[i];
                if (CornerOf(t, to) >= 0) continue;
                int kf = CornerOf(t, from);
                if (!mapFrom.Contains(tri[3 * t + kf])) return false;
                int b = wedgeCanon[tri[3 * t + (kf + 1) % 3]], c = wedgeCanon[tri[3 * t + (kf + 2) % 3]];
                if (toEdges.Contains(b < c ? Key(b, c) : Key(c, b))) return false;

                double bx = pos[3 * b], by = pos[3 * b + 1], bz = pos[3 * b + 2];
                double cx = pos[3 * c], cy = pos[3 * c + 1], cz = pos[3 * c + 2];
                Cross(bx - fx, by - fy, bz - fz, cx - fx, cy - fy, cz - fz, out double ox, out double oy, out double oz);
                Cross(bx - tx, by - ty, bz - tz, cx - tx, cy - ty, cz - tz, out double nx, out double ny, out double nz);
                double oldLength = Math.Sqrt(ox * ox + oy * oy + oz * oz);
                double newLength = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                double edges = Length2(bx - tx, by - ty, bz - tz) + Length2(cx - tx, cy - ty, cz - tz) + Length2(cx - bx, cy - by, cz - bz);
                if (newLength <= 1e-12 * edges) return false;
                if (ox * nx + oy * ny + oz * nz < MinNormalDot * oldLength * newLength) return false;
            }

            // Collapse.
            for (int i = 0; i < fromTris.Count; i++)
            {
                int t = fromTris[i];
                if (CornerOf(t, to) >= 0)
                {
                    triAlive[t] = false;
                    alive--;
                    continue;
                }
                int kf = CornerOf(t, from);
                tri[3 * t + kf] = mapTo[mapFrom.IndexOf(tri[3 * t + kf])];
                toTris.Add(t);
            }
            fromTris.Clear();
            for (int i = 0; i < 10; i++) quadric[to * 10 + i] += quadric[from * 10 + i];
            area[to] += area[from];
            dead[from] = true;

            if (kind[from] == BorderKind || kind[from] == SeamKind)
            {
                int other = chainA[from] == to ? chainB[from] : chainA[from];
                Relink(to, from, other);
                Relink(other, from, to);
            }
            return true;
        }

        void Relink(int vertex, int oldNeighbour, int newNeighbour)
        {
            if (vertex < 0 || (kind[vertex] != BorderKind && kind[vertex] != SeamKind)) return;
            if (chainA[vertex] == oldNeighbour) chainA[vertex] = newNeighbour;
            else if (chainB[vertex] == oldNeighbour) chainB[vertex] = newNeighbour;
        }

        static void Cross(double ax, double ay, double az, double bx, double by, double bz, out double x, out double y, out double z)
        {
            x = ay * bz - az * by;
            y = az * bx - ax * bz;
            z = ax * by - ay * bx;
        }

        static double Length2(double x, double y, double z) => x * x + y * y + z * z;
    }
}
