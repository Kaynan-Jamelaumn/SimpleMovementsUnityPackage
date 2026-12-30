#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using GameNet.Diagnostics;
using GameNet.Telemetry;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>The process sampler (deterministic through a fake probe and clock, then with its real thread) and the frame statistics.</summary>
    public class TelemetrySamplerTests
    {
        private long clock;
        private ProcessReading reading;

        private ProcessSampler Make(MetricsRegistry r, HealthModel health = null, FrameStats frames = null, Func<ProcessReading> probe = null, int intervalMs = 5000)
        {
            clock = 1_000;
            reading = new ProcessReading { CpuOk = true, CpuSeconds = 10, WorkingSetOk = true, WorkingSetBytes = 100_000_000, ThreadsOk = true, Threads = 12, GcHeapBytes = 5_000_000 };
            return new ProcessSampler(r, health, frames, new ProcessSamplerOptions { IntervalMs = intervalMs, ClockMs = () => Interlocked.Read(ref clock) }, probe ?? (() => reading));
        }

        [Test]
        public void TheFirstSampleOnlySetsTheBaseline_TheNextOnesTurnDeltasIntoMetrics()
        {
            MetricsRegistry r = TelemetryTestKit.NewRegistry();
            ProcessSampler s = Make(r);
            s.SampleOnce();
            Assert.AreEqual(0, TelemetryTestKit.Value(r, "sm_process_cpu_seconds_total"), "no delta yet");
            Assert.AreEqual(100_000_000, TelemetryTestKit.Value(r, "sm_process_working_set_bytes"));
            Assert.AreEqual(12, TelemetryTestKit.Value(r, "sm_process_threads"));
            Assert.AreEqual(5_000_000, TelemetryTestKit.Value(r, "sm_process_gc_heap_bytes"));
            Assert.AreEqual(0, TelemetryTestKit.Value(r, "sm_process_uptime_seconds"));

            clock += 5_000;
            reading.CpuSeconds = 12.5; // 2.5 CPU seconds in 5 wall seconds
            reading.WorkingSetBytes = 120_000_000;
            reading.Threads = 14;
            reading.Gen0Collections = 7;
            reading.Gen1Collections = 2;
            s.SampleOnce();
            Assert.AreEqual(2.5, TelemetryTestKit.Value(r, "sm_process_cpu_seconds_total"), 1e-9);
            Assert.AreEqual(0.5, TelemetryTestKit.Value(r, "sm_process_cpu_ratio"), 1e-9, "half a core");
            Assert.AreEqual(120_000_000, TelemetryTestKit.Value(r, "sm_process_working_set_bytes"));
            Assert.AreEqual(14, TelemetryTestKit.Value(r, "sm_process_threads"));
            Assert.AreEqual(5, TelemetryTestKit.Value(r, "sm_process_uptime_seconds"), 1e-9);
            Assert.AreEqual(7, TelemetryTestKit.Value(r, "sm_process_gc_collections_total", "gen", "0"));
            Assert.AreEqual(2, TelemetryTestKit.Value(r, "sm_process_gc_collections_total", "gen", "1"));
            Assert.AreEqual(0, TelemetryTestKit.Value(r, "sm_process_gc_collections_total", "gen", "2"));

            clock += 2_000;
            reading.CpuSeconds = 16.5; // 4 CPU seconds in 2 wall seconds: two cores
            reading.Gen0Collections = 9;
            s.SampleOnce();
            Assert.AreEqual(6.5, TelemetryTestKit.Value(r, "sm_process_cpu_seconds_total"), 1e-9);
            Assert.AreEqual(2.0, TelemetryTestKit.Value(r, "sm_process_cpu_ratio"), 1e-9);
            Assert.AreEqual(9, TelemetryTestKit.Value(r, "sm_process_gc_collections_total", "gen", "0"));
            Assert.AreEqual(3, s.SampleCount);
            Assert.AreSame(reading, s.Last);
        }

        [Test]
        public void ACounterThatCouldGoBackwardsNeverMakesAMetricGoBackwards()
        {
            MetricsRegistry r = TelemetryTestKit.NewRegistry();
            ProcessSampler s = Make(r);
            s.SampleOnce();
            clock += 5_000;
            reading.CpuSeconds = 9; // went back: a different process, an overflow
            reading.Gen0Collections = -4;
            Assert.DoesNotThrow(() => s.SampleOnce());
            Assert.AreEqual(0, TelemetryTestKit.Value(r, "sm_process_cpu_seconds_total"));
            Assert.AreEqual(0, r.InvalidValues);
        }

        [Test]
        public void ANumberThePlatformCannotGiveLeavesItsGaugeAlone()
        {
            MetricsRegistry r = TelemetryTestKit.NewRegistry();
            ProcessSampler s = Make(r, probe: () => new ProcessReading { GcHeapBytes = 42 });
            Assert.DoesNotThrow(() => s.SampleOnce());
            Assert.IsNull(r.Snapshot().Find("sm_process_cpu_ratio"), "no number, no gauge: a zero would look like a reading");
            Assert.IsNull(r.Snapshot().Find("sm_process_cpu_seconds_total"));
            Assert.IsNull(r.Snapshot().Find("sm_process_working_set_bytes"));
            Assert.IsNull(r.Snapshot().Find("sm_process_threads"));
            Assert.AreEqual(42, TelemetryTestKit.Value(r, "sm_process_gc_heap_bytes"));
            Assert.AreEqual(0, TelemetryTestKit.Value(r, "sm_process_sampler_errors_total"), "an unsupported number is not an error");
        }

        [Test]
        public void AProbeThatThrowsIsCounted_AndTheTickGoesOn()
        {
            MetricsRegistry r = TelemetryTestKit.NewRegistry();
            var health = new HealthModel(() => Interlocked.Read(ref clock), 5_000);
            var frames = new FrameStats(r);
            ProcessSampler s = Make(r, health, frames, () => throw new InvalidOperationException("no process for you"));
            frames.RecordFrame(10);
            int ticks = 0;
            s.AddTickHandler(() => ticks++);
            s.SampleOnce();
            Assert.AreEqual(1, TelemetryTestKit.Value(r, "sm_process_sampler_errors_total"));
            Assert.AreEqual(1, ticks, "the handlers still run");
            Assert.IsNotNull(r.Snapshot().Find("sm_ready"), "readiness is still published");
            clock += 4_000;
            Assert.IsTrue(health.IsAlive, "the heartbeat is still beaten");
            clock += 4_000;
            Assert.IsFalse(health.IsAlive);
            s.SampleOnce();
            Assert.IsTrue(health.IsAlive);
        }

        [Test]
        public void TickHandlersRunInOrder_AndAFailingOneDoesNotStopTheOthers()
        {
            MetricsRegistry r = TelemetryTestKit.NewRegistry();
            ProcessSampler s = Make(r);
            var order = new List<string>();
            s.AddTickHandler(() => order.Add("a"));
            s.AddTickHandler(() => throw new InvalidOperationException("boom"));
            s.AddTickHandler(() => order.Add("c"));
            Assert.Throws<ArgumentNullException>(() => s.AddTickHandler(null));
            s.SampleOnce();
            CollectionAssert.AreEqual(new[] { "a", "c" }, order);
            Assert.AreEqual(1, TelemetryTestKit.Value(r, "sm_process_sampler_errors_total"));
        }

        [Test]
        public void EveryTickBeatsTheHeartbeatAndPublishesReadiness()
        {
            MetricsRegistry r = TelemetryTestKit.NewRegistry();
            var health = new HealthModel(() => Interlocked.Read(ref clock), 10_000, 0);
            health.SetCheck("database_reachable", false, "no_connection");
            ProcessSampler s = Make(r, health);
            s.SampleOnce();
            Assert.AreEqual(0, TelemetryTestKit.Value(r, "sm_ready"));
            Assert.AreEqual(0, TelemetryTestKit.Value(r, "sm_health_check_ok", "check", "database_reachable"));
            health.SetCheck("database_reachable", true);
            clock += 8_000;
            Assert.IsTrue(health.IsAlive);
            s.SampleOnce();
            clock += 8_000;
            Assert.IsTrue(health.IsAlive, "the beat of the last tick is 8 s old");
            Assert.AreEqual(1, TelemetryTestKit.Value(r, "sm_ready"));
        }

        [Test]
        public void TheFrameQuantilesAreSampledIntoGauges()
        {
            MetricsRegistry r = TelemetryTestKit.NewRegistry();
            var frames = new FrameStats(r);
            ProcessSampler s = Make(r, null, frames);
            s.SampleOnce();
            Assert.IsNull(r.Snapshot().Find("sm_frame_time_p99_ms"), "no frame, no number: the gauge is not made up");
            for (int i = 0; i < 1000; i++)
                frames.RecordFrame(i < 990 ? 8 : 80);
            clock += 5_000;
            s.SampleOnce();
            Assert.AreEqual(8, TelemetryTestKit.Value(r, "sm_frame_time_p50_ms"), 8 * 0.25);
            Assert.Greater(TelemetryTestKit.Value(r, "sm_frame_time_p99_ms"), 5);
            Assert.AreEqual(1000, r.Snapshot().Find("sm_frame_time_ms").Series[0].Count);
        }

        [Test]
        public void TheRealThreadSamplesAtItsIntervalAndStopsCleanly()
        {
            MetricsRegistry r = TelemetryTestKit.NewRegistry();
            var health = new HealthModel();
            var sampler = new ProcessSampler(r, health, null, new ProcessSamplerOptions { IntervalMs = 100 });
            int ticks = 0;
            sampler.AddTickHandler(() => Interlocked.Increment(ref ticks));
            Assert.IsFalse(sampler.IsRunning);
            Assert.IsTrue(sampler.Start());
            Assert.IsFalse(sampler.Start(), "starting twice does nothing");
            Assert.IsTrue(sampler.IsRunning);
            Assert.IsTrue(TelemetryTestKit.Eventually(() => Volatile.Read(ref ticks) >= 4, 5000), "about ten samples a second");
            List<string> threads = TelemetryTestKit.NativeThreadsNamed("smtel-sampler");
            if (threads != null)
                Assert.AreEqual(1, threads.Count, "exactly one sampler thread");
            Assert.IsTrue(sampler.Stop());
            Assert.IsFalse(sampler.IsRunning);
            int after = Volatile.Read(ref ticks);
            Thread.Sleep(300);
            Assert.AreEqual(after, Volatile.Read(ref ticks), "no sample after Stop");
            Assert.IsTrue(sampler.Stop(), "stopping twice is fine");
            threads = TelemetryTestKit.NativeThreadsNamed("smtel-sampler");
            if (threads != null)
                Assert.IsTrue(TelemetryTestKit.Eventually(() => TelemetryTestKit.NativeThreadsNamed("smtel-sampler").Count == 0, 3000), "no thread left");
            Assert.IsFalse(sampler.Start(), "a stopped sampler does not start again");
            Assert.IsTrue(health.IsAlive);
        }

        [Test]
        public void StopWakesAThreadThatIsWaitingOutALongInterval()
        {
            var sampler = new ProcessSampler(TelemetryTestKit.NewRegistry(), null, null, new ProcessSamplerOptions { IntervalMs = 3_600_000 });
            sampler.Start();
            Thread.Sleep(100);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Assert.IsTrue(sampler.Stop());
            Assert.Less(sw.ElapsedMilliseconds, 1500, "the stop signal wakes the wait: it does not sleep out an hour");
        }

        [Test]
        public void StoppingASamplerThatWasNeverStartedAndDisposingAreFine()
        {
            var sampler = new ProcessSampler(TelemetryTestKit.NewRegistry());
            Assert.IsTrue(sampler.Stop());
            Assert.DoesNotThrow(sampler.Dispose);
            Assert.IsFalse(sampler.Start());
            var other = new ProcessSampler(null);
            other.Start();
            Assert.DoesNotThrow(other.Dispose);
        }

        [Test]
        public void TheRealProbeReadsThisProcess()
        {
            MetricsRegistry r = TelemetryTestKit.NewRegistry();
            var sampler = new ProcessSampler(r, null, null, new ProcessSamplerOptions { ClockMs = () => Interlocked.Add(ref clock, 1000) });
            clock = 0;
            sampler.SampleOnce();
            // burn some CPU so that the second sample sees a delta
            double x = 0;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 300)
                for (int i = 0; i < 100_000; i++)
                    x += Math.Sqrt(i);
            GC.KeepAlive(x);
            sampler.SampleOnce();
            ProcessReading p = sampler.Last;
            Assert.IsTrue(p.CpuOk);
            Assert.IsTrue(p.WorkingSetOk);
            Assert.IsTrue(p.ThreadsOk);
            Assert.Greater(p.WorkingSetBytes, 10_000_000);
            Assert.Greater(p.Threads, 1);
            Assert.Greater(p.GcHeapBytes, 0);
            Assert.Greater(TelemetryTestKit.Value(r, "sm_process_cpu_seconds_total"), 0.1, "the busy loop used CPU");
            Assert.Greater(TelemetryTestKit.Value(r, "sm_process_cpu_ratio"), 0);
            TestContext.Out.WriteLine(string.Format(CultureInfo.InvariantCulture, "MEASURED (this container): working set {0:F0} MiB, {1} threads, heap {2:F1} MiB, cpu ratio during the sample {3:F2}",
                p.WorkingSetBytes / 1048576.0, p.Threads, p.GcHeapBytes / 1048576.0, TelemetryTestKit.Value(r, "sm_process_cpu_ratio")));
        }

        // ---- frame statistics ----

        [Test]
        public void FrameQuantilesComeFromALogBucketHistogram_WithinItsResolution()
        {
            var f = new FrameStats();
            var rnd = new Random(1);
            var values = new List<double>();
            for (int i = 0; i < 100_000; i++)
            {
                double v = rnd.NextDouble() < 0.99 ? 5 + rnd.NextDouble() * 12 : 40 + rnd.NextDouble() * 200; // mostly 5-17 ms, 1% hitches of 40-240 ms
                values.Add(v);
                f.RecordFrame(v);
            }
            values.Sort();
            Assert.AreEqual(100_000, f.FrameCount);
            foreach (double q in new[] { 0.5, 0.9, 0.99, 0.999 })
            {
                double exact = values[(int)(values.Count * q)];
                Assert.AreEqual(exact, f.Quantile(q), exact * 0.25, "q " + q);
            }
            Assert.AreEqual(f.Quantile(0.5), f.P50);
            Assert.AreEqual(f.Quantile(0.99), f.P99);
        }

        [Test]
        public void NoFramesNoQuantile()
        {
            var f = new FrameStats();
            Assert.IsTrue(double.IsNaN(f.P50));
            Assert.IsTrue(double.IsNaN(f.WindowQuantile(0.99)));
            Assert.AreEqual(0, f.FrameCount);
        }

        [Test]
        public void ImpossibleFramesAreIgnored()
        {
            var f = new FrameStats();
            f.RecordFrame(double.NaN);
            f.RecordFrame(double.PositiveInfinity);
            f.RecordFrame(-1);
            f.RecordFrame(double.NegativeInfinity);
            Assert.AreEqual(0, f.FrameCount);
            f.RecordFrame(0);
            f.RecordFrame(1e9); // an hour-long frame is a frame (it lands in the +Inf bucket)
            Assert.AreEqual(2, f.FrameCount);
        }

        [Test]
        public void TheRecentWindowForgetsOldFrames()
        {
            var f = new FrameStats(null, 50, 3);
            for (int i = 0; i < 100; i++)
                f.RecordFrame(200);
            f.Rotate();
            Assert.AreEqual(200, f.WindowQuantile(0.5), 200 * 0.25);
            for (int slice = 0; slice < 3; slice++)
            {
                for (int i = 0; i < 100; i++)
                    f.RecordFrame(10);
                f.Rotate();
            }
            Assert.AreEqual(10, f.WindowQuantile(0.99), 10 * 0.25, "the slow slice left the three-slice window");
            Assert.AreEqual(200, f.Quantile(0.99), 200 * 0.25, "while the whole-run quantile still remembers it");
            f.Rotate();
            f.Rotate();
            f.Rotate();
            Assert.IsTrue(double.IsNaN(f.WindowQuantile(0.5)), "an idle window has no frames");
        }

        [Test]
        public void OnlyStallsAtOrAboveTheThresholdAreKept_AndNamesAreBounded()
        {
            MetricsRegistry r = TelemetryTestKit.NewRegistry();
            var f = new FrameStats(r, 50);
            f.NoteStall("save", 49.9);
            f.NoteStall("save", double.NaN);
            f.NoteStall("save", -5);
            f.NoteStall("save", double.PositiveInfinity);
            Assert.AreEqual(0, f.StallCount);
            f.NoteStall("scene_load", 50);
            f.NoteStall("scene_load", 400);
            f.NoteStall("a.b_1", 90);
            f.NoteStall("Has Space", 90);
            f.NoteStall(null, 90);
            f.NoteStall("", 90);
            f.NoteStall(new string('x', 33), 90);
            Assert.AreEqual(7, f.StallCount);
            Assert.AreEqual(2, TelemetryTestKit.Value(r, "sm_main_thread_stalls_total", "op", "scene_load"));
            Assert.AreEqual(1, TelemetryTestKit.Value(r, "sm_main_thread_stalls_total", "op", "a.b_1"));
            Assert.AreEqual(4, TelemetryTestKit.Value(r, "sm_main_thread_stalls_total", "op", "other"), "bad names are 'other', not invented series");
            Assert.AreEqual(7, r.Snapshot().Find("sm_main_thread_blocked_ms").Series[0].Count);
            Assert.AreEqual(7, f.RecentStalls.Count);
            Assert.AreEqual("scene_load", f.RecentStalls[0].Name);
            Assert.AreEqual(50, f.RecentStalls[0].Ms);
        }

        [Test]
        public void InventingStallNamesCannotGrowAnything()
        {
            MetricsRegistry r = TelemetryTestKit.NewRegistry();
            var f = new FrameStats(r);
            for (int i = 0; i < 50_000; i++)
                f.NoteStall("op_" + i, 100);
            FamilySnapshot fam = r.Snapshot().Find("sm_main_thread_stalls_total");
            Assert.LessOrEqual(fam.Series.Count, 34, "32 names, 'other', and the overflow series at the very most");
            Assert.AreEqual(50_000, fam.Series.Sum(s => s.Value), "nothing is lost: the rest counts as other");
            Assert.AreEqual(16, f.RecentStalls.Count, "only the last 16 stalls are remembered");
            Assert.AreEqual(50_000, f.StallCount);
        }

        [Test]
        public void ManyThreadsRecordingFramesLoseNothing()
        {
            var f = new FrameStats(TelemetryTestKit.NewRegistry());
            var threads = new List<Thread>();
            var stop = new ManualResetEventSlim(false);
            for (int t = 0; t < 8; t++)
            {
                var th = new Thread(() =>
                {
                    for (int i = 0; i < 100_000; i++)
                    {
                        f.RecordFrame(i % 40);
                        if (i % 5000 == 0)
                            f.NoteStall("tick", 60);
                    }
                });
                threads.Add(th);
                th.Start();
            }
            var rotator = new Thread(() =>
            {
                while (!stop.IsSet)
                {
                    f.Rotate();
                    f.WindowQuantile(0.99);
                    f.Quantile(0.5);
                    Thread.Sleep(1);
                }
            });
            rotator.Start();
            foreach (Thread th in threads)
                Assert.IsTrue(th.Join(60_000));
            stop.Set();
            Assert.IsTrue(rotator.Join(10_000));
            Assert.AreEqual(800_000, f.FrameCount);
            Assert.AreEqual(8 * 20, f.StallCount);
        }

        [Test]
        public void RecordingAFrameAllocatesNothing_AndIsFast()
        {
            var f = new FrameStats(TelemetryTestKit.NewRegistry());
            for (int i = 0; i < 50_000; i++)
                f.RecordFrame(i % 30);
            long overhead = TelemetryTestKit.MeasurementOverhead();
            long before = TelemetryTestKit.Allocated();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            const int N = 2_000_000;
            for (int i = 0; i < N; i++)
                f.RecordFrame(i % 30);
            double ns = sw.Elapsed.TotalMilliseconds * 1e6 / N;
            long used = TelemetryTestKit.Allocated() - before - overhead;
            if (TelemetryTestKit.PreciseAllocations)
                Assert.LessOrEqual(used, 512, "bytes allocated by two million RecordFrame calls");
            TestContext.Out.WriteLine(string.Format(CultureInfo.InvariantCulture, "MEASURED (4-core shared container, .NET 8 JIT): FrameStats.RecordFrame {0:F1} ns per call (local histogram plus the registry histogram)", ns));
            Assert.Less(ns, 2000, "a sanity bound only");
        }

        [Test]
        public void TheStallThresholdIsConfigurable_AndNonsenseFallsBackToTheDefault()
        {
            Assert.AreEqual(50, new FrameStats().StallThresholdMs);
            Assert.AreEqual(20, new FrameStats(null, 20).StallThresholdMs);
            Assert.AreEqual(50, new FrameStats(null, 0).StallThresholdMs);
            Assert.AreEqual(50, new FrameStats(null, -5).StallThresholdMs);
            Assert.AreEqual(50, new FrameStats(null, double.NaN).StallThresholdMs);
            var f = new FrameStats(null, 20);
            f.NoteStall("x", 25);
            Assert.AreEqual(1, f.StallCount);
        }
    }
}
#endif
