#if SM_LOADTEST && (UNITY_INCLUDE_TESTS || UNITY_EDITOR)
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using GameNet.Capacity;
using GameNet.LoadTest;
using GameNet.Telemetry;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// ADVERSARIAL verification of the pure part of the capacity kit: when may a claim be marked KNOWN, what makes a report valid, what the report says about how it was judged. The runs are FABRICATED; no number is a measurement.
    /// A Verify_* test that FAILS is a finding: its assertion states what the documentation promises.
    /// </summary>
    public class CapacityVerifyKitTests
    {
        private const int Seed = 20260527;
        private const string Build = "build-1";
        private const string Class = "test-class-8core";

        private static SessionFacts Facts(string buildId = Build) => new SessionFacts
        {
            ReportId = "lt-20240607-s1",
            BuildId = buildId,
            GameVersion = "1.0",
            CalibrationMs = 120,
            LoadAverageAtStart = 0.2,
            LoadAverageSource = "measured",
            ContainerSource = "detected",
            UnityVersion = "6000.0.0f1",
            TickRate = 30,
            SloSource = "built-in",
            Environment = new EnvironmentDescriptor { Os = "Linux", CpuModel = "Test CPU", LogicalCores = 8, RamMb = 32768, UnityVersion = "6000.0.0f1", ScriptingBackend = "IL2CPP", MachineClass = Class, ContainerOrVm = false },
        };

        private sealed class Session
        {
            public RampPlan Plan;
            public List<LoadRun> Runs = new List<LoadRun>();
            public List<double> Shares = new List<double>();
        }

        private static Session Play(int bots, int headline, Func<int, double> frameMsAtLoad, SloFile slo, Func<int, double> generatorMsPerSecondAtLoad = null, LoadProfile profile = LoadProfile.Movement)
        {
            var s = new Session { Plan = new RampPlan(bots, headline) };
            const int seconds = 60;
            while (s.Plan.TryNext(out PlannedRun pr))
            {
                long now = 0;
                var rec = new RunRecorder(pr, profile, () => now);
                rec.BeginSteady(0);
                double ms = frameMsAtLoad(pr.Load);
                for (int i = 0; i < seconds * 30; i++)
                    rec.AddFrame(ms);
                rec.AddGeneratorMs((generatorMsPerSecondAtLoad == null ? 3 : generatorMsPerSecondAtLoad(pr.Load)) * seconds);
                now = seconds * 1000L;
                rec.EndSteady(seconds);
                rec.Bots.BotsAtSteadyStart = pr.Load;
                rec.Bots.BotsAtSteadyEnd = pr.Load;
                List<LoadSloVerdict> v = LoadTestSlo.Evaluate(slo, rec.Metrics);
                LoadRun run = rec.Build(v, pr.Load);
                s.Runs.Add(run);
                s.Shares.Add(rec.GeneratorShare);
                s.Plan.Record(pr, RunVerdict.Of(LoadTestSlo.AnyFailed(v), LoadTestSlo.AnyPassed(v), run.Invalid || run.Failures.Count > 0));
            }
            return s;
        }

        private static LoadReport Report(Session s, SessionFacts f = null, LoadProfile profile = LoadProfile.Movement) => LoadReportBuilder.Build(f ?? Facts(), profile, s.Runs, s.Shares, s.Plan);

        private static IReadOnlyList<string> Validate(LoadReport r) => LoadReportValidator.Validate(r, Build, MachineClassSpec.Dedicated(Class));

        // ------------------------------------------------------------------------------------------------ the ramp: KNOWN only with the knee seen and the recovery held

        [Test]
        public void Verify_Ramp_Fuzz_KnownIsNeverMarkedWithoutAClearBreakAboveTheClaimAndAHeldRecovery()
        {
            var rnd = new Random(Seed);
            TestContext.WriteLine("seed " + Seed);
            int known = 0, lower = 0, notRecovered = 0, nothing = 0, lowerWithFailedRepeat = 0;
            for (int world = 0; world < 20000; world++)
            {
                int bots = 1 + rnd.Next(40);
                int headline = 1 + rnd.Next(5);
                var plan = new RampPlan(bots, headline);
                // a world: per run, what happens (random, not monotone: a hostile or noisy server)
                double pBreak = rnd.NextDouble() * 0.5, pInvalid = rnd.Next(4) == 0 ? rnd.NextDouble() * 0.3 : 0, pNoData = rnd.Next(5) == 0 ? rnd.NextDouble() * 0.3 : 0;
                var log = new List<(PlannedRun run, RunVerdict v)>();
                int guard = 0;
                while (plan.TryNext(out PlannedRun pr))
                {
                    Assert.Less(++guard, 100, "the plan did not terminate");
                    double x = rnd.NextDouble();
                    RunVerdict v;
                    if (x < pInvalid) v = RunVerdict.Of(rnd.Next(2) == 0, true, true);
                    else if (x < pInvalid + pNoData) v = RunVerdict.Of(false, false, false);
                    else if (x < pInvalid + pNoData + pBreak) v = RunVerdict.Of(true, rnd.Next(2) == 0, false);
                    else v = RunVerdict.Of(false, true, false);
                    log.Add((pr, v));
                    plan.Record(pr, v);
                }
                Assert.AreNotEqual(RampOutcome.InProgress, plan.Outcome);
                Assert.LessOrEqual(log.Count, plan.RunsPlannedAtMost, "more runs than the documented maximum");
                string trace = "world " + world + " bots " + bots + " headline " + headline + " outcome " + plan.Outcome + " claim " + plan.ClaimLoad + " break " + plan.BreakLoad + ": "
                    + string.Join(", ", log.Select(l => l.run.Role.ToString()[0] + "@" + l.run.Load + (l.v.Invalid ? "!inv" : l.v.Broke ? "!BROKE" : l.v.Proven ? "ok" : "nodata")));
                Assert.AreEqual(plan.Outcome == RampOutcome.Known, plan.Bound == BoundKind.Known, trace);
                var confirms = log.Where(l => l.run.Role == PlanRole.Confirm).ToList();
                int provenAtClaim = log.Count(l => l.run.Load == plan.ClaimLoad && l.v.Proven);
                switch (plan.Outcome)
                {
                    case RampOutcome.Known:
                        known++;
                        Assert.Greater(plan.ClaimLoad, 0, trace);
                        Assert.GreaterOrEqual(plan.BreakLoad, 0, trace);
                        Assert.Less(plan.ClaimLoad, plan.BreakLoad, "the claim must lie BELOW the first break: " + trace);
                        Assert.IsTrue(log.Any(l => l.run.Role == PlanRole.Ascend && l.run.Load == plan.BreakLoad && l.v.Broke && !l.v.Invalid), "no clean break run at " + plan.BreakLoad + ": " + trace);
                        Assert.IsTrue(log.Any(l => l.run.Role == PlanRole.Ascend && l.run.Load == plan.ClaimLoad && l.v.Proven), "claim never proven in the ascent: " + trace);
                        Assert.GreaterOrEqual(confirms.Count, 1, "KNOWN without a recovery run: " + trace);
                        Assert.IsTrue(confirms.All(c => c.v.Proven && c.run.Load == plan.ClaimLoad), "KNOWN although a repeat did not hold: " + trace);
                        Assert.GreaterOrEqual(provenAtClaim, Math.Max(2, headline), "fewer headline runs than asked: " + trace);
                        break;
                    case RampOutcome.LowerBound:
                        lower++;
                        Assert.Greater(plan.ClaimLoad, 0, trace);
                        Assert.AreEqual(-1, plan.BreakLoad, trace);
                        if (!confirms.All(c => c.v.Proven))
                            lowerWithFailedRepeat++;
                        else
                            Assert.GreaterOrEqual(provenAtClaim, headline, "fewer headline runs than asked: " + trace);
                        break;
                    case RampOutcome.NotRecovered:
                        notRecovered++;
                        Assert.IsTrue(confirms.Any(c => !c.v.Proven), trace);
                        Assert.AreEqual(BoundKind.Lower, plan.Bound, trace);
                        break;
                    case RampOutcome.NothingHolds:
                        nothing++;
                        Assert.AreEqual(0, plan.ClaimLoad, trace);
                        break;
                }
                if (plan.ClaimLoad > 0)
                    Assert.Contains(plan.ClaimLoad, plan.Steps.ToList(), trace);
            }
            TestContext.WriteLine("known " + known + ", lower " + lower + " (of which a repeat at the claim did not hold: " + lowerWithFailedRepeat + "), notRecovered " + notRecovered + ", nothing " + nothing);
            Assert.Greater(known, 200);
            Assert.Greater(lower, 200);
            Assert.Greater(notRecovered, 100);
        }

        [Test]
        public void Verify_Ramp_ARepeatAtTheClaimThatBrokeAnObjectiveIsNotCalledALowerBoundThatMoreMayHold()
        {
            // the ramp passes every step up to 2N once, then the first repeat at the claimed load breaks an objective
            var plan = new RampPlan(16, 3);
            int guard = 0;
            while (plan.TryNext(out PlannedRun pr) && ++guard < 50)
                plan.Record(pr, pr.Role == PlanRole.Confirm ? RunVerdict.Of(true, false, false) : RunVerdict.Of(false, true, false));
            TestContext.WriteLine("outcome " + plan.Outcome + ", claim " + plan.ClaimLoad + ", explanation: " + plan.Explanation);
            Assert.AreNotEqual(RampOutcome.LowerBound, plan.Outcome, "the claimed load of " + plan.ClaimLoad + " broke an objective when it was repeated, yet the outcome is LowerBound (\"more may hold\"): " + plan.Explanation);
            StringAssert.DoesNotContain("more may hold", plan.Explanation);
        }

        [Test]
        public void Verify_Ramp_ADeclaredKnownClaimIsKnownToTheValidatorToo()
        {
            // a server that keeps its tick up to 16 bots and breaks at 32
            SloFile slo = LoadTestSlo.BuildDefault(1000.0 / 30);
            Session s = Play(16, 3, load => load <= 16 ? 33.4 : 120, slo);
            Assert.AreEqual(RampOutcome.Known, s.Plan.Outcome);
            LoadReport r = Report(s);
            Assert.AreEqual(BoundKind.Known, r.Claims[0].Bound);
            Assert.AreEqual(16, r.Claims[0].Value);
            Assert.AreEqual(0, Validate(r).Count, string.Join(" | ", Validate(r)));
            // the SAME report with the breaking run removed can no longer be known
            r.Runs.RemoveAll(x => x.Load > 16);
            Assert.IsTrue(ReportReasons.Has(Validate(r), ReportReasons.Bound), string.Join(" | ", Validate(r)));
        }

        // ------------------------------------------------------------------------------------------------ what a valid report rests on

        private static SloFile LaxSlo()
        {
            var none = new KeyValuePair<string, string>[0];
            return new SloFile("lax", "an operator's slo.json", new[] { new SloTarget(LoadTestSlo.TickP99Id, RunMetrics.FrameMetric, none, SloStatistic.Quantile, 99, SloComparison.LessOrEqual, 1e9, 0, SloSeverity.Page, SloAggregate.Auto, true, "anything goes") });
        }

        [Test]
        public void Verify_Kit_AReportRecordsTheObjectivesItWasJudgedBy()
        {
            // A server that delivers one frame per 900 ms (1.1 frames per second on a 30 Hz tick): the built-in objectives refuse it at the smallest step, an slo.json with a lax threshold lets it hold 32 players.
            SloFile strict = LoadTestSlo.BuildDefault(1000.0 / 30);
            Session broken = Play(16, 3, load => 900, strict);
            Assert.AreEqual(RampOutcome.NothingHolds, broken.Plan.Outcome, "the built-in objectives must refuse a 900 ms frame");
            Session lax = Play(16, 3, load => 900, LaxSlo());
            LoadReport report = Report(lax);
            IReadOnlyList<string> reasons = Validate(report);
            string json = LoadReportJson.Write(report);
            TestContext.WriteLine("lax session: claim " + (report.Claims.Count > 0 ? report.Claims[0].Value.ToString(CultureInfo.InvariantCulture) : "none") + ", validator: " + (reasons.Count == 0 ? "VALID" : string.Join(" | ", reasons)));
            bool recordsObjectives = json.Contains("1e+09") || json.Contains("1000000000") || json.Contains("lax") || json.Contains("threshold") || json.Contains("objective");
            Assert.IsTrue(reasons.Count > 0 || recordsObjectives,
                "a report whose frames took 900 ms each is VALID with a claim of " + (report.Claims.Count > 0 ? report.Claims[0].Value.ToString(CultureInfo.InvariantCulture) : "none") + " players, and the report file says nothing about the objective set (thresholds, source, tick interval) it was judged by: nobody can audit the claim from the file");
        }

        [Test]
        public void Verify_Kit_APassingVerdictOnAnyObjectiveProvesTheClaim_EvenWhenTheTickObjectiveHadNoData()
        {
            // verdicts: one pass on an unrelated objective, the tick objective had no data; the report's own tick p99 is 900 ms in every run
            var plan = new RampPlan(16, 3);
            var runs = new List<LoadRun>();
            while (plan.TryNext(out PlannedRun pr))
            {
                LoadRun r = CapacityKit.Run("bots-movement", pr.Load, 900);
                r.Verdicts.Clear();
                r.Verdicts.Add(new LoadSloVerdict("bots_alive", LoadVerdictOutcome.Pass, 1));
                r.Verdicts.Add(new LoadSloVerdict(LoadTestSlo.TickP99Id, LoadVerdictOutcome.NoData));
                runs.Add(r);
                plan.Record(pr, RunVerdict.Of(false, true, false));
            }
            LoadReport report = LoadReportBuilder.Build(Facts(), LoadProfile.Movement, runs, new double[] { 0.1 }, plan);
            IReadOnlyList<string> reasons = Validate(report);
            Assert.IsTrue(report.Claims.Count > 0, "the fabricated plan must produce a claim");
            Assert.IsFalse(reasons.Count == 0, "VALID claim of " + report.Claims[0].Value + " players although every run's tick p99 was 900 ms and the tick objective had no data (only an unrelated objective passed)");
        }

        [Test]
        public void Verify_Kit_AnInvalidRampStepMustNotMakeTheWholeSessionUnusable()
        {
            // README section 5 / RampPlan: "STOPPING at the first step ... whose run is invalid (a starved generator is a limit of the kit, not of the server). The claim is the largest step that held."
            // Here the 32-bot step starves the generator (80 % of the main thread), the steps below it are fine.
            SloFile slo = LoadTestSlo.BuildDefault(1000.0 / 30);
            Session s = Play(16, 3, load => 33.4, slo, load => load >= 32 ? 800 : 3);
            Assert.AreEqual(16, s.Plan.ClaimLoad, "the claim is the largest step that held");
            Assert.IsTrue(s.Runs.Any(r => r.Invalid), "the 32 step must be invalid");
            LoadReport report = Report(s);
            IReadOnlyList<string> reasons = Validate(report);
            Assert.AreEqual(0, reasons.Count, "the plan claims 16 and says the ramp stopped for a limit of the kit, but the invalid run stays in the report and the validator refuses everything: " + string.Join(" | ", reasons));
        }

        // ------------------------------------------------------------------------------------------------ build identity

        [Test]
        public void Verify_Kit_WithoutABuildIdTheSameBuildRuleDegeneratesToAlwaysTrue()
        {
            // LoadTestBuildId: SM_BUILD_ID, else 'v' + Application.version, else "unversioned". A project that sets neither (Unity's default version string never changes) gives every code state the SAME id.
            Assert.AreEqual("unversioned", LoadTestBuildId.Resolve(null, ""));
            Assert.AreEqual("unversioned", LoadTestBuildId.Resolve("  ", null));
            string id = LoadTestBuildId.Resolve(null, "");
            Session s = Play(16, 3, load => 33.4, LoadTestSlo.BuildDefault(1000.0 / 30));
            LoadReport report = Report(s, Facts(id));
            IReadOnlyList<string> reasons = LoadReportValidator.Validate(report, LoadTestBuildId.Resolve(null, ""), MachineClassSpec.Dedicated(Class));
            Assert.IsFalse(reasons.Count == 0, "a report measured on build 'unversioned' is VALID for any other build that is also 'unversioned': the build binding is empty when no build id is set");
        }

        // ------------------------------------------------------------------------------------------------ hostile slo.json

        [Test]
        public void Verify_Kit_TheErrorTextOfAHostileSloFileIsBoundedAndPrintable()
        {
            string name = "x" + "\\n" + "\\u001b[31mFORGED-LINE" + new string('A', 50000);
            string path = Path.Combine(Path.GetTempPath(), "capverify-slo-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                File.WriteAllText(path, "{\"" + name + "\":1,\"" + name + "\":2}");
                SloFile file = LoadTestSlo.TryLoad(path, out IReadOnlyList<string> problems);
                Assert.IsNull(file);
                Assert.IsNotEmpty(problems);
                foreach (string p in problems)
                {
                    Assert.Less(p.Length, 1000, "an slo problem line is " + p.Length + " characters long");
                    foreach (char c in p)
                        Assert.IsFalse(c < 0x20 || c == 0x7f, "control character U+" + ((int)c).ToString("X4", CultureInfo.InvariantCulture) + " in a problem line (printed to the log by LoadTestRunner)");
                }
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Test]
        public void Verify_Kit_ABigSloFileIsRefusedUnread()
        {
            string path = Path.Combine(Path.GetTempPath(), "capverify-slo-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                File.WriteAllText(path, new string(' ', 10 * 1024 * 1024));
                long a0 = VerifyAlloc.Now();
                SloFile file = LoadTestSlo.TryLoad(path, out IReadOnlyList<string> problems);
                long alloc = VerifyAlloc.Now() - a0;
                Assert.IsNull(file);
                Assert.Less(alloc, 1024 * 1024);
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        // ------------------------------------------------------------------------------------------------ the honest text

        [Test]
        public void Verify_Kit_TheSummaryAlwaysSaysTheBotsHadNoNetworkAndTheBoundIsLowerUnlessKnown()
        {
            foreach (bool knee in new[] { false, true })
            {
                Session s = Play(16, 3, load => knee && load > 16 ? 120 : 33.4, LoadTestSlo.BuildDefault(1000.0 / 30));
                LoadReport report = Report(s);
                IReadOnlyList<string> reasons = Validate(report);
                var planned = new List<PlannedRun>();
                string text = LoadTestSummary.Build(LoadTestOptions.Parse(new[] { "-loadtest", "movement", "-machineclass", Class }), Facts(), s.Plan, s.Runs, planned, reasons, LoadTestExit.Ok, "report.json");
                StringAssert.Contains("NETWORK COST WAS NOT MEASURED", text);
                StringAssert.Contains("overstates what real players would hold", text);
                if (knee)
                    StringAssert.Contains("KNOWN", text);
                else
                {
                    StringAssert.Contains("LOWER BOUND", text);
                    StringAssert.DoesNotContain("marked KNOWN", text);
                }
            }
        }
    }
}
#endif
