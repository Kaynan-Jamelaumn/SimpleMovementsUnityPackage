#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using GameNet.Capacity;
using GameNet.Diagnostics;
using GameNet.Telemetry;
using NUnit.Framework;

namespace GameNet.Tests
{
    public class CapacityCalibrationTests
    {
        [Test]
        public void TheCalibrationReturnsAFinitePositiveNumberOfMilliseconds()
        {
            double ms = CalibrationBenchmark.Run(200_000, 3);
            Assert.Greater(ms, 0);
            Assert.IsFalse(double.IsNaN(ms) || double.IsInfinity(ms));
            Assert.Less(ms, 60_000);
        }

        [Test]
        public void TheWorkloadIsDeterministic_AndItDependsOnTheIterationCount()
        {
            Assert.AreEqual(CalibrationBenchmark.Checksum(50_000), CalibrationBenchmark.Checksum(50_000));
            Assert.AreNotEqual(CalibrationBenchmark.Checksum(50_000), CalibrationBenchmark.Checksum(50_001));
            Assert.AreNotEqual(CalibrationBenchmark.Checksum(1), CalibrationBenchmark.Checksum(2));
        }

        [Test]
        public void MoreWorkTakesLonger()
        {
            double small = CalibrationBenchmark.Run(100_000, 5);
            double big = CalibrationBenchmark.Run(4_000_000, 5);
            Assert.Greater(big, small, "40 times the iterations must take longer (small " + small + " ms, big " + big + " ms)");
        }

        [Test]
        public void NonsenseArgumentsAreClamped()
        {
            Assert.Greater(CalibrationBenchmark.Run(0, 0), 0);
            Assert.Greater(CalibrationBenchmark.Run(-5, -5), 0);
            Assert.AreEqual(6_000_000, CalibrationBenchmark.FixedIterations);
            Assert.AreEqual(5, CalibrationBenchmark.Repetitions);
        }

        [Test]
        public void TheDefaultRunTakesAFewHundredMillisecondsAtMost_OnThisContainer()
        {
            // a measurement of the loop on the test machine (4-core shared container, .NET 8 JIT): it only guards that the default is not absurdly long; the number itself means nothing outside this machine
            var sw = System.Diagnostics.Stopwatch.StartNew();
            double ms = CalibrationBenchmark.Run();
            sw.Stop();
            TestContext.Out.WriteLine("CalibrationBenchmark.Run() = " + ms.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + " ms (whole call " + sw.ElapsedMilliseconds + " ms) on a shared 4-core container, .NET JIT");
            Assert.Greater(ms, 0);
            Assert.Less(sw.ElapsedMilliseconds, 20_000);
        }
    }

    // These tests also cover the obsolete one-shot LiveGuard.Evaluate(verdicts) on purpose.
#pragma warning disable CS0618
    public class CapacityLiveGuardTests
    {
        private static LoadSloVerdict V(string id, LoadVerdictOutcome o) => new LoadSloVerdict(id, o, 1);

        [Test]
        public void NoBreachChangesNothing()
        {
            LiveGuardResult r = LiveGuard.Evaluate(new[] { V("a", LoadVerdictOutcome.Pass), V("b", LoadVerdictOutcome.NoData) });
            Assert.IsFalse(r.Breached);
            Assert.AreEqual(1.0, r.Factor);
            Assert.AreEqual(2, r.Considered);
            Assert.IsNull(LiveGuard.ToLimit(CapacityGovernor.Decide(CapacityKit.PlayersNode(), 64, null, 0.2), r, "t"));
        }

        [Test]
        public void ABreachLowersByOneStepAndNeverBelowTheFloor()
        {
            LiveGuardResult r = LiveGuard.Evaluate(new[] { V("tick", LoadVerdictOutcome.Fail) });
            Assert.IsTrue(r.Breached);
            Assert.AreEqual(0.9, r.Factor, 1e-12);
            CollectionAssert.AreEqual(new[] { "tick" }, r.FailingIds);
            double f = 1;
            for (int i = 0; i < 50; i++)
            {
                LiveGuardResult next = LiveGuard.Evaluate(new[] { V("tick", LoadVerdictOutcome.Fail) }, f, null);
                Assert.LessOrEqual(next.Factor, f);
                f = next.Factor;
            }
            Assert.AreEqual(LiveGuard.MinFactor, f, 1e-12);
            Assert.AreEqual(0.9, LiveGuard.StepFactor);
            Assert.AreEqual(0.5, LiveGuard.MinFactor);
        }

        [Test]
        public void TheGuardCanOnlyLower_EvenWhenEverythingIsGreenAgain()
        {
            LiveGuardResult low = LiveGuard.Evaluate(new[] { V("tick", LoadVerdictOutcome.Fail) });
            LiveGuardResult green = LiveGuard.Evaluate(new[] { V("tick", LoadVerdictOutcome.Pass) }, low.Factor, null);
            Assert.AreEqual(low.Factor, green.Factor, "a good reading never raises the factor");
            var rnd = new Random(3);
            for (int i = 0; i < 5000; i++)
            {
                double cur = rnd.NextDouble() * 1.4 - 0.2;
                if (rnd.Next(20) == 0)
                    cur = double.NaN;
                var verdicts = new List<LoadSloVerdict>();
                for (int k = 0; k < rnd.Next(0, 5); k++)
                    verdicts.Add(V("o" + rnd.Next(4), (LoadVerdictOutcome)rnd.Next(3)));
                LiveGuardResult r = LiveGuard.Evaluate(verdicts, cur, null);
                double bound = double.IsNaN(cur) || cur > 1 ? 1 : Math.Max(0, cur);
                Assert.LessOrEqual(r.Factor, bound, "never above the current factor");
                Assert.GreaterOrEqual(r.Factor, 0);
                Assert.AreEqual(r.Breached, verdicts.Any(v => v.Outcome == LoadVerdictOutcome.Fail));
            }
        }

        [Test]
        public void NoDataIsNotABreach_AndTheCapacityObjectiveNeverFeedsItself()
        {
            Assert.IsFalse(LiveGuard.Evaluate(new[] { V("x", LoadVerdictOutcome.NoData) }).Breached);
            LiveGuardResult r = LiveGuard.Evaluate(new[] { V("capacity_validated", LoadVerdictOutcome.Fail) });
            Assert.IsFalse(r.Breached, "an unvalidated-capacity page must not lower the limits it describes");
            Assert.AreEqual(0, r.Considered);
            Assert.IsFalse(LiveGuard.Evaluate(null).Breached);
            Assert.IsFalse(LiveGuard.Evaluate(new LoadSloVerdict[] { null, V("", LoadVerdictOutcome.Fail) }).Breached);
        }

        [Test]
        public void OnlyTheSelectedObjectivesCount()
        {
            var verdicts = new[] { V("a", LoadVerdictOutcome.Fail), V("b", LoadVerdictOutcome.Pass) };
            Assert.IsTrue(LiveGuard.Evaluate(verdicts, 1, new HashSet<string> { "a" }).Breached);
            Assert.IsFalse(LiveGuard.Evaluate(verdicts, 1, new HashSet<string> { "b" }).Breached);
        }

        [Test]
        public void ApplyNeverRaises_AndTheLiveLimitFeedsTheGovernorAsALoweringLimit()
        {
            LiveGuardResult r = LiveGuard.Evaluate(new[] { V("tick", LoadVerdictOutcome.Fail) });
            Assert.AreEqual(0, LiveGuard.Apply(double.NaN, r));
            Assert.AreEqual(0, LiveGuard.Apply(-3, r));
            Assert.AreEqual(9, LiveGuard.Apply(10, r), 1e-12);
            Assert.AreEqual(10, LiveGuard.Apply(10, null));
            var bad = new LiveGuardResult { Factor = 7 };
            Assert.AreEqual(10, LiveGuard.Apply(10, bad), "a factor above 1 is treated as 1");
            CapacityDecision before = CapacityGovernor.Decide(CapacityKit.PlayersNode(), 64, new[] { CapacityKit.ReportLimit(40) }, 0.2);
            CapacityLimit live = LiveGuard.ToLimit(before, r, "now");
            Assert.AreEqual(CapacitySource.Live, live.Source);
            Assert.AreEqual(28, live.Value, "floor(32 x 0.9)");
            CapacityDecision after = CapacityGovernor.Decide(CapacityKit.PlayersNode(), 64, new[] { CapacityKit.ReportLimit(40), live }, 0.2);
            Assert.AreEqual(28, after.Effective);
            Assert.AreEqual(CapacityBasis.Live, after.Binding);
            Assert.LessOrEqual(after.Effective, before.Effective);
        }

        [Test]
        public void TheSloMonitorsReportCanBeUsedDirectly()
        {
            var file = new SloFile("t", "basis", new[]
            {
                new SloTarget("g", "sm_g", null, SloStatistic.Value, 0, SloComparison.LessOrEqual, 5, 0, SloSeverity.Page, SloAggregate.Max, false, "d"),
            });
            var registry = new MetricsRegistry();
            registry.Gauge("sm_g").Set(100);
            var monitor = new SloMonitor(file);
            SloReport report = monitor.Tick(registry.Snapshot());
            List<LoadSloVerdict> verdicts = LiveGuard.FromSloReport(report);
            Assert.AreEqual(1, verdicts.Count);
            Assert.AreEqual(LoadVerdictOutcome.Fail, verdicts[0].Outcome);
            Assert.IsTrue(LiveGuard.Evaluate(report).Breached);
            Assert.AreEqual(0, LiveGuard.FromSloReport(null).Count);
        }
    }

#pragma warning restore CS0618

    public class CapacityMetricsAndDoctorTests
    {
        private static CapacityEvaluation Eval(IReadOnlyList<CapacityLimit> limits, double cfg = 64) =>
            CapacityGovernor.Evaluate(CapacityKit.Class, new[] { new ConfiguredCapacity(CapacityUnit.Players, CapacityScope.Node, cfg) }, limits, 0.2);

        [Test]
        public void TheEffectiveLimitsAreExposedThroughTheRegistry()
        {
            var registry = new MetricsRegistry();
            CapacityMetrics.Publish(registry, Eval(new[] { CapacityKit.ReportLimit(40) }), CapacityFileState.Loaded);
            MetricSnapshot s = registry.Snapshot();
            Assert.AreEqual(32, s.ValueOf("sm_capacity_limit", "dim", "players_node"));
            Assert.AreEqual(1, s.ValueOf("sm_capacity_limit", "dim", "runs_node"));
            Assert.AreEqual(0, s.ValueOf("sm_capacity_limit", "dim", "queue_node"));
            Assert.AreEqual(1, s.ValueOf("sm_capacity_validated", "dim", "players_node"));
            Assert.AreEqual(0, s.ValueOf("sm_capacity_validated", "dim", "runs_node"));
            Assert.AreEqual(64, s.ValueOf("sm_capacity_configured", "dim", "players_node"));
            Assert.AreEqual(1, s.ValueOf("sm_capacity_file_state", "state", "loaded"));
            Assert.AreEqual(0, s.ValueOf("sm_capacity_file_state", "state", "absent"));
            Assert.AreEqual(0, s.ValueOf("sm_capacity_file_state", "state", "refused"));
        }

        [Test]
        public void ThePlaceholderIsExposedAsUnvalidated_AndTheStateFlips()
        {
            var registry = new MetricsRegistry();
            CapacityMetrics.Publish(registry, Eval(new CapacityLimit[0]), CapacityFileState.Absent);
            Assert.AreEqual(16, registry.Snapshot().ValueOf("sm_capacity_limit", "dim", "players_node"));
            Assert.AreEqual(0, registry.Snapshot().ValueOf("sm_capacity_validated", "dim", "players_node"));
            Assert.AreEqual(1, registry.Snapshot().ValueOf("sm_capacity_file_state", "state", "absent"));
            CapacityMetrics.Publish(registry, Eval(new CapacityLimit[0]), CapacityFileState.Refused);
            Assert.AreEqual(1, registry.Snapshot().ValueOf("sm_capacity_file_state", "state", "refused"));
            Assert.AreEqual(0, registry.Snapshot().ValueOf("sm_capacity_file_state", "state", "absent"));
        }

        [Test]
        public void PublishingNothingOrToNullMetricsIsHarmless()
        {
            Assert.DoesNotThrow(() => CapacityMetrics.Publish(null, null, CapacityFileState.Absent));
            Assert.DoesNotThrow(() => CapacityMetrics.Publish(NullMetrics.Instance, Eval(null), CapacityFileState.Loaded));
        }

        [Test]
        public void EveryMetricNameIsInTheCatalogWithOnlyTheAllowedLabels_AndTheLabelValuesComeFromAFixedSet()
        {
            var registry = new MetricsRegistry();
            var catalogChecked = new CatalogCheckedMetrics(registry, MetricCatalog.Default, msg => Assert.Fail("catalog violation: " + msg));
            CapacityMetrics.Publish(catalogChecked, Eval(new[] { CapacityKit.ReportLimit(40) }), CapacityFileState.Loaded);
            Assert.AreEqual(0, catalogChecked.UnknownNames);
            Assert.AreEqual(0, catalogChecked.UnknownLabels);
            Assert.AreEqual(0, catalogChecked.KindMismatches);
            Assert.AreEqual(0, catalogChecked.MalformedNames);
            foreach (string name in new[] { "sm_capacity_limit", "sm_capacity_validated", "sm_capacity_configured", "sm_capacity_file_state" })
            {
                MetricInfo info = MetricCatalog.Default.Find(name);
                Assert.IsNotNull(info, name);
                Assert.AreEqual(MetricKind.Gauge, info.Kind);
                Assert.IsFalse(info.Planned, name + " is emitted now");
            }
            CollectionAssert.AreEqual(new[] { "dim" }, MetricCatalog.Default.Find("sm_capacity_limit").LabelKeys.ToArray());
            CollectionAssert.AreEqual(new[] { "state" }, MetricCatalog.Default.Find("sm_capacity_file_state").LabelKeys.ToArray());
            var values = new HashSet<string>();
            foreach (FamilySnapshot fam in registry.Snapshot().Families.Where(f => f.Name.StartsWith("sm_capacity_", StringComparison.Ordinal)))
                foreach (SeriesSnapshot ser in fam.Series)
                    foreach (KeyValuePair<string, string> l in ser.Labels)
                        values.Add(l.Key + "=" + l.Value);
            CollectionAssert.IsSubsetOf(values, new[] { "dim=players_node", "dim=runs_node", "dim=queue_node", "state=absent", "state=loaded", "state=refused" });
            Assert.IsEmpty(MetricCatalog.Default.Validate(), string.Join("; ", MetricCatalog.Default.Validate()));
        }

        [Test]
        public void ADecisionForAnUnknownClassNeverPutsTheClassInALabel()
        {
            var registry = new MetricsRegistry();
            CapacityGovernor.Evaluate("a-very-long-and-secret-machine-class", null, null, 0.2);
            CapacityMetrics.Publish(registry, CapacityGovernor.Evaluate("a-very-long-and-secret-machine-class", null, null, 0.2), CapacityFileState.Absent);
            foreach (FamilySnapshot fam in registry.Snapshot().Families)
                foreach (SeriesSnapshot ser in fam.Series)
                    foreach (KeyValuePair<string, string> l in ser.Labels)
                        StringAssert.DoesNotContain("secret", l.Value);
        }

        // ------------------------------------------------------------------------------------------------ doctor

        [Test]
        public void TheDoctorShowsEachDimensionWithConfiguredPlaceholderValidatedEffectiveAndWhy()
        {
            CapacityEvaluation ev = Eval(new[] { CapacityKit.ReportLimit(40, reportId: "rep-77") });
            string text = CapacityDoctor.Print(ev, CapacityFile.Parse(CapacityKit.AppliedFile(CapacityKit.Report(value: 40)).ToJson(), CapacityKit.Context()));
            StringAssert.Contains("players_node", text);
            StringAssert.Contains("runs_node", text);
            StringAssert.Contains("queue_node", text);
            StringAssert.Contains("configured", text);
            StringAssert.Contains("placeholder", text);
            StringAssert.Contains("validated", text);
            StringAssert.Contains("effective", text);
            StringAssert.Contains("why:", text);
            StringAssert.Contains("40 (lower)", text);
            StringAssert.Contains("rep-77", text);
            StringAssert.Contains("not a measurement", text);
            StringAssert.Contains("never raises", text);
            StringAssert.Contains(CapacityKit.Class, text);
            StringAssert.Contains("loaded (1 limit(s), 1 report(s))", text);
            StringAssert.DoesNotContain("NaN", text);
            StringAssert.DoesNotContain("\r", text);
        }

        [Test]
        public void TheDoctorSaysWhenThePlaceholdersRule_AndWhenTheFileWasRefused()
        {
            string absent = CapacityDoctor.Print(Eval(null), new CapacityFileLoadResult(CapacityFileState.Absent, null, null, null));
            StringAssert.Contains("absent", absent);
            StringAssert.Contains("the placeholders rule", absent);
            Assert.IsFalse(absent.Contains("validated limit") && absent.Contains("(lower)"));
            CapacityFileLoadResult refused = CapacityFile.Parse("{\"schema\":1,", CapacityKit.Context());
            string text = CapacityDoctor.Print(Eval(null), refused);
            StringAssert.Contains("REFUSED", text);
            StringAssert.Contains("ERROR:", text);
            StringAssert.Contains("16", text);
        }

        [Test]
        public void TheDoctorPrintsWarningsAndNeverAControlCharacterFromAFile()
        {
            var evil = CapacityKit.ReportLimit(5, reportId: "r\u001b[31m");
            string text = CapacityDoctor.Print(CapacityGovernor.Evaluate(CapacityKit.Class, null, new[] { evil, CapacityKit.ReportLimit(10, reportId: "bad\nid\u001b") }, 0.2));
            foreach (char c in text)
                Assert.IsFalse(c < 0x20 && c != '\n', "control character U+" + ((int)c).ToString("X4"));
            Assert.AreEqual("Capacity doctor\n  no evaluation\n", CapacityDoctor.Print(null));
        }

        [Test]
        public void TheDoctorShowsOperatorAndLiveLimits()
        {
            var limits = new[]
            {
                new CapacityLimit(CapacityKit.PlayersNode(), 6, CapacitySource.Operator, false, "", "", ""),
                new CapacityLimit(CapacityKit.PlayersNode(), 5, CapacitySource.Live, false, "", "", ""),
            };
            string text = CapacityDoctor.Print(Eval(limits));
            StringAssert.Contains("operator limit: 6", text);
            StringAssert.Contains("live limit: 5", text);
            StringAssert.Contains("live guard", text);
        }
    }
}
#endif
