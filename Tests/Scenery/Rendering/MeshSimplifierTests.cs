#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using NUnit.Framework;

/// <summary>
/// MeshSimplifier (pure C#): reaches the triangle target on meshes it can
/// simplify without error, keeps borders, seams and material borders crack-free,
/// keeps closed meshes closed and facing outwards, never moves locked vertices,
/// respects the error limit, and rejects bad input.
/// </summary>
public class MeshSimplifierTests
{
    // ---------- mesh builders ----------

    /// <summary>n x n quads in the XY plane (z = 0), facing +Z.</summary>
    static void Grid(int n, out float[] positions, out int[] triangles)
    {
        int row = n + 1;
        positions = new float[row * row * 3];
        for (int y = 0; y <= n; y++)
            for (int x = 0; x <= n; x++)
            {
                int i = x + y * row;
                positions[3 * i] = x;
                positions[3 * i + 1] = y;
            }
        var list = new List<int>();
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                int a = x + y * row, b = a + 1, c = a + row, d = c + 1;
                list.AddRange(new[] { a, b, d, a, d, c });
            }
        triangles = list.ToArray();
    }

    /// <summary>Icosphere of radius 1, subdivided <paramref name="levels"/> times, facing outwards.</summary>
    static void Icosphere(int levels, out float[] positions, out int[] triangles)
    {
        double t = (1 + Math.Sqrt(5)) / 2;
        var p = new List<double[]>
        {
            new[] { -1, t, 0.0 }, new[] { 1, t, 0.0 }, new[] { -1, -t, 0.0 }, new[] { 1, -t, 0.0 },
            new[] { 0.0, -1, t }, new[] { 0.0, 1, t }, new[] { 0.0, -1, -t }, new[] { 0.0, 1, -t },
            new[] { t, 0.0, -1 }, new[] { t, 0.0, 1 }, new[] { -t, 0.0, -1 }, new[] { -t, 0.0, 1 },
        };
        var f = new List<int>
        {
            0, 11, 5, 0, 5, 1, 0, 1, 7, 0, 7, 10, 0, 10, 11, 1, 5, 9, 5, 11, 4, 11, 10, 2, 10, 7, 6, 7, 1, 8,
            3, 9, 4, 3, 4, 2, 3, 2, 6, 3, 6, 8, 3, 8, 9, 4, 9, 5, 2, 4, 11, 6, 2, 10, 8, 6, 7, 9, 8, 1,
        };
        foreach (var v in p) Normalize(v);
        for (int l = 0; l < levels; l++)
        {
            var mid = new Dictionary<long, int>();
            int Mid(int a, int b)
            {
                long key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
                if (mid.TryGetValue(key, out int m)) return m;
                var v = new[] { (p[a][0] + p[b][0]) / 2, (p[a][1] + p[b][1]) / 2, (p[a][2] + p[b][2]) / 2 };
                Normalize(v);
                p.Add(v);
                mid[key] = p.Count - 1;
                return p.Count - 1;
            }
            var next = new List<int>();
            for (int i = 0; i < f.Count; i += 3)
            {
                int a = f[i], b = f[i + 1], c = f[i + 2];
                int ab = Mid(a, b), bc = Mid(b, c), ca = Mid(c, a);
                next.AddRange(new[] { a, ab, ca, b, bc, ab, c, ca, bc, ab, bc, ca });
            }
            f = next;
        }
        positions = new float[p.Count * 3];
        for (int i = 0; i < p.Count; i++)
        {
            positions[3 * i] = (float)p[i][0];
            positions[3 * i + 1] = (float)p[i][1];
            positions[3 * i + 2] = (float)p[i][2];
        }
        triangles = f.ToArray();
    }

    static void Normalize(double[] v)
    {
        double l = Math.Sqrt(v[0] * v[0] + v[1] * v[1] + v[2] * v[2]);
        v[0] /= l; v[1] /= l; v[2] /= l;
    }

    /// <summary>Open tube (no caps), radius 1, height 2 along +Z, facing outwards.</summary>
    static void Tube(int segments, int rings, out float[] positions, out int[] triangles)
    {
        positions = new float[segments * (rings + 1) * 3];
        for (int r = 0; r <= rings; r++)
            for (int s = 0; s < segments; s++)
            {
                int i = s + r * segments;
                double a = 2 * Math.PI * s / segments;
                positions[3 * i] = (float)Math.Cos(a);
                positions[3 * i + 1] = (float)Math.Sin(a);
                positions[3 * i + 2] = 2f * r / rings;
            }
        var list = new List<int>();
        for (int r = 0; r < rings; r++)
            for (int s = 0; s < segments; s++)
            {
                int a = s + r * segments, b = (s + 1) % segments + r * segments;
                int c = a + segments, d = b + segments;
                list.AddRange(new[] { a, b, d, a, d, c });
            }
        triangles = list.ToArray();
    }

    // ---------- geometry helpers ----------

    static double[] P(float[] positions, int v) => new double[] { positions[3 * v], positions[3 * v + 1], positions[3 * v + 2] };

    static double[] TriangleNormal(float[] positions, int a, int b, int c)
    {
        var pa = P(positions, a); var pb = P(positions, b); var pc = P(positions, c);
        double ux = pb[0] - pa[0], uy = pb[1] - pa[1], uz = pb[2] - pa[2];
        double vx = pc[0] - pa[0], vy = pc[1] - pa[1], vz = pc[2] - pa[2];
        return new[] { uy * vz - uz * vy, uz * vx - ux * vz, ux * vy - uy * vx };
    }

    static double TotalArea(float[] positions, int[] triangles)
    {
        double sum = 0;
        for (int i = 0; i < triangles.Length; i += 3)
        {
            var n = TriangleNormal(positions, triangles[i], triangles[i + 1], triangles[i + 2]);
            sum += Math.Sqrt(n[0] * n[0] + n[1] * n[1] + n[2] * n[2]) / 2;
        }
        return sum;
    }

    static double Volume(float[] positions, int[] triangles)
    {
        double sum = 0;
        for (int i = 0; i < triangles.Length; i += 3)
        {
            var a = P(positions, triangles[i]); var b = P(positions, triangles[i + 1]); var c = P(positions, triangles[i + 2]);
            sum += a[0] * (b[1] * c[2] - b[2] * c[1]) - a[1] * (b[0] * c[2] - b[2] * c[0]) + a[2] * (b[0] * c[1] - b[1] * c[0]);
        }
        return sum / 6;
    }

    static string PositionKey(float[] positions, int v) => positions[3 * v] + "," + positions[3 * v + 1] + "," + positions[3 * v + 2];

    /// <summary>Directed edges by position, and how often each appears.</summary>
    static Dictionary<string, int> PositionHalfEdges(float[] positions, int[] triangles)
    {
        var map = new Dictionary<string, int>();
        for (int i = 0; i < triangles.Length; i += 3)
            for (int k = 0; k < 3; k++)
            {
                string key = PositionKey(positions, triangles[i + k]) + ">" + PositionKey(positions, triangles[i + (k + 1) % 3]);
                map.TryGetValue(key, out int n);
                map[key] = n + 1;
            }
        return map;
    }

    /// <summary>Half-edges (by position) that have no opposite half-edge: the open borders.</summary>
    static List<string[]> OpenEdges(float[] positions, int[] triangles)
    {
        var map = PositionHalfEdges(positions, triangles);
        var open = new List<string[]>();
        foreach (var pair in map)
        {
            var parts = pair.Key.Split('>');
            if (!map.ContainsKey(parts[1] + ">" + parts[0])) open.Add(parts);
        }
        return open;
    }

    static void AssertValid(MeshSimplifier.Result result, float[] positions)
    {
        int vertexCount = positions.Length / 3;
        int total = 0;
        foreach (var list in result.Indices)
        {
            Assert.That(list.Length % 3, Is.EqualTo(0));
            for (int i = 0; i < list.Length; i += 3)
            {
                for (int k = 0; k < 3; k++) Assert.That(list[i + k], Is.InRange(0, vertexCount - 1));
                string a = PositionKey(positions, list[i]), b = PositionKey(positions, list[i + 1]), c = PositionKey(positions, list[i + 2]);
                Assert.That(a != b && b != c && a != c, "triangle " + i / 3 + " has two corners at one position");
            }
            total += list.Length / 3;
        }
        Assert.That(result.TriangleCount, Is.EqualTo(total));
    }

    static double PointTriangleDistance(double[] p, double[] a, double[] b, double[] c)
    {
        // Closest point on a triangle, by regions (vertex, edge or face).
        double[] ab = Sub(b, a), ac = Sub(c, a), ap = Sub(p, a);
        double d1 = Dot(ab, ap), d2 = Dot(ac, ap);
        if (d1 <= 0 && d2 <= 0) return Length(Sub(p, a));
        double[] bp = Sub(p, b);
        double d3 = Dot(ab, bp), d4 = Dot(ac, bp);
        if (d3 >= 0 && d4 <= d3) return Length(Sub(p, b));
        double vc = d1 * d4 - d3 * d2;
        if (vc <= 0 && d1 >= 0 && d3 <= 0) return Length(Sub(p, Add(a, Scale(ab, d1 / (d1 - d3)))));
        double[] cp = Sub(p, c);
        double d5 = Dot(ab, cp), d6 = Dot(ac, cp);
        if (d6 >= 0 && d5 <= d6) return Length(Sub(p, c));
        double vb = d5 * d2 - d1 * d6;
        if (vb <= 0 && d2 >= 0 && d6 <= 0) return Length(Sub(p, Add(a, Scale(ac, d2 / (d2 - d6)))));
        double va = d3 * d6 - d5 * d4;
        if (va <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0)
            return Length(Sub(p, Add(b, Scale(Sub(c, b), (d4 - d3) / (d4 - d3 + (d5 - d6))))));
        double denominator = 1 / (va + vb + vc);
        double v = vb * denominator, w = vc * denominator;
        return Length(Sub(p, Add(a, Add(Scale(ab, v), Scale(ac, w)))));
    }

    static double[] Sub(double[] a, double[] b) => new[] { a[0] - b[0], a[1] - b[1], a[2] - b[2] };
    static double[] Add(double[] a, double[] b) => new[] { a[0] + b[0], a[1] + b[1], a[2] + b[2] };
    static double[] Scale(double[] a, double s) => new[] { a[0] * s, a[1] * s, a[2] * s };
    static double Dot(double[] a, double[] b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
    static double Length(double[] a) => Math.Sqrt(Dot(a, a));

    // ---------- tests ----------

    [Test]
    public void FlatGrid_ReachesTarget_KeepsOutlineAreaAndFacing()
    {
        Grid(16, out var positions, out var triangles);
        var result = MeshSimplifier.Simplify(positions, new[] { triangles }, new MeshSimplifier.Options { TargetRatio = 0.25f });
        AssertValid(result, positions);
        Assert.That(result.TriangleCount, Is.LessThanOrEqualTo(128));
        Assert.That(result.Error, Is.LessThan(1e-6), "a flat grid simplifies without error");

        var output = result.Indices[0];
        Assert.That(TotalArea(positions, output), Is.EqualTo(256.0).Within(1e-6), "no holes and no overlaps");
        for (int i = 0; i < output.Length; i += 3)
            Assert.That(TriangleNormal(positions, output[i], output[i + 1], output[i + 2])[2], Is.GreaterThan(0), "no flipped triangle");

        // The outline stays the square: open edges only on its sides, all four corners kept.
        var open = OpenEdges(positions, output);
        double perimeter = 0;
        var corners = new HashSet<string>();
        foreach (var edge in open)
        {
            foreach (var end in edge)
            {
                var xy = end.Split(',');
                float x = float.Parse(xy[0]), y = float.Parse(xy[1]);
                Assert.That(x == 0 || x == 16 || y == 0 || y == 16, "border vertex " + end + " left the border");
                if ((x == 0 || x == 16) && (y == 0 || y == 16)) corners.Add(end);
            }
            var a = edge[0].Split(','); var b = edge[1].Split(',');
            double dx = float.Parse(a[0]) - float.Parse(b[0]), dy = float.Parse(a[1]) - float.Parse(b[1]);
            perimeter += Math.Sqrt(dx * dx + dy * dy);
        }
        Assert.That(perimeter, Is.EqualTo(64.0).Within(1e-6));
        Assert.That(corners.Count, Is.EqualTo(4));
    }

    [Test]
    public void FlatGrid_LowTarget_ErrorLimitKeepsCorners_BorderRuleKeepsBorder()
    {
        Grid(16, out var positions, out var triangles);

        // The cheapest collapses go first, so a flat grid reaches a 2% target
        // without error, and the outline stays exact.
        var limited = MeshSimplifier.Simplify(positions, new[] { triangles }, new MeshSimplifier.Options { TargetRatio = 0.02f });
        AssertValid(limited, positions);
        Assert.That(limited.TriangleCount, Is.LessThanOrEqualTo(10));
        Assert.That(limited.Error, Is.LessThan(1e-6));
        Assert.That(TotalArea(positions, limited.Indices[0]), Is.EqualTo(256.0).Within(1e-6));

        // Asked for 0 triangles with no limit, corners get cut as a last resort,
        // but border vertices still only slide along the border: none ends up
        // inside, nothing flips, and the outline stays one loop (no holes).
        var unlimited = MeshSimplifier.Simplify(positions, new[] { triangles }, new MeshSimplifier.Options { TargetRatio = 0f, MaxError = 0f });
        AssertValid(unlimited, positions);
        var output = unlimited.Indices[0];
        Assert.That(unlimited.TriangleCount, Is.LessThan(limited.TriangleCount));
        for (int i = 0; i < output.Length; i += 3)
            Assert.That(TriangleNormal(positions, output[i], output[i + 1], output[i + 2])[2], Is.GreaterThan(0), "no flipped triangle");
        var outgoing = new Dictionary<string, string>();
        foreach (var edge in OpenEdges(positions, output))
        {
            foreach (var end in edge)
            {
                var xy = end.Split(',');
                float x = float.Parse(xy[0]), y = float.Parse(xy[1]);
                Assert.That(x == 0 || x == 16 || y == 0 || y == 16, "border vertex " + end + " moved inside");
            }
            outgoing[edge[0]] = edge[1];
        }
        string start = null;
        foreach (var key in outgoing.Keys) { start = key; break; }
        var loop = new HashSet<string>();
        for (string at = start; at != null && loop.Add(at);) outgoing.TryGetValue(at, out at);
        Assert.That(loop.Count, Is.EqualTo(outgoing.Count), "the outline is more than one loop: a hole opened");
    }

    [Test]
    public void ClosedSphere_StaysClosed_FacingOut_AndNearTheOriginal()
    {
        Icosphere(3, out var positions, out var triangles);
        Assert.That(triangles.Length / 3, Is.EqualTo(1280));
        var result = MeshSimplifier.Simplify(positions, new[] { triangles }, new MeshSimplifier.Options { TargetRatio = 0.5f, MaxError = 0.05f });
        AssertValid(result, positions);
        Assert.That(result.TriangleCount, Is.LessThanOrEqualTo(640));
        Assert.That(result.BorderVertices + result.SeamVertices + result.LockedVertices, Is.EqualTo(0));

        var output = result.Indices[0];
        var halfEdges = PositionHalfEdges(positions, output);
        foreach (var pair in halfEdges)
        {
            Assert.That(pair.Value, Is.EqualTo(1), "edge used twice in one direction");
            var parts = pair.Key.Split('>');
            Assert.That(halfEdges.ContainsKey(parts[1] + ">" + parts[0]), "hole at " + pair.Key);
        }
        for (int i = 0; i < output.Length; i += 3)
        {
            var n = TriangleNormal(positions, output[i], output[i + 1], output[i + 2]);
            var a = P(positions, output[i]);
            Assert.That(Dot(n, a), Is.GreaterThan(0), "triangle facing inwards");
        }

        double originalVolume = Volume(positions, triangles), volume = Volume(positions, output);
        Assert.That(volume / originalVolume, Is.InRange(0.95, 1.0));

        // Every original vertex stays close to the simplified surface.
        double worst = 0;
        for (int v = 0; v < positions.Length / 3; v++)
        {
            var p = P(positions, v);
            double best = double.MaxValue;
            for (int i = 0; i < output.Length; i += 3)
                best = Math.Min(best, PointTriangleDistance(p, P(positions, output[i]), P(positions, output[i + 1]), P(positions, output[i + 2])));
            worst = Math.Max(worst, best);
        }
        Assert.That(worst, Is.LessThan(0.05), "largest distance from an original vertex to the simplified sphere (radius 1)");
    }

    [Test]
    public void UvSeam_DoesNotTearOrMixSides()
    {
        // A 16 x 16 grid whose column x = 8 is duplicated: the left half uses the
        // originals and the right half the copies, as a UV seam does.
        Grid(16, out var gridPositions, out var gridTriangles);
        int row = 17, count = row * row;
        var positions = new List<float>(gridPositions);
        var copyOf = new Dictionary<int, int>();
        for (int y = 0; y <= 16; y++)
        {
            int v = 8 + y * row;
            copyOf[v] = positions.Count / 3;
            positions.Add(8); positions.Add(y); positions.Add(0);
        }
        var p = positions.ToArray();
        var triangles = (int[])gridTriangles.Clone();
        for (int i = 0; i < triangles.Length; i += 3)
        {
            double cx = (p[3 * triangles[i]] + p[3 * triangles[i + 1]] + p[3 * triangles[i + 2]]) / 3;
            if (cx < 8) continue;
            for (int k = 0; k < 3; k++)
                if (copyOf.TryGetValue(triangles[i + k], out int copy)) triangles[i + k] = copy;
        }
        bool IsRight(int v) => v >= count || p[3 * v] > 8;

        var result = MeshSimplifier.Simplify(p, new[] { triangles }, new MeshSimplifier.Options { TargetRatio = 0.25f });
        AssertValid(result, p);
        Assert.That(result.SeamVertices, Is.EqualTo(15), "the 15 inner positions of the seam");
        Assert.That(result.TriangleCount, Is.LessThanOrEqualTo(128));

        var output = result.Indices[0];
        var seamLeft = new HashSet<string>();
        var seamRight = new HashSet<string>();
        for (int i = 0; i < output.Length; i += 3)
        {
            bool right = IsRight(output[i]);
            for (int k = 0; k < 3; k++)
            {
                int v = output[i + k];
                Assert.That(IsRight(v), Is.EqualTo(right), "a triangle uses vertices from both sides of the seam");
                if (p[3 * v] == 8) (right ? seamRight : seamLeft).Add(PositionKey(p, v));
            }
        }
        Assert.That(seamLeft.SetEquals(seamRight), "the two sides use different seam positions: a crack");
        Assert.That(TotalArea(p, output), Is.EqualTo(256.0).Within(1e-6));

        // Closed by position everywhere except the outer square.
        foreach (var edge in OpenEdges(p, output))
            foreach (var end in edge)
            {
                var xy = end.Split(',');
                float x = float.Parse(xy[0]), y = float.Parse(xy[1]);
                Assert.That(x == 0 || x == 16 || y == 0 || y == 16, "open edge inside the mesh at " + end);
            }

        // Compact keeps every triangle at the same positions.
        var newToOld = MeshSimplifier.Compact(result.Indices, p.Length / 3, out var remapped);
        Assert.That(newToOld.Length, Is.LessThan(p.Length / 3));
        for (int i = 0; i < output.Length; i++)
            Assert.That(newToOld[remapped[0][i]], Is.EqualTo(output[i]));
        Assert.That(new HashSet<int>(newToOld).Count, Is.EqualTo(newToOld.Length), "each kept vertex appears once");
    }

    [Test]
    public void MaterialBorder_StaysCrackFree()
    {
        // Two submeshes that share the vertices of column x = 8.
        Grid(16, out var p, out var triangles);
        var left = new List<int>();
        var right = new List<int>();
        for (int i = 0; i < triangles.Length; i += 3)
        {
            double cx = (p[3 * triangles[i]] + p[3 * triangles[i + 1]] + p[3 * triangles[i + 2]]) / 3;
            (cx < 8 ? left : right).AddRange(new[] { triangles[i], triangles[i + 1], triangles[i + 2] });
        }
        var result = MeshSimplifier.Simplify(p, new[] { left.ToArray(), right.ToArray() }, new MeshSimplifier.Options { TargetRatio = 0.25f });
        AssertValid(result, p);
        Assert.That(result.TriangleCount, Is.LessThanOrEqualTo(128));

        var seam0 = new HashSet<string>();
        var seam1 = new HashSet<string>();
        for (int s = 0; s < 2; s++)
            foreach (int v in result.Indices[s])
            {
                if (s == 0) Assert.That(p[3 * v], Is.LessThanOrEqualTo(8f), "submesh 0 crossed the material border");
                else Assert.That(p[3 * v], Is.GreaterThanOrEqualTo(8f), "submesh 1 crossed the material border");
                if (p[3 * v] == 8) (s == 0 ? seam0 : seam1).Add(PositionKey(p, v));
            }
        Assert.That(seam0.SetEquals(seam1), "the submeshes use different border positions: a crack");
        Assert.That(TotalArea(p, result.Indices[0]), Is.EqualTo(128.0).Within(1e-6));
        Assert.That(TotalArea(p, result.Indices[1]), Is.EqualTo(128.0).Within(1e-6));
    }

    [Test]
    public void OpenTube_KeepsBothBorderLoops()
    {
        Tube(32, 8, out var p, out var triangles);
        var result = MeshSimplifier.Simplify(p, new[] { triangles }, new MeshSimplifier.Options { TargetRatio = 0.5f, MaxError = 0.05f });
        AssertValid(result, p);
        Assert.That(result.TriangleCount, Is.LessThan(triangles.Length / 3));

        var open = OpenEdges(p, result.Indices[0]);
        var outgoing = new Dictionary<string, string>();
        foreach (var edge in open)
        {
            float za = float.Parse(edge[0].Split(',')[2]), zb = float.Parse(edge[1].Split(',')[2]);
            Assert.That(za == zb && (za == 0 || za == 2), "border edge left the top or bottom circle");
            Assert.That(outgoing.ContainsKey(edge[0]), Is.False, "two border edges leave one vertex");
            outgoing[edge[0]] = edge[1];
        }
        // Follow the border: exactly two closed loops.
        var visited = new HashSet<string>();
        int loops = 0;
        foreach (var start in outgoing.Keys)
        {
            if (visited.Contains(start)) continue;
            loops++;
            string at = start;
            while (visited.Add(at))
            {
                Assert.That(outgoing.ContainsKey(at), "border loop broken at " + at);
                at = outgoing[at];
            }
            Assert.That(at, Is.EqualTo(start));
        }
        Assert.That(loops, Is.EqualTo(2));
    }

    [Test]
    public void LockBorders_KeepsEveryBorderVertex()
    {
        Grid(12, out var p, out var triangles);
        var result = MeshSimplifier.Simplify(p, new[] { triangles }, new MeshSimplifier.Options { TargetRatio = 0.1f, LockBorders = true });
        AssertValid(result, p);
        Assert.That(result.LockedVertices, Is.EqualTo(48));
        var used = new HashSet<int>(result.Indices[0]);
        for (int y = 0; y <= 12; y++)
            for (int x = 0; x <= 12; x++)
                if (x == 0 || x == 12 || y == 0 || y == 12)
                    Assert.That(used.Contains(x + y * 13), "border vertex " + x + "," + y + " was removed");
        Assert.That(result.TriangleCount, Is.LessThan(triangles.Length / 3));
    }

    [Test]
    public void NonManifoldEdge_VerticesNeverMove()
    {
        // 4 x 4 "pages" sharing the spine x = 0 (like an open book).
        var p = new List<float>();
        var triangles = new List<int>();
        var spine = new int[5];
        for (int z = 0; z <= 4; z++)
        {
            spine[z] = p.Count / 3;
            p.Add(0); p.Add(0); p.Add(z);
        }
        // Four pages only 0.3 rad apart, wound alternately, so the spine edges
        // run both ways and look closed: only the non-manifold lock (an edge used
        // by more than two triangles) keeps the spine from moving onto a page.
        double[] angles = { 0, 0.3, 0.6, 0.9 };
        for (int page = 0; page < angles.Length; page++)
        {
            double angle = angles[page];
            bool flip = page % 2 == 1;
            var ids = new int[5, 5];
            for (int z = 0; z <= 4; z++)
            {
                ids[0, z] = spine[z];
                for (int r = 1; r <= 4; r++)
                {
                    ids[r, z] = p.Count / 3;
                    p.Add((float)(r * Math.Cos(angle))); p.Add((float)(r * Math.Sin(angle))); p.Add(z);
                }
            }
            for (int r = 0; r < 4; r++)
                for (int z = 0; z < 4; z++)
                {
                    if (flip) triangles.AddRange(new[] { ids[r, z], ids[r + 1, z + 1], ids[r + 1, z], ids[r, z], ids[r, z + 1], ids[r + 1, z + 1] });
                    else triangles.AddRange(new[] { ids[r, z], ids[r + 1, z], ids[r + 1, z + 1], ids[r, z], ids[r + 1, z + 1], ids[r, z + 1] });
                }
        }
        var positions = p.ToArray();
        var result = MeshSimplifier.Simplify(positions, new[] { triangles.ToArray() }, new MeshSimplifier.Options { TargetRatio = 0f, MaxError = 0f });
        AssertValid(result, positions);
        Assert.That(result.LockedVertices, Is.GreaterThanOrEqualTo(5));
        var used = new HashSet<int>(result.Indices[0]);
        foreach (int v in spine) Assert.That(used.Contains(v), "spine vertex " + v + " moved");
    }

    [Test]
    public void NoBorderWeight_BorderVerticesStillOnlySlideAlongTheBorder()
    {
        // Without border planes, moving a border vertex inwards costs nothing on
        // a flat grid; only the border rule stops it.
        Grid(12, out var p, out var triangles);
        var result = MeshSimplifier.Simplify(p, new[] { triangles }, new MeshSimplifier.Options { TargetRatio = 0.1f, BorderWeight = 0f });
        AssertValid(result, p);
        foreach (var edge in OpenEdges(p, result.Indices[0]))
            foreach (var end in edge)
            {
                var xy = end.Split(',');
                float x = float.Parse(xy[0]), y = float.Parse(xy[1]);
                Assert.That(x == 0 || x == 12 || y == 0 || y == 12, "border vertex " + end + " moved inside");
            }
    }

    [Test]
    public void ThinTriangularTube_StaysManifold()
    {
        // A 3-sided open tube: collapsing a ring edge would squash the tube into
        // a flat double strip. Only the link condition refuses it.
        Tube(3, 12, out var p, out var triangles);
        for (int i = 2; i < p.Length; i += 3) p[i] *= 5f;
        var result = MeshSimplifier.Simplify(p, new[] { triangles }, new MeshSimplifier.Options { TargetRatio = 0f, MaxError = 0f });
        AssertValid(result, p);
        var directed = PositionHalfEdges(p, result.Indices[0]);
        var undirected = new Dictionary<string, int>();
        foreach (var pair in directed)
        {
            Assert.That(pair.Value, Is.EqualTo(1), "edge used twice in one direction: " + pair.Key);
            var parts = pair.Key.Split('>');
            string key = string.CompareOrdinal(parts[0], parts[1]) < 0 ? parts[0] + "|" + parts[1] : parts[1] + "|" + parts[0];
            undirected.TryGetValue(key, out int n);
            undirected[key] = n + 1;
        }
        foreach (var pair in undirected) Assert.That(pair.Value, Is.LessThanOrEqualTo(2), "edge shared by more than two triangles: " + pair.Key);
        for (int i = 0; i < result.Indices[0].Length; i += 3)
        {
            var n = TriangleNormal(p, result.Indices[0][i], result.Indices[0][i + 1], result.Indices[0][i + 2]);
            Assert.That(Length(n), Is.GreaterThan(1e-9), "zero-area triangle");
        }
        // Both ends stay open: two border loops of three edges (a closed end
        // would mean a hole was filled in, turning the tube into a cone).
        var open = OpenEdges(p, result.Indices[0]);
        Assert.That(open.Count, Is.EqualTo(6));
        foreach (var edge in open)
            Assert.That(edge[0].Split(',')[2], Is.EqualTo(edge[1].Split(',')[2]), "border edge between the two ends");
    }

    [Test]
    public void SeamEndingInsideTheMesh_KeepsSidesApart()
    {
        // Column x = 8 is duplicated only from y = 0 to y = 7, so the seam ends at
        // (8, 8), a vertex both sides share. Sliding the seam's last vertex onto
        // it would put the two sides' attributes on one vertex.
        Grid(16, out var gridPositions, out var gridTriangles);
        int row = 17, count = row * row;
        var positions = new List<float>(gridPositions);
        var copyOf = new Dictionary<int, int>();
        for (int y = 0; y <= 7; y++)
        {
            copyOf[8 + y * row] = positions.Count / 3;
            positions.Add(8); positions.Add(y); positions.Add(0);
        }
        var p = positions.ToArray();
        var triangles = (int[])gridTriangles.Clone();
        for (int i = 0; i < triangles.Length; i += 3)
        {
            double cx = (p[3 * triangles[i]] + p[3 * triangles[i + 1]] + p[3 * triangles[i + 2]]) / 3;
            if (cx < 8) continue;
            for (int k = 0; k < 3; k++)
                if (copyOf.TryGetValue(triangles[i + k], out int copy)) triangles[i + k] = copy;
        }
        var result = MeshSimplifier.Simplify(p, new[] { triangles }, new MeshSimplifier.Options { TargetRatio = 0f, MaxError = 0f });
        AssertValid(result, p);
        var output = result.Indices[0];
        for (int i = 0; i < output.Length; i += 3)
        {
            bool usesCopy = false, usesLeftSeamOriginal = false;
            for (int k = 0; k < 3; k++)
            {
                int v = output[i + k];
                if (v >= count) usesCopy = true;
                else if (p[3 * v] == 8 && p[3 * v + 1] <= 7) usesLeftSeamOriginal = true;
            }
            Assert.That(usesCopy && usesLeftSeamOriginal, Is.False, "a triangle mixes both sides of the seam");
        }
        // Every triangle right of the seam that touches the seam line below y = 8
        // still uses the right side's copies.
        for (int i = 0; i < output.Length; i += 3)
        {
            double cx = (p[3 * output[i]] + p[3 * output[i + 1]] + p[3 * output[i + 2]]) / 3;
            if (cx <= 8) continue;
            for (int k = 0; k < 3; k++)
            {
                int v = output[i + k];
                if (v < count && p[3 * v] == 8 && p[3 * v + 1] <= 7) Assert.Fail("right-side triangle uses a left-side seam vertex");
            }
        }
    }

    [Test]
    public void QuadStrip_SimplifiesToOneQuad()
    {
        // 32 x 1 quads, all on straight borders: the cheapest-first order and the
        // border bookkeeping must get it down to a single quad without error.
        var p = new List<float>();
        for (int y = 0; y <= 1; y++)
            for (int x = 0; x <= 32; x++) { p.Add(x); p.Add(y); p.Add(0); }
        var triangles = new List<int>();
        for (int x = 0; x < 32; x++)
        {
            int a = x, b = x + 1, c = x + 33, d = x + 34;
            triangles.AddRange(new[] { a, b, d, a, d, c });
        }
        var positions = p.ToArray();
        var result = MeshSimplifier.Simplify(positions, new[] { triangles.ToArray() }, new MeshSimplifier.Options { TargetRatio = 0f });
        AssertValid(result, positions);
        Assert.That(result.TriangleCount, Is.EqualTo(2));
        Assert.That(TotalArea(positions, result.Indices[0]), Is.EqualTo(32.0).Within(1e-6));
    }

    [Test]
    public void IrregularFlatSquare_SimplifiesToTwoTriangles([Values(1, 2, 3, 4)] int seed)
    {
        // A flat 20 x 20 square with jittered inner vertices and random diagonals.
        // Every collapse except cutting a corner is free, so it must end as the
        // two triangles of the square, with the area kept and nothing flipped.
        // This needs border vertices to keep sliding after their neighbours
        // collapse (the border neighbours are kept up to date).
        var rng = new Random(seed);
        int n = 20, row = n + 1;
        var p = new float[row * row * 3];
        for (int y = 0; y <= n; y++)
            for (int x = 0; x <= n; x++)
            {
                int i = x + y * row;
                p[3 * i] = x + (x > 0 && x < n ? (float)(rng.NextDouble() * 0.8 - 0.4) : 0f);
                p[3 * i + 1] = y + (y > 0 && y < n ? (float)(rng.NextDouble() * 0.8 - 0.4) : 0f);
            }
        var triangles = new List<int>();
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                int a = x + y * row, b = a + 1, c = a + row, d = c + 1;
                if (rng.Next(2) == 0) triangles.AddRange(new[] { a, b, d, a, d, c });
                else triangles.AddRange(new[] { a, b, c, b, d, c });
            }
        var result = MeshSimplifier.Simplify(p, new[] { triangles.ToArray() }, new MeshSimplifier.Options { TargetRatio = 0f });
        AssertValid(result, p);
        Assert.That(result.TriangleCount, Is.EqualTo(2));
        Assert.That(TotalArea(p, result.Indices[0]), Is.EqualTo((double)n * n).Within(1e-3));
        var output = result.Indices[0];
        for (int i = 0; i < output.Length; i += 3)
            Assert.That(TriangleNormal(p, output[i], output[i + 1], output[i + 2])[2], Is.GreaterThan(0));
    }

    [Test]
    public void CollapseThatMakesAZeroAreaTriangle_IsRefused()
    {
        // F = (0,1) can slide down the straight left border onto T = (0,0) at no
        // cost, but that would turn triangle F, B, C into T, B, C: three points on
        // one line. The facing check cannot see it (the new normal is zero).
        var p = new float[]
        {
            0, 0, 0,   // 0 T
            0, 1, 0,   // 1 F
            1, 0, 0,   // 2 B
            2, 0, 0,   // 3 C
            2, 2, 0,   // 4 D
            0, 2, 0,   // 5 E
        };
        // F is listed first so that, among the free collapses, F onto T is tried
        // first. Stop after one collapse, so a later collapse cannot hide a bad one.
        var triangles = new[] { 1, 0, 2, 1, 2, 3, 1, 3, 4, 1, 4, 5 };
        var result = MeshSimplifier.Simplify(p, new[] { triangles }, new MeshSimplifier.Options { TargetTriangles = 3, MaxError = 0f });
        Assert.That(result.TriangleCount, Is.EqualTo(3));
        AssertValid(result, p);
        var output = result.Indices[0];
        for (int i = 0; i < output.Length; i += 3)
            Assert.That(Length(TriangleNormal(p, output[i], output[i + 1], output[i + 2])), Is.GreaterThan(1e-9), "zero-area triangle");
    }

    [Test]
    public void Tetrahedron_CannotCollapseAndDoesNotBreak()
    {
        var p = new float[] { 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0, 1 };
        var triangles = new[] { 0, 2, 1, 0, 1, 3, 0, 3, 2, 1, 2, 3 };
        var result = MeshSimplifier.Simplify(p, new[] { triangles }, new MeshSimplifier.Options { TargetRatio = 0f, MaxError = 0f });
        AssertValid(result, p);
        Assert.That(result.TriangleCount, Is.EqualTo(4));
        Assert.That(result.Collapses, Is.EqualTo(0));
    }

    [Test]
    public void ErrorLimit_StopsOnCurvesButNotOnFlats()
    {
        Icosphere(2, out var sphere, out var sphereTriangles);
        var curved = MeshSimplifier.Simplify(sphere, new[] { sphereTriangles }, new MeshSimplifier.Options { TargetRatio = 0.5f, MaxError = 1e-5f });
        Assert.That(curved.Collapses, Is.EqualTo(0));
        Assert.That(curved.TriangleCount, Is.EqualTo(sphereTriangles.Length / 3));

        Grid(8, out var flat, out var flatTriangles);
        var plane = MeshSimplifier.Simplify(flat, new[] { flatTriangles }, new MeshSimplifier.Options { TargetRatio = 0.5f, MaxError = 1e-5f });
        Assert.That(plane.TriangleCount, Is.LessThanOrEqualTo(64));
    }

    [Test]
    public void SameInput_SameOutput()
    {
        Icosphere(2, out var p, out var triangles);
        var options = new MeshSimplifier.Options { TargetRatio = 0.3f, MaxError = 0.1f };
        var a = MeshSimplifier.Simplify(p, new[] { triangles }, options);
        var b = MeshSimplifier.Simplify(p, new[] { triangles }, options);
        Assert.That(b.Indices[0], Is.EqualTo(a.Indices[0]));
    }

    [Test]
    public void TargetAboveCount_ReturnsACopy()
    {
        Grid(2, out var p, out var triangles);
        var result = MeshSimplifier.Simplify(p, new[] { triangles, null }, new MeshSimplifier.Options { TargetTriangles = 100 });
        Assert.That(result.Indices[0], Is.EqualTo(triangles));
        Assert.That(result.Indices[0], Is.Not.SameAs(triangles));
        Assert.That(result.Indices[1], Is.Empty);
        Assert.That(result.TriangleCount, Is.EqualTo(8));
    }

    [Test]
    public void TargetCount_FollowsRatioOrCount()
    {
        Assert.That(MeshSimplifier.TargetCount(1000, new MeshSimplifier.Options { TargetRatio = 0.25f }), Is.EqualTo(250));
        Assert.That(MeshSimplifier.TargetCount(1000, new MeshSimplifier.Options { TargetTriangles = 300, TargetRatio = 0.1f }), Is.EqualTo(300));
        Assert.That(MeshSimplifier.TargetCount(1000, new MeshSimplifier.Options { TargetTriangles = 5000 }), Is.EqualTo(1000));
        Assert.That(MeshSimplifier.TargetCount(1000, new MeshSimplifier.Options { TargetRatio = float.NaN }), Is.EqualTo(1000));
        Assert.That(MeshSimplifier.TargetCount(1000, new MeshSimplifier.Options { TargetRatio = -1f }), Is.EqualTo(0));
        Assert.That(MeshSimplifier.TargetCount(0, new MeshSimplifier.Options()), Is.EqualTo(0));
    }

    [Test]
    public void BadInput_Throws()
    {
        var p = new float[] { 0, 0, 0, 1, 0, 0, 0, 1, 0 };
        Assert.Throws<ArgumentNullException>(() => MeshSimplifier.Simplify(null, new[] { new[] { 0, 1, 2 } }));
        Assert.Throws<ArgumentNullException>(() => MeshSimplifier.Simplify(p, null));
        Assert.Throws<ArgumentException>(() => MeshSimplifier.Simplify(new float[] { 0, 0 }, new[] { new[] { 0, 1, 2 } }));
        Assert.Throws<ArgumentException>(() => MeshSimplifier.Simplify(p, new[] { new[] { 0, 1 } }));
        Assert.Throws<ArgumentOutOfRangeException>(() => MeshSimplifier.Simplify(p, new[] { new[] { 0, 1, 3 } }));
        var nan = new float[] { 0, 0, 0, 1, 0, 0, 0, float.NaN, 0, 1, 1, 0 };
        Assert.Throws<ArgumentException>(() => MeshSimplifier.Simplify(nan, new[] { new[] { 0, 1, 2, 1, 3, 2 } }, new MeshSimplifier.Options { TargetRatio = 0.5f }));
        Assert.Throws<ArgumentOutOfRangeException>(() => MeshSimplifier.Compact(new[] { new[] { 0, 5, 1 } }, 3, out _));
    }

    [Test]
    public void Sources_SayWhereEveryTriangleCameFrom()
    {
        Icosphere(2, out float[] positions, out int[] triangles);
        int half = triangles.Length / 6 * 3;
        int[][] parts = { new int[half], new int[triangles.Length - half] };
        Array.Copy(triangles, parts[0], half);
        Array.Copy(triangles, half, parts[1], 0, parts[1].Length);
        foreach (int target in new[] { 100, 100000 })
        {
            MeshSimplifier.Result r = MeshSimplifier.Simplify(positions, parts, new MeshSimplifier.Options { TargetTriangles = target, MaxError = 0f });
            for (int s = 0; s < 2; s++)
            {
                Assert.AreEqual(r.Indices[s].Length / 3, r.Sources[s].Length);
                var seen = new HashSet<int>();
                foreach (int from in r.Sources[s])
                {
                    Assert.That(from, Is.InRange(0, parts[s].Length / 3 - 1));
                    Assert.IsTrue(seen.Add(from), "each comes from another one");
                }
                if (target < 1000) continue;
                for (int i = 0; i < r.Indices[s].Length; i++) Assert.AreEqual(parts[s][r.Sources[s][i / 3] * 3 + i % 3], r.Indices[s][i], "nothing to do: nothing changed");
            }
        }
    }
}
#endif
