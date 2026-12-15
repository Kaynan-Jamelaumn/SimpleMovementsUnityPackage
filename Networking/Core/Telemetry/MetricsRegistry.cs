using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using GameNet.Diagnostics;

namespace GameNet.Telemetry
{
    /// <summary>Limits of a <see cref="MetricsRegistry"/>: whatever a bug or an attacker does with names and label values, memory stays inside these numbers.</summary>
    public sealed class MetricsRegistryOptions
    {
        /// <summary>Metric names (families). A new family beyond this is refused (counted in <c>sm_metric_family_overflow_total</c>) and gets a handle that does nothing. At least 16.</summary>
        public int MaxFamilies { get; set; } = 512;

        /// <summary>Series (label combinations) per family. A new combination beyond this is added to ONE <c>{overflow="true"}</c> series of the family and counted in <c>sm_metric_series_overflow_total</c>.</summary>
        public int MaxSeriesPerFamily { get; set; } = 1000;

        /// <summary>Series over all families (the per-family overflow series are not counted).</summary>
        public int MaxTotalSeries { get; set; } = 20_000;

        /// <summary>
        /// How many distinct name STRINGS are remembered so that a repeated <c>Counter("name{...}")</c> call is a lookup and not a parse. Names beyond this still work (and are parsed on every call).
        /// Names that resolve to something junk (an overflow series, a refused name) are remembered too but are EVICTABLE: they give way to a name that resolves to a real series, so an attack or a bug that invents thousands of
        /// label values cannot put the metrics that are first used afterwards on the slow path.
        /// </summary>
        public int MaxCachedNames { get; set; } = 4096;

        /// <summary>Where the registry says that a limit was hit (once per family); null = nowhere.</summary>
        public ILogSink LogSink { get; set; }

        /// <summary>A monotonic clock in milliseconds (tests); default: a stopwatch.</summary>
        public Func<long> ClockMs { get; set; }

        /// <summary>The wall clock in Unix milliseconds, for the snapshot's timestamp only (tests); default: the system clock.</summary>
        public Func<long> WallClockMs { get; set; }
    }

    /// <summary>
    /// The metrics registry: an <see cref="IMetrics"/> that keeps every series in memory and hands out snapshots for the Prometheus text formatter, the JSON writer, the status report and the SLO evaluator.
    /// <para>HOT PATH. After a series was created, <c>Inc</c>, <c>Set</c>, <c>Add</c> and <c>Observe</c> are lock-free (compare-and-swap on the bit pattern of a double, interlocked adds on bucket counters) and allocate nothing; a repeated
    /// <c>Counter(name)</c> call with the same string is one hash lookup. Still, a hot loop should keep the handle it got.</para>
    /// <para>NAMES. A name may carry labels (<c>sm_db_requests_total{op="save",result="ok"}</c>). It is parsed once into (family, labels sorted by key); a malformed name is refused (counted in <c>sm_metric_name_rejected_total</c>);
    /// label values are sanitised; labels whose KEY names an identifier (account, ip, character, name, user, email, token, id, addr, address, ...) are dropped and counted in <c>sm_metric_label_rejected_total</c>.</para>
    /// <para>CARDINALITY. At most <see cref="MetricsRegistryOptions.MaxSeriesPerFamily"/> series per family, <see cref="MetricsRegistryOptions.MaxTotalSeries"/> in all, <see cref="MetricsRegistryOptions.MaxFamilies"/> families, and a bounded name cache;
    /// the excess goes to one <c>{overflow="true"}</c> series per family. A counter increments by positive finite amounts only; a NaN or infinite value (or a negative increment) is ignored and counted in <c>sm_metric_invalid_value_total</c>.
    /// A histogram observation below zero counts as zero.</para>
    /// Thread-safe. Never throws from a metric call.
    /// </summary>
    public sealed class MetricsRegistry : IMetrics
    {
        private static readonly KeyValuePair<string, string>[] OverflowLabels = { new KeyValuePair<string, string>("overflow", "true") };
        private static readonly string OverflowKey = MetricNameParser.BuildSeriesKey(OverflowLabels);
        private static readonly NoopMetric Noop = new NoopMetric();

        private readonly MetricsRegistryOptions options;
        private readonly int maxFamilies;
        private readonly int maxSeriesPerFamily;
        private readonly int maxTotalSeries;
        private readonly int maxCachedNames;
        private readonly Func<long> clockMs;
        private readonly Func<long> wallClockMs;
        private readonly long startedAtMs;
        private readonly SMLog log;
        private readonly object gate = new object();
        private readonly ConcurrentDictionary<string, object> cache = new ConcurrentDictionary<string, object>(StringComparer.Ordinal);
        // name strings that are refused AS ONE TYPE only (a counter name used as a gauge, a histogram with an "le" label): the same string is perfectly good as another type, so it cannot be cached as "refused" in `cache`
        private readonly ConcurrentDictionary<string, byte>[] refusedAs =
        {
            new ConcurrentDictionary<string, byte>(StringComparer.Ordinal),
            new ConcurrentDictionary<string, byte>(StringComparer.Ordinal),
            new ConcurrentDictionary<string, byte>(StringComparer.Ordinal),
        };
        private readonly Dictionary<string, Family> families = new Dictionary<string, Family>(StringComparer.Ordinal);
        private readonly List<Family> familyList = new List<Family>();
        // names remembered only because they resolve to the overflow series or are refused (junk): oldest first; they are dropped to make room for a name that resolves to a real series (guarded by gate)
        private readonly Queue<KeyValuePair<string, int>> evictable = new Queue<KeyValuePair<string, int>>();
        private int cachedNames;
        private int regularSeries;
        private int overflowSeries;

        private readonly CounterSeries labelRejected;
        private readonly CounterSeries seriesOverflowed;
        private readonly CounterSeries familyOverflowed;
        private readonly CounterSeries nameRejected;
        private readonly CounterSeries invalidValues;
        private readonly GaugeSeries familiesGauge;
        private readonly GaugeSeries seriesGauge;

        public MetricsRegistry(MetricsRegistryOptions options = null)
        {
            this.options = options ?? new MetricsRegistryOptions();
            maxFamilies = Math.Max(16, this.options.MaxFamilies);
            maxSeriesPerFamily = Math.Max(1, this.options.MaxSeriesPerFamily);
            maxTotalSeries = Math.Max(32, this.options.MaxTotalSeries);
            maxCachedNames = Math.Max(0, this.options.MaxCachedNames);
            clockMs = this.options.ClockMs ?? StopwatchClock.NowMs;
            wallClockMs = this.options.WallClockMs ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            startedAtMs = clockMs();
            log = new SMLog(this.options.LogSink, "telemetry");

            nameRejected = Counter("sm_metric_name_rejected_total", "Metric names refused: malformed, a type clash, or past the family limit") as CounterSeries;
            labelRejected = Counter("sm_metric_label_rejected_total", "Labels dropped because their key names an identifier (account, ip, character, ...)") as CounterSeries;
            seriesOverflowed = Counter("sm_metric_series_overflow_total", "Label combinations folded into the overflow series because a family hit its series limit") as CounterSeries;
            familyOverflowed = Counter("sm_metric_family_overflow_total", "Metric names refused because the registry hit its family limit") as CounterSeries;
            invalidValues = Counter("sm_metric_invalid_value_total", "NaN, infinite or negative-increment values ignored by a metric") as CounterSeries;
            familiesGauge = Gauge("sm_metric_families", "Metric families in the registry") as GaugeSeries;
            seriesGauge = Gauge("sm_metric_series", "Series (label combinations) in the registry") as GaugeSeries;
        }

        // ---- diagnostics (read from the registry's own counters) ----

        public int FamilyCount
        {
            get
            {
                lock (gate)
                    return familyList.Count;
            }
        }

        /// <summary>Series over all families, the overflow series included.</summary>
        public int SeriesCount
        {
            get
            {
                lock (gate)
                    return regularSeries + overflowSeries;
            }
        }

        /// <summary>How many name strings are remembered (bounded by <see cref="MetricsRegistryOptions.MaxCachedNames"/>).</summary>
        public int CachedNameCount
        {
            get
            {
                lock (gate)
                    return cachedNames;
            }
        }

        public long RejectedNames => (long)nameRejected.Value;
        public long RejectedLabels => (long)labelRejected.Value;
        public long SeriesOverflows => (long)seriesOverflowed.Value;
        public long FamilyOverflows => (long)familyOverflowed.Value;
        public long InvalidValues => (long)invalidValues.Value;

        // ---- IMetrics ----

        public ICounter Counter(string name, string help = "")
        {
            if (name != null)
            {
                if (cache.TryGetValue(name, out object o))
                {
                    if (o is CounterSeries c)
                        return c;
                    if (ReferenceEquals(o, Noop))
                        return Noop;
                }
                if (refusedAs[(int)MetricKind.Counter].ContainsKey(name))
                    return Noop;
            }
            return (ICounter)Register(name, help, MetricKind.Counter, null);
        }

        public IGauge Gauge(string name, string help = "")
        {
            if (name != null)
            {
                if (cache.TryGetValue(name, out object o))
                {
                    if (o is GaugeSeries g)
                        return g;
                    if (ReferenceEquals(o, Noop))
                        return Noop;
                }
                if (refusedAs[(int)MetricKind.Gauge].ContainsKey(name))
                    return Noop;
            }
            return (IGauge)Register(name, help, MetricKind.Gauge, null);
        }

        /// <param name="bounds">Upper bounds, ascending. Null: the default for the family's unit suffix (<c>_seconds</c>, <c>_bytes</c>; anything else is milliseconds). The FIRST registration of a family decides its buckets.</param>
        public IHistogram Histogram(string name, string help = "", double[] bounds = null)
        {
            if (name != null)
            {
                if (cache.TryGetValue(name, out object o))
                {
                    if (o is HistogramSeries h)
                        return h;
                    if (ReferenceEquals(o, Noop))
                        return Noop;
                }
                if (refusedAs[(int)MetricKind.Histogram].ContainsKey(name))
                    return Noop;
            }
            return (IHistogram)Register(name, help, MetricKind.Histogram, bounds);
        }

        // ---- registration (the slow path: runs once per distinct name string) ----

        private object Register(string name, string help, MetricKind kind, double[] bounds)
        {
            if (!MetricNameParser.TryParse(name, out ParsedMetricName parsed, out MetricNameError error))
            {
                nameRejected?.Inc();
                if (name != null)
                {
                    lock (gate)
                        Remember(name, Noop, true);
                }
                return Noop;
            }
            if (kind == MetricKind.Histogram && parsed.LabelValue("le") != null)
            {
                nameRejected?.Inc(); // "le" is the bucket label of the text format: refused as a histogram, fine as a gauge
                lock (gate)
                    RememberRefused(name, kind);
                return Noop;
            }

            string warn = null;
            object result;
            bool overflowed = false;
            lock (gate)
            {
                if (cache.TryGetValue(name, out object again))
                {
                    // another thread finished first
                    if (IsKind(again, kind))
                        return again;
                    if (ReferenceEquals(again, Noop))
                        return Noop;
                    nameRejected?.Inc(); // the same string was made as another type: refused as this one
                    RememberRefused(name, kind);
                    return Noop;
                }
                if (refusedAs[(int)kind].ContainsKey(name))
                    return Noop; // another thread refused it first
                if (parsed.RejectedLabelKeys > 0)
                    labelRejected?.Inc(parsed.RejectedLabelKeys);

                if (!families.TryGetValue(parsed.Family, out Family family))
                {
                    if (familyList.Count >= maxFamilies)
                    {
                        familyOverflowed?.Inc();
                        Remember(name, Noop, true);
                        return Noop;
                    }
                    if (CollidesWithAHistogramSeries(parsed.Family, kind))
                    {
                        // the text format cannot tell "x_count" the counter from the _count series of the histogram "x": one sample name twice in a scrape
                        nameRejected?.Inc();
                        Remember(name, Noop, true);
                        return Noop;
                    }
                    double[] fb = null;
                    if (kind == MetricKind.Histogram)
                        fb = HistogramBuckets.Sanitize(bounds) ?? HistogramBuckets.ForFamily(parsed.Family);
                    family = new Family(parsed.Family, kind, SanitizeHelp(help), fb);
                    families[parsed.Family] = family;
                    familyList.Add(family);
                }
                else if (family.Kind != kind)
                {
                    nameRejected?.Inc();
                    RememberRefused(name, kind); // refused as THIS type only: the same string may be the right type for the next caller
                    return Noop;
                }
                else if (family.Help.Length == 0 && !string.IsNullOrEmpty(help))
                {
                    family.Help = SanitizeHelp(help);
                }

                if (family.BySeries.TryGetValue(parsed.SeriesKey, out Series series))
                {
                    result = series;
                }
                else if (family.SeriesList.Count < maxSeriesPerFamily && regularSeries < maxTotalSeries)
                {
                    series = NewSeries(family, parsed.Labels, parsed.SeriesKey);
                    family.BySeries[parsed.SeriesKey] = series;
                    family.SeriesList.Add(series);
                    regularSeries++;
                    result = series;
                }
                else
                {
                    seriesOverflowed?.Inc();
                    overflowed = true;
                    if (!family.BySeries.TryGetValue(OverflowKey, out series))
                    {
                        series = NewSeries(family, OverflowLabels, OverflowKey);
                        family.BySeries[OverflowKey] = series;
                        family.SeriesList.Add(series);
                        overflowSeries++;
                    }
                    if (!family.OverflowLogged)
                    {
                        family.OverflowLogged = true;
                        warn = family.Name;
                    }
                    result = series;
                }
                Remember(name, result, overflowed);
            }
            if (warn != null)
                log.Warn("metric series limit reached: new label combinations are folded into {overflow=\"true\"}", "family", warn, "limit", maxSeriesPerFamily.ToString(System.Globalization.CultureInfo.InvariantCulture));
            return result;
        }

        private static bool IsKind(object o, MetricKind kind)
        {
            switch (kind)
            {
                case MetricKind.Counter: return o is CounterSeries;
                case MetricKind.Gauge: return o is GaugeSeries;
                default: return o is HistogramSeries;
            }
        }

        private static readonly string[] HistogramSuffixes = { "_bucket", "_sum", "_count" };

        // runs under the lock. A histogram family "x" produces the sample names x_bucket, x_sum and x_count: no other family may be called that, and a histogram may not be created over such a family.
        private bool CollidesWithAHistogramSeries(string family, MetricKind kind)
        {
            if (kind == MetricKind.Histogram)
            {
                for (int i = 0; i < HistogramSuffixes.Length; i++)
                    if (families.ContainsKey(family + HistogramSuffixes[i]))
                        return true;
            }
            for (int i = 0; i < HistogramSuffixes.Length; i++)
            {
                string suffix = HistogramSuffixes[i];
                if (family.Length > suffix.Length && family.EndsWith(suffix, StringComparison.Ordinal) &&
                    families.TryGetValue(family.Substring(0, family.Length - suffix.Length), out Family baseFamily) && baseFamily.Kind == MetricKind.Histogram)
                    return true;
            }
            return false;
        }

        // runs under the lock. Junk (an overflow series, a refused name) is remembered as evictable: when the cache is full a real name takes the place of the oldest junk name, and junk takes the place of older junk.
        private void Remember(string name, object value, bool junk = false) => RememberIn(name, value, -1, junk);

        // runs under the lock; shares the bound of the name cache
        private void RememberRefused(string name, MetricKind kind) => RememberIn(name, null, (int)kind, true);

        private void RememberIn(string name, object value, int refusedKind, bool junk)
        {
            if (name == null)
                return;
            if (cachedNames >= maxCachedNames)
            {
                if (maxCachedNames == 0)
                    return;
                if (!EvictOneJunk())
                    return; // the cache is full of real names: it stays as it is
            }
            bool added = refusedKind < 0 ? cache.TryAdd(name, value) : refusedAs[refusedKind].TryAdd(name, 0);
            if (!added)
                return;
            cachedNames++;
            if (junk)
                evictable.Enqueue(new KeyValuePair<string, int>(name, refusedKind));
        }

        private bool EvictOneJunk()
        {
            while (evictable.Count > 0)
            {
                KeyValuePair<string, int> old = evictable.Dequeue();
                bool removed = old.Value < 0 ? cache.TryRemove(old.Key, out object _) : refusedAs[old.Value].TryRemove(old.Key, out byte _);
                if (removed)
                {
                    cachedNames--;
                    return true;
                }
            }
            return false;
        }

        private Series NewSeries(Family family, KeyValuePair<string, string>[] labels, string key)
        {
            switch (family.Kind)
            {
                case MetricKind.Counter: return new CounterSeries(this, labels, key);
                case MetricKind.Gauge: return new GaugeSeries(this, labels, key);
                default: return new HistogramSeries(this, labels, key, family.Bounds);
            }
        }

        private static string SanitizeHelp(string help)
        {
            if (string.IsNullOrEmpty(help))
                return "";
            int n = Math.Min(help.Length, 200);
            var chars = new char[n];
            for (int i = 0; i < n; i++)
            {
                char c = help[i];
                chars[i] = c < 0x20 || c == 0x7f || MetricNameParser.IsUnsafe(c) ? ' ' : c;
            }
            return new string(chars);
        }

        private void NoteInvalid() => invalidValues?.Inc();

        // ---- snapshots ----

        /// <summary>A consistent-enough copy of every series (each value is read atomically; values of different series are read a moment apart). Allocates: take one per scrape, not per event.</summary>
        public MetricSnapshot Snapshot()
        {
            var work = new List<KeyValuePair<Family, Series[]>>();
            long now;
            lock (gate)
            {
                familiesGauge?.Set(familyList.Count);
                seriesGauge?.Set(regularSeries + overflowSeries);
                now = clockMs();
                for (int i = 0; i < familyList.Count; i++)
                    work.Add(new KeyValuePair<Family, Series[]>(familyList[i], familyList[i].SeriesList.ToArray()));
            }
            var result = new List<FamilySnapshot>(work.Count);
            for (int i = 0; i < work.Count; i++)
            {
                Family f = work[i].Key;
                Series[] list = work[i].Value;
                var snaps = new List<SeriesSnapshot>(list.Length);
                for (int k = 0; k < list.Length; k++)
                    snaps.Add(list[k].Capture());
                result.Add(new FamilySnapshot(f.Name, f.Kind, f.Help, snaps));
            }
            return new MetricSnapshot(now, now - startedAtMs, wallClockMs(), result);
        }

        // ---- the data ----

        private sealed class Family
        {
            public readonly string Name;
            public readonly MetricKind Kind;
            public string Help;
            public readonly double[] Bounds;
            public readonly Dictionary<string, Series> BySeries = new Dictionary<string, Series>(StringComparer.Ordinal);
            public readonly List<Series> SeriesList = new List<Series>();
            public bool OverflowLogged;

            public Family(string name, MetricKind kind, string help, double[] bounds)
            {
                Name = name;
                Kind = kind;
                Help = help;
                Bounds = bounds;
            }
        }

        private abstract class Series
        {
            public readonly KeyValuePair<string, string>[] Labels;
            public readonly string Key;
            protected readonly MetricsRegistry Owner;

            protected Series(MetricsRegistry owner, KeyValuePair<string, string>[] labels, string key)
            {
                Owner = owner;
                Labels = labels;
                Key = key;
            }

            public abstract SeriesSnapshot Capture();
        }

        private sealed class CounterSeries : Series, ICounter
        {
            private long bits;

            public CounterSeries(MetricsRegistry owner, KeyValuePair<string, string>[] labels, string key) : base(owner, labels, key)
            {
            }

            public double Value => AtomicDouble.Read(ref bits);

            public void Inc(double by = 1.0)
            {
                if (by > 0.0 && by < double.PositiveInfinity)
                    AtomicDouble.Add(ref bits, by);
                else if (by != 0.0)
                    Owner.NoteInvalid();
            }

            public override SeriesSnapshot Capture() => SeriesSnapshot.ForValueSorted(Labels, Value);
        }

        private sealed class GaugeSeries : Series, IGauge
        {
            private long bits;

            public GaugeSeries(MetricsRegistry owner, KeyValuePair<string, string>[] labels, string key) : base(owner, labels, key)
            {
            }

            public double Value => AtomicDouble.Read(ref bits);

            public void Set(double value)
            {
                if (double.IsNaN(value) || double.IsInfinity(value))
                    Owner.NoteInvalid();
                else
                    AtomicDouble.Write(ref bits, value);
            }

            public void Add(double delta)
            {
                if (double.IsNaN(delta) || double.IsInfinity(delta))
                    Owner.NoteInvalid();
                else if (delta != 0.0)
                    AtomicDouble.Add(ref bits, delta);
            }

            public override SeriesSnapshot Capture() => SeriesSnapshot.ForValueSorted(Labels, Value);
        }

        private sealed class HistogramSeries : Series, IHistogram
        {
            private readonly double[] bounds;
            private readonly long[] counts;
            private long sumBits;

            public HistogramSeries(MetricsRegistry owner, KeyValuePair<string, string>[] labels, string key, double[] bounds) : base(owner, labels, key)
            {
                this.bounds = bounds;
                counts = new long[bounds.Length + 1];
            }

            public void Observe(double value)
            {
                if (double.IsNaN(value) || double.IsInfinity(value))
                {
                    Owner.NoteInvalid();
                    return;
                }
                if (value < 0.0)
                    value = 0.0;
                Interlocked.Increment(ref counts[HistogramBuckets.IndexOf(bounds, value)]);
                AtomicDouble.Add(ref sumBits, value);
            }

            public override SeriesSnapshot Capture()
            {
                var c = new long[counts.Length];
                for (int i = 0; i < c.Length; i++)
                    c[i] = Volatile.Read(ref counts[i]);
                return SeriesSnapshot.ForHistogramSorted(Labels, bounds, c, AtomicDouble.Read(ref sumBits));
            }
        }

        /// <summary>What a refused name gets: it accepts every call and remembers nothing.</summary>
        private sealed class NoopMetric : ICounter, IGauge, IHistogram
        {
            public void Inc(double by = 1.0) { }
            public void Set(double value) { }
            public void Add(double delta) { }
            public void Observe(double value) { }
        }
    }

    /// <summary>A double kept in a <c>long</c> so that it can be read, written and added to without a lock.</summary>
    internal static class AtomicDouble
    {
        public static double Read(ref long bits) => BitConverter.Int64BitsToDouble(Volatile.Read(ref bits));

        public static void Write(ref long bits, double value) => Interlocked.Exchange(ref bits, BitConverter.DoubleToInt64Bits(value));

        public static void Add(ref long bits, double delta)
        {
            long seen = Volatile.Read(ref bits);
            while (true)
            {
                long next = BitConverter.DoubleToInt64Bits(BitConverter.Int64BitsToDouble(seen) + delta);
                long was = Interlocked.CompareExchange(ref bits, next, seen);
                if (was == seen)
                    return;
                seen = was;
            }
        }
    }

    /// <summary>A monotonic clock in whole milliseconds (a <see cref="Stopwatch"/>): never steps with the wall clock.</summary>
    internal static class StopwatchClock
    {
        private static readonly long Origin = Stopwatch.GetTimestamp();

        public static long NowMs()
        {
            long ticks = Stopwatch.GetTimestamp() - Origin;
            if (ticks < 0)
                ticks = 0;
            long frequency = Stopwatch.Frequency;
            return ticks / frequency * 1000 + ticks % frequency * 1000 / frequency;
        }
    }
}
