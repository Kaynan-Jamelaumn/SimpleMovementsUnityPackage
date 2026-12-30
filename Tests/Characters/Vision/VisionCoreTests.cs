#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using NUnit.Framework;

/// <summary>
/// The character vision's pure parts (VisionCore.cs): which characters are hidden when unseen, sensed or too far;
/// the memory that keeps a character shown for a moment after it was last seen; the order the points of a character
/// are tested in and the stop at the first clear line; how often characters are checked and the ray budget, with no
/// character left waiting. Also a walk past a wall on a flat map: hidden behind it, shown as soon as a shoulder shows,
/// and kept for the memory time after it steps back.
/// </summary>
public class VisionCoreTests
{
    // ------------------------------------------------------------------ rules

    [Test]
    public void OnlyEnemiesAreHiddenByDefaultAndFriendsNever()
    {
        Assert.IsTrue(VisionRules.HiddenWhenUnseen(VisionStanding.Enemy, true, false));
        Assert.IsFalse(VisionRules.HiddenWhenUnseen(VisionStanding.Neutral, true, false));
        Assert.IsTrue(VisionRules.HiddenWhenUnseen(VisionStanding.Neutral, true, true));
        Assert.IsFalse(VisionRules.HiddenWhenUnseen(VisionStanding.Enemy, false, true));
        foreach (bool enemies in new[] { false, true })
            foreach (bool neutral in new[] { false, true })
            {
                Assert.IsFalse(VisionRules.HiddenWhenUnseen(VisionStanding.Friendly, enemies, neutral));
                Assert.IsFalse(VisionRules.HiddenWhenUnseen(VisionStanding.Self, enemies, neutral));
            }
    }

    [Test]
    public void FriendsAreAlwaysShownWhateverTheDistance()
    {
        foreach (double d in new[] { 0.0, 1.0, 50.0, 1e6, double.NaN })
        {
            Assert.AreEqual(VisionVerdict.AlwaysShown, VisionRules.Classify(VisionStanding.Friendly, d, true, true, 2.0, 30.0));
            Assert.AreEqual(VisionVerdict.AlwaysShown, VisionRules.Classify(VisionStanding.Self, d, true, true, 2.0, 30.0));
        }
    }

    [Test]
    public void SensedWithinTheSenseRadiusTooFarBeyondTheSightRangeElseALineIsTested()
    {
        Assert.AreEqual(VisionVerdict.Sensed, VisionRules.Classify(VisionStanding.Enemy, 1.5, true, false, 2.0, 30.0));
        Assert.AreEqual(VisionVerdict.Sensed, VisionRules.Classify(VisionStanding.Enemy, 2.0, true, false, 2.0, 30.0));
        Assert.AreEqual(VisionVerdict.NeedsLineOfSight, VisionRules.Classify(VisionStanding.Enemy, 2.01, true, false, 2.0, 30.0));
        Assert.AreEqual(VisionVerdict.NeedsLineOfSight, VisionRules.Classify(VisionStanding.Enemy, 30.0, true, false, 2.0, 30.0));
        Assert.AreEqual(VisionVerdict.TooFar, VisionRules.Classify(VisionStanding.Enemy, 30.01, true, false, 2.0, 30.0));
        // No sight range (0 or less) = no limit.
        Assert.AreEqual(VisionVerdict.NeedsLineOfSight, VisionRules.Classify(VisionStanding.Enemy, 1e6, true, false, 2.0, 0.0));
        Assert.AreEqual(VisionVerdict.NeedsLineOfSight, VisionRules.Classify(VisionStanding.Enemy, 1e6, true, false, 2.0, -5.0));
        // No sense radius: never sensed, even touching.
        Assert.AreEqual(VisionVerdict.NeedsLineOfSight, VisionRules.Classify(VisionStanding.Enemy, 0.0, true, false, 0.0, 30.0));
        // The sense radius wins over a shorter sight range.
        Assert.AreEqual(VisionVerdict.Sensed, VisionRules.Classify(VisionStanding.Enemy, 4.0, true, false, 5.0, 3.0));
        // An unknown distance is tested, never guessed.
        Assert.AreEqual(VisionVerdict.NeedsLineOfSight, VisionRules.Classify(VisionStanding.Enemy, double.NaN, true, false, 2.0, 30.0));
        // A neutral character the settings leave alone is shown.
        Assert.AreEqual(VisionVerdict.AlwaysShown, VisionRules.Classify(VisionStanding.Neutral, 10.0, true, false, 2.0, 30.0));
        Assert.AreEqual(VisionVerdict.NeedsLineOfSight, VisionRules.Classify(VisionStanding.Neutral, 10.0, true, true, 2.0, 30.0));
    }

    // ------------------------------------------------------------------ memory

    [Test]
    public void ANewCharacterIsShownUntilItsFirstCheckAndHiddenAtOnceIfNeverSeen()
    {
        var m = new VisionMemory();
        Assert.IsTrue(m.Shown);
        Assert.IsFalse(m.EverSeen);
        Assert.IsTrue(m.Observe(10.0, false, 0.5), "never seen: hidden at the first check, with no memory to keep it");
        Assert.IsFalse(m.Shown);
    }

    [Test]
    public void ShownAtOnceWhenSeenAndKeptForTheMemoryTimeAfter()
    {
        var m = new VisionMemory();
        Assert.IsFalse(m.Observe(0.0, true, 0.5), "already shown: no change");
        Assert.IsTrue(m.Shown);
        Assert.AreEqual(0.0, m.LastSeen);
        Assert.IsFalse(m.Observe(0.3, false, 0.5), "within the memory: still shown");
        Assert.IsTrue(m.Shown);
        Assert.IsFalse(m.Observe(0.5, false, 0.5), "exactly at the memory time: still shown");
        Assert.IsTrue(m.Observe(0.51, false, 0.5), "past the memory: hidden");
        Assert.IsFalse(m.Shown);
        Assert.IsFalse(m.Observe(5.0, false, 0.5), "stays hidden");
        Assert.IsTrue(m.Observe(5.01, true, 0.5), "seen again: shown at once");
        Assert.IsTrue(m.Shown);
        Assert.AreEqual(5.01, m.LastSeen);
    }

    [Test]
    public void ANegativeOrUnknownMemoryCountsAsNone()
    {
        foreach (double memory in new[] { -1.0, double.NaN, 0.0 })
        {
            var m = new VisionMemory();
            m.Observe(1.0, true, memory);
            Assert.IsFalse(m.Observe(1.0, false, memory), "the same instant: not past");
            Assert.IsTrue(m.Observe(1.0001, false, memory), $"memory {memory}: hidden as soon as a check misses");
        }
    }

    [Test]
    public void ResetForgetsEverything()
    {
        var m = new VisionMemory { PreferredSample = 4 };
        m.Observe(1.0, false, 0.5);
        Assert.IsFalse(m.Shown);
        m.Reset();
        Assert.IsTrue(m.Shown);
        Assert.IsFalse(m.EverSeen);
        Assert.AreEqual(0, m.PreferredSample);
    }

    // ------------------------------------------------------------------ sample points

    [Test]
    public void ThePreferredPointIsTestedFirstThenEveryOtherExactlyOnce()
    {
        for (int preferred = 0; preferred < VisionSamples.Count; preferred++)
        {
            var seen = new HashSet<int>();
            for (int attempt = 0; attempt < VisionSamples.Count; attempt++)
                Assert.IsTrue(seen.Add(VisionSamples.Order(attempt, preferred)), $"preferred {preferred}: a point twice");
            Assert.AreEqual(VisionSamples.Count, seen.Count);
            Assert.AreEqual(preferred, VisionSamples.Order(0, preferred));
        }
        // The usual order when nothing is preferred yet, and for a point out of range.
        for (int attempt = 0; attempt < VisionSamples.Count; attempt++)
        {
            Assert.AreEqual(attempt, VisionSamples.Order(attempt, 0));
            Assert.AreEqual(attempt, VisionSamples.Order(attempt, -3));
            Assert.AreEqual(attempt, VisionSamples.Order(attempt, VisionSamples.Count + 7));
        }
        Assert.AreEqual(new[] { 3, 0, 1, 2, 4, 5 }, Sequence(3));
        Assert.AreEqual(new[] { 5, 0, 1, 2, 3, 4 }, Sequence(5));
    }

    private static int[] Sequence(int preferred)
    {
        var order = new int[VisionSamples.Count];
        for (int i = 0; i < order.Length; i++)
            order[i] = VisionSamples.Order(i, preferred);
        return order;
    }

    [Test]
    public void TestingStopsAtTheFirstClearLineAndRemembersIt()
    {
        int preferred = 0;
        var tested = new List<int>();
        Assert.IsTrue(VisionSamples.AnyClear(s => { tested.Add(s); return s == 4; }, ref preferred, out int rays));
        Assert.AreEqual(new[] { 0, 1, 2, 3, 4 }, tested.ToArray());
        Assert.AreEqual(5, rays);
        Assert.AreEqual(4, preferred);

        tested.Clear();
        Assert.IsTrue(VisionSamples.AnyClear(s => { tested.Add(s); return s == 4; }, ref preferred, out rays));
        Assert.AreEqual(new[] { 4 }, tested.ToArray(), "a character still in sight costs one line");
        Assert.AreEqual(1, rays);
    }

    [Test]
    public void AllBlockedTestsEveryPointOnceAndKeepsThePreferredOne()
    {
        int preferred = 2;
        var tested = new List<int>();
        Assert.IsFalse(VisionSamples.AnyClear(s => { tested.Add(s); return false; }, ref preferred, out int rays));
        Assert.AreEqual(VisionSamples.Count, rays);
        Assert.AreEqual(VisionSamples.Count, new HashSet<int>(tested).Count);
        Assert.AreEqual(2, preferred);
        Assert.IsFalse(VisionSamples.AnyClear(null, ref preferred, out rays));
        Assert.AreEqual(0, rays);
    }

    [Test]
    public void ThePointsLieOnTheBodyAndTheShouldersMirrorEachOther()
    {
        for (int s = 0; s < VisionSamples.Count; s++)
        {
            Assert.That(VisionSamples.Height(s), Is.InRange(0f, 1f));
            Assert.That(Math.Abs(VisionSamples.Side(s)), Is.LessThan(1f), "inside the body's edge");
        }
        Assert.AreEqual(0.7f, VisionSamples.Height(VisionSamples.AimPoint), "the default aim point of a character (70% of its height)");
        Assert.AreEqual(0f, VisionSamples.Side(VisionSamples.AimPoint));
        Assert.AreEqual(-VisionSamples.Side(3), VisionSamples.Side(4));
        Assert.AreEqual(VisionSamples.Height(3), VisionSamples.Height(4));
        // Out of range reads as the aim point instead of throwing.
        Assert.AreEqual(VisionSamples.Height(0), VisionSamples.Height(-1));
        Assert.AreEqual(VisionSamples.Side(0), VisionSamples.Side(99));
    }

    // ------------------------------------------------------------------ scheduling

    [Test]
    public void CloseCharactersAreCheckedMoreOftenThanFarOnes()
    {
        Assert.AreEqual(0.05, VisionScheduler.Interval(0.0, 0.05, 0.5, 60.0), 1e-12);
        Assert.AreEqual(0.275, VisionScheduler.Interval(30.0, 0.05, 0.5, 60.0), 1e-12);
        Assert.AreEqual(0.5, VisionScheduler.Interval(60.0, 0.05, 0.5, 60.0), 1e-12);
        Assert.AreEqual(0.5, VisionScheduler.Interval(600.0, 0.05, 0.5, 60.0), 1e-12);
        double last = 0.0;
        for (double d = 0.0; d <= 100.0; d += 0.5)
        {
            double interval = VisionScheduler.Interval(d, 0.05, 0.5, 60.0);
            Assert.That(interval, Is.GreaterThanOrEqualTo(last));
            last = interval;
        }
    }

    [Test]
    public void BadIntervalSettingsStayUsable()
    {
        Assert.AreEqual(0.05, VisionScheduler.Interval(-5.0, 0.05, 0.5, 60.0), 1e-12, "a negative distance counts as 0");
        Assert.AreEqual(0.2, VisionScheduler.Interval(10.0, 0.2, 0.1, 60.0), 1e-12, "far shorter than near: near everywhere");
        Assert.AreEqual(0.5, VisionScheduler.Interval(10.0, 0.05, 0.5, 0.0), 1e-12, "no far distance: far everywhere");
        Assert.AreEqual(0.5, VisionScheduler.Interval(double.NaN, 0.05, 0.5, 60.0), 1e-12);
        Assert.AreEqual(0.0, VisionScheduler.Interval(10.0, double.NaN, double.NaN, 60.0), 1e-12);
    }

    [Test]
    public void EveryDueCharacterIsCheckedOnceAFrameWhenTheBudgetAllows()
    {
        var scheduler = new VisionScheduler();
        var checks = new int[10];
        int spent = scheduler.Run(10, i => i % 2 == 0, i => { checks[i]++; return 1; }, 100);
        Assert.AreEqual(5, spent);
        for (int i = 0; i < 10; i++)
            Assert.AreEqual(i % 2 == 0 ? 1 : 0, checks[i]);
    }

    [Test]
    public void TheBudgetStopsAFrameAndTheNextFrameGoesOnFromThere()
    {
        var scheduler = new VisionScheduler();
        var order = new List<int>();
        int spent = scheduler.Run(10, i => true, i => { order.Add(i); return 3; }, 7);
        Assert.AreEqual(new[] { 0, 1, 2 }, order.ToArray(), "3 + 3 < 7, the third check spends past it and ends the frame");
        Assert.AreEqual(9, spent);
        Assert.AreEqual(3, scheduler.Cursor);
        order.Clear();
        scheduler.Run(10, i => true, i => { order.Add(i); return 3; }, 7);
        Assert.AreEqual(new[] { 3, 4, 5 }, order.ToArray());
    }

    [Test]
    public void NoCharacterWaitsForeverWhateverTheBudget()
    {
        var random = new Random(1234);
        for (int round = 0; round < 200; round++)
        {
            int count = random.Next(1, 60);
            int budget = random.Next(1, 20);
            var scheduler = new VisionScheduler();
            var lastChecked = new int[count];
            for (int i = 0; i < count; i++)
                lastChecked[i] = -1;
            int frames = count * VisionSamples.Count * 3 + 10;
            // Every character is always due and costs up to every point: the worst case.
            int worstWait = 0;
            for (int frame = 0; frame < frames; frame++)
            {
                int f = frame;
                scheduler.Run(count, i => true, i =>
                {
                    worstWait = Math.Max(worstWait, f - lastChecked[i]);
                    lastChecked[i] = f;
                    return random.Next(1, VisionSamples.Count + 1);
                }, budget);
            }
            // A frame checks at least one character, so a full round takes at most count frames.
            Assert.That(worstWait, Is.LessThanOrEqualTo(count + 1), $"count {count}, budget {budget}");
            for (int i = 0; i < count; i++)
                Assert.That(lastChecked[i], Is.GreaterThanOrEqualTo(frames - count - 1), $"character {i} left waiting");
        }
    }

    [Test]
    public void FewerCharactersAndNoneAtAllAreHandled()
    {
        var scheduler = new VisionScheduler();
        scheduler.Run(10, i => true, i => 1, 6);
        Assert.AreEqual(6, scheduler.Cursor);
        var seen = new List<int>();
        scheduler.Run(4, i => true, i => { seen.Add(i); return 1; }, 100);
        Assert.AreEqual(new[] { 0, 1, 2, 3 }, seen.ToArray(), "a cursor past the end starts again at 0");
        Assert.AreEqual(0, scheduler.Run(0, i => true, i => 1, 100));
        Assert.AreEqual(0, scheduler.Cursor);
        seen.Clear();
        scheduler.Run(3, i => true, i => { seen.Add(i); return 5; }, 0);
        Assert.AreEqual(new[] { 0 }, seen.ToArray(), "a budget under 1 still checks one character");
        Assert.AreEqual(0, scheduler.Run(3, null, i => 1, 10));
    }

    // ------------------------------------------------------------------ a walk past a wall

    /// <summary>
    /// A flat map seen from above: the eyes at the origin, a wall from (2, 1) to (2, 10) (x = 2, y from 1 up). A
    /// character 0.4 m wide walks along x = 6 from y = -4 to y = 8: it starts in plain sight, its right shoulder (as
    /// the eyes see it) passes behind the wall's end first, then the rest of it. Checked every 0.05 s, walking 2 m/s,
    /// with half a second of memory.
    /// </summary>
    [Test]
    public void AWalkBehindAWallHidesTheCharacterOnlyAfterItIsFullyBehindAndTheMemoryRunsOut()
    {
        const double radius = 0.4, speed = 2.0, step = 0.05, memory = 0.5;
        var m = new VisionMemory();
        double firstBlockedCentre = double.NaN, lastAnyClear = double.NaN, hiddenAt = double.NaN;
        int lines = 0, checks = 0;
        for (double t = 0.0; t <= 6.0 + 1e-9; t += step)
        {
            double y = -4.0 + speed * t;
            double px = 6.0, py = y;
            // Across the line of sight, normalised (left as the eyes see it).
            double len = Math.Sqrt(px * px + py * py);
            double sx = -py / len, sy = px / len;
            bool clear = VisionSamples.AnyClear(s =>
            {
                double side = VisionSamples.Side(s) * radius;
                return !CrossesWall(0.0, 0.0, px + sx * side, py + sy * side);
            }, ref m.PreferredSample, out int rays);
            lines += rays;
            checks++;
            if (!CrossesWall(0.0, 0.0, px, py))
                Assert.IsTrue(clear, $"t {t:0.00}: the middle is in sight, so it is seen");
            else if (double.IsNaN(firstBlockedCentre))
                firstBlockedCentre = t;
            if (clear)
                lastAnyClear = t;
            if (m.Observe(t, clear, memory) && !m.Shown)
                hiddenAt = t;
        }
        Assert.IsFalse(double.IsNaN(firstBlockedCentre), "the walk goes behind the wall");
        Assert.That(lastAnyClear, Is.GreaterThan(firstBlockedCentre), "a shoulder still shows after the middle is hidden");
        Assert.IsFalse(m.Shown, "hidden at the end, well behind the wall");
        Assert.That(hiddenAt, Is.GreaterThan(lastAnyClear + memory - 1e-9), "kept for the memory time after the last clear line");
        Assert.That(hiddenAt, Is.LessThanOrEqualTo(lastAnyClear + memory + step + 1e-9), "and hidden at the first check after it");
        // In plain sight one line a check; behind the wall all of them: never more than all of them per check.
        Assert.That(lines, Is.LessThanOrEqualTo(checks * VisionSamples.Count));
    }

    /// <summary>Does the segment from (ax, ay) to (bx, by) cross the wall x = 2, 1 ≤ y ≤ 10?</summary>
    private static bool CrossesWall(double ax, double ay, double bx, double by)
    {
        const double wx = 2.0, wy0 = 1.0, wy1 = 10.0;
        if ((ax - wx) * (bx - wx) > 0.0 || ax == bx)
            return false;
        double t = (wx - ax) / (bx - ax);
        double y = ay + (by - ay) * t;
        return y >= wy0 && y <= wy1;
    }
}
#endif
