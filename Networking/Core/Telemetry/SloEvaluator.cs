using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using GameNet.Diagnostics;

namespace GameNet.Telemetry
{
    public enum SloOutcome
    {
        Pass,
        Fail,
        /// <summary>There was nothing to judge: the metric does not exist, no observation fell in the window, or the window has not filled yet. See <see cref="SloTarget.MissingFails"/>.</summary>
        NoData,
    }

    /// <summary>The verdict on one target.</summary>
    public sealed class SloResult
    {
        public SloTarget Target { get; }
        public SloOutcome Outcome { get; }

        /// <summary>The number that was compared with the threshold; NaN when there was no data.</summary>
        public double Observed { get; }

        /// <summary>Why, in a few words (for a person or a log).</summary>
        public string Note { get; }

        /// <summary>The time the observation covers in milliseconds (the window, or less while it fills).</summary>
        public long SpanMs { get; }

        public SloResult(SloTarget target, SloOutcome outcome, double observed, string note, long spanMs)
        {
            Target = target;
            Outcome = outcome;
            Observed = observed;
            Note = outcome == SloOutcome.NoData && target.Planned ? "planned (no code emits this metric yet); " + (note ?? "") : note ?? "";
            SpanMs = spanMs;
        }

        /// <summary>True unless the target failed, or had no data and says that no data is a failure (a PLANNED target never fails for lack of data: see <see cref="SloTarget.Planned"/>).</summary>
        public bool Passed => Outcome == SloOutcome.Pass || (Outcome == SloOutcome.NoData && (!Target.MissingFails || Target.Planned));
    }

    /// <summary>The verdicts on every target of a file.</summary>
    public sealed class SloReport
    {
        public long AtMs { get; }
        public IReadOnlyList<SloResult> Results { get; }
        public int Failed { get; }

        public SloReport(long atMs, IReadOnlyList<SloResult> results)
        {
            AtMs = atMs;
            Results = results;
            int failed = 0;
            foreach (SloResult r in results)
                if (!r.Passed)
                    failed++;
            Failed = failed;
        }

        public bool AllPassed => Failed == 0;

        /// <summary>How many targets had no data (nothing measures them: a green report with this above zero is partly blind).</summary>
        public int NoData
        {
            get
            {
                int n = 0;
                foreach (SloResult r in Results)
                    if (r.Outcome == SloOutcome.NoData)
                        n++;
                return n;
            }
        }

        /// <summary>The ids of the targets that had no data.</summary>
        public IReadOnlyList<string> NoDataIds
        {
            get
            {
                var ids = new List<string>();
                foreach (SloResult r in Results)
                    if (r.Outcome == SloOutcome.NoData)
                        ids.Add(r.Target.Id);
                return ids;
            }
        }

        public IReadOnlyList<string> FailingIds
        {
            get
            {
                var ids = new List<string>();
                foreach (SloResult r in Results)
                    if (!r.Passed)
                        ids.Add(r.Target.Id);
                return ids;
            }
        }

        /// <summary>True when a failing target has at least this severity (a load run fails on <see cref="SloSeverity.Ticket"/> and above, a pager on <see cref="SloSeverity.Page"/>).</summary>
        public bool AnyFailingAtLeast(SloSeverity severity)
        {
            foreach (SloResult r in Results)
                if (!r.Passed && r.Target.Severity >= severity)
                    return true;
            return false;
        }

        public SloResult Find(string id)
        {
            foreach (SloResult r in Results)
                if (string.Equals(r.Target.Id, id, StringComparison.Ordinal))
                    return r;
            return null;
        }

        /// <summary>One line per target: <c>PASS login_latency_p99: p99 of sm_login_seconds = 0.8 (&lt;= 2) [window 5m]</c>.</summary>
        public string ToText()
        {
            var sb = new StringBuilder();
            foreach (SloResult r in Results)
            {
                SloTarget t = r.Target;
                sb.Append(r.Outcome == SloOutcome.Pass ? "PASS    " : r.Outcome == SloOutcome.Fail ? "FAIL    " : r.Passed ? "NO DATA " : "NO DATA!");
                sb.Append(' ').Append(t.Id).Append(": ").Append(t.StatisticText).Append(" of ").Append(t.Metric).Append(" = ");
                sb.Append(double.IsNaN(r.Observed) ? "n/a" : NumberText.Json(Math.Round(r.Observed, 6)));
                sb.Append(" (target ").Append(t.ComparisonText).Append(' ').Append(NumberText.Json(t.Threshold)).Append(')');
                if (r.Note.Length > 0)
                    sb.Append(" - ").Append(r.Note);
                sb.Append('\n');
            }
            return sb.ToString();
        }

        public string ToJson()
        {
            var w = new JsonWriter();
            w.BeginObject();
            w.Name("schema").String("sm-slo-report/1");
            w.Name("at_ms").Number(AtMs);
            w.Name("all_passed").Bool(AllPassed);
            w.Name("failed").Number((long)Failed);
            w.Name("no_data").Number((long)NoData);
            w.Name("results").BeginArray();
            foreach (SloResult r in Results)
            {
                SloTarget t = r.Target;
                w.BeginObject();
                w.Name("id").String(t.Id);
                w.Name("metric").String(t.Metric);
                w.Name("statistic").String(t.StatisticText);
                w.Name("comparison").String(t.ComparisonText);
                w.Name("threshold").Number(t.Threshold);
                w.Name("severity").String(t.Severity == SloSeverity.Page ? "page" : t.Severity == SloSeverity.Ticket ? "ticket" : "info");
                w.Name("outcome").String(r.Outcome == SloOutcome.Pass ? "pass" : r.Outcome == SloOutcome.Fail ? "fail" : "no_data");
                w.Name("passed").Bool(r.Passed);
                w.Name("observed").Number(r.Observed);
                w.Name("window_ms").Number(t.WindowMs);
                w.Name("span_ms").Number(r.SpanMs);
                w.Name("note").String(r.Note);
                w.EndObject();
            }
            w.EndArray();
            w.EndObject();
            return w.ToString();
        }
    }

    /// <summary>
    /// Judges a <see cref="MetricSnapshot"/> against an <see cref="SloFile"/>: pass or fail per target (or no data).
    /// <para><see cref="Evaluate"/> is for a LIVE process: call it on every sampler tick with a fresh snapshot. The evaluator keeps a few thin samples per target (not whole snapshots: at most about 240 per target, only the numbers the target needs)
    /// so that rates, increases and percentiles are computed over the target's WINDOW. Until a window has filled it judges the span it has (and says so); under 5 seconds of data it says "no data" instead of guessing.</para>
    /// <para><see cref="EvaluateBetween"/> is for a RUN with a beginning and an end (a load test): the two snapshots are the window, the target's window is ignored, and nothing is remembered.</para>
    /// Percentiles are estimated from the bucket counts (see <see cref="HistogramBuckets.Quantile"/>), which have the resolution of the buckets. Thread-safe.
    /// </summary>
    public sealed class SloEvaluator
    {
        /// <summary>Less data than this and a rate or a percentile is not judged.</summary>
        public const long MinSpanMs = 5000;
        private const int MaxSamplesPerTarget = 512;

        private readonly SloFile file;
        private readonly object gate = new object();
        private readonly Dictionary<string, List<Sample>> history = new Dictionary<string, List<Sample>>(StringComparer.Ordinal);

        public SloEvaluator(SloFile file)
        {
            this.file = file ?? throw new ArgumentNullException(nameof(file));
        }

        public SloFile File => file;

        /// <summary>How many thin samples are kept over all targets (bounded: at most 512 per target).</summary>
        public int StoredSampleCount
        {
            get
            {
                lock (gate)
                {
                    int n = 0;
                    foreach (List<Sample> ring in history.Values)
                        n += ring.Count;
                    return n;
                }
            }
        }

        /// <summary>Forgets every sample (after the registry was replaced, say).</summary>
        public void Reset()
        {
            lock (gate)
                history.Clear();
        }

        public SloReport Evaluate(MetricSnapshot current)
        {
            if (current == null)
                throw new ArgumentNullException(nameof(current));
            var results = new List<SloResult>(file.Targets.Count);
            lock (gate)
            {
                foreach (SloTarget t in file.Targets)
                {
                    Sample cur = Extract(t, current);
                    if (t.Statistic == SloStatistic.Value)
                    {
                        results.Add(Judge(t, cur, null, 0, 0));
                        continue;
                    }
                    long now = current.TakenAtMs;
                    long startAt = now - current.UptimeMs;
                    long window = t.WindowMs;
                    List<Sample> ring = null;
                    Sample baseline = null;
                    long baselineAt = startAt;
                    if (window > 0)
                    {
                        if (!history.TryGetValue(t.Id, out ring))
                        {
                            ring = new List<Sample>();
                            history[t.Id] = ring;
                        }
                        if (ring.Count > 0 && now < ring[ring.Count - 1].AtMs)
                            ring.Clear(); // the clock of the snapshots went backwards: another registry
                        for (int i = ring.Count - 1; i >= 0; i--)
                            if (ring[i].AtMs <= now - window)
                            {
                                baseline = ring[i];
                                baselineAt = ring[i].AtMs;
                                break;
                            }
                    }
                    long span = now - baselineAt;
                    SloResult r;
                    if (span < MinSpanMs)
                        r = new SloResult(t, SloOutcome.NoData, double.NaN, "warming up: " + NumberText.Json(span / 1000.0) + " s of data", span);
                    else
                        r = Judge(t, cur, baseline, span, window);
                    results.Add(r);
                    if (ring != null)
                        Store(ring, cur, now, window);
                }
            }
            return new SloReport(current.TakenAtMs, results);
        }

        /// <summary>Judges the run that began at <paramref name="baseline"/> and ended at <paramref name="current"/> (two snapshots of the same registry): rates and percentiles cover exactly that span.</summary>
        public SloReport EvaluateBetween(MetricSnapshot baseline, MetricSnapshot current)
        {
            if (current == null)
                throw new ArgumentNullException(nameof(current));
            var results = new List<SloResult>(file.Targets.Count);
            long span = baseline == null ? current.UptimeMs : current.TakenAtMs - baseline.TakenAtMs;
            foreach (SloTarget t in file.Targets)
            {
                Sample cur = Extract(t, current);
                if (t.Statistic == SloStatistic.Value)
                {
                    results.Add(Judge(t, cur, null, 0, 0));
                    continue;
                }
                if (span <= 0)
                {
                    results.Add(new SloResult(t, SloOutcome.NoData, double.NaN, "no time passed between the snapshots", 0));
                    continue;
                }
                Sample basis = baseline == null ? null : Extract(t, baseline);
                results.Add(Judge(t, cur, basis, span, 0));
            }
            return new SloReport(current.TakenAtMs, results);
        }

        // ---- samples ----

        private sealed class Sample
        {
            public long AtMs;
            public bool Missing;
            public MetricKind Kind;
            public double Value;      // counter or gauge, aggregated
            public double[] Bounds;   // histogram
            public long[] Counts;     // histogram: per bucket, not cumulative
            public long Count;        // histogram: observations
        }

        private static Sample Extract(SloTarget t, MetricSnapshot s)
        {
            var sample = new Sample { AtMs = s.TakenAtMs, Missing = true };
            FamilySnapshot f = s.Find(t.Metric);
            if (f == null)
                return sample;
            sample.Kind = f.Kind;
            var matching = new List<SeriesSnapshot>();
            for (int i = 0; i < f.Series.Count; i++)
                if (f.Series[i].Matches(t.Labels))
                    matching.Add(f.Series[i]);
            if (matching.Count == 0)
                return sample;
            sample.Missing = false;
            if (f.Kind == MetricKind.Histogram)
            {
                double[] bounds = null;
                long[] counts = null;
                for (int i = 0; i < matching.Count; i++)
                {
                    SeriesSnapshot series = matching[i];
                    if (!series.IsHistogram)
                        continue;
                    if (bounds == null)
                    {
                        bounds = series.Bounds;
                        counts = new long[bounds.Length + 1];
                    }
                    else if (!SameBounds(bounds, series.Bounds))
                        continue;
                    for (int b = 0; b < counts.Length; b++)
                        if (series.BucketCounts[b] > 0)
                            counts[b] += series.BucketCounts[b];
                }
                if (bounds == null)
                {
                    sample.Missing = true;
                    return sample;
                }
                sample.Bounds = bounds;
                sample.Counts = counts;
                long total = 0;
                for (int b = 0; b < counts.Length; b++)
                    total += counts[b];
                sample.Count = total;
                return sample;
            }
            SloAggregate a = t.Aggregate;
            if (a == SloAggregate.Auto)
                a = f.Kind == MetricKind.Counter ? SloAggregate.Sum : SloAggregate.Max;
            double v = 0;
            for (int i = 0; i < matching.Count; i++)
            {
                double x = matching[i].Value;
                if (i == 0)
                    v = x;
                else if (a == SloAggregate.Sum || a == SloAggregate.Average)
                    v += x;
                else if (a == SloAggregate.Max)
                    v = Math.Max(v, x);
                else
                    v = Math.Min(v, x);
            }
            if (a == SloAggregate.Average)
                v /= matching.Count;
            sample.Value = v;
            return sample;
        }

        private static bool SameBounds(double[] a, double[] b)
        {
            if (a.Length != b.Length)
                return false;
            for (int i = 0; i < a.Length; i++)
                if (a[i] != b[i])
                    return false;
            return true;
        }

        private static void Store(List<Sample> ring, Sample cur, long now, long window)
        {
            long gap = Math.Max(500, window / 200);
            if (ring.Count == 0 || now - ring[ring.Count - 1].AtMs >= gap)
                ring.Add(cur);
            // the oldest sample is needed only while the second oldest is not yet old enough to serve as the baseline
            while (ring.Count >= 2 && ring[1].AtMs <= now - window)
                ring.RemoveAt(0);
            while (ring.Count > MaxSamplesPerTarget)
                ring.RemoveAt(0);
        }

        // ---- judging ----

        private static SloResult Judge(SloTarget t, Sample cur, Sample basis, long spanMs, long windowMs)
        {
            string window = spanMs > 0 && windowMs > 0 && spanMs < windowMs ? "covers " + NumberText.Json(Math.Round(spanMs / 1000.0, 1)) + " s of the " + NumberText.Json(windowMs / 1000.0) + " s window" : "";
            if (cur.Missing)
                return new SloResult(t, SloOutcome.NoData, double.NaN, "no data: no such metric or no series with these labels", spanMs);
            switch (t.Statistic)
            {
                case SloStatistic.Value:
                {
                    if (cur.Kind == MetricKind.Histogram)
                        return new SloResult(t, SloOutcome.NoData, double.NaN, "'value' of a histogram means nothing: use a percentile, rate or increase", 0);
                    return Verdict(t, cur.Value, "", spanMs);
                }
                case SloStatistic.Rate:
                case SloStatistic.Increase:
                {
                    if (cur.Kind == MetricKind.Gauge)
                        return new SloResult(t, SloOutcome.NoData, double.NaN, "a rate or an increase needs a counter, this is a gauge", spanMs);
                    double now = cur.Kind == MetricKind.Histogram ? cur.Count : cur.Value;
                    double then = basis == null || basis.Missing ? 0 : (basis.Kind == MetricKind.Histogram ? basis.Count : basis.Value);
                    double delta = now >= then ? now - then : now; // a counter that went down was reset: count from zero
                    double observed = t.Statistic == SloStatistic.Increase ? delta : delta / (spanMs / 1000.0);
                    return Verdict(t, observed, window, spanMs);
                }
                default:
                {
                    if (cur.Kind != MetricKind.Histogram)
                        return new SloResult(t, SloOutcome.NoData, double.NaN, "a percentile needs a histogram", spanMs);
                    long[] counts = cur.Counts;
                    if (basis != null && !basis.Missing && basis.Kind == MetricKind.Histogram && basis.Counts != null && basis.Counts.Length == counts.Length && SameBounds(basis.Bounds, cur.Bounds))
                    {
                        var delta = new long[counts.Length];
                        bool reset = false;
                        for (int i = 0; i < counts.Length; i++)
                        {
                            delta[i] = counts[i] - basis.Counts[i];
                            if (delta[i] < 0)
                                reset = true;
                        }
                        counts = reset ? counts : delta;
                    }
                    double q = HistogramBuckets.Quantile(cur.Bounds, counts, t.Percentile / 100.0);
                    if (double.IsNaN(q))
                        return new SloResult(t, SloOutcome.NoData, double.NaN, "no observations in the window", spanMs);
                    return Verdict(t, q, window, spanMs);
                }
            }
        }

        private static SloResult Verdict(SloTarget t, double observed, string note, long spanMs) =>
            new SloResult(t, t.Holds(observed) ? SloOutcome.Pass : SloOutcome.Fail, observed, note, spanMs);
    }

    /// <summary>
    /// Evaluates an SLO file on every tick and publishes the result as metrics (<c>sm_slo_target_ok{target}</c>, <c>sm_slo_targets_failing</c>), so a failing target is visible on a dashboard and to an alert rule without anything
    /// reading the file. Call <see cref="Tick"/> from the sampler's tick.
    /// </summary>
    public sealed class SloMonitor
    {
        private readonly SloEvaluator evaluator;
        private readonly IMetrics metrics;
        private volatile SloReport last;

        public SloMonitor(SloFile file, IMetrics publishTo = null)
        {
            evaluator = new SloEvaluator(file);
            metrics = publishTo ?? NullMetrics.Instance;
        }

        public SloFile File => evaluator.File;

        public SloEvaluator Evaluator => evaluator;

        /// <summary>The report of the last tick, or null before the first.</summary>
        public SloReport Last => last;

        /// <summary>
        /// Evaluates and publishes: <c>sm_slo_target_ok{target}</c> (1 when it holds OR has no data that counts against it), <c>sm_slo_target_no_data{target}</c> (1 when nothing measures it: "ok" then means "unknown"),
        /// <c>sm_slo_targets_failing</c> and <c>sm_slo_targets_no_data</c>. A dashboard that shows "no target failing" must show the second number next to it.
        /// </summary>
        public SloReport Tick(MetricSnapshot current)
        {
            SloReport report = evaluator.Evaluate(current);
            last = report;
            int noData = 0;
            foreach (SloResult r in report.Results)
            {
                metrics.Gauge("sm_slo_target_ok{target=\"" + r.Target.Id + "\"}", "1 when this SLO target holds, 0 when it is violated").Set(r.Passed ? 1 : 0);
                bool blind = r.Outcome == SloOutcome.NoData;
                if (blind)
                    noData++;
                metrics.Gauge("sm_slo_target_no_data{target=\"" + r.Target.Id + "\"}", "1 when nothing measures this SLO target (its ok value then means unknown), 0 when it has data").Set(blind ? 1 : 0);
            }
            metrics.Gauge("sm_slo_targets_failing", "How many SLO targets are violated").Set(report.Failed);
            metrics.Gauge("sm_slo_targets_no_data", "How many SLO targets have no data (nothing measures them: planned metrics, or a metric that stopped)").Set(noData);
            return report;
        }
    }
}
