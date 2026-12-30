#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using NUnit.Framework;

/// <summary>
/// GrassMath, GrassLens, GrassLodProfile and GrassWind (pure C#): thinning keeps the grass's coverage, nothing ever pops,
/// detail depends on the size on the screen, and the wind stays in its box.
/// </summary>
public class GrassMathTests
{
    [Test]
    public void Cut_IsTheExactInverseOfMean_AndNeverFalls()
    {
        float before = -1f;
        for (int i = 0; i <= 1000; i++)
        {
            float mean = i / 1000f, cut = GrassMath.Cut(mean);
            Assert.That(GrassMath.Mean(cut), Is.EqualTo(mean).Within(2e-3f), "mean " + mean);
            Assert.That(cut, Is.GreaterThanOrEqualTo(before), "never falls at " + mean);
            before = cut;
        }
        Assert.That(GrassMath.Cut(0f), Is.EqualTo(0f));
        Assert.That(GrassMath.Cut(float.NaN), Is.EqualTo(0f));
        Assert.That(GrassMath.Mean(GrassMath.Cut(5f)), Is.EqualTo(1f).Within(1e-4f), "more than everything is everything");
    }

    [TestCase(1f)]
    [TestCase(0.93f)]
    [TestCase(0.5f)]
    [TestCase(0.12f)]
    public void Presence_AddsUpToTheMean(float mean)
    {
        const int n = 20000;
        float cut = GrassMath.Cut(mean);
        double sum = 0;
        for (int i = 0; i < n; i++) sum += GrassMath.Presence(GrassMath.Rank(i, n), cut);
        Assert.That(sum / n, Is.EqualTo(mean).Within(2e-3));
    }

    [Test]
    public void Presence_AtFullDensityEveryTuftIsWhole()
    {
        float cut = GrassMath.Cut(1f);
        for (int i = 0; i < 512; i++) Assert.That(GrassMath.Presence(GrassMath.Rank(i, 512), cut), Is.EqualTo(1f).Within(1e-4f));
    }

    [Test]
    public void Kept_NeverMissesATuftThatIsStillThere()
    {
        for (int n = 1; n < 200; n += 7)
            for (int c = 0; c <= 140; c++)
            {
                float cut = c / 100f;
                int kept = GrassMath.Kept(n, cut);
                Assert.That(kept, Is.InRange(0, n));
                for (int i = kept; i < n; i++)
                    Assert.That(GrassMath.Presence(GrassMath.Rank(i, n), cut), Is.EqualTo(0f), $"tuft {i} of {n} at cut {cut}");
                if (cut > 0f) Assert.That(kept, Is.LessThanOrEqualTo(Math.Ceiling(cut * n) + 1), "and does not keep many too many");
            }
    }

    [Test]
    public void Lens_KeepsTheSizeOnTheScreen()
    {
        Assert.That(GrassLens.Perspective(1080f, 60f, 1f).Effective(20f), Is.EqualTo(20f).Within(1e-3f), "the reference view");
        Assert.That(GrassLens.Perspective(2160f, 60f, 1f).Effective(20f), Is.EqualTo(10f).Within(1e-3f), "twice the lines: as if half as far");
        Assert.That(GrassLens.Perspective(1080f, 60f, 0.5f).Effective(20f), Is.EqualTo(40f).Within(1e-3f), "half the detail: as if twice as far");
        Assert.That(GrassLens.Perspective(1080f, 20f, 1f).Effective(20f), Is.LessThan(7f), "zoomed in: near");
        GrassLens flat = GrassLens.Orthographic(1080f, 10f, 1f);
        Assert.That(flat.Effective(5f), Is.EqualTo(flat.Effective(500f)), "an orthographic camera has no near and far");
        // 54 pixels a metre: what the reference view shows at 935 / 54 metres.
        Assert.That(flat.Effective(0f), Is.EqualTo(GrassMath.ReferenceFocal / 54f).Within(1e-3f));
        GrassLens wild = GrassLens.Perspective(float.NaN, 0f, float.PositiveInfinity);
        Assert.That(float.IsNaN(wild.Scale) || wild.Scale <= 0f, Is.False);
        Assert.That(GrassLens.Perspective(540f, 60f, 1f).RealDistance(20f), Is.EqualTo(10f).Within(1e-3f));
        Assert.That(flat.RealDistance(1f), Is.EqualTo(0f));
        Assert.That(flat.RealDistance(1000f), Is.EqualTo(GrassMath.Never));
    }

    private static GrassLodProfile Profile(int lods = 4)
    {
        var p = new GrassLodProfile();
        p.Set(lods, new[] { 6f, 12f, 26f }, 0.3f, 30f, 0.1f, 100f, 0.25f, 15f);
        return p;
    }

    [Test]
    public void Profile_EveryLevelStartsInItsOwnShapeAndEndsInTheNext()
    {
        GrassLodProfile p = Profile();
        for (int i = 0; i < p.LodCount - 1; i++)
        {
            Assert.That(p.Lod(p.Switch[i] - 1e-3f, out float morph), Is.EqualTo(i));
            Assert.That(morph, Is.EqualTo(1f).Within(2e-3f), "just before handing over level " + i + " looks like the next");
            Assert.That(p.Lod(p.Switch[i], out morph), Is.EqualTo(i + 1));
            Assert.That(morph, Is.EqualTo(0f).Within(2e-3f), "the next level starts unchanged");
        }
        Assert.That(p.Lod(5000f, out float last), Is.EqualTo(3));
        Assert.That(last, Is.EqualTo(0f), "the last level has nothing to turn into");
    }

    [Test]
    public void Profile_CoverageStaysTheSameWhileThinningAndOnlyFallsAtTheEnd()
    {
        GrassLodProfile p = Profile();
        for (float e = 0f; e < 75f; e += 0.5f)
        {
            float drawn = GrassMath.Mean(p.Cut(e)) * p.Widen(e);
            Assert.That(drawn, Is.EqualTo(1f).Within(4e-3f), "coverage at " + e);
        }
        float before = float.MaxValue;
        for (float e = 0f; e < 110f; e += 0.25f)
        {
            Assert.That(p.Cut(e), Is.LessThanOrEqualTo(before + 1e-5f), "a tuft that is gone never comes back farther away: " + e);
            before = p.Cut(e);
        }
        Assert.That(p.Cut(100f), Is.EqualTo(0f));
        Assert.That(p.Cut(1000f), Is.EqualTo(0f));
        Assert.That(p.Shadow(5f), Is.EqualTo(1f));
        Assert.That(p.Shadow(15f), Is.EqualTo(0f));
    }

    [Test]
    public void Profile_WalkingAwayNothingChangesSuddenly()
    {
        GrassLodProfile p = Profile();
        const float step = 0.02f;
        foreach (float rank in new[] { 0.03f, 0.4f, 0.77f, 0.99f })
        {
            float before = GrassMath.Presence(rank, p.Cut(0f)) * p.Widen(0f);
            for (float e = step; e < 105f; e += step)
            {
                float width = GrassMath.Presence(rank, p.Cut(e)) * p.Widen(e);
                // Two centimetres of walking change a blade by a twentieth of its width at most - it is a pixel wide where
                // that starts. The last ones, at the very end of the grass and far smaller, may go a little faster.
                Assert.That(Math.Abs(width - before), Is.LessThan(e < p.FadeStart ? 0.05f : 0.16f), $"rank {rank} at {e}");
                before = width;
            }
        }
    }

    [Test]
    public void Profile_ABladeKeepsItsWidthOnTheScreenOnceThinningStarted()
    {
        GrassLodProfile p = Profile();
        float at30 = p.Widen(30f) / 30f;
        for (float e = 30f; e < 299f; e += 10f) Assert.That(p.Widen(e) / e, Is.EqualTo(at30).Within(1e-4f), "at " + e);
        Assert.That(p.Widen(1000f), Is.EqualTo(10f).Within(1e-4f), "the smallest density ends it");
    }

    [Test]
    public void Profile_PutsBadNumbersRight()
    {
        var p = new GrassLodProfile();
        p.Set(9, new[] { 50f, 10f, float.NaN }, 7f, -3f, 0f, float.NaN, -1f, 1e9f);
        Assert.That(p.LodCount, Is.EqualTo(GrassMath.MaxLods));
        for (int i = 0; i < 3; i++)
        {
            Assert.That(p.MorphStart[i], Is.LessThan(p.Switch[i]));
            if (i > 0)
            {
                Assert.That(p.Switch[i], Is.GreaterThan(p.Switch[i - 1]));
                Assert.That(p.MorphStart[i], Is.GreaterThanOrEqualTo(p.Switch[i - 1]));
            }
        }
        Assert.That(p.ShadowEnd, Is.LessThanOrEqualTo(p.FadeEnd));
        p.Set(1, null, 0.3f, 30f, 0.1f, 80f, 0.2f, 0f);
        Assert.That(p.Lod(1e6f, out float morph), Is.EqualTo(0));
        Assert.That(morph, Is.EqualTo(0f));
        Assert.That(p.Shadow(0f), Is.EqualTo(0f), "no shadows");
    }

    [Test]
    public void Profile_TuftsThatStaySpreadOverTheGroundOfTheOthers()
    {
        var p = new GrassLodProfile();
        p.Set(3, new[] { 8f, 25f }, 0.3f, 28f, 0.05f, 400f, 0.25f, 15f);
        Assert.That(p.Spread(5f), Is.EqualTo(1f), "as modelled near the camera");
        float before = 1f;
        for (float e = 1f; e < 400f; e += 0.25f)
        {
            float spread = p.Spread(e);
            Assert.That(spread, Is.InRange(before, before * 1.05f), "grows slowly at " + e);
            Assert.That(spread, Is.LessThanOrEqualTo(GrassLodProfile.MaxSpread), "the culling counts on it");
            Assert.That(spread * spread * p.Density(e), Is.LessThanOrEqualTo(1.0001f), "never over more ground than was freed");
            before = spread;
        }
        Assert.That(before, Is.EqualTo(GrassLodProfile.MaxSpread));
    }

    [Test]
    public void Lens_FromAProjectionMatrix()
    {
        foreach (float fov in new[] { 20f, 60f, 95f })
        {
            GrassLens made = GrassLens.Perspective(1440f, fov, 1f);
            GrassLens read = GrassLens.FromProjection(1440f, (float)(1 / Math.Tan(fov * Math.PI / 360)), false, 1f);
            Assert.That(read.Scale, Is.EqualTo(made.Scale).Within(made.Scale * 1e-4f));
            Assert.That(read.Constant, Is.EqualTo(0f));
        }
        GrassLens flat = GrassLens.FromProjection(1080f, 1f / 12f, true, 1f);
        Assert.That(flat.Scale, Is.EqualTo(0f));
        Assert.That(flat.Constant, Is.EqualTo(GrassLens.Orthographic(1080f, 12f, 1f).Constant).Within(1e-3f));
        Assert.That(GrassLens.FromProjection(1080f, float.NaN, false, 1f).Scale, Is.GreaterThan(0f), "a broken camera is no reason to break");
        Assert.That(GrassLens.FromProjection(1080f, -1.7f, false, 1f).Scale, Is.GreaterThan(0f), "a mirrored one neither");
    }

    [Test]
    public void Wind_NeverCarriesABladeOutOfItsBox()
    {
        var r = new Random(11);
        for (int i = 0; i < 20000; i++)
        {
            var w = new GrassWind
            {
                LeanX = (float)r.NextDouble() * 3 - 1.5f, LeanZ = (float)r.NextDouble() * 3 - 1.5f, Strength = (float)r.NextDouble() * 2,
                Calm = (float)r.NextDouble(), Gradient = (float)r.NextDouble() * 2, Stretch = (float)r.NextDouble(),
                Uneven = (float)r.NextDouble(), Flutter = (float)r.NextDouble() * 0.05f
            };
            float factor = (float)r.NextDouble() * 2.5f, up = (float)r.NextDouble(), top = 0.1f + (float)r.NextDouble(), height = up * top;
            w.Reach(factor, out float x0, out float y0, out float z0, out float x1, out float y1, out float z1);
            w.Bend((float)r.NextDouble(), factor, height, up, (float)r.NextDouble(), (float)r.NextDouble() * 100, out float x, out float y, out float z);
            Assert.That(x, Is.InRange(x0 - 1e-5f, x1 + 1e-5f));
            Assert.That(z, Is.InRange(z0 - 1e-5f, z1 + 1e-5f));
            Assert.That(height + y, Is.InRange(y0 - 1e-5f, top + y1 + 1e-5f), "between the ground and the top, moved by the wind");
            float far = w.Farthest(factor);
            Assert.That(far, Is.GreaterThanOrEqualTo(Math.Abs(x) - 1e-5f).And.GreaterThanOrEqualTo(Math.Abs(z) - 1e-5f));
        }
        new GrassWind { Strength = float.NaN, LeanX = float.PositiveInfinity }.Reach(1f, out float a, out _, out _, out float b, out _, out _);
        Assert.That(b - a, Is.LessThan(1000f), "bad numbers do no harm");
    }

    [Test]
    public void Wind_ABladeKeepsItsLength()
    {
        var w = new GrassWind { LeanX = 1f, LeanZ = 1f, Strength = 1f, Calm = 0.2f, Gradient = 0.5f, Stretch = 0f };
        w.Bend(1f, 1f, 0.3f, 1f, 0.5f, 0f, out float x, out float y, out float z);
        Assert.That(Math.Sqrt(x * x + (0.3f + y) * (0.3f + y) + z * z), Is.EqualTo(0.3).Within(1e-5));
        Assert.That(x, Is.GreaterThan(0.1f));
        w.Bend(0.2f, 1f, 0.3f, 1f, 0.5f, 0f, out x, out y, out z);
        Assert.That(Math.Abs(x) + Math.Abs(y) + Math.Abs(z), Is.LessThan(1e-6f), "calm");
        w.Bend(1f, 1f, 0f, 0f, 0.5f, 0f, out x, out y, out z);
        Assert.That(Math.Abs(x) + Math.Abs(y) + Math.Abs(z), Is.LessThan(1e-6f), "the root stays where it is");
    }
}

/// <summary>GrassDepthMath (pure C#): the sizes of the depth pyramid, and the way from one picture's places to the next one's.</summary>
public class GrassDepthMathTests
{
    [Test]
    public void Sizes()
    {
        Assert.That(GrassDepthMath.Side(1920), Is.EqualTo(512));
        Assert.That(GrassDepthMath.Side(1080), Is.EqualTo(512));
        Assert.That(GrassDepthMath.Side(1000), Is.EqualTo(256));
        Assert.That(GrassDepthMath.Side(3840), Is.EqualTo(GrassDepthMath.MaxSide));
        Assert.That(GrassDepthMath.Side(1), Is.EqualTo(1));
        Assert.That(GrassDepthMath.Side(0), Is.EqualTo(1));
        Assert.That(GrassDepthMath.Side(100000), Is.EqualTo(GrassDepthMath.MaxSide));
        Assert.That(GrassDepthMath.Levels(512, 512), Is.EqualTo(10));
        Assert.That(GrassDepthMath.Levels(1024, 256), Is.EqualTo(11));
        Assert.That(GrassDepthMath.Levels(1, 1), Is.EqualTo(1));
    }

    /// <summary>A camera's view and projection as Unity gives them (it looks down its own -Z; z from -1 to 1).</summary>
    private static void Camera(double x, double y, double z, double yaw, double pitch, double fov, double aspect, double near, double far, out double[] view, out double[] projection)
    {
        double cy = Math.Cos(yaw), sy = Math.Sin(yaw), cp = Math.Cos(pitch), sp = Math.Sin(pitch);
        double[] right = { cy, 0, -sy }, up = { sy * sp, cp, cy * sp }, back = { -sy * cp, sp, -cy * cp };
        view = new double[16];
        var rows = new[] { right, up, back };
        for (int r = 0; r < 3; r++)
        {
            for (int c = 0; c < 3; c++) view[r + 4 * c] = rows[r][c];
            view[r + 12] = -(rows[r][0] * x + rows[r][1] * y + rows[r][2] * z);
        }
        view[15] = 1;
        double t = Math.Tan(fov * Math.PI / 360);
        projection = new double[16];
        projection[0] = 1 / (t * aspect);
        projection[5] = 1 / t;
        projection[10] = -(far + near) / (far - near);
        projection[14] = -2 * far * near / (far - near);
        projection[11] = -1;
    }

    private static double[] Mul(double[] m, double x, double y, double z, double w)
    {
        var to = new double[4];
        for (int r = 0; r < 4; r++) to[r] = m[r] * x + m[r + 4] * y + m[r + 8] * z + m[r + 12] * w;
        return to;
    }

    [Test]
    public void Picture_IsOneAtTheNearPlaneAndZeroAtTheFarPlane()
    {
        Camera(10, 5, -3, 0.6, 0.2, 60, 16.0 / 9, 0.1, 5000, out double[] view, out double[] projection);
        var picture = new double[16];
        GrassDepthMath.Picture(projection, view, picture);
        double[] forward = { Math.Sin(0.6) * Math.Cos(0.2), -Math.Sin(0.2), Math.Cos(0.6) * Math.Cos(0.2) };
        double before = 2;
        foreach (double d in new[] { 0.1, 0.5, 3, 40, 900, 5000 })
        {
            double[] p = Mul(picture, 10 + forward[0] * d, 5 + forward[1] * d, -3 + forward[2] * d, 1);
            Assert.That(p[0] / p[3], Is.EqualTo(0).Within(1e-9), "in the middle of the picture");
            Assert.That(p[1] / p[3], Is.EqualTo(0).Within(1e-9));
            Assert.That(p[3], Is.EqualTo(d).Within(1e-9 * 5000));
            double depth = p[2] / p[3];
            if (d == 0.1) Assert.That(depth, Is.EqualTo(1).Within(1e-9));
            if (d == 5000) Assert.That(depth, Is.EqualTo(0).Within(1e-9));
            Assert.That(depth, Is.LessThan(before), "farther is smaller");
            before = depth;
        }
        // Above the middle is up in the picture.
        double[] above = Mul(picture, 10 + forward[0] * 5, 5 + forward[1] * 5 + 1, -3 + forward[2] * 5, 1);
        Assert.That(above[1] / above[3], Is.GreaterThan(0.1));
    }

    [Test]
    public void Between_LeadsFromOnePictureToTheNext()
    {
        var r = new Random(5);
        double[] a = new double[16], b = new double[16], way = new double[16];
        for (int i = 0; i < 500; i++)
        {
            // Far from the origin too, where single precision would be centimetres off.
            double at = i % 2 == 0 ? 0 : 20000, x = at + r.NextDouble() * 100, y = r.NextDouble() * 30, z = at + r.NextDouble() * 100, yaw = r.NextDouble() * 6, pitch = r.NextDouble() - 0.5;
            Camera(x, y, z, yaw, pitch, 60, 1.6, 0.1, 5000, out double[] view, out double[] projection);
            GrassDepthMath.Picture(projection, view, a);
            Camera(x + r.NextDouble() - 0.5, y, z + r.NextDouble() - 0.5, yaw + r.NextDouble() * 0.1, pitch, 55, 1.6, 0.1, 5000, out view, out projection);
            GrassDepthMath.Picture(projection, view, b);
            Assert.That(GrassDepthMath.Between(a, b, way), Is.True);
            double d = 1 + r.NextDouble() * 150, side = (r.NextDouble() - 0.5) * d * 0.5;
            double px = x + Math.Sin(yaw) * Math.Cos(pitch) * d + Math.Cos(yaw) * side, py = y - Math.Sin(pitch) * d, pz = z + Math.Cos(yaw) * Math.Cos(pitch) * d - Math.Sin(yaw) * side;
            double[] before = Mul(a, px, py, pz, 1), now = Mul(b, px, py, pz, 1), moved = Mul(way, before[0] / before[3], before[1] / before[3], before[2] / before[3], 1);
            for (int k = 0; k < 3; k++)
                Assert.That(moved[k] / moved[3], Is.EqualTo(now[k] / now[3]).Within(k == 2 ? 1e-9 : 1e-6), "coordinate " + k);
            // As the shader sees it: single precision, a hundredth of a texel.
            var single = new float[16];
            for (int k = 0; k < 16; k++) single[k] = (float)way[k];
            float fx = (float)(before[0] / before[3]), fy = (float)(before[1] / before[3]), fz = (float)(before[2] / before[3]);
            float sx = single[0] * fx + single[4] * fy + single[8] * fz + single[12], sw = single[3] * fx + single[7] * fy + single[11] * fz + single[15];
            Assert.That(sx / sw, Is.EqualTo(now[0] / now[3]).Within(2.0 / GrassDepthMath.MaxSide * 0.02));
        }
        Assert.That(GrassDepthMath.Between(a, a, way), Is.True);
        for (int k = 0; k < 16; k++) Assert.That(way[k], Is.EqualTo(k % 5 == 0 ? 1 : 0).Within(1e-9), "a camera that did not move");
        Assert.That(GrassDepthMath.Between(new double[16], a, way), Is.False, "no way from nowhere");
        a[3] = double.NaN;
        Assert.That(GrassDepthMath.Between(a, b, way), Is.False);
    }
}

/// <summary>GrassPacking, GrassOrder and GrassTile (pure C#): what is stored is what was painted, in an order thinning can cut anywhere.</summary>
public class GrassTileTests
{
    private static GrassTuft Random(Random r, float x0, float z0, float size) => new GrassTuft
    {
        X = x0 + (float)r.NextDouble() * size, Z = z0 + (float)r.NextDouble() * size, Y = -3f + (float)r.NextDouble() * 9f,
        Yaw = (float)(r.NextDouble() * 20 - 10), Height = 0.3f + (float)r.NextDouble() * 2f, Width = 0.3f + (float)r.NextDouble() * 2f,
        NormalX = (float)r.NextDouble() * 1.2f - 0.6f, NormalZ = (float)r.NextDouble() * 1.2f - 0.6f,
        R = (float)r.NextDouble() * 1.9f, G = 1f, B = (float)r.NextDouble(), Random = (float)r.NextDouble()
    };

    private static void Near(GrassTuft a, GrassTuft b, float range)
    {
        Assert.That(b.X, Is.EqualTo(a.X).Within(1.3e-4f));
        Assert.That(b.Z, Is.EqualTo(a.Z).Within(1.3e-4f));
        Assert.That(b.Y, Is.EqualTo(a.Y).Within(range / 65535f + 1e-5f));
        double turn = Math.Abs(Math.IEEERemainder(a.Yaw - b.Yaw, 2 * Math.PI));
        Assert.That(turn, Is.LessThan(2 * Math.PI / 512 + 1e-4));
        Assert.That(b.Height, Is.EqualTo(a.Height).Within(1f / 127f));
        Assert.That(b.Width, Is.EqualTo(a.Width).Within(1f / 127f));
        Assert.That(b.NormalX, Is.EqualTo(a.NormalX).Within(1f / 250f));
        Assert.That(b.NormalZ, Is.EqualTo(a.NormalZ).Within(1f / 250f));
        Assert.That(b.R, Is.EqualTo(a.R).Within(1f / 255f));
        Assert.That(b.G, Is.EqualTo(a.G), "1 is stored exactly");
        Assert.That(b.B, Is.EqualTo(a.B).Within(1f / 255f));
        Assert.That(b.Random, Is.EqualTo(a.Random).Within(1f / 500f));
    }

    [Test]
    public void Packing_RoundTrips()
    {
        var r = new Random(4);
        var packed = new uint[4];
        for (int i = 0; i < 5000; i++)
        {
            int cx = r.Next(-300, 300), cz = r.Next(-300, 300);
            GrassTuft t = Random(r, cx * GrassPacking.CellSize, cz * GrassPacking.CellSize, GrassPacking.CellSize);
            var cell = new GrassCell { x = cx, z = cz };
            GrassPacking.HeightRange(t.Y - (float)r.NextDouble() * 5f, t.Y + (float)r.NextDouble() * 5f, out cell.minY, out cell.rangeY);
            Assert.That(cell.minY, Is.LessThanOrEqualTo(t.Y));
            Assert.That(cell.minY + cell.rangeY, Is.GreaterThanOrEqualTo(t.Y));
            GrassPacking.Pack(t, cell, packed, 0);
            // Positions far from the origin lose a little to the float itself.
            GrassTuft back = GrassPacking.Unpack(packed, 0, cell);
            Assert.That(back.X, Is.EqualTo(t.X).Within(4e-4f));
            Assert.That(back.Z, Is.EqualTo(t.Z).Within(4e-4f));
            back.X = t.X; back.Z = t.Z;
            Near(t, back, cell.rangeY);
        }
    }

    [Test]
    public void Packing_TakesAnyNumber()
    {
        var packed = new uint[4];
        var cell = new GrassCell { rangeY = 1f };
        var bad = new GrassTuft { X = float.NaN, Y = 1e30f, Z = -5f, Yaw = 1e6f, Height = 99f, Width = -1f, NormalX = 9f, NormalZ = float.NaN, R = 7f, G = -1f, B = float.NaN, Random = 2f };
        GrassPacking.Pack(bad, cell, packed, 0);
        GrassTuft t = GrassPacking.Unpack(packed, 0, cell);
        Assert.That(t.X, Is.EqualTo(0f));
        Assert.That(t.Y, Is.EqualTo(1f));
        Assert.That(t.Height, Is.EqualTo(GrassPacking.MaxScale));
        Assert.That(t.Width, Is.EqualTo(0f));
        Assert.That(t.NormalX, Is.EqualTo(1f));
        Assert.That(t.NormalZ, Is.EqualTo(0f));
        Assert.That(t.R, Is.EqualTo(GrassPacking.MaxTint));
    }

    [Test]
    public void Order_DealsEveryPlaceOnce()
    {
        for (int n = 0; n < 300; n++)
        {
            int[] order = GrassOrder.Deal(n);
            Assert.That(order.Length, Is.EqualTo(n));
            Assert.That(new HashSet<int>(order).Count, Is.EqualTo(n));
            foreach (int i in order) Assert.That(i, Is.InRange(0, n - 1));
        }
    }

    [Test]
    public void Order_EveryFirstPartCoversTheCellEvenly()
    {
        var r = new Random(11);
        var tufts = new List<GrassTuft>();
        for (int i = 0; i < 1000; i++) tufts.Add(Random(r, 0f, 0f, GrassPacking.CellSize));
        GrassOrder.Sort(tufts, 0, 0);
        foreach (int part in new[] { 40, 100, 333, 700 })
        {
            // Four by four squares: each has its share of the part, far more evenly than chance would have it.
            var here = new int[16];
            var all = new int[16];
            for (int i = 0; i < tufts.Count; i++)
            {
                int square = (int)(tufts[i].X / 2.0001f) + 4 * (int)(tufts[i].Z / 2.0001f);
                all[square]++;
                if (i < part) here[square]++;
            }
            for (int s = 0; s < 16; s++)
                Assert.That(here[s], Is.EqualTo(all[s] * part / 1000.0).Within(1.0 + 0.12 * all[s] * part / 1000.0 + 1.0), $"square {s} in the first {part}");
        }
    }

    [Test]
    public void Tile_WritesWhatWasAddedAndReadsItBack()
    {
        var r = new Random(5);
        var tile = new GrassTile();
        var added = new List<GrassTuft>[2] { new List<GrassTuft>(), new List<GrassTuft>() };
        for (int i = 0; i < 3000; i++)
        {
            GrassTuft t = Random(r, -GrassTile.Size, 0f, GrassTile.Size);
            int type = r.Next(2);
            added[type].Add(t);
            Assert.That(tile.Add(t, type), Is.True);
        }
        Assert.That(tile.Count, Is.EqualTo(3000));
        tile.Write(out GrassCell[] cells, out uint[] packed);
        Assert.That(packed.Length, Is.EqualTo(3000 * GrassPacking.Stride));
        int at = 0;
        foreach (GrassCell c in cells)
        {
            Assert.That(c.start, Is.EqualTo(at), "cells follow each other without gaps");
            at += c.count;
            Assert.That(GrassTile.TileOf(c.x), Is.EqualTo(-1));
            Assert.That(GrassTile.TileOf(c.z), Is.EqualTo(0));
        }
        for (int type = 0; type < 2; type++)
        {
            var back = new List<GrassTuft>();
            foreach (GrassCell c in cells)
                if (c.type == type)
                    for (int i = 0; i < c.count; i++)
                    {
                        GrassTuft t = GrassPacking.Unpack(packed, (c.start + i) * GrassPacking.Stride, c);
                        Assert.That(t.Height, Is.LessThanOrEqualTo(c.top));
                        Assert.That(t.Width, Is.LessThanOrEqualTo(c.wide));
                        back.Add(t);
                    }
            Assert.That(back.Count, Is.EqualTo(added[type].Count));
            back.Sort((a, b) => a.X.CompareTo(b.X));
            added[type].Sort((a, b) => a.X.CompareTo(b.X));
            for (int i = 0; i < back.Count; i += 37) Assert.That(back[i].X, Is.EqualTo(added[type][i].X).Within(2e-3f));
        }
        GrassTile again = GrassTile.Read(cells, packed);
        Assert.That(again.Count, Is.EqualTo(3000));
        again.Write(out GrassCell[] cells2, out uint[] packed2);
        Assert.That(packed2, Is.EqualTo(packed), "reading and writing changes nothing");
        Assert.That(cells2.Length, Is.EqualTo(cells.Length));
    }

    [Test]
    public void Tile_EditsOnlyWhatItTouches()
    {
        var r = new Random(6);
        var tile = new GrassTile();
        for (int i = 0; i < 2000; i++) tile.Add(Random(r, 0f, 0f, 32f), i % 3);
        tile.Write(out GrassCell[] cells, out uint[] packed);
        tile = GrassTile.Read(cells, packed);

        // Nothing to do: nothing changes.
        Assert.That(tile.Edit(0f, 0f, 32f, 32f, -1, (ref GrassTuft t, int type) => GrassChange.Keep), Is.EqualTo(0));
        tile.Write(out _, out uint[] same);
        Assert.That(same, Is.EqualTo(packed));

        int inside = 0;
        tile.Visit(2f, 2f, 6f, 6f, (t, type) => { if (type == 1) inside++; });
        Assert.That(inside, Is.GreaterThan(0));
        int removed = tile.Edit(2f, 2f, 6f, 6f, 1, (ref GrassTuft t, int type) => GrassChange.Remove);
        Assert.That(removed, Is.EqualTo(inside));
        Assert.That(tile.Count, Is.EqualTo(2000 - inside));
        tile.Write(out GrassCell[] after, out uint[] left);
        Assert.That(left.Length / 4, Is.EqualTo(2000 - inside));
        // Another cell's tufts are bit for bit the same.
        foreach (GrassCell c in cells)
        {
            if (c.type == 1 && c.x == 0 && c.z == 0) continue;
            GrassCell now = Array.Find(after, a => a.x == c.x && a.z == c.z && a.type == c.type);
            Assert.That(now.count, Is.EqualTo(c.count));
            for (int i = 0; i < c.count * 4; i++) Assert.That(left[now.start * 4 + i], Is.EqualTo(packed[c.start * 4 + i]));
        }
        int changed = tile.Edit(0f, 0f, 32f, 32f, -1, (ref GrassTuft t, int type) => { t.Height = 0.5f; t.X = 900f; return GrassChange.Changed; });
        Assert.That(changed, Is.EqualTo(tile.Count));
        tile.Visit(0f, 0f, 32f, 32f, (t, type) => Assert.That(t.Height, Is.EqualTo(0.5f)));
        tile.Write(out after, out _);
        foreach (GrassCell c in after) Assert.That(c.top, Is.LessThan(0.53f), "the bounds follow");
        Assert.That(GrassTile.Read(null, null).Count, Is.EqualTo(0));
        Assert.That(GrassTile.Read(new[] { new GrassCell { start = 5, count = 99 } }, new uint[8]).Count, Is.EqualTo(0), "a broken entry is left out");
    }
}
#endif
