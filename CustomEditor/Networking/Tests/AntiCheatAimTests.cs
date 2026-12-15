#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using GameNet.AntiCheat;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>Aim evidence for human review: snap speed, hit rate by distance, reaction time. Report-only forever.</summary>
    public class AntiCheatAimTests
    {
        private AntiCheatClock clock;

        [SetUp]
        public void SetUp() => clock = new AntiCheatClock(3_000_000);

        private AimMonitor Monitor(AntiCheatSettings s = null) => new AimMonitor(s ?? new AntiCheatSettings());

        private bool Shot(AimMonitor m, string who, double speed, double meters, bool hit, double reaction, out Finding f)
        {
            clock.Advance(400);
            return m.Observe(new AimSampleEvent(who, speed, meters, hit, reaction), clock.NowMs, out f);
        }

        [Test]
        public void WilsonLowerBound_IsConservativeForSmallSamples()
        {
            Assert.AreEqual(0.0, AimMonitor.WilsonLowerBound(0, 0, 2.58));
            Assert.Less(AimMonitor.WilsonLowerBound(10, 10, 2.58), 0.7, "10 hits out of 10 prove very little");
            Assert.AreEqual(0.9, AimMonitor.WilsonLowerBound(60, 60, 2.58), 0.005, "60 of 60 prove at least 90 percent at 99 percent confidence");
            Assert.Greater(AimMonitor.WilsonLowerBound(1000, 1000, 2.58), 0.99);
            Assert.AreEqual(0.0, AimMonitor.WilsonLowerBound(0, 100, 2.58), 1e-9);
            double lb = AimMonitor.WilsonLowerBound(50, 100, 1.96);
            Assert.That(lb, Is.InRange(0.40, 0.41), "the textbook value for 50/100 at 95 percent");
        }

        [Test]
        public void DistanceBuckets_FollowTheEdges()
        {
            AimMonitor m = Monitor();
            Assert.AreEqual(0, m.BucketOf(0));
            Assert.AreEqual(0, m.BucketOf(9.99));
            Assert.AreEqual(1, m.BucketOf(10));
            Assert.AreEqual(2, m.BucketOf(25));
            Assert.AreEqual(3, m.BucketOf(50));
            Assert.AreEqual(3, m.BucketOf(1e9));
        }

        [Test]
        public void FastButLegalPlay_ForFiveThousandShots_IsNeverAFinding()
        {
            AimMonitor m = Monitor();
            var rng = new SimRandom(21);
            int found = 0;
            for (int i = 0; i < 5000; i++)
            {
                double distance = Math.Min(80, rng.Exponential(18));
                double[] rate = { 0.75, 0.6, 0.45, 0.3 }; // a very good player
                bool hit = rng.Chance(rate[distance < 10 ? 0 : distance < 25 ? 1 : distance < 50 ? 2 : 3]);
                double speed = Math.Min(3000, 300 * Math.Exp(rng.Normal(0, 0.75)));
                if (Shot(m, "pro", speed, distance, hit, Math.Max(130, rng.Normal(200, 30)), out _))
                    found++;
            }
            Assert.AreEqual(0, found);
        }

        [Test]
        public void SnapHits_OntoTargets_AreAFinding_WhenSixOfTwentyAreSnaps()
        {
            AimMonitor m = Monitor();
            var found = new List<Finding>();
            for (int i = 0; i < 20; i++)
            {
                bool snap = i % 3 == 0 && i < 18; // 6 snap-hits in 20 shots
                if (Shot(m, "snap", snap ? 5000 : 400, 15, true, 250, out Finding f))
                    found.Add(f);
            }
            Assert.AreEqual(1, found.Count);
            Assert.AreEqual(AntiCheatReasons.AimSnap, found[0].Reason);
            Assert.AreEqual(6, found[0].N1);
        }

        [Test]
        public void ASnapThatMisses_IsNotASnapHit()
        {
            AimMonitor m = Monitor();
            int found = 0;
            for (int i = 0; i < 200; i++)
                if (Shot(m, "miss", 9000, 15, false, 250, out _))
                    found++;
            Assert.AreEqual(0, found, "a fast flick that misses is a human missing");
        }

        [Test]
        public void ReactionTimesBelowHumanLimits_AreAFinding_ButAnOccasionalFastOneIsNot()
        {
            AimMonitor m = Monitor();
            int found = 0;
            for (int i = 0; i < 400; i++)
                if (Shot(m, "lucky", 300, 15, i % 2 == 0, i % 10 == 0 ? 90 : 250, out _)) // 2 of 20 are very fast
                    found++;
            Assert.AreEqual(0, found);
            AimMonitor m2 = Monitor();
            var f = new List<Finding>();
            for (int i = 0; i < 40; i++)
                if (Shot(m2, "trigger", 300, 15, i % 2 == 0, 60, out Finding x))
                    f.Add(x);
            Assert.GreaterOrEqual(f.Count, 1);
            Assert.AreEqual(AntiCheatReasons.AimReaction, f[0].Reason);
        }

        [Test]
        public void HitRate_NeedsEnoughShots_AndTheLowerBoundMustBeInhuman()
        {
            AimMonitor m = Monitor();
            int found = 0;
            // 59 perfect shots far away: not enough shots to judge
            for (int i = 0; i < 59; i++)
                if (Shot(m, "far", 300, 70, true, 250, out _))
                    found++;
            Assert.AreEqual(0, found);
            Assert.IsTrue(Shot(m, "far", 300, 70, true, 250, out Finding f), "60 of 60 at 70 m: the lower bound (0.90) beats what no human sustains (0.85)");
            Assert.AreEqual(AntiCheatReasons.AimHitRate, f.Reason);
            Assert.AreEqual(3, f.N3, "the far bucket");

            // the same perfect streak at close range proves less (a 97 percent bound needs over 200 shots)
            AimMonitor near = Monitor();
            found = 0;
            for (int i = 0; i < 150; i++)
                if (Shot(near, "near", 300, 3, true, 250, out _))
                    found++;
            Assert.AreEqual(0, found);
            for (int i = 0; i < 100; i++)
                if (Shot(near, "near", 300, 3, true, 250, out _))
                    found++;
            Assert.GreaterOrEqual(found, 1, "250 perfect shots at close range are still a lot");
        }

        [Test]
        public void ASnapSignalThatStaysTrue_IsRepeatedOnlyEveryReemitPeriod()
        {
            AimMonitor m = Monitor();
            int snaps = 0;
            for (int i = 0; i < 20 + 600; i++)
                if (Shot(m, "bot", 8000, 15, true, 250, out Finding f) && f.Reason == AntiCheatReasons.AimSnap)
                    snaps++;
            // 620 shots 400 ms apart = 248 s: the first signal, then one per minute (the hit-rate signal of the same bot repeats on its own schedule)
            Assert.That(snaps, Is.InRange(4, 6));
        }

        [Test]
        public void MalformedShots_AreIgnored_AndHostileNumbersAreBounded()
        {
            AimMonitor m = Monitor();
            Assert.IsFalse(Shot(m, null, 1, 1, true, 1, out _));
            Assert.IsFalse(Shot(m, "x", double.NaN, 1, true, 1, out _));
            Assert.IsFalse(Shot(m, "x", 1, double.NaN, true, 1, out _));
            Assert.IsFalse(Shot(m, "x", 1, 1, true, double.NaN, out _));
            Assert.IsFalse(Shot(m, "x", -1, 1, true, 1, out _));
            Assert.IsFalse(Shot(m, "x", 1, -1, true, 1, out _));
            Assert.AreEqual(6, m.Ignored);
            Shot(m, "x", double.MaxValue, double.MaxValue, true, double.MaxValue, out _);
            Shot(m, "x", 1e300, 0, false, -5, out _);
        }

        [Test]
        public void TheAimBotScenario_IsFlagged_ButNeverBeyondAFlag_EvenInEnforceWithHairTriggerSettings()
        {
            var enf = new AcEnforcement();
            var s = AcKit.Settings(AntiCheatMode.Enforce);
            s.AimFlagScore = 0.5;
            s.MaxAutomaticAction = AntiCheatAction.TempBan;
            s.AimMaxPointsPerMinute = 1000;
            s.FlagCooldownMs = 0;
            s.KickCooldownMs = 0;
            s.BanCooldownMs = 0;
            s.SubjectActionCooldownMs = 0;
            var tally = new DecisionTally(AcKit.Engine(clock, s, enf));
            int at = CheatScenarios.AimBot(tally, clock, "aimbot", 5, 20_000);
            Assert.GreaterOrEqual(at, 0, "an aim bot is seen");
            Assert.Greater(tally.Suggested(AntiCheatAction.Flag), 0);
            Assert.AreEqual(0, tally.Suggested(AntiCheatAction.Kick), "can never kick");
            Assert.AreEqual(0, tally.Suggested(AntiCheatAction.TempBan), "can never ban");
            Assert.AreEqual(0, enf.KickCount + enf.BanCount);
            Assert.GreaterOrEqual(enf.FlagCount, 1, "a flag in Enforce is a request for human review");
            Assert.AreEqual(AntiCheatAction.Flag, AntiCheatNames.CeilingOf(ScoreComponent.Aim));
        }

        [Test]
        public void StateIsBounded()
        {
            var s = new AntiCheatSettings { MaxSubjects = 128, Shards = 2 };
            AimMonitor m = new AimMonitor(s);
            for (int i = 0; i < 200_000; i++)
                m.Observe(new AimSampleEvent("a" + i, 100, 10, true, 200), clock.NowMs, out _);
            Assert.LessOrEqual(m.TrackedSubjects, 128);
        }
    }
}
#endif
