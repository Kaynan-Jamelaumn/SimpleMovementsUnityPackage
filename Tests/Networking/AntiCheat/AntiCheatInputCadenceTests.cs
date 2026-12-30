#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using GameNet.AntiCheat;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>Movement input cadence: what a speed hack of a server-authoritative game looks like, and the honest hitches that must not look like it.</summary>
    public class AntiCheatInputCadenceTests
    {
        private AntiCheatClock clock;
        private const int Rate = 30;
        private const long TickMs = 33;

        [SetUp]
        public void SetUp() => clock = new AntiCheatClock(5_000_000);

        private InputCadenceMonitor Monitor(AntiCheatSettings s = null) => new InputCadenceMonitor(s ?? new AntiCheatSettings { TickRate = Rate });

        // feeds n ticks with a given consumption per tick; returns the number of findings
        private int Feed(InputCadenceMonitor m, string who, ref long tick, int ticks, Func<int, int> consumed, Func<int, int> queue = null, List<Finding> found = null)
        {
            int n = 0;
            for (int i = 0; i < ticks; i++)
            {
                clock.Advance(TickMs);
                if (m.Observe(new InputSampleEvent(who, tick++, consumed(i), queue != null ? queue(i) : 0), clock.NowMs, out Finding f))
                {
                    n++;
                    found?.Add(f);
                }
            }
            return n;
        }

        [Test]
        public void HonestOneInputPerTick_ForTenMinutes_IsNeverAFinding()
        {
            InputCadenceMonitor m = Monitor();
            long tick = 1;
            Assert.AreEqual(0, Feed(m, "honest", ref tick, 10 * 60 * Rate, i => 1, i => i % 13 == 0 ? 1 : 0));
        }

        [Test]
        public void AnHonestLagSpike_ThenTheQueuedBurst_IsPaidForByTheCreditTheStallBanked()
        {
            InputCadenceMonitor m = Monitor();
            long tick = 1;
            Feed(m, "lag", ref tick, 5 * Rate, i => 1);
            for (int spike = 0; spike < 20; spike++)
            {
                // a 2.5 second stall: the server ticks on, consuming nothing...
                Assert.AreEqual(0, Feed(m, "lag", ref tick, (int)(2.5 * Rate), i => 0), "stall " + spike);
                // ...then the client's queued inputs (30 kept) arrive and the server drains them 4 per tick
                int backlog = 30;
                Assert.AreEqual(0, Feed(m, "lag", ref tick, 12, i =>
                {
                    int extra = Math.Min(backlog, 3);
                    backlog -= extra;
                    return 1 + extra;
                }, i => backlog), "burst " + spike);
                Assert.AreEqual(0, Feed(m, "lag", ref tick, 15 * Rate, i => 1), "calm " + spike);
            }
        }

        [Test]
        public void AServerHitch_RunsMissedTicksInABurst_AndIsNotMistakenForACheat()
        {
            InputCadenceMonitor m = Monitor();
            long tick = 1;
            Feed(m, "h", ref tick, 5 * Rate, i => 1);
            for (int hitch = 0; hitch < 10; hitch++)
            {
                // 1.2 s of wall time pass without a tick, then 36 ticks run 1 ms apart: tick numbers stay consecutive and each tick consumes one input
                clock.Advance(1200);
                int found = 0;
                for (int i = 0; i < 36; i++)
                {
                    clock.Advance(1);
                    if (m.Observe(new InputSampleEvent("h", tick++, 1, 30), clock.NowMs, out _))
                        found++;
                }
                Assert.AreEqual(0, found, "hitch " + hitch);
                Assert.AreEqual(0, Feed(m, "h", ref tick, 4 * Rate, i => 1), "calm " + hitch);
            }
            Assert.Greater(m.DriftSuppressedWindows, 0, "the per-second comparison was skipped while the server's own tick rate was off");
        }

        [Test]
        public void SpeedHack_TwoInputsPerTick_IsDetectedWithinSeconds()
        {
            InputCadenceMonitor m = Monitor();
            long tick = 1;
            Feed(m, "hack", ref tick, 3 * Rate, i => 1);
            var found = new List<Finding>();
            int firstAt = -1;
            for (int i = 0; i < 60 * Rate && firstAt < 0; i++)
            {
                if (Feed(m, "hack", ref tick, 1, k => 2, null, found) > 0)
                    firstAt = i;
            }
            Assert.GreaterOrEqual(firstAt, 0, "a client consuming two inputs per tick must be seen");
            Assert.LessOrEqual(firstAt, 7 * Rate, "within seconds: the banked credit (3 s) plus the debt limit is all it gets");
            Assert.AreEqual(AntiCheatReasons.InputSurplus, found[0].Reason);
            Assert.Greater(found[0].N1, m == null ? 0 : 14, "the finding carries the debt");
        }

        // the number of violations a client that consumes (1 + extra) inputs per tick makes over the given seconds
        private int Violations(string who, double perTick, int seconds, out int firstAtSecond)
        {
            InputCadenceMonitor m = Monitor();
            long tick = 1;
            int n = 0;
            double acc = 0;
            firstAtSecond = -1;
            for (int i = 0; i < seconds * Rate; i++)
            {
                acc += perTick;
                int c = (int)acc;
                acc -= c;
                int f = Feed(m, who, ref tick, 1, k => c);
                if (f > 0 && firstAtSecond < 0)
                    firstAtSecond = i / Rate;
                n += f;
            }
            return n;
        }

        [Test]
        public void SlowSpeedHacks_TheSmallerTheCheat_TheLongerItTakes_AndTheSmallestIsNotSeen()
        {
            int first;
            int ten = Violations("ten", 1.10, 180, out first);
            Assert.GreaterOrEqual(ten, 20, "10 percent more inputs than ticks for three minutes: caught again and again");
            Assert.LessOrEqual(first, 8, "the first violation arrives within seconds (the debt limit over 3 inputs per second)");

            int one = Violations("one", 1.01, 150, out first);
            Assert.GreaterOrEqual(one, 1, "1 percent is caught, after the debt limit has filled (about 50 s)");
            Assert.GreaterOrEqual(first, 30, "and not before: nothing is flagged for a few inputs of difference");

            int tiny = Violations("tiny", 1.001, 300, out first);
            Assert.AreEqual(0, tiny, "documented blind spot: 0.1 percent stays inside the allowance for minutes");
        }

        [Test]
        public void CoarseSampling_OneSamplePerSecond_WorksOnTickDifferences()
        {
            InputCadenceMonitor m = Monitor();
            long tick = 1;
            int honest = 0;
            for (int s = 0; s < 120; s++)
            {
                clock.Advance(1000);
                if (m.Observe(new InputSampleEvent("coarse", tick += Rate, Rate, 0), clock.NowMs, out _))
                    honest++;
            }
            Assert.AreEqual(0, honest);
            int cheat = 0;
            InputCadenceMonitor m2 = Monitor();
            tick = 1;
            for (int s = 0; s < 120; s++)
            {
                clock.Advance(1000);
                if (m2.Observe(new InputSampleEvent("coarse2", tick += Rate, 2 * Rate, 0), clock.NowMs, out _))
                    cheat++;
            }
            Assert.Greater(cheat, 3);
        }

        [Test]
        public void QueueDepth_MustStayDeepForSeconds_BeforeItCounts()
        {
            InputCadenceMonitor m = Monitor();
            long tick = 1;
            var found = new List<Finding>();
            // 40 deep for a minute: below the limit (45), never a signal
            Assert.AreEqual(0, Feed(m, "q", ref tick, 60 * Rate, i => 1, i => 40));
            // 60 deep for 4 seconds then back to normal: not sustained long enough
            Assert.AreEqual(0, Feed(m, "q", ref tick, 4 * Rate, i => 1, i => 60));
            Assert.AreEqual(0, Feed(m, "q", ref tick, 4 * Rate, i => 1, i => 0));
            // 60 deep for 12 seconds while the server drains ONE input per tick: a standing queue is latency, not speed, and says nothing about the client
            Assert.AreEqual(0, Feed(m, "q", ref tick, 12 * Rate, i => 1, i => 60));
            Assert.AreEqual(0, Feed(m, "q", ref tick, 4 * Rate, i => 1, i => 0));
            // a stall banks credit (the bank grows with the queue), then 60 deep for 12 seconds while the server consumes 1.25 inputs per tick: sustained AND above the tick rate (the credit is not spent yet: only the queue signal fires)
            Assert.AreEqual(0, Feed(m, "q", ref tick, 5 * Rate, i => 0, i => 60));
            int n = Feed(m, "q", ref tick, 12 * Rate, i => i % 4 == 0 ? 2 : 1, i => 60, found);
            Assert.GreaterOrEqual(n, 1);
            Assert.AreEqual(AntiCheatReasons.InputQueue, found[0].Reason);
            Assert.LessOrEqual(found[0].Weight, 0.5 + 1e-9, "a deep queue alone is a weak signal");
        }

        [Test]
        public void AGapOrAClockReset_StartsAFreshSession_WithNoInheritedDebt()
        {
            InputCadenceMonitor m = Monitor();
            long tick = 1;
            Feed(m, "g", ref tick, 10 * Rate, i => 1);
            // a reconnect after a minute: the first sample only starts the session
            clock.Advance(60_000);
            Assert.IsFalse(m.Observe(new InputSampleEvent("g", tick + 1, 50, 0), clock.NowMs, out _));
            // the server restarted: ticks restart from a small number
            Assert.IsFalse(m.Observe(new InputSampleEvent("g", 3, 1, 0), clock.NowMs + 33, out _));
            clock.Advance(33);
            Assert.IsFalse(m.Observe(new InputSampleEvent("g", 4, 1, 0), clock.NowMs, out _));
        }

        [Test]
        public void MoreThanTheCatchUpLimit_InOneTick_IsALowWeightBurst()
        {
            InputCadenceMonitor m = Monitor();
            long tick = 1;
            Feed(m, "b", ref tick, 10 * Rate, i => 1);
            clock.Advance(TickMs);
            Assert.IsTrue(m.Observe(new InputSampleEvent("b", tick++, 500, 0), clock.NowMs, out Finding f));
            Assert.AreEqual(0.25 + 1.0, f.Weight, 1e-9, "a burst of 500 is a burst violation plus the surplus it caused");
        }

        [Test]
        public void MalformedSamples_AreClampedOrIgnored()
        {
            InputCadenceMonitor m = Monitor();
            Assert.IsFalse(m.Observe(new InputSampleEvent(null, 1, 1, 0), clock.NowMs, out _));
            Assert.IsFalse(m.Observe(new InputSampleEvent("x", -5, 1, 0), clock.NowMs, out _));
            clock.Advance(33);
            Assert.IsFalse(m.Observe(new InputSampleEvent("x", 1, -100, -100), clock.NowMs, out _));
            clock.Advance(33);
            m.Observe(new InputSampleEvent("x", 2, int.MaxValue, int.MaxValue), clock.NowMs, out _);
            clock.Advance(33);
            m.Observe(new InputSampleEvent("x", long.MaxValue, 1, 0), clock.NowMs, out _);
            Assert.GreaterOrEqual(m.Ignored, 2);
        }

        [Test]
        public void ItCanNeverKickOrBan_EvenAfterTenMinutesOfFlooding_InEnforceMode()
        {
            var enf = new AcEnforcement();
            var s = AcKit.Settings(AntiCheatMode.Enforce);
            s.CadenceFlagScore = 0.5; // as hair-trigger as the settings allow
            s.MaxAutomaticAction = AntiCheatAction.TempBan; // and nothing lowering the ceiling
            AntiCheatEngine e = AcKit.Engine(clock, s, enf);
            long tick = 1;
            AntiCheatAction worst = AntiCheatAction.None;
            for (int i = 0; i < 10 * 60 * Rate; i++)
            {
                clock.Advance(TickMs);
                AntiCheatDecision d = e.Report(new InputSampleEvent("flood", tick++, 4, 200, 9));
                if (d.Suggested > worst)
                    worst = d.Suggested;
            }
            Assert.AreEqual(AntiCheatAction.Flag, worst, "report-only forever: its ceiling is a flag");
            Assert.AreEqual(0, enf.KickCount);
            Assert.AreEqual(0, enf.BanCount);
            Assert.GreaterOrEqual(enf.FlagCount, 1);
        }

        [Test]
        public void TheSpeedHackScenario_IsFlaggedByTheEngine_WithEvidenceNumbers()
        {
            var sink = new AcSink();
            AntiCheatEngine e = AcKit.Engine(clock, AcKit.Settings(), null, sink);
            int detected = CheatScenarios.SpeedHack(e, clock, "hacker", 3, 60, Rate, 2.0);
            Assert.GreaterOrEqual(detected, 0);
            List<EvidenceRecord> ev = sink.Snapshot();
            Assert.GreaterOrEqual(ev.Count, 1);
            Assert.AreEqual(DetectorId.InputCadence, ev[0].Detector);
            StringAssert.Contains("debt=", ev[0].Detail);
            Dictionary<string, object> json = AcJson.Object(ev[0].Json);
            Assert.AreEqual("input_cadence", json["detector"]);
            Assert.AreEqual("flag", json["action"]);
            Assert.AreEqual(false, json["applied"]);
        }

        // ============================================================================================ the per-second rate and the tick drift, on their own

        // settings in which the surplus bucket can never empty, so that the per-second rate is the only signal that can fire
        private static AntiCheatSettings RateOnly() => new AntiCheatSettings { TickRate = Rate, CadenceBurstAllowanceTicks = 100_000, CadenceDebtLimitTicks = 100_000, CadenceMaxMovesPerTick = 1000 };

        [Test]
        public void PerSecondRate_NeedsThreeFastSecondsInARow_AndFiresOnItsOwn()
        {
            InputCadenceMonitor m = Monitor(RateOnly());
            long tick = 1;
            var found = new List<Finding>();
            Feed(m, "r", ref tick, 5 * Rate, i => 1);
            // one fast second (60 inputs in 30 ticks) and back to normal: a single window is nothing
            Assert.AreEqual(0, Feed(m, "r", ref tick, Rate, i => 2, null, found));
            Assert.AreEqual(0, Feed(m, "r", ref tick, 5 * Rate, i => 1, null, found));
            // two fast seconds, then normal: still nothing (the streak is reset by a slow window)
            Assert.AreEqual(0, Feed(m, "r", ref tick, 2 * Rate, i => 2, null, found));
            Assert.AreEqual(0, Feed(m, "r", ref tick, 3 * Rate, i => 1, null, found));
            Assert.AreEqual(0, found.Count);
            // sustained: findings begin with the third fast window, each of the rate weight
            int n = Feed(m, "r", ref tick, 6 * Rate, i => 2, null, found);
            Assert.GreaterOrEqual(n, 2, "windows three to six of a sustained two-inputs-per-tick client");
            Assert.LessOrEqual(n, 4);
            foreach (Finding f in found)
            {
                Assert.AreEqual(AntiCheatReasons.InputRate, f.Reason);
                Assert.AreEqual(new AntiCheatSettings().CadenceRateWeight, f.Weight, 1e-9);
                Assert.AreEqual(ScoreComponent.InputCadence, f.Component);
                Assert.Greater(f.N2, Rate * 1.5, "the finding carries the inputs per second it saw");
            }
            // an honest client at exactly one input per tick, for ten minutes, never
            InputCadenceMonitor honest = Monitor(RateOnly());
            long t2 = 1;
            Assert.AreEqual(0, Feed(honest, "h", ref t2, 600 * Rate, i => 1));
        }

        [Test]
        public void PerSecondRate_IsSkippedWhileTheServerItselfRunsSlow_ThatIsTheTickDrift()
        {
            InputCadenceMonitor m = Monitor(RateOnly());
            long tick = 1;
            // the server runs at 15 ticks a second (half the nominal rate); the client consumes 4 per tick = 60 inputs a second, far above 45: a naive per-second comparison would flag it
            int found = 0;
            for (int i = 0; i < 60 * 15; i++)
            {
                clock.Advance(66);
                if (m.Observe(new InputSampleEvent("slow", tick++, 4, 0), clock.NowMs, out _))
                    found++;
            }
            Assert.AreEqual(0, found, "the comparison means nothing while the server is off its nominal rate");
            Assert.Greater(m.DriftSuppressedWindows, 30, "every window of the minute was recognised as drifting and skipped");
            // the same client on a healthy server is caught by the same monitor
            InputCadenceMonitor healthy = Monitor(RateOnly());
            long t2 = 1;
            Assert.Greater(Feed(healthy, "fast", ref t2, 20 * Rate, i => 2), 5);
            Assert.AreEqual(0, healthy.DriftSuppressedWindows);
        }

        [Test]
        public void PerSecondRate_TheDriftToleranceIsTheSettings_NotAConstant()
        {
            // a server 10 percent slow: inside the default tolerance of 20 percent (judged), outside a 5 percent tolerance (skipped)
            int Run(double tolerance)
            {
                var s = RateOnly();
                s.CadenceTickDriftTolerance = tolerance;
                InputCadenceMonitor m = Monitor(s);
                long tick = 1;
                int found = 0;
                for (int i = 0; i < 40 * 27; i++)
                {
                    clock.Advance(37); // 27 ticks a second: 10 percent below 30
                    if (m.Observe(new InputSampleEvent("d", tick++, 2, 0), clock.NowMs, out _))
                        found++;
                }
                return found;
            }
            Assert.Greater(Run(0.20), 5, "judged: 54 inputs a second is above 45");
            Assert.AreEqual(0, Run(0.05), "skipped: the server's own drift exceeds the tolerance");
        }

        [Test]
        public void ABurstInOneTick_IsItsOwnLowWeightReason_WithTheSurplusSwitchedOff()
        {
            InputCadenceMonitor m = Monitor(new AntiCheatSettings { TickRate = Rate, CadenceBurstAllowanceTicks = 100_000, CadenceDebtLimitTicks = 100_000, CadenceRateFactor = 100 });
            long tick = 1;
            Feed(m, "b", ref tick, 3 * Rate, i => 1);
            clock.Advance(TickMs);
            Assert.IsTrue(m.Observe(new InputSampleEvent("b", tick++, 25, 0), clock.NowMs, out Finding f), "25 inputs in one tick: above the catch-up limit of 20");
            Assert.AreEqual(AntiCheatReasons.InputBurst, f.Reason);
            Assert.AreEqual(new AntiCheatSettings().CadenceBurstWeight, f.Weight, 1e-9);
            clock.Advance(TickMs);
            Assert.IsFalse(m.Observe(new InputSampleEvent("b", tick++, 20, 0), clock.NowMs, out _), "exactly the limit is catch-up");
            // after a stall of 10 ticks the same total is not a burst: the limit scales with the ticks that passed
            clock.Advance(10 * TickMs);
            tick += 9;
            Assert.IsFalse(m.Observe(new InputSampleEvent("b", tick++, 100, 0), clock.NowMs, out _), "100 inputs over 10 ticks is 10 a tick");
        }

        [Test]
        public void StateIsBounded_ForAMillionInventedSubjects()
        {
            var s = new AntiCheatSettings { MaxSubjects = 256, Shards = 4 };
            InputCadenceMonitor m = new InputCadenceMonitor(s);
            for (int i = 0; i < 1_000_000; i++)
                m.Observe(new InputSampleEvent("s" + i, 1, 1, 0), clock.NowMs, out _);
            Assert.LessOrEqual(m.TrackedSubjects, 256);
        }
    }
}
#endif
