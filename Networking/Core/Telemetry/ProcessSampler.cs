using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using GameNet.Diagnostics;

namespace GameNet.Telemetry
{
    /// <summary>One reading of the process: the numbers the sampler turns into metrics. A flag says whether the platform could give the number at all.</summary>
    public sealed class ProcessReading
    {
        public bool CpuOk { get; set; }
        /// <summary>Total processor time (user + system) used by the process so far, in seconds.</summary>
        public double CpuSeconds { get; set; }
        public bool WorkingSetOk { get; set; }
        public long WorkingSetBytes { get; set; }
        public bool ThreadsOk { get; set; }
        public int Threads { get; set; }
        public long GcHeapBytes { get; set; }
        public int Gen0Collections { get; set; }
        public int Gen1Collections { get; set; }
        public int Gen2Collections { get; set; }
    }

    public sealed class ProcessSamplerOptions
    {
        /// <summary>Milliseconds between samples (at least 100). Default 5000.</summary>
        public int IntervalMs { get; set; } = 5000;

        /// <summary>How long <see cref="ProcessSampler.Stop"/> waits for the thread.</summary>
        public int StopTimeoutMs { get; set; } = 3000;

        /// <summary>How long one tick waits for the user callbacks (readiness checks, tick handlers) before it goes on without them (at least 100; default 3000). They run on a pool thread, never on the sampler thread.</summary>
        public int CallbackDeadlineMs { get; set; } = 3000;

        public ILogSink LogSink { get; set; }

        /// <summary>A monotonic clock in milliseconds (tests).</summary>
        public Func<long> ClockMs { get; set; }
    }

    /// <summary>
    /// Samples the process (CPU time, working set, GC counts, heap, thread count) into metrics from ONE dedicated background thread, and on every tick also publishes the frame statistics, beats the health model's liveness heartbeat,
    /// publishes readiness as <c>sm_ready</c> and runs any tick handlers (an SLO monitor, say). LIVENESS IS INDEPENDENT OF ALL THE USER CODE: the heartbeat is beaten before anything user-supplied runs, the readiness checks and the tick handlers run on a
    /// pool thread (one callback phase at a time, abandoned, never killed, when it does not finish within <see cref="ProcessSamplerOptions.CallbackDeadlineMs"/>; a tick that finds the previous phase still running skips it and counts
    /// <c>sm_process_sampler_errors_total</c>), so a database check that hangs cannot stop the heartbeat or the sampling. Nothing here touches Unity: it uses <c>System.Diagnostics.Process</c> and <c>GC</c>, wrapped so that a platform that does not give a number
    /// leaves that gauge alone (and a probe that throws is counted in <c>sm_process_sampler_errors_total</c>, never fatal).
    /// <para>CPU: <c>sm_process_cpu_seconds_total</c> is the cumulative CPU time (Process.TotalProcessorTime deltas); <c>sm_process_cpu_ratio</c> is the share since the last sample (1.0 = one core fully busy; 4.0 = four cores).</para>
    /// The thread stops cooperatively: it waits on an event with the sampling interval as its timeout and <see cref="Stop"/> sets the event.
    /// </summary>
    public sealed class ProcessSampler : IStoppable
    {
        private readonly IMetrics metrics;
        private readonly HealthModel health;
        private readonly FrameStats frames;
        private readonly Func<ProcessReading> probe;
        private readonly Func<long> clockMs;
        private readonly int intervalMs;
        private readonly int stopTimeoutMs;
        private readonly int callbackDeadlineMs;
        private int callbackBusy; // 1 while a callback phase is running on the pool
        private int callbackSkips;
        private readonly SMLog log;
        // created when the first valid number arrives: a platform that cannot give a number shows no gauge for it, not a zero that looks like a reading
        private ICounter cpuSeconds;
        private IGauge cpuRatio;
        private IGauge workingSet;
        private IGauge threads;
        private IGauge frameP50;
        private IGauge frameP99;
        private readonly IGauge heap;
        private readonly IGauge uptime;
        private readonly ICounter errors;
        private readonly ICounter[] gc = new ICounter[3];
        private readonly List<Action> handlers = new List<Action>();
        private readonly object gate = new object();
        private readonly ManualResetEventSlim stopEvent = new ManualResetEventSlim(false);
        private Thread thread;
        private int state; // 0 new, 1 running, 2 stopped
        private long startMs;
        private bool haveBaseline;
        private double lastCpu;
        private long lastCpuAtMs;
        private readonly int[] lastGc = new int[3];
        private long samples;
        private volatile ProcessReading last;

        public ProcessSampler(IMetrics metrics, HealthModel health = null, FrameStats frames = null, ProcessSamplerOptions options = null, Func<ProcessReading> probe = null)
        {
            ProcessSamplerOptions o = options ?? new ProcessSamplerOptions();
            this.metrics = metrics ?? NullMetrics.Instance;
            this.health = health;
            this.frames = frames;
            this.probe = probe ?? new DefaultProbe().Read;
            clockMs = o.ClockMs ?? StopwatchClock.NowMs;
            intervalMs = Math.Max(100, o.IntervalMs);
            stopTimeoutMs = Math.Max(100, o.StopTimeoutMs);
            callbackDeadlineMs = Math.Min(60_000, Math.Max(100, o.CallbackDeadlineMs));
            log = new SMLog(o.LogSink, "telemetry.sampler");
            heap = this.metrics.Gauge("sm_process_gc_heap_bytes", "Managed heap size");
            uptime = this.metrics.Gauge("sm_process_uptime_seconds", "Seconds since the sampler started");
            errors = this.metrics.Counter("sm_process_sampler_errors_total", "Process samples that failed");
            gc[0] = this.metrics.Counter("sm_process_gc_collections_total{gen=\"0\"}", "Garbage collections by generation");
            gc[1] = this.metrics.Counter("sm_process_gc_collections_total{gen=\"1\"}", "Garbage collections by generation");
            gc[2] = this.metrics.Counter("sm_process_gc_collections_total{gen=\"2\"}", "Garbage collections by generation");
        }

        public bool IsRunning
        {
            get
            {
                lock (gate)
                    return state == 1 && thread != null && thread.IsAlive;
            }
        }

        /// <summary>How many samples were taken.</summary>
        public long SampleCount => Interlocked.Read(ref samples);

        /// <summary>The latest reading, or null before the first sample.</summary>
        public ProcessReading Last => last;

        /// <summary>Runs <paramref name="handler"/> on the sampler thread after every sample (it must be quick; an exception in it is swallowed and counted). Add handlers before <see cref="Start"/>.</summary>
        public void AddTickHandler(Action handler)
        {
            if (handler == null)
                throw new ArgumentNullException(nameof(handler));
            lock (gate)
                handlers.Add(handler);
        }

        /// <summary>Starts the thread (one sample is taken at once). Returns false when it was already started or stopped.</summary>
        public bool Start()
        {
            lock (gate)
            {
                if (state != 0)
                    return false;
                state = 1;
                startMs = clockMs();
                thread = new Thread(Run) { IsBackground = true, Name = "smtel-sampler" };
                thread.Start();
                return true;
            }
        }

        public bool Stop()
        {
            Thread t;
            lock (gate)
            {
                if (state == 2)
                    return thread == null || !thread.IsAlive;
                state = 2;
                t = thread;
            }
            stopEvent.Set();
            bool left = true;
            if (t != null && t != Thread.CurrentThread)
                left = t.Join(stopTimeoutMs);
            health?.BeatsStopped();
            return left;
        }

        public void Dispose() => Stop();

        private void Run()
        {
            while (!stopEvent.IsSet)
            {
                try
                {
                    SampleOnce();
                }
                catch (Exception e)
                {
                    errors.Inc();
                    log.Warn("sampling failed", "error", e.GetType().Name);
                }
                if (stopEvent.Wait(intervalMs))
                    break;
            }
        }

        /// <summary>Takes one sample now (the thread calls this on every tick; tests call it directly).</summary>
        public void SampleOnce()
        {
            long now = clockMs();
            if (startMs == 0)
                startMs = now;
            ProcessReading r;
            try
            {
                r = probe();
            }
            catch (Exception e)
            {
                errors.Inc();
                log.Warn("the process probe failed", "error", e.GetType().Name);
                r = null;
            }
            if (r != null)
            {
                last = r;
                if (r.CpuOk)
                {
                    if (cpuSeconds == null)
                        cpuSeconds = metrics.Counter("sm_process_cpu_seconds_total", "CPU time used by the process");
                    if (haveBaseline)
                    {
                        double delta = r.CpuSeconds - lastCpu;
                        long wall = now - lastCpuAtMs;
                        if (delta > 0)
                            cpuSeconds.Inc(delta);
                        if (wall > 0 && delta >= 0)
                        {
                            if (cpuRatio == null)
                                cpuRatio = metrics.Gauge("sm_process_cpu_ratio", "CPU time used since the last sample divided by elapsed time (1 = one core)");
                            cpuRatio.Set(delta / (wall / 1000.0));
                        }
                    }
                    lastCpu = r.CpuSeconds;
                    lastCpuAtMs = now;
                    haveBaseline = true;
                }
                if (r.WorkingSetOk)
                {
                    if (workingSet == null)
                        workingSet = metrics.Gauge("sm_process_working_set_bytes", "Working set of the process");
                    workingSet.Set(r.WorkingSetBytes);
                }
                if (r.ThreadsOk)
                {
                    if (threads == null)
                        threads = metrics.Gauge("sm_process_threads", "Threads in the process");
                    threads.Set(r.Threads);
                }
                heap.Set(r.GcHeapBytes);
                int[] g = { r.Gen0Collections, r.Gen1Collections, r.Gen2Collections };
                for (int i = 0; i < 3; i++)
                {
                    if (samples > 0 && g[i] > lastGc[i])
                        gc[i].Inc(g[i] - lastGc[i]);
                    lastGc[i] = g[i];
                }
            }
            uptime.Set((now - startMs) / 1000.0);
            if (frames != null)
            {
                frames.Rotate();
                double p50 = frames.WindowQuantile(0.5);
                double p99 = frames.WindowQuantile(0.99);
                if (!double.IsNaN(p50))
                {
                    if (frameP50 == null)
                        frameP50 = metrics.Gauge("sm_frame_time_p50_ms", "Median frame time over the recent window");
                    frameP50.Set(p50);
                }
                if (!double.IsNaN(p99))
                {
                    if (frameP99 == null)
                        frameP99 = metrics.Gauge("sm_frame_time_p99_ms", "99th percentile frame time over the recent window");
                    frameP99.Set(p99);
                }
            }
            Interlocked.Increment(ref samples);
            health?.Beat();
            RunCallbacks();
        }

        /// <summary>Readiness publication and the tick handlers: user code, run on a pool thread with a deadline so that it can never stop the heartbeat.</summary>
        private void RunCallbacks()
        {
            Action[] copy;
            lock (gate)
                copy = handlers.ToArray();
            if (health == null && copy.Length == 0)
                return;
            if (Interlocked.CompareExchange(ref callbackBusy, 1, 0) != 0)
            {
                // the previous phase is still running (a check or a handler is stuck): do not pile up threads behind it
                errors.Inc();
                if (Interlocked.Increment(ref callbackSkips) == 1)
                    log.Warn("a readiness check or a tick handler has not returned: this tick skips them", "deadline_ms", callbackDeadlineMs.ToString(CultureInfo.InvariantCulture));
                return;
            }
            Interlocked.Exchange(ref callbackSkips, 0);
            var done = new ManualResetEventSlim(false);
            health?.EnterCallbackPhase();
            try
            {
                bool queued;
                try
                {
                    ThreadPool.UnsafeQueueUserWorkItem(_ => CallbackPhase(copy, done), null);
                    queued = true;
                }
                catch (Exception)
                {
                    queued = false;
                }
                if (!queued)
                {
                    CallbackPhase(copy, done);
                    return;
                }
                long waitUntil = Stopwatch.GetTimestamp() + callbackDeadlineMs * Stopwatch.Frequency / 1000;
                while (!done.Wait(50))
                {
                    if (stopEvent.IsSet || Stopwatch.GetTimestamp() >= waitUntil)
                        break;
                }
            }
            finally
            {
                health?.ExitCallbackPhase();
            }
        }

        private void CallbackPhase(Action[] copy, ManualResetEventSlim done)
        {
            try
            {
                try
                {
                    health?.Publish(metrics);
                }
                catch (Exception)
                {
                    errors.Inc();
                }
                foreach (Action h in copy)
                {
                    try
                    {
                        h();
                    }
                    catch (Exception e)
                    {
                        errors.Inc();
                        log.Warn("a tick handler failed", "error", e.GetType().Name);
                    }
                }
            }
            finally
            {
                Interlocked.Exchange(ref callbackBusy, 0);
                done.Set();
            }
        }

        /// <summary>What the sampler reads on a real process.</summary>
        private sealed class DefaultProbe
        {
            private readonly Process process;

            public DefaultProbe()
            {
                try
                {
                    process = Process.GetCurrentProcess();
                }
                catch (Exception)
                {
                    process = null;
                }
            }

            public ProcessReading Read()
            {
                var r = new ProcessReading();
                if (process != null)
                {
                    try
                    {
                        process.Refresh();
                    }
                    catch (Exception)
                    {
                    }
                    try
                    {
                        r.CpuSeconds = process.TotalProcessorTime.TotalSeconds;
                        r.CpuOk = true;
                    }
                    catch (Exception)
                    {
                    }
                    try
                    {
                        r.WorkingSetBytes = process.WorkingSet64;
                        r.WorkingSetOk = true;
                    }
                    catch (Exception)
                    {
                    }
                    try
                    {
                        r.Threads = process.Threads.Count;
                        r.ThreadsOk = true;
                    }
                    catch (Exception)
                    {
                    }
                }
                r.GcHeapBytes = GC.GetTotalMemory(false);
                r.Gen0Collections = GC.CollectionCount(0);
                r.Gen1Collections = GC.CollectionCount(1);
                r.Gen2Collections = GC.CollectionCount(2);
                return r;
            }
        }
    }

    /// <summary>One stall noted by <see cref="FrameStats.NoteStall"/>.</summary>
    public sealed class StallRecord
    {
        public string Name { get; }
        public double Ms { get; }
        public long AtMs { get; }

        internal StallRecord(string name, double ms, long atMs)
        {
            Name = name;
            Ms = ms;
            AtMs = atMs;
        }
    }

    /// <summary>
    /// What the Unity layer tells the telemetry module about the main thread. The whole API is two calls:
    /// <list type="bullet">
    /// <item><description><c>RecordFrame(ms)</c>, once per frame (for example <c>RecordFrame(Time.unscaledDeltaTime * 1000.0)</c>): a binary search over fixed log-spaced buckets and one interlocked add: lock-free, allocation-free, tens of nanoseconds.</description></item>
    /// <item><description><c>NoteStall(name, ms)</c>, when an operation blocked the main thread (a save, a scene load, a synchronous database call): only those at or above <see cref="StallThresholdMs"/> (50 ms) are kept; the name is a short code
    /// ("scene_load", "save_flush"), lower-case letters, digits, '_' and '.', up to 32 characters, and at most 32 different names are tracked (the rest count as "other"), so a caller cannot grow anything by inventing names.</description></item>
    /// </list>
    /// <see cref="Quantile"/> answers percentiles of ALL frames so far from the log-bucket histogram (12 buckets per decade: an estimate is never more than a factor of 10^(1/12), about 1.21, away from the true value; a test checks it); <see cref="WindowQuantile"/> answers them over the recent window (the last <c>windowSlices</c> calls to <see cref="Rotate"/>:
    /// the sampler rotates on every tick, so with 5 s ticks and 12 slices it is the last minute). With an <see cref="IMetrics"/> the frames also feed <c>sm_frame_time_ms</c> and the stalls <c>sm_main_thread_blocked_ms</c> and
    /// <c>sm_main_thread_stalls_total{op}</c>. Thread-safe.
    /// </summary>
    public sealed class FrameStats
    {
        public const double DefaultStallThresholdMs = 50.0;
        private const int MaxStallNames = 32;
        private const int MaxRecentStalls = 16;

        private static readonly double[] FrameBuckets = { 1, 2, 4, 8, 12, 16, 20, 25, 33, 50, 75, 100, 150, 250, 500, 1000, 2500 };

        private readonly double[] bounds;
        private readonly long[] counts;
        private readonly long[][] slices;
        private readonly long[] lastTotals;
        private readonly object rotateGate = new object();
        private readonly IHistogram frameHistogram;
        private readonly IHistogram stallHistogram;
        private readonly IMetrics metrics;
        private readonly ConcurrentDictionary<string, ICounter> stallCounters = new ConcurrentDictionary<string, ICounter>(StringComparer.Ordinal);
        private readonly ICounter otherStalls;
        private readonly List<StallRecord> recent = new List<StallRecord>();
        private int slicePos;
        private int slicesFilled;
        private long stalls;

        public double StallThresholdMs { get; }

        public FrameStats(IMetrics metrics = null, double stallThresholdMs = DefaultStallThresholdMs, int windowSlices = 12)
        {
            this.metrics = metrics ?? NullMetrics.Instance;
            StallThresholdMs = stallThresholdMs > 0 ? stallThresholdMs : DefaultStallThresholdMs;
            bounds = HistogramBuckets.LogSpaced(0.25, 10_000, 12);
            counts = new long[bounds.Length + 1];
            slices = new long[Math.Max(1, windowSlices)][];
            for (int i = 0; i < slices.Length; i++)
                slices[i] = new long[counts.Length];
            lastTotals = new long[counts.Length];
            frameHistogram = this.metrics.Histogram("sm_frame_time_ms", "Frame time of the main thread", FrameBuckets);
            stallHistogram = this.metrics.Histogram("sm_main_thread_blocked_ms", "Duration of main-thread operations over the stall threshold");
            otherStalls = this.metrics.Counter("sm_main_thread_stalls_total{op=\"other\"}", "Main-thread operations over the stall threshold");
        }

        /// <summary>Records the duration of one frame in milliseconds. NaN, infinite and negative values are ignored.</summary>
        public void RecordFrame(double ms)
        {
            if (!(ms >= 0.0) || ms == double.PositiveInfinity)
                return;
            Interlocked.Increment(ref counts[HistogramBuckets.IndexOf(bounds, ms)]);
            frameHistogram.Observe(ms);
        }

        /// <summary>Notes that the operation <paramref name="name"/> blocked the main thread for <paramref name="ms"/> milliseconds. Below <see cref="StallThresholdMs"/> it is ignored.</summary>
        public void NoteStall(string name, double ms)
        {
            if (!(ms >= StallThresholdMs) || ms == double.PositiveInfinity)
                return;
            Interlocked.Increment(ref stalls);
            stallHistogram.Observe(ms);
            string key = Normalize(name);
            if (!stallCounters.TryGetValue(key, out ICounter c))
            {
                if (key == "other" || stallCounters.Count >= MaxStallNames)
                    c = otherStalls;
                else
                {
                    c = metrics.Counter("sm_main_thread_stalls_total{op=\"" + key + "\"}", "Main-thread operations over the stall threshold");
                    c = stallCounters.GetOrAdd(key, c);
                }
            }
            c.Inc();
            lock (recent)
            {
                if (recent.Count >= MaxRecentStalls)
                    recent.RemoveAt(0);
                recent.Add(new StallRecord(key, ms, StopwatchClock.NowMs()));
            }
        }

        private static string Normalize(string name)
        {
            if (string.IsNullOrEmpty(name) || name.Length > 32)
                return "other";
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                bool ok = (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_' || c == '.';
                if (!ok)
                    return "other";
            }
            return name;
        }

        /// <summary>Frames recorded so far.</summary>
        public long FrameCount
        {
            get
            {
                long n = 0;
                for (int i = 0; i < counts.Length; i++)
                    n += Volatile.Read(ref counts[i]);
                return n;
            }
        }

        /// <summary>Stalls noted so far (at or above the threshold).</summary>
        public long StallCount => Interlocked.Read(ref stalls);

        /// <summary>The most recent stalls (at most 16), oldest first.</summary>
        public IReadOnlyList<StallRecord> RecentStalls
        {
            get
            {
                lock (recent)
                    return recent.ToArray();
            }
        }

        public double P50 => Quantile(0.5);
        public double P99 => Quantile(0.99);

        /// <summary>The q-quantile (0..1) of every frame so far, in milliseconds; NaN when there are none.</summary>
        public double Quantile(double q)
        {
            var c = new long[counts.Length];
            for (int i = 0; i < c.Length; i++)
                c[i] = Volatile.Read(ref counts[i]);
            return HistogramBuckets.Quantile(bounds, c, q);
        }

        /// <summary>Closes the current slice of the recent window (the sampler calls it on every tick).</summary>
        public void Rotate()
        {
            lock (rotateGate)
            {
                long[] slice = slices[slicePos];
                for (int i = 0; i < counts.Length; i++)
                {
                    long total = Volatile.Read(ref counts[i]);
                    slice[i] = total - lastTotals[i];
                    lastTotals[i] = total;
                }
                slicePos = (slicePos + 1) % slices.Length;
                if (slicesFilled < slices.Length)
                    slicesFilled++;
            }
        }

        /// <summary>The q-quantile over the last <c>windowSlices</c> slices (frames recorded since the first <see cref="Rotate"/> only); NaN when the window holds no frame.</summary>
        public double WindowQuantile(double q)
        {
            var sum = new long[counts.Length];
            lock (rotateGate)
            {
                for (int s = 0; s < slicesFilled; s++)
                    for (int i = 0; i < sum.Length; i++)
                        sum[i] += slices[s][i];
            }
            return HistogramBuckets.Quantile(bounds, sum, q);
        }
    }
}
