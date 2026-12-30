#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using NUnit.Framework;

/// <summary>GrassScatter and GrassSquares (pure C#): the brush's places and strength.</summary>
public class GrassScatterTests
{
    [TestCase(1f)]
    [TestCase(6f)]
    [TestCase(25f)]
    public void Circle_GivesTheDensityAskedFor(float density)
    {
        var places = new List<GrassScatter.Place>();
        GrassScatter.Circle(12.3f, -40.7f, 10f, density, 7, places);
        double expected = Math.PI * 100 * density;
        Assert.That(places.Count, Is.EqualTo(expected).Within(expected * 0.06 + 8));
        foreach (GrassScatter.Place p in places)
            Assert.That((p.X - 12.3) * (p.X - 12.3) + (p.Z + 40.7) * (p.Z + 40.7), Is.LessThanOrEqualTo(100.01));
    }

    [Test]
    public void Circle_StrokesThatOverlapUseTheSamePlaces()
    {
        var a = new List<GrassScatter.Place>();
        var b = new List<GrassScatter.Place>();
        GrassScatter.Circle(0f, 0f, 6f, 8f, 3, a);
        GrassScatter.Circle(2f, 1f, 6f, 8f, 3, b);
        var known = new HashSet<(float, float)>();
        foreach (GrassScatter.Place p in a) known.Add((p.X, p.Z));
        int both = 0;
        foreach (GrassScatter.Place p in b)
        {
            bool inA = p.X * p.X + p.Z * p.Z <= 36f;
            Assert.That(known.Contains((p.X, p.Z)), Is.EqualTo(inA));
            if (inA) both++;
        }
        Assert.That(both, Is.GreaterThan(300));
    }

    [Test]
    public void Rectangles_SideBySideShareNoPlaceAndMissNone()
    {
        var whole = new List<GrassScatter.Place>();
        GrassScatter.Rectangle(-10f, -10f, 10f, 10f, 5f, 1, whole);
        var parts = new HashSet<(float, float)>();
        int count = 0;
        for (int i = 0; i < 4; i++)
        {
            var part = new List<GrassScatter.Place>();
            float x = i % 2 == 0 ? -10f : 0f, z = i / 2 == 0 ? -10f : 0f;
            GrassScatter.Rectangle(x, z, x + 10f, z + 10f, 5f, 1, part);
            count += part.Count;
            foreach (GrassScatter.Place p in part) parts.Add((p.X, p.Z));
        }
        Assert.That(count, Is.EqualTo(whole.Count));
        Assert.That(parts.Count, Is.EqualTo(whole.Count));
    }

    [Test]
    public void Places_KeepTheirDistanceAndTheirOrderIsEven()
    {
        var places = new List<GrassScatter.Place>();
        GrassScatter.Circle(100f, 100f, 12f, 4f, 9, places);
        double nearest = 0, half = 0;
        foreach (GrassScatter.Place p in places)
        {
            double best = double.MaxValue;
            foreach (GrassScatter.Place q in places)
                if (q.X != p.X || q.Z != p.Z) best = Math.Min(best, Math.Sqrt((p.X - q.X) * (p.X - q.X) + (p.Z - q.Z) * (p.Z - q.Z)));
            nearest += best;
            if (p.Order < 0.5f) half++;
            Assert.That(p.Order, Is.InRange(0f, 1f));
        }
        // Points thrown at random lie 0.5 / sqrt(density) = 0.25 m apart on average; these keep clearly more.
        Assert.That(nearest / places.Count, Is.GreaterThan(0.27));
        Assert.That(half / places.Count, Is.EqualTo(0.5).Within(0.05), "half the strength fills half the places");
    }

    [Test]
    public void Brush_IsFullInsideAndSoftAtTheEdge()
    {
        Assert.That(GrassScatter.Brush(0f, 5f, 0.5f), Is.EqualTo(1f));
        Assert.That(GrassScatter.Brush(2.4f, 5f, 0.5f), Is.EqualTo(1f));
        Assert.That(GrassScatter.Brush(3.75f, 5f, 0.5f), Is.EqualTo(0.5f).Within(1e-3f));
        Assert.That(GrassScatter.Brush(5.1f, 5f, 0.5f), Is.EqualTo(0f));
        Assert.That(GrassScatter.Brush(4.99f, 5f, 0f), Is.EqualTo(1f), "a hard brush");
        Assert.That(GrassScatter.Brush(1f, 0f, 0.5f), Is.EqualTo(0f));
    }

    [Test]
    public void Pick_FollowsTheWeights()
    {
        var weights = new[] { 1f, 0f, 3f, -2f };
        var hits = new int[4];
        uint state = 77;
        for (int i = 0; i < 8000; i++) hits[GrassScatter.Pick(weights, GrassScatter.Next(ref state))]++;
        Assert.That(hits[0], Is.EqualTo(2000).Within(150));
        Assert.That(hits[1] + hits[3], Is.EqualTo(0));
        Assert.That(GrassScatter.Pick(weights, 1f), Is.EqualTo(2));
        Assert.That(GrassScatter.Pick(new[] { 0f }, 0.5f), Is.EqualTo(-1));
    }

    [Test]
    public void Squares_HoldOneTuftEach()
    {
        var squares = new GrassSquares();
        var places = new List<GrassScatter.Place>();
        GrassScatter.Rectangle(-20f, -20f, 20f, 20f, 9f, 5, places);
        squares.Reset(9f);
        foreach (GrassScatter.Place p in places) Assert.That(squares.Take(p.X, p.Z), Is.True, "every place has a square of its own");
        foreach (GrassScatter.Place p in places) Assert.That(squares.Take(p.X + 0.0002f, p.Z - 0.0002f), Is.False, "also after packing rounded it");
        squares.Reset(9f);
        Assert.That(squares.Take(places[0].X, places[0].Z), Is.True, "forgotten");
    }

    [Test]
    public void Patches_AreHalfAndHalfAndSoft()
    {
        double sum = 0;
        int bare = 0, full = 0;
        float most = 0f;
        for (int j = 0; j < 200; j++)
            for (int i = 0; i < 200; i++)
            {
                float x = i * 0.5f - 50f, z = j * 0.5f - 50f, n = GrassScatter.Patches(x, z, 6f, 9);
                Assert.That(n, Is.InRange(0f, 1f));
                sum += n;
                if (n < 0.05f) bare++;
                if (n > 0.95f) full++;
                most = Math.Max(most, Math.Abs(GrassScatter.Patches(x + 0.05f, z, 6f, 9) - n));
            }
        Assert.That(sum / 40000, Is.EqualTo(0.5).Within(0.1));
        Assert.That(bare, Is.GreaterThan(4000), "bare patches");
        Assert.That(full, Is.GreaterThan(4000), "full ones");
        Assert.That(most, Is.LessThan(0.12f), "no hard edges");
    }

    [TestCase(5u)]
    [TestCase(6u)]
    [TestCase(1234u)]
    public void Clouds_RepeatWithoutASeamAndLeaveClearSky(uint seed)
    {
        const int size = 128;
        float[] n = GrassScatter.Clouds(size, seed);
        double sum = 0, high = 0, inside = 0, across = 0;
        int clear = 0;
        for (int j = 0; j < size; j++)
            for (int i = 0; i < size; i++)
            {
                float v = n[j * size + i];
                sum += v;
                high = Math.Max(high, v);
                if (v <= 0f) clear++;
                double step = Math.Max(Math.Abs(v - n[j * size + (i + 1) % size]), Math.Abs(v - n[(j + 1) % size * size + i]));
                if (i == size - 1 || j == size - 1) across = Math.Max(across, step);
                else inside = Math.Max(inside, step);
            }
        Assert.That(across, Is.LessThanOrEqualTo(inside * 1.2), "no edge where it repeats");
        Assert.That(sum / n.Length, Is.EqualTo(0.27).Within(0.03));
        Assert.That(clear / (double)n.Length, Is.InRange(0.08, 0.3));
        Assert.That(high, Is.GreaterThan(0.85));
    }
}

/// <summary>GrassBlades (pure C#): reading blades out of a mesh and the levels made from them.</summary>
public class GrassBladesTests
{
    /// <summary>A tuft like the package's: eleven points per blade (a root, three rows with a ridge, a tip).</summary>
    private static void Tuft(int blades, bool withUv, out float[] positions, out float[] uvs, out int[] triangles)
    {
        var p = new List<float>();
        var uv = new List<float>();
        var t = new List<int>();
        var r = new Random(blades);
        for (int b = 0; b < blades; b++)
        {
            double turn = r.NextDouble() * 6.28, x = r.NextDouble() * 0.2 - 0.1, z = r.NextDouble() * 0.2 - 0.1, lean = 0.05 + r.NextDouble() * 0.1, height = 0.2 + r.NextDouble() * 0.1;
            double cos = Math.Cos(turn), sin = Math.Sin(turn);
            int first = p.Count / 3;
            void Point(double across, double y, double forward, double v)
            {
                p.Add((float)(x + cos * across - sin * forward)); p.Add((float)y); p.Add((float)(z + sin * across + cos * forward));
                uv.Add(0.5f); uv.Add((float)v);
            }
            Point(0, -0.005, 0, 0.01);
            double[] half = { 0.012, 0.010, 0.006 };
            for (int row = 0; row < 3; row++)
            {
                double v = 0.3 + row * 0.22, y = height * v, forward = lean * v * v;
                Point(-half[row], y, forward, v);
                Point(0, y, forward + 0.004, v);
                Point(half[row], y, forward, v);
            }
            Point(0, height, lean, 0.97);
            void Triangle(int a, int c, int d) { t.Add(first + a); t.Add(first + c); t.Add(first + d); }
            Triangle(0, 2, 1); Triangle(0, 3, 2);
            for (int row = 0; row < 2; row++)
            {
                int a = 1 + row * 3;
                for (int k = 0; k < 2; k++) { Triangle(a + k, a + k + 1, a + k + 4); Triangle(a + k, a + k + 4, a + k + 3); }
            }
            Triangle(7, 8, 10); Triangle(8, 9, 10);
        }
        positions = p.ToArray();
        uvs = withUv ? uv.ToArray() : null;
        triangles = t.ToArray();
    }

    [TestCase(1, true)]
    [TestCase(9, true)]
    [TestCase(25, false)]
    public void Build_KeepsTheTuftAndMakesItCheaper(int blades, bool withUv)
    {
        Tuft(blades, withUv, out float[] p, out float[] uv, out int[] t);
        GrassBlades.Result r = GrassBlades.Build(p, uv, t);
        Assert.That(r.Problem, Is.Null);
        GrassBlades.Level first = r.Levels[0];
        Assert.That(first.TriangleCount, Is.EqualTo(blades * 12), "the first level is the tuft as modelled");
        Assert.That(first.VertexCount, Is.EqualTo(blades * 11));
        var original = new HashSet<(float, float, float)>();
        for (int i = 0; i < p.Length; i += 3) original.Add(((float)Math.Round(p[i], 5), (float)Math.Round(p[i + 1], 5), (float)Math.Round(p[i + 2], 5)));
        for (int i = 0; i < first.Positions.Length; i += 3)
            Assert.That(original.Contains(((float)Math.Round(first.Positions[i], 5), (float)Math.Round(first.Positions[i + 1], 5), (float)Math.Round(first.Positions[i + 2], 5))), Is.True);

        float before = 0f;
        for (int l = 0; l < r.Levels.Length; l++)
        {
            GrassBlades.Level level = r.Levels[l];
            Assert.That(level.Coords.Length, Is.EqualTo(level.VertexCount * 4));
            Assert.That(level.Sides.Length, Is.EqualTo(level.Positions.Length));
            Assert.That(level.NextPositions.Length, Is.EqualTo(level.Positions.Length));
            Assert.That(level.NextSides.Length, Is.EqualTo(level.Positions.Length));
            foreach (int i in level.Triangles) Assert.That(i, Is.InRange(0, level.VertexCount - 1));
            foreach (float f in level.Positions) Assert.That(float.IsNaN(f), Is.False);
            for (int i = 0; i < level.VertexCount; i++)
            {
                Assert.That(level.Coords[i * 4 + 1], Is.InRange(-0.01f, 1.01f));
                Assert.That(level.Coords[i * 4 + 3], Is.InRange(0f, 1f));
            }
            if (l > 0) Assert.That(level.TriangleCount, Is.LessThanOrEqualTo(r.Levels[l - 1].TriangleCount * 0.75f));
            if (l < r.Levels.Length - 1)
            {
                Assert.That(level.HandOver, Is.GreaterThan(before));
                before = level.HandOver;
            }
            else Assert.That(level.HandOver, Is.EqualTo(0f));
            // The width of the whole tuft stays the same (its area does; the blades that stay may be longer than the average).
            Assert.That(level.BladeWidth * level.Blades, Is.EqualTo(first.BladeWidth * first.Blades).Within(first.BladeWidth * first.Blades * 0.06f), "level " + l);
        }
        Assert.That(r.Levels.Length, Is.GreaterThanOrEqualTo(3));
        GrassBlades.Level last = r.Levels[r.Levels.Length - 1];
        Assert.That(last.TriangleCount, Is.EqualTo(last.Blades), "one triangle a blade");
        Assert.That(last.Blades, Is.LessThanOrEqualTo(Math.Max(3, blades / 2)));
    }

    /// <summary>
    /// At the hand-over the two meshes must be the same shape: every triangle of the next mesh is covered by this mesh's
    /// vertices in their next places, and nothing else sticks out. Compared by area and by the outline from four sides.
    /// </summary>
    [Test]
    public void Build_EveryLevelEndsInTheShapeOfTheNext()
    {
        Tuft(9, true, out float[] p, out float[] uv, out int[] t);
        GrassBlades.Result r = GrassBlades.Build(p, uv, t);
        for (int l = 0; l + 1 < r.Levels.Length; l++)
        {
            GrassBlades.Level level = r.Levels[l], next = r.Levels[l + 1];
            Assert.That(Area(level.NextPositions, level.Triangles), Is.EqualTo(Area(next.Positions, next.Triangles)).Within(Area(next.Positions, next.Triangles) * 0.03), "area at the hand-over of level " + l);
            for (int side = 0; side < 4; side++)
                Assert.That(Different(Picture(level.NextPositions, level.Triangles, side), Picture(next.Positions, next.Triangles, side)), Is.LessThan(0.03), $"level {l} from side {side}");
        }
    }

    private const int Lines = 160;

    /// <summary>The tuft's outline from the side: which points of a grid over its box it covers.</summary>
    private static bool[] Picture(float[] p, int[] t, int side)
    {
        double angle = side * Math.PI / 4, cos = Math.Cos(angle), sin = Math.Sin(angle);
        var covered = new bool[Lines * Lines];
        for (int i = 0; i < t.Length; i += 3)
        {
            var x = new double[3];
            var y = new double[3];
            for (int k = 0; k < 3; k++)
            {
                int v = t[i + k] * 3;
                x[k] = (p[v] * cos + p[v + 2] * sin + 0.25) / 0.5 * Lines;
                y[k] = (p[v + 1] + 0.02) / 0.4 * Lines;
            }
            double area = (x[1] - x[0]) * (y[2] - y[0]) - (x[2] - x[0]) * (y[1] - y[0]);
            if (Math.Abs(area) < 1e-9) continue;
            for (int j = Math.Max(0, (int)Math.Min(y[0], Math.Min(y[1], y[2]))); j <= Math.Min(Lines - 1, (int)Math.Max(y[0], Math.Max(y[1], y[2]))); j++)
                for (int q = Math.Max(0, (int)Math.Min(x[0], Math.Min(x[1], x[2]))); q <= Math.Min(Lines - 1, (int)Math.Max(x[0], Math.Max(x[1], x[2]))); q++)
                {
                    double px = q + 0.5, py = j + 0.5;
                    double a = ((x[1] - px) * (y[2] - py) - (x[2] - px) * (y[1] - py)) / area, b = ((x[2] - px) * (y[0] - py) - (x[0] - px) * (y[2] - py)) / area;
                    if (a >= 0 && b >= 0 && a + b <= 1) covered[j * Lines + q] = true;
                }
        }
        return covered;
    }

    private static double Different(bool[] a, bool[] b)
    {
        int different = 0, all = 0;
        for (int i = 0; i < a.Length; i++)
        {
            if (a[i] != b[i]) different++;
            if (a[i] || b[i]) all++;
        }
        return all == 0 ? 1 : different / (double)all;
    }

    private static double Area(float[] p, int[] t)
    {
        double sum = 0;
        for (int i = 0; i < t.Length; i += 3)
        {
            int a = t[i] * 3, b = t[i + 1] * 3, c = t[i + 2] * 3;
            double ux = p[b] - p[a], uy = p[b + 1] - p[a + 1], uz = p[b + 2] - p[a + 2], vx = p[c] - p[a], vy = p[c + 1] - p[a + 1], vz = p[c + 2] - p[a + 2];
            double x = uy * vz - uz * vy, y = uz * vx - ux * vz, z = ux * vy - uy * vx;
            sum += Math.Sqrt(x * x + y * y + z * z) / 2;
        }
        return sum;
    }

    [Test]
    public void Build_SmallestBlades()
    {
        // One triangle per blade is as simple as it gets: a second level could only drop blades.
        var p = new List<float>();
        var t = new List<int>();
        for (int b = 0; b < 10; b++)
        {
            float x = b * 0.05f;
            p.AddRange(new[] { x - 0.01f, 0f, 0f, x + 0.01f, 0f, 0f, x, 0.3f, 0.02f });
            t.AddRange(new[] { b * 3, b * 3 + 2, b * 3 + 1 });
        }
        GrassBlades.Result r = GrassBlades.Build(p.ToArray(), null, t.ToArray());
        Assert.That(r.Problem, Is.Null);
        Assert.That(r.Levels.Length, Is.EqualTo(2));
        Assert.That(r.Levels[1].TriangleCount, Is.EqualTo(4));
        Assert.That(r.Height, Is.EqualTo(0.3f).Within(1e-5f));
        // Both sides modelled as separate sheets: one is enough, the shader draws both sides.
        int n = t.Count;
        for (int i = 0; i < n; i += 3) t.AddRange(new[] { t[i], t[i + 2], t[i + 1] });
        Assert.That(GrassBlades.Build(p.ToArray(), null, t.ToArray()).Levels[0].TriangleCount, Is.EqualTo(10));
    }

    [Test]
    public void LikeGrass_TellsTuftsFromPostsAndPlanks()
    {
        Tuft(9, true, out float[] p, out float[] uv, out int[] t);
        Assert.That(GrassBlades.Build(p, uv, t).LikeGrass, Is.True);
        Tuft(1, true, out p, out uv, out t);
        Assert.That(GrassBlades.Build(p, uv, t).LikeGrass, Is.False, "one blade could be anything");

        // Four posts of 0.1 x 2 x 0.1 m, closed; then the same without their caps; then four flat planks.
        foreach (int form in new[] { 0, 1, 2 })
        {
            var points = new List<float>();
            var triangles = new List<int>();
            for (int post = 0; post < 4; post++)
            {
                int first = points.Count / 3;
                for (int i = 0; i < (form < 2 ? 8 : 4); i++)
                {
                    points.Add(post * 0.5f + (i & 1) * 0.1f);
                    points.Add((i >> 1 & 1) * 2f);
                    points.Add((i >> 2) * 0.1f);
                }
                void Quad(int a, int b, int c, int d) { triangles.AddRange(new[] { first + a, first + b, first + c, first + a, first + c, first + d }); }
                Quad(0, 2, 3, 1);
                if (form == 2) continue;
                Quad(5, 7, 6, 4);
                Quad(4, 6, 2, 0);
                Quad(1, 3, 7, 5);
                if (form == 1) continue;
                Quad(2, 6, 7, 3);
                Quad(4, 0, 1, 5);
            }
            GrassBlades.Result r = GrassBlades.Build(points.ToArray(), null, triangles.ToArray());
            Assert.That(r.LikeGrass, Is.False, "form " + form);
        }
    }

    [Test]
    public void Build_SaysWhyAMeshIsNotGrass()
    {
        // A square card.
        var p = new[] { -0.5f, 0f, 0f, 0.5f, 0f, 0f, 0.5f, 1f, 0f, -0.5f, 1f, 0f };
        var t = new[] { 0, 2, 1, 0, 3, 2 };
        Assert.That(GrassBlades.Build(p, null, t).Problem, Does.Contain("not a blade"));
        Assert.That(GrassBlades.Build(new float[0], null, new int[0]).Problem, Is.Not.Null);
        Assert.That(GrassBlades.Build(null, null, null).Problem, Is.Not.Null);
        Assert.That(GrassBlades.Build(p, null, new[] { 0, 1, 9 }).Problem, Does.Contain("without a vertex"));
        p[4] = float.NaN;
        Assert.That(GrassBlades.Build(p, null, t).Problem, Does.Contain("not a number"));
    }
}

/// <summary>GrassCuller (pure C#): never hides grass that could be seen, always makes room for all of it.</summary>
public class GrassCullerTests
{
    private struct View { public double X, Y, Z, Yaw, Pitch; public float[] Planes; }

    /// <summary>A camera as six planes (90 by 60 degrees), like the ones the renderer passes in.</summary>
    private static View Look(double x, double y, double z, double yaw, double pitch, double far)
    {
        double cy = Math.Cos(yaw), sy = Math.Sin(yaw), cp = Math.Cos(pitch), sp = Math.Sin(pitch);
        var f = new[] { sy * cp, -sp, cy * cp };
        var r = new[] { cy, 0, -sy };
        var u = new[] { sy * sp, cp, cy * sp };
        var planes = new List<float>();
        void Plane(double a, double b, double c, double px, double py, double pz)
        {
            double l = Math.Sqrt(a * a + b * b + c * c);
            planes.Add((float)(a / l)); planes.Add((float)(b / l)); planes.Add((float)(c / l)); planes.Add((float)(-(a * px + b * py + c * pz) / l));
        }
        double th = 1.0, tv = Math.Tan(Math.PI / 6);
        Plane(f[0] * th + r[0], f[1] * th + r[1], f[2] * th + r[2], x, y, z);
        Plane(f[0] * th - r[0], f[1] * th - r[1], f[2] * th - r[2], x, y, z);
        Plane(f[0] * tv + u[0], f[1] * tv + u[1], f[2] * tv + u[2], x, y, z);
        Plane(f[0] * tv - u[0], f[1] * tv - u[1], f[2] * tv - u[2], x, y, z);
        Plane(f[0], f[1], f[2], x + f[0] * 0.1, y + f[1] * 0.1, z + f[2] * 0.1);
        Plane(-f[0], -f[1], -f[2], x + f[0] * far, y + f[1] * far, z + f[2] * far);
        return new View { X = x, Y = y, Z = z, Yaw = yaw, Pitch = pitch, Planes = planes.ToArray() };
    }

    private sealed class Field
    {
        public GrassCell[] Cells;
        public uint[] Packed;
        public readonly GrassCuller Culler = new GrassCuller();
        public GrassTypeShape[] Types;
    }

    private static Field Make(int seed, int perTile, int side)
    {
        var r = new Random(seed);
        var cells = new List<GrassCell>();
        var packed = new List<uint>();
        var firsts = new List<int>();
        for (int tz = -side; tz < side; tz++)
            for (int tx = -side; tx < side; tx++)
            {
                var tile = new GrassTile();
                for (int i = 0; i < perTile; i++)
                {
                    float x = (tx + (float)r.NextDouble()) * GrassTile.Size, z = (tz + (float)r.NextDouble()) * GrassTile.Size;
                    GrassTuft t = GrassTuft.At(x, (float)(Math.Sin(x * 0.05) * 3 + Math.Cos(z * 0.04) * 3), z);
                    t.Height = 0.5f + (float)r.NextDouble();
                    t.Width = 0.5f + (float)r.NextDouble();
                    tile.Add(t, r.Next(2));
                }
                tile.Write(out GrassCell[] c, out uint[] p);
                firsts.Add(cells.Count);
                int start = packed.Count / 4;
                foreach (GrassCell cell in c)
                {
                    GrassCell moved = cell;
                    moved.start += start;
                    cells.Add(moved);
                }
                packed.AddRange(p);
            }
        var near = new GrassLodProfile();
        near.Set(3, new[] { 8f, 25f }, 0.3f, 28f, 0.1f, 90f, 0.25f, 15f);
        var small = new GrassLodProfile();
        small.Set(4, new[] { 4f, 9f, 14f }, 0.3f, 14f, 0.1f, 60f, 0.25f, 10f);
        var f = new Field
        {
            Cells = cells.ToArray(), Packed = packed.ToArray(),
            Types = new[]
            {
                new GrassTypeShape { Lods = near, Height = 0.33f, Radius = 0.27f, Reach = 0.3f },
                new GrassTypeShape { Lods = small, Height = 0.27f, Radius = 0.11f, Reach = 0.3f }
            }
        };
        f.Culler.SetField(f.Cells, f.Cells.Length, firsts.ToArray(), firsts.Count, f.Types);
        return f;
    }

    [Test]
    public void Cull_KeepsEveryTuftThatCouldBeSeen()
    {
        Field f = Make(1, 4000, 2);
        var r = new Random(2);
        int seen = 0;
        for (int v = 0; v < 25; v++)
        {
            View view = Look(r.NextDouble() * 200 - 100, 2 + r.NextDouble() * 12, r.NextDouble() * 200 - 100, r.NextDouble() * 6.28, r.NextDouble() * 1.2 - 0.3, 500);
            GrassLens lens = GrassLens.Perspective(600f + 1500f * (float)r.NextDouble(), 60f, 1f);
            for (int p = 0; p < 6; p++) f.Culler.SetPlane(p, view.Planes[p * 4], view.Planes[p * 4 + 1], view.Planes[p * 4 + 2], view.Planes[p * 4 + 3]);
            f.Culler.SetEye((float)view.X, (float)view.Y, (float)view.Z, lens);
            f.Culler.Cull(1f);

            var found = new Dictionary<int, GrassCuller.Found>();
            for (int i = 0; i < f.Culler.CellCount; i++) found.Add(f.Culler.Cells[i].Cell, f.Culler.Cells[i]);
            var needed = new int[f.Types.Length * GrassCuller.ListsPerType];
            for (int c = 0; c < f.Cells.Length; c++)
            {
                GrassCell cell = f.Cells[c];
                GrassTypeShape type = f.Types[cell.type];
                bool has = found.TryGetValue(c, out GrassCuller.Found here);
                for (int i = 0; i < cell.count; i++)
                {
                    GrassTuft t = GrassPacking.Unpack(f.Packed, (cell.start + i) * 4, cell);
                    double dx = t.X - view.X, dy = t.Y - view.Y, dz = t.Z - view.Z;
                    float e = lens.Effective((float)Math.Sqrt(dx * dx + dy * dy + dz * dz));
                    if (GrassMath.Presence(GrassMath.Rank(i, cell.count), type.Lods.Cut(e)) <= 0f) continue;
                    // Its middle in view is enough to ask for it here; in the shadow list up to a metre outside.
                    double worst = double.MaxValue;
                    for (int p = 0; p < 24; p += 4)
                        worst = Math.Min(worst, view.Planes[p] * t.X + view.Planes[p + 1] * (t.Y + 0.1) + view.Planes[p + 2] * t.Z + view.Planes[p + 3]);
                    int lod = type.Lods.Lod(e, out _);
                    if (worst >= 0)
                    {
                        seen++;
                        Assert.That(has && i < here.Count && (here.Flags & GrassCuller.InView) != 0, Is.True, $"view {v}: tuft {i} of cell {c} at {e} m");
                        needed[cell.type * GrassCuller.ListsPerType + lod]++;
                    }
                    if (worst >= -1 && type.Lods.Shadow(e) > 0f)
                    {
                        Assert.That(has && i < here.Count && (here.Flags & GrassCuller.NearShadow) != 0, Is.True, "shadow");
                        needed[cell.type * GrassCuller.ListsPerType + GrassMath.MaxLods + GrassCuller.ShadowLod(lod, type.Lods.LodCount)]++;
                    }
                }
            }
            for (int l = 0; l < needed.Length; l++)
                Assert.That(f.Culler.ListRoom[l], Is.GreaterThanOrEqualTo(needed[l]), "room in list " + l);
            for (int t = 0; t < 2; t++)
                for (int i = f.Culler.TypeFirstCell[t]; i < f.Culler.TypeFirstCell[t + 1]; i++)
                {
                    Assert.That(f.Cells[f.Culler.Cells[i].Cell].type, Is.EqualTo(t));
                    if (i > f.Culler.TypeFirstCell[t])
                        Assert.That(f.Culler.Cells[i].Near, Is.GreaterThan(f.Culler.Cells[i - 1].Near - 0.5f), "near to far");
                }
        }
        Assert.That(seen, Is.GreaterThan(5000), "the test looked at something");
    }

    [Test]
    public void Cull_LeavesOutWhatCannotBeSeen()
    {
        Field f = Make(3, 2000, 2);
        View up = Look(0, 30, 0, 0, -1.4, 500);
        for (int p = 0; p < 6; p++) f.Culler.SetPlane(p, up.Planes[p * 4], up.Planes[p * 4 + 1], up.Planes[p * 4 + 2], up.Planes[p * 4 + 3]);
        f.Culler.SetEye(0f, 30f, 0f, GrassLens.Perspective(1080f, 60f, 1f));
        f.Culler.Cull(-1f);
        Assert.That(f.Culler.CellCount, Is.EqualTo(0), "looking at the sky");

        View ahead = Look(0, 5, 0, 0, 0.1, 500);
        for (int p = 0; p < 6; p++) f.Culler.SetPlane(p, ahead.Planes[p * 4], ahead.Planes[p * 4 + 1], ahead.Planes[p * 4 + 2], ahead.Planes[p * 4 + 3]);
        f.Culler.SetEye(0f, 5f, 0f, GrassLens.Perspective(1080f, 60f, 1f));
        f.Culler.Cull(-1f);
        int all = 0;
        foreach (GrassCell c in f.Cells) all += c.count;
        Assert.That(f.Culler.CellCount, Is.GreaterThan(0));
        Assert.That(f.Culler.Candidates, Is.LessThan(all / 6), "a quarter of the ground in view, and only the first tufts of far cells");
        for (int i = 0; i < f.Culler.CellCount; i++)
            Assert.That(f.Culler.Cells[i].Flags & GrassCuller.NearShadow, Is.EqualTo(0u), "no shadows asked for");
        int chunks = f.Culler.ChunkCount(0) + f.Culler.ChunkCount(1);
        Assert.That(chunks, Is.GreaterThanOrEqualTo(f.Culler.CellCount));
        Assert.That(chunks, Is.LessThanOrEqualTo(f.Culler.CellCount + f.Culler.Candidates / GrassCuller.ChunkSize + 1));
    }

    [Test]
    public void Cull_AnEmptyFieldIsFine()
    {
        var c = new GrassCuller();
        c.SetField(null, 0, new int[0], 0, null);
        c.SetEye(0f, 0f, 0f, GrassLens.Perspective(1080f, 60f, 1f));
        c.Cull(1f);
        Assert.That(c.CellCount, Is.EqualTo(0));
        Assert.That(c.FieldBounds(new float[6]), Is.False);
    }

    [Test]
    public void Bounds_HoldEveryTuftAndTheWind()
    {
        Field f = Make(4, 1000, 1);
        float[] all = new float[6], one = new float[6];
        Assert.That(f.Culler.FieldBounds(all), Is.True);
        for (int c = 0; c < f.Cells.Length; c++)
        {
            f.Culler.CellBounds(c, one);
            GrassTypeShape type = f.Types[f.Cells[c].type];
            for (int i = 0; i < f.Cells[c].count; i++)
            {
                GrassTuft t = GrassPacking.Unpack(f.Packed, (f.Cells[c].start + i) * 4, f.Cells[c]);
                float side = type.Radius * t.Width * GrassLodProfile.MaxSpread + type.Reach;
                Assert.That(t.X - side, Is.GreaterThanOrEqualTo(one[0] - 1e-3f));
                Assert.That(t.X + side, Is.LessThanOrEqualTo(one[3] + 1e-3f));
                Assert.That(t.Z - side, Is.GreaterThanOrEqualTo(one[2] - 1e-3f));
                Assert.That(t.Z + side, Is.LessThanOrEqualTo(one[5] + 1e-3f));
                Assert.That(t.Y, Is.GreaterThanOrEqualTo(one[1]));
                Assert.That(t.Y + type.Height * t.Height + type.Reach, Is.LessThanOrEqualTo(one[4] + 1e-3f));
            }
            for (int k = 0; k < 3; k++)
            {
                Assert.That(one[k], Is.GreaterThanOrEqualTo(all[k]));
                Assert.That(one[k + 3], Is.LessThanOrEqualTo(all[k + 3]));
            }
        }
    }
}
#endif
