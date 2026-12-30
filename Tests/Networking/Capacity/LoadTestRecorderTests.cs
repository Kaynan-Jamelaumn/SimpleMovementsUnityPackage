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
    public class LoadTestPerfCoreTests
    {
        private static PerfFrame Frame(double ms, double? cpu = null, double? gc = null, double? draw = null) =>
            new PerfFrame { FrameMs = ms, MainThreadCpuMs = cpu, GcAllocBytes = gc, DrawCalls = draw };

        [Test]
        public void ACounterThatIsNeverAvailableStaysNull_NeverZero()
        {
            var agg = new PerfAggregator(1.0);
            PerfSample s = null;
            for (int i = 0; i < 40 && s == null; i++)
                agg.AddFrame(i * 0.05, Frame(33), out s);
            Assert.IsNotNull(s);
            Assert.IsNull(s.MainThreadCpuMs);
            Assert.IsNull(s.GcAllocBytesPerFrame);
            Assert.IsNull(s.DrawCalls);
            Assert.IsNull(s.TotalUsedMemoryMb);
            Assert.AreEqual(33, s.FrameMsMean, 1e-9);
        }

        [Test]
        public void ACounterAvailableInSomeFramesIsTheMeanOfThoseFrames()
        {
            var agg = new PerfAggregator(1.0);
            PerfSample s = null;
            double t = 0;
            int i = 0;
            while (s == null)
            {
                bool has = i % 2 == 0;
                agg.AddFrame(t, Frame(10 + i, has ? (double?)(i % 4 == 0 ? 2 : 4) : null), out s);
                t += 0.1;
                i++;
            }
            Assert.IsNotNull(s.MainThreadCpuMs);
            Assert.AreEqual(3, s.MainThreadCpuMs.Value, 1.1);
            Assert.GreaterOrEqual(s.FrameMsMax, s.FrameMsMean);
        }

        [Test]
        public void OneSampleIsMadePerIntervalAndTheStateStartsAgain()
        {
            var agg = new PerfAggregator(1.0);
            int samples = 0;
            for (int i = 0; i < 300; i++)
                if (agg.AddFrame(i * (1.0 / 30), Frame(33.3), out PerfSample s))
                {
                    samples++;
                    Assert.AreEqual(30, s.Frames, 2);
                }
            Assert.AreEqual(9, samples, 1);
        }

        [Test]
        public void BadFramesAreIgnored()
        {
            var agg = new PerfAggregator(0.5);
            PerfSample s = null;
            agg.AddFrame(0, Frame(double.NaN), out s);
            agg.AddFrame(0.1, Frame(-5), out s);
            agg.AddFrame(0.2, Frame(double.PositiveInfinity), out s);
            Assert.IsFalse(agg.AddFrame(double.NaN, Frame(10), out s));
            Assert.IsTrue(agg.AddFrame(0.6, Frame(10), out s));
            Assert.AreEqual(1, s.Frames);
            Assert.AreEqual(10, s.FrameMsMean, 1e-9);
        }

        [Test]
        public void TheRingNeverGrowsAndKeepsTheNewest()
        {
            var ring = new SampleRing(3);
            for (int i = 0; i < 10; i++)
                ring.Add(new PerfSample { AtSeconds = i });
            Assert.AreEqual(3, ring.Count);
            Assert.AreEqual(7, ring.Dropped);
            CollectionAssert.AreEqual(new double[] { 7, 8, 9 }, ring.ToArray().Select(x => x.AtSeconds).ToArray());
            ring.Add(null);
            Assert.AreEqual(3, ring.Count);
            ring.Clear();
            Assert.AreEqual(0, ring.Count);
            Assert.AreEqual(0, ring.ToArray().Length);
            Assert.AreEqual(1, new SampleRing(0).Capacity, "a zero capacity is made one, never an error");
        }

        [Test]
        public void TheHistogramPercentilesAreOrderedAndInsideTheObservedRange()
        {
            var h = new PerfHistogram();
            Assert.AreEqual(0, h.Quantile(0.99), "empty");
            var rng = new Random(5);
            for (int i = 0; i < 20000; i++)
                h.Observe(20 + rng.NextDouble() * 30 + (rng.Next(100) == 0 ? 400 : 0));
            double p50 = h.Quantile(0.5), p95 = h.Quantile(0.95), p99 = h.Quantile(0.99);
            Assert.LessOrEqual(p50, p95);
            Assert.LessOrEqual(p95, p99);
            Assert.LessOrEqual(p99, h.Max);
            Assert.GreaterOrEqual(p50, h.Min);
            Assert.AreEqual(35, p50, 7, "the median of 20..50 ms, within the bucket resolution");
            Assert.AreEqual(20000, h.Count);
            Assert.Greater(h.Max, 400);
        }

        [Test]
        public void TheHistogramRefusesBadValuesAndIsBounded()
        {
            var h = new PerfHistogram();
            h.Observe(double.NaN);
            h.Observe(-1);
            h.Observe(double.PositiveInfinity);
            Assert.AreEqual(0, h.Count);
            h.Observe(1e9);
            Assert.AreEqual(1, h.Count);
            Assert.AreEqual(1e9, h.Max);
            Assert.LessOrEqual(h.Bounds.Length, HistogramBuckets.MaxBuckets);
            Assert.LessOrEqual(h.Quantile(0.99), 1e9);
            h.Reset();
            Assert.AreEqual(0, h.Count);
            Assert.AreEqual(0, h.Max);
        }

        [Test]
        public void AnOperationTimerCountsAndSummarises()
        {
            var t = new OperationTimer("bot.spawn");
            for (int i = 1; i <= 100; i++)
                t.Add(i);
            t.Add(double.NaN);
            t.Add(-3);
            Assert.AreEqual(100, t.Count);
            Assert.AreEqual(50.5, t.MeanMs, 1e-9);
            Assert.LessOrEqual(t.Percentile(0.5), t.Percentile(0.99));
        }
    }

    public class LoadTestRecorderTests
    {
        private static RunRecorder Run(int number, PlanRole role, int load, double frameMs, long durationMs = 60_000, Func<long> clock = null, double generatorMsPerFrame = 0.1)
        {
            long now = 0;
            RunRecorder rec = new RunRecorder(new PlannedRun(load, role, number), LoadProfile.Movement, clock ?? (() => now));
            rec.BeginSteady(0);
            int frames = (int)(durationMs / 33.333);
            for (int i = 0; i < frames; i++)
            {
                double ms = frameMs + (i % 7) * 0.05;
                rec.AddFrame(ms);
                rec.AddGeneratorMs(generatorMsPerFrame);
                if (i % 30 == 0)
                    rec.AddSample(new PerfSample { AtSeconds = i / 30.0, Frames = 30, FrameMsMean = ms, FrameMsMax = ms + 1, TotalUsedMemoryMb = 500 + i / 100.0, ProcessCpuCores = 1.5, WorkingSetMb = 700 });
            }
            now = durationMs;
            rec.EndSteady(durationMs / 1000.0);
            rec.Bots.BotsAtSteadyStart = load;
            rec.Bots.BotsAtSteadyEnd = load;
            return rec;
        }


        private static RunRecorder RunWithClock(int load, double frameMs, int seconds = 60)
        {
            long now = 0;
            RunRecorder rec = new RunRecorder(new PlannedRun(load, PlanRole.Ascend, 1), LoadProfile.Movement, () => now);
            rec.BeginSteady(0);
            for (int i = 0; i < seconds * 30; i++)
                rec.AddFrame(frameMs);
            now = seconds * 1000L;
            rec.EndSteady(seconds);
            return rec;
        }

        [Test]
        public void OnlyTheSteadyPhaseCountsForTheGeneratorShare()
        {
            var rec = new RunRecorder(new PlannedRun(8, PlanRole.Ascend, 1), LoadProfile.Movement);
            rec.AddGeneratorMs(500); // during the ramp: not counted
            rec.BeginSteady(10);
            rec.AddGeneratorMs(200);
            rec.AddGeneratorMs(double.NaN);
            rec.AddGeneratorMs(-5);
            rec.EndSteady(20);
            rec.AddGeneratorMs(900); // during the teardown: not counted
            Assert.AreEqual(200, rec.GeneratorMs, 1e-9);
            Assert.AreEqual(0.02, rec.GeneratorShare, 1e-9, "200 ms of bot logic in 10 s of steady state");
        }

        [Test]
        public void ARunThatLetTheGeneratorEatTheMachineIsInvalid()
        {
            var rec = new RunRecorder(new PlannedRun(8, PlanRole.Ascend, 1), LoadProfile.Movement);
            rec.BeginSteady(0);
            for (int i = 0; i < 100; i++)
                rec.AddFrame(30);
            rec.AddGeneratorMs(8000);
            rec.EndSteady(10); // 80 % of the main thread
            LoadRun run = rec.Build(new List<LoadSloVerdict>(), 8);
            Assert.IsTrue(run.Invalid);
            StringAssert.Contains("measured itself", run.InvalidReason);
        }

        [Test]
        public void ARunWithoutFramesIsInvalid()
        {
            var rec = new RunRecorder(new PlannedRun(8, PlanRole.Ascend, 1), LoadProfile.Movement);
            rec.BeginSteady(0);
            rec.EndSteady(60);
            Assert.IsTrue(rec.Build(null, 8).Invalid);
        }

        [Test]
        public void TheBuiltRunCarriesTheMeasuredNumbers_AndNoInventedBandwidth()
        {
            RunRecorder rec = Run(1, PlanRole.Ascend, 16, 33.4);
            rec.Op("bot.spawn").Add(1.5);
            rec.Op("bot.spawn").Add(2.5);
            rec.Op("bot.attack");
            rec.Fail("x");
            LoadRun run = rec.Build(new List<LoadSloVerdict> { new LoadSloVerdict("a", LoadVerdictOutcome.Pass, 1) }, 16);
            Assert.AreEqual("bots-movement", run.Profile);
            Assert.AreEqual(CapacityUnit.Players, run.Unit);
            Assert.AreEqual(CapacityScope.Node, run.Scope);
            Assert.AreEqual(16, run.Load);
            Assert.AreEqual(60, run.DurationSeconds, 1e-6);
            Assert.AreEqual(33.4, run.Tick.P50Ms, 4);
            Assert.IsTrue(run.Tick.P50Ms <= run.Tick.P95Ms && run.Tick.P95Ms <= run.Tick.P99Ms && run.Tick.P99Ms <= run.Tick.MaxMs);
            Assert.AreEqual(1, run.Operations.Count, "an operation that never happened is not listed");
            Assert.AreEqual(2, run.Operations[0].Count);
            Assert.AreEqual(2.0, run.Operations[0].CpuMsPerOp, 1e-9);
            Assert.AreEqual(0, run.BytesPerSecondUpTotal, "bots have no connection: 0 here means NOT MEASURED");
            Assert.AreEqual(0, run.BytesPerSecondDownPerPlayer);
            Assert.AreEqual(1, run.Failures.Count);
            Assert.GreaterOrEqual(run.MemoryMbPeak, Math.Max(run.MemoryMbStart, run.MemoryMbEnd));
            Assert.AreEqual(1, run.Verdicts.Count);
        }

        [Test]
        public void MemoryFallsBackToTheWorkingSetWhenTheUnityCounterIsMissing()
        {
            var rec = new RunRecorder(new PlannedRun(8, PlanRole.Ascend, 1), LoadProfile.Movement);
            rec.BeginSteady(0);
            rec.AddFrame(30);
            rec.AddSample(new PerfSample { WorkingSetMb = 800 });
            rec.AddSample(new PerfSample { WorkingSetMb = 900 });
            rec.EndSteady(1);
            LoadRun run = rec.Build(null, 8);
            Assert.AreEqual(800, run.MemoryMbStart);
            Assert.AreEqual(900, run.MemoryMbEnd);
            Assert.AreEqual(900, run.MemoryMbPeak);
            var w = new JsonWriter();
            rec.WriteDetail(w, 8, null);
            JsonValue d = MiniJson.Parse(w.ToString());
            Assert.AreEqual("process-working-set", d.Get("memoryMb").Get("source").String);
        }

        [Test]
        public void TheDetailRecordSaysNullForWhatCouldNotBeMeasured()
        {
            RunRecorder rec = Run(1, PlanRole.Ascend, 16, 33.4);
            var w = new JsonWriter();
            rec.WriteDetail(w, 16, new List<LoadSloVerdict> { new LoadSloVerdict("node_tick_p99", LoadVerdictOutcome.NoData) });
            JsonValue d = MiniJson.Parse(w.ToString());
            Assert.AreEqual(JsonKind.Bool, d.Get("rendering").Get("available").Kind);
            Assert.IsFalse(d.Get("rendering").Get("available").Bool);
            Assert.AreEqual(JsonKind.Null, d.Get("rendering").Get("drawCallsMean").Kind, "unavailable is null, never zero");
            Assert.AreEqual(JsonKind.Null, d.Get("gcAllocBytesPerFrame").Kind);
            Assert.AreEqual(JsonKind.Null, d.Get("mainThreadCpuMs").Get("mean").Kind);
            Assert.AreEqual(JsonKind.Null, d.Get("bandwidth").Get("bytesInPerSecondMean").Kind);
            StringAssert.Contains("NOT MEASURED", d.Get("bandwidth").Get("note").String);
            Assert.AreEqual(JsonKind.Number, d.Get("processCpuCores").Kind);
            Assert.AreEqual("noData", d.Get("verdicts").Items[0].Get("outcome").String);
            Assert.Greater(d.Get("samples").Items.Count, 10);
            Assert.AreEqual(JsonKind.Null, d.Get("samples").Items[0].Get("drawCalls").Kind);
        }

        [Test]
        public void RenderingCountersAreSummarisedWhenTheyExist()
        {
            var rec = new RunRecorder(new PlannedRun(8, PlanRole.Ascend, 1), LoadProfile.Movement);
            rec.BeginSteady(0);
            rec.AddFrame(16);
            rec.AddSample(new PerfSample { DrawCalls = 100, Batches = 40, SetPassCalls = 10, Triangles = 5000 });
            rec.AddSample(new PerfSample { DrawCalls = 200, Batches = 60, SetPassCalls = 20, Triangles = 7000 });
            rec.EndSteady(1);
            var w = new JsonWriter();
            rec.WriteDetail(w, 8, null);
            JsonValue r = MiniJson.Parse(w.ToString()).Get("rendering");
            Assert.IsTrue(r.Get("available").Bool);
            Assert.AreEqual(150, r.Get("drawCallsMean").Number, 1e-9);
            Assert.AreEqual(200, r.Get("drawCallsPeak").Number, 1e-9);
            Assert.AreEqual(50, r.Get("batchesMean").Number, 1e-9);
        }

        [Test]
        public void TheSampleListOfADetailRecordIsBounded()
        {
            var rec = new RunRecorder(new PlannedRun(8, PlanRole.Ascend, 1), LoadProfile.Movement);
            rec.BeginSteady(0);
            for (int i = 0; i < RunRecorder.MaxSamples * 3; i++)
                rec.AddSample(new PerfSample { AtSeconds = i });
            rec.EndSteady(1);
            var w = new JsonWriter();
            rec.WriteDetail(w, 8, null);
            string json = w.ToString(); // too long for the strict parser's limit: counted as text
            Assert.AreEqual(RunRecorder.MaxSamples, System.Text.RegularExpressions.Regex.Matches(json, "\"frames\":").Count);
            StringAssert.Contains("\"samplesDropped\":" + (RunRecorder.MaxSamples * 2), json);
        }

        // ------------------------------------------------------------------ objectives

        [Test]
        public void TheDefaultObjectivesPassAServerThatKeepsItsTickRate()
        {
            RunRecorder rec = RunWithClock(16, 33.4);
            List<LoadSloVerdict> v = LoadTestSlo.Evaluate(LoadTestSlo.BuildDefault(1000.0 / 30), rec.Metrics);
            Assert.AreEqual(2, v.Count);
            Assert.IsTrue(v.All(x => x.Outcome == LoadVerdictOutcome.Pass), string.Join(", ", v.Select(x => x.Id + "=" + x.Outcome + "@" + x.Observed)));
            Assert.IsFalse(LoadTestSlo.AnyFailed(v));
            Assert.IsTrue(LoadTestSlo.AnyPassed(v));
        }

        [Test]
        public void TheDefaultObjectivesFailAServerThatFellBehind_AndNameTheFirstOne()
        {
            RunRecorder rec = RunWithClock(64, 70);
            List<LoadSloVerdict> v = LoadTestSlo.Evaluate(LoadTestSlo.BuildDefault(1000.0 / 30), rec.Metrics);
            Assert.IsTrue(LoadTestSlo.AnyFailed(v));
            Assert.AreEqual(LoadVerdictOutcome.Fail, v[0].Outcome, "failures come first");
            Assert.AreEqual(LoadTestSlo.TickP99Id, LoadTestSlo.FirstFailing(v).Length > 0 ? LoadTestSlo.FirstFailing(v) : "", "the p99 objective is among the failing ones");
        }

        [Test]
        public void WithoutAnyFrameTheObjectivesHaveNoData_WhichIsNeverAPass()
        {
            var rec = new RunRecorder(new PlannedRun(1, PlanRole.Ascend, 1), LoadProfile.Movement, () => 60_000);
            List<LoadSloVerdict> v = LoadTestSlo.Evaluate(LoadTestSlo.BuildDefault(33.3), rec.Metrics);
            Assert.IsTrue(v.All(x => x.Outcome == LoadVerdictOutcome.NoData));
            Assert.IsFalse(LoadTestSlo.AnyPassed(v));
            Assert.IsFalse(LoadTestSlo.AnyFailed(v));
        }

        [Test]
        public void AnObjectiveOnAMetricTheKitDoesNotEmitHasNoData()
        {
            string json = "{\"version\":1,\"name\":\"t\",\"basis\":\"b\",\"targets\":[{\"id\":\"db\",\"metric\":\"sm_db_op_seconds\",\"statistic\":\"p99\",\"comparison\":\"<=\",\"threshold\":0.25,\"window\":\"5m\",\"severity\":\"page\"}]}";
            Assert.IsTrue(SloFile.TryParse(json, out SloFile file, out IReadOnlyList<SloIssue> issues), string.Join("; ", issues.Select(i => i.ToString())));
            RunRecorder rec = RunWithClock(16, 33);
            List<LoadSloVerdict> v = LoadTestSlo.Evaluate(file, rec.Metrics);
            Assert.AreEqual(1, v.Count);
            Assert.AreEqual(LoadVerdictOutcome.NoData, v[0].Outcome);
        }

        [Test]
        public void MoreThanThirtyTwoVerdictsAreCutWithFailuresKept()
        {
            var targets = new List<SloTarget>();
            for (int i = 0; i < 40; i++)
                targets.Add(new SloTarget("t" + i, "sm_nothing_" + i, null, SloStatistic.Value, 0, SloComparison.GreaterOrEqual, 1, 0, SloSeverity.Ticket, SloAggregate.Auto, false, ""));
            targets.Add(new SloTarget("zz_fail", RunMetrics.FrameMetric, null, SloStatistic.Quantile, 50, SloComparison.Less, 1, 0, SloSeverity.Page, SloAggregate.Auto, true, ""));
            var file = new SloFile("many", "b", targets);
            RunRecorder rec = RunWithClock(1, 33);
            List<LoadSloVerdict> v = LoadTestSlo.Evaluate(file, rec.Metrics);
            Assert.AreEqual(LoadReport.MaxVerdictsPerRun, v.Count);
            Assert.AreEqual("zz_fail", v[0].Id);
            Assert.AreEqual(LoadVerdictOutcome.Fail, v[0].Outcome);
        }

        [Test]
        public void ABrokenSloFileIsRefusedWithReasons_AndAGoodOneLoads()
        {
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "lt-" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(dir);
            try
            {
                string bad = System.IO.Path.Combine(dir, "bad.json");
                System.IO.File.WriteAllText(bad, "{ not json");
                Assert.IsNull(LoadTestSlo.TryLoad(bad, out IReadOnlyList<string> problems));
                Assert.Greater(problems.Count, 0);
                Assert.IsNull(LoadTestSlo.TryLoad(System.IO.Path.Combine(dir, "missing.json"), out problems));
                Assert.Greater(problems.Count, 0);
                string good = System.IO.Path.Combine(dir, "good.json");
                System.IO.File.WriteAllText(good, SloFile.Default.ToJson());
                Assert.IsNotNull(LoadTestSlo.TryLoad(good, out problems), string.Join("; ", problems));
                string big = System.IO.Path.Combine(dir, "big.json");
                System.IO.File.WriteAllText(big, new string(' ', 300 * 1024));
                Assert.IsNull(LoadTestSlo.TryLoad(big, out problems));
            }
            finally
            {
                System.IO.Directory.Delete(dir, true);
            }
        }

        [Test]
        public void TheDefaultObjectivesAreLabelledAsPlaceholders()
        {
            SloFile f = LoadTestSlo.BuildDefault(33.3);
            StringAssert.Contains("PLACEHOLDER", f.Basis);
            Assert.AreEqual(2, f.Targets.Count);
            Assert.AreEqual(33.3 * LoadTestSlo.P99TickFactor, f.Find(LoadTestSlo.TickP99Id).Threshold, 1e-9);
            Assert.AreEqual(1000.0 / 30 * LoadTestSlo.P99TickFactor, LoadTestSlo.BuildDefault(0).Find(LoadTestSlo.TickP99Id).Threshold, 1e-9, "a nonsense tick interval falls back to 30 Hz");
        }
    }
}
#endif
