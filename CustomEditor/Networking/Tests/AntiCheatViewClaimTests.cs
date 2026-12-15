#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using GameNet.AntiCheat;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>Lag-compensation view claims against the measured round trip: the median of the last 30 claims over RTT/2 + 100 ms.</summary>
    public class AntiCheatViewClaimTests
    {
        private AntiCheatClock clock;

        [SetUp]
        public void SetUp() => clock = new AntiCheatClock(2_000_000);

        // the MECHANICS tests run on the design's original numbers (margin 100 ms, judged at once); the new defaults (wider margin, a sustained median) have their own tests below
        private static AntiCheatSettings Design() => new AntiCheatSettings { ViewClaimMarginMs = 100, ViewClaimSustainClaims = 1, ViewClaimAsymmetryFactor = 0 };

        private ViewClaimMonitor Monitor(AntiCheatSettings s = null) => new ViewClaimMonitor(s ?? Design());

        private bool Claim(ViewClaimMonitor m, string who, double claimed, double rtt, out Finding f)
        {
            clock.Advance(500);
            return m.Observe(new ViewClaimEvent(who, claimed, rtt), clock.NowMs, out f);
        }

        [Test]
        public void TheLimit_IsHalfTheRoundTripPlusOneHundredMilliseconds()
        {
            ViewClaimMonitor m = Monitor();
            Assert.AreEqual(100.0, m.LimitFor(0), 1e-9);
            Assert.AreEqual(150.0, m.LimitFor(100), 1e-9);
            Assert.AreEqual(300.0, m.LimitFor(400), 1e-9);
        }

        [Test]
        public void OnlyAFullWindowOfThirtyClaims_IsJudged()
        {
            ViewClaimMonitor m = Monitor();
            for (int i = 0; i < 29; i++)
                Assert.IsFalse(Claim(m, "max", 350, 40, out _), "claim " + (i + 1));
            Assert.IsTrue(Claim(m, "max", 350, 40, out Finding f), "the 30th claim completes the window");
            Assert.AreEqual(AntiCheatReasons.ViewClaimHigh, f.Reason);
            Assert.AreEqual(ScoreComponent.ViewClaim, f.Component);
            Assert.AreEqual(330.0, f.N1, 1e-9, "the median excess: 350 - 40/2");
        }

        [Test]
        public void HonestClaims_RoundTripOverTwoPlusInterpolation_AreNeverFlagged()
        {
            ViewClaimMonitor m = Monitor();
            var rng = new SimRandom(5);
            int found = 0;
            for (int i = 0; i < 5000; i++)
            {
                double rtt = 20 + rng.NextInt(200);
                double claim = rtt / 2 + 66 + rng.Range(0, 33) + rng.Normal(0, 8);
                if (Claim(m, "honest", Math.Max(0, claim), rtt, out _))
                    found++;
            }
            Assert.AreEqual(0, found);
        }

        [Test]
        public void TheBoundary_ExactlyAtTheLimitIsFine_JustOverIsNot()
        {
            ViewClaimMonitor m = Monitor();
            for (int i = 0; i < 40; i++)
                Assert.IsFalse(Claim(m, "edge", 100 + 50, 100, out _), "median excess exactly 100");
            ViewClaimMonitor m2 = Monitor();
            bool any = false;
            for (int i = 0; i < 40; i++)
                any |= Claim(m2, "edge2", 150.5, 100, out _);
            Assert.IsTrue(any, "median excess 100.5");
        }

        [Test]
        public void ItIsTheMedian_NotTheMaximum_OneSpikeOrAMinorityDoesNotMoveIt()
        {
            ViewClaimMonitor m = Monitor();
            int found = 0;
            // 14 of every 30 claims are the maximum rewind: the median stays honest
            for (int i = 0; i < 600; i++)
            {
                double claim = i % 30 < 14 ? 350 : 70;
                if (Claim(m, "minority", claim, 40, out _))
                    found++;
            }
            Assert.AreEqual(0, found);
            // 16 of every 30: the median is over the limit
            ViewClaimMonitor m2 = Monitor();
            found = 0;
            for (int i = 0; i < 600; i++)
            {
                double claim = i % 30 < 16 ? 350 : 70;
                if (Claim(m2, "majority", claim, 40, out _))
                    found++;
            }
            Assert.Greater(found, 0);
        }

        [Test]
        public void AHighRoundTrip_JustifiesAHighClaim()
        {
            ViewClaimMonitor m = Monitor();
            int found = 0;
            for (int i = 0; i < 100; i++)
                if (Claim(m, "far", 340, 500, out _)) // 500 ms RTT: the limit is 350
                    found++;
            Assert.AreEqual(0, found);
            // the same claim with a good connection is the cheat
            ViewClaimMonitor m2 = Monitor();
            for (int i = 0; i < 100; i++)
                if (Claim(m2, "near", 340, 30, out _))
                    found++;
            Assert.AreEqual(1, found, "edge-triggered: one finding when the median crosses, not one per claim");
        }

        [Test]
        public void AFindingRepeats_OnlyEveryReemitPeriod_WhileTheMedianStaysOver()
        {
            AntiCheatSettings s = Design();
            s.ViewClaimReemitMs = 60_000;
            ViewClaimMonitor m = Monitor(s);
            int found = 0;
            for (int i = 0; i < 30 + 600; i++) // 600 more claims, 500 ms apart: 300 seconds
                if (Claim(m, "persist", 350, 40, out _))
                    found++;
            Assert.AreEqual(1 + 5, found, "one at the 30th claim, then one per minute");
        }

        [Test]
        public void ClaimsOnABadConnection_AreNotJudged()
        {
            ViewClaimMonitor m = Monitor();
            for (int i = 0; i < 100; i++)
                Assert.IsFalse(Claim(m, "bad", 5000, 2500, out _));
            Assert.AreEqual(100, m.UnjudgedHighRtt);
        }

        [Test]
        public void MalformedClaims_AreIgnored()
        {
            ViewClaimMonitor m = Monitor();
            Assert.IsFalse(Claim(m, null, 100, 10, out _));
            Assert.IsFalse(Claim(m, "x", double.NaN, 10, out _));
            Assert.IsFalse(Claim(m, "x", 100, double.PositiveInfinity, out _));
            Assert.IsFalse(Claim(m, "x", -1, 10, out _));
            Assert.IsFalse(Claim(m, "x", 100, -10, out _));
            Assert.AreEqual(5, m.Ignored);
            // an absurd claim is clamped, not trusted
            for (int i = 0; i < 29; i++)
                Claim(m, "huge", double.MaxValue, 10, out _);
            Assert.IsTrue(Claim(m, "huge", double.MaxValue, 10, out Finding f));
            Assert.LessOrEqual(f.N1, 5000);
        }

        [Test]
        public void ANaNPoisoningAttempt_CannotMoveTheMedian()
        {
            ViewClaimMonitor m = Monitor();
            for (int i = 0; i < 100; i++)
            {
                Claim(m, "p", double.NaN, 40, out _);
                Assert.IsFalse(Claim(m, "p", 60, 40, out _));
            }
        }

        [Test]
        public void ItCanOnlyFlag_NeverKickOrBan()
        {
            var enf = new AcEnforcement();
            AntiCheatEngine e = AcKit.Engine(clock, AcKit.Settings(AntiCheatMode.Enforce), enf);
            AntiCheatAction worst = AntiCheatAction.None;
            for (int i = 0; i < 20_000; i++)
            {
                clock.Advance(100);
                AntiCheatDecision d = e.Report(new ViewClaimEvent("maxer", 350, 20, 4));
                if (d.Suggested > worst)
                    worst = d.Suggested;
            }
            Assert.AreEqual(AntiCheatAction.Flag, worst);
            Assert.AreEqual(0, enf.KickCount + enf.BanCount);
        }

        [Test]
        public void TheMaxRewindScenario_IsFlagged_OnceTheMedianHasStayedOverForAWholeWindowMore()
        {
            AntiCheatEngine e = AcKit.Engine(clock, AcKit.Settings());
            int at = CheatScenarios.MaxRewindClaims(e, clock, "cheater", 1, 90);
            Assert.AreEqual(58, at, "the 30th claim fills the window, the median must then stay over the margin for another 30 claims (index 58)");
        }

        [Test]
        public void TheDefaults_NeverFlagAnHonestClaimThatHoldsTwoToThreeTicksOfInterpolation_ButStillCatchTheMaximumRewind()
        {
            // an honest claim = the one-way age + the client's interpolation (66 or 100 ms) + the quantisation to a tick (0-33 ms) + path asymmetry and the lag of the smoothed ping
            foreach (double interpolation in new[] { 66.0, 100.0 })
            {
                var m = new ViewClaimMonitor(new AntiCheatSettings());
                var rng = new SimRandom(21);
                int found = 0;
                for (int i = 0; i < 20_000; i++)
                {
                    double rtt = 20 + rng.NextInt(400);
                    double claim = rtt * (0.5 + rng.Normal(0, 0.08)) + interpolation + rng.Range(0, 33.3) + rng.Normal(0, 10);
                    if (Claim(m, "honest" + interpolation, Math.Max(0, claim), rtt, out _))
                        found++;
                }
                Assert.AreEqual(0, found, "interpolation " + interpolation + " ms");
            }
            var cheat = new ViewClaimMonitor(new AntiCheatSettings());
            int cheatFound = 0;
            for (int i = 0; i < 200; i++)
                if (Claim(cheat, "max", 350, 30, out _)) // the server's clamp on a good connection
                    cheatFound++;
            Assert.GreaterOrEqual(cheatFound, 1);
        }

        [Test]
        public void ATransientOverTheMargin_ShorterThanTheSustainPeriod_IsNotAFinding()
        {
            var s = new AntiCheatSettings { ViewClaimSustainClaims = 30 };
            var m = new ViewClaimMonitor(s);
            int found = 0;
            // 20 claims at 400 (over the 250 margin) inside a stream of honest ones: the median is over the margin for 19 claims in a row, fewer than the sustain period
            for (int i = 0; i < 400; i++)
            {
                double claim = (i % 100) >= 30 && (i % 100) < 50 ? 400 : 60;
                if (Claim(m, "blip", claim, 40, out _))
                    found++;
            }
            Assert.AreEqual(0, found);
        }

        [Test]
        public void ADifferentFactor_SuitsAClaimThatIsTheFullDelay()
        {
            // the glue that reports the FULL delay (about one round trip plus interpolation) must set the factor to 1: Shadow would show every honest player flagged otherwise
            var honest = new SimRandom(11);
            var literal = Monitor();
            int flaggedLiteral = 0;
            for (int i = 0; i < 300; i++)
            {
                double rtt = 150;
                if (Claim(literal, "full", rtt + 66 + honest.Range(0, 33), rtt, out _))
                    flaggedLiteral++;
            }
            Assert.Greater(flaggedLiteral, 0, "documented: with the design's factor of 0.5 a full-delay claim of an honest player is over the limit");
            var adjusted = Monitor(new AntiCheatSettings { ViewClaimRttFactor = 1.0, ViewClaimMarginMs = 100, ViewClaimSustainClaims = 1, ViewClaimAsymmetryFactor = 0 });
            int flagged = 0;
            for (int i = 0; i < 300; i++)
                if (Claim(adjusted, "full2", 150 + 66 + honest.Range(0, 33), 150, out _))
                    flagged++;
            Assert.AreEqual(0, flagged);
        }

        [Test]
        public void StateIsBounded()
        {
            var s = new AntiCheatSettings { MaxSubjects = 128, Shards = 2 };
            ViewClaimMonitor m = new ViewClaimMonitor(s);
            for (int i = 0; i < 300_000; i++)
                m.Observe(new ViewClaimEvent("v" + i, 100, 50), clock.NowMs, out _);
            Assert.LessOrEqual(m.TrackedSubjects, 128);
        }
    }
}
#endif
