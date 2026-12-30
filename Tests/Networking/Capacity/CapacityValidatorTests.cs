#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using GameNet.Capacity;
using NUnit.Framework;

namespace GameNet.Tests
{
    public class CapacityValidatorTests
    {
        private static IReadOnlyList<string> V(LoadReport r, ValidationOptions o = null, string build = CapacityKit.Build, MachineClassSpec target = null) =>
            LoadReportValidator.Validate(r, build, target ?? CapacityKit.Dedicated, o);

        private static void AssertOnly(IReadOnlyList<string> reasons, string code)
        {
            Assert.IsTrue(ReportReasons.Has(reasons, code), "expected reason '" + code + "' in: " + string.Join(" | ", reasons));
            foreach (string r in reasons)
                StringAssert.StartsWith(code + ":", r, "unexpected extra reason: " + r);
        }

        [Test]
        public void TheFixtureReportIsValid()
        {
            Assert.IsEmpty(V(CapacityKit.Report()), string.Join(" | ", V(CapacityKit.Report())));
            Assert.IsEmpty(V(CapacityKit.Report(bound: BoundKind.Known)), "a known claim with a run above it that breached an objective has its evidence");
        }

        [Test]
        public void ThePolicyNumbersAreNamedAndHaveTheDesignValues()
        {
            Assert.AreEqual(3, LoadReportValidator.MinRuns);
            Assert.AreEqual(0.15, LoadReportValidator.MaxCoefficientOfVariation);
            Assert.AreEqual(0.70, LoadReportValidator.MaxGeneratorCpuShare);
            Assert.AreEqual(0.5, LoadReportValidator.MaxLoadAveragePerCore);
            Assert.AreEqual(60, LoadReportValidator.MinRunDurationSeconds);
        }

        [Test]
        public void ANullReportIsInvalid()
        {
            Assert.IsNotEmpty(LoadReportValidator.Validate(null, CapacityKit.Build, CapacityKit.Dedicated));
            Assert.IsNotEmpty(LoadReportValidator.ValidateSummary(null, CapacityKit.Build, CapacityKit.Dedicated));
        }

        [Test]
        public void SchemaMismatch()
        {
            LoadReport r = CapacityKit.Report();
            r.Schema = 2;
            AssertOnly(V(r), ReportReasons.Schema);
        }

        [Test]
        public void BuildMismatchMissingAndUnknownExpected()
        {
            AssertOnly(V(CapacityKit.Report(), null, "another-build"), ReportReasons.BuildId);
            LoadReport r = CapacityKit.Report();
            r.BuildId = "  ";
            AssertOnly(V(r), ReportReasons.BuildId);
            AssertOnly(V(CapacityKit.Report(), null, ""), ReportReasons.BuildId);
            AssertOnly(V(CapacityKit.Report(), null, null), ReportReasons.BuildId);
        }

        [Test]
        public void EveryBlankEnvironmentFieldIsNamed()
        {
            var edits = new Dictionary<string, Action<EnvironmentDescriptor>>
            {
                { "os", e => e.Os = " " },
                { "cpuModel", e => e.CpuModel = "" },
                { "logicalCores", e => e.LogicalCores = 0 },
                { "ramMb", e => e.RamMb = 0 },
                { "machineClass", e => e.MachineClass = "" },
                { "unityVersion", e => e.UnityVersion = "" },
                { "scriptingBackend", e => e.ScriptingBackend = null },
            };
            foreach (KeyValuePair<string, Action<EnvironmentDescriptor>> kv in edits)
            {
                LoadReport r = CapacityKit.Report();
                kv.Value(r.Environment);
                IReadOnlyList<string> reasons = V(r);
                Assert.IsTrue(ReportReasons.Has(reasons, ReportReasons.Environment), kv.Key);
                Assert.IsTrue(reasons.Any(x => x.Contains(kv.Key)), kv.Key + ": " + string.Join(" | ", reasons));
            }
        }

        [Test]
        public void TheUnityFieldsAreRequiredOnlyForNodeAndRunClaims_NotForAHubOnlyReport()
        {
            LoadReport r = CapacityKit.Report();
            r.Environment.UnityVersion = "";
            r.Environment.ScriptingBackend = "";
            Assert.IsTrue(ReportReasons.Has(V(r), ReportReasons.Environment), "a node claim is a Unity number");
            foreach (LoadRun run in r.Runs)
                run.Scope = CapacityScope.Hub;
            r.Claims[0].Scope = CapacityScope.Hub;
            Assert.IsEmpty(V(r), "a hub claim does not need a Unity version: " + string.Join(" | ", V(r)));
        }

        [Test]
        public void CalibrationMissingZeroOrNegative()
        {
            foreach (double c in new[] { 0, -5, double.NaN })
            {
                LoadReport r = CapacityKit.Report();
                r.CalibrationMs = c;
                Assert.IsTrue(ReportReasons.Has(V(r), ReportReasons.Calibration), "calibration " + c);
            }
        }

        [Test]
        public void ACalibrationThatShowsTheMachineIsNowMuchSlowerRefusesTheReport()
        {
            LoadReport r = CapacityKit.Report(); // 120 ms
            Assert.IsEmpty(V(r, new ValidationOptions { CurrentCalibrationMs = 0 }));
            Assert.IsEmpty(V(r, new ValidationOptions { CurrentCalibrationMs = 120 * 1.25 }));
            Assert.IsEmpty(V(r, new ValidationOptions { CurrentCalibrationMs = 60 }), "a faster machine is fine");
            AssertOnly(V(r, new ValidationOptions { CurrentCalibrationMs = 120 * 1.26 }), ReportReasons.CalibrationDrift);
        }

        [Test]
        public void FewerThanThreeRuns()
        {
            LoadReport r = CapacityKit.Report();
            r.Runs.RemoveRange(1, 3); // one run left
            IReadOnlyList<string> reasons = V(r);
            Assert.IsTrue(ReportReasons.Has(reasons, ReportReasons.Runs));
            Assert.IsTrue(ReportReasons.Has(reasons, ReportReasons.HeadlineRuns));
        }

        [Test]
        public void ThreeRunsButOnlyTwoAtTheClaimedLoad()
        {
            LoadReport r = CapacityKit.Report();
            r.Runs[2].Load = 19; // now: 2 at 20, one at 19, one at 30
            AssertOnly(V(r), ReportReasons.HeadlineRuns);
        }

        [Test]
        public void TheCoefficientOfVariationIsGatedAt15Percent()
        {
            LoadReport ok = CapacityKit.Report();
            ok.Runs[0].Tick = Ticks(10); ok.Runs[1].Tick = Ticks(11); ok.Runs[2].Tick = Ticks(12); // CV = 0.0909
            Assert.IsEmpty(V(ok));
            LoadReport bad = CapacityKit.Report();
            bad.Runs[0].Tick = Ticks(10); bad.Runs[1].Tick = Ticks(12); bad.Runs[2].Tick = Ticks(14); // CV = 0.1667
            AssertOnly(V(bad), ReportReasons.Cv);
            // exactly at the boundary is allowed: values 100 +- 15 -> sd = 15, mean = 100 -> CV = 0.15 (computed with the sample standard deviation)
            LoadReport edge = CapacityKit.Report();
            edge.Runs[0].Tick = Ticks(85); edge.Runs[1].Tick = Ticks(100); edge.Runs[2].Tick = Ticks(115);
            Assert.IsEmpty(V(edge), "CV of exactly 15 % is not over the limit: " + string.Join(" | ", V(edge)));
            LoadReport over = CapacityKit.Report();
            over.Runs[0].Tick = Ticks(85); over.Runs[1].Tick = Ticks(100); over.Runs[2].Tick = Ticks(116);
            AssertOnly(V(over), ReportReasons.Cv);
        }

        private static TickStats Ticks(double p99) => new TickStats { P50Ms = p99 / 4, P95Ms = p99 / 2, P99Ms = p99, MaxMs = p99 * 2 };

        [Test]
        public void TheCvOfAllZeroTickTimesCannotBeComputed()
        {
            LoadReport r = CapacityKit.Report();
            for (int i = 0; i < 3; i++)
                r.Runs[i].Tick = new TickStats();
            Assert.IsTrue(ReportReasons.Has(V(r), ReportReasons.Cv));
        }

        [Test]
        public void GeneratorCpuShareIsGatedAt70Percent()
        {
            LoadReport r = CapacityKit.Report();
            r.GeneratorCpuShare = 0.70;
            Assert.IsEmpty(V(r));
            r.GeneratorCpuShare = 0.71;
            AssertOnly(V(r), ReportReasons.GeneratorCpu);
            r.GeneratorCpuShare = -0.1;
            AssertOnly(V(r), ReportReasons.GeneratorCpu);
            r.GeneratorCpuShare = 1.5;
            AssertOnly(V(r), ReportReasons.GeneratorCpu);
        }

        [Test]
        public void LoadAverageAtStartIsGatedAtHalfTheCores()
        {
            LoadReport r = CapacityKit.Report(); // 8 cores
            r.LoadAverageAtStart = 4.0;
            Assert.IsEmpty(V(r));
            r.LoadAverageAtStart = 4.01;
            AssertOnly(V(r), ReportReasons.LoadAverage);
            r.LoadAverageAtStart = -1; // not measured
            AssertOnly(V(r), ReportReasons.LoadAverage);
            r.LoadAverageAtStart = double.NaN;
            Assert.IsTrue(ReportReasons.Has(V(r), ReportReasons.LoadAverage));
        }

        [Test]
        public void TheMachineClassMustMatchTheTargetExactly()
        {
            Assert.IsEmpty(V(CapacityKit.Report()));
            AssertOnly(V(CapacityKit.Report(), null, CapacityKit.Build, MachineClassSpec.Dedicated("other-class")), ReportReasons.MachineClass);
            AssertOnly(V(CapacityKit.Report(), null, CapacityKit.Build, MachineClassSpec.Dedicated(CapacityKit.Class.ToUpperInvariant())), ReportReasons.MachineClass);
            AssertOnly(V(CapacityKit.Report(), null, CapacityKit.Build, MachineClassSpec.Dedicated("")), ReportReasons.MachineClass);
            Assert.IsTrue(ReportReasons.Has(LoadReportValidator.Validate(CapacityKit.Report(), CapacityKit.Build, "other"), ReportReasons.MachineClass), "the string overload");
        }

        [Test]
        public void AContainerOrVmNeverValidatesADedicatedClass_ButMayValidateASharedOne()
        {
            LoadReport r = CapacityKit.Report();
            r.Environment.ContainerOrVm = true;
            AssertOnly(V(r), ReportReasons.Container);
            Assert.IsEmpty(V(r, null, CapacityKit.Build, MachineClassSpec.Shared(CapacityKit.Class)));
        }

        [Test]
        public void ARunFlaggedInvalidOrWithFailuresMakesTheReportInvalid()
        {
            LoadReport a = CapacityKit.Report();
            a.Runs[1].Invalid = true;
            a.Runs[1].InvalidReason = "generator starved";
            AssertOnly(V(a), ReportReasons.RunFlagged);
            LoadReport b = CapacityKit.Report();
            b.Runs[3].Failures.Add("disconnect storm");
            AssertOnly(V(b), ReportReasons.RunFlagged);
        }

        [Test]
        public void ALowerBoundCannotBeUsedForAKnownClaim()
        {
            ValidationOptions needKnown = new ValidationOptions { RequiredBound = BoundKind.Known };
            AssertOnly(V(CapacityKit.Report(bound: BoundKind.Lower), needKnown), ReportReasons.Bound);
            Assert.IsEmpty(V(CapacityKit.Report(bound: BoundKind.Known), needKnown));
            Assert.IsEmpty(V(CapacityKit.Report(bound: BoundKind.Lower), new ValidationOptions { RequiredBound = BoundKind.Lower }));
        }

        [Test]
        public void AKnownClaimWithoutARunThatBreachedAnObjectiveAboveItIsNotKnown()
        {
            LoadReport r = CapacityKit.Report(bound: BoundKind.Known);
            r.Runs.RemoveAt(3); // the knee run
            r.Runs.Add(CapacityKit.Run("mixed", 30, 12, true)); // above, but it held: no knee
            AssertOnly(V(r), ReportReasons.Bound);
            LoadReport other = CapacityKit.Report(bound: BoundKind.Known);
            other.Runs[3].Profile = "different"; // the breach was another profile
            AssertOnly(V(other), ReportReasons.Bound);
            LoadReport below = CapacityKit.Report(bound: BoundKind.Known);
            below.Runs[3].Load = 15; // a breach BELOW the claim contradicts it (see the headline test) but is no evidence of a knee above
            Assert.IsTrue(ReportReasons.Has(V(below), ReportReasons.Bound));
        }

        [Test]
        public void NonFiniteAndNegativeNumbersAndOutOfOrderPercentilesAreInvalid()
        {
            var edits = new List<Action<LoadReport>>
            {
                r => r.Runs[0].Tick.P99Ms = double.NaN,
                r => r.Runs[0].Tick.P50Ms = double.PositiveInfinity,
                r => r.Runs[1].Operations[0].CpuMsPerOp = -1,
                r => r.Runs[1].MemoryMbPeak = 1, // below start and end
                r => r.Runs[2].BytesPerSecondUpTotal = double.NegativeInfinity,
                r => r.Runs[2].Tick = new TickStats { P50Ms = 5, P95Ms = 4, P99Ms = 10, MaxMs = 20 },
                r => r.Runs[2].Operations[0].P95Ms = 0.1,
                r => r.Runs[0].Operations[0].Count = -3,
                r => r.CalibrationMs = double.PositiveInfinity,
                r => r.Runs[0].DurationSeconds = double.NaN,
                r => r.Runs[0].Verdicts[0].Observed = double.PositiveInfinity,
                r => r.Claims[0].Value = double.NaN,
            };
            for (int i = 0; i < edits.Count; i++)
            {
                LoadReport r = CapacityKit.Report();
                edits[i](r);
                Assert.IsNotEmpty(V(r), "edit " + i);
            }
        }

        [Test]
        public void ARunShorterThanTheMinimumIsInvalid()
        {
            LoadReport r = CapacityKit.Report();
            r.Runs[0].DurationSeconds = 60;
            Assert.IsEmpty(V(r));
            r.Runs[0].DurationSeconds = 59.9;
            AssertOnly(V(r), ReportReasons.Duration);
        }

        [Test]
        public void AReportWithNoClaimsOrBadClaimsIsInvalid()
        {
            LoadReport none = CapacityKit.Report();
            none.Claims.Clear();
            AssertOnly(V(none), ReportReasons.Claims);
            LoadReport zero = CapacityKit.Report();
            zero.Claims[0].Value = 0;
            Assert.IsTrue(ReportReasons.Has(V(zero), ReportReasons.Claims));
            LoadReport dup = CapacityKit.Report();
            dup.Claims.Add(new LoadClaim { Unit = CapacityUnit.Players, Scope = CapacityScope.Node, Value = 20, Bound = BoundKind.Lower, Profile = "mixed" });
            Assert.IsTrue(ReportReasons.Has(V(dup), ReportReasons.Claims));
            LoadReport noProfile = CapacityKit.Report();
            noProfile.Claims[0].Profile = "";
            Assert.IsTrue(ReportReasons.Has(V(noProfile), ReportReasons.Claims));
        }

        [Test]
        public void TheHeadlineRunsMustProveTheClaim()
        {
            LoadReport failing = CapacityKit.Report();
            failing.Runs[1].Verdicts[0].Outcome = LoadVerdictOutcome.Fail;
            AssertOnly(V(failing), ReportReasons.Headline);
            LoadReport blind = CapacityKit.Report();
            blind.Runs[1].Verdicts.Clear();
            blind.Runs[1].Verdicts.Add(new LoadSloVerdict("x", LoadVerdictOutcome.NoData));
            AssertOnly(V(blind), ReportReasons.Headline);
        }

        [Test]
        public void SeveralProblemsAreAllListed_AndAReportIsValidOnlyWhenTheListIsEmpty()
        {
            LoadReport r = CapacityKit.Report();
            r.CalibrationMs = 0;
            r.GeneratorCpuShare = 0.9;
            r.Environment.ContainerOrVm = true;
            IReadOnlyList<string> reasons = V(r);
            Assert.GreaterOrEqual(reasons.Count, 3);
            Assert.IsFalse(LoadReportValidator.IsValid(r, CapacityKit.Build, CapacityKit.Dedicated));
            Assert.IsTrue(LoadReportValidator.IsValid(CapacityKit.Report(), CapacityKit.Build, CapacityKit.Dedicated));
        }

        [Test]
        public void TheValidatorNeverThrowsOnABrokenModel()
        {
            var r = new LoadReport { Environment = null, Runs = null, Claims = null };
            Assert.DoesNotThrow(() => LoadReportValidator.Validate(r, "b", CapacityKit.Dedicated));
            var r2 = CapacityKit.Report();
            r2.Runs.Add(null);
            r2.Claims.Add(null);
            r2.Runs[0].Operations.Add(null);
            r2.Runs[0].Verdicts.Add(null);
            r2.Runs[0].Failures.Add(null);
            r2.Runs[1].Tick = null;
            IReadOnlyList<string> reasons = null;
            Assert.DoesNotThrow(() => reasons = LoadReportValidator.Validate(r2, CapacityKit.Build, CapacityKit.Dedicated));
            Assert.IsNotEmpty(reasons);
        }

        [Test]
        public void TheSameVerdictIsReachedFromTheSummary()
        {
            LoadReport r = CapacityKit.Report();
            r.GeneratorCpuShare = 0.9;
            LoadReportSummary s = LoadReportSummary.From(r);
            CollectionAssert.AreEquivalent(
                V(r).Select(x => x.Substring(0, x.IndexOf(':'))).Distinct().ToArray(),
                LoadReportValidator.ValidateSummary(s, CapacityKit.Build, CapacityKit.Dedicated).Select(x => x.Substring(0, x.IndexOf(':'))).Distinct().ToArray());
        }

        [Test]
        public void Property_ARandomlyBrokenValidReportIsNeverValidUnlessEveryPolicyHolds()
        {
            var rnd = new Random(99);
            for (int i = 0; i < 3000; i++)
            {
                LoadReport r = CapacityKit.Report();
                r.GeneratorCpuShare = rnd.NextDouble() * 1.2 - 0.1;
                r.LoadAverageAtStart = rnd.NextDouble() * 8 - 1;
                r.CalibrationMs = rnd.Next(0, 3) == 0 ? 0 : 50 + rnd.NextDouble() * 100;
                r.Environment.ContainerOrVm = rnd.Next(4) == 0;
                for (int k = 0; k < 3; k++)
                {
                    r.Runs[k].Tick = Ticks(5 + rnd.NextDouble() * 10);
                    r.Runs[k].DurationSeconds = rnd.Next(5) == 0 ? 30 : 120;
                }
                bool expected = r.GeneratorCpuShare >= 0 && r.GeneratorCpuShare <= 0.70
                    && r.LoadAverageAtStart >= 0 && r.LoadAverageAtStart <= 4.0
                    && r.CalibrationMs > 0 && !r.Environment.ContainerOrVm
                    && r.Runs.Take(3).All(x => x.DurationSeconds >= 60)
                    && Cv(r.Runs.Take(3).Select(x => x.Tick.P99Ms).ToArray()) <= 0.15;
                Assert.AreEqual(expected, V(r).Count == 0, "case " + i + ": " + string.Join(" | ", V(r)));
            }
        }

        private static double Cv(double[] v)
        {
            double mean = v.Average();
            double sq = v.Sum(x => (x - mean) * (x - mean));
            return Math.Sqrt(sq / (v.Length - 1)) / mean;
        }
    }
}
#endif
