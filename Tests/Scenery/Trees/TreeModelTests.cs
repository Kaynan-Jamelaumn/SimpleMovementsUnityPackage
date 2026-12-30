#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using NUnit.Framework;

/// <summary>
/// TreeModel (pure C#): wood and leaves are told apart, only what nobody can see is taken out, simpler levels keep the
/// size of the crown and the colours, and every point knows how the wind moves it.
/// </summary>
public class TreeModelTests
{
    // ---------- tree builders ----------

    private sealed class Mesh
    {
        public readonly List<float> P = new List<float>(), N = new List<float>(), Uv = new List<float>();
        public readonly List<int> T = new List<int>();
        public readonly List<bool> Wood = new List<bool>();

        /// <summary>A flat triangle with vertices of its own, all of one colour of the palette.</summary>
        public void Flat(double[] a, double[] b, double[] c, float u, bool wood)
        {
            double x1 = b[0] - a[0], y1 = b[1] - a[1], z1 = b[2] - a[2], x2 = c[0] - a[0], y2 = c[1] - a[1], z2 = c[2] - a[2];
            double nx = y1 * z2 - z1 * y2, ny = z1 * x2 - x1 * z2, nz = x1 * y2 - y1 * x2, l = Math.Sqrt(nx * nx + ny * ny + nz * nz);
            foreach (double[] v in new[] { a, b, c })
            {
                T.Add(P.Count / 3);
                P.AddRange(new[] { (float)v[0], (float)v[1], (float)v[2] });
                N.AddRange(new[] { (float)(nx / l), (float)(ny / l), (float)(nz / l) });
                Uv.AddRange(new[] { u, 0.5f });
            }
            Wood.Add(wood);
        }

        /// <summary>A closed round trunk along y.</summary>
        public void Trunk(double x, double z, double radius, double from, double to, int sides, int rings, float u)
        {
            double[] At(int i, int r) => new[] { x + radius * Math.Cos(i * 2 * Math.PI / sides), from + (to - from) * r / rings, z + radius * Math.Sin(i * 2 * Math.PI / sides) };
            for (int i = 0; i < sides; i++)
            {
                for (int r = 0; r < rings; r++)
                {
                    Flat(At(i, r), At(i, r + 1), At(i + 1, r), u, true);
                    Flat(At(i + 1, r), At(i, r + 1), At(i + 1, r + 1), u, true);
                }
                Flat(new[] { x, from, z }, At(i, 0), At(i + 1, 0), u, true);
                Flat(new[] { x, to, z }, At(i + 1, rings), At(i, rings), u, true);
            }
        }

        /// <summary>A closed clump of leaves.</summary>
        public void Ball(double x, double y, double z, double radius, int splits, float u)
        {
            double t = (1 + Math.Sqrt(5)) / 2;
            double[][] v = { new[] { -1, t, 0 }, new[] { 1, t, 0 }, new[] { -1, -t, 0 }, new[] { 1, -t, 0 }, new[] { 0, -1, t }, new[] { 0, 1, t }, new[] { 0, -1, -t }, new[] { 0, 1, -t }, new[] { t, 0, -1 }, new[] { t, 0, 1 }, new[] { -t, 0, -1 }, new[] { -t, 0, 1 } };
            int[] f = { 0, 11, 5, 0, 5, 1, 0, 1, 7, 0, 7, 10, 0, 10, 11, 1, 5, 9, 5, 11, 4, 11, 10, 2, 10, 7, 6, 7, 1, 8, 3, 9, 4, 3, 4, 2, 3, 2, 6, 3, 6, 8, 3, 8, 9, 4, 9, 5, 2, 4, 11, 6, 2, 10, 8, 6, 7, 9, 8, 1 };
            void Split(double[] a, double[] b, double[] c, int left)
            {
                if (left == 0)
                {
                    double[] Put(double[] d)
                    {
                        double l = radius / Math.Sqrt(d[0] * d[0] + d[1] * d[1] + d[2] * d[2]);
                        return new[] { x + d[0] * l, y + d[1] * l, z + d[2] * l };
                    }
                    double[] p = Put(a), q = Put(b), r = Put(c);
                    double nx = (q[1] - p[1]) * (r[2] - p[2]) - (q[2] - p[2]) * (r[1] - p[1]), ny = (q[2] - p[2]) * (r[0] - p[0]) - (q[0] - p[0]) * (r[2] - p[2]), nz = (q[0] - p[0]) * (r[1] - p[1]) - (q[1] - p[1]) * (r[0] - p[0]);
                    if (nx * (p[0] - x) + ny * (p[1] - y) + nz * (p[2] - z) > 0) Flat(p, q, r, u, false);
                    else Flat(p, r, q, u, false);
                    return;
                }
                double[] Middle(double[] d, double[] e)
                {
                    double[] m = { d[0] + e[0], d[1] + e[1], d[2] + e[2] };
                    double l = Math.Sqrt(m[0] * m[0] + m[1] * m[1] + m[2] * m[2]);
                    return new[] { m[0] / l, m[1] / l, m[2] / l };
                }
                double[] ab = Middle(a, b), bc = Middle(b, c), ca = Middle(c, a);
                Split(a, ab, ca, left - 1);
                Split(b, bc, ab, left - 1);
                Split(c, ca, bc, left - 1);
                Split(ab, bc, ca, left - 1);
            }
            for (int i = 0; i < v.Length; i++)
            {
                double l = Math.Sqrt(1 + t * t);
                v[i] = new[] { v[i][0] / l, v[i][1] / l, v[i][2] / l };
            }
            for (int i = 0; i < f.Length; i += 3) Split(v[f[i]], v[f[i + 1]], v[f[i + 2]], splits);
        }

        public TreeSource.Part Part(TreeRole role, bool opaque = true) => new TreeSource.Part { Triangles = T.ToArray(), Role = role, Opaque = opaque };
    }

    private static TreeSource LowPoly(out Mesh mesh, bool tell)
    {
        mesh = new Mesh();
        mesh.Trunk(0, 0, 0.25, 0, 3, 10, 6, 0.1f);
        mesh.Ball(0, 4, 0, 1.4, 2, 0.5f);
        mesh.Ball(1.2, 3.6, 0.2, 1.1, 2, 0.55f);
        mesh.Ball(-1, 3.8, -0.6, 1.1, 2, 0.6f);
        mesh.Ball(0.1, 4.9, 0.7, 1, 2, 0.65f);
        TreeSource.Part part = mesh.Part(TreeRole.Auto);
        if (tell) part.Wood = mesh.Wood.ToArray();
        return new TreeSource { Positions = mesh.P.ToArray(), Normals = mesh.N.ToArray(), Uvs = mesh.Uv.ToArray(), Parts = new[] { part } };
    }

    /// <summary>A trunk, and leaves on crossed cards with a texture that has holes.</summary>
    private static TreeSource Cards(int count)
    {
        var trunk = new Mesh();
        trunk.Trunk(0, 0, 0.2, 0, 4, 12, 8, 0.1f);
        float[] p = trunk.P.ToArray(), n = trunk.N.ToArray(), uv = trunk.Uv.ToArray();
        var positions = new List<float>(p);
        var normals = new List<float>(n);
        var uvs = new List<float>(uv);
        var leaves = new List<int>();
        uint state = 5;
        for (int i = 0; i < count; i++)
        {
            double a = GrassScatter.Next(ref state) * 2 * Math.PI, r = 0.3 + 1.5 * GrassScatter.Next(ref state), y = 2.5 + 2 * GrassScatter.Next(ref state), turn = GrassScatter.Next(ref state) * Math.PI;
            double x = Math.Cos(a) * r, z = Math.Sin(a) * r, ux = Math.Cos(turn) * 0.2, uz = Math.Sin(turn) * 0.2;
            int at = positions.Count / 3;
            for (int k = 0; k < 4; k++)
            {
                double s = (k & 1) * 2 - 1, up = (k >> 1) * 0.4;
                positions.AddRange(new[] { (float)(x + ux * s), (float)(y + up), (float)(z + uz * s) });
                normals.AddRange(new[] { 0f, 1f, 0f });
                uvs.AddRange(new[] { (k & 1) * 1f, (k >> 1) * 1f });
            }
            leaves.AddRange(new[] { at, at + 2, at + 1, at + 1, at + 2, at + 3 });
        }
        return new TreeSource
        {
            Positions = positions.ToArray(), Normals = normals.ToArray(), Uvs = uvs.ToArray(),
            Parts = new[] { trunk.Part(TreeRole.Auto), new TreeSource.Part { Triangles = leaves.ToArray(), Role = TreeRole.Leaves } }
        };
    }

    private static double AreaSeen(TreeLevel level, int axis)
    {
        // The shadow of the level along x or z on a fine grid.
        const int side = 256;
        var hit = new bool[side * side];
        float[] p = level.Positions;
        foreach (int[] part in level.Triangles)
            for (int t = 0; t < part.Length; t += 3)
            {
                double U(int k) => (p[part[t + k] * 3 + axis] + 4) / 8 * side;
                double V(int k) => p[part[t + k] * 3 + 1] / 8 * side;
                double area = (U(1) - U(0)) * (V(2) - V(0)) - (V(1) - V(0)) * (U(2) - U(0));
                if (Math.Abs(area) < 1e-9) continue;
                for (int j = (int)Math.Max(0, Math.Min(V(0), Math.Min(V(1), V(2)))); j <= Math.Min(side - 1, Math.Max(V(0), Math.Max(V(1), V(2)))); j++)
                    for (int i = (int)Math.Max(0, Math.Min(U(0), Math.Min(U(1), U(2)))); i <= Math.Min(side - 1, Math.Max(U(0), Math.Max(U(1), U(2)))); i++)
                    {
                        double x = i + 0.5, y = j + 0.5;
                        double a = ((U(1) - x) * (V(2) - y) - (V(1) - y) * (U(2) - x)) / area, b = ((U(2) - x) * (V(0) - y) - (V(2) - y) * (U(0) - x)) / area;
                        if (a >= 0 && b >= 0 && a + b <= 1) hit[j * side + i] = true;
                    }
            }
        int n = 0;
        foreach (bool h in hit) n += h ? 1 : 0;
        return n;
    }

    // ---------- tests ----------

    [TestCase(true)]
    [TestCase(false)]
    public void LowPolyTree_KnowsItsTrunkItsCrownAndItsSize(bool tell)
    {
        TreeModel m = TreeModel.Build(LowPoly(out Mesh mesh, tell));
        Assert.That(m.Ok, m.Problem);
        int wood = 0;
        foreach (bool w in mesh.Wood) wood += w ? 1 : 0;
        Assert.That(m.LeafTriangleCount, Is.EqualTo(mesh.Wood.Count - wood), "the clumps are the leaves, whether somebody says so or not");
        Assert.That(m.Height, Is.EqualTo(5.9f).Within(0.05f));
        Assert.That(m.CrownBottom, Is.EqualTo(2.5f).Within(0.15f));
        Assert.That(m.Trunk.Found, Is.True);
        Assert.That(m.Trunk.Radius, Is.EqualTo(0.25f).Within(0.04f));
        Assert.That(m.Trunk.BottomX, Is.EqualTo(0f).Within(0.03f));
        Assert.That(m.Trunk.TopY, Is.GreaterThan(1.5f));
    }

    [Test]
    public void FirstLevel_IsTheTreeWithoutWhatIsInsideOtherClumps()
    {
        TreeModel m = TreeModel.Build(LowPoly(out Mesh mesh, true));
        TreeLevel first = m.Levels[0];
        Assert.That(m.HiddenTriangles, Is.GreaterThan(mesh.Wood.Count / 10), "the clumps lie in each other");
        Assert.That(first.TriangleCount + m.HiddenTriangles, Is.EqualTo(m.SourceTriangles));
        // What is left has not moved, and every triangle that is gone was inside one of the balls (or the trunk's top in one).
        var left = new HashSet<(float, float, float, float, float, float, float, float, float)>();
        foreach (int[] part in first.Triangles)
            for (int t = 0; t < part.Length; t += 3) left.Add(Corners(first.Positions, part, t));
        double[][] balls = { new[] { 0, 4, 0, 1.4 }, new[] { 1.2, 3.6, 0.2, 1.1 }, new[] { -1, 3.8, -0.6, 1.1 }, new[] { 0.1, 4.9, 0.7, 1 } };
        float[] p = mesh.P.ToArray();
        int[] all = mesh.T.ToArray();
        int gone = 0;
        for (int t = 0; t < all.Length; t += 3)
        {
            if (left.Contains(Corners(p, all, t))) continue;
            gone++;
            double x = (p[all[t] * 3] + p[all[t + 1] * 3] + p[all[t + 2] * 3]) / 3, y = (p[all[t] * 3 + 1] + p[all[t + 1] * 3 + 1] + p[all[t + 2] * 3 + 1]) / 3, z = (p[all[t] * 3 + 2] + p[all[t + 1] * 3 + 2] + p[all[t + 2] * 3 + 2]) / 3;
            bool inside = false;
            foreach (double[] b in balls)
            {
                double d = Math.Sqrt((x - b[0]) * (x - b[0]) + (y - b[1]) * (y - b[1]) + (z - b[2]) * (z - b[2]));
                inside |= d < b[3] * 0.97;
            }
            Assert.That(inside, $"triangle {t / 3} at {x:0.00} {y:0.00} {z:0.00} could be seen");
        }
        Assert.That(gone, Is.EqualTo(m.HiddenTriangles));
        for (int axis = 0; axis <= 2; axis += 2)
        {
            TreeModel whole = TreeModel.Build(LowPoly(out _, true), new TreeModel.Options { TakeOutHidden = false });
            Assert.That(AreaSeen(first, axis), Is.EqualTo(AreaSeen(whole.Levels[0], axis)), "the same shape from the side");
        }
    }

    private static (float, float, float, float, float, float, float, float, float) Corners(float[] p, int[] of, int t) =>
        (p[of[t] * 3], p[of[t] * 3 + 1], p[of[t] * 3 + 2], p[of[t + 1] * 3], p[of[t + 1] * 3 + 1], p[of[t + 1] * 3 + 2], p[of[t + 2] * 3], p[of[t + 2] * 3 + 1], p[of[t + 2] * 3 + 2]);

    [Test]
    public void Levels_GetSimplerAndCoverAsMuch()
    {
        foreach (TreeSource source in new[] { LowPoly(out _, true), Cards(700) })
        {
            TreeModel m = TreeModel.Build(source);
            Assert.That(m.Levels.Length, Is.GreaterThanOrEqualTo(3));
            double x = AreaSeen(m.Levels[0], 0), z = AreaSeen(m.Levels[0], 2);
            float before = 0f;
            for (int l = 0; l < m.Levels.Length; l++)
            {
                TreeLevel level = m.Levels[l];
                Check(level, source);
                if (l > 0) Assert.That(level.TriangleCount, Is.LessThan(m.Levels[l - 1].TriangleCount * 0.76), "worth a level");
                Assert.That(level.HandOver, Is.GreaterThan(before), "each takes over farther away");
                before = level.HandOver;
                double share = (AreaSeen(level, 0) + AreaSeen(level, 2)) / (x + z);
                Assert.That(share, Is.InRange(0.86, 1.2), $"level {l} covers {share:0.00} of what the tree covers");
            }
            Assert.That(before, Is.EqualTo(GrassMath.Never), "the last one never hands over");
            Assert.That(m.Levels[m.Levels.Length - 1].TriangleCount, Is.LessThan(400));
        }
    }

    /// <summary>How much of a level's wood shows from the side (what does not flutter).</summary>
    private static double WoodSeen(TreeLevel level)
    {
        var wood = new int[level.Triangles.Length][];
        for (int p = 0; p < wood.Length; p++) wood[p] = Array.FindAll(level.Triangles[p], v => level.Wind[v * 4] == 0);
        return AreaSeen(new TreeLevel { Positions = level.Positions, Triangles = wood }, 0);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void EveryLevel_KeepsItsTrunk(bool cards)
    {
        TreeModel m = TreeModel.Build(cards ? Cards(700) : LowPoly(out Mesh _, true));
        Assert.That(m.Ok, m.Problem);
        Assert.That(m.Levels.Length, Is.GreaterThan(2));
        double whole = WoodSeen(m.Levels[0]);
        for (int l = 1; l < m.Levels.Length; l++) Assert.That(WoodSeen(m.Levels[l]) / whole, Is.InRange(0.7, 1.3), "level " + l);
    }

    [Test]
    public void Trunk_WithTheMaterialOfTheLeavesIsWood()
    {
        TreeSource source = Cards(100);
        var part = new TreeSource.Part { Role = TreeRole.Auto, Opaque = false };
        int[] trunk = source.Parts[0].Triangles, leaves = source.Parts[1].Triangles;
        part.Triangles = new int[trunk.Length + leaves.Length];
        trunk.CopyTo(part.Triangles, 0);
        leaves.CopyTo(part.Triangles, trunk.Length);
        part.Solid = new bool[part.Triangles.Length / 3];
        for (int t = 0; t < trunk.Length / 3; t++) part.Solid[t] = true;
        source.Parts = new[] { part };
        TreeModel m = TreeModel.Build(source);
        Assert.That(m.LeafTriangleCount, Is.EqualTo(leaves.Length / 3));
        Assert.That(m.Trunk.Found);
    }

    [Test]
    public void Colours_FollowTheirVertices()
    {
        TreeSource source = LowPoly(out Mesh mesh, true);
        source.Uvs = new float[source.Uvs.Length]; // no palette: the colours are in the vertices alone
        source.Colours = new byte[source.VertexCount * 3];
        for (int t = 0; t < mesh.Wood.Count; t++)
            for (int v = t * 3; v < t * 3 + 3; v++) source.Colours[v * 3 + (mesh.Wood[t] ? 0 : 1)] = 200;
        TreeModel m = TreeModel.Build(source);
        foreach (TreeLevel level in m.Levels)
        {
            Assert.That(level.Colours.Length, Is.EqualTo(level.VertexCount * 3));
            for (int v = 0; v < level.VertexCount; v++)
                Assert.That(level.Colours[v * 3 + (level.Wind[v * 4] == 0 ? 0 : 1)], Is.EqualTo(200), "wood is red, leaves are green");
        }
    }

    private static void Check(TreeLevel level, TreeSource source)
    {
        int n = level.VertexCount;
        Assert.That(level.Normals.Length, Is.EqualTo(n * 3));
        Assert.That(level.Uvs.Length, Is.EqualTo(n * 2));
        Assert.That(level.Wind.Length, Is.EqualTo(n * 4));
        Assert.That(level.Triangles.Length, Is.EqualTo(source.Parts.Length), "a list per material");
        int triangles = 0;
        foreach (int[] part in level.Triangles)
        {
            triangles += part.Length / 3;
            foreach (int i in part) Assert.That(i, Is.InRange(0, n - 1));
        }
        Assert.That(triangles, Is.EqualTo(level.TriangleCount));
        for (int v = 0; v < n; v++)
        {
            double l = Math.Sqrt(level.Normals[v * 3] * level.Normals[v * 3] + level.Normals[v * 3 + 1] * level.Normals[v * 3 + 1] + level.Normals[v * 3 + 2] * level.Normals[v * 3 + 2]);
            Assert.That(l, Is.EqualTo(1).Within(1e-3), "a direction");
        }
    }

    [Test]
    public void SimplerLevels_OnlyHaveColoursOfTheTree_AndLightFromOutside()
    {
        TreeModel m = TreeModel.Build(LowPoly(out Mesh mesh, true));
        var colours = new HashSet<float>(mesh.Uv);
        foreach (TreeLevel level in m.Levels)
        {
            for (int v = 0; v < level.VertexCount; v++) Assert.That(colours.Contains(level.Uvs[v * 2]), "a mixed colour lies somewhere else in the palette");
            foreach (int[] part in level.Triangles)
                for (int t = 0; t < part.Length; t += 3)
                {
                    Assert.That(level.Uvs[part[t] * 2], Is.EqualTo(level.Uvs[part[t + 1] * 2]), "flat");
                    TreePieces.Cross(level.Positions, part[t], part[t + 1], part[t + 2], out float x, out float y, out float z);
                    float along = x * level.Normals[part[t] * 3] + y * level.Normals[part[t] * 3 + 1] + z * level.Normals[part[t] * 3 + 2];
                    Assert.That(along, Is.GreaterThanOrEqualTo(-1e-6f), "lit from the side it is seen from");
                }
        }
    }

    [Test]
    public void Wind_WoodDoesNotFlutter_LeavesHangByTheirFoot_EqualPlacesMoveAlike()
    {
        TreeModel m = TreeModel.Build(Cards(300));
        foreach (TreeLevel level in m.Levels)
        {
            foreach (int i in level.Triangles[0]) Assert.That(level.Wind[i * 4], Is.EqualTo(0), "wood");
            int foot = 0, tip = 0;
            foreach (int i in level.Triangles[1])
            {
                Assert.That(level.Wind[i * 4], Is.GreaterThanOrEqualTo(26), "leaves");
                foot += level.Wind[i * 4] < 40 ? 1 : 0;
                tip += level.Wind[i * 4] > 250 ? 1 : 0;
            }
            Assert.That(foot, Is.GreaterThan(0));
            Assert.That(tip, Is.GreaterThan(0));
        }
        // Corners of a closed shape that lie in one place stay together.
        TreeLevel first = TreeModel.Build(LowPoly(out _, true)).Levels[0];
        var at = new Dictionary<(float, float, float, byte), (byte, byte, byte)>();
        for (int v = 0; v < first.VertexCount; v++)
        {
            var key = (first.Positions[v * 3], first.Positions[v * 3 + 1], first.Positions[v * 3 + 2], first.Wind[v * 4 + 1]);
            var moves = (first.Wind[v * 4], first.Wind[v * 4 + 2], first.Wind[v * 4 + 3]);
            if (at.TryGetValue(key, out (byte, byte, byte) before)) Assert.That(moves, Is.EqualTo(before));
            else at[key] = moves;
        }
    }

    [Test]
    public void LeafPoints_LieInTheCrown()
    {
        TreeModel m = TreeModel.Build(LowPoly(out _, true));
        Assert.That(m.Leaves.Length, Is.InRange(TreeModel.LeafPoints / 2, TreeModel.LeafPoints));
        foreach (TreeLeafPoint leaf in m.Leaves)
        {
            Assert.That(leaf.Y, Is.InRange(m.CrownBottom - 0.01f, m.MaxY));
            Assert.That(leaf.U, Is.GreaterThan(0.4f), "a leaf's colour, not the trunk's");
        }
    }

    [Test]
    public void WoodMesh_IsTheWoodAlone()
    {
        TreeModel m = TreeModel.Build(LowPoly(out _, true));
        m.WoodMesh(1000, out float[] p, out int[] t);
        Assert.That(t.Length / 3, Is.EqualTo(10 * 6 * 2 + 20));
        for (int v = 0; v < p.Length; v += 3) Assert.That(Math.Sqrt(p[v] * p[v] + p[v + 2] * p[v + 2]), Is.LessThan(0.26));
        m.WoodMesh(60, out p, out t);
        Assert.That(t.Length / 3, Is.InRange(12, 60));
    }

    [Test]
    public void BadModels_SayWhatIsWrong()
    {
        Assert.That(TreeModel.Build(null).Ok, Is.False);
        Assert.That(TreeModel.Build(new TreeSource()).Ok, Is.False);
        var part = new TreeSource.Part { Triangles = new[] { 0, 1, 7 } };
        Assert.That(TreeModel.Build(new TreeSource { Positions = new float[9], Parts = new[] { part } }).Problem, Does.Contain("broken"));
        part.Triangles = new[] { 0, 1, 2 };
        Assert.That(TreeModel.Build(new TreeSource { Positions = new float[9], Parts = new[] { part } }).Problem, Does.Contain("height"));
        Assert.That(TreeModel.Build(new TreeSource { Positions = new[] { 0f, 0, 0, 1, float.NaN, 0, 0, 1, 0 }, Parts = new[] { part } }).Ok, Is.False);
        // One triangle is a tree, too, if somebody wants it.
        TreeModel one = TreeModel.Build(new TreeSource { Positions = new[] { 0f, 0, 0, 1, 0, 0, 0, 1, 0 }, Parts = new[] { part } });
        Assert.That(one.Ok, one.Problem);
        Assert.That(one.Levels.Length, Is.EqualTo(1));
    }
}
#endif
