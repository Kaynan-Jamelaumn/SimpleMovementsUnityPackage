#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using NUnit.Framework;

/// <summary>GrassTread (pure C#): what feet do to the grass, and how it stands up again.</summary>
public class GrassTreadTests
{
    private const float Frame = 1f / 60f;

    private static GrassTread At(float x, float z)
    {
        var map = new GrassTread();
        Assert.That(map.MoveTo(x, z), Is.True);
        return map;
    }

    private static void Stand(GrassTread map, float x, float z, float radius, float seconds, float strength = 1f)
    {
        for (float t = 0f; t < seconds; t += Frame)
        {
            map.Advance(Frame);
            map.Press(x, z, x, z, 0f, 0f, radius, 0f, strength, Frame);
        }
    }

    private static float Lean(GrassTread map, float x, float z, out float leanX, out float leanZ, out float down)
    {
        map.Read(x, z, out leanX, out leanZ, out down);
        return (float)Math.Sqrt(leanX * leanX + leanZ * leanZ);
    }

    [TestCase(0f, 0f)]
    [TestCase(-1000.3f, 733.1f)]
    public void Standing_PushesBladesAsideAndNobodyElses(float x, float z)
    {
        GrassTread map = At(x, z);
        Stand(map, x, z, 0.6f, 0.5f);
        for (int i = 0; i < 8; i++)
        {
            double turn = i * Math.PI / 4;
            float ox = (float)Math.Cos(turn), oz = (float)Math.Sin(turn);
            Assert.That(Lean(map, x + ox * 0.45f, z + oz * 0.45f, out float lx, out float lz, out float down), Is.InRange(0.4f, 1.001f));
            Assert.That(lx * ox + lz * oz, Is.GreaterThan(0.3f), "outwards");
            Assert.That(down, Is.InRange(0.4f, 1f));
            Assert.That(Lean(map, x + ox * 1.6f, z + oz * 1.6f, out _, out _, out down) + down, Is.EqualTo(0f));
        }
    }

    [Test]
    public void Walking_LaysThemTheWayItWent_ToBothSides()
    {
        GrassTread map = At(0f, 0f);
        for (int i = 0; i < 60; i++)
        {
            map.Advance(Frame);
            map.Press(i * 0.05f, 0f, (i + 1) * 0.05f, 0f, 3f, 0f, 0.4f, 0f, 1f, Frame);
        }
        Lean(map, 2.8f, 0.3f, out float x1, out float z1, out _);
        Lean(map, 2.8f, -0.3f, out float x2, out float z2, out _);
        Assert.That(x1, Is.GreaterThan(0.2f));
        Assert.That(x2, Is.GreaterThan(0.2f));
        Assert.That(z1, Is.GreaterThan(0.1f));
        Assert.That(z2, Is.LessThan(-0.1f));
    }

    [Test]
    public void AFastCar_LeavesNoGaps()
    {
        GrassTread map = At(0f, 0f);
        const float step = 30f / 30f; // 30 m/s at 30 pictures a second
        for (float x = -10f; x < 10f; x += step)
        {
            map.Advance(1f / 30f);
            map.Press(x, 0f, x + step, 0f, 30f, 0f, 0.9f, 0f, 1f, 1f / 30f);
        }
        for (float x = 5f; x < 9f; x += 0.25f)
        {
            Lean(map, x, 0f, out _, out _, out float down);
            Assert.That(down, Is.GreaterThan(0.4f), "at " + x);
        }
    }

    [Test]
    public void LeftAlone_ItSwingsBackAndTheMapSleeps()
    {
        GrassTread map = At(0f, 0f);
        Stand(map, 0f, 0f, 0.6f, 0.5f);
        Lean(map, 0.4f, 0.1f, out float before, out _, out _);
        float lowest = before;
        int frames = 0;
        while (map.Awake > 0 && frames++ < 600)
        {
            map.Advance(Frame);
            Lean(map, 0.4f, 0.1f, out float now, out _, out float down);
            lowest = Math.Min(lowest, now);
            Assert.That(Math.Abs(now), Is.LessThanOrEqualTo(down * 1.35f + 1e-3f), "while blades move, their place is known");
        }
        Assert.That(lowest, Is.InRange(-0.4f * before, -0.02f * before), "a little too far at first");
        Assert.That(frames * Frame, Is.InRange(1f, 5f));
        map.Fill(0f);
        Assert.That(Array.TrueForAll(map.Texels, t => t == 0), Is.True, "nothing is left on the graphics card");
    }

    [Test]
    public void TheLengthOfAFrameMakesNoDifference()
    {
        GrassTread a = At(0f, 0f), b = At(0f, 0f);
        Stand(a, 0f, 0f, 0.6f, 0.5f);
        Stand(b, 0f, 0f, 0.6f, 0.5f);
        for (int i = 0; i < 60; i++) a.Advance(0.01f);
        b.Advance(0.6f);
        Lean(a, 0.4f, 0.1f, out float ax, out float az, out float ad);
        Lean(b, 0.4f, 0.1f, out float bx, out float bz, out float bd);
        Assert.That(ax, Is.EqualTo(bx).Within(1e-3f));
        Assert.That(az, Is.EqualTo(bz).Within(1e-3f));
        Assert.That(ad, Is.EqualTo(bd).Within(1e-3f));
        b.Advance(1000f);
        Assert.That(b.Awake, Is.EqualTo(0));
    }

    [TestCase(5f, 0f)]
    [TestCase(-9f, 13f)]
    [TestCase(20f, -20f)]
    public void WalkingOn_KeepsWhatIsStillThere_AndNeverShowsItTwice(float dx, float dz)
    {
        GrassTread map = At(100f, -50f);
        Stand(map, 100f, -50f, 0.6f, 0.5f);
        Stand(map, 100f - Math.Sign(dx) * 28f, -50f, 0.6f, 0.5f);
        Lean(map, 100.4f, -50f, out float before, out _, out _);
        map.MoveTo(100f + dx, -50f + dz);
        Lean(map, 100.4f, -50f, out float after, out _, out _);
        Assert.That(after, Is.EqualTo(before));
        // Everything within reach of the new place that somebody stood on is where somebody stood.
        for (float z = -50f + dz - 28f; z < -50f + dz + 28f; z += GrassTread.Texel)
            for (float x = 100f + dx - 28f; x < 100f + dx + 28f; x += GrassTread.Texel)
            {
                map.Read(x, z, out _, out _, out float down);
                if (down <= 0f) continue;
                bool here = Math.Abs(x - 100f) < 1.3f && Math.Abs(z + 50f) < 1.3f;
                bool there = Math.Abs(x - (100f - Math.Sign(dx) * 28f)) < 1.3f && Math.Abs(z + 50f) < 1.3f;
                Assert.That(here || there, Is.True, x + ", " + z);
            }
        map.MoveTo(5000f, 0f);
        Assert.That(map.Awake, Is.EqualTo(0));
    }

    [Test]
    public void BadNumbers_ChangeNothing()
    {
        GrassTread map = At(0f, 0f);
        Assert.That(map.MoveTo(float.NaN, 0f), Is.False);
        map.Press(0f, 0f, 0f, 0f, 0f, 0f, 0.5f, float.NaN, 1f, Frame);
        map.Press(float.NaN, 0f, 0f, 0f, 0f, 0f, 0.5f, 0f, 1f, Frame);
        map.Press(0f, 0f, 0f, 0f, float.NaN, 0f, 0.5f, 0f, 1f, Frame);
        map.Press(0f, 0f, 0f, 0f, 0f, 0f, 0.5f, 0f, 1f, 0f);
        map.Press(500f, 0f, 500f, 0f, 0f, 0f, 0.5f, 0f, 1f, Frame);
        map.Advance(float.NaN);
        Assert.That(map.Awake, Is.EqualTo(0));
        map.Press(-31.9f, -31.9f, -31.9f, -31.9f, 0f, 0f, 8f, 0f, 1f, Frame); // over the edge of the map
        Assert.That(map.Awake, Is.GreaterThan(0));
    }

    [TestCase(0f, 0)]
    [TestCase(1f, 0x3c00)]
    [TestCase(-2f, 0xc000)]
    [TestCase(0.5f, 0x3800)]
    [TestCase(1e9f, 0x7bff)]
    [TestCase(1e-6f, 0)]
    public void Half_IsWhatTheGraphicsCardReads(float value, int bits) => Assert.That((int)GrassTread.Half(value), Is.EqualTo(bits));

    [Test]
    public void Fill_KeepsTheFeetExactFarUp()
    {
        GrassTread map = At(0f, 0f);
        for (int i = 0; i < 30; i++) map.Press(0f, 0f, 0f, 0f, 0f, 0f, 0.6f, 1500.25f, 1f, Frame);
        map.Fill(1501f);
        int at = 0; // the texel from 0 to 0.25 m
        Assert.That(map.Texels[at + 2], Is.GreaterThan(GrassTread.Half(0.9f)));
        Assert.That(map.Texels[at + 3] & 0x8000, Is.EqualTo(0x8000), "below the base height");
    }

    /// <summary>GRASS_TREAD_REACH (hlsl) and GrassTreading.Reach: how far aside a blade can lie.</summary>
    [Test]
    public void AnArc_StaysWithinItsReach()
    {
        float farthest = 0f;
        for (float turn = 0.01f; turn <= 2.4f; turn += 0.01f) farthest = Math.Max(farthest, (1f - (float)Math.Cos(turn)) / turn);
        Assert.That(farthest, Is.InRange(0.72f, 0.73f));
    }
}
#endif
