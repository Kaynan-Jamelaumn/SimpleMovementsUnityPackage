#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GameNet.Telemetry;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>The histogram bucket sets, the O(log n) bucket lookup and the quantile estimate, tested on their own (the registry, the SLO evaluator and the frame statistics all stand on them).</summary>
    public class TelemetryBucketTests
    {
        // the next representable double above and below x (Math.BitIncrement is not in .NET Standard 2.1)
        private static double Up(double x)
        {
            if (x == 0)
                return double.Epsilon;
            long bits = BitConverter.DoubleToInt64Bits(x);
            return BitConverter.Int64BitsToDouble(x > 0 ? bits + 1 : bits - 1);
        }

        private static double Down(double x) => -Up(-x);

        private static int ReferenceIndex(double[] bounds, double v)
        {
            for (int i = 0; i < bounds.Length; i++)
                if (v <= bounds[i])
                    return i;
            return bounds.Length;
        }

        private static double[] RandomBounds(Random rnd)
        {
            int n = rnd.Next(1, HistogramBuckets.MaxBuckets + 1);
            var set = new SortedSet<double>();
            while (set.Count < n)
            {
                switch (rnd.Next(4))
                {
                    case 0: set.Add(Math.Round(rnd.NextDouble() * 100, 2)); break;
                    case 1: set.Add(Math.Pow(10, rnd.NextDouble() * 12 - 6)); break;
                    case 2: set.Add(-Math.Pow(10, rnd.NextDouble() * 4)); break;
                    default: set.Add(rnd.Next(-50, 50)); break;
                }
            }
            return set.ToArray();
        }

        // ---- the lookup ----

        [Test]
        public void TheLookupAgreesWithALinearScan_OnEveryBoundAndItsNeighbours()
        {
            var rnd = new Random(20260926);
            for (int round = 0; round < 300; round++)
            {
                double[] bounds = RandomBounds(rnd);
                var probes = new List<double> { double.MinValue, double.MaxValue, 0, -0.0, double.Epsilon, -double.Epsilon, 1e-300, -1e-300 };
                foreach (double b in bounds)
                {
                    probes.Add(b);
                    probes.Add(Up(b));
                    probes.Add(Down(b));
                }
                for (int i = 0; i < 100; i++)
                    probes.Add(rnd.NextDouble() * 400 - 100);
                foreach (double v in probes)
                    Assert.AreEqual(ReferenceIndex(bounds, v), HistogramBuckets.IndexOf(bounds, v), "round " + round + " value " + v.ToString("R", CultureInfo.InvariantCulture));
            }
        }

        [Test]
        public void ABoundBelongsToItsOwnBucket_AndTooBigAValueIsInTheInfBucket()
        {
            double[] bounds = { 1, 10, 100 };
            Assert.AreEqual(0, HistogramBuckets.IndexOf(bounds, 1));
            Assert.AreEqual(1, HistogramBuckets.IndexOf(bounds, Up(1)));
            Assert.AreEqual(2, HistogramBuckets.IndexOf(bounds, 100));
            Assert.AreEqual(3, HistogramBuckets.IndexOf(bounds, Up(100)));
            Assert.AreEqual(3, HistogramBuckets.IndexOf(bounds, double.PositiveInfinity));
            Assert.AreEqual(0, HistogramBuckets.IndexOf(bounds, double.NegativeInfinity));
            Assert.AreEqual(3, HistogramBuckets.IndexOf(bounds, double.NaN), "NaN is never <= a bound: the registry refuses it before it gets here, and the answer is still a valid index");
            Assert.AreEqual(0, HistogramBuckets.IndexOf(new double[0], 5), "no bounds: everything is in the one (+Inf) bucket");
        }

        // ---- the sets ----

        [Test]
        public void TheDefaultSetsAreStrictlyIncreasing_PositiveAndWithinTheLimit()
        {
            foreach (double[] set in new[] { HistogramBuckets.Milliseconds(), HistogramBuckets.Seconds(), HistogramBuckets.Bytes() })
            {
                Assert.LessOrEqual(set.Length, HistogramBuckets.MaxBuckets);
                Assert.Greater(set[0], 0);
                for (int i = 1; i < set.Length; i++)
                    Assert.Greater(set[i], set[i - 1]);
            }
            Assert.AreEqual(0.1, HistogramBuckets.Milliseconds()[0]);
            Assert.AreEqual(60000, HistogramBuckets.Milliseconds().Last());
            Assert.AreEqual(0.001, HistogramBuckets.Seconds()[0]);
            Assert.AreEqual(120, HistogramBuckets.Seconds().Last());
        }

        [Test]
        public void EverySetIsAFreshCopy_SoACallerCannotChangeTheDefaultsForEverybodyElse()
        {
            double[] a = HistogramBuckets.Milliseconds();
            a[0] = 12345;
            Array.Clear(a, 1, a.Length - 1);
            Assert.AreEqual(0.1, HistogramBuckets.Milliseconds()[0]);
            double[] s = HistogramBuckets.Seconds();
            s[0] = -1;
            Assert.AreEqual(0.001, HistogramBuckets.Seconds()[0]);
            double[] b = HistogramBuckets.Bytes();
            b[0] = -1;
            Assert.AreEqual(64, HistogramBuckets.Bytes()[0]);
            double[] f = HistogramBuckets.ForFamily("sm_x_seconds");
            f[0] = -1;
            Assert.AreEqual(0.001, HistogramBuckets.ForFamily("sm_x_seconds")[0]);
        }

        [Test]
        public void TheDefaultSetFollowsTheUnitSuffixOfTheFamily()
        {
            CollectionAssert.AreEqual(HistogramBuckets.Seconds(), HistogramBuckets.ForFamily("sm_db_op_seconds"));
            CollectionAssert.AreEqual(HistogramBuckets.Bytes(), HistogramBuckets.ForFamily("sm_frame_bytes"));
            CollectionAssert.AreEqual(HistogramBuckets.Milliseconds(), HistogramBuckets.ForFamily("sm_wait_ms"));
            CollectionAssert.AreEqual(HistogramBuckets.Milliseconds(), HistogramBuckets.ForFamily("sm_wait"));
            CollectionAssert.AreEqual(HistogramBuckets.Milliseconds(), HistogramBuckets.ForFamily(""));
            CollectionAssert.AreEqual(HistogramBuckets.Milliseconds(), HistogramBuckets.ForFamily(null));
            CollectionAssert.AreEqual(HistogramBuckets.Milliseconds(), HistogramBuckets.ForFamily("seconds"), "only the SUFFIX _seconds counts");
            CollectionAssert.AreEqual(HistogramBuckets.Milliseconds(), HistogramBuckets.ForFamily("sm_seconds_total"));
        }

        [TestCase(0.1, 10000.0, 12)]
        [TestCase(0.25, 10000.0, 12)]
        [TestCase(1.0, 1000.0, 3)]
        [TestCase(1.0, 100.0, 1)]
        [TestCase(0.001, 120.0, 8)]
        [TestCase(5.0, 5.5, 20)]
        public void LogSpacedBoundsGrowByAConstantRatio_AndCoverTheRange(double min, double max, int perDecade)
        {
            double[] b = HistogramBuckets.LogSpaced(min, max, perDecade);
            Assert.LessOrEqual(b.Length, HistogramBuckets.MaxBuckets);
            Assert.GreaterOrEqual(b[b.Length - 1], max, "the last bound reaches the top of the range");
            Assert.AreEqual(min, b[0], min * 0.001, "the first bound is the minimum (to four digits)");
            double step = Math.Pow(10, 1.0 / perDecade);
            for (int i = 1; i < b.Length; i++)
            {
                Assert.Greater(b[i], b[i - 1], "strictly increasing");
                if (i < b.Length - 1)
                    Assert.AreEqual(step, b[i] / b[i - 1], step * 0.01, "constant ratio between neighbours (the bounds are rounded to four digits): " + b[i - 1] + " -> " + b[i]);
            }
        }

        [Test]
        public void LogSpacedIsCappedAtTheLimit_NotUnbounded()
        {
            double[] b = HistogramBuckets.LogSpaced(1e-9, 1e12, 100);
            Assert.AreEqual(HistogramBuckets.MaxBuckets, b.Length);
            for (int i = 1; i < b.Length; i++)
                Assert.Greater(b[i], b[i - 1]);
        }

        [Test]
        public void LogSpacedRefusesNonsense()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => HistogramBuckets.LogSpaced(0, 10, 4));
            Assert.Throws<ArgumentOutOfRangeException>(() => HistogramBuckets.LogSpaced(-1, 10, 4));
            Assert.Throws<ArgumentOutOfRangeException>(() => HistogramBuckets.LogSpaced(10, 10, 4));
            Assert.Throws<ArgumentOutOfRangeException>(() => HistogramBuckets.LogSpaced(10, 1, 4));
            Assert.Throws<ArgumentOutOfRangeException>(() => HistogramBuckets.LogSpaced(1, 10, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => HistogramBuckets.LogSpaced(1, 10, -3));
            Assert.Throws<ArgumentOutOfRangeException>(() => HistogramBuckets.LogSpaced(double.NaN, 10, 4));
            Assert.Throws<ArgumentOutOfRangeException>(() => HistogramBuckets.LogSpaced(1, double.NaN, 4));
            Assert.Throws<ArgumentOutOfRangeException>(() => HistogramBuckets.LogSpaced(1, double.PositiveInfinity, 4));
        }

        [Test]
        public void SanitizeKeepsOnlyUsableBounds_SortedUniqueAndLimited()
        {
            Assert.IsNull(HistogramBuckets.Sanitize(null));
            Assert.IsNull(HistogramBuckets.Sanitize(new double[0]));
            Assert.IsNull(HistogramBuckets.Sanitize(new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity }), "nothing usable: the caller takes the default");
            CollectionAssert.AreEqual(new[] { -5.0, 0.0, 1.0, 5.0 }, HistogramBuckets.Sanitize(new[] { 5.0, double.NaN, 1.0, 5.0, 0.0, double.PositiveInfinity, -5.0, 1.0 }));
            var input = new[] { 3.0, 1.0, 2.0 };
            HistogramBuckets.Sanitize(input);
            CollectionAssert.AreEqual(new[] { 3.0, 1.0, 2.0 }, input, "the caller's array is not changed");
            var many = new double[1000];
            for (int i = 0; i < many.Length; i++)
                many[i] = i;
            double[] cut = HistogramBuckets.Sanitize(many);
            Assert.AreEqual(HistogramBuckets.MaxBuckets, cut.Length);
            CollectionAssert.AreEqual(Enumerable.Range(0, HistogramBuckets.MaxBuckets).Select(i => (double)i).ToArray(), cut, "the smallest bounds are the ones kept");
            // NaN-heavy and gigantic inputs do no harm
            var junk = new double[100_000];
            for (int i = 0; i < junk.Length; i++)
                junk[i] = i % 2 == 0 ? double.NaN : i;
            Assert.LessOrEqual(HistogramBuckets.Sanitize(junk).Length, HistogramBuckets.MaxBuckets);
        }

        // ---- the quantile estimate ----

        [Test]
        public void TheQuantileIsLinearInsideTheBucketTheRankFallsInto()
        {
            double[] bounds = { 10, 20, 30 };
            // 100 observations, all in (10, 20]
            var counts = new long[] { 0, 100, 0, 0 };
            Assert.AreEqual(15.0, HistogramBuckets.Quantile(bounds, counts, 0.5), 1e-9);
            Assert.AreEqual(12.5, HistogramBuckets.Quantile(bounds, counts, 0.25), 1e-9);
            Assert.AreEqual(20.0, HistogramBuckets.Quantile(bounds, counts, 1.0), 1e-9);
            Assert.AreEqual(10.0, HistogramBuckets.Quantile(bounds, counts, 0.0), 1e-9);
            // the first bucket starts at zero
            Assert.AreEqual(5.0, HistogramBuckets.Quantile(bounds, new long[] { 50, 50, 0, 0 }, 0.25), 1e-9);
            Assert.AreEqual(10.0, HistogramBuckets.Quantile(bounds, new long[] { 50, 50, 0, 0 }, 0.5), 1e-9);
            Assert.AreEqual(15.0, HistogramBuckets.Quantile(bounds, new long[] { 50, 50, 0, 0 }, 0.75), 1e-9);
            // a first bound below zero: no invented lower edge
            Assert.AreEqual(-5.0, HistogramBuckets.Quantile(new[] { -5.0, 5.0 }, new long[] { 10, 0, 0 }, 0.5), 1e-9);
        }

        [Test]
        public void AnObservationBeyondTheLastBoundAnswersTheLastBound()
        {
            double[] bounds = { 10, 20, 30 };
            Assert.AreEqual(30.0, HistogramBuckets.Quantile(bounds, new long[] { 0, 0, 0, 5 }, 0.5));
            Assert.AreEqual(30.0, HistogramBuckets.Quantile(bounds, new long[] { 90, 0, 0, 10 }, 0.99), "the true value is larger: the estimate is a lower bound, never an invented number");
            Assert.AreEqual(10.0 * 55 / 90, HistogramBuckets.Quantile(bounds, new long[] { 90, 0, 0, 10 }, 0.55), 1e-9, "55 of 90 observations into the first bucket (0, 10]");
        }

        [Test]
        public void TheQuantileRefusesWhatItCannotAnswer()
        {
            double[] bounds = { 10, 20, 30 };
            Assert.IsTrue(double.IsNaN(HistogramBuckets.Quantile(bounds, new long[] { 0, 0, 0, 0 }, 0.5)), "no observations");
            Assert.IsTrue(double.IsNaN(HistogramBuckets.Quantile(null, new long[] { 1 }, 0.5)));
            Assert.IsTrue(double.IsNaN(HistogramBuckets.Quantile(bounds, null, 0.5)));
            Assert.IsTrue(double.IsNaN(HistogramBuckets.Quantile(bounds, new long[] { 1, 1, 1 }, 0.5)), "one count too few");
            Assert.IsTrue(double.IsNaN(HistogramBuckets.Quantile(bounds, new long[] { 1, 1, 1, 1, 1 }, 0.5)), "one count too many");
            Assert.IsTrue(double.IsNaN(HistogramBuckets.Quantile(bounds, new long[] { 1, 1, 1, 1 }, double.NaN)));
            Assert.IsTrue(double.IsNaN(HistogramBuckets.Quantile(bounds, new long[] { -5, -5, -5, -5 }, 0.5)), "negative counts are not observations");
            // q outside 0..1 is clamped, not an error
            Assert.AreEqual(HistogramBuckets.Quantile(bounds, new long[] { 1, 1, 1, 1 }, 0), HistogramBuckets.Quantile(bounds, new long[] { 1, 1, 1, 1 }, -3));
            Assert.AreEqual(HistogramBuckets.Quantile(bounds, new long[] { 1, 1, 1, 1 }, 1), HistogramBuckets.Quantile(bounds, new long[] { 1, 1, 1, 1 }, 7));
            // a negative count among good ones is ignored
            Assert.AreEqual(15.0, HistogramBuckets.Quantile(bounds, new long[] { -100, 100, 0, 0 }, 0.5), 1e-9);
        }

        [Test]
        public void TheQuantileNeverDecreasesWithQ_AndStaysInsideTheBounds()
        {
            var rnd = new Random(77);
            for (int round = 0; round < 200; round++)
            {
                double[] bounds = RandomBounds(rnd);
                var counts = new long[bounds.Length + 1];
                for (int i = 0; i < counts.Length; i++)
                    counts[i] = rnd.Next(3) == 0 ? rnd.Next(1, 1000) : 0;
                if (counts.All(c => c == 0))
                    counts[rnd.Next(counts.Length)] = 5;
                double previous = double.NegativeInfinity;
                double lowest = Math.Min(0.0, bounds[0]);
                for (int step = 0; step <= 100; step++)
                {
                    double q = HistogramBuckets.Quantile(bounds, counts, step / 100.0);
                    Assert.IsFalse(double.IsNaN(q), "round " + round + " step " + step);
                    Assert.GreaterOrEqual(q, previous - 1e-9, "monotone in q: round " + round + " step " + step);
                    Assert.GreaterOrEqual(q, lowest - 1e-9);
                    Assert.LessOrEqual(q, bounds[bounds.Length - 1] + 1e-9);
                    previous = q;
                }
            }
        }

        [Test]
        public void TheQuantileOfARealSampleIsWithinTheResolutionOfTheBuckets()
        {
            // log-uniform data from 0.2 ms to 5 s, 12 buckets per decade (0.1 ms to 10 s: 61 bounds, inside the limit of 64): the ratio between neighbouring bounds is 10^(1/12) = 1.21, so the estimate is within that factor of the truth
            double[] bounds = HistogramBuckets.LogSpaced(0.1, 10_000, 12);
            Assert.Less(bounds.Length, HistogramBuckets.MaxBuckets, "the range is not cut short by the limit");
            double step = Math.Pow(10, 1.0 / 12);
            var rnd = new Random(31337);
            var values = new List<double>();
            var counts = new long[bounds.Length + 1];
            for (int i = 0; i < 200_000; i++)
            {
                double v = Math.Pow(10, Math.Log10(0.2) + rnd.NextDouble() * (Math.Log10(5_000) - Math.Log10(0.2)));
                values.Add(v);
                counts[HistogramBuckets.IndexOf(bounds, v)]++;
            }
            values.Sort();
            foreach (double q in new[] { 0.01, 0.1, 0.5, 0.9, 0.99, 0.999 })
            {
                double exact = values[(int)(values.Count * q)];
                double estimate = HistogramBuckets.Quantile(bounds, counts, q);
                double ratio = estimate / exact;
                Assert.Less(ratio, step * 1.005, "q " + q + ": estimate " + estimate + ", exact " + exact);
                Assert.Greater(ratio, 1 / (step * 1.005), "q " + q + ": estimate " + estimate + ", exact " + exact);
            }
        }
    }

    /// <summary>The number spelling both formatters use: the same on every machine.</summary>
    public class TelemetryNumberTextTests
    {
        [Test]
        public void FiniteNumbersReadBackExactly_Whatever_TheirMagnitude()
        {
            var rnd = new Random(4242);
            var samples = new List<double> { 0, 0.1, 0.1 + 0.2, 1.0 / 3.0, double.Epsilon, -double.Epsilon, double.MaxValue, double.MinValue, 1e15, -1e15, 999999999999999, 1e15 - 1, 1e14, 123456789012345678.0, 5e-324, 2.2250738585072014E-308 };
            for (int i = 0; i < 20_000; i++)
            {
                // a random bit pattern (finite ones only) covers every exponent
                long bits = ((long)rnd.Next() << 32) | (uint)rnd.Next();
                double v = BitConverter.Int64BitsToDouble(bits);
                if (!double.IsNaN(v) && !double.IsInfinity(v))
                {
                    samples.Add(v);
                    samples.Add(-v);
                }
                samples.Add(Math.Round(rnd.NextDouble() * 1000, rnd.Next(0, 6)));
            }
            foreach (double v in samples)
            {
                string text = NumberText.Prometheus(v);
                double back = double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
                Assert.AreEqual(v, back, "Prometheus text " + text);
                Assert.AreEqual(text, NumberText.Json(v), "JSON and Prometheus spell finite numbers the same way");
                Assert.IsFalse(text.Contains(","), text);
            }
        }

        [Test]
        public void WholeNumbersHaveNoDecimalPoint_UpToTheLimit()
        {
            Assert.AreEqual("0", NumberText.Prometheus(0));
            Assert.AreEqual("0", NumberText.Prometheus(-0.0));
            Assert.AreEqual("42", NumberText.Prometheus(42));
            Assert.AreEqual("-42", NumberText.Prometheus(-42));
            Assert.AreEqual("999999999999999", NumberText.Prometheus(999999999999999));
            // from 10^15 on the runtime's own shortest form is used (digits or an exponent, depending on the runtime): whatever it is, it reads back as the same number
            foreach (double big in new[] { 1e15, 1.5e15, 1e16, 1e20, 1e300 })
                Assert.AreEqual(big, double.Parse(NumberText.Prometheus(big), NumberStyles.Float, CultureInfo.InvariantCulture));
            Assert.AreEqual("0.5", NumberText.Prometheus(0.5));
            Assert.AreEqual("-0.5", NumberText.Prometheus(-0.5));
        }

        [Test]
        public void NaNAndInfinitiesHaveTheirPrometheusSpellings_AndAreNullInJson()
        {
            Assert.AreEqual("NaN", NumberText.Prometheus(double.NaN));
            Assert.AreEqual("+Inf", NumberText.Prometheus(double.PositiveInfinity));
            Assert.AreEqual("-Inf", NumberText.Prometheus(double.NegativeInfinity));
            Assert.AreEqual("null", NumberText.Json(double.NaN));
            Assert.AreEqual("null", NumberText.Json(double.PositiveInfinity));
            Assert.AreEqual("null", NumberText.Json(double.NegativeInfinity));
            Assert.AreEqual("-9223372036854775808", NumberText.Integer(long.MinValue));
            Assert.AreEqual("9223372036854775807", NumberText.Integer(long.MaxValue));
        }

        [TestCase("tr-TR")]
        [TestCase("pt-BR")]
        [TestCase("de-DE")]
        [TestCase("ru-RU")]
        [TestCase("fr-FR")]
        public void NoCultureChangesAnyNumber(string culture)
        {
            double[] values = { 0.5, -1234.5678, 1e-9, 1e21, 123456789.125, 1.0 / 3.0 };
            string[] expected = values.Select(NumberText.Prometheus).ToArray();
            string[] expectedJson = values.Select(NumberText.Json).ToArray();
            TelemetryTestKit.WithCulture(culture, () =>
            {
                for (int i = 0; i < values.Length; i++)
                {
                    Assert.AreEqual(expected[i], NumberText.Prometheus(values[i]), culture);
                    Assert.AreEqual(expectedJson[i], NumberText.Json(values[i]), culture);
                }
                Assert.AreEqual("-1234567", NumberText.Integer(-1234567));
            });
        }
    }
}
#endif
