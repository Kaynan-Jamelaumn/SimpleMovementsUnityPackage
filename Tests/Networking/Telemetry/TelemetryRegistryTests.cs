#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Threading;
using GameNet.Diagnostics;
using GameNet.Telemetry;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>Helpers shared by the Telemetry test files (they all compile into one assembly).</summary>
    internal static class TelemetryTestKit
    {
        // GC.GetAllocatedBytesForCurrentThread is not in .NET Standard 2.1 (Unity): reach it by reflection when the runtime has it
        private static readonly MethodInfo AllocatedBytes = typeof(GC).GetMethod("GetAllocatedBytesForCurrentThread", Type.EmptyTypes);

        public static bool PreciseAllocations => AllocatedBytes != null;

        public static long Allocated() => AllocatedBytes != null ? (long)AllocatedBytes.Invoke(null, null) : GC.GetTotalMemory(false);

        /// <summary>Bytes the measuring call itself allocates (boxing the result), so it can be subtracted.</summary>
        public static long MeasurementOverhead()
        {
            Allocated();
            long a = Allocated();
            long b = Allocated();
            return b - a;
        }

        /// <summary>Runs <paramref name="body"/> with the given culture as the current culture of this thread AND the default of threads created meanwhile; restores both.</summary>
        public static void WithCulture(string name, Action body)
        {
            CultureInfo culture;
            try
            {
                culture = new CultureInfo(name);
            }
            catch (CultureNotFoundException)
            {
                Assert.Ignore("culture " + name + " is not available (invariant globalization?)");
                return;
            }
            if (!(1.5).ToString(culture).Contains(","))
                Assert.Ignore("culture " + name + " has no decimal comma here (invariant globalization?)");
            CultureInfo oldCurrent = CultureInfo.CurrentCulture;
            CultureInfo oldUi = CultureInfo.CurrentUICulture;
            CultureInfo oldDefault = CultureInfo.DefaultThreadCurrentCulture;
            CultureInfo oldDefaultUi = CultureInfo.DefaultThreadCurrentUICulture;
            try
            {
                CultureInfo.CurrentCulture = culture;
                CultureInfo.CurrentUICulture = culture;
                CultureInfo.DefaultThreadCurrentCulture = culture;
                CultureInfo.DefaultThreadCurrentUICulture = culture;
                body();
            }
            finally
            {
                CultureInfo.CurrentCulture = oldCurrent;
                CultureInfo.CurrentUICulture = oldUi;
                CultureInfo.DefaultThreadCurrentCulture = oldDefault;
                CultureInfo.DefaultThreadCurrentUICulture = oldDefaultUi;
            }
        }

        /// <summary>Names of the native threads of this process whose name starts with <paramref name="prefix"/> (Linux: /proc/self/task/*/comm); null where /proc is not there.</summary>
        public static List<string> NativeThreadsNamed(string prefix)
        {
            const string Tasks = "/proc/self/task";
            if (!System.IO.Directory.Exists(Tasks))
                return null;
            var names = new List<string>();
            foreach (string dir in System.IO.Directory.GetDirectories(Tasks))
            {
                try
                {
                    string comm = System.IO.File.ReadAllText(System.IO.Path.Combine(dir, "comm")).Trim();
                    if (comm.StartsWith(prefix, StringComparison.Ordinal))
                        names.Add(comm);
                }
                catch (System.IO.IOException)
                {
                    // the thread ended while we looked
                }
            }
            return names;
        }

        /// <summary>Waits (polling) until the condition holds or the time is up; returns the final value of the condition.</summary>
        public static bool Eventually(Func<bool> condition, int timeoutMs = 5000)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                if (condition())
                    return true;
                Thread.Sleep(10);
            }
            return condition();
        }

        public static MetricsRegistry NewRegistry(Action<MetricsRegistryOptions> configure = null)
        {
            var o = new MetricsRegistryOptions { ClockMs = () => 5_000, WallClockMs = () => 1_700_000_000_000L };
            configure?.Invoke(o);
            return new MetricsRegistry(o);
        }

        /// <summary>The snapshot without the registry's own sm_metric_* families (so a golden text stays about the test's data).</summary>
        public static MetricSnapshot WithoutSelfMetrics(MetricSnapshot s) =>
            new MetricSnapshot(s.TakenAtMs, s.UptimeMs, s.UnixTimeMs, s.Families.Where(f => !f.Name.StartsWith("sm_metric_", StringComparison.Ordinal)));

        public static double Value(MetricsRegistry r, string family, params string[] labels) => r.Snapshot().ValueOf(family, labels);

        public static SeriesSnapshot OnlySeries(MetricsRegistry r, string family)
        {
            FamilySnapshot f = r.Snapshot().Find(family);
            Assert.IsNotNull(f, "family " + family);
            Assert.AreEqual(1, f.Series.Count, "series of " + family);
            return f.Series[0];
        }
    }

    /// <summary>The registry: types, atomicity, name parsing, the limits that keep an attacker or a bug from growing memory, and the hot path.</summary>
    public class TelemetryRegistryTests
    {
        [Test]
        public void CountersGaugesAndHistogramsDoWhatTheirNamesSay()
        {
            MetricsRegistry r = TelemetryTestKit.NewRegistry();
            ICounter c = r.Counter("sm_things_total", "Things");
            c.Inc();
            c.Inc(2.5);
            c.Inc(0); // nothing
            Assert.AreEqual(3.5, TelemetryTestKit.Value(r, "sm_things_total"));

            IGauge g = r.Gauge("sm_level");
            g.Set(10);
            g.Add(-3);
            g.Add(0.5);
            Assert.AreEqual(7.5, TelemetryTestKit.Value(r, "sm_level"));
            g.Set(-2);
            Assert.AreEqual(-2, TelemetryTestKit.Value(r, "sm_level"));

            IHistogram h = r.Histogram("sm_wait_ms", "Wait", new[] { 1.0, 10.0, 100.0 });
            h.Observe(0.5);   // <= 1
            h.Observe(1.0);   // <= 1 (a bound belongs to its own bucket)
            h.Observe(1.0001);// <= 10
            h.Observe(100);   // <= 100
            h.Observe(100.5); // +Inf
            h.Observe(-5);    // counts as 0 -> first bucket
            SeriesSnapshot s = TelemetryTestKit.OnlySeries(r, "sm_wait_ms");
            CollectionAssert.AreEqual(new long[] { 3, 1, 1, 1 }, s.BucketCounts);
            Assert.AreEqual(6, s.Count);
            Assert.AreEqual(0.5 + 1.0 + 1.0001 + 100 + 100.5 + 0, s.Sum, 1e-9);
        }

        [Test]
        public void TheSameNameGivesTheSameHandle_WhateverTheOrderOfItsLabels()
        {
            MetricsRegistry r = TelemetryTestKit.NewRegistry();
            Assert.AreSame(r.Counter("sm_a_total"), r.Counter("sm_a_total"));
            ICounter x = r.Counter("sm_b_total{op=\"save\",result=\"ok\"}");
            ICounter y = r.Counter("sm_b_total{result=\"ok\",op=\"save\"}");
            ICounter z = r.Counter("sm_b_total{ result = \"ok\" , op = \"save\" , }");
            Assert.AreSame(x, y);
            Assert.AreSame(x, z);
            x.Inc();
            y.Inc();
            Assert.AreEqual(2, TelemetryTestKit.Value(r, "sm_b_total", "op", "save", "result", "ok"));
            Assert.AreEqual(1, r.Snapshot().Find("sm_b_total").Series.Count);
        }

        [Test]
        public void InvalidValuesAreIgnoredAndCounted()
        {
            MetricsRegistry r = TelemetryTestKit.NewRegistry();
            ICounter c = r.Counter("sm_c_total");
            IGauge g = r.Gauge("sm_g");
            IHistogram h = r.Histogram("sm_h_ms");
            c.Inc(double.NaN);
            c.Inc(double.PositiveInfinity);
            c.Inc(-1);
            g.Set(double.NaN);
            g.Set(double.NegativeInfinity);
            g.Add(double.NaN);
            h.Observe(double.NaN);
            h.Observe(double.PositiveInfinity);
            Assert.AreEqual(8, r.InvalidValues);
            Assert.AreEqual(0, TelemetryTestKit.Value(r, "sm_c_total"));
            Assert.AreEqual(0, TelemetryTestKit.Value(r, "sm_g"));
            Assert.AreEqual(0, TelemetryTestKit.OnlySeries(r, "sm_h_ms").Count);
            // the metrics still work afterwards: one NaN did not poison them
            c.Inc();
            g.Add(2);
            Assert.AreEqual(1, TelemetryTestKit.Value(r, "sm_c_total"));
            Assert.AreEqual(2, TelemetryTestKit.Value(r, "sm_g"));
        }

        [TestCase("")]
        [TestCase(" ")]
        [TestCase("1abc")]
        [TestCase("has space")]
        [TestCase("a-b")]
        [TestCase("a.b")]
        [TestCase("a:b")]
        [TestCase("sm_x{")]
        [TestCase("sm_x{}}")]
        [TestCase("sm_x{op}")]
        [TestCase("sm_x{op=}")]
        [TestCase("sm_x{op=save}")]
        [TestCase("sm_x{op=\"save}")]
        [TestCase("sm_x{op=\"save\"")]
        [TestCase("sm_x{op=\"save\"}trailing")]
        [TestCase("sm_x{op=\"a\" rpc=\"b\"}")]
        [TestCase("sm_x{op=\"a\",op=\"b\"}")]
        [TestCase("sm_x{__reserved=\"a\"}")]
        [TestCase("sm_x{1op=\"a\"}")]
        [TestCase("sm_x{o p=\"a\"}")]
        [TestCase("sm_x{op=\"a\\")]
        [TestCase("{op=\"a\"}")]
        public void MalformedNamesAreRefused_AndGetAHandleThatDoesNothing(string name)
        {
            MetricsRegistry r = TelemetryTestKit.NewRegistry();
            int familiesBefore = r.FamilyCount;
            ICounter c = r.Counter(name);
            Assert.IsNotNull(c);
            c.Inc(5);
            r.Gauge(name).Set(1);
            r.Histogram(name).Observe(1);
            Assert.GreaterOrEqual(r.RejectedNames, 1, "counted in sm_metric_name_rejected_total");
            Assert.AreEqual(familiesBefore, r.FamilyCount, "no family was created for " + name);
            Assert.GreaterOrEqual(TelemetryTestKit.Value(r, "sm_metric_name_rejected_total"), 1);
        }

        [Test]
        public void NullAndOverlongNamesAreRefused()
        {
            MetricsRegistry r = TelemetryTestKit.NewRegistry();
            Assert.DoesNotThrow(() => r.Counter(null).Inc());
            Assert.DoesNotThrow(() => r.Gauge(null).Set(1));
            Assert.DoesNotThrow(() => r.Histogram(null).Observe(1));
            string huge = "sm_" + new string('a', 600);
            r.Counter(huge).Inc();
            string longFamily = "sm_" + new string('b', 200);
            r.Counter(longFamily).Inc();
            string tooManyLabels = "sm_many{" + string.Join(",", Enumerable.Range(0, 20).Select(i => "k" + i + "=\"v\"")) + "}";
            r.Counter(tooManyLabels).Inc();
            Assert.AreEqual(6, r.RejectedNames, "three nulls, a name over 512 characters, a family over 128 characters, nine labels over the limit of 8");
            Assert.IsNull(r.Snapshot().Find(huge));
        }

        [Test]
        public void ARefusedNameIsCountedOnceNotOnEveryCall()
        {
            MetricsRegistry r = TelemetryTestKit.NewRegistry();
            for (int i = 0; i < 100; i++)
                r.Counter("sm_x{op=").Inc();
            Assert.AreEqual(1, r.RejectedNames, "the refusal is remembered: a hot loop does not re-parse or re-count");
        }

        [Test]
        public void TypeClashesAreRefused()
        {
            MetricsRegistry r = TelemetryTestKit.NewRegistry();
            r.Counter("sm_clash").Inc();
            r.Gauge("sm_clash").Set(5); // same name as a gauge
            r.Histogram("sm_clash").Observe(1);
            r.Gauge("sm_clash{a=\"1\"}").Set(5); // same family, other labels, other type
            Assert.AreEqual(1, TelemetryTestKit.Value(r, "sm_clash"));
            Assert.AreEqual(MetricKind.Counter, r.Snapshot().Find("sm_clash").Kind);
            Assert.AreEqual(1, r.Snapshot().Find("sm_clash").Series.Count);
            Assert.GreaterOrEqual(r.RejectedNames, 3);
        }

        [TestCase("account")]
        [TestCase("Account")]
        [TestCase("ACCOUNT")]
        [TestCase("ip")]
        [TestCase("IP")]
        [TestCase("Ip")]
        [TestCase("character")]
        [TestCase("name")]
        [TestCase("Name")]
        [TestCase("user")]
        [TestCase("User")]
        [TestCase("email")]
        [TestCase("token")]
        [TestCase("id")]
        [TestCase("ID")]
        [TestCase("Id")]
        [TestCase("addr")]
        [TestCase("address")]
        [TestCase("Address")]
        [TestCase("accountId")]
        [TestCase("account_id")]
        [TestCase("accountID")]
        [TestCase("account_name")]
        [TestCase("characterName")]
        [TestCase("character_id")]
        [TestCase("clientIp")]
        [TestCase("client_ip")]
        [TestCase("clientIP")]
        [TestCase("remote_addr")]
        [TestCase("remoteAddress")]
        [TestCase("src_ip4")]
        [TestCase("userId")]
        [TestCase("user_id")]
        [TestCase("username")]
        [TestCase("userName")]
        [TestCase("hostname")]
        [TestCase("ids")]
        [TestCase("ips")]
        [TestCase("names")]
        [TestCase("accounts")]
        [TestCase("emailAddress")]
        [TestCase("auth_token")]
        [TestCase("tokenHash")]
        [TestCase("player")]
        [TestCase("session_id")]
        [TestCase("sessionid")]
        [TestCase("uuid")]
        public void LabelKeysThatNameAnIdentifierAreDropped_AndCounted(string key)
        {
            MetricsRegistry r = TelemetryTestKit.NewRegistry();
            r.Counter("sm_login_total{" + key + "=\"bob\",result=\"ok\"}").Inc();
            r.Counter("sm_login_total{" + key + "=\"alice\",result=\"ok\"}").Inc();
            FamilySnapshot f = r.Snapshot().Find("sm_login_total");
            Assert.AreEqual(1, f.Series.Count, "two different values of " + key + " must not make two series");
            Assert.AreEqual(1, f.Series[0].Labels.Length);
            Assert.AreEqual("result", f.Series[0].Labels[0].Key);
            Assert.AreEqual(2, f.Series[0].Value);
            Assert.AreEqual(2, r.RejectedLabels, "counted in sm_metric_label_rejected_total");
            Assert.IsTrue(MetricNameParser.IsForbiddenLabelKey(key));
        }

        [TestCase("reason")]
        [TestCase("rpc")]
        [TestCase("op")]
        [TestCase("result")]
        [TestCase("class")]
        [TestCase("dim")]
        [TestCase("state")]
        [TestCase("role")]
        [TestCase("kind")]
        [TestCase("mode")]
        [TestCase("node")]
        [TestCase("route")]
        [TestCase("le")]
        [TestCase("scope")]
        [TestCase("unit")]
        [TestCase("source")]
        [TestCase("quantile")]
        [TestCase("code")]
        [TestCase("version")]
        [TestCase("width")]
        [TestCase("valid")]
        [TestCase("slot")]
        public void OrdinaryLabelKeysAreKept(string key)
        {
            Assert.IsFalse(MetricNameParser.IsForbiddenLabelKey(key), key);
            MetricsRegistry r = TelemetryTestKit.NewRegistry();
            r.Gauge("sm_g{" + key + "=\"v\"}").Set(1);
            Assert.AreEqual(0, r.RejectedLabels);
            Assert.AreEqual(1, TelemetryTestKit.OnlySeries(r, "sm_g").Labels.Length);
        }

        [Test]
        public void TheIdentifierFilterIsNotFooledByTheTurkishCulture()
        {
            // "ID".ToLower() is "dotless-i d" (U+0131) in tr-TR: a filter that lowers with the current culture lets it through
            TelemetryTestKit.WithCulture("tr-TR", () =>
            {
                foreach (string key in new[] { "ID", "Id", "IP", "accountID", "clientIP", "Address", "EMAIL", "TOKEN", "Name", "USER" })
                    Assert.IsTrue(MetricNameParser.IsForbiddenLabelKey(key), key);
                MetricsRegistry r = TelemetryTestKit.NewRegistry();
                r.Counter("sm_t_total{ID=\"1\",IP=\"2\",result=\"ok\"}").Inc();
                Assert.AreEqual(1, TelemetryTestKit.OnlySeries(r, "sm_t_total").Labels.Length);
                Assert.AreEqual(2, r.RejectedLabels);
            });
        }

        [Test]
        public void LabelValuesAreSanitisedAndStoredRaw_TheFormattersEscapeThem()
        {
            MetricsRegistry r = TelemetryTestKit.NewRegistry();
            // quote, backslash and an escaped newline inside the value: kept (as the raw characters)
            r.Counter("sm_v_total{a=\"q\\\"b\\\\c\\nd\"}").Inc();
            // an ANSI escape, a NUL, a bidirectional override: replaced
            r.Counter("sm_v_total{a=\"x" + (char)27 + "[31m" + (char)0 + (char)0x202e + "y\"}").Inc();
            FamilySnapshot f = r.Snapshot().Find("sm_v_total");
            var values = f.Series.Select(s => s.LabelValue("a")).ToList();
            CollectionAssert.Contains(values, "q\"b\\c\nd");
            CollectionAssert.Contains(values, "x?[31m??y");
            string text = PrometheusFormatter.Format(r.Snapshot());
            StringAssert.Contains("sm_v_total{a=\"q\\\"b\\\\c\\nd\"} 1\n", text);
            foreach (char c in text)
                Assert.IsTrue(c == '\n' || c >= 0x20, "no control character may reach the exposition: " + (int)c);
        }

        [Test]
        public void ALongValueIsCut_AndALoneSurrogateIsReplaced()
        {
            string longValue = new string('x', 500);
            Assert.AreEqual(MetricNameParser.MaxLabelValueChars, MetricNameParser.SanitizeLabelValue(longValue).Length);
            string lone = "ab" + (char)0xD800 + "cd";
            Assert.AreEqual("ab?cd", MetricNameParser.SanitizeLabelValue(lone));
            string pair = "a" + char.ConvertFromUtf32(0x1F600) + "b";
            Assert.AreEqual(pair, MetricNameParser.SanitizeLabelValue(pair), "a valid surrogate pair stays");
            // a pair cut in half by the limit leaves no lone surrogate
            string cut = new string('x', MetricNameParser.MaxLabelValueChars - 1) + char.ConvertFromUtf32(0x1F600);
            string cleaned = MetricNameParser.SanitizeLabelValue(cut);
            Assert.AreEqual(MetricNameParser.MaxLabelValueChars, cleaned.Length);
            Assert.IsFalse(char.IsHighSurrogate(cleaned[cleaned.Length - 1]));
        }

        [Test]
        public void SeriesPerFamilyAreCapped_TheRestGoesToOneOverflowSeries()
        {
            MetricsRegistry r = TelemetryTestKit.NewRegistry(o => o.MaxSeriesPerFamily = 50);
            for (int i = 0; i < 5000; i++)
                r.Counter("sm_events_total{rpc=\"r" + i + "\"}").Inc();
            FamilySnapshot f = r.Snapshot().Find("sm_events_total");
            Assert.AreEqual(51, f.Series.Count, "50 real series and ONE overflow series");
            SeriesSnapshot overflow = f.Series.Single(s => s.LabelValue("overflow") == "true");
            Assert.AreEqual(4950, overflow.Value, "every increment that did not get a series is in the overflow series: nothing is lost");
            Assert.AreEqual(4950, r.SeriesOverflows);
            Assert.AreEqual(4950, TelemetryTestKit.Value(r, "sm_metric_series_overflow_total"));
            // series that already exist keep working
            r.Counter("sm_events_total{rpc=\"r0\"}").Inc();
            Assert.AreEqual(2, TelemetryTestKit.Value(r, "sm_events_total", "rpc", "r0"));
        }

        [Test]
        public void TheOverflowIsLoggedOncePerFamily()
        {
            var sink = new ListSink();
            MetricsRegistry r = TelemetryTestKit.NewRegistry(o =>
            {
                o.MaxSeriesPerFamily = 3;
                o.LogSink = sink;
            });
            for (int i = 0; i < 100; i++)
                r.Counter("sm_e_total{rpc=\"r" + i + "\"}").Inc();
            for (int i = 0; i < 100; i++)
                r.Gauge("sm_f{rpc=\"r" + i + "\"}").Set(1);
            Assert.AreEqual(2, sink.Lines.Count, "one line per family, not one per name");
            StringAssert.Contains("sm_e_total", sink.Lines[0]);
        }

        [Test]
        public void TotalSeriesAreCapped()
        {
            MetricsRegistry r = TelemetryTestKit.NewRegistry(o =>
            {
                o.MaxSeriesPerFamily = 1000;
                o.MaxTotalSeries = 200;
            });
            for (int f = 0; f < 20; f++)
                for (int i = 0; i < 100; i++)
                    r.Counter("sm_fam" + f + "_total{rpc=\"r" + i + "\"}").Inc();
            int regular = r.Snapshot().Families.Sum(fam => fam.Series.Count(s => s.LabelValue("overflow") == null));
            Assert.LessOrEqual(regular, 200);
            Assert.GreaterOrEqual(r.SeriesOverflows, 1);
            Assert.LessOrEqual(r.SeriesCount, 200 + 30 /* overflow series: one per family */);
        }

        [Test]
        public void FamiliesAreCapped()
        {
            MetricsRegistry r = TelemetryTestKit.NewRegistry(o => o.MaxFamilies = 40);
            for (int i = 0; i < 1000; i++)
                r.Counter("sm_fam" + i + "_total").Inc();
            Assert.LessOrEqual(r.FamilyCount, 40);
            Assert.AreEqual(1000 - (40 - 7), r.FamilyOverflows, "7 families are the registry's own");
            Assert.AreEqual(r.FamilyOverflows, TelemetryTestKit.Value(r, "sm_metric_family_overflow_total"));
            // the registry's own counters still work when the registry is full
            r.Counter("sm_one_more_total{a=\"b\"}").Inc();
            Assert.AreEqual(r.FamilyOverflows, TelemetryTestKit.Value(r, "sm_metric_family_overflow_total"));
        }

        [Test]
        public void TheNameCacheIsBounded_AndNamesBeyondItStillWork()
        {
            MetricsRegistry r = TelemetryTestKit.NewRegistry(o =>
            {
                o.MaxCachedNames = 100;
                o.MaxSeriesPerFamily = 20_000;
                o.MaxTotalSeries = 50_000;
            });
            for (int i = 0; i < 3000; i++)
                r.Counter("sm_wide_total{rpc=\"r" + i + "\"}").Inc();
            Assert.LessOrEqual(r.CachedNameCount, 100);
            Assert.AreEqual(3000, r.Snapshot().Find("sm_wide_total").Series.Count);
            // an uncached name still reaches its series
            r.Counter("sm_wide_total{rpc=\"r2999\"}").Inc();
            Assert.AreEqual(2, TelemetryTestKit.Value(r, "sm_wide_total", "rpc", "r2999"));
            Assert.AreEqual(3000, r.Snapshot().Find("sm_wide_total").Series.Count);
        }

        [Test]
        public void InventingLabelValuesAndKeysCannotGrowMemoryWithoutBound()
        {
            MetricsRegistry r = TelemetryTestKit.NewRegistry();
            int cap = 1000;
            long before = GC.GetTotalMemory(true);
            var rnd = new Random(1234);
            for (int i = 0; i < 300_000; i++)
            {
                // a bug or an attacker: label values from a client, label keys from a client, family names from a client
                string value = "v" + rnd.Next();
                string key = "k" + (i % 7);
                r.Counter("sm_inv_total{rpc=\"" + value + "\"," + key + "=\"" + value + "\"}").Inc();
                r.Gauge("sm_invg{op=\"" + value + "\"}").Set(i);
                r.Histogram("sm_invh_ms{op=\"" + value + "\"}").Observe(i);
                if (i % 50 == 0)
                    r.Counter("sm_fam_" + rnd.Next(100_000) + "_total").Inc();
            }
            long after = GC.GetTotalMemory(true);
            Assert.LessOrEqual(r.FamilyCount, 512);
            Assert.LessOrEqual(r.SeriesCount, 20_000 + 512);
            Assert.LessOrEqual(r.CachedNameCount, 4096);
            foreach (FamilySnapshot f in r.Snapshot().Families)
                Assert.LessOrEqual(f.Series.Count, cap + 1, f.Name);
            Assert.Less(after - before, 40L * 1024 * 1024, "the registry stays small whatever names it is given: " + (after - before) + " bytes");
        }

        [Test]
        public void TheDefaultBucketsFollowTheUnitInTheName()
        {
            MetricsRegistry r = TelemetryTestKit.NewRegistry();
            r.Histogram("sm_a_seconds").Observe(0.002);
            r.Histogram("sm_b_ms").Observe(2);
            r.Histogram("sm_c_bytes").Observe(2000);
            r.Histogram("sm_d").Observe(2);
            MetricSnapshot s = r.Snapshot();
            CollectionAssert.AreEqual(HistogramBuckets.Seconds(), s.Find("sm_a_seconds").Series[0].Bounds);
            CollectionAssert.AreEqual(HistogramBuckets.Milliseconds(), s.Find("sm_b_ms").Series[0].Bounds);
            CollectionAssert.AreEqual(HistogramBuckets.Bytes(), s.Find("sm_c_bytes").Series[0].Bounds);
            CollectionAssert.AreEqual(HistogramBuckets.Milliseconds(), s.Find("sm_d").Series[0].Bounds, "no unit: milliseconds, the contract of IMetrics.Histogram");
        }

        [Test]
        public void CustomBucketsAreSanitised_AndTheFirstRegistrationOfAFamilyDecides()
        {
            MetricsRegistry r = TelemetryTestKit.NewRegistry();
            r.Histogram("sm_x_ms", "", new[] { 10.0, double.NaN, 1.0, 10.0, double.PositiveInfinity, 5.0 }).Observe(3);
            r.Histogram("sm_x_ms{op=\"a\"}", "", new[] { 99.0 }).Observe(3);
            r.Histogram("sm_y_ms", "", new double[0]).Observe(3);
            r.Histogram("sm_z_ms", "", new[] { double.NaN }).Observe(3);
            MetricSnapshot s = r.Snapshot();
            foreach (SeriesSnapshot series in s.Find("sm_x_ms").Series)
                CollectionAssert.AreEqual(new[] { 1.0, 5.0, 10.0 }, series.Bounds);
            CollectionAssert.AreEqual(HistogramBuckets.Milliseconds(), s.Find("sm_y_ms").Series[0].Bounds);
            CollectionAssert.AreEqual(HistogramBuckets.Milliseconds(), s.Find("sm_z_ms").Series[0].Bounds);
            var many = new double[500];
            for (int i = 0; i < many.Length; i++)
                many[i] = i + 1;
            r.Histogram("sm_many_ms", "", many).Observe(3);
            Assert.AreEqual(HistogramBuckets.MaxBuckets, r.Snapshot().Find("sm_many_ms").Series[0].Bounds.Length);
        }

        [Test]
        public void HistogramLabelLeIsRefused_ItIsTheBucketLabel()
        {
            MetricsRegistry r = TelemetryTestKit.NewRegistry();
            r.Histogram("sm_le_ms{le=\"5\"}").Observe(1);
            Assert.IsNull(r.Snapshot().Find("sm_le_ms"));
            Assert.GreaterOrEqual(r.RejectedNames, 1);
            r.Gauge("sm_le_g{le=\"5\"}").Set(1); // fine for a gauge
            Assert.IsNotNull(r.Snapshot().Find("sm_le_g"));
        }

        [Test]
        public void HelpIsKeptFromTheFirstNonEmptyRegistration_AndCleaned()
        {
            MetricsRegistry r = TelemetryTestKit.NewRegistry();
            r.Counter("sm_h_total", "").Inc();
            r.Counter("sm_h_total{a=\"1\"}", "First help\nwith newline").Inc();
            r.Counter("sm_h_total{a=\"2\"}", "Second help").Inc();
            Assert.AreEqual("First help with newline", r.Snapshot().Find("sm_h_total").Help);
        }

        [Test]
        public void TheRegistryIsJustAnotherIMetrics_AndNullMetricsStaysACompatibleDefault()
        {
            foreach (IMetrics m in new IMetrics[] { new MetricsRegistry(), NullMetrics.Instance })
            {
                m.Counter("sm_both_total{op=\"x\"}", "h").Inc(2);
                m.Gauge("sm_both_g").Set(1);
                m.Histogram("sm_both_ms").Observe(1);
            }
            Assert.Pass();
        }

        [Test]
        public void SnapshotsCarryTheClocksTheyWereGiven()
        {
            long now = 10_000;
            MetricsRegistry r = TelemetryTestKit.NewRegistry(o => o.ClockMs = () => Interlocked.Read(ref now));
            r.Counter("sm_t_total").Inc();
            Interlocked.Add(ref now, 2500);
            MetricSnapshot s = r.Snapshot();
            Assert.AreEqual(12_500, s.TakenAtMs);
            Assert.AreEqual(2500, s.UptimeMs);
            Assert.AreEqual(1_700_000_000_000L, s.UnixTimeMs);
        }

        [Test]
        public void TheRegistrysOwnMetricsAreInEverySnapshot()
        {
            MetricsRegistry r = TelemetryTestKit.NewRegistry();
            r.Counter("sm_x_total").Inc();
            MetricSnapshot s = r.Snapshot();
            foreach (string name in new[]
            {
                "sm_metric_name_rejected_total", "sm_metric_label_rejected_total", "sm_metric_series_overflow_total", "sm_metric_family_overflow_total",
                "sm_metric_invalid_value_total", "sm_metric_families", "sm_metric_series",
            })
                Assert.IsNotNull(s.Find(name), name);
            Assert.AreEqual(8, s.ValueOf("sm_metric_families"));
            Assert.AreEqual(8, s.ValueOf("sm_metric_series"));
        }

        [Test]
        public void RandomOperationsAgreeWithASimpleModel_IncludingTheLimits()
        {
            const int Cap = 6;
            var rnd = new Random(20260926);
            MetricsRegistry r = TelemetryTestKit.NewRegistry(o =>
            {
                o.MaxSeriesPerFamily = Cap;
                o.MaxFamilies = 100;
                o.MaxTotalSeries = 10_000;
                o.MaxCachedNames = 40; // smaller than the number of distinct names used: the cache is exercised both ways
            });
            double[] bounds = { 1, 10, 100 };
            string[] counters = { "sm_m1_total", "sm_m2_total", "sm_m3_total", "sm_m4_total" };
            string[] gauges = { "sm_m1_g", "sm_m2_g", "sm_m3_g" };
            string[] hists = { "sm_m1_ms", "sm_m2_ms" };
            // every family is created with its proper type first, so that a later wrong-type call is the clash and not the creator
            foreach (string f in counters) r.Counter(f).Inc(0);
            foreach (string f in gauges) r.Gauge(f).Set(0);
            foreach (string f in hists) r.Histogram(f, "", bounds).Observe(0);
            // the model: per family, the canonical keys that own a series (in order of arrival) and the values
            var keysOf = new Dictionary<string, List<string>>();
            var value = new Dictionary<string, double>();
            var hCount = new Dictionary<string, long[]>();
            var hSum = new Dictionary<string, double>();
            foreach (string f in counters.Concat(gauges).Concat(hists))
                keysOf[f] = new List<string>();
            // the creation calls above made the unlabelled series (counters at 0, gauges at 0, histograms with one observation of 0)
            foreach (string f in counters.Concat(gauges)) { keysOf[f].Add(""); value[f + "|"] = 0; }
            foreach (string f in hists) { keysOf[f].Add(""); hCount[f + "|"] = new long[4] { 1, 0, 0, 0 }; hSum[f + "|"] = 0; }

            string[] labelKeys = { "op", "rpc", "result", "account" }; // account is an identifier: dropped
            string[] labelValues = { "a", "b", "c", "d", "e", "x y", "q\"q" };
            long identifiersDropped = 0;
            for (int n = 0; n < 20_000; n++)
            {
                int kind = rnd.Next(3);
                string[] pool = kind == 0 ? counters : kind == 1 ? gauges : hists;
                string family = pool[rnd.Next(pool.Length)];
                // 10%: use the family as another type
                bool clash = rnd.Next(10) == 0;
                int usedKind = clash ? (kind + 1 + rnd.Next(2)) % 3 : kind;
                // a random label set in a random order with random spacing
                var chosen = new List<KeyValuePair<string, string>>();
                foreach (string k in labelKeys.OrderBy(_ => rnd.Next()))
                    if (rnd.Next(3) == 0)
                        chosen.Add(new KeyValuePair<string, string>(k, labelValues[rnd.Next(labelValues.Length)]));
                string raw = family + (chosen.Count == 0 && rnd.Next(2) == 0 ? "" : "{" + string.Join(rnd.Next(2) == 0 ? "," : ", ", chosen.Select(c => c.Key + "=\"" + c.Value.Replace("\"", "\\\"") + "\"")) + "}");
                if (raw.EndsWith("{}", StringComparison.Ordinal) && rnd.Next(2) == 0)
                    raw = raw.Substring(0, raw.Length - 2);
                identifiersDropped += chosen.Count(c => c.Key == "account");
                var kept = chosen.Where(c => c.Key != "account").OrderBy(c => c.Key, StringComparer.Ordinal).ToList();
                string canonical = string.Join("\u0001", kept.Select(c => c.Key + "=" + c.Value));
                double amount = rnd.Next(1, 5);
                switch (usedKind)
                {
                    case 0: r.Counter(raw).Inc(amount); break;
                    case 1: if (rnd.Next(2) == 0) r.Gauge(raw).Set(amount); else r.Gauge(raw).Add(amount); break;
                    default: r.Histogram(raw, "", bounds).Observe(amount * 7); break;
                }
                if (clash)
                    continue; // refused: the model changes nothing
                // the model: which series does this land on?
                List<string> keys = keysOf[family];
                string slot = keys.Contains(canonical) ? canonical : keys.Count < Cap ? canonical : "OVERFLOW";
                if (slot != "OVERFLOW" && !keys.Contains(slot))
                    keys.Add(slot);
                string id = family + "|" + slot;
                switch (usedKind)
                {
                    case 0:
                        value.TryGetValue(id, out double c0);
                        value[id] = c0 + amount;
                        break;
                    case 1:
                        value.TryGetValue(id, out double g0);
                        // the gauge: Set or Add was chosen inside the registry call above: re-derive from what the registry holds
                        value[id] = double.NaN;
                        break;
                    default:
                        if (!hCount.ContainsKey(id)) { hCount[id] = new long[4]; hSum[id] = 0; }
                        double v = amount * 7;
                        hCount[id][v <= 1 ? 0 : v <= 10 ? 1 : v <= 100 ? 2 : 3]++;
                        hSum[id] += v;
                        break;
                }
            }
            MetricSnapshot snap = r.Snapshot();
            foreach (string f in counters)
            {
                FamilySnapshot fam = snap.Find(f);
                Assert.LessOrEqual(fam.Series.Count, Cap + 1, f);
                foreach (SeriesSnapshot ser in fam.Series)
                {
                    bool overflow = ser.LabelValue("overflow") == "true";
                    string key = overflow ? "OVERFLOW" : string.Join("\u0001", ser.Labels.Select(l => l.Key + "=" + l.Value));
                    Assert.IsTrue(overflow || keysOf[f].Contains(key), f + ": a series the model does not know: " + key);
                    value.TryGetValue(f + "|" + key, out double expected);
                    Assert.AreEqual(expected, ser.Value, 1e-9, f + " " + key);
                }
                Assert.AreEqual(value.Where(kv => kv.Key.StartsWith(f + "|", StringComparison.Ordinal)).Sum(kv => kv.Value), fam.Series.Sum(x => x.Value), 1e-6, f + ": no increment is lost, wherever it was routed");
            }
            foreach (string f in hists)
            {
                FamilySnapshot fam = snap.Find(f);
                Assert.LessOrEqual(fam.Series.Count, Cap + 1, f);
                foreach (SeriesSnapshot ser in fam.Series)
                {
                    bool overflow = ser.LabelValue("overflow") == "true";
                    string key = overflow ? "OVERFLOW" : string.Join("\u0001", ser.Labels.Select(l => l.Key + "=" + l.Value));
                    Assert.IsTrue(hCount.ContainsKey(f + "|" + key), f + " " + key);
                    CollectionAssert.AreEqual(hCount[f + "|" + key], ser.BucketCounts, f + " " + key);
                    Assert.AreEqual(hSum[f + "|" + key], ser.Sum, 1e-6);
                }
            }
            foreach (string f in gauges)
                Assert.LessOrEqual(snap.Find(f).Series.Count, Cap + 1, f);
            Assert.AreEqual(identifiersDropped > 0 ? 1 : 0, r.RejectedLabels > 0 ? 1 : 0);
            // the identifier label was counted once per distinct NAME STRING (the refusal is cached), never per call
            Assert.LessOrEqual(r.RejectedLabels, identifiersDropped);
            Assert.Greater(r.RejectedNames, 0, "the wrong-type calls were refused");
            Assert.Greater(r.SeriesOverflows, 0, "the cap was reached");
            Assert.LessOrEqual(r.CachedNameCount, 40);
            foreach (FamilySnapshot fam in snap.Families)
                foreach (SeriesSnapshot ser in fam.Series)
                    foreach (var l in ser.Labels)
                        Assert.IsFalse(MetricNameParser.IsForbiddenLabelKey(l.Key), l.Key);
        }

        // ---- concurrency ----

        [Test]
        public void ManyThreadsOnOneCounterGaugeAndHistogramLoseNothing()
        {
            MetricsRegistry r = TelemetryTestKit.NewRegistry();
            const int Threads = 16;
            const int PerThread = 100_000;
            ICounter c = r.Counter("sm_race_total");
            IGauge g = r.Gauge("sm_race_g");
            IHistogram h = r.Histogram("sm_race_ms", "", new[] { 10.0, 100.0 });
            var start = new ManualResetEventSlim(false);
            var errors = new List<Exception>();
            var threads = new List<Thread>();
            for (int t = 0; t < Threads; t++)
            {
                int id = t;
                var th = new Thread(() =>
                {
                    try
                    {
                        start.Wait();
                        for (int i = 0; i < PerThread; i++)
                        {
                            c.Inc();
                            g.Add(1);
                            h.Observe(i % 3 == 0 ? 5 : i % 3 == 1 ? 50 : 500);
                            // the same series fetched by name from many threads at once
                            if (i % 1000 == 0)
                                r.Counter("sm_race_total").Inc(0.5);
                        }
                    }
                    catch (Exception e)
                    {
                        lock (errors)
                            errors.Add(e);
                    }
                });
                threads.Add(th);
                th.Start();
            }
            start.Set();
            foreach (Thread th in threads)
                Assert.IsTrue(th.Join(60_000));
            Assert.IsEmpty(errors);
            long total = (long)Threads * PerThread;
            Assert.AreEqual(total + Threads * (PerThread / 1000) * 0.5, TelemetryTestKit.Value(r, "sm_race_total"), 1e-6);
            Assert.AreEqual(total, TelemetryTestKit.Value(r, "sm_race_g"));
            SeriesSnapshot s = TelemetryTestKit.OnlySeries(r, "sm_race_ms");
            Assert.AreEqual(total, s.Count);
            long perBucket = total / 3;
            Assert.LessOrEqual(Math.Abs(s.BucketCounts[0] - perBucket), Threads, "i % 3 == 0 buckets");
            double expectedSum = 0;
            for (int i = 0; i < PerThread; i++)
                expectedSum += i % 3 == 0 ? 5 : i % 3 == 1 ? 50 : 500;
            Assert.AreEqual(expectedSum * Threads, s.Sum, 1e-3, "the sum of the observations is exact");
        }

        [Test]
        public void ConcurrentRegistrationOfTheSameNamesGivesOneSeriesEach()
        {
            MetricsRegistry r = TelemetryTestKit.NewRegistry();
            const int Threads = 12;
            var start = new ManualResetEventSlim(false);
            var handles = new ICounter[Threads][];
            var threads = new List<Thread>();
            for (int t = 0; t < Threads; t++)
            {
                int id = t;
                handles[id] = new ICounter[200];
                var th = new Thread(() =>
                {
                    start.Wait();
                    for (int i = 0; i < 200; i++)
                    {
                        handles[id][i] = r.Counter("sm_reg_total{op=\"o" + i + "\"}", "h");
                        handles[id][i].Inc();
                    }
                });
                threads.Add(th);
                th.Start();
            }
            start.Set();
            foreach (Thread th in threads)
                Assert.IsTrue(th.Join(30_000));
            Assert.AreEqual(200, r.Snapshot().Find("sm_reg_total").Series.Count);
            for (int i = 0; i < 200; i++)
            {
                for (int t = 1; t < Threads; t++)
                    Assert.AreSame(handles[0][i], handles[t][i]);
                Assert.AreEqual(Threads, TelemetryTestKit.Value(r, "sm_reg_total", "op", "o" + i));
            }
        }

        [Test]
        public void SnapshotsTakenWhileWritersRunAreAlwaysValid_AndNeverGoBackwards()
        {
            MetricsRegistry r = TelemetryTestKit.NewRegistry(o => o.MaxSeriesPerFamily = 300);
            var stop = new ManualResetEventSlim(false);
            var errors = new List<Exception>();
            var writers = new List<Thread>();
            for (int t = 0; t < 6; t++)
            {
                int id = t;
                var th = new Thread(() =>
                {
                    var rnd = new Random(id);
                    try
                    {
                        while (!stop.IsSet)
                        {
                            r.Counter("sm_w_total{rpc=\"r" + rnd.Next(500) + "\"}").Inc();
                            r.Histogram("sm_w_ms{op=\"o" + rnd.Next(50) + "\"}").Observe(rnd.Next(1000));
                            r.Gauge("sm_w_g").Set(rnd.Next());
                        }
                    }
                    catch (Exception e)
                    {
                        lock (errors)
                            errors.Add(e);
                    }
                });
                writers.Add(th);
                th.Start();
            }
            double last = 0;
            for (int i = 0; i < 200; i++)
            {
                MetricSnapshot s = r.Snapshot();
                double total = s.Find("sm_w_total") == null ? 0 : s.Find("sm_w_total").Series.Sum(x => x.Value);
                Assert.GreaterOrEqual(total, last, "a counter never goes back between snapshots");
                last = total;
                string text = PrometheusFormatter.Format(s);
                StringAssert.EndsWith("\n", text);
                foreach (FamilySnapshot f in s.Families.Where(x => x.Kind == MetricKind.Histogram))
                    foreach (SeriesSnapshot series in f.Series)
                        Assert.AreEqual(series.BucketCounts.Sum(), series.Count);
                Thread.Sleep(2);
            }
            stop.Set();
            foreach (Thread th in writers)
                Assert.IsTrue(th.Join(10_000));
            Assert.IsEmpty(errors);
        }

        [Test]
        public void ManyThreadsInventingLabelValuesStayInsideTheLimits()
        {
            MetricsRegistry r = TelemetryTestKit.NewRegistry(o => o.MaxSeriesPerFamily = 100);
            var start = new ManualResetEventSlim(false);
            var threads = new List<Thread>();
            for (int t = 0; t < 8; t++)
            {
                int id = t;
                var th = new Thread(() =>
                {
                    start.Wait();
                    for (int i = 0; i < 20_000; i++)
                        r.Counter("sm_inv_total{rpc=\"t" + id + "_" + i + "\"}").Inc();
                });
                threads.Add(th);
                th.Start();
            }
            start.Set();
            foreach (Thread th in threads)
                Assert.IsTrue(th.Join(60_000));
            FamilySnapshot f = r.Snapshot().Find("sm_inv_total");
            Assert.AreEqual(101, f.Series.Count);
            Assert.AreEqual(8 * 20_000, f.Series.Sum(s => s.Value), "every increment is somewhere");
        }

        // ---- the hot path ----

        [Test]
        public void TheHotPathAllocatesNothingOnceTheSeriesExist()
        {
            MetricsRegistry r = TelemetryTestKit.NewRegistry();
            ICounter c = r.Counter("sm_hot_total{op=\"save\",result=\"ok\"}", "h");
            IGauge g = r.Gauge("sm_hot_g");
            IHistogram h = r.Histogram("sm_hot_ms");
            // warm up: JIT, the first creations
            for (int i = 0; i < 20_000; i++)
            {
                r.Counter("sm_hot_total{op=\"save\",result=\"ok\"}", "h").Inc();
                c.Inc();
                g.Set(i);
                g.Add(1);
                h.Observe(i % 1000);
            }
            long overhead = TelemetryTestKit.MeasurementOverhead();
            long before = TelemetryTestKit.Allocated();
            for (int i = 0; i < 1_000_000; i++)
            {
                c.Inc();
                c.Inc(2);
                g.Set(i);
                g.Add(0.5);
                h.Observe(i % 1000);
                r.Counter("sm_hot_total{op=\"save\",result=\"ok\"}", "h").Inc(); // a repeated lookup by the same string
                r.Gauge("sm_hot_g").Add(1);
                r.Histogram("sm_hot_ms").Observe(3);
            }
            long used = TelemetryTestKit.Allocated() - before - overhead;
            if (TelemetryTestKit.PreciseAllocations)
                Assert.LessOrEqual(used, 512, "bytes allocated by 8 million hot-path calls (per-thread counter of the runtime)");
            else
                Assert.Less(used, 8L * 1024 * 1024, "coarse measure (process-wide heap size): 8 million calls");
        }

        [Test]
        public void TheHotPathIsFast_ARoughMeasurementPrintedForTheReport()
        {
            MetricsRegistry r = TelemetryTestKit.NewRegistry();
            ICounter c = r.Counter("sm_speed_total");
            IHistogram h = r.Histogram("sm_speed_ms");
            const int N = 5_000_000;
            for (int i = 0; i < 100_000; i++)
            {
                c.Inc();
                h.Observe(i % 777);
            }
            var sw = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < N; i++)
                c.Inc();
            double counterNs = sw.Elapsed.TotalMilliseconds * 1e6 / N;
            sw.Restart();
            for (int i = 0; i < N; i++)
                h.Observe(i % 777);
            double histNs = sw.Elapsed.TotalMilliseconds * 1e6 / N;
            sw.Restart();
            for (int i = 0; i < N; i++)
                r.Counter("sm_speed_total").Inc();
            double lookupNs = sw.Elapsed.TotalMilliseconds * 1e6 / N;
            TestContext.Out.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "MEASURED (4-core shared container, .NET 8 JIT, single thread): Counter.Inc {0:F1} ns, Histogram.Observe {1:F1} ns, Counter(name).Inc with a repeated name {2:F1} ns",
                counterNs, histNs, lookupNs));
            Assert.Less(counterNs, 1000, "a sanity bound only (a shared, busy machine)");
            Assert.Less(histNs, 1000);
            Assert.Less(lookupNs, 2000);
        }

        private sealed class ListSink : ILogSink
        {
            public readonly List<string> Lines = new List<string>();

            public void Write(LogLevel level, string category, string message, IReadOnlyList<KeyValuePair<string, string>> fields)
            {
                lock (Lines)
                    Lines.Add(level + " " + category + " " + message + " " + string.Join(" ", fields.Select(f => f.Key + "=" + f.Value)));
            }
        }
    }

    /// <summary>The name parser on its own: fixed examples and fuzzing.</summary>
    public class TelemetryNameParserTests
    {
        [Test]
        public void ParsesTheFamilyAndSortsTheLabels()
        {
            Assert.IsTrue(MetricNameParser.TryParse("sm_db_requests_total{result=\"ok\",op=\"save\"}", out ParsedMetricName p, out MetricNameError e));
            Assert.AreEqual(MetricNameError.None, e);
            Assert.AreEqual("sm_db_requests_total", p.Family);
            Assert.AreEqual(2, p.Labels.Length);
            Assert.AreEqual("op", p.Labels[0].Key);
            Assert.AreEqual("save", p.Labels[0].Value);
            Assert.AreEqual("result", p.Labels[1].Key);
            Assert.AreEqual(0, p.RejectedLabelKeys);
            Assert.IsTrue(MetricNameParser.TryParse("sm_db_requests_total{op=\"save\",result=\"ok\"}", out ParsedMetricName q, out e));
            Assert.AreEqual(p.SeriesKey, q.SeriesKey);
            Assert.IsTrue(MetricNameParser.TryParse("sm_plain", out ParsedMetricName plain, out e));
            Assert.AreEqual(0, plain.Labels.Length);
            Assert.AreEqual("", plain.SeriesKey);
            Assert.IsTrue(MetricNameParser.TryParse("sm_empty{}", out ParsedMetricName empty, out e));
            Assert.AreEqual(0, empty.Labels.Length);
        }

        [Test]
        public void EscapesInsideAValueAreUndone_AndAnUnknownEscapeIsKeptLiterally()
        {
            Assert.IsTrue(MetricNameParser.TryParse("sm_x{a=\"1\\\\2\\\"3\\n4\\t5\"}", out ParsedMetricName p, out _));
            Assert.AreEqual("1\\2\"3\n4\\t5", p.Labels[0].Value);
            Assert.AreEqual("1\\\\2\\\"3\\n4\\\\t5", MetricNameParser.EscapeLabelValue(p.Labels[0].Value));
        }

        [Test]
        public void AValueMayContainBracesCommasAndEqualsSigns()
        {
            Assert.IsTrue(MetricNameParser.TryParse("sm_x{a=\"{b=\\\"c\\\"},d=e\",f=\"g\"}", out ParsedMetricName p, out _));
            Assert.AreEqual("{b=\"c\"},d=e", p.LabelValue("a"));
            Assert.AreEqual("g", p.LabelValue("f"));
        }

        [Test]
        public void TheLabelCountIsCappedAfterDroppingIdentifiers()
        {
            string ok = "sm_x{" + string.Join(",", Enumerable.Range(0, MetricNameParser.MaxLabels).Select(i => "k" + i + "=\"v\"")) + "}";
            Assert.IsTrue(MetricNameParser.TryParse(ok, out _, out _));
            string tooMany = "sm_x{" + string.Join(",", Enumerable.Range(0, MetricNameParser.MaxLabels + 1).Select(i => "k" + i + "=\"v\"")) + "}";
            Assert.IsFalse(MetricNameParser.TryParse(tooMany, out _, out MetricNameError e));
            Assert.AreEqual(MetricNameError.TooManyLabels, e);
            // identifiers do not count against the limit: they are dropped before it is checked
            string withIds = "sm_x{" + string.Join(",", Enumerable.Range(0, MetricNameParser.MaxLabels).Select(i => "k" + i + "=\"v\"")) + ",account=\"a\",ip=\"b\"}";
            Assert.IsTrue(MetricNameParser.TryParse(withIds, out ParsedMetricName p, out _));
            Assert.AreEqual(MetricNameParser.MaxLabels, p.Labels.Length);
            Assert.AreEqual(2, p.RejectedLabelKeys);
        }

        [Test]
        public void FuzzedNamesNeverThrow_AndEverythingAcceptedIsClean()
        {
            var rnd = new Random(20260901);
            string alphabet = "{}\",=\\ \n\t\r_:-.abcXYZ019sm_op rpc account id ip" + (char)0 + (char)27 + (char)0x202e + (char)0xD800 + (char)0xDC00 + (char)0xe9;
            var seeds = new[]
            {
                "sm_db_requests_total{op=\"save\",result=\"ok\"}", "sm_x{a=\"1\"}", "sm_plain_total", "sm_h_ms{rpc=\"a b\",account=\"bob\"}",
            };
            int accepted = 0;
            for (int n = 0; n < 60_000; n++)
            {
                string s;
                if (n % 2 == 0)
                {
                    var chars = new char[rnd.Next(0, 90)];
                    for (int i = 0; i < chars.Length; i++)
                        chars[i] = alphabet[rnd.Next(alphabet.Length)];
                    s = new string(chars);
                }
                else
                {
                    // a mutation of something valid
                    var sb = new System.Text.StringBuilder(seeds[rnd.Next(seeds.Length)]);
                    for (int m = rnd.Next(1, 4); m > 0 && sb.Length > 0; m--)
                    {
                        int pos = rnd.Next(sb.Length);
                        switch (rnd.Next(3))
                        {
                            case 0: sb.Remove(pos, 1); break;
                            case 1: sb.Insert(pos, alphabet[rnd.Next(alphabet.Length)]); break;
                            default: sb[pos] = alphabet[rnd.Next(alphabet.Length)]; break;
                        }
                    }
                    s = sb.ToString();
                }
                bool ok = false;
                ParsedMetricName p = null;
                Assert.DoesNotThrow(() => ok = MetricNameParser.TryParse(s, out p, out _), s);
                if (!ok)
                {
                    Assert.IsNull(p);
                    continue;
                }
                accepted++;
                Assert.IsTrue(MetricNameParser.IsValidFamilyName(p.Family), s);
                Assert.LessOrEqual(p.Labels.Length, MetricNameParser.MaxLabels);
                for (int i = 0; i < p.Labels.Length; i++)
                {
                    Assert.IsTrue(MetricNameParser.IsValidLabelKey(p.Labels[i].Key), s);
                    Assert.IsFalse(MetricNameParser.IsForbiddenLabelKey(p.Labels[i].Key), s);
                    Assert.LessOrEqual(p.Labels[i].Value.Length, MetricNameParser.MaxLabelValueChars);
                    foreach (char c in p.Labels[i].Value)
                        Assert.IsTrue(c == '\n' || !(c < 0x20 || c == 0x7f || (c >= 0x80 && c < 0xa0) || (c >= 0x202a && c <= 0x202e)), "control character survived in " + s);
                    if (i > 0)
                        Assert.Less(string.CompareOrdinal(p.Labels[i - 1].Key, p.Labels[i].Key), 0, "sorted and unique: " + s);
                }
            }
            Assert.Greater(accepted, 1000, "the fuzzer must also reach the accepting paths");
        }

        [Test]
        public void FuzzedNamesThroughTheRegistryNeverThrow_AndStayBounded()
        {
            MetricsRegistry r = TelemetryTestKit.NewRegistry(o =>
            {
                o.MaxFamilies = 64;
                o.MaxSeriesPerFamily = 50;
                o.MaxCachedNames = 500;
            });
            var rnd = new Random(77);
            string alphabet = "{}\",=\\ \n_abcdefgxyz0123456789sm_";
            for (int n = 0; n < 100_000; n++)
            {
                var chars = new char[rnd.Next(0, 60)];
                for (int i = 0; i < chars.Length; i++)
                    chars[i] = alphabet[rnd.Next(alphabet.Length)];
                string s = (n % 3 == 0 ? "sm_f" + rnd.Next(100) + "{k=\"" : n % 3 == 1 ? "sm_g{k=\"" : "") + new string(chars) + (n % 3 == 2 ? "" : "\"}");
                Assert.DoesNotThrow(() =>
                {
                    r.Counter(s).Inc();
                    r.Gauge(s).Set(1);
                    r.Histogram(s).Observe(1);
                }, s);
            }
            Assert.LessOrEqual(r.FamilyCount, 64);
            Assert.LessOrEqual(r.CachedNameCount, 500);
            foreach (FamilySnapshot f in r.Snapshot().Families)
                Assert.LessOrEqual(f.Series.Count, 51, f.Name);
        }
    }
}
#endif
