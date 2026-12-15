#if SM_LOADTEST
using System;
using System.Collections.Generic;
using GameNet.Telemetry;

namespace GameNet.LoadTest
{
    /// <summary>
    /// One second of what <see cref="PerfSampler"/> saw. Every number that a platform may not give is a nullable: null = UNAVAILABLE (the counter does not exist here, or it only exists in a development build), never zero.
    /// </summary>
    public sealed class PerfSample
    {
        /// <summary>Seconds since the sampler started (monotonic clock of the sampler).</summary>
        public double AtSeconds;
        public int Frames;
        /// <summary>Wall-clock time between frames in milliseconds: mean and worst frame of this second. On a server capped at its tick rate this is the cadence the server really kept.</summary>
        public double FrameMsMean;
        public double FrameMsMax;
        /// <summary>CPU time of the main thread per frame (FrameTimingManager); null when the platform does not report it (a headless server usually does not).</summary>
        public double? MainThreadCpuMs;
        /// <summary>Managed allocation per frame in bytes (Profiler counter; development builds and the Editor only).</summary>
        public double? GcAllocBytesPerFrame;
        public double? TotalUsedMemoryMb;
        public double? GcUsedMemoryMb;
        public double? SystemUsedMemoryMb;
        public double? WorkingSetMb;
        /// <summary>Process CPU as cores in use (1.0 = one core fully busy); null for the first second.</summary>
        public double? ProcessCpuCores;
        /// <summary>CLIENT RENDERING counters per frame (Profiler Render category; development builds and the Editor only, and only where a graphics device exists).</summary>
        public double? DrawCalls;
        public double? Batches;
        public double? SetPassCalls;
        public double? Triangles;
        /// <summary>Network bytes per second as Fish-Net's traffic statistics report them (see FishNetTrafficProbe); null when not available. Bots have no connection, so this is only about real clients.</summary>
        public double? BytesInPerSecond;
        public double? BytesOutPerSecond;
        public int Bots;
        public int Players;
    }

    /// <summary>What one frame brings to the aggregator: the wall-clock frame time and whatever counters could be read this frame.</summary>
    public struct PerfFrame
    {
        public double FrameMs;
        public double? MainThreadCpuMs;
        public double? GcAllocBytes;
        public double? TotalUsedMemoryMb;
        public double? GcUsedMemoryMb;
        public double? SystemUsedMemoryMb;
        public double? DrawCalls;
        public double? Batches;
        public double? SetPassCalls;
        public double? Triangles;
    }

    /// <summary>
    /// Folds frames into one <see cref="PerfSample"/> per second. A counter that was unavailable in EVERY frame of the second stays null; a counter that was there in some frames is the mean of those frames. Pure: the caller gives the time.
    /// Nothing here grows: the state is a handful of running sums.
    /// </summary>
    public sealed class PerfAggregator
    {
        private sealed class Mean
        {
            public double Sum;
            public int N;
            public void Add(double? v)
            {
                if (v.HasValue && !double.IsNaN(v.Value) && !double.IsInfinity(v.Value))
                {
                    Sum += v.Value;
                    N++;
                }
            }
            public double? Value => N == 0 ? (double?)null : Sum / N;
            public void Reset()
            {
                Sum = 0;
                N = 0;
            }
        }

        private readonly Mean cpu = new Mean(), gc = new Mean(), total = new Mean(), gcUsed = new Mean(), sys = new Mean(), draw = new Mean(), batches = new Mean(), setPass = new Mean(), tris = new Mean();
        private double secondStart = double.NaN;
        private double frameSum, frameMax;
        private int frames;

        /// <summary>Seconds per sample (1 = the documented once-per-second sampling).</summary>
        public double IntervalSeconds { get; }

        public PerfAggregator(double intervalSeconds = 1.0)
        {
            IntervalSeconds = intervalSeconds > 0.01 ? intervalSeconds : 1.0;
        }

        /// <summary>Adds a frame that ended at <paramref name="nowSeconds"/>. Returns true and a sample when the interval is over.</summary>
        public bool AddFrame(double nowSeconds, in PerfFrame f, out PerfSample sample)
        {
            sample = null;
            if (double.IsNaN(nowSeconds) || double.IsInfinity(nowSeconds))
                return false;
            if (double.IsNaN(secondStart))
                secondStart = nowSeconds;
            if (!double.IsNaN(f.FrameMs) && !double.IsInfinity(f.FrameMs) && f.FrameMs >= 0)
            {
                frames++;
                frameSum += f.FrameMs;
                if (f.FrameMs > frameMax)
                    frameMax = f.FrameMs;
            }
            cpu.Add(f.MainThreadCpuMs);
            gc.Add(f.GcAllocBytes);
            total.Add(f.TotalUsedMemoryMb);
            gcUsed.Add(f.GcUsedMemoryMb);
            sys.Add(f.SystemUsedMemoryMb);
            draw.Add(f.DrawCalls);
            batches.Add(f.Batches);
            setPass.Add(f.SetPassCalls);
            tris.Add(f.Triangles);
            if (nowSeconds - secondStart < IntervalSeconds)
                return false;
            sample = new PerfSample
            {
                AtSeconds = nowSeconds,
                Frames = frames,
                FrameMsMean = frames == 0 ? 0 : frameSum / frames,
                FrameMsMax = frameMax,
                MainThreadCpuMs = cpu.Value,
                GcAllocBytesPerFrame = gc.Value,
                TotalUsedMemoryMb = total.Value,
                GcUsedMemoryMb = gcUsed.Value,
                SystemUsedMemoryMb = sys.Value,
                DrawCalls = draw.Value,
                Batches = batches.Value,
                SetPassCalls = setPass.Value,
                Triangles = tris.Value,
            };
            secondStart = nowSeconds;
            frames = 0;
            frameSum = 0;
            frameMax = 0;
            cpu.Reset();
            gc.Reset();
            total.Reset();
            gcUsed.Reset();
            sys.Reset();
            draw.Reset();
            batches.Reset();
            setPass.Reset();
            tris.Reset();
            return true;
        }
    }

    /// <summary>A bounded ring of samples: when it is full the oldest is dropped (and counted). It never grows.</summary>
    public sealed class SampleRing
    {
        private readonly PerfSample[] items;
        private int head;
        private int count;

        public int Capacity => items.Length;
        public int Count => count;
        public long Dropped { get; private set; }

        public SampleRing(int capacity)
        {
            items = new PerfSample[Math.Max(1, capacity)];
        }

        public void Add(PerfSample s)
        {
            if (s == null)
                return;
            if (count == items.Length)
            {
                items[head] = s;
                head = (head + 1) % items.Length;
                Dropped++;
                return;
            }
            items[(head + count) % items.Length] = s;
            count++;
        }

        /// <summary>Oldest first.</summary>
        public PerfSample[] ToArray()
        {
            var r = new PerfSample[count];
            for (int i = 0; i < count; i++)
                r[i] = items[(head + i) % items.Length];
            return r;
        }

        public void Clear()
        {
            Array.Clear(items, 0, items.Length);
            head = 0;
            count = 0;
            Dropped = 0;
        }
    }

    /// <summary>
    /// Counts observations in the Telemetry log-spaced buckets (<see cref="HistogramBuckets"/>, the same helper the SLO evaluator reads) and keeps the exact maximum and mean. Percentiles come from the bucket counts, so they have the resolution of the
    /// buckets (about 15 % wide); they are clamped into the observed [min, max] so that p50 &lt;= p95 &lt;= p99 &lt;= max always holds. Bounded: a fixed array.
    /// </summary>
    public sealed class PerfHistogram
    {
        private readonly double[] bounds;
        private readonly long[] counts;
        private double sum;
        private double min = double.MaxValue;
        private double max;

        public long Count { get; private set; }
        public double Max => Count == 0 ? 0 : max;
        public double Min => Count == 0 ? 0 : min;
        public double Mean => Count == 0 ? 0 : sum / Count;

        /// <summary>Bounds for a time in milliseconds: 0.2 ms to 2000 ms, 15 buckets per decade (60 buckets, about 16 % wide). Coarse: use <see cref="FineMillisecondBounds"/> where a verdict depends on the exact value.</summary>
        public static double[] MillisecondBounds() => HistogramBuckets.LogSpaced(0.2, 2000, 15);

        /// <summary>
        /// FINE bounds for a frame time: 0.2 ms to 2000 ms, 200 buckets per decade (about 1.2 % wide, 801 bounds). The objectives are multiples of the tick interval (1.10 x and 1.25 x), and with 16 % wide buckets a limit that lies inside a bucket is decided by the linear
        /// interpolation inside it: a healthy server that sits on a bucket edge was judged as breaking at about half of all tick rates. These bounds are built here (the Telemetry helper stops at 64 buckets, which is right for a live registry) and are only ever used
        /// for the frame histogram of ONE run, whose snapshot is read once.
        /// </summary>
        public static double[] FineMillisecondBounds()
        {
            const int perDecade = 200;
            double step = Math.Pow(10.0, 1.0 / perDecade);
            var list = new List<double>(perDecade * 4 + 2);
            double v = 0.2;
            for (int i = 0; i < 10000; i++)
            {
                double r = Math.Round(v * 1e6) / 1e6;
                if (list.Count == 0 || r > list[list.Count - 1])
                    list.Add(r);
                if (r >= 2000)
                    break;
                v *= step;
            }
            return list.ToArray();
        }

        public PerfHistogram(double[] boundsMs = null)
        {
            bounds = HistogramBuckets.Sanitize(boundsMs) ?? MillisecondBounds();
            counts = new long[bounds.Length + 1];
        }

        private PerfHistogram(double[] fineBounds, bool fine)
        {
            bounds = fineBounds;
            counts = new long[bounds.Length + 1];
        }

        /// <summary>A histogram with the <see cref="FineMillisecondBounds"/> (more than <see cref="HistogramBuckets.MaxBuckets"/> buckets: for one run's frame times only).</summary>
        public static PerfHistogram CreateFine() => new PerfHistogram(FineMillisecondBounds(), true);

        /// <summary>The per-bucket counts (one more than <see cref="Bounds"/>: the last is the +Inf bucket) and the sum, for a snapshot the SLO evaluator reads.</summary>
        public long[] CountsCopy() => (long[])counts.Clone();

        public double Sum => sum;

        public double[] Bounds => (double[])bounds.Clone();

        public void Observe(double v)
        {
            if (double.IsNaN(v) || double.IsInfinity(v) || v < 0)
                return;
            counts[HistogramBuckets.IndexOf(bounds, v)]++;
            Count++;
            sum += v;
            if (v < min)
                min = v;
            if (v > max)
                max = v;
        }

        /// <summary>The q-quantile (0..1), clamped into [min, max]; 0 when empty.</summary>
        public double Quantile(double q)
        {
            if (Count == 0)
                return 0;
            double v = HistogramBuckets.Quantile(bounds, counts, q);
            if (double.IsNaN(v))
                return 0;
            return Math.Min(max, Math.Max(min, v));
        }

        public void Reset()
        {
            Array.Clear(counts, 0, counts.Length);
            Count = 0;
            sum = 0;
            min = double.MaxValue;
            max = 0;
        }
    }

    /// <summary>Counts and times one kind of operation the bots caused on the server (spawn, attack, portal entry...): the time is wall-clock milliseconds on the main thread around the call.</summary>
    public sealed class OperationTimer
    {
        public string Name { get; }
        private readonly PerfHistogram histogram = new PerfHistogram();
        private double totalMs;

        public OperationTimer(string name)
        {
            Name = name ?? "";
        }

        public long Count => histogram.Count;
        public double TotalMs => totalMs;

        public void Add(double ms)
        {
            if (double.IsNaN(ms) || double.IsInfinity(ms) || ms < 0)
                return;
            histogram.Observe(ms);
            totalMs += ms;
        }

        public double MeanMs => histogram.Count == 0 ? 0 : totalMs / histogram.Count;
        public double Percentile(double q) => histogram.Quantile(q);
        public void Reset()
        {
            histogram.Reset();
            totalMs = 0;
        }
    }
}
#endif
