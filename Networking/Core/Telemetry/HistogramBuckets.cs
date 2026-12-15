using System;
using System.Collections.Generic;

namespace GameNet.Telemetry
{
    /// <summary>
    /// The fixed, log-spaced bucket sets histograms use, the O(log n) bucket lookup and the quantile estimate (the same linear interpolation inside a bucket that Prometheus' <c>histogram_quantile</c> does).
    /// A histogram never changes its buckets after it was created, so an observation is one binary search and two atomic adds. Every method returns a fresh array: callers may keep and change it.
    /// </summary>
    public static class HistogramBuckets
    {
        public const int MaxBuckets = 64;

        private static readonly double[] Ms =
        {
            0.1, 0.25, 0.5, 1, 2.5, 5, 10, 25, 50, 100, 250, 500, 1000, 2500, 5000, 10000, 30000, 60000,
        };

        private static readonly double[] Sec =
        {
            0.001, 0.0025, 0.005, 0.01, 0.025, 0.05, 0.1, 0.25, 0.5, 1, 2.5, 5, 10, 30, 60, 120,
        };

        private static readonly double[] Bytes_ =
        {
            64, 256, 1024, 4096, 16384, 65536, 262144, 1048576, 4194304, 16777216,
        };

        /// <summary>0.1 ms to 60 s (the default for every histogram: the <see cref="GameNet.Diagnostics.IMetrics"/> contract says milliseconds).</summary>
        public static double[] Milliseconds() => (double[])Ms.Clone();

        /// <summary>1 ms to 120 s, for families named <c>*_seconds</c>.</summary>
        public static double[] Seconds() => (double[])Sec.Clone();

        /// <summary>64 B to 16 MiB, for families named <c>*_bytes</c>.</summary>
        public static double[] Bytes() => (double[])Bytes_.Clone();

        /// <summary>The default set for a family by its unit suffix: <c>_seconds</c>, <c>_bytes</c>, anything else (<c>_ms</c>, no unit) is milliseconds.</summary>
        public static double[] ForFamily(string family)
        {
            if (family != null)
            {
                if (family.EndsWith("_seconds", StringComparison.Ordinal))
                    return Seconds();
                if (family.EndsWith("_bytes", StringComparison.Ordinal))
                    return Bytes();
            }
            return Milliseconds();
        }

        /// <summary>
        /// Bounds from <paramref name="min"/> to at least <paramref name="max"/>, <paramref name="perDecade"/> per factor of ten (4 digits each, so the numbers read cleanly): a finer set for a latency that matters
        /// (frame times, LoadSim). At most <see cref="MaxBuckets"/> bounds.
        /// </summary>
        public static double[] LogSpaced(double min, double max, int perDecade)
        {
            if (!(min > 0) || !(max > min) || double.IsInfinity(max) || perDecade < 1)
                throw new ArgumentOutOfRangeException(nameof(min), "Need 0 < min < max (finite) and at least one bucket per decade.");
            var list = new List<double>();
            double step = Math.Pow(10.0, 1.0 / perDecade);
            double v = min;
            for (int guard = 0; guard < 10_000 && list.Count < MaxBuckets; guard++)
            {
                double r = RoundSignificant(v, 4);
                if (list.Count == 0 || r > list[list.Count - 1])
                    list.Add(r);
                if (r >= max)
                    break;
                v *= step;
            }
            return list.ToArray();
        }

        private static double RoundSignificant(double v, int digits)
        {
            if (v == 0 || double.IsNaN(v) || double.IsInfinity(v))
                return v;
            double scale = Math.Pow(10.0, digits - 1 - Math.Floor(Math.Log10(Math.Abs(v))));
            return Math.Round(v * scale) / scale;
        }

        /// <summary>
        /// A usable copy of <paramref name="bounds"/>: finite values only, ascending, no duplicates, at most <see cref="MaxBuckets"/> of them. Returns null when nothing usable is left (the caller then takes the default).
        /// </summary>
        public static double[] Sanitize(double[] bounds)
        {
            if (bounds == null || bounds.Length == 0)
                return null;
            var list = new List<double>(Math.Min(bounds.Length, MaxBuckets * 2));
            for (int i = 0; i < bounds.Length && i < MaxBuckets * 4; i++)
            {
                double b = bounds[i];
                if (double.IsNaN(b) || double.IsInfinity(b))
                    continue;
                list.Add(b);
            }
            if (list.Count == 0)
                return null;
            list.Sort();
            var result = new List<double>(list.Count);
            for (int i = 0; i < list.Count && result.Count < MaxBuckets; i++)
                if (result.Count == 0 || list[i] > result[result.Count - 1])
                    result.Add(list[i]);
            return result.ToArray();
        }

        /// <summary>
        /// The index of the bucket an observation falls into: the first bound that is greater than or equal to the value, or <c>bounds.Length</c> (the +Inf bucket). O(log n), no allocation.
        /// </summary>
        public static int IndexOf(double[] bounds, double value)
        {
            int lo = 0;
            int hi = bounds.Length;
            while (lo < hi)
            {
                int mid = (int)((uint)(lo + hi) >> 1);
                if (value <= bounds[mid])
                    hi = mid;
                else
                    lo = mid + 1;
            }
            return lo;
        }

        /// <summary>
        /// The estimated value at quantile <paramref name="q"/> (0..1) of a histogram: <paramref name="counts"/> holds the observations PER bucket (not cumulative), one more entry than <paramref name="bounds"/> (the last is +Inf).
        /// The estimate is linear inside the bucket the rank falls into; a rank in the +Inf bucket answers the highest finite bound (the true value is larger). NaN when there are no observations or the arrays do not fit.
        /// </summary>
        public static double Quantile(double[] bounds, long[] counts, double q)
        {
            if (bounds == null || counts == null || counts.Length != bounds.Length + 1 || double.IsNaN(q))
                return double.NaN;
            if (q < 0)
                q = 0;
            else if (q > 1)
                q = 1;
            long total = 0;
            for (int i = 0; i < counts.Length; i++)
                if (counts[i] > 0)
                    total += counts[i];
            if (total <= 0)
                return double.NaN;
            double rank = q * total;
            long cumulative = 0;
            for (int i = 0; i < counts.Length; i++)
            {
                long c = counts[i];
                if (c <= 0)
                    continue;
                if (cumulative + c >= rank)
                {
                    if (i == bounds.Length)
                        return bounds.Length > 0 ? bounds[bounds.Length - 1] : double.NaN;
                    double lower = i == 0 ? Math.Min(0.0, bounds[0]) : bounds[i - 1];
                    double upper = bounds[i];
                    double fraction = (rank - cumulative) / c;
                    if (fraction < 0)
                        fraction = 0;
                    else if (fraction > 1)
                        fraction = 1;
                    return lower + (upper - lower) * fraction;
                }
                cumulative += c;
            }
            return bounds.Length > 0 ? bounds[bounds.Length - 1] : double.NaN;
        }
    }
}
