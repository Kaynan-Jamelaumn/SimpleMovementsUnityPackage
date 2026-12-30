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
using TestCompat = SimpleMovements.TestSupport.TestCompat;

namespace GameNet.Tests
{
    /// <summary>
    /// Tests of the FIXES of the verification findings (F01..F16, V1..V17) in the capacity governor, the report, the kit's recorder and the safe writer. They pin the boundaries and the behaviour the fixes introduced; the adversarial repro tests of the
    /// verification are CapacityVerify*Tests.cs. All numbers are TEST numbers: nothing here is a measurement of any machine.
    /// </summary>
    public class CapacityFixTests
    {
        private const string Build = "build-fix-1";
        private const string Class = "fix-class-8core";

        private static SessionFacts Facts() => new SessionFacts
        {
            ReportId = "lt-fix-s1",
            BuildId = Build,
            GameVersion = "1.0",
            CalibrationMs = 120,
            LoadAverageAtStart = 0.2,
            LoadAverageSource = "measured",
            ContainerSource = "detected",
            UnityVersion = "6000.0.0f1",
            TickRate = 30,
            TargetFrameRate = 30,
            VSyncCount = 0,
            SloSource = "built-in",
            Environment = new EnvironmentDescriptor { Os = "Linux", CpuModel = "Test CPU", LogicalCores = 8, RamMb = 32768, UnityVersion = "6000.0.0f1", ScriptingBackend = "IL2CPP", MachineClass = Class },
        };

        private static LoadReport KitReport(Action<SessionFacts> facts = null, double frameMs = 33.4, LoadProfile profile = LoadProfile.Movement)
        {
            SessionFacts f = Facts();
            facts?.Invoke(f);
            var plan = new RampPlan(16, 3);
            SloFile slo = LoadTestSlo.BuildDefault(1000.0 / 30);
            var runs = new List<LoadRun>();
            var shares = new List<double>();
            while (plan.TryNext(out PlannedRun pr))
            {
                long now = 0;
                var rec = new RunRecorder(pr, profile, () => now);
                rec.BeginSteady(0);
                for (int i = 0; i < 1800; i++)
                    rec.AddFrame(frameMs);
                rec.AddGeneratorMs(180);
                now = 60000;
                rec.EndSteady(60);
                rec.Bots.BotsAtSteadyStart = pr.Load;
                rec.Bots.BotsAtSteadyEnd = pr.Load;
                List<LoadSloVerdict> v = LoadTestSlo.Evaluate(slo, rec.Metrics);
                LoadRun run = rec.Build(v, pr.Load);
                runs.Add(run);
                shares.Add(rec.GeneratorShare);
                plan.Record(pr, RunVerdict.Of(LoadTestSlo.AnyFailed(v), LoadTestSlo.AnyPassed(v), run.Invalid || run.Failures.Count > 0));
            }
            return LoadReportBuilder.Build(f, profile, runs, shares, plan);
        }

        private static IReadOnlyList<string> Validate(LoadReport r, string build = Build, MachineClassSpec spec = null, ValidationOptions o = null) =>
            LoadReportValidator.Validate(r, build, spec ?? MachineClassSpec.Dedicated(Class), o);

        private static string Codes(IReadOnlyList<string> reasons) => reasons.Count == 0 ? "(valid)" : string.Join(" | ", reasons);

        // ------------------------------------------------------------------------------------------------ the kit's report

        [Test]
        public void AHealthyKitReportIsValid_AndRecordsWhatItWasJudgedBy()
        {
            LoadReport r = KitReport();
            Assert.AreEqual(0, Validate(r).Count, Codes(Validate(r)));
            Assert.AreEqual(LoadReport.ToolCapacityKit, r.Tool);
            Assert.AreEqual(30, r.TickRate);
            Assert.AreEqual(30, r.TargetFrameRate);
            Assert.AreEqual("built-in", r.ObjectivesSource);
            Assert.AreEqual("detected", r.ContainerSource);
            Assert.AreEqual("measured", r.LoadAverageSource);
            LoadSloVerdict v = r.Runs[0].Verdicts.First(x => x.Id == LoadTestSlo.TickP99Id);
            Assert.AreEqual(1000.0 / 30 * LoadTestSlo.P99TickFactor, v.Threshold, 1e-9);
            Assert.AreEqual("<=", v.Comparison);
            Assert.AreEqual("p99", v.Statistic);
        }

        [Test]
        public void TheNewReportMembersSurviveTheJsonRoundTripAndTheDigestIsStable()
        {
            LoadReport r = KitReport(f => f.ObjectivesDigest = new string('a', 64));
            string json = LoadReportJson.Write(r);
            LoadReportReadResult back = LoadReportJson.Read(json);
            Assert.IsTrue(back.Ok, string.Join("; ", back.Errors));
            Assert.AreEqual(r.ComputeDigest(), back.Report.ComputeDigest());
            Assert.AreEqual(LoadReport.ToolCapacityKit, back.Report.Tool);
            Assert.AreEqual(30, back.Report.TickRate);
            Assert.AreEqual(new string('a', 64), back.Report.ObjectivesDigest);
            Assert.AreEqual("<=", back.Report.Runs[0].Verdicts[0].Comparison);
            Assert.AreEqual(json, LoadReportJson.Write(back.Report), "writing what was read gives the same text");
        }

        [Test]
        public void AReportWithoutTheOptionalMembersIsWrittenAsBefore()
        {
            string json = LoadReportJson.Write(CapacityKit.Report());
            foreach (string name in new[] { "\"tool\"", "\"tickRate\"", "\"objectivesSource\"", "\"threshold\"", "\"unavailable\"", "\"meanActiveBots\"", "\"containerSource\"" })
                StringAssert.DoesNotContain(name, json);
        }

        [Test]
        public void ACounterThatWasNotMeasuredIsNullInTheFileAndNamedAsUnavailable()
        {
            LoadReport r = KitReport();
            LoadRun run = r.Runs[0];
            Assert.IsNaN(run.GcAllocBytesPerTick);
            CollectionAssert.Contains(run.Unavailable, LoadRun.GcAllocCounter);
            CollectionAssert.Contains(run.Unavailable, LoadRun.MemoryCounter);
            string json = LoadReportJson.Write(r);
            StringAssert.Contains("\"gcAllocBytesPerTick\":null", json);
            Assert.AreEqual(0, Validate(LoadReportJson.Read(json).Report).Count, "null is accepted for a counter that is NAMED as unavailable");
            // ... and refused anywhere else
            LoadReport bad = LoadReportJson.Read(json).Report;
            bad.Runs[0].Unavailable.Clear();
            Assert.IsTrue(ReportReasons.Has(Validate(bad), ReportReasons.Numbers), Codes(Validate(bad)));
        }

        // ------------------------------------------------------------------------------------------------ validator boundaries

        [Test]
        public void TheValidatorBoundariesOfTheFixesAreWhereTheyAreDocumented()
        {
            TestCompat.Multiple(() =>
            {
                // build id
                LoadReport unversioned = KitReport(f => f.BuildId = LoadReportValidator.UnversionedBuildId);
                Assert.IsTrue(ReportReasons.Has(Validate(unversioned, LoadReportValidator.UnversionedBuildId), ReportReasons.BuildId), Codes(Validate(unversioned, LoadReportValidator.UnversionedBuildId)));
                Assert.AreEqual(0, Validate(KitReport(f => f.BuildId = "unversioned2"), "unversioned2").Count, "only the exact id 'unversioned' names no build");
                // claim ceiling
                LoadReport top = Mut(r => { foreach (LoadRun run in r.Runs) run.Load = run.Load == 20 ? 4000 : 4010; r.Claims[0].Value = 4000; });
                Assert.AreEqual(0, Validate(top, CapacityKit.Build, MachineClassSpec.Dedicated(CapacityKit.Class)).Count, "4000 is the ceiling and passes");
                LoadReport over = Mut(r => { foreach (LoadRun run in r.Runs) run.Load = run.Load == 20 ? 4000.5 : 4010; r.Claims[0].Value = 4000.5; });
                Assert.IsTrue(ReportReasons.Has(Validate(over, CapacityKit.Build, MachineClassSpec.Dedicated(CapacityKit.Class)), ReportReasons.ClaimCeiling));
                // calibration floor
                Assert.AreEqual(0, Validate(Mut(r => r.CalibrationMs = 1e-6), CapacityKit.Build, MachineClassSpec.Dedicated(CapacityKit.Class)).Count, "the benchmark's own floor is accepted");
                Assert.IsTrue(ReportReasons.Has(Validate(Mut(r => r.CalibrationMs = 9.9e-7), CapacityKit.Build, MachineClassSpec.Dedicated(CapacityKit.Class)), ReportReasons.Calibration));
                // tick cadence: 30 Hz, interval 33.33 ms: p99 limit 50 ms, p50 limit 41.67 ms
                Assert.AreEqual(0, Validate(KitReport(frameMs: 33.4)).Count);
                LoadReport late = KitReport(frameMs: 33.4);
                double claimed = late.Claims[0].Value;
                foreach (LoadRun run in late.Runs.Where(x => x.Load == claimed)) run.Tick = new TickStats { P50Ms = 40, P95Ms = 48, P99Ms = 49.9, MaxMs = 60 };
                Assert.AreEqual(0, Validate(late).Count, "49.9 ms is under 1.5 x 33.33 and 40 ms under 1.25 x 33.33: " + Codes(Validate(late)));
                foreach (LoadRun run in late.Runs.Where(x => x.Load == claimed)) run.Tick = new TickStats { P50Ms = 40, P95Ms = 48, P99Ms = 50.1, MaxMs = 60 };
                Assert.IsTrue(ReportReasons.Has(Validate(late), ReportReasons.TickCadence), Codes(Validate(late)));
                LoadReport slow = KitReport(frameMs: 33.4);
                foreach (LoadRun run in slow.Runs.Where(x => x.Load == claimed)) run.Tick = new TickStats { P50Ms = 41.8, P95Ms = 42, P99Ms = 43, MaxMs = 60 };
                Assert.IsTrue(ReportReasons.Has(Validate(slow), ReportReasons.TickCadence), "median 41.8 ms is over 1.25 x the tick: " + Codes(Validate(slow)));
            });
        }

        private static LoadReport Mut(Action<LoadReport> m)
        {
            LoadReport r = CapacityKit.Report();
            m(r);
            return r;
        }

        [Test]
        public void AKitReportNeedsTheTickRateTheObjectivesAndAFrameCapThatIsTheTickRate()
        {
            Assert.IsTrue(ReportReasons.Has(Validate(KitReport(f => f.TickRate = 0)), ReportReasons.TickRate));
            Assert.IsTrue(ReportReasons.Has(Validate(KitReport(f => f.SloSource = "")), ReportReasons.Objectives));
            Assert.IsTrue(ReportReasons.Has(Validate(KitReport(f => f.TargetFrameRate = 100)), ReportReasons.FrameCap), "100 fps on a 30 Hz tick");
            Assert.IsTrue(ReportReasons.Has(Validate(KitReport(f => f.VSyncCount = 1)), ReportReasons.FrameCap), "vSync on");
            Assert.AreEqual(0, Validate(KitReport(f => f.TargetFrameRate = 0)).Count, "0 = not recorded: the capacity kit records it, a hand-made report may not");
        }

        [Test]
        public void ANodeClaimNeedsARealUnityVersionAndBackendAndCannotComeFromTheHubLoadGenerator()
        {
            foreach (string good in new[] { "6000.0.23f1", "2022.3.10f1", "6000.0.0a1", "6000.1.2b3", "2022.3.10f1c1", "6000.0.0f1" })
                Assert.IsTrue(LoadReportValidator.IsUnityVersion(good), good);
            foreach (string bad in new[] { "none", "", "6000", "6000.0", "6000.0.0", "6000.0.0f", "6000.0.0f1x", "v6000.0.0f1", "6000.0.0f1 ", ".NET 8", "6000.0.0.0f1", new string('1', 40) })
                Assert.IsFalse(LoadReportValidator.IsUnityVersion(bad), "'" + bad + "'");
            Assert.IsTrue(LoadReportValidator.IsScriptingBackend("Mono") && LoadReportValidator.IsScriptingBackend("IL2CPP"));
            Assert.IsFalse(LoadReportValidator.IsScriptingBackend("il2cpp") || LoadReportValidator.IsScriptingBackend("CoreCLR") || LoadReportValidator.IsScriptingBackend(""));
            LoadReport hub = CapacityKit.Report();
            hub.Tool = LoadReport.ToolLoadSim;
            Assert.IsTrue(ReportReasons.Has(Validate(hub, CapacityKit.Build, MachineClassSpec.Dedicated(CapacityKit.Class)), ReportReasons.Tool));
            // a hub-scope claim from the hub tool is fine and needs no Unity fields
            LoadReport hubClaim = CapacityKit.Report("rep-hub", BoundKind.Lower, 500);
            hubClaim.Tool = LoadReport.ToolLoadSim;
            hubClaim.Environment.UnityVersion = "";
            hubClaim.Environment.ScriptingBackend = "";
            foreach (LoadRun run in hubClaim.Runs) run.Scope = CapacityScope.Hub;
            hubClaim.Claims[0].Scope = CapacityScope.Hub;
            Assert.AreEqual(0, Validate(hubClaim, CapacityKit.Build, MachineClassSpec.Dedicated(CapacityKit.Class)).Count);
        }

        // ------------------------------------------------------------------------------------------------ profile in the limit, the doctor, the file

        private static LoadReport Profiled(string id, double value, string profile, bool development = false)
        {
            LoadReport r = CapacityKit.Report(id, BoundKind.Lower, value);
            foreach (LoadRun run in r.Runs) run.Profile = profile;
            r.Claims[0].Profile = profile;
            r.Environment.DevelopmentBuild = development;
            return r;
        }

        [Test]
        public void TheLimitCarriesTheProfileAndTheDevelopmentFlagThroughTheFileAndBack()
        {
            CapacityFile file = CapacityKit.AppliedFile(Profiled("rep-a", 40, "bots-mixed", development: true));
            Assert.AreEqual("bots-mixed", file.Limits[0].Profile);
            Assert.IsTrue(file.Limits[0].DevelopmentBuild);
            Assert.IsTrue(file.Limits[0].BotsOnly);
            CapacityFileLoadResult back = CapacityFile.Parse(file.ToJson(), CapacityKit.Context());
            Assert.AreEqual(CapacityFileState.Loaded, back.State, string.Join("; ", back.Errors));
            Assert.AreEqual("bots-mixed", back.File.Limits[0].Profile, "the profile comes from the digest-checked summary");
            Assert.IsTrue(back.File.Limits[0].DevelopmentBuild);
            Assert.AreEqual(file.ToJson(), back.File.ToJson());
        }

        [Test]
        public void TheSameProfileIsSupersededAndAnotherProfileStaysAndTheSmallestCeilingWins()
        {
            CapacityFile file = CapacityKit.AppliedFile(Profiled("rep-a", 40, "bots-mixed"));
            file = file.Apply(Profiled("rep-b", 200, "bots-movement"), CapacityKit.Context(), "t", "t").File;
            Assert.AreEqual(2, file.Limits.Count);
            Assert.AreEqual(32, CapacityGovernor.Effective(CapacityKit.PlayersNode(), 1000, file.Limits, 0.2));
            // measuring the mixed profile again moves ITS limit in either direction (here: down) and leaves the other one alone
            file = file.Apply(Profiled("rep-c", 30, "bots-mixed"), CapacityKit.Context(), "t", "t").File;
            Assert.AreEqual(2, file.Limits.Count);
            Assert.IsNull(file.Limits.FirstOrDefault(l => l.ReportId == "rep-a"), "the earlier mixed report was superseded");
            Assert.AreEqual(24, CapacityGovernor.Effective(CapacityKit.PlayersNode(), 1000, file.Limits, 0.2));
            // ... and the other direction (up) too, but only up to what the OTHER profile allows
            file = file.Apply(Profiled("rep-d", 400, "bots-mixed"), CapacityKit.Context(), "t", "t").File;
            Assert.AreEqual(160, CapacityGovernor.Effective(CapacityKit.PlayersNode(), 1000, file.Limits, 0.2), "movement 200 x 0.8 is now the smallest");
            CapacityDecision d = CapacityGovernor.Decide(CapacityKit.PlayersNode(), 1000, file.Limits, 0.2);
            Assert.AreEqual("bots-movement", d.ValidatedProfile);
            Assert.AreEqual(2, d.ValidatedLimitCount);
            StringAssert.Contains("bots-movement", d.Why);
            StringAssert.Contains("server-side bots without a connection", d.Why);
        }

        [Test]
        public void TheDoctorAndTheWhyTextLabelADevelopmentBuildAndBotEvidence()
        {
            CapacityFile file = CapacityKit.AppliedFile(Profiled("rep-a", 40, "bots-mixed", development: true));
            CapacityEvaluation ev = CapacityGovernor.Evaluate(CapacityKit.Class, new[] { new ConfiguredCapacity(CapacityUnit.Players, CapacityScope.Node, 1000) }, file.Limits, 0.2);
            string doctor = CapacityDoctor.Print(ev, CapacityFile.Parse(file.ToJson(), CapacityKit.Context()));
            StringAssert.Contains("DEVELOPMENT build", doctor);
            StringAssert.Contains("bots-mixed", doctor);
            StringAssert.Contains("NOT measured", doctor);
            // a non-bot profile is not labelled as bots
            CapacityFile real = CapacityKit.AppliedFile(Profiled("rep-r", 40, "real-clients"));
            CapacityEvaluation ev2 = CapacityGovernor.Evaluate(CapacityKit.Class, new[] { new ConfiguredCapacity(CapacityUnit.Players, CapacityScope.Node, 1000) }, real.Limits, 0.2);
            StringAssert.DoesNotContain("without a connection", CapacityDoctor.Print(ev2, null));
        }

        [Test]
        public void ApplyDropsTheOldestReportOfAnotherClassInsteadOfWritingAFileThatCannotBeRead()
        {
            CapacityFile file = CapacityFile.Empty;
            var warnings = new List<string>();
            for (int i = 0; i < CapacityFile.MaxReports + 3; i++)
            {
                string cls = "fixclass-" + i.ToString(CultureInfo.InvariantCulture);
                LoadReport rep = CapacityKit.Report("rep-" + i.ToString("00", CultureInfo.InvariantCulture));
                rep.Environment.MachineClass = cls;
                CapacityApplyResult r = file.Apply(rep, new CapacityFileContext(CapacityKit.Build, MachineClassSpec.Dedicated(cls)), "2026-01-" + (i + 1).ToString("00", CultureInfo.InvariantCulture) + "T00:00:00Z", "t");
                Assert.IsTrue(r.Ok, Codes(r.Reasons));
                warnings.AddRange(r.Warnings);
                file = r.File;
                Assert.LessOrEqual(file.Reports.Count, CapacityFile.MaxReports);
            }
            Assert.AreEqual(CapacityFile.MaxReports, file.Reports.Count);
            Assert.AreEqual(3, warnings.Count(w => w.Contains("oldest report")));
            Assert.IsNull(file.Reports.FirstOrDefault(x => x.ReportId == "rep-00"), "the oldest was dropped");
            Assert.IsNotNull(file.Reports.FirstOrDefault(x => x.ReportId == "rep-18"), "the newest is there");
            CapacityFileLoadResult back = CapacityFile.Parse(file.ToJson(), new CapacityFileContext(CapacityKit.Build, MachineClassSpec.Dedicated("fixclass-18")));
            Assert.AreEqual(CapacityFileState.Loaded, back.State, string.Join("; ", back.Errors));
        }

        [Test]
        public void ReportsOfTheSameClassAreDroppedOnlyAfterThoseOfOtherClasses()
        {
            // 16 reports of the target class (different profiles cannot make 16, so use distinct report ids of different classes except the last)
            CapacityFile file = CapacityFile.Empty;
            for (int i = 0; i < CapacityFile.MaxReports; i++)
            {
                LoadReport rep = CapacityKit.Report("rep-" + i.ToString("00", CultureInfo.InvariantCulture));
                rep.Environment.MachineClass = i == 7 ? CapacityKit.Class : "other-" + i.ToString(CultureInfo.InvariantCulture);
                if (i == 7)
                {
                    foreach (LoadRun run in rep.Runs) run.Profile = "bots-movement"; // another profile: the report applied last (profile mixed) does not supersede it
                    rep.Claims[0].Profile = "bots-movement";
                }
                var ctx = new CapacityFileContext(CapacityKit.Build, MachineClassSpec.Dedicated(rep.Environment.MachineClass));
                file = file.Apply(rep, ctx, "2026-01-01T00:00:00Z", "t").File;
            }
            LoadReport last = CapacityKit.Report("rep-99");
            CapacityApplyResult r = file.Apply(last, CapacityKit.Context(), "2026-01-02T00:00:00Z", "t");
            Assert.IsTrue(r.Ok);
            Assert.IsNotNull(r.File.Reports.FirstOrDefault(x => x.ReportId == "rep-07"), "a report of the new report's own class is the last to go");
            Assert.IsNull(r.File.Reports.FirstOrDefault(x => x.ReportId == "rep-00"));
        }

        // ------------------------------------------------------------------------------------------------ hostile error text

        [Test]
        public void TheErrorTextOfAHostileFileIsCleanedAtEverySite()
        {
            string name = "x" + "\\n" + "\\u001b[31mFORGED" + new string('A', 5000);
            string json = "{\"" + name + "\":1,\"" + name + "\":2}";
            Assert.IsFalse(LoadReportJson.Read(json).Errors.Any(e => e.Length > 400 || e.Any(c => c < 0x20)));
            Assert.IsFalse(CapacityFile.Parse(json, CapacityKit.Context()).Errors.Any(e => e.Length > 400 || e.Any(c => c < 0x20)));
        }

        // ------------------------------------------------------------------------------------------------ governor and live guard

        [Test]
        public void AnUnknownDimensionIsPassedThroughRoundedDownAndUnlimitedStaysUnlimited()
        {
            var dim = new CapacityDimension(CapacityUnit.Connections, CapacityScope.Hub, Class);
            Assert.AreEqual(75, CapacityGovernor.Effective(dim, 75.9, null, 0.2));
            Assert.AreEqual(0, CapacityGovernor.Effective(dim, 0, null, 0.2), "a configured zero stays zero");
            Assert.AreEqual(0, CapacityGovernor.Effective(dim, -5, null, 0.2), "a negative number is clamped to zero");
            Assert.AreEqual(double.MaxValue, CapacityGovernor.Effective(dim, double.PositiveInfinity, null, 0.2));
            Assert.AreEqual(double.MaxValue, CapacityGovernor.Effective(dim, double.NaN, null, 0.2));
            Assert.AreEqual(int.MaxValue, CapacityGovernor.Decide(dim, double.NaN, null, 0.2).EffectiveInt);
        }

        [Test]
        public void TheStatelessLiveGuardOverloadForgetsTheFactorButTheTrackerKeepsIt()
        {
            var v = new[] { new LoadSloVerdict("tick", LoadVerdictOutcome.Fail) };
            var ok = new[] { new LoadSloVerdict("tick", LoadVerdictOutcome.Pass) };
            var tracker = new LiveGuardTracker { BreachEvaluationsToLower = 1, HealthyEvaluationsToRecover = 1000 };
            double low = tracker.Step(v).Factor;
            Assert.Less(low, 1.0);
            Assert.AreEqual(low, tracker.Step(ok).Factor, "a clean reading does not restore the full limit");
            Assert.AreEqual(low, LiveGuard.Evaluate(ok, low, null).Factor, "the overload that is given the factor in force keeps it");
        }

        // ------------------------------------------------------------------------------------------------ ramp

        [Test]
        public void ARepeatThatBrokeAnObjectiveIsNotRecoveredAndAnInvalidRepeatStaysALowerBoundThatIsNotRepeatable()
        {
            var plan = new RampPlan(16, 3);
            int guard = 0;
            while (plan.TryNext(out PlannedRun pr) && ++guard < 50)
                plan.Record(pr, pr.Role == PlanRole.Confirm ? RunVerdict.Of(true, false, false) : RunVerdict.Of(false, true, false));
            Assert.AreEqual(RampOutcome.NotRecovered, plan.Outcome);
            Assert.AreEqual(BoundKind.Lower, plan.Bound);
            StringAssert.Contains("not repeatable", plan.Explanation);
            StringAssert.DoesNotContain("more may hold", plan.Explanation);

            plan = new RampPlan(16, 3);
            guard = 0;
            while (plan.TryNext(out PlannedRun pr) && ++guard < 50)
                plan.Record(pr, pr.Role == PlanRole.Confirm ? RunVerdict.Of(false, false, true) : RunVerdict.Of(false, true, false));
            Assert.AreEqual(RampOutcome.LowerBound, plan.Outcome);
            StringAssert.DoesNotContain("more may hold", plan.Explanation);
            StringAssert.Contains("refused", plan.Explanation);
        }

        // ------------------------------------------------------------------------------------------------ the builder

        [Test]
        public void AnInvalidRunAboveTheClaimIsLeftOutOfTheReportButOneAtOrBelowItStaysAndRefusesIt()
        {
            SessionFacts f = Facts();
            var plan = new RampPlan(16, 3);
            var runs = new List<LoadRun>();
            var shares = new List<double>();
            while (plan.TryNext(out PlannedRun pr))
            {
                LoadRun run = CapacityKit.Run("bots-movement", pr.Load, 33.4);
                run.Verdicts.Clear();
                run.Verdicts.Add(new LoadSloVerdict(LoadTestSlo.TickP99Id, LoadVerdictOutcome.Pass, 33.4));
                bool starve = pr.Load >= 32;
                run.Invalid = starve;
                run.InvalidReason = starve ? "the generator starved" : "";
                runs.Add(run);
                shares.Add(starve ? 0.9 : 0.1);
                plan.Record(pr, RunVerdict.Of(false, true, starve));
            }
            LoadReport report = LoadReportBuilder.Build(f, LoadProfile.Movement, runs, shares, plan);
            Assert.AreEqual(16, plan.ClaimLoad);
            Assert.IsFalse(report.Runs.Any(r => r.Load > 16), "the starved step is only in the sidecar");
            Assert.AreEqual(0.1, report.GeneratorCpuShare, 1e-9, "and its share does not count");
            Assert.AreEqual(0, Validate(report).Count, Codes(Validate(report)));
            // an invalid run AT the claim stays: the report is refused
            runs[2].Invalid = true;
            LoadReport refused = LoadReportBuilder.Build(f, LoadProfile.Movement, runs, shares, plan);
            Assert.IsTrue(ReportReasons.Has(Validate(refused), ReportReasons.RunFlagged));
        }

        // ------------------------------------------------------------------------------------------------ build id, slo, options

        [Test]
        public void TheBuildIdRuleNamesTheIdsThatNameNoBuild()
        {
            foreach (string bad in new[] { "unversioned", "v0.1.0", "v1.0", "v1.0.0", "", "  ", null })
                Assert.IsFalse(LoadTestBuildId.IsUsable(bad), "'" + bad + "'");
            foreach (string good in new[] { "v1.2.3", "9f2c1ab", "build-7", "v1.0.1" })
                Assert.IsTrue(LoadTestBuildId.IsUsable(good), good);
            StringAssert.Contains(LoadTestBuildId.EnvironmentVariable, LoadTestBuildId.Explain("unversioned"));
        }

        [Test]
        public void TheObjectiveDigestNamesTheThresholdsAndSeesAChange()
        {
            string a = LoadTestSlo.Digest(LoadTestSlo.BuildDefault(1000.0 / 30));
            Assert.AreEqual(64, a.Length);
            Assert.AreEqual(a, LoadTestSlo.Digest(LoadTestSlo.BuildDefault(1000.0 / 30)));
            Assert.AreNotEqual(a, LoadTestSlo.Digest(LoadTestSlo.BuildDefault(1000.0 / 60)));
            Assert.AreNotEqual(a, LoadTestSlo.Digest(null));
        }

        [Test]
        public void TheSharedClassOptionIsParsedAndDefaultsToDedicated()
        {
            Assert.IsFalse(LoadTestOptions.Parse(new[] { "-loadtest", "movement" }).SharedClass);
            Assert.IsTrue(LoadTestOptions.Parse(new[] { "-loadtest", "movement", "-sharedclass", "yes" }).SharedClass);
            Assert.IsFalse(LoadTestOptions.Parse(new[] { "-loadtest", "movement", "-sharedclass", "no" }).SharedClass);
            Assert.IsFalse(LoadTestOptions.Parse(new[] { "-loadtest", "movement", "-sharedclass", "maybe" }).IsValid);
        }

        // ------------------------------------------------------------------------------------------------ the frame histogram

        private static string VerdictFor(double tickMs, Func<int, double> frame, int frames = 1800)
        {
            long now = 0;
            var rec = new RunRecorder(new PlannedRun(16, PlanRole.Ascend, 1), LoadProfile.Movement, () => now);
            rec.BeginSteady(0);
            for (int i = 0; i < frames; i++)
                rec.AddFrame(frame(i));
            now = 60000;
            rec.EndSteady(60);
            return string.Join(",", LoadTestSlo.Evaluate(LoadTestSlo.BuildDefault(tickMs), rec.Metrics).Select(x => x.Id + ":" + x.Outcome));
        }

        [Test]
        public void TheFineFrameBoundsAreAscendingFineAndFewEnough()
        {
            double[] b = PerfHistogram.FineMillisecondBounds();
            for (int i = 1; i < b.Length; i++)
            {
                Assert.Greater(b[i], b[i - 1]);
                if (b[i - 1] > 1)
                    Assert.Less(b[i] / b[i - 1], 1.013, "no bucket wider than about 1.2 % above 1 ms");
            }
            Assert.GreaterOrEqual(b[b.Length - 1], 2000);
            Assert.Less(b.Length, 1000);
            Assert.AreEqual(b.Length, PerfHistogram.CreateFine().Bounds.Length);
        }

        [Test]
        public void TheObjectivesAreDecidedByTheFramesWhateverTheBucketEdgesAndTheBoundariesAreExact()
        {
            // every integer tick rate: a frame limiter that overshoots by up to 0.45 ms passes, a server whose frames are 30 % late fails the p99 objective and one that is 20 % late fails the median
            var rnd = new Random(7);
            for (int hz = 5; hz <= 240; hz++)
            {
                double tick = 1000.0 / hz;
                Assert.IsFalse(VerdictFor(tick, i => tick + 0.05 + rnd.NextDouble() * 0.4).Contains("Fail"), hz + " Hz healthy");
                Assert.IsTrue(VerdictFor(tick, i => tick * 1.30).Contains(LoadTestSlo.TickP99Id + ":Fail"), hz + " Hz at 1.30 x the tick");
                Assert.IsTrue(VerdictFor(tick, i => tick * 1.30).Contains(LoadTestSlo.TickP50Id + ":Fail"), hz + " Hz median at 1.30 x the tick");
            }
            // the boundary, to the resolution of the buckets (about 1.2 %): all frames at 1.22 x the tick pass p99 (limit 1.25 x), at 1.28 x fail it
            Assert.IsTrue(VerdictFor(1000.0 / 30, i => 1000.0 / 30 * 1.22).Contains(LoadTestSlo.TickP99Id + ":Pass"));
            Assert.IsTrue(VerdictFor(1000.0 / 30, i => 1000.0 / 30 * 1.28).Contains(LoadTestSlo.TickP99Id + ":Fail"));
            // and the median: 1.08 x passes (limit 1.10 x), 1.13 x fails
            Assert.IsTrue(VerdictFor(1000.0 / 30, i => 1000.0 / 30 * 1.08).Contains(LoadTestSlo.TickP50Id + ":Pass"));
            Assert.IsTrue(VerdictFor(1000.0 / 30, i => 1000.0 / 30 * 1.13).Contains(LoadTestSlo.TickP50Id + ":Fail"));
        }

        // ------------------------------------------------------------------------------------------------ the recorder

        private static RunRecorder Steady(LoadProfile profile, int load = 16)
        {
            long now = 0;
            var rec = new RunRecorder(new PlannedRun(load, PlanRole.Ascend, 1), profile, () => now);
            rec.BeginSteady(0);
            for (int i = 0; i < 1800; i++)
                rec.AddFrame(33.4);
            now = 60000;
            rec.EndSteady(60);
            rec.Bots.BotsAtSteadyStart = load;
            rec.Bots.BotsAtSteadyEnd = load;
            return rec;
        }

        // a run whose driver feeds the recorder every frame (as ServerBotPlayers.Tick does): load bots of which <active> are alive and acting, <runs> distinct dungeon runs, bots walking metresPerBotSecond
        private static RunRecorder Fed(LoadProfile profile, int load, double metresPerBotSecond, int runs = 0, int active = -1, Action<BotCounters> counters = null)
        {
            long now = 0;
            var rec = new RunRecorder(new PlannedRun(load, PlanRole.Ascend, 1), profile, () => now);
            rec.BeginSteady(0);
            int alive = active < 0 ? load : active;
            for (int i = 0; i < 1800; i++)
            {
                rec.AddFrame(33.4);
                rec.AddBotFrame(1.0 / 30, alive, runs, metresPerBotSecond * alive / 30.0);
            }
            now = 60000;
            rec.EndSteady(60);
            rec.Bots.BotsAtSteadyStart = load;
            rec.Bots.BotsAtSteadyEnd = load;
            counters?.Invoke(rec.Bots);
            return rec;
        }

        [Test]
        public void MovingBotsPassAndStandingBotsFailTheRun()
        {
            LoadRun ok = Fed(LoadProfile.Movement, 16, 2.0).Build(new List<LoadSloVerdict>(), 16);
            Assert.AreEqual(0, ok.Failures.Count, string.Join("; ", ok.Failures));
            Assert.AreEqual(16.0, ok.MeanActiveBots, 1e-6);
            LoadRun bad = Fed(LoadProfile.Movement, 16, 0.0).Build(new List<LoadSloVerdict>(), 16);
            Assert.IsTrue(bad.Failures.Any(x => x.Contains("did not move")), string.Join("; ", bad.Failures));
            // the boundary: 0.26 m/s passes, 0.2 fails; a combat bot that stands still while it fights is not asked to walk
            Assert.AreEqual(0, Fed(LoadProfile.Movement, 16, 0.26).Build(null, 16).Failures.Count);
            Assert.AreEqual(1, Fed(LoadProfile.Movement, 16, 0.2).Build(null, 16).Failures.Count);
            Assert.AreEqual(0, Fed(LoadProfile.Combat, 16, 0.0, counters: c => { c.AttackCalls = 100; c.AttacksStarted = 50; }).Build(null, 16).Failures.Count);
        }

        [Test]
        public void ACombatRunWithoutAStartedAttackAndADungeonRunWithoutAnEntryFail()
        {
            var combat = Steady(LoadProfile.Combat);
            combat.Bots.AttackCalls = 960;
            combat.Bots.NoWeaponAttempts = 960;
            Assert.IsTrue(combat.Build(null, 16).Failures.Any(x => x.Contains("no bot ever started an attack")));
            var fine = Steady(LoadProfile.Combat);
            fine.Bots.AttackCalls = 960;
            fine.Bots.AttacksStarted = 400;
            Assert.AreEqual(0, fine.Build(null, 16).Failures.Count);
            var dungeon = Steady(LoadProfile.Dungeon);
            dungeon.Bots.PortalRefusals = 300;
            Assert.IsTrue(dungeon.Build(null, 16).Failures.Any(x => x.Contains("no bot ever entered a dungeon")));
            // a driver that feeds the recorder and sees no attack at all fails a combat run too (no mob in range is also "the profile did not happen")
            Assert.IsTrue(Fed(LoadProfile.Combat, 16, 1.0).Build(null, 16).Failures.Any(x => x.Contains("no bot ever started an attack")));
        }

        [Test]
        public void TheRunsOfADungeonLoadAreDistinctRunsNotBots()
        {
            LoadRun shared = Fed(LoadProfile.Dungeon, 8, 1.0, runs: 1, counters: c => c.PortalEntries = 40).Build(null, 8); // eight bots, one shared run
            Assert.IsTrue(shared.Invalid, "bots sharing one run are one run");
            StringAssert.Contains("distinct dungeon runs", shared.InvalidReason);
            Assert.IsFalse(Fed(LoadProfile.Dungeon, 8, 1.0, runs: 8, counters: c => c.PortalEntries = 40).Build(null, 8).Invalid);
        }

        [Test]
        public void DeadBotsLowerTheMeanActiveBotsAndTheRunIsInvalidBelowNinetyFivePercent()
        {
            LoadRun r = Fed(LoadProfile.Movement, 20, 2.0, active: 18).Build(null, 20); // 90 %
            Assert.AreEqual(18.0, r.MeanActiveBots, 1e-6);
            Assert.IsTrue(r.Invalid);
            Assert.IsFalse(Fed(LoadProfile.Movement, 20, 2.0, active: 19).Build(null, 20).Invalid, "95 %: the boundary passes");
        }

        [Test]
        public void TheLoadOfARunIsTheNumberOfBotsReallyAliveAtTheStartAndTheEnd()
        {
            var rec = Steady(LoadProfile.Movement, 32);
            rec.Bots.BotsAtSteadyStart = 32;
            rec.Bots.BotsAtSteadyEnd = 31;
            Assert.AreEqual(31, rec.Build(null, 32).Load);
            rec.Bots.BotsAtSteadyStart = 30;
            Assert.AreEqual(30, rec.Build(null, 32).Load);
            rec.Bots.BotsAtSteadyStart = 0;
            rec.Bots.BotsAtSteadyEnd = 0;
            Assert.AreEqual(32, rec.Build(null, 32).Load, "0 = not recorded: the planned load stays");
        }

        [Test]
        public void TheFirstBotExceptionFailsTheRunOnceAndTheRestAreCounted()
        {
            var rec = Steady(LoadProfile.Movement);
            rec.NoteBotException("NullReferenceException: x");
            Assert.AreEqual(1, rec.Build(null, 16).Failures.Count);
            rec.NoteBotException("again");
            rec.NoteBotException("again");
            LoadRun run = rec.Build(null, 16);
            Assert.AreEqual(3, rec.Bots.BotExceptions);
            Assert.IsTrue(run.Failures.Any(x => x.Contains("exceptions in the bot loop")));
        }

        [Test]
        public void TheGeneratorShareIsTheLargerOfTheWallShareAndTheProcessCpuShare()
        {
            long now = 0;
            var rec = new RunRecorder(new PlannedRun(16, PlanRole.Ascend, 1), LoadProfile.Movement, () => now);
            rec.BeginSteady(0);
            rec.AddGeneratorMs(6000);
            for (int s = 0; s < 60; s++)
                rec.AddSample(new PerfSample { AtSeconds = s, Frames = 30, FrameMsMean = 33.3, FrameMsMax = 34, ProcessCpuCores = 1.0 });
            now = 60000;
            rec.EndSteady(60);
            Assert.AreEqual(0.1, rec.GeneratorShare, 1e-9, "6 s of 60 s wall = 6 s of 60 cpu-seconds: both 10 %");
            var capped = new RunRecorder(new PlannedRun(16, PlanRole.Ascend, 1), LoadProfile.Movement, () => now);
            now = 0;
            capped.BeginSteady(0);
            capped.AddGeneratorMs(6000);
            for (int s = 0; s < 60; s++)
                capped.AddSample(new PerfSample { AtSeconds = s, Frames = 30, FrameMsMean = 33.3, FrameMsMax = 34, ProcessCpuCores = 0.1 });
            now = 60000;
            capped.EndSteady(60);
            Assert.AreEqual(1.0, capped.GeneratorShare, 1e-9, "6 s of the 6 cpu-seconds the process used");
        }

        // ------------------------------------------------------------------------------------------------ bot slots

        [Test]
        public void TheSlotsOfARunStartAtZeroAgainSoEveryRunAtTheSameLoadHasTheSameMix()
        {
            var differing = new List<string>();
            for (int n = 4; n <= 64; n++)
            {
                int[] steps = RampPlan.BuildSteps(n);
                int top = steps[steps.Length - 1];
                var slots = new BotSlots();
                var mixes = new List<string>();
                foreach (int load in new List<int>(steps) { top, top })
                {
                    slots.BeginRun();
                    int d = 0, c = 0, m = 0;
                    for (int i = 0; i < load; i++)
                    {
                        BotRole role = BotMix.RoleFor(LoadProfile.Mixed, slots.Next());
                        if (role == BotRole.Dungeon) d++;
                        else if (role == BotRole.Combat) c++;
                        else m++;
                    }
                    if (load == top)
                        mixes.Add(m + "/" + c + "/" + d);
                }
                if (mixes.Distinct().Count() > 1)
                    differing.Add("N=" + n + ": " + string.Join(" , ", mixes));
            }
            Assert.IsEmpty(differing, string.Join("\n", differing.Take(5)));
            var s2 = new BotSlots();
            Assert.AreEqual(0, s2.Next());
            Assert.AreEqual(1, s2.Next());
            Assert.AreEqual(2, s2.Count);
            s2.BeginRun();
            Assert.AreEqual(0, s2.Next());
        }

        // ------------------------------------------------------------------------------------------------ the safe writer

        private static string TempDir()
        {
            string dir = Path.Combine(Path.GetTempPath(), "capfix-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        [Test]
        public void TheSafeWriterWritesReplacesCreatesFoldersAndLeavesNoTemporaryFile()
        {
            string dir = TempDir();
            try
            {
                string path = Path.Combine(dir, "sub", "a", "report.json");
                Assert.IsTrue(SafeFileWriter.TryWrite(path, "one", out string full, out string error), error);
                Assert.AreEqual(Path.GetFullPath(path), full);
                Assert.AreEqual("one", File.ReadAllText(path));
                Assert.IsTrue(SafeFileWriter.TryWrite(path, "two", out _, out error), error);
                Assert.AreEqual("two", File.ReadAllText(path));
                Assert.AreEqual(new[] { "report.json" }, Directory.GetFileSystemEntries(Path.GetDirectoryName(path)).Select(Path.GetFileName).ToArray(), "no temporary file is left behind");
                byte[] bytes = File.ReadAllBytes(path);
                Assert.AreNotEqual(0xEF, bytes[0], "no byte order mark");
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        [Test]
        public void TheSafeWriterRefusesADirectoryADeviceAndANullPath()
        {
            string dir = TempDir();
            try
            {
                Assert.IsFalse(SafeFileWriter.TryResolve(dir, out _, out string error));
                StringAssert.Contains("directory", error);
                Assert.IsFalse(SafeFileWriter.TryResolve("/dev/null", out _, out error));
                Assert.IsFalse(SafeFileWriter.TryResolve("", out _, out error));
                Assert.IsFalse(SafeFileWriter.TryResolve(null, out _, out error));
                Assert.IsFalse(SafeFileWriter.TryWrite(dir, "x", out _, out error));
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        [Test]
        public void TheSafeWriterNeverFollowsALinkAtTheTargetOrAtAPredictableTemporaryName()
        {
            if (Path.DirectorySeparatorChar != '/')
                Assert.Ignore("symbolic links are made with ln on a Unix system here");
            string dir = TempDir();
            try
            {
                string victim = Path.Combine(dir, "victim.txt");
                File.WriteAllText(victim, "precious");
                string link = Path.Combine(dir, "report.json");
                if (!Ln(victim, link))
                    Assert.Ignore("ln is not available");
                Assert.IsFalse(SafeFileWriter.TryWrite(link, "overwritten", out _, out string error), "a link at the target is refused");
                StringAssert.Contains("symbolic link", error);
                Assert.AreEqual("precious", File.ReadAllText(victim));
                // the OLD design wrote "<target>.tmp": a link planted there must not be followed either
                string other = Path.Combine(dir, "other.json");
                Assert.IsTrue(Ln(victim, other + ".tmp"));
                Assert.IsTrue(SafeFileWriter.TryWrite(other, "fresh", out _, out error), error);
                Assert.AreEqual("precious", File.ReadAllText(victim), "the planted link at the predictable temporary name was not written through");
                Assert.AreEqual("fresh", File.ReadAllText(other));
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        private static bool Ln(string target, string link)
        {
            try
            {
                var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ln", "-s \"" + target + "\" \"" + link + "\"") { UseShellExecute = false, RedirectStandardError = true });
                p.WaitForExit(5000);
                return p.ExitCode == 0 && File.Exists(link);
            }
            catch (Exception)
            {
                return false;
            }
        }

        // ------------------------------------------------------------------------------------------------ the profile note

        [Test]
        public void TheKitSummaryHoldsMeansNotSaturatedAndNamesTheSnapshotWorkAndAnUnusableBuild()
        {
            var plan = new RampPlan(16, 3);
            var runs = new List<LoadRun>();
            while (plan.TryNext(out PlannedRun pr))
            {
                runs.Add(CapacityKit.Run("bots-movement", pr.Load, 33.4));
                plan.Record(pr, RunVerdict.Of(false, true, false));
            }
            SessionFacts f = Facts();
            f.BuildId = "unversioned";
            string text = LoadTestSummary.Build(LoadTestOptions.Parse(new[] { "-loadtest", "movement", "-machineclass", Class }), f, plan, runs, new List<PlannedRun>(), new[] { "build_id: x" }, LoadTestExit.ReportRefused, "r.json");
            StringAssert.Contains("not yet saturated", text);
            StringAssert.Contains("NO HEADROOM", text);
            StringAssert.Contains("snapshots", text);
            StringAssert.Contains("NOT A USABLE BUILD ID", text);
            f.TargetFrameRate = 100;
            StringAssert.Contains("THE FRAME CAP IS NOT THE TICK RATE", LoadTestSummary.Build(LoadTestOptions.Parse(new[] { "-loadtest", "movement" }), f, plan, runs, new List<PlannedRun>(), new string[0], LoadTestExit.Ok, "r.json"));
        }
    }
}
#endif
