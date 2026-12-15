using System;
using System.Collections.Generic;

namespace GameNet.Telemetry
{
    public enum MetricKind
    {
        Counter = 0,
        Gauge = 1,
        Histogram = 2,
    }

    /// <summary>
    /// One series (one label combination) of a family at one moment. Immutable by convention: the arrays are shared, do not change them.
    /// A counter or gauge has <see cref="Value"/>; a histogram has <see cref="Bounds"/>, per-bucket (NOT cumulative) <see cref="BucketCounts"/> with one more entry than bounds (the last is +Inf), <see cref="Sum"/> and <see cref="Count"/>.
    /// </summary>
    public sealed class SeriesSnapshot
    {
        private static readonly KeyValuePair<string, string>[] NoLabels = new KeyValuePair<string, string>[0];

        /// <summary>Sorted by key (ordinal).</summary>
        public KeyValuePair<string, string>[] Labels { get; }

        public double Value { get; }
        public double[] Bounds { get; }
        public long[] BucketCounts { get; }
        public long Count { get; }
        public double Sum { get; }

        public bool IsHistogram => Bounds != null;

        private SeriesSnapshot(KeyValuePair<string, string>[] labels, double value, double[] bounds, long[] counts, long count, double sum)
        {
            Labels = labels;
            Value = value;
            Bounds = bounds;
            BucketCounts = counts;
            Count = count;
            Sum = sum;
        }

        public static SeriesSnapshot ForValue(IEnumerable<KeyValuePair<string, string>> labels, double value) =>
            new SeriesSnapshot(SortedCopy(labels), value, null, null, 0, 0);

        /// <summary>For the registry, whose label arrays are already sorted and never change: the array is shared, not copied.</summary>
        internal static SeriesSnapshot ForValueSorted(KeyValuePair<string, string>[] sortedLabels, double value) =>
            new SeriesSnapshot(sortedLabels, value, null, null, 0, 0);

        internal static SeriesSnapshot ForHistogramSorted(KeyValuePair<string, string>[] sortedLabels, double[] bounds, long[] bucketCounts, double sum)
        {
            long count = 0;
            for (int i = 0; i < bucketCounts.Length; i++)
                if (bucketCounts[i] > 0)
                    count += bucketCounts[i];
            return new SeriesSnapshot(sortedLabels, sum, bounds, bucketCounts, count, sum);
        }

        /// <param name="bucketCounts">Observations per bucket, NOT cumulative; length = bounds.Length + 1 (the last entry is the +Inf bucket).</param>
        public static SeriesSnapshot ForHistogram(IEnumerable<KeyValuePair<string, string>> labels, double[] bounds, long[] bucketCounts, double sum)
        {
            if (bounds == null)
                throw new ArgumentNullException(nameof(bounds));
            if (bucketCounts == null || bucketCounts.Length != bounds.Length + 1)
                throw new ArgumentException("A histogram needs one more bucket count than bounds (the +Inf bucket).", nameof(bucketCounts));
            long count = 0;
            for (int i = 0; i < bucketCounts.Length; i++)
                if (bucketCounts[i] > 0)
                    count += bucketCounts[i];
            return new SeriesSnapshot(SortedCopy(labels), sum, bounds, bucketCounts, count, sum);
        }

        private static KeyValuePair<string, string>[] SortedCopy(IEnumerable<KeyValuePair<string, string>> labels)
        {
            if (labels == null)
                return NoLabels;
            var list = new List<KeyValuePair<string, string>>(labels);
            if (list.Count == 0)
                return NoLabels;
            list.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));
            return list.ToArray();
        }

        /// <summary>The value of one label, or null when this series has no such label.</summary>
        public string LabelValue(string key)
        {
            for (int i = 0; i < Labels.Length; i++)
                if (string.Equals(Labels[i].Key, key, StringComparison.Ordinal))
                    return Labels[i].Value;
            return null;
        }

        /// <summary>True when every pair of <paramref name="filter"/> is one of this series' labels (extra labels on the series are fine; an empty filter matches everything).</summary>
        public bool Matches(IReadOnlyList<KeyValuePair<string, string>> filter)
        {
            if (filter == null)
                return true;
            for (int i = 0; i < filter.Count; i++)
            {
                string v = LabelValue(filter[i].Key);
                if (v == null || !string.Equals(v, filter[i].Value, StringComparison.Ordinal))
                    return false;
            }
            return true;
        }

        internal static int CompareLabels(KeyValuePair<string, string>[] a, KeyValuePair<string, string>[] b)
        {
            int n = Math.Min(a.Length, b.Length);
            for (int i = 0; i < n; i++)
            {
                int c = string.CompareOrdinal(a[i].Key, b[i].Key);
                if (c != 0)
                    return c;
                c = string.CompareOrdinal(a[i].Value, b[i].Value);
                if (c != 0)
                    return c;
            }
            return a.Length.CompareTo(b.Length);
        }
    }

    /// <summary>All the series of one metric name. The series are sorted by their labels.</summary>
    public sealed class FamilySnapshot
    {
        public string Name { get; }
        public MetricKind Kind { get; }
        public string Help { get; }
        public IReadOnlyList<SeriesSnapshot> Series { get; }

        public FamilySnapshot(string name, MetricKind kind, string help, IEnumerable<SeriesSnapshot> series)
        {
            Name = name ?? throw new ArgumentNullException(nameof(name));
            Kind = kind;
            Help = help ?? "";
            var list = series == null ? new List<SeriesSnapshot>() : new List<SeriesSnapshot>(series);
            list.Sort((a, b) => SeriesSnapshot.CompareLabels(a.Labels, b.Labels));
            Series = list;
        }
    }

    /// <summary>
    /// A frozen copy of every metric of a registry: what the Prometheus formatter, the JSON writer, the status report and the SLO evaluator read. Families are sorted by name, so every output built from it is stable.
    /// </summary>
    public sealed class MetricSnapshot
    {
        private readonly Dictionary<string, FamilySnapshot> byName;

        /// <summary>The registry's monotonic clock (milliseconds) when the snapshot was taken: differences between two snapshots are real elapsed time.</summary>
        public long TakenAtMs { get; }

        /// <summary>Milliseconds from the registry's creation to this snapshot.</summary>
        public long UptimeMs { get; }

        /// <summary>The wall clock (milliseconds since 1970-01-01 UTC) when the snapshot was taken, for people and files; never used to compute a rate.</summary>
        public long UnixTimeMs { get; }

        public IReadOnlyList<FamilySnapshot> Families { get; }

        public static readonly MetricSnapshot Empty = new MetricSnapshot(0, 0, 0, null);

        public MetricSnapshot(long takenAtMs, long uptimeMs, long unixTimeMs, IEnumerable<FamilySnapshot> families)
        {
            TakenAtMs = takenAtMs;
            UptimeMs = uptimeMs;
            UnixTimeMs = unixTimeMs;
            var list = families == null ? new List<FamilySnapshot>() : new List<FamilySnapshot>(families);
            list.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
            Families = list;
            byName = new Dictionary<string, FamilySnapshot>(list.Count, StringComparer.Ordinal);
            for (int i = 0; i < list.Count; i++)
                byName[list[i].Name] = list[i];
        }

        /// <summary>The family with this exact name, or null.</summary>
        public FamilySnapshot Find(string name) => name != null && byName.TryGetValue(name, out FamilySnapshot f) ? f : null;

        /// <summary>
        /// The value of the counter or gauge series of <paramref name="family"/> whose labels are EXACTLY the given key, value pairs (none: the series without labels). NaN when there is no such series.
        /// </summary>
        public double ValueOf(string family, params string[] labelPairs)
        {
            FamilySnapshot f = Find(family);
            if (f == null)
                return double.NaN;
            int pairs = labelPairs == null ? 0 : labelPairs.Length / 2;
            for (int i = 0; i < f.Series.Count; i++)
            {
                SeriesSnapshot s = f.Series[i];
                if (s.Labels.Length != pairs)
                    continue;
                bool all = true;
                for (int k = 0; k < pairs && all; k++)
                {
                    string v = s.LabelValue(labelPairs[k * 2]);
                    all = v != null && string.Equals(v, labelPairs[k * 2 + 1], StringComparison.Ordinal);
                }
                if (all)
                    return s.Value;
            }
            return double.NaN;
        }

        /// <summary>The total number of series over all families.</summary>
        public int SeriesCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < Families.Count; i++)
                    n += Families[i].Series.Count;
                return n;
            }
        }
    }
}
