#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using NUnit.Framework;

/// <summary>
/// The arithmetic of the senses (SenseMath.cs): colour blindness keeps white white and makes the colours it should
/// look alike; how far the picture stays sharp and which blur is used; twitching eyelids; the shape of shaking eyes,
/// a spinning world and a sway; the jolt of a tic and how fast it settles; floaters lagging behind the eye; the
/// migraine aura; the muffling filter of a hearing loss and the ringing of tinnitus.
/// </summary>
public class SenseMathTests
{
    private const float Tol = 1e-4f;

    private static readonly ColourBlindness[] Kinds =
        { ColourBlindness.None, ColourBlindness.RedBlind, ColourBlindness.GreenBlind, ColourBlindness.BlueBlind, ColourBlindness.NoColour };

    private static Func<float> Seeded(int seed)
    {
        var r = new Random(seed);
        return () => (float)r.NextDouble();
    }

    // ------------------------------------------------------------------ colour

    [Test]
    public void EveryColourMatrixKeepsWhiteWhiteAtAnyDegree()
    {
        var m = new float[9];
        foreach (ColourBlindness kind in Kinds)
            foreach (float degree in new[] { 0f, 0.3f, 0.7f, 1f })
            {
                SenseMath.ColourMatrix(kind, degree, m);
                for (int row = 0; row < 3; row++)
                    Assert.AreEqual(1f, m[row * 3] + m[row * 3 + 1] + m[row * 3 + 2], Tol, $"{kind} {degree} row {row}");
            }
    }

    [Test]
    public void DegreeZeroIsNormalSight()
    {
        var m = new float[9];
        foreach (ColourBlindness kind in Kinds)
        {
            SenseMath.ColourMatrix(kind, 0f, m);
            for (int i = 0; i < 9; i++)
                Assert.AreEqual(i % 4 == 0 ? 1f : 0f, m[i], Tol, $"{kind} [{i}]");
        }
        SenseMath.ColourMatrix(ColourBlindness.GreenBlind, -3f, m); // clamped
        Assert.AreEqual(1f, m[0], Tol);
        Assert.AreEqual(0f, m[1], Tol);
    }

    [Test]
    public void ColourMatrixNeedsNineNumbers()
    {
        Assert.Throws<ArgumentException>(() => SenseMath.ColourMatrix(ColourBlindness.RedBlind, 1f, new float[8]));
        Assert.Throws<ArgumentException>(() => SenseMath.ColourMatrix(ColourBlindness.RedBlind, 1f, null));
    }

    [Test]
    public void GammaAndLinearAreInverse()
    {
        for (int i = 0; i <= 100; i++)
        {
            float c = i / 100f;
            Assert.AreEqual(c, SenseMath.ToGamma(SenseMath.ToLinear(c)), 2e-5f, $"{c}");
        }
        Assert.AreEqual(0.2140f, SenseMath.ToLinear(0.5f), 1e-3f); // the sRGB curve, not a plain power
    }

    [Test]
    public void NormalSightChangesNoColour()
    {
        float r = 0.8f, g = 0.25f, b = 0.4f;
        SenseMath.SeenColour(ref r, ref g, ref b, ColourBlindness.None, 1f, 0f);
        Assert.AreEqual(0.8f, r, 1e-4f);
        Assert.AreEqual(0.25f, g, 1e-4f);
        Assert.AreEqual(0.4f, b, 1e-4f);
        r = 0.8f; g = 0.25f; b = 0.4f;
        SenseMath.SeenColour(ref r, ref g, ref b, ColourBlindness.GreenBlind, 0f, 0f);
        Assert.AreEqual(0.8f, r, 1e-4f);
        Assert.AreEqual(0.25f, g, 1e-4f);
    }

    /// <summary>The hue of a red and a green name: how much red there is against green.</summary>
    private static float RedShare(float r, float g, float b, ColourBlindness kind)
    {
        SenseMath.SeenColour(ref r, ref g, ref b, kind, 1f, 0f);
        float lr = SenseMath.ToLinear(r), lg = SenseMath.ToLinear(g);
        return lr / (lr + lg);
    }

    [Test]
    public void RedGreenBlindnessMakesRedAndGreenTheSameHue()
    {
        // Normal sight: red is all red, green has none.
        Assert.AreEqual(1f, RedShare(1f, 0f, 0f, ColourBlindness.None), 1e-4f);
        Assert.AreEqual(0f, RedShare(0f, 1f, 0f, ColourBlindness.None), 1e-4f);
        foreach (ColourBlindness kind in new[] { ColourBlindness.RedBlind, ColourBlindness.GreenBlind })
        {
            float red = RedShare(1f, 0f, 0f, kind), green = RedShare(0f, 1f, 0f, kind);
            Assert.AreEqual(red, green, 0.03f, $"{kind}: red {red:0.000} vs green {green:0.000}");
            Assert.That(red, Is.InRange(0.45f, 0.7f), $"{kind}: both a yellowish brown");
        }
        // Blue-yellow blindness keeps red and green apart.
        Assert.Greater(RedShare(1f, 0f, 0f, ColourBlindness.BlueBlind) - RedShare(0f, 1f, 0f, ColourBlindness.BlueBlind), 0.6f);
    }

    [Test]
    public void BlueBlindnessTurnsYellowPinkish()
    {
        float r = 1f, g = 1f, b = 0f;
        SenseMath.SeenColour(ref r, ref g, ref b, ColourBlindness.BlueBlind, 1f, 0f);
        Assert.Greater(b, 0.6f, "yellow gains blue: it looks pink or grey");
        Assert.Greater(r, g);
    }

    [Test]
    public void NoColourAndFullColourLossGiveGreyOfTheSameBrightness()
    {
        foreach (var c in new[] { new[] { 1f, 0f, 0f }, new[] { 0.2f, 0.9f, 0.4f }, new[] { 0.1f, 0.2f, 1f } })
        {
            float r = c[0], g = c[1], b = c[2];
            SenseMath.SeenColour(ref r, ref g, ref b, ColourBlindness.NoColour, 1f, 0f);
            Assert.AreEqual(r, g, 1e-4f);
            Assert.AreEqual(g, b, 1e-4f);
            float y = SenseMath.ToGamma(0.2126f * SenseMath.ToLinear(c[0]) + 0.7152f * SenseMath.ToLinear(c[1]) + 0.0722f * SenseMath.ToLinear(c[2]));
            Assert.AreEqual(y, r, 1e-4f, "the luminance is kept");

            float r2 = c[0], g2 = c[1], b2 = c[2];
            SenseMath.SeenColour(ref r2, ref g2, ref b2, ColourBlindness.None, 0f, 1f);
            Assert.AreEqual(r, r2, 1e-4f, "colour loss 1 is the same grey");
            Assert.AreEqual(r2, b2, 1e-4f);
        }
        float rr = 1f, gg = 0f, bb = 0f;
        SenseMath.SeenColour(ref rr, ref gg, ref bb, ColourBlindness.None, 0f, 0.5f);
        Assert.That(rr, Is.InRange(0.5f, 0.99f), "half the colour loss: a duller red");
        Assert.That(gg, Is.InRange(0.01f, 0.5f));
    }

    [Test]
    public void SeenColoursStayInRange()
    {
        var rnd = new Random(7);
        foreach (ColourBlindness kind in Kinds)
            for (int i = 0; i < 300; i++)
            {
                float r = (float)rnd.NextDouble(), g = (float)rnd.NextDouble(), b = (float)rnd.NextDouble();
                SenseMath.SeenColour(ref r, ref g, ref b, kind, (float)rnd.NextDouble(), (float)rnd.NextDouble());
                Assert.That(r, Is.InRange(0f, 1f));
                Assert.That(g, Is.InRange(0f, 1f));
                Assert.That(b, Is.InRange(0f, 1f));
            }
    }

    // ------------------------------------------------------------------ focus

    [Test]
    public void TheKindOfBlurFollowsWhatTheEyesSettleAt()
    {
        Assert.AreEqual(SenseMath.FocusMode.Off, SenseMath.ModeFor(0f, 0f));
        Assert.AreEqual(SenseMath.FocusMode.Off, SenseMath.ModeFor(0.01f, 0.019f));
        Assert.AreEqual(SenseMath.FocusMode.Distance, SenseMath.ModeFor(0.3f, 0f));
        Assert.AreEqual(SenseMath.FocusMode.Distance, SenseMath.ModeFor(0.64f, 0.1f));
        Assert.AreEqual(SenseMath.FocusMode.Everything, SenseMath.ModeFor(SenseMath.HeavyBlur, 0f));
        Assert.AreEqual(SenseMath.FocusMode.Everything, SenseMath.ModeFor(0.85f, 0.35f));
        Assert.AreEqual(SenseMath.FocusMode.Near, SenseMath.ModeFor(0.1f, 0.5f));
        Assert.AreEqual(SenseMath.FocusMode.Distance, SenseMath.ModeFor(0.5f, 0.5f), "a tie goes to far");
    }

    [Test]
    public void ThePictureStaysSharpLessFarWithMoreBlur()
    {
        Assert.AreEqual(100.4f, SenseMath.SharpUpTo(0f), 1e-3f);
        Assert.AreEqual(24.41f, SenseMath.SharpUpTo(0.3f), 0.01f);
        Assert.AreEqual(6.65f, SenseMath.SharpUpTo(0.5f), 0.01f);
        Assert.AreEqual(1.9f, SenseMath.SharpUpTo(0.65f), 0.01f);
        Assert.AreEqual(0.4f, SenseMath.SharpUpTo(1f), 1e-4f);
        float last = float.MaxValue, lastRadius = 0f;
        for (int i = 2; i <= 64; i++)
        {
            float s = i / 100f;
            SenseMath.Focus f = SenseMath.FocusFor(SenseMath.FocusMode.Distance, s, 0f, 0f);
            Assert.AreEqual(SenseMath.FocusMode.Distance, f.mode);
            Assert.Less(f.start, last, $"{s}");
            Assert.Greater(f.end, f.start);
            Assert.GreaterOrEqual(f.maxRadius, lastRadius);
            Assert.That(f.maxRadius, Is.InRange(0.5f, 1.5f));
            last = f.start;
            lastRadius = f.maxRadius;
        }
        Assert.Greater(SenseMath.FocusFor(SenseMath.FocusMode.Distance, 0.6f, 0f, 0f).maxRadius,
            SenseMath.FocusFor(SenseMath.FocusMode.Distance, 0.05f, 0f, 0f).maxRadius + 0.3f, "and blurs harder");
    }

    [Test]
    public void ABlurFadedToNothingTurnsTheDepthOfFieldOff()
    {
        Assert.AreEqual(SenseMath.FocusMode.Off, SenseMath.FocusFor(SenseMath.FocusMode.Distance, 0.01f, 0f, 0f).mode);
        Assert.AreEqual(SenseMath.FocusMode.Off, SenseMath.FocusFor(SenseMath.FocusMode.Everything, 0.01f, 0f, 0f).mode);
        Assert.AreEqual(SenseMath.FocusMode.Off, SenseMath.FocusFor(SenseMath.FocusMode.Near, 0.5f, 0.01f, 0.5f).mode);
        Assert.AreEqual(SenseMath.FocusMode.Off, SenseMath.FocusFor(SenseMath.FocusMode.Off, 1f, 1f, 1f).mode);
    }

    [Test]
    public void HeavyAndNearBlurUseTheLensAperture()
    {
        Assert.AreEqual(32f, SenseMath.FNumber(0f), 1e-3f);
        Assert.AreEqual(1f, SenseMath.FNumber(1f), 1e-4f);
        Assert.AreEqual(5.657f, SenseMath.FNumber(0.5f), 1e-3f);

        SenseMath.Focus heavy = SenseMath.FocusFor(SenseMath.FocusMode.Everything, 0.9f, 0f, 0f);
        Assert.AreEqual(0.8f, heavy.focusDistance, 1e-4f, "focused at arm's length");
        Assert.AreEqual(SenseMath.FNumber(0.9f), heavy.aperture, 1e-4f);
        Assert.Less(SenseMath.FocusFor(SenseMath.FocusMode.Everything, 1f, 0f, 0f).aperture, heavy.aperture, "more blur, wider aperture");

        SenseMath.Focus near = SenseMath.FocusFor(SenseMath.FocusMode.Near, 0f, 0.25f, 0.5f);
        Assert.AreEqual(10.5f, near.focusDistance, 1e-4f, "focus set by where long sight settles, not by the fade");
        Assert.AreEqual(SenseMath.FNumber(0.25f), near.aperture, 1e-4f);
        Assert.Greater(SenseMath.FocusFor(SenseMath.FocusMode.Near, 0f, 0.5f, 1f).focusDistance, near.focusDistance);
    }

    [Test]
    public void NamesStayReadableToALittlePastTheSharpPicture()
    {
        Assert.IsTrue(float.IsPositiveInfinity(SenseMath.ReadableDistance(0f, 0f)));
        Assert.IsTrue(float.IsPositiveInfinity(SenseMath.ReadableDistance(0.01f, 0.01f)));
        Assert.AreEqual(24.41f * 1.5f + 1f, SenseMath.ReadableDistance(0.3f, 0f), 0.02f);
        Assert.AreEqual(63f, SenseMath.ReadableDistance(0f, 0.5f), 1e-3f);
        Assert.AreEqual(6f, SenseMath.ReadableDistance(0f, 1f), 1e-3f);
        Assert.AreEqual(Math.Min(SenseMath.SharpUpTo(0.5f) * 1.5f + 1f, 120f - 114f * 0.9f), SenseMath.ReadableDistance(0.5f, 0.9f), 1e-3f, "the nearer limit");
        float last = float.MaxValue;
        for (int i = 2; i <= 100; i += 2)
        {
            float d = SenseMath.ReadableDistance(i / 100f, 0f);
            Assert.Less(d, last);
            Assert.Greater(d, SenseMath.SharpUpTo(i / 100f));
            last = d;
        }
    }

    // ------------------------------------------------------------------ eyelids

    [Test]
    public void AClosingShutsQuicklyHoldsAndOpensSlowly()
    {
        Assert.AreEqual(0f, SenseMath.ClosedAt(0f));
        Assert.AreEqual(0f, SenseMath.ClosedAt(1f));
        Assert.AreEqual(0f, SenseMath.ClosedAt(-0.5f));
        Assert.AreEqual(0.5f, SenseMath.ClosedAt(0.1f), 1e-4f);
        Assert.AreEqual(1f, SenseMath.ClosedAt(0.2f), 1e-4f);
        Assert.AreEqual(1f, SenseMath.ClosedAt(0.59f), 1e-4f);
        Assert.AreEqual(0.5f, SenseMath.ClosedAt(0.8f), 1e-4f);
        Assert.Greater(SenseMath.ClosedAt(0.95f), 0f);
    }

    private static void Twitch(float strength, int seed, float seconds, out int closings, out float shutShare,
                               out int blinks, out int squeezes)
        => Twitch(strength, seed, seconds, out closings, out shutShare, out blinks, out squeezes, out _);

    private static void Twitch(float strength, int seed, float seconds, out int closings, out float shutShare,
                               out int blinks, out int squeezes, out float closestClosings)
    {
        Func<float> random = Seeded(seed);
        var lids = new SenseMath.Lids();
        closings = blinks = squeezes = 0;
        int shut = 0, frames = 0;
        float prev = 0f, closedFor = 0f, lastClosing = float.NegativeInfinity;
        closestClosings = float.PositiveInfinity;
        for (float t = 1f / 60f; t < seconds; t += 1f / 60f)
        {
            float c = SenseMath.Spasm(ref lids, t, strength, random);
            Assert.That(c, Is.InRange(0f, 1f));
            if (c > 0.5f && prev <= 0.5f)
            {
                closings++;
                closestClosings = Math.Min(closestClosings, t - lastClosing);
                lastClosing = t;
            }
            if (c >= 0.99f)
                shut++;
            if (c > 0f)
            {
                closedFor += 1f / 60f;
            }
            else if (closedFor > 0f)
            {
                if (closedFor < 0.4f) blinks++;
                else if (closedFor > 0.65f) squeezes++;
                closedFor = 0f;
            }
            prev = c;
            frames++;
        }
        shutShare = shut / (float)frames;
    }

    [Test]
    public void TwitchingEyelidsShutEveryFewSecondsAndMoreWhenStronger()
    {
        Twitch(1f, 11, 600f, out int strong, out float strongShut, out int blinks, out int squeezes, out float closest);
        Twitch(0.2f, 11, 600f, out int weak, out float weakShut, out _, out _);
        Assert.That(strong / 10f, Is.InRange(12f, 40f), "closings a minute at full strength");
        Assert.Greater(squeezes, 10, "some squeezes hold the eyes shut");
        Assert.Greater(blinks, squeezes, "but mostly hard blinks and flutters");
        Assert.That(strongShut, Is.InRange(0.03f, 0.2f), "shut for a noticeable, not crippling, share of the time");
        Assert.Greater(strong, weak * 1.8f);
        Assert.Greater(strongShut, weakShut);
        Assert.Greater(weak, 0);
        Assert.GreaterOrEqual(closest, 1f / 3f, "never three closings a second: no strobe");
        Assert.Less(closest, 0.6f, "but flutters do come quickly");
    }

    [Test]
    public void NoTwitchingWithoutStrengthAndItForgetsItsPlan()
    {
        var lids = new SenseMath.Lids { nextAt = 5f, length = 1f, startedAt = 4.9f, burstLeft = 2 };
        Assert.AreEqual(0f, SenseMath.Spasm(ref lids, 5.2f, 0f, Seeded(1)));
        Assert.AreEqual(0f, lids.length);
        Assert.AreEqual(0, lids.burstLeft);
        Assert.AreEqual(0f, lids.nextAt);
        var fresh = new SenseMath.Lids();
        Assert.AreEqual(0f, SenseMath.Spasm(ref fresh, 10f, 1f, Seeded(1)), "the first call only plans");
        Assert.Greater(fresh.nextAt, 10f);
    }

    [Test]
    public void SpasmGapsAreIrregularAndShorterWhenStronger()
    {
        Assert.AreEqual(16f * 0.5f, SenseMath.SpasmGap(0f, () => 0f), 1e-4f);
        Assert.AreEqual(3.5f * 1.5f, SenseMath.SpasmGap(1f, () => 1f), 1e-4f);
        Assert.Less(SenseMath.SpasmGap(1f, () => 0.5f), SenseMath.SpasmGap(0.5f, () => 0.5f));
    }

    // ------------------------------------------------------------------ the view moving

    [Test]
    public void ShakingEyesDriftSlowlyAndJerkBackAboutThreeTimesASecond()
    {
        int rising = 0, falling = 0, jerks = 0;
        float prev = 0f, prevStep = 0f;
        for (int i = 0; i <= 20000; i++)
        {
            float t = i * 0.001f;
            SenseMath.Shake(t, 1f, out float yaw, out float pitch);
            Assert.LessOrEqual(Math.Abs(yaw), 0.85f + 1e-4f);
            Assert.LessOrEqual(Math.Abs(pitch), 0.18f + 1e-4f);
            if (i > 0)
            {
                float step = yaw - prev;
                if (step > 0f) rising++;
                else if (step < 0f) falling++;
                if (prevStep > 0f && step < 0f) jerks++;
                prevStep = step;
            }
            prev = yaw;
        }
        Assert.That(rising / (float)(rising + falling), Is.InRange(0.75f, 0.88f), "a slow drift one way, a quick jerk back");
        Assert.That(jerks / 20f, Is.InRange(2.5f, 3.7f), "jerks a second");
        SenseMath.Shake(3.3f, 0f, out float y0, out float p0);
        Assert.AreEqual(0f, y0);
        Assert.AreEqual(0f, p0);
        SenseMath.Shake(3.3f, 0.5f, out float yHalf, out _);
        SenseMath.Shake(3.3f, 1f, out float yFull, out _);
        Assert.AreEqual(yFull * 0.5f, yHalf, 1e-5f, "in proportion to the strength");
    }

    [Test]
    public void TheWorldSpinsOneWayAndSnapsBackWithinBounds()
    {
        int rising = 0, falling = 0;
        float prev = 0f;
        for (int i = 0; i <= 60000; i++)
        {
            float t = i * 0.001f;
            SenseMath.Spin(t, 1f, out float yaw, out float pitch, out float roll);
            Assert.LessOrEqual(Math.Abs(yaw), 3.5f + 1e-4f);
            Assert.LessOrEqual(Math.Abs(pitch), 1.6f + 1e-4f);
            Assert.LessOrEqual(Math.Abs(roll), 4f + 1e-4f);
            if (i > 0)
            {
                if (yaw > prev) rising++;
                else if (yaw < prev) falling++;
            }
            prev = yaw;
        }
        Assert.That(rising / (float)(rising + falling), Is.InRange(0.8f, 0.92f));
        SenseMath.Spin(5f, 0f, out float y0, out float p0, out float r0);
        Assert.AreEqual(0f, y0 + p0 + r0);
    }

    [Test]
    public void DizzinessLeansTheHorizonGently()
    {
        float maxRoll = 0f;
        for (int i = 0; i <= 60000; i++)
        {
            SenseMath.Sway(i * 0.001f, 1f, out float pitch, out float roll);
            Assert.LessOrEqual(Math.Abs(roll), 2.4f + 1e-4f);
            Assert.LessOrEqual(Math.Abs(pitch), 0.9f + 1e-4f);
            maxRoll = Math.Max(maxRoll, Math.Abs(roll));
        }
        Assert.Greater(maxRoll, 1.5f, "it does lean");
        SenseMath.Sway(2f, 0f, out float p0, out float r0);
        Assert.AreEqual(0f, p0 + r0);
    }

    private static float Peak(float push, float dt, float seconds)
    {
        var s = new SenseMath.Spring { v = push };
        float peak = 0f;
        for (float t = 0f; t < seconds; t += dt)
        {
            SenseMath.Step(ref s, dt);
            if (Math.Abs(s.x) > Math.Abs(peak))
                peak = s.x;
        }
        return peak;
    }

    [Test]
    public void AJoltSwingsAboutASixtiethOfItsPushAndIsBackInAQuarterSecond()
    {
        float peak = Peak(230f, 0.001f, 1f);
        Assert.That(peak, Is.InRange(3.6f, 4.2f), "230 dips the view about 4 degrees");
        Assert.That(230f / peak, Is.InRange(55f, 63f));
        Assert.AreEqual(-Peak(230f, 0.001f, 1f), Peak(-230f, 0.001f, 1f), 1e-4f);

        var s = new SenseMath.Spring { v = 230f };
        for (float t = 0f; t < 0.25f; t += 1f / 60f)
            SenseMath.Step(ref s, 1f / 60f);
        Assert.Less(Math.Abs(s.x), 0.12f, "back by a quarter of a second");
        for (float t = 0f; t < 1f; t += 1f / 60f)
            SenseMath.Step(ref s, 1f / 60f);
        Assert.AreEqual(0f, s.x, "at rest exactly");
        Assert.AreEqual(0f, s.v);
    }

    [Test]
    public void ALongFrameCannotMakeAJoltExplode()
    {
        var s = new SenseMath.Spring { v = 400f };
        for (int i = 0; i < 20; i++)
        {
            SenseMath.Step(ref s, 0.5f);
            Assert.Less(Math.Abs(s.x), 7f);
        }
        var still = new SenseMath.Spring { x = 2f, v = 1f };
        SenseMath.Step(ref still, 0f);
        Assert.AreEqual(2f, still.x);
        SenseMath.Step(ref still, -1f);
        Assert.AreEqual(2f, still.x);
    }

    // ------------------------------------------------------------------ tics

    [Test]
    public void EveryTicJoltsTheViewANoticeableButShortAmount()
    {
        foreach (EpisodeTic tic in (EpisodeTic[])Enum.GetValues(typeof(EpisodeTic)))
        {
            SenseMath.TicShape s = SenseMath.ShapeOf(tic);
            if (tic == EpisodeTic.None)
            {
                Assert.AreEqual(0f, s.length);
                Assert.AreEqual(0f, s.pitch);
                continue;
            }
            Assert.Greater(s.length, s.delay + s.shutFor, $"{tic}: the jolt and the shut eyes fit in it");
            float degrees = Math.Abs(Peak(s.pitch, 0.001f, 1f));
            Assert.That(degrees, Is.InRange(1.5f, 8f), $"{tic}: {degrees:0.0} degrees");
            Assert.That(s.squint, Is.InRange(0f, 1f));
        }
        Assert.Less(SenseMath.ShapeOf(EpisodeTic.Hiccup).pitch, 0f, "a hiccup lifts the head");
        Assert.Less(SenseMath.ShapeOf(EpisodeTic.Gasp).pitch, 0f, "so does a gasp");
        Assert.Greater(SenseMath.ShapeOf(EpisodeTic.Sneeze).pitch, 0f, "a sneeze throws it forward");
        Assert.Greater(SenseMath.ShapeOf(EpisodeTic.Retch).pitch, 0f);
        Assert.Greater(SenseMath.ShapeOf(EpisodeTic.Sneeze).delay, 0.5f, "a sneeze builds up");
        Assert.Greater(Math.Abs(SenseMath.ShapeOf(EpisodeTic.Stumble).roll), 100f, "a stumble tilts the view");
    }

    [Test]
    public void ASneezeNarrowsTheEyesThenSlamsThemShut()
    {
        SenseMath.TicShape s = SenseMath.ShapeOf(EpisodeTic.Sneeze);
        Assert.AreEqual(0f, SenseMath.TicLids(s, 0f), 1e-5f);
        Assert.AreEqual(s.squint * 0.5f, SenseMath.TicLids(s, s.delay * 0.5f), 1e-4f, "half way through the build-up");
        Assert.AreEqual(1f, SenseMath.TicLids(s, s.delay + 0.01f));
        Assert.AreEqual(1f, SenseMath.TicLids(s, s.delay + s.shutFor - 0.01f));
        Assert.AreEqual(0.5f, SenseMath.TicLids(s, s.delay + s.shutFor + 0.125f), 1e-4f, "opening over a quarter of a second");
        Assert.AreEqual(0f, SenseMath.TicLids(s, s.delay + s.shutFor + 0.3f), 1e-5f);
        Assert.AreEqual(0f, SenseMath.TicLids(s, s.length + 0.1f));
        Assert.AreEqual(0f, SenseMath.TicLids(s, -0.1f));
        var cut = new SenseMath.TicShape { delay = 0.1f, shutFor = 0.5f, length = 0.3f };
        Assert.AreEqual(1f, SenseMath.TicLids(cut, 0.2f));
        Assert.AreEqual(0f, SenseMath.TicLids(cut, 0.4f), "a tic ends at its length, even with the eyes still shut");
        SenseMath.TicShape hiccup = SenseMath.ShapeOf(EpisodeTic.Hiccup);
        for (float t = 0f; t < hiccup.length; t += 0.02f)
            Assert.AreEqual(0f, SenseMath.TicLids(hiccup, t), $"a hiccup never closes the eyes ({t})");
    }

    [Test]
    public void TicsComeAtTheirRateButNeverLikeAClock()
    {
        Assert.IsTrue(float.IsPositiveInfinity(SenseMath.NextTic(0f, () => 0.5f)));
        Assert.IsTrue(float.IsPositiveInfinity(SenseMath.NextTic(-3f, () => 0.5f)));
        Assert.AreEqual(1.8f, SenseMath.NextTic(20f, () => 0f), 1e-4f);
        Assert.AreEqual(4.2f, SenseMath.NextTic(20f, () => 1f), 1e-4f);
        Func<float> random = Seeded(3);
        double sum = 0;
        for (int i = 0; i < 4000; i++)
            sum += SenseMath.NextTic(12f, random);
        Assert.AreEqual(5.0, sum / 4000, 0.1, "12 a minute: every 5 seconds on average");
    }

    // ------------------------------------------------------------------ spots

    [Test]
    public void TheAuraGrowsOutOfTheViewAndStartsAgain()
    {
        Assert.AreEqual(0f, SenseMath.AuraProgress(0f), 1e-5f);
        Assert.AreEqual(0.5f, SenseMath.AuraProgress(15f), 1e-5f);
        Assert.AreEqual(0f, SenseMath.AuraProgress(30f), 1e-5f);
        Assert.AreEqual(0.5f, SenseMath.AuraProgress(-15f), 1e-5f, "a clock before zero");
        Assert.AreEqual(0.25f, SenseMath.AuraProgress(5f, 20f), 1e-5f);
        Assert.AreEqual(0f, SenseMath.AuraProgress(5f, 0f));
        Assert.AreEqual(0.18f, SenseMath.AuraScale(0f), 1e-5f);
        Assert.Greater(SenseMath.AuraScale(1f), 2f, "it leaves the screen");
        Assert.Less(SenseMath.AuraScale(0.4f), SenseMath.AuraScale(0.6f));
        Assert.AreEqual(0f, SenseMath.AuraFade(0f), 1e-5f);
        Assert.AreEqual(1f, SenseMath.AuraFade(0.5f), 1e-5f);
        Assert.AreEqual(0f, SenseMath.AuraFade(1f), 1e-5f);
        for (int i = 0; i <= 100; i++)
            Assert.That(SenseMath.AuraFade(i / 100f), Is.InRange(0f, 1f));
    }

    [Test]
    public void TheShimmerIsSlowerThanThreeFlashesASecond()
    {
        int peaks = 0;
        float a = SenseMath.Shimmer(0f), b = SenseMath.Shimmer(0.001f);
        for (int i = 2; i <= 10000; i++)
        {
            float c = SenseMath.Shimmer(i * 0.001f);
            Assert.That(c, Is.InRange(0.56f - 1e-4f, 1f + 1e-4f));
            if (b > a && b >= c)
                peaks++;
            a = b;
            b = c;
        }
        Assert.That(peaks / 10f, Is.InRange(1.3f, 1.7f), "flashes a second");
    }

    [Test]
    public void AFloaterLagsBehindTheEyeThenDriftsBackAndSinks()
    {
        var f = new SenseMath.Floater { x = 0.5f, y = 0.5f, restX = 0.5f, restY = 0.5f };
        SenseMath.Drift(ref f, 0.05f, 0f, 1f / 60f); // the view turns right
        Assert.Less(f.x, 0.5f, "the floater slides left, behind the eye");
        float farthest = f.x;
        for (int i = 0; i < 300; i++)
        {
            SenseMath.Drift(ref f, 0f, 0f, 1f / 60f);
            farthest = Math.Min(farthest, f.x);
            Assert.That(f.x, Is.InRange(-0.25f, 1.25f));
        }
        Assert.Less(farthest, 0.45f, "it swings well out");
        Assert.AreEqual(0.5f, f.x, 0.02f, "and comes back");
        Assert.Less(f.y, 0.5f, "settling a little low: it sinks");
        Assert.Greater(f.y, 0.48f);

        var up = new SenseMath.Floater { x = 0.5f, y = 0.5f, restX = 0.5f, restY = 0.5f };
        SenseMath.Drift(ref up, 0f, 0.05f, 1f / 60f);
        Assert.Less(up.y, 0.5f, "looking up sends it down");

        var wild = new SenseMath.Floater { x = 0.5f, y = 0.5f, restX = 0.5f, restY = 0.5f };
        for (int i = 0; i < 50; i++)
            SenseMath.Drift(ref wild, 3f, -3f, 1f);
        Assert.That(wild.x, Is.InRange(-0.25f, 1.25f), "kept near the screen");
        Assert.That(wild.y, Is.InRange(-0.25f, 1.25f));

        var hitch = new SenseMath.Floater { x = 0.55f, y = 0.5f, restX = 0.5f, restY = 0.5f, vx = 0.1f };
        for (int i = 0; i < 60; i++)
            SenseMath.Drift(ref hitch, 0f, 0f, 1f); // whole-second frames (a hitch, a very slow machine)
        Assert.AreEqual(0.5f, hitch.x, 0.05f, "long frames do not throw it about");

        var still = new SenseMath.Floater { x = 0.3f, y = 0.7f, vx = 1f };
        SenseMath.Drift(ref still, 1f, 1f, 0f);
        Assert.AreEqual(0.3f, still.x);
        Assert.AreEqual(1f, still.vx);
    }

    // ------------------------------------------------------------------ hearing

    [Test]
    public void MufflingCutsHighSoundsOnALogScale()
    {
        Assert.AreEqual(22000f, SenseMath.MuffleCutoff(0f), 1e-2f);
        Assert.AreEqual(900f, SenseMath.MuffleCutoff(1f), 0.5f);
        Assert.AreEqual((float)Math.Sqrt(22000.0 * 900.0), SenseMath.MuffleCutoff(0.5f), 1f, "half way is the geometric middle");
        float last = float.MaxValue;
        for (int i = 0; i <= 20; i++)
        {
            float c = SenseMath.MuffleCutoff(i / 20f);
            Assert.Less(c, last + 1e-3f);
            last = c;
        }
        Assert.AreEqual(900f, SenseMath.MuffleCutoff(4f), 0.5f, "clamped");
    }

    private static double Gain(float b0, float b1, float b2, float a1, float a2, double hz, int rate)
    {
        double w = 2.0 * Math.PI * hz / rate;
        double c1 = Math.Cos(w), s1 = Math.Sin(w), c2 = Math.Cos(2 * w), s2 = Math.Sin(2 * w);
        double nr = b0 + b1 * c1 + b2 * c2, ni = -(b1 * s1 + b2 * s2);
        double dr = 1 + a1 * c1 + a2 * c2, di = -(a1 * s1 + a2 * s2);
        return Math.Sqrt((nr * nr + ni * ni) / (dr * dr + di * di));
    }

    [Test]
    public void TheLowPassKeepsLowSoundsAndCutsHighOnes()
    {
        foreach (int rate in new[] { 44100, 48000 })
            foreach (float cutoff in new[] { 900f, 2500f, 8000f })
            {
                SenseMath.LowPass(cutoff, rate, out float b0, out float b1, out float b2, out float a1, out float a2);
                Assert.AreEqual(1.0, Gain(b0, b1, b2, a1, a2, 0.0, rate), 1e-4, "bass untouched");
                Assert.AreEqual(Math.Sqrt(0.5), Gain(b0, b1, b2, a1, a2, cutoff, rate), 0.01, "-3 dB at the cutoff");
                double high = Math.Min(cutoff * 4.0, rate * 0.49); // two octaves up, or just under Nyquist
                Assert.Less(Gain(b0, b1, b2, a1, a2, high, rate), 0.1, "two octaves up: mostly gone");
                Assert.Less(Math.Abs(a2), 1f, "stable");
                Assert.Less(Math.Abs(a1), 1f + a2, "stable");
            }
        SenseMath.LowPass(30000f, 48000, out float c0, out float c1x, out float c2x, out float d1, out float d2);
        Assert.Less(Math.Abs(d2), 1f, "a cutoff past Nyquist is clamped, still stable");
        Assert.AreEqual(1.0, Gain(c0, c1x, c2x, d1, d2, 0.0, 48000), 1e-4);
    }

    [Test]
    public void TheRingingIsThereButNeverLoud()
    {
        Assert.AreEqual(0f, SenseMath.RingingLevel(0f, 3f));
        for (int i = 0; i < 2000; i++)
        {
            float level = SenseMath.RingingLevel(1f, i * 0.05f);
            Assert.LessOrEqual(level, SenseMath.MaxRinging + 1e-6f);
            Assert.GreaterOrEqual(level, SenseMath.MaxRinging * 0.7f - 1e-6f);
        }
        Assert.AreEqual(SenseMath.RingingLevel(1f, 2f) * 0.5f, SenseMath.RingingLevel(0.5f, 2f), 1e-6f);
        Assert.LessOrEqual(SenseMath.RingingLevel(9f, 2f), SenseMath.MaxRinging + 1e-6f, "clamped");
        Assert.Less(SenseMath.MaxRinging, 0.05f, "about -29 dB");
    }

    [Test]
    public void WithOneEarDeafSoundsSeemToComeFromTheEarThatHears()
    {
        // Even ears: the true direction, wherever it is.
        for (float a = -180f; a <= 180f; a += 15f)
            Assert.AreEqual(a, SenseMath.HeardFrom(a, 0f), 1e-4f);

        // Only the right ear hears: everything is pulled toward the right (90), most of the way.
        Assert.AreEqual(90f, SenseMath.HeardFrom(90f, 1f), 1e-4f, "a sound on the hearing side stays there");
        Assert.AreEqual(54f, SenseMath.HeardFrom(0f, 1f), 1e-4f, "straight ahead: 60% of the way to the right");
        Assert.AreEqual(126f, SenseMath.HeardFrom(180f, 1f), 1e-4f, "straight behind: toward the right, from behind");
        Assert.AreEqual(126f, SenseMath.HeardFrom(-180f, 1f), 1e-4f, "-180 is 180");
        Assert.AreEqual(18f, SenseMath.HeardFrom(-90f, 1f), 1e-4f, "right beside the deaf ear: in front of the hearing one");
        float justBehind = SenseMath.HeardFrom(-91f, 1f);
        Assert.AreEqual(161.6f, justBehind, 1e-3f, "a degree further back: behind the hearing ear (front and back mixed up)");
        Assert.AreEqual(-54f, SenseMath.HeardFrom(0f, -1f), 1e-4f, "only the left ear: pulled the other way");
        Assert.AreEqual(-90f, SenseMath.HeardFrom(-90f, -1f), 1e-4f);

        // A weaker difference pulls less, and every sound ends up nearer the hearing side than it was.
        Assert.AreEqual(27f, SenseMath.HeardFrom(0f, 0.5f), 1e-4f);
        for (float a = -179f; a <= 179f; a += 7f)
        {
            float heard = SenseMath.HeardFrom(a, 0.8f);
            float before = Math.Abs(Delta(a, 90f)), after = Math.Abs(Delta(heard, 90f));
            Assert.LessOrEqual(after, before + 1e-3f, $"{a} degrees moved away from the hearing side");
        }
        Assert.AreEqual(SenseMath.HeardFrom(30f, 1f), SenseMath.HeardFrom(30f, 7f), 1e-5f, "balance clamped");
    }

    private static float Delta(float from, float to)
    {
        float d = (to - from) % 360f;
        if (d < -180f) d += 360f;
        else if (d > 180f) d -= 360f;
        return d;
    }

    // ------------------------------------------------------------------ helpers

    [Test]
    public void Helpers()
    {
        Assert.AreEqual(0f, SenseMath.Clamp01(-1f));
        Assert.AreEqual(1f, SenseMath.Clamp01(2f));
        Assert.AreEqual(0.3f, SenseMath.Clamp01(0.3f));
        Assert.AreEqual(5f, SenseMath.Lerp(0f, 10f, 0.5f), 1e-5f);
        Assert.AreEqual(10f, SenseMath.Lerp(0f, 10f, 3f), 1e-5f, "t clamped");
        Assert.AreEqual(0f, SenseMath.Smooth(-1f));
        Assert.AreEqual(0.5f, SenseMath.Smooth(0.5f), 1e-5f);
        Assert.AreEqual(1f, SenseMath.Smooth(2f));
        Assert.Less(SenseMath.Smooth(0.1f), 0.1f, "eases in");
    }
}
#endif
