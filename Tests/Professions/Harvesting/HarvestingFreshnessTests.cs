#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using static HarvestBuild;

namespace HarvestingSystem.Tests
{
    /// <summary>
    /// Edit Mode tests of spoiling in the inventory: the two layouts of a piece's value (plain, and aged for pieces that
    /// spoil), what freshness does to the quality and marks a reader sees, how a pass ages a stack (in step with the time
    /// passed, the same every time, frozen and non-perishable pieces untouched), the rates (temperature, containers, shelf
    /// life, time away) and the treatments (salting, smoking...) that keep a piece. Plain rules: no scene, no assets.
    /// </summary>
    public class HarvestingFreshnessTests
    {
        private HarvestFreshnessRules saved;

        [SetUp]
        public void SetUp()
        {
            saved = HarvestItemCode.Rules;
            HarvestItemCode.Rules = HarvestFreshnessRules.Default;
        }

        [TearDown]
        public void TearDown() => HarvestItemCode.Rules = saved;

        private static HarvestMaterial Cut(float spoil = 45f) =>
            Material("haunch", "Deer haunch", HarvestMaterialKind.Meat, HarvestMethod.Butchering, "cut").Spoils(spoil);

        private const HarvestMarks NonTime = (HarvestMarks)((1 << 18) - 1);

        // ------------------------------------------------------------------ the two layouts
        [Test]
        public void AgedValuesRoundTrip()
        {
            foreach (double q in new[] { 0.0, 0.25, 0.5, 0.83, 1.0 })
            foreach (HarvestMarks marks in new[] { HarvestMarks.None, HarvestMarks.Cut | HarvestMarks.Burned, HarvestMarks.Rough | HarvestMarks.GutShot, NonTime })
            foreach (int level in new[] { 0, 1, 27, 59, 60 })
            {
                int code = HarvestItemCode.EncodeAged(q, marks, level);
                Assert.IsTrue(HarvestItemCode.IsAged(code));
                Assert.Greater(code, 1 << 30, "above every plain value");
                Assert.IsTrue(HarvestItemCode.TryDecodeAged(code, out double fresh, out HarvestMarks back, out int lv));
                Assert.AreEqual(q, fresh, 1.0 / 120 + 1e-9, "quality is kept to a sixtieth");
                Assert.AreEqual(marks, back);
                Assert.AreEqual(level, lv);
                Assert.AreEqual(level, HarvestItemCode.LevelOf(code));
                Assert.AreEqual(level / 60.0, HarvestItemCode.FreshnessOf(code), 1e-12);
            }
        }

        [Test]
        public void TheLargestAgedValueFitsAnInt()
        {
            int top = HarvestItemCode.EncodeAged(1.0, NonTime, 60);
            Assert.Greater(top, 1 << 30);
            Assert.Less(top, int.MaxValue - 1000);
            Assert.IsTrue(HarvestItemCode.TryDecodeAged(top, out _, out HarvestMarks marks, out int level));
            Assert.AreEqual(NonTime, marks);
            Assert.AreEqual(60, level);
        }

        [Test]
        public void TimeMarksAreNeverStoredInAnAgedValue()
        {
            int code = HarvestItemCode.EncodeAged(0.7, HarvestMarks.Cut | HarvestMarks.Spoiling | HarvestMarks.Spoiled, 60);
            HarvestItemCode.TryDecodeAged(code, out _, out HarvestMarks stored, out _);
            Assert.AreEqual(HarvestMarks.Cut, stored);
        }

        [Test]
        public void PlainValuesAreUnchangedByTheNewLayout()
        {
            foreach (double q in new[] { 0.0, 0.333, 0.6, 1.0 })
            {
                int code = HarvestItemCode.Encode(q, HarvestMarks.Spoiling | HarvestMarks.Torn);
                Assert.IsFalse(HarvestItemCode.IsAged(code));
                Assert.IsTrue(HarvestItemCode.TryDecode(code, out double back, out HarvestMarks marks));
                Assert.AreEqual(q, back, 0.0006);
                Assert.AreEqual(HarvestMarks.Spoiling | HarvestMarks.Torn, marks, "a plain value keeps the time marks it was given");
                Assert.AreEqual(1.0, HarvestItemCode.FreshnessOf(code), "a plain piece reads as fresh");
                Assert.AreEqual(-1, HarvestItemCode.LevelOf(code));
            }
            Assert.IsFalse(HarvestItemCode.IsAged(0));
            Assert.IsFalse(HarvestItemCode.IsAged(1));
            Assert.AreEqual(1.0, HarvestItemCode.FreshnessOf(0));
        }

        [Test]
        public void NumbersThatAreNotAgedValuesAreNotPieces()
        {
            // quality 61..63 and freshness 61..63 do not exist
            foreach (int bad in new[] { (1 << 30) | 61, (1 << 30) | 63, (1 << 30) | (61 << 24), (1 << 30) | (63 << 24) })
            {
                int code = 2 + bad;
                Assert.IsFalse(HarvestItemCode.TryDecode(code, out double q, out _), $"{bad:x}");
                Assert.AreEqual(HarvestItemCode.UnknownQuality, q);
                Assert.IsFalse(HarvestItemCode.TryDecodeAged(code, out _, out _, out _));
            }
            Assert.IsFalse(HarvestItemCode.TryDecodeAged(HarvestItemCode.Encode(0.5, HarvestMarks.None), out _, out _, out _), "a plain value is not aged");
        }

        // ------------------------------------------------------------------ what a reader sees
        [Test]
        public void FreshnessTakesItsShareOfTheQuality()
        {
            double w = 0.75;
            foreach (int level in new[] { 60, 45, 27, 20, 10, 3, 0 })
            {
                int code = HarvestItemCode.EncodeAged(0.8, HarvestMarks.None, level);
                Assert.IsTrue(HarvestItemCode.TryDecode(code, out double q, out HarvestMarks marks));
                double f = level / 60.0;
                Assert.AreEqual(Math.Round(0.8 * 60) / 60 * (1 - w * (1 - f)), q, 1e-9, $"level {level}");
                Assert.AreEqual(q, HarvestItemCode.QualityOf(code), 1e-12);
                bool spoiling = f < 0.45, spoiled = f <= 0.05;
                Assert.AreEqual(spoiled, (marks & HarvestMarks.Spoiled) != 0, $"spoiled at level {level}");
                Assert.AreEqual(spoiling && !spoiled, (marks & HarvestMarks.Spoiling) != 0 && (marks & HarvestMarks.Spoiled) == 0, $"turning at level {level}");
            }
        }

        [Test]
        public void TheRulesDecideWhatReadersSee()
        {
            int code = HarvestItemCode.EncodeAged(1.0, HarvestMarks.None, 30);
            HarvestItemCode.Rules = new HarvestFreshnessRules { weight = 0, spoilingBelow = 0.45, spoiledAtOrBelow = 0.05 };
            HarvestItemCode.TryDecode(code, out double q, out _);
            Assert.AreEqual(1.0, q, 1e-9, "weight 0: freshness does not touch the quality");
            HarvestItemCode.Rules = new HarvestFreshnessRules { weight = 1, spoilingBelow = 0.9, spoiledAtOrBelow = 0.1 };
            HarvestItemCode.TryDecode(code, out q, out HarvestMarks marks);
            Assert.AreEqual(0.5, q, 1e-9, "weight 1: quality × freshness");
            Assert.AreEqual(HarvestMarks.Spoiling, marks, "the thresholds are the rules'");
        }

        [Test]
        public void SettingsDefaultsGiveTheBuiltInRules()
        {
            HarvestFreshnessRules r = HarvestSettings.Defaults().FreshnessRules();
            HarvestFreshnessRules d = HarvestFreshnessRules.Default;
            Assert.AreEqual(d.weight, r.weight, 1e-6);
            Assert.AreEqual(d.spoilingBelow, r.spoilingBelow, 1e-6);
            Assert.AreEqual(d.spoiledAtOrBelow, r.spoiledAtOrBelow, 1e-6);
        }

        [Test]
        public void TheInventoryMarksAgreeWithTheCarcassMarksAtEveryLevel()
        {
            HarvestSettings s = HarvestSettings.Defaults();
            HarvestItemCode.Rules = s.FreshnessRules();
            HarvestAnatomyData a = HarvestDefaults.Anatomy("deer");
            HarvestMaterial m = a.materials.First(x => x.spoilMinutes > 0f && x.kind == HarvestMaterialKind.Meat);
            HarvestCarcass c = HarvestCarcass.From(a, HarvestCondition.Create(a, 3));
            for (int level = 0; level <= 60; level++)
            {
                double f = level / 60.0;
                // exactly on a threshold the carcass's continuous freshness may land one rounding step either side of it; the
                // bag's level is a whole number and is not subject to that, so those levels are not compared
                if (Math.Abs(f - s.spoilingBelow) < 1e-9 || Math.Abs(f - HarvestItemCode.Rules.spoiledAtOrBelow) < 1e-9)
                    continue;
                c.clock = c.meatClock = (1 - f) * m.spoilMinutes;
                Assert.AreEqual(f, c.Freshness(m), 1e-9);
                HarvestMarks onCarcass = c.TimeMarks(s, m);
                HarvestItemCode.TryDecode(HarvestItemCode.EncodeAged(1, HarvestMarks.None, level), out _, out HarvestMarks inBag);
                Assert.AreEqual(onCarcass, inBag, $"level {level}: a piece is called the same on the carcass and in the bag");
            }
        }

        // ------------------------------------------------------------------ plain to aged
        [Test]
        public void APlainPieceBecomesAnAgedOneThatLooksTheSame()
        {
            int fine = HarvestItemCode.Encode(0.7, HarvestMarks.Cut | HarvestMarks.Burned);
            int aged = HarvestItemCode.ToAged(fine);
            Assert.IsTrue(HarvestItemCode.IsAged(aged));
            HarvestItemCode.TryDecode(aged, out double q, out HarvestMarks marks);
            Assert.AreEqual(0.7, q, 1.0 / 120 + 1e-9);
            Assert.AreEqual(HarvestMarks.Cut | HarvestMarks.Burned, marks);
            Assert.AreEqual(60, HarvestItemCode.LevelOf(aged), "no time marks: fresh");

            int turning = HarvestItemCode.ToAged(HarvestItemCode.Encode(0.5, HarvestMarks.Spoiling));
            HarvestItemCode.TryDecode(turning, out _, out marks);
            Assert.AreEqual(HarvestMarks.Spoiling, marks, "it still reads as starting to turn");

            int bad = HarvestItemCode.ToAged(HarvestItemCode.Encode(0.5, HarvestMarks.Spoiled | HarvestMarks.Spoiling));
            HarvestItemCode.TryDecode(bad, out _, out marks);
            Assert.AreEqual(HarvestMarks.Spoiled, marks & HarvestMarks.Spoiled, "and a spoiled one stays spoiled");

            Assert.AreEqual(aged, HarvestItemCode.ToAged(aged), "an aged value is returned as it is");
        }

        [Test]
        public void NoValueBecomesAFreshPieceOfUnknownQuality()
        {
            foreach (int none in new[] { 0, 1 })
            {
                int aged = HarvestItemCode.ToAged(none);
                Assert.IsTrue(HarvestItemCode.IsAged(aged));
                Assert.AreEqual(60, HarvestItemCode.LevelOf(aged));
                Assert.AreEqual(HarvestItemCode.UnknownQuality, HarvestItemCode.QualityOf(aged), 1.0 / 120 + 1e-9);
            }
        }

        [Test]
        public void WithLevelChangesOnlyTheFreshness()
        {
            int code = HarvestItemCode.EncodeAged(0.6, HarvestMarks.Torn, 50);
            int older = HarvestItemCode.WithLevel(code, 12);
            HarvestItemCode.TryDecodeAged(code, out double q0, out HarvestMarks m0, out _);
            HarvestItemCode.TryDecodeAged(older, out double q1, out HarvestMarks m1, out int level);
            Assert.AreEqual(12, level);
            Assert.AreEqual(q0, q1);
            Assert.AreEqual(m0, m1);
            Assert.AreEqual(60, HarvestItemCode.LevelOf(HarvestItemCode.WithLevel(HarvestItemCode.Encode(0.5, HarvestMarks.None), 60)), "a plain value is aged first");
            Assert.AreEqual(0, HarvestItemCode.LevelOf(HarvestItemCode.WithLevel(code, -5)));
            Assert.AreEqual(60, HarvestItemCode.LevelOf(HarvestItemCode.WithLevel(code, 99)));
        }

        [Test]
        public void AStackIsDescribedByHowItsPiecesKeep()
        {
            var codes = new List<int>
            {
                HarvestItemCode.EncodeAged(0.9, HarvestMarks.None, 60), HarvestItemCode.EncodeAged(0.9, HarvestMarks.None, 40),
                HarvestItemCode.EncodeAged(0.9, HarvestMarks.None, 20), HarvestItemCode.EncodeAged(0.9, HarvestMarks.None, 2),
                HarvestItemCode.Encode(0.5, HarvestMarks.None),
            };
            Assert.AreEqual("3 fresh, 1 starting to turn, 1 spoiled", HarvestItemCode.FreshnessSummary(codes));
            Assert.AreEqual("", HarvestItemCode.FreshnessSummary(new List<int>()));
            Assert.AreEqual("", HarvestItemCode.FreshnessSummary(null));
        }

        // ------------------------------------------------------------------ the rates
        [Test]
        public void TimePassesFasterInTheWarmAndStopsInTheFrost()
        {
            HarvestSettings s = HarvestSettings.Defaults();
            Assert.AreEqual(10.0, HarvestFreshness.EffectiveMinutes(s, 10, 20f, 1), 1e-9);
            Assert.AreEqual(20.0, HarvestFreshness.EffectiveMinutes(s, 10, 30f, 1), 1e-9, "twice as fast ten degrees up");
            Assert.AreEqual(5.0, HarvestFreshness.EffectiveMinutes(s, 10, 10f, 1), 1e-9, "half as fast ten degrees down");
            Assert.AreEqual(0.0, HarvestFreshness.EffectiveMinutes(s, 10, 0f, 1), "frozen");
            Assert.AreEqual(0.0, HarvestFreshness.EffectiveMinutes(s, 10, -12f, 1));
            Assert.AreEqual(2.0, HarvestFreshness.EffectiveMinutes(s, 10, 20f, 0.2), 1e-9, "a cold cellar");
            Assert.AreEqual(0.0, HarvestFreshness.EffectiveMinutes(s, 10, 35f, 0), "a freezer");
            Assert.AreEqual(0.0, HarvestFreshness.EffectiveMinutes(s, -3, 20f, 1));
            Assert.AreEqual(10.0, HarvestFreshness.EffectiveMinutes(null, 10, 20f, 1), 1e-9, "no settings: the built-in rules");
        }

        [Test]
        public void ShelfLifeIsTheMaterialsTimesTheScaleTimesTheTreatment()
        {
            HarvestSettings s = HarvestSettings.Defaults();
            HarvestMaterial m = Cut(45f);
            Assert.AreEqual(45.0 * 3, HarvestFreshness.LifeMinutes(s, m, null), 1e-9);
            Assert.AreEqual(45.0 * 3 * 10, HarvestFreshness.LifeMinutes(s, m, s.Treatment("salted")), 1e-9);
            s.inventoryShelfLifeScale = 1f;
            Assert.AreEqual(45.0, HarvestFreshness.LifeMinutes(s, m, null), 1e-9, "scale 1 = the carcass's own clock");
            Assert.AreEqual(45.0, HarvestFreshness.LifeMinutes(null, m, null), 1e-9);
            Assert.AreEqual(0.0, HarvestFreshness.LifeMinutes(s, Cut(0f), null), "it never spoils");
            Assert.AreEqual(0.0, HarvestFreshness.LifeMinutes(s, null, null));
            Assert.AreEqual(45.0, HarvestFreshness.LifeMinutes(s, m, new HarvestTreatment { shelfLife = 0.2f }), 1e-9, "a treatment never shortens it");
        }

        [Test]
        public void TimeAwayCountsByTheSettingsShareAndCap()
        {
            HarvestSettings s = HarvestSettings.Defaults();
            Assert.AreEqual(60.0, HarvestFreshness.OfflineMinutes(s, 2 * 3600), 1e-9, "two hours away at half: an hour");
            Assert.AreEqual(72 * 60 * 0.5, HarvestFreshness.OfflineMinutes(s, 100 * 3600.0), 1e-9, "capped at 72 hours");
            Assert.AreEqual(0.0, HarvestFreshness.OfflineMinutes(s, -5));
            s.offlineSpoilShare = 0f;
            Assert.AreEqual(0.0, HarvestFreshness.OfflineMinutes(s, 3600), "nothing spoils while away");
            s.offlineSpoilShare = 1f;
            s.offlineSpoilMaxHours = 0f;
            Assert.AreEqual(0.0, HarvestFreshness.OfflineMinutes(s, 3600));
            Assert.AreEqual(0.0, HarvestFreshness.OfflineMinutes(null, 3600));
        }

        [Test]
        public void MinutesUntilAPieceTurns()
        {
            Assert.AreEqual(55.0, HarvestFreshness.MinutesUntilTurning(60, 100), 1e-9);
            Assert.AreEqual(27.5, HarvestFreshness.MinutesUntilTurning(60, 100, 2), 1e-9);
            Assert.AreEqual(0.0, HarvestFreshness.MinutesUntilTurning(20, 100), "already turning");
            Assert.IsTrue(double.IsPositiveInfinity(HarvestFreshness.MinutesUntilTurning(60, 0)));
            Assert.IsTrue(double.IsPositiveInfinity(HarvestFreshness.MinutesUntilTurning(60, 100, 0)));
        }

        [Test]
        public void PassesOnAGridAreConsecutive()
        {
            const long start = 1_699_999_980;       // a multiple of 30 seconds: the first moment of a pass
            Assert.AreEqual(HarvestFreshness.PassIndex(start, 30) + 1, HarvestFreshness.PassIndex(start + 30, 30));
            Assert.AreEqual(HarvestFreshness.PassIndex(start, 30), HarvestFreshness.PassIndex(start + 29.9, 30), "still the same pass just before the next");
            Assert.AreEqual(HarvestFreshness.PassIndex(start, 30) + 1, HarvestFreshness.PassIndex(start + 30.0, 30));
            Assert.AreEqual(0L, HarvestFreshness.PassIndex(123, 0));
        }

        // ------------------------------------------------------------------ aging a stack
        private static List<int> Stack(int n, int level = 60, double qualityStep = 0.0173)
        {
            var l = new List<int>();
            for (int i = 0; i < n; i++)
                l.Add(HarvestItemCode.EncodeAged(0.3 + (i * qualityStep) % 0.7, (HarvestMarks)(i % 3), level));
            return l;
        }

        [Test]
        public void AgingIsTheSameEveryTime()
        {
            List<int> a = Stack(25), b = Stack(25);
            for (int pass = 100; pass < 140; pass++)
            {
                HarvestFreshness.Age(a, 100, 0.4, pass, 7);
                HarvestFreshness.Age(b, 100, 0.4, pass, 7);
            }
            CollectionAssert.AreEqual(a, b);
        }

        [Test]
        public void NothingChangesWhenTimeStopsOrThePieceNeverSpoils()
        {
            var plain = new List<int> { 0, HarvestItemCode.Encode(0.5, HarvestMarks.Cut) };
            List<int> before = plain.ToList();
            Assert.AreEqual(0, HarvestFreshness.Age(plain, 100, 0, 5).changed, "frozen");
            Assert.AreEqual(0, HarvestFreshness.Age(plain, 0, 50, 5).changed, "never spoils");
            Assert.AreEqual(0, HarvestFreshness.Age(plain, 100, -3, 5).changed);
            Assert.AreEqual(0, HarvestFreshness.Age(plain, 100, double.NaN, 5).changed);
            Assert.AreEqual(0, HarvestFreshness.Age(plain, 100, double.PositiveInfinity, 5).changed);
            Assert.AreEqual(0, HarvestFreshness.Age(null, 100, 5, 5).pieces);
            CollectionAssert.AreEqual(before, plain, "not even made aged values");
        }

        [Test]
        public void APassCostsLevelsInStepWithTheTimePassed()
        {
            // 100 minutes of life, a pass every half minute at the carcass's own rate: 100 passes are half the life = 30 levels.
            // Pieces of every quality (and so every offset) stay within a level or two of that: a dither that follows the time.
            var stack = Stack(60);
            int worst = 0;
            for (int pass = 5000; pass < 5100; pass++)
                HarvestFreshness.Age(stack, 100, 0.5, pass, 11);
            foreach (int c in stack)
                worst = Math.Max(worst, Math.Abs(HarvestItemCode.LevelOf(c) - 30));
            Assert.LessOrEqual(worst, 2, "the level after half the life");
            Assert.AreEqual(30.0, stack.Average(c => (double)HarvestItemCode.LevelOf(c)), 0.6, "and on average exactly");
        }

        [Test]
        public void ManyShortPassesCostAsMuchAsOneLongOne()
        {
            var many = Stack(40);
            var one = Stack(40);
            for (int pass = 0; pass < 240; pass++)
                HarvestFreshness.Age(many, 480, 0.5, 900 + pass, 3);          // 120 minutes in half-minute passes
            HarvestFreshness.Age(one, 480, 120.0, 1200, 3);                      // the same 120 minutes at once: 15 levels exactly
            foreach (int c in one)
                Assert.AreEqual(45, HarvestItemCode.LevelOf(c));
            foreach (int c in many)
                Assert.AreEqual(45, HarvestItemCode.LevelOf(c), 2, "within two levels");
            Assert.AreEqual(45.0, many.Average(c => (double)HarvestItemCode.LevelOf(c)), 0.5);
        }

        [Test]
        public void ASlowMaterialLosesLevelsAtItsOwnPaceToo()
        {
            // 3 days of life, an hour of time in half-minute passes: 120 passes cost 60/72 of a level each hour... 0.83 levels
            var stack = Stack(80);
            for (int pass = 0; pass < 120; pass++)
                HarvestFreshness.Age(stack, 3 * 24 * 60, 0.5, 40_000 + pass, 5);
            double mean = stack.Average(c => (double)(60 - HarvestItemCode.LevelOf(c)));
            Assert.AreEqual(60.0 / 72.0, mean, 0.15, "an hour of a three day life");
            Assert.LessOrEqual(stack.Max(c => 60 - HarvestItemCode.LevelOf(c)), 2);
        }

        [Test]
        public void IdenticalPiecesAgeTogether()
        {
            var stack = Enumerable.Repeat(HarvestItemCode.EncodeAged(0.8, HarvestMarks.Cut, 60), 12).ToList();
            for (int pass = 0; pass < 57; pass++)
                HarvestFreshness.Age(stack, 100, 0.37, 77 + pass, 9);
            Assert.AreEqual(1, stack.Distinct().Count(), "a stack of pieces harvested together turns together");
        }

        [Test]
        public void AOneOffLongTimeCostsTheWholeLevels()
        {
            var a = new List<int> { HarvestItemCode.EncodeAged(0.5, HarvestMarks.None, 60) };
            HarvestFreshness.Age(a, 200, 100.0, 1);          // half the life: 30 levels exactly
            Assert.AreEqual(30, HarvestItemCode.LevelOf(a[0]));
            HarvestFreshness.Age(a, 200, 40.0, 2);           // a fifth: 12 more
            Assert.AreEqual(18, HarvestItemCode.LevelOf(a[0]));
        }

        [Test]
        public void ASpoiledPieceStaysAtTheBottom()
        {
            var a = new List<int> { HarvestItemCode.EncodeAged(0.5, HarvestMarks.None, 5) };
            HarvestAgeResult r = HarvestFreshness.Age(a, 100, 1e9, 1);
            Assert.AreEqual(0, HarvestItemCode.LevelOf(a[0]));
            Assert.AreEqual(1, r.newlySpoiled);
            r = HarvestFreshness.Age(a, 100, 1e9, 2);
            Assert.AreEqual(0, r.changed);
            Assert.AreEqual(0, r.newlySpoiled);
            HarvestItemCode.TryDecode(a[0], out _, out HarvestMarks marks);
            Assert.AreNotEqual(HarvestMarks.None, marks & HarvestMarks.Spoiled);
        }

        [Test]
        public void APassCountsWhatBeganToTurnAndWhatSpoiled()
        {
            var a = new List<int>
            {
                HarvestItemCode.EncodeAged(0.5, HarvestMarks.None, 28),   // fresh, will begin to turn
                HarvestItemCode.EncodeAged(0.5, HarvestMarks.None, 5),    // turning, will spoil (3 sixtieths = 0.05 = spoiled)
                HarvestItemCode.EncodeAged(0.5, HarvestMarks.None, 60),   // stays fresh
            };
            HarvestAgeResult r = HarvestFreshness.Age(a, 600, 20.0, 1, 0);  // 2 levels
            Assert.AreEqual(3, r.pieces);
            Assert.AreEqual(3, r.changed, "every piece lost its two levels");
            Assert.AreEqual(1, r.newlyTurning);
            Assert.AreEqual(1, r.newlySpoiled);
            Assert.AreEqual(0, r.upgraded);
        }

        [Test]
        public void PlainPiecesBecomeAgedOnTheFirstPass()
        {
            var a = new List<int> { 0, HarvestItemCode.Encode(0.5, HarvestMarks.None), HarvestItemCode.Encode(0.9, HarvestMarks.Cut) };
            HarvestAgeResult r = HarvestFreshness.Age(a, 100, 0.01, 1);
            Assert.AreEqual(3, r.upgraded);
            Assert.IsTrue(a.All(HarvestItemCode.IsAged));
            Assert.AreEqual(0, HarvestFreshness.Age(a, 100, 0.01, 2).upgraded);
        }

        [Test]
        public void DifferentMaterialsMakeDifferentOffsets()
        {
            var a = Stack(50);
            var b = Stack(50);
            HarvestFreshness.Age(a, 100, 0.8, 1, HarvestFreshness.SaltOf("deer/haunch"));
            HarvestFreshness.Age(b, 100, 0.8, 1, HarvestFreshness.SaltOf("bear/liver"));
            CollectionAssert.AreNotEqual(a, b, "the same stack ages a little differently for another material");
            Assert.AreEqual(HarvestFreshness.SaltOf("deer/haunch"), HarvestFreshness.SaltOf("deer/haunch"));
            Assert.AreNotEqual(HarvestFreshness.SaltOf("deer/haunch"), HarvestFreshness.SaltOf("deer/liver"));
        }

        [Test]
        public void AgingNeverTouchesQualityMarksOrOtherPieces()
        {
            var a = new List<int> { HarvestItemCode.EncodeAged(0.64, HarvestMarks.Torn | HarvestMarks.Nicked, 60) };
            for (int pass = 0; pass < 50; pass++)
                HarvestFreshness.Age(a, 60, 1.0, pass);
            HarvestItemCode.TryDecodeAged(a[0], out double q, out HarvestMarks marks, out _);
            Assert.AreEqual(Math.Round(0.64 * 60) / 60, q, 1e-9);
            Assert.AreEqual(HarvestMarks.Torn | HarvestMarks.Nicked, marks);
        }

        // ------------------------------------------------------------------ treatments
        [Test]
        public void BuiltInTreatmentsAreSane()
        {
            List<HarvestTreatment> all = HarvestPreservation.Defaults();
            Assert.GreaterOrEqual(all.Count, 6);
            Assert.AreEqual(all.Count, all.Select(t => t.id).Distinct().Count());
            foreach (HarvestTreatment t in all)
            {
                Assert.AreEqual(t.id.ToLowerInvariant(), t.id);
                Assert.IsFalse(t.id.Contains(HarvestPreservation.IdSeparator.ToString()), "the id is part of an item id");
                Assert.IsFalse(t.id.Contains("/"));
                Assert.IsNotEmpty(t.displayName);
                Assert.GreaterOrEqual(t.shelfLife, 1f, t.id);
                Assert.Greater(t.quality, 0f, t.id);
                Assert.Greater(t.value, 0f, t.id);
                Assert.Greater(t.weight, 0f, t.id);
                Assert.IsNotEmpty(t.kinds, t.id);
                Assert.IsNotNull(HarvestPreservation.Builtin(t.id));
                Assert.IsFalse(t.kinds.Any(k => k == HarvestMaterialKind.Bone || k == HarvestMaterialKind.Horn || k == HarvestMaterialKind.Claw), $"{t.id} does not list what never spoils");
            }
            Assert.IsNull(HarvestPreservation.Builtin("nonsense"));
            Assert.IsNull(HarvestPreservation.Builtin(""));
        }

        [Test]
        public void SettingsFindTreatmentsAndFallBackToTheBuiltInOnes()
        {
            HarvestSettings s = HarvestSettings.Defaults();
            Assert.IsNotNull(s.Treatment("salted"));
            Assert.IsNotNull(s.Treatment(" SMOKED "));
            Assert.IsNull(s.Treatment("nonsense"));
            Assert.IsNull(s.Treatment(null));
            var old = new HarvestSettings(); // as an asset made before treatments existed: an empty list
            Assert.IsEmpty(old.treatments);
            Assert.IsNotNull(old.Treatment("salted"), "falls back to the built-in");
            Assert.AreEqual(HarvestPreservation.Defaults().Count, old.AddMissingTreatments());
            Assert.AreEqual(0, old.AddMissingTreatments());
            s.Treatment("salted").shelfLife = 99f;
            Assert.AreEqual(99f, s.Treatment("salted").shelfLife, "the settings' own list wins");
            Assert.AreEqual(10f, HarvestPreservation.Builtin("salted").shelfLife, "and does not change the built-in one");
        }

        [Test]
        public void ATreatmentWorksOnWhatItSaysAndOnlyOnPiecesThatCanBeSaved()
        {
            HarvestTreatment salted = HarvestPreservation.Builtin("salted");
            HarvestMaterial meat = Cut();
            int fresh = HarvestItemCode.EncodeAged(0.8, HarvestMarks.None, 60);
            Assert.IsTrue(HarvestPreservation.CanTreat(salted, meat, fresh, out string why), why);
            Assert.IsTrue(HarvestPreservation.CanTreat(salted, meat, HarvestItemCode.Encode(0.5, HarvestMarks.None), out why), "a plain piece reads as fresh");

            Assert.IsFalse(HarvestPreservation.CanTreat(salted, meat, HarvestItemCode.EncodeAged(0.8, HarvestMarks.None, 2), out why));
            StringAssert.Contains("spoiled", why);
            Assert.IsFalse(HarvestPreservation.CanTreat(salted, meat, HarvestItemCode.EncodeAged(0.8, HarvestMarks.None, 20), out why));
            StringAssert.Contains("too far gone", why);

            HarvestMaterial bone = Material("femur", "Femur", HarvestMaterialKind.Bone, HarvestMethod.Bones, "longbone");
            Assert.IsFalse(HarvestPreservation.CanTreat(salted, bone, fresh, out why));
            StringAssert.Contains("does not spoil", why);

            HarvestMaterial claw = Material("claws", "Claws", HarvestMaterialKind.Claw, HarvestMethod.Trophies, "claw").Spoils(30f);
            Assert.IsFalse(HarvestPreservation.CanTreat(salted, claw, fresh, out why), "a kind the method does not list");
            StringAssert.Contains("does not work", why);

            Assert.IsFalse(HarvestPreservation.CanTreat(null, meat, fresh, out _));
            Assert.IsFalse(HarvestPreservation.CanTreat(salted, null, fresh, out _));
        }

        [Test]
        public void TreatingAPieceKeepsItsFreshnessAndCostsItsQuality()
        {
            HarvestTreatment salted = HarvestPreservation.Builtin("salted");
            int code = HarvestItemCode.EncodeAged(0.8, HarvestMarks.Cut, 40);
            int kept = HarvestPreservation.Treat(salted, code);
            HarvestItemCode.TryDecodeAged(kept, out double q, out HarvestMarks marks, out int level);
            Assert.AreEqual(40, level, "as fresh as it was");
            Assert.AreEqual(Math.Round(0.8 * 60) / 60 * salted.quality, q, 1.0 / 120 + 1e-9);
            Assert.AreEqual(HarvestMarks.Cut, marks);
            Assert.IsTrue(HarvestItemCode.IsAged(HarvestPreservation.Treat(salted, HarvestItemCode.Encode(0.7, HarvestMarks.None))), "a plain piece is made aged");
            Assert.IsTrue(HarvestItemCode.IsAged(HarvestPreservation.Treat(null, code)));
        }

        [Test]
        public void AKeptPieceSpoilsInProportionSlowerThanAFreshOne()
        {
            HarvestSettings s = HarvestSettings.Defaults();
            HarvestMaterial meat = Cut(45f);
            foreach (string id in new[] { "salted", "smoked", "dried", "cooked" })
            {
                HarvestTreatment t = s.Treatment(id);
                double freshLife = HarvestFreshness.LifeMinutes(s, meat, null);
                double keptLife = HarvestFreshness.LifeMinutes(s, meat, t);
                int freshMinutes = MinutesToTurn(freshLife), keptMinutes = MinutesToTurn(keptLife);
                Assert.AreEqual(t.shelfLife, keptMinutes / (double)freshMinutes, t.shelfLife * 0.06, $"{id}: its shelf life times as long to start turning");
            }
        }

        // Real minutes at 20 °C, a pass every half minute, until a fresh piece starts to turn.
        private static int MinutesToTurn(double lifeMinutes)
        {
            var piece = new List<int> { HarvestItemCode.EncodeAged(0.7, HarvestMarks.None, 60) };
            int passes = 0;
            while (HarvestItemCode.Rules.TimeMarks(HarvestItemCode.FreshnessOf(piece[0])) == HarvestMarks.None && passes < 2_000_000)
            {
                HarvestFreshness.Age(piece, lifeMinutes, 0.5, 100_000 + passes, 1);
                passes++;
            }
            return (int)Math.Round(passes * 0.5);
        }

        [Test]
        public void TreatmentIdsInItemIds()
        {
            Assert.AreEqual("harvest:deer/haunch~salted", HarvestPreservation.TreatedId("harvest:deer/haunch", "salted"));
            Assert.AreEqual("harvest:deer/haunch", HarvestPreservation.TreatedId("harvest:deer/haunch", ""));
            Assert.AreEqual("harvest:deer/haunch", HarvestPreservation.TreatedId("harvest:deer/haunch", null));
            Assert.AreEqual("deer/haunch", HarvestPreservation.SplitTreatment("deer/haunch~salted", out string t));
            Assert.AreEqual("salted", t);
            Assert.AreEqual("deer/haunch", HarvestPreservation.SplitTreatment("deer/haunch", out t));
            Assert.AreEqual("", t);
            Assert.IsNull(HarvestPreservation.SplitTreatment(null, out t));
            Assert.AreEqual("a/b", HarvestPreservation.SplitTreatment("a/b~", out t));
            Assert.AreEqual("", t);
            Assert.AreEqual("a/b", HarvestPreservation.SplitTreatment("a/b~x~y", out t), "only the first separator splits");
            Assert.AreEqual("x~y", t);
        }

        // ------------------------------------------------------------------ harvested pieces enter the inventory aged
        [Test]
        public void AHarvestedPieceKeepsItsQualityAndItsFreshness()
        {
            foreach (double freshness in new[] { 1.0, 0.8, 0.5, 0.3, 0.1, 0.0 })
                foreach (double baked in new[] { 0.9, 0.55, 0.2 })
                {
                    int level = (int)Math.Round(freshness * 60);
                    double factor = HarvestItemCode.Rules.FreshFactor(level / 60.0);
                    int code = HarvestFreshness.CodeForHarvested(baked, HarvestMarks.Cut | HarvestMarks.Spoiling, freshness);
                    Assert.IsTrue(HarvestItemCode.IsAged(code));
                    Assert.AreEqual(level, HarvestItemCode.LevelOf(code), $"freshness {freshness}");
                    Assert.IsTrue(HarvestItemCode.TryDecode(code, out double q, out HarvestMarks marks));
                    // what the harvest worked out is what a reader sees (a quality that freshness alone puts out of reach is held at the most it allows)
                    Assert.AreEqual(Math.Min(baked, factor), q, 0.012, $"freshness {freshness}, baked {baked}");
                    Assert.AreEqual(HarvestMarks.Cut, marks & ~(HarvestMarks.Spoiling | HarvestMarks.Spoiled) & NonTime, "the other marks are kept");
                    Assert.AreEqual(HarvestItemCode.Rules.TimeMarks(level / 60.0), marks & (HarvestMarks.Spoiling | HarvestMarks.Spoiled), "the time marks follow the freshness");
                }
        }

        [Test]
        public void AHarvestedPieceOfAnAlmostSpoiledCarcassIsNotDividedByNothing()
        {
            HarvestItemCode.Rules = new HarvestFreshnessRules { weight = 1.0, spoilingBelow = 0.45, spoiledAtOrBelow = 0.05 };
            int code = HarvestFreshness.CodeForHarvested(0.4, HarvestMarks.None, 0.0);
            Assert.IsTrue(HarvestItemCode.IsAged(code));
            Assert.AreEqual(0, HarvestItemCode.LevelOf(code));
            Assert.IsTrue(HarvestItemCode.TryDecode(code, out double q, out _));
            Assert.AreEqual(0.0, q, 1e-9, "with all of its quality tied to freshness, nothing is left of a spoiled piece");
        }

        [Test]
        public void PiecesWithoutAValueGetAFreshOneAtTheBottomOfTheStack()
        {
            int next = HarvestItemCode.EncodeAged(0.9, HarvestMarks.Cut, 40);
            var codes = new List<int> { next };
            Assert.AreEqual(2, HarvestFreshness.Pad(codes, 3));
            Assert.AreEqual(3, codes.Count);
            Assert.AreEqual(next, codes[2], "the piece used next stays last");
            for (int i = 0; i < 2; i++)
            {
                Assert.IsTrue(HarvestItemCode.IsAged(codes[i]));
                Assert.AreEqual(60, HarvestItemCode.LevelOf(codes[i]), "fresh");
                Assert.AreEqual(HarvestItemCode.UnknownQuality, HarvestItemCode.QualityOf(codes[i]), 1.0 / 120 + 1e-9);
            }
            Assert.AreEqual(0, HarvestFreshness.Pad(codes, 3), "nothing missing");
            Assert.AreEqual(0, HarvestFreshness.Pad(codes, 1), "a list longer than the stack is left alone");
            Assert.AreEqual(0, HarvestFreshness.Pad(null, 5));
            var empty = new List<int>();
            Assert.AreEqual(4, HarvestFreshness.Pad(empty, 4));
            Assert.AreEqual(4, empty.Count);
        }

        // ------------------------------------------------------------------ what a preserving storage does in a pass
        [Test]
        public void AStationTreatsAboutABatchEveryRun()
        {
            double carry = 0;
            int done = 0;
            for (int pass = 0; pass < 40; pass++)   // 20 minutes in passes of half a minute
                done += HarvestPreservation.PiecesToTreat(ref carry, 1000, 0.5, 20.0, 6);
            Assert.AreEqual(6, done, 1, "a run of 20 minutes treats its batch of 6");
            for (int pass = 0; pass < 40; pass++)
                done += HarvestPreservation.PiecesToTreat(ref carry, 1000, 0.5, 20.0, 6);
            Assert.AreEqual(12, done, 1, "and the next run another batch");
        }

        [Test]
        public void TheSameWorkIsDoneWhateverTheLengthOfThePasses()
        {
            foreach (double pass in new[] { 0.25, 0.5, 2.0, 7.0, 20.0 })
            {
                double carry = 0;
                int done = 0;
                for (double t = 0; t < 60.0 - 1e-9; t += pass)
                    done += HarvestPreservation.PiecesToTreat(ref carry, 1000, pass, 20.0, 5);
                Assert.AreEqual(15, done, 1, $"passes of {pass} minutes: three runs of 5 in an hour");
            }
        }

        [Test]
        public void AStationDoesNotSaveUpTimeItSpentWithNothingToTreat()
        {
            double carry = 0;
            for (int pass = 0; pass < 200; pass++)
                Assert.AreEqual(0, HarvestPreservation.PiecesToTreat(ref carry, 0, 0.5, 20.0, 6));
            Assert.AreEqual(0.0, carry);
            int first = HarvestPreservation.PiecesToTreat(ref carry, 50, 0.5, 20.0, 6);
            Assert.AreEqual(0, first, "the first half minute of a new run does not finish a piece");
        }

        [Test]
        public void AStationThatSatIdleDoesNotCatchUpMoreThanOneRun()
        {
            double carry = 0;
            Assert.AreEqual(6, HarvestPreservation.PiecesToTreat(ref carry, 100, 10_000.0, 20.0, 6), "one batch, not a thousand");
            Assert.AreEqual(3, HarvestPreservation.PiecesToTreat(ref carry, 3, 10_000.0, 20.0, 6), "and never more than there is");
        }

        [Test]
        public void ARunOfZeroMinutesTreatsEverythingAtOnce()
        {
            double carry = 0;
            Assert.AreEqual(7, HarvestPreservation.PiecesToTreat(ref carry, 7, 0.0, 0.0, 1));
            Assert.AreEqual(0, HarvestPreservation.PiecesToTreat(ref carry, 7, 5.0, 20.0, 0), "a batch of none treats none");
            Assert.AreEqual(0, HarvestPreservation.PiecesToTreat(ref carry, 7, double.NaN, 20.0, 6));
        }

        [Test]
        public void TreatingTakesTheNextPiecesAndLeavesThoseThatCannotBeSaved()
        {
            HarvestTreatment salted = HarvestPreservation.Builtin("salted");
            HarvestMaterial meat = Cut();
            int spoiled = HarvestItemCode.EncodeAged(0.8, HarvestMarks.None, 2);
            int a = HarvestItemCode.EncodeAged(0.8, HarvestMarks.Cut, 60);
            int farGone = HarvestItemCode.EncodeAged(0.8, HarvestMarks.None, 20);
            int b = HarvestItemCode.EncodeAged(0.6, HarvestMarks.None, 50);
            var codes = new List<int> { spoiled, a, farGone, b };

            Assert.AreEqual(2, HarvestPreservation.CountTreatable(codes, salted, meat));
            var treated = new List<int>();
            Assert.AreEqual(1, HarvestPreservation.TakeTreatable(codes, salted, meat, 1, treated));
            CollectionAssert.AreEqual(new[] { spoiled, a, farGone }, codes, "the piece used next went first");
            CollectionAssert.AreEqual(new[] { HarvestPreservation.Treat(salted, b) }, treated);

            Assert.AreEqual(1, HarvestPreservation.TakeTreatable(codes, salted, meat, 5, treated), "only one more could be saved");
            CollectionAssert.AreEqual(new[] { spoiled, farGone }, codes);
            Assert.AreEqual(2, treated.Count);
            Assert.AreEqual(HarvestPreservation.Treat(salted, a), treated[1]);
            Assert.AreEqual(0, HarvestPreservation.TakeTreatable(codes, salted, meat, 5, treated));
            Assert.AreEqual(0, HarvestPreservation.TakeTreatable(codes, salted, meat, 0, treated));
            Assert.AreEqual(0, HarvestPreservation.TakeTreatable(null, salted, meat, 5, treated));
        }
    }
}
#endif
