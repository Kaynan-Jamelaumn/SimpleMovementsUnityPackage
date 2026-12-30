#if SM_LOADTEST && (UNITY_INCLUDE_TESTS || UNITY_EDITOR)
using System;
using System.Collections.Generic;
using System.Linq;
using GameNet.Capacity;
using GameNet.LoadTest;
using GameNet.Telemetry;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// The kit's whole pure chain without Unity: a ramp plan, run recorders, objectives, the report, the validator, the capacity file. The runs are FABRICATED here (fixed frame times) to test the code; no number in this file is a measurement of anything.
    /// </summary>
    public class LoadTestReportTests
    {
        private const string Build = "build-1";
        private const string Class = "test-class-8core";

        private static SessionFacts Facts(bool container = false, double loadAverage = 0.2) => new SessionFacts
        {
            ReportId = "lt-20240607-s1",
            BuildId = Build,
            GameVersion = "1.0",
            CalibrationMs = 120,
            LoadAverageAtStart = loadAverage,
            LoadAverageSource = "measured",
            ContainerSource = "detected",
            UnityVersion = "6000.0.0f1",
            TickRate = 30,
            SloSource = "built-in",
            Environment = new EnvironmentDescriptor
            {
                Os = "Linux",
                CpuModel = "Test CPU",
                LogicalCores = 8,
                RamMb = 32768,
                UnityVersion = "6000.0.0f1",
                ScriptingBackend = "IL2CPP",
                MachineClass = Class,
                ContainerOrVm = container,
            },
        };

        private sealed class Session
        {
            public RampPlan Plan;
            public List<LoadRun> Runs = new List<LoadRun>();
            public List<PlannedRun> Planned = new List<PlannedRun>();
            public List<double> Shares = new List<double>();
            public List<RunRecorder> Recorders = new List<RunRecorder>();
        }

        /// <summary>Plays the whole kit loop against a fake server whose frame time is given by the load.</summary>
        private static Session Play(int bots, int headline, Func<int, double> frameMsAtLoad, int seconds = 60, double generatorMsPerSecond = 3, Func<int, int, double> jitter = null, SloFile sloFile = null)
        {
            var s = new Session { Plan = new RampPlan(bots, headline) };
            SloFile slo = sloFile ?? LoadTestSlo.BuildDefault(1000.0 / 30);
            while (s.Plan.TryNext(out PlannedRun pr))
            {
                long now = 0;
                var rec = new RunRecorder(pr, LoadProfile.Movement, () => now);
                rec.BeginSteady(0);
                double ms = frameMsAtLoad(pr.Load) * (1 + (jitter != null ? jitter(pr.Number, pr.Load) : 0));
                for (int i = 0; i < seconds * 30; i++)
                    rec.AddFrame(ms);
                rec.AddGeneratorMs(generatorMsPerSecond * seconds);
                now = seconds * 1000L;
                rec.EndSteady(seconds);
                rec.Bots.BotsAtSteadyStart = pr.Load;
                rec.Bots.BotsAtSteadyEnd = pr.Load;
                List<LoadSloVerdict> v = LoadTestSlo.Evaluate(slo, rec.Metrics);
                LoadRun run = rec.Build(v, pr.Load);
                s.Runs.Add(run);
                s.Planned.Add(pr);
                s.Shares.Add(rec.GeneratorShare);
                s.Recorders.Add(rec);
                s.Plan.Record(pr, RunVerdict.Of(LoadTestSlo.AnyFailed(v), LoadTestSlo.AnyPassed(v), run.Invalid || run.Failures.Count > 0));
            }
            return s;
        }

        private static LoadReport Report(Session s, SessionFacts f = null) => LoadReportBuilder.Build(f ?? Facts(), LoadProfile.Movement, s.Runs, s.Shares, s.Plan);

        private static IReadOnlyList<string> Validate(LoadReport r, ValidationOptions o = null) => LoadReportValidator.Validate(r, Build, MachineClassSpec.Dedicated(Class), o);

        [Test]
        public void AServerThatKeepsUpAtEveryStepGivesAValidLowerBoundReport()
        {
            Session s = Play(16, 3, load => 33.4);
            Assert.AreEqual(RampOutcome.LowerBound, s.Plan.Outcome);
            LoadReport r = Report(s);
            IReadOnlyList<string> reasons = Validate(r);
            Assert.AreEqual(0, reasons.Count, string.Join("\n", reasons));
            Assert.AreEqual(1, r.Claims.Count);
            Assert.AreEqual(32, r.Claims[0].Value);
            Assert.AreEqual(BoundKind.Lower, r.Claims[0].Bound);
            Assert.AreEqual(CapacityUnit.Players, r.Claims[0].Unit);
            Assert.AreEqual(CapacityScope.Node, r.Claims[0].Scope);
            Assert.AreEqual("bots-movement", r.Claims[0].Profile);
            Assert.AreEqual(3, r.Runs.Count(x => x.Load == 32));
        }

        [Test]
        public void AKneeThatWasSeenToBreakAndRecoverGivesAKnownClaimThatSatisfiesARequiredKnownBound()
        {
            Session s = Play(16, 3, load => load >= 32 ? 80 : 33.4);
            Assert.AreEqual(RampOutcome.Known, s.Plan.Outcome);
            LoadReport r = Report(s);
            Assert.AreEqual(16, r.Claims[0].Value);
            Assert.AreEqual(BoundKind.Known, r.Claims[0].Bound);
            Assert.AreEqual(0, Validate(r, new ValidationOptions { RequiredBound = BoundKind.Known }).Count, string.Join("\n", Validate(r, new ValidationOptions { RequiredBound = BoundKind.Known })));
        }

        [Test]
        public void ALowerBoundReportIsRefusedWhenAKnownBoundIsRequired()
        {
            LoadReport r = Report(Play(16, 3, load => 33.4));
            Assert.IsTrue(ReportReasons.Has(Validate(r, new ValidationOptions { RequiredBound = BoundKind.Known }), ReportReasons.Bound));
        }

        [Test]
        public void IfTheServerBreaksAtTheSmallestStepNothingIsClaimedAndTheReportIsRefused()
        {
            Session s = Play(16, 3, load => 90);
            Assert.AreEqual(RampOutcome.NothingHolds, s.Plan.Outcome);
            LoadReport r = Report(s);
            Assert.AreEqual(0, r.Claims.Count);
            Assert.IsTrue(ReportReasons.Has(Validate(r), ReportReasons.Claims));
        }

        [Test]
        public void ASmokeTestTooShortIsRefusedByTheValidatorForItsDuration()
        {
            LoadReport r = Report(Play(16, 3, load => 33.4, seconds: 10));
            Assert.IsTrue(ReportReasons.Has(Validate(r), ReportReasons.Duration), string.Join("\n", Validate(r)));
        }

        [Test]
        public void TooFewHeadlineRunsAreRefused()
        {
            LoadReport r = Report(Play(16, 2, load => 33.4));
            Assert.IsTrue(ReportReasons.Has(Validate(r), ReportReasons.HeadlineRuns) || ReportReasons.Has(Validate(r), ReportReasons.Runs), string.Join("\n", Validate(r)));
        }

        [Test]
        public void ANoisyRepeatIsRefusedForItsVariation()
        {
            // a loose objective (1 s) so that the noise does not break it: only the repeatability is in question
            SloFile loose = LoadTestSlo.BuildDefault(1000.0); // a 1 s tick: thresholds above 1 s
            Session s = Play(16, 3, load => 33.4, jitter: (n, load) => load == 32 && n % 2 == 0 ? 0.5 : 0, sloFile: loose);
            LoadReport r = Report(s);
            Assert.IsTrue(ReportReasons.Has(Validate(r), ReportReasons.Cv) || ReportReasons.Has(Validate(r), ReportReasons.Headline), string.Join("\n", Validate(r)));
        }

        [Test]
        public void AGeneratorThatAteTheMachineMakesTheRunInvalidAndTheReportRefused()
        {
            Session s = Play(16, 3, load => 33.4, generatorMsPerSecond: 800);
            Assert.IsTrue(s.Runs.All(x => x.Invalid));
            Assert.AreEqual(RampOutcome.NothingHolds, s.Plan.Outcome, "an invalid first step proves nothing");
            Assert.IsTrue(ReportReasons.Has(Validate(Report(s)), ReportReasons.RunFlagged) || ReportReasons.Has(Validate(Report(s)), ReportReasons.GeneratorCpu) || ReportReasons.Has(Validate(Report(s)), ReportReasons.Claims));
        }

        [Test]
        public void AFailedRunNeverCounts()
        {
            Session s = Play(16, 3, load => 33.4);
            s.Runs[0].Failures.Add("a bot could not be spawned");
            Assert.IsTrue(ReportReasons.Has(Validate(Report(s)), ReportReasons.RunFlagged));
        }

        [Test]
        public void ANonQuietMachineAndAMissingMachineClassAreRefused()
        {
            Session s = Play(16, 3, load => 33.4);
            Assert.IsTrue(ReportReasons.Has(Validate(Report(s, Facts(loadAverage: 6))), ReportReasons.LoadAverage));
            Assert.IsTrue(ReportReasons.Has(Validate(Report(s, Facts(loadAverage: -1))), ReportReasons.LoadAverage), "Windows has no load average: the operator must say -loadavg");
            SessionFacts f = Facts();
            f.Environment.MachineClass = "";
            Assert.IsTrue(ReportReasons.Has(Validate(Report(s, f)), ReportReasons.Environment));
        }

        [Test]
        public void AContainerMeasurementNeverValidatesADedicatedClass_ButDoesForASharedOne()
        {
            Session s = Play(16, 3, load => 33.4);
            LoadReport r = Report(s, Facts(container: true));
            Assert.IsTrue(ReportReasons.Has(LoadReportValidator.Validate(r, Build, MachineClassSpec.Dedicated(Class)), ReportReasons.Container));
            Assert.AreEqual(0, LoadReportValidator.Validate(r, Build, MachineClassSpec.Shared(Class)).Count);
        }

        [Test]
        public void TheReportRoundTripsThroughJsonWithTheSameDigest()
        {
            LoadReport r = Report(Play(16, 3, load => 33.4));
            string json = LoadReportJson.Write(r);
            LoadReportReadResult back = LoadReportJson.Read(json);
            Assert.IsTrue(back.Ok, back.Errors.FirstOrDefault());
            Assert.AreEqual(r.ComputeDigest(), back.Report.ComputeDigest());
            Assert.AreEqual(0, Validate(back.Report).Count);
            Assert.Less(json.Length, 200_000, "a full session stays well under the reader's size limit");
        }

        [Test]
        public void ARefusedReportCannotChangeTheCapacityFile_AndAValidOneCanOnlyBeAppliedByCallingApply()
        {
            var ctx = new CapacityFileContext(Build, MachineClassSpec.Dedicated(Class));
            LoadReport bad = Report(Play(16, 3, load => 33.4, seconds: 10));
            CapacityApplyResult refused = CapacityFile.Empty.Apply(bad, ctx, "2024-06-07T10:00:00Z", "test");
            Assert.IsFalse(refused.Ok);
            Assert.AreEqual(0, refused.File.Limits.Count);

            LoadReport good = Report(Play(16, 3, load => 33.4));
            CapacityApplyResult applied = CapacityFile.Empty.Apply(good, ctx, "2024-06-07T10:00:00Z", "test");
            Assert.IsTrue(applied.Ok, string.Join("\n", applied.Reasons));
            Assert.AreEqual(1, applied.File.Limits.Count);
            Assert.AreEqual(32, applied.File.Limits[0].Value);
            Assert.AreEqual(BoundKind.Lower, applied.File.Limits[0].Bound);
            // and the governor, with the default margin, never goes above the margin-reduced limit nor below the placeholder logic
            CapacityEvaluation ev = CapacityGovernor.Evaluate(Class, new[] { new ConfiguredCapacity(CapacityUnit.Players, CapacityScope.Node, 100) }, applied.File.Limits, CapacityGovernor.DefaultMarginFraction);
            Assert.LessOrEqual(ev.Find(CapacityUnit.Players, CapacityScope.Node).Effective, 32 * (1 - CapacityGovernor.DefaultMarginFraction) + 1e-9);
        }

        [Test]
        public void ThePlaceholdersStayWhenNoReportIsApplied()
        {
            CapacityEvaluation ev = CapacityGovernor.Evaluate(Class, new[] { new ConfiguredCapacity(CapacityUnit.Players, CapacityScope.Node, 100) }, CapacityFile.Empty.Limits, CapacityGovernor.DefaultMarginFraction);
            Assert.LessOrEqual(ev.Find(CapacityUnit.Players, CapacityScope.Node).Effective, CapacityPlaceholders.MaxPlayersPerNode);
        }

        // ------------------------------------------------------------------ the human summary and the exit codes

        private static string Summary(Session s, LoadTestExit exit = LoadTestExit.Ok, IReadOnlyList<string> reasons = null)
        {
            LoadTestOptions o = LoadTestOptions.Parse(new[] { "-loadtest", "movement", "-bots", "16", "-machineclass", Class }, 0);
            return LoadTestSummary.Build(o, Facts(), s.Plan, s.Runs, s.Planned, reasons ?? new string[0], exit, "/tmp/r.json");
        }

        [Test]
        public void TheSummaryOfALowerBoundSaysSoAndNamesWhatWasNotMeasured()
        {
            string t = Summary(Play(16, 3, load => 33.4));
            StringAssert.Contains("LOWER BOUND", t);
            StringAssert.Contains("knee was NOT found", t);
            StringAssert.Contains("NETWORK COST WAS NOT MEASURED", t);
            StringAssert.Contains("No objective broke", t);
            StringAssert.Contains("VALID", t);
            StringAssert.Contains("Exit code 0", t);
        }

        [Test]
        public void TheSummaryOfAKnownClaimNamesTheFirstObjectiveThatBroke()
        {
            string t = Summary(Play(16, 3, load => load >= 32 ? 80 : 33.4));
            StringAssert.Contains("KNOWN", t);
            StringAssert.Contains("The first objective that broke: node_tick_p99 at 32", t);
            StringAssert.DoesNotContain("knee was NOT found", t);
        }

        [Test]
        public void TheSummaryOfARefusedReportListsTheReasons()
        {
            Session s = Play(16, 3, load => 33.4, seconds: 10);
            string t = Summary(s, LoadTestExit.ReportRefused, Validate(Report(s)));
            StringAssert.Contains("REFUSED", t);
            StringAssert.Contains("duration", t);
        }

        [Test]
        public void TheExitCodesAreOrderedByWhatWentWrongFirst()
        {
            Assert.AreEqual(LoadTestExit.Ok, LoadTestExits.Decide(false, true, RampOutcome.Known, 0));
            Assert.AreEqual(LoadTestExit.Ok, LoadTestExits.Decide(false, true, RampOutcome.LowerBound, 0));
            Assert.AreEqual(LoadTestExit.ReportRefused, LoadTestExits.Decide(false, true, RampOutcome.LowerBound, 2));
            Assert.AreEqual(LoadTestExit.NothingHolds, LoadTestExits.Decide(false, true, RampOutcome.NothingHolds, 1));
            Assert.AreEqual(LoadTestExit.ReportNotWritten, LoadTestExits.Decide(false, false, RampOutcome.Known, 0));
            Assert.AreEqual(LoadTestExit.RunFailed, LoadTestExits.Decide(true, false, RampOutcome.Known, 0));
            Assert.AreEqual(LoadTestExit.RunFailed, LoadTestExits.Decide(true, true, RampOutcome.NothingHolds, 3));
            foreach (LoadTestExit e in Enum.GetValues(typeof(LoadTestExit)))
                Assert.IsTrue(e == LoadTestExit.Ok || ((int)e >= 10 && (int)e < 20), "the codes stay clear of 2 (configuration) and the cluster codes 3 to 5");
            Assert.AreEqual(Enum.GetValues(typeof(LoadTestExit)).Length, Enum.GetValues(typeof(LoadTestExit)).Cast<int>().Distinct().Count());
        }

        [Test]
        public void TheBuilderCapsTheRunsAndClampsTheGeneratorShare()
        {
            var runs = new List<LoadRun>();
            for (int i = 0; i < 50; i++)
                runs.Add(new LoadRun());
            LoadReport r = LoadReportBuilder.Build(Facts(), LoadProfile.Mixed, runs, new[] { 3.0, 0.1 }, null);
            Assert.AreEqual(LoadReport.MaxRuns, r.Runs.Count);
            Assert.AreEqual(1.0, r.GeneratorCpuShare);
            Assert.AreEqual(0, r.Claims.Count);
        }

        [Test]
        public void ADungeonProfileClaimsRunsNotPlayers()
        {
            var plan = new RampPlan(2, 1);
            while (plan.TryNext(out PlannedRun a))
                plan.Record(a, RunVerdict.Of(false, true, false));
            LoadReport r = LoadReportBuilder.Build(Facts(), LoadProfile.Dungeon, new List<LoadRun>(), new double[0], plan);
            Assert.AreEqual(CapacityUnit.Runs, r.Claims[0].Unit);
            Assert.AreEqual("bots-dungeon", r.Claims[0].Profile);
        }
    }
}
#endif
