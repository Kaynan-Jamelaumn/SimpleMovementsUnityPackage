#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using GameNet.Diagnostics;
using GameNet.Telemetry;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>The SLO file: the hand-written parser (errors with places, strictness, fuzzing) and the model.</summary>
    public class TelemetrySloFileTests
    {
        private const string Full = @"{
  ""version"": 1,
  ""name"": ""prod"",
  ""basis"": ""measured on 4 vCPU"",
  ""targets"": [
    {
      ""id"": ""login_p99"",
      ""metric"": ""sm_login_seconds"",
      ""labels"": { ""result"": ""ok"" },
      ""statistic"": ""p99"",
      ""comparison"": ""<="",
      ""threshold"": 2.5,
      ""window"": ""5m"",
      ""severity"": ""page"",
      ""aggregate"": ""sum"",
      ""missing"": ""fail"",
      ""description"": ""logins are quick""
    },
    { ""id"": ""age"", ""metric"": ""sm_save_oldest_pending_seconds"", ""statistic"": ""value"", ""comparison"": ""lt"", ""threshold"": 90 }
  ]
}";

        [Test]
        public void ParsesAFullFile()
        {
            SloFile f = SloFile.Parse(Full);
            Assert.AreEqual(1, f.Version);
            Assert.AreEqual("prod", f.Name);
            Assert.AreEqual("measured on 4 vCPU", f.Basis);
            Assert.AreEqual(2, f.Targets.Count);
            SloTarget t = f.Targets[0];
            Assert.AreEqual("login_p99", t.Id);
            Assert.AreEqual("sm_login_seconds", t.Metric);
            Assert.AreEqual(1, t.Labels.Count);
            Assert.AreEqual("result", t.Labels[0].Key);
            Assert.AreEqual("ok", t.Labels[0].Value);
            Assert.AreEqual(SloStatistic.Quantile, t.Statistic);
            Assert.AreEqual(99, t.Percentile);
            Assert.AreEqual(SloComparison.LessOrEqual, t.Comparison);
            Assert.AreEqual(2.5, t.Threshold);
            Assert.AreEqual(300_000, t.WindowMs);
            Assert.AreEqual(SloSeverity.Page, t.Severity);
            Assert.AreEqual(SloAggregate.Sum, t.Aggregate);
            Assert.IsTrue(t.MissingFails);
            Assert.AreEqual("logins are quick", t.Description);
            Assert.AreSame(t, f.Find("login_p99"));
            Assert.IsNull(f.Find("nope"));
        }

        [Test]
        public void DefaultsApplyToWhatIsLeftOut()
        {
            SloTarget t = SloFile.Parse(Full).Targets[1];
            Assert.AreEqual(SloComparison.Less, t.Comparison, "the word form");
            Assert.AreEqual(0, t.WindowMs, "no window: since the process started");
            Assert.AreEqual(SloSeverity.Ticket, t.Severity);
            Assert.AreEqual(SloAggregate.Auto, t.Aggregate);
            Assert.IsFalse(t.MissingFails);
            Assert.AreEqual("", t.Description);
            Assert.AreEqual(0, t.Labels.Count);
        }

        [TestCase("<", SloComparison.Less)]
        [TestCase("lt", SloComparison.Less)]
        [TestCase("<=", SloComparison.LessOrEqual)]
        [TestCase("le", SloComparison.LessOrEqual)]
        [TestCase(">", SloComparison.Greater)]
        [TestCase("gt", SloComparison.Greater)]
        [TestCase(">=", SloComparison.GreaterOrEqual)]
        [TestCase("ge", SloComparison.GreaterOrEqual)]
        [TestCase("==", SloComparison.Equal)]
        [TestCase("eq", SloComparison.Equal)]
        [TestCase("!=", SloComparison.NotEqual)]
        [TestCase("ne", SloComparison.NotEqual)]
        public void ComparisonsHaveSymbolsAndWords(string text, SloComparison expected)
        {
            SloFile f = SloFile.Parse(Target("\"comparison\":\"" + text + "\""));
            Assert.AreEqual(expected, f.Targets[0].Comparison);
        }

        [TestCase("value", SloStatistic.Value, 0.0)]
        [TestCase("rate", SloStatistic.Rate, 0.0)]
        [TestCase("increase", SloStatistic.Increase, 0.0)]
        [TestCase("p50", SloStatistic.Quantile, 50.0)]
        [TestCase("p95", SloStatistic.Quantile, 95.0)]
        [TestCase("p99", SloStatistic.Quantile, 99.0)]
        [TestCase("p99.9", SloStatistic.Quantile, 99.9)]
        [TestCase("p0.5", SloStatistic.Quantile, 0.5)]
        public void Statistics(string text, SloStatistic expected, double percentile)
        {
            SloTarget t = SloFile.Parse(Target("\"statistic\":\"" + text + "\"")).Targets[0];
            Assert.AreEqual(expected, t.Statistic);
            Assert.AreEqual(percentile, t.Percentile);
            Assert.AreEqual(text, t.StatisticText);
        }

        [TestCase("p0")]
        [TestCase("p100")]
        [TestCase("p")]
        [TestCase("pp")]
        [TestCase("p99.")]
        [TestCase("p.5")]
        [TestCase("P99")]
        [TestCase("max")]
        [TestCase("p1e2")]
        [TestCase("p-1")]
        [TestCase("p9.9.9")]
        [TestCase("p99.99999999")]
        [TestCase("avg")]
        [TestCase("")]
        public void BadStatisticsAreRefused(string text)
        {
            Assert.IsFalse(SloFile.TryParse(Target("\"statistic\":\"" + text + "\""), out _, out IReadOnlyList<SloIssue> issues));
            StringAssert.Contains("statistic", issues[0].Message);
        }

        [TestCase("\"30s\"", 30_000)]
        [TestCase("\"5m\"", 300_000)]
        [TestCase("\"1h\"", 3_600_000)]
        [TestCase("\"1d\"", 86_400_000)]
        [TestCase("\"7d\"", 604_800_000)]
        [TestCase("\"1500ms\"", 1500)]
        [TestCase("\"0s\"", 0)]
        [TestCase("90", 90_000)]
        [TestCase("0", 0)]
        [TestCase("1.5", 1500)]
        public void Windows(string json, long expectedMs)
        {
            Assert.AreEqual(expectedMs, SloFile.Parse(Target("\"window\":" + json)).Targets[0].WindowMs);
        }

        [TestCase("\"500ms\"")]
        [TestCase("\"8d\"")]
        [TestCase("\"-5m\"")]
        [TestCase("-5")]
        [TestCase("\"abc\"")]
        [TestCase("\"5\"")]
        [TestCase("\"5 m\"")]
        [TestCase("\"m5\"")]
        [TestCase("\"\"")]
        [TestCase("1000000000")]
        [TestCase("\"99999999999d\"")]
        [TestCase("true")]
        [TestCase("null")]
        [TestCase("[1]")]
        public void BadWindowsAreRefused(string json)
        {
            Assert.IsFalse(SloFile.TryParse(Target("\"window\":" + json), out _, out IReadOnlyList<SloIssue> issues));
            StringAssert.Contains("window", issues[0].Message);
        }

        [Test]
        public void EveryProblemIsCollected_WithItsLineAndColumn()
        {
            string text = "{\n" +                                                          // 1
                          "  \"version\": 2,\n" +                                         // 2
                          "  \"targets\": [\n" +                                          // 3
                          "    {\"id\": \"a\", \"metric\": \"sm_x\", \"statistic\": \"p99\", \"comparison\": \"<=\", \"threshold\": 1, \"treshold\": 2},\n" + // 4
                          "    {\"id\": \"b\", \"metric\": \"not a metric\", \"statistic\": \"median\", \"comparison\": \"=>\", \"threshold\": \"1\"},\n" +   // 5
                          "    {\"id\": \"a\", \"metric\": \"sm_y\", \"statistic\": \"rate\", \"comparison\": \"<\", \"threshold\": 1, \"labels\": {\"account\": \"x\"}},\n" + // 6
                          "    {\"metric\": \"sm_z\"},\n" +                                 // 7
                          "    5\n" +                                                       // 8
                          "  ]\n" +                                                         // 9
                          "}";
            Assert.IsFalse(SloFile.TryParse(text, out SloFile f, out IReadOnlyList<SloIssue> issues));
            Assert.IsNull(f);
            var byLine = issues.Select(i => i.Line + ":" + i.Message).ToList();
            Assert.IsTrue(issues.Any(i => i.Line == 2 && i.Message.Contains("version")), string.Join("\n", byLine));
            Assert.IsTrue(issues.Any(i => i.Line == 4 && i.Message.Contains("Unknown field 'treshold'")), string.Join("\n", byLine));
            Assert.IsTrue(issues.Any(i => i.Line == 5 && i.Message.Contains("'metric'")), string.Join("\n", byLine));
            Assert.IsTrue(issues.Any(i => i.Line == 5 && i.Message.Contains("'statistic'")), string.Join("\n", byLine));
            Assert.IsTrue(issues.Any(i => i.Line == 5 && i.Message.Contains("'comparison'")), string.Join("\n", byLine));
            Assert.IsTrue(issues.Any(i => i.Line == 5 && i.Message.Contains("'threshold'")), string.Join("\n", byLine));
            Assert.IsTrue(issues.Any(i => i.Line == 6 && i.Message.Contains("names an identifier")), string.Join("\n", byLine));
            Assert.IsTrue(issues.Any(i => i.Line == 7 && i.Message.Contains("needs an 'id'")), string.Join("\n", byLine));
            Assert.IsTrue(issues.Any(i => i.Line == 8 && i.Message.Contains("must be an object")), string.Join("\n", byLine));
            Assert.Greater(issues.Count, 8);
            var e = Assert.Throws<SloFormatException>(() => SloFile.Parse(text));
            Assert.AreEqual(issues.Count, e.Issues.Count);
            StringAssert.Contains("problem(s)", e.Message);
            StringAssert.Contains("line 4", e.Issues[1].ToString());
        }

        [Test]
        public void ADuplicateIdIsAnError()
        {
            string t = "{\"id\":\"a\",\"metric\":\"sm_x\",\"statistic\":\"value\",\"comparison\":\"<\",\"threshold\":1}";
            Assert.IsFalse(SloFile.TryParse("{\"targets\":[" + t + "," + t + "]}", out _, out IReadOnlyList<SloIssue> issues));
            StringAssert.Contains("Duplicate target id 'a'", issues.Single().Message);
        }

        [Test]
        public void SyntaxErrorsPointAtTheirPlace()
        {
            Assert.IsFalse(SloFile.TryParse("{\n  \"targets\": [\n    {\"id\": \"a\",}\n  ]\n}", out _, out IReadOnlyList<SloIssue> issues));
            Assert.AreEqual(1, issues.Count);
            Assert.AreEqual(3, issues[0].Line);
            Assert.IsFalse(SloFile.TryParse("[]", out _, out issues));
            StringAssert.Contains("object", issues.Single().Message);
            Assert.IsFalse(SloFile.TryParse("{}", out _, out issues));
            Assert.IsTrue(issues.Any(i => i.Message.Contains("'targets' is missing")));
            Assert.IsFalse(SloFile.TryParse("{\"targets\":[]}", out _, out issues));
            Assert.IsFalse(SloFile.TryParse("{\"targets\":{}}", out _, out issues));
            Assert.IsFalse(SloFile.TryParse(null, out _, out issues));
            Assert.IsFalse(SloFile.TryParse("", out _, out issues));
        }

        [Test]
        public void TooManyTargetsAreRefused()
        {
            var sb = new StringBuilder("{\"targets\":[");
            for (int i = 0; i <= SloFile.MaxTargets; i++)
            {
                if (i > 0)
                    sb.Append(',');
                sb.Append("{\"id\":\"t" + i + "\",\"metric\":\"sm_x\",\"statistic\":\"value\",\"comparison\":\"<\",\"threshold\":1}");
            }
            sb.Append("]}");
            Assert.IsFalse(SloFile.TryParse(sb.ToString(), out _, out IReadOnlyList<SloIssue> issues));
            StringAssert.Contains("More than", issues[0].Message);
        }

        [TestCase("\"id\":\"Upper\"")]
        [TestCase("\"id\":\"has space\"")]
        [TestCase("\"id\":\"1a\"")]
        [TestCase("\"id\":\"\"")]
        [TestCase("\"id\":5")]
        [TestCase("\"metric\":\"1bad\"")]
        [TestCase("\"metric\":5")]
        [TestCase("\"labels\":[]")]
        [TestCase("\"labels\":{\"ip\":\"1\"}")]
        [TestCase("\"labels\":{\"a b\":\"1\"}")]
        [TestCase("\"labels\":{\"a\":5}")]
        [TestCase("\"severity\":\"urgent\"")]
        [TestCase("\"aggregate\":\"median\"")]
        [TestCase("\"missing\":\"maybe\"")]
        [TestCase("\"description\":5")]
        [TestCase("\"threshold\":null")]
        [TestCase("\"threshold\":\"5\"")]
        [TestCase("\"comparison\":5")]
        public void BadFieldValuesAreRefused(string field)
        {
            // the field is added last: JSON forbids duplicate names, so build the target without that field
            string name = field.Substring(1, field.IndexOf('"', 1) - 1);
            string text = Target(field, name);
            Assert.IsFalse(SloFile.TryParse(text, out _, out IReadOnlyList<SloIssue> issues), field);
            Assert.GreaterOrEqual(issues.Count, 1);
            Assert.Greater(issues[0].Line, 0);
        }

        private static string Target(string field, string replacing = null)
        {
            string name = replacing;
            if (name == null)
                name = field.Substring(1, field.IndexOf('"', 1) - 1);
            var parts = new List<string>
            {
                "\"id\":\"a\"", "\"metric\":\"sm_x\"", "\"statistic\":\"value\"", "\"comparison\":\"<\"", "\"threshold\":1",
            };
            parts.RemoveAll(p => p.StartsWith("\"" + name + "\"", StringComparison.Ordinal));
            parts.Add(field);
            return "{\"targets\":[{" + string.Join(",", parts) + "}]}";
        }

        [Test]
        public void WhatIsWrittenCanBeReadBack()
        {
            foreach (SloFile original in new[] { SloFile.Default, SloFile.Parse(Full) })
            {
                string json = original.ToJson();
                SloFile again = SloFile.Parse(json);
                Assert.AreEqual(json, again.ToJson(), "canonical: writing what was read gives the same text");
                Assert.AreEqual(original.Targets.Count, again.Targets.Count);
                for (int i = 0; i < original.Targets.Count; i++)
                {
                    SloTarget a = original.Targets[i];
                    SloTarget b = again.Targets[i];
                    Assert.AreEqual(a.Id, b.Id);
                    Assert.AreEqual(a.Metric, b.Metric);
                    Assert.AreEqual(a.Statistic, b.Statistic);
                    Assert.AreEqual(a.Percentile, b.Percentile);
                    Assert.AreEqual(a.Comparison, b.Comparison);
                    Assert.AreEqual(a.Threshold, b.Threshold);
                    Assert.AreEqual(a.WindowMs, b.WindowMs);
                    Assert.AreEqual(a.Severity, b.Severity);
                    Assert.AreEqual(a.Aggregate, b.Aggregate);
                    Assert.AreEqual(a.MissingFails, b.MissingFails);
                    Assert.AreEqual(a.Description, b.Description);
                    CollectionAssert.AreEqual(a.Labels.ToArray(), b.Labels.ToArray());
                }
            }
        }

        [Test]
        public void TheDefaultFileCoversTheSixRequiredAreas_AndSaysItIsAPlaceholder()
        {
            SloFile d = SloFile.Default;
            StringAssert.Contains("PLACEHOLDER", d.Basis);
            SloTarget login = d.Find("login_latency_p99");
            Assert.AreEqual("sm_login_seconds", login.Metric);
            Assert.AreEqual(SloStatistic.Quantile, login.Statistic);
            Assert.AreEqual(99, login.Percentile);
            Assert.AreEqual("sm_hash_rejected_total", d.Find("hash_queue_rejections").Metric);
            Assert.AreEqual("sm_db_op_seconds", d.Find("db_op_latency_p99").Metric);
            SloTarget fenced = d.Find("fenced_writes_zero");
            Assert.AreEqual("sm_fenced_writes_total", fenced.Metric);
            Assert.AreEqual(SloComparison.Equal, fenced.Comparison);
            Assert.AreEqual(0, fenced.Threshold, "fenced writes must be zero");
            Assert.AreEqual(SloSeverity.Page, fenced.Severity);
            SloTarget age = d.Find("save_queue_age");
            Assert.AreEqual("sm_save_oldest_pending_seconds", age.Metric);
            Assert.AreEqual(90, age.Threshold, "three autosave periods of 30 s");
            Assert.AreEqual("sm_main_thread_blocked_ms", d.Find("main_thread_block_p99").Metric);
            Assert.IsNotNull(d.Find("main_thread_stall_rate"));
        }

        [Test]
        public void ValidateAgainstTheCatalogFindsTargetsThatCannotWork()
        {
            var f = new SloFile("x", "", new[]
            {
                new SloTarget("unknown", "sm_nothing_total", null, SloStatistic.Rate, 0, SloComparison.Less, 1, 0, SloSeverity.Info, SloAggregate.Auto, false, ""),
                new SloTarget("bad_label", "sm_db_op_seconds", new[] { new KeyValuePair<string, string>("node", "a") }, SloStatistic.Quantile, 99, SloComparison.Less, 1, 0, SloSeverity.Info, SloAggregate.Auto, false, ""),
                new SloTarget("quantile_of_counter", "sm_fenced_writes_total", null, SloStatistic.Quantile, 99, SloComparison.Less, 1, 0, SloSeverity.Info, SloAggregate.Auto, false, ""),
                new SloTarget("rate_of_gauge", "sm_db_up", null, SloStatistic.Rate, 0, SloComparison.Less, 1, 0, SloSeverity.Info, SloAggregate.Auto, false, ""),
                new SloTarget("value_of_histogram", "sm_login_seconds", null, SloStatistic.Value, 0, SloComparison.Less, 1, 0, SloSeverity.Info, SloAggregate.Auto, false, ""),
                new SloTarget("fine", "sm_db_op_seconds", new[] { new KeyValuePair<string, string>("op", "save") }, SloStatistic.Quantile, 99, SloComparison.Less, 1, 0, SloSeverity.Info, SloAggregate.Auto, false, ""),
            });
            string all = string.Join("\n", f.Validate(MetricCatalog.Default));
            StringAssert.Contains("unknown: metric 'sm_nothing_total' is not in the catalog", all);
            StringAssert.Contains("bad_label: label key 'node' is not allowed", all);
            StringAssert.Contains("quantile_of_counter: a percentile needs a histogram", all);
            StringAssert.Contains("rate_of_gauge: a rate or an increase needs a counter", all);
            StringAssert.Contains("value_of_histogram: 'value' of a histogram means nothing", all);
            StringAssert.DoesNotContain("fine:", all);
        }

        [Test]
        public void NumbersAreParsedAndWrittenInTheInvariantCulture()
        {
            foreach (string culture in new[] { "tr-TR", "pt-BR" })
                TelemetryTestKit.WithCulture(culture, () =>
                {
                    SloFile f = SloFile.Parse(Target("\"threshold\":0.05"));
                    Assert.AreEqual(0.05, f.Targets[0].Threshold);
                    Assert.AreEqual("0.05", NumberText.Json(f.Targets[0].Threshold));
                    StringAssert.Contains("\"threshold\":0.05", f.ToJson());
                    Assert.AreEqual(SloFile.Default.ToJson(), SloFile.Parse(SloFile.Default.ToJson()).ToJson());
                    SloFile p = SloFile.Parse(Target("\"statistic\":\"p99.9\""));
                    Assert.AreEqual(99.9, p.Targets[0].Percentile);
                });
        }

        // ---- fuzzing ----

        [Test]
        public void FuzzedFilesNeverThrowAnythingButReportIssues_AndAcceptedFilesAreWellFormed()
        {
            var rnd = new Random(424242);
            string seed = SloFile.Default.ToJson();
            string chars = "{}[]\",:\\ \n0123456789.eE+-<=>!truefalsnlpvaoi_x" + (char)0 + (char)0xD800;
            int accepted = 0;
            int rejected = 0;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            for (int n = 0; n < 8000; n++)
            {
                var sb = new StringBuilder(seed);
                for (int m = rnd.Next(0, 6); m > 0 && sb.Length > 0; m--)
                {
                    int pos = rnd.Next(sb.Length);
                    switch (rnd.Next(4))
                    {
                        case 0: sb.Remove(pos, 1); break;
                        case 1: sb.Insert(pos, chars[rnd.Next(chars.Length)]); break;
                        case 2: sb[pos] = chars[rnd.Next(chars.Length)]; break;
                        default: sb.Remove(pos, Math.Min(sb.Length - pos, rnd.Next(1, 40))); break;
                    }
                }
                bool ok = false;
                SloFile f = null;
                IReadOnlyList<SloIssue> issues = null;
                Assert.DoesNotThrow(() => ok = SloFile.TryParse(sb.ToString(), out f, out issues));
                if (ok)
                {
                    accepted++;
                    Assert.IsNotNull(f);
                    Assert.AreEqual(0, issues.Count);
                    var ids = new HashSet<string>();
                    foreach (SloTarget t in f.Targets)
                    {
                        Assert.IsTrue(ids.Add(t.Id));
                        Assert.IsTrue(MetricNameParser.IsValidFamilyName(t.Metric));
                        Assert.IsFalse(double.IsNaN(t.Threshold) || double.IsInfinity(t.Threshold));
                        Assert.GreaterOrEqual(t.WindowMs, 0);
                        Assert.LessOrEqual(t.WindowMs, 7L * 86_400_000);
                        if (t.Statistic == SloStatistic.Quantile)
                        {
                            Assert.Greater(t.Percentile, 0);
                            Assert.Less(t.Percentile, 100);
                        }
                    }
                    Assert.DoesNotThrow(() => SloFile.Parse(f.ToJson()), "an accepted file can be written and read again");
                }
                else
                {
                    rejected++;
                    Assert.IsNull(f);
                    Assert.GreaterOrEqual(issues.Count, 1);
                    foreach (SloIssue i in issues)
                        Assert.IsFalse(string.IsNullOrEmpty(i.Message));
                }
            }
            Assert.Greater(accepted, 50, "mutations that keep the file valid must be reached");
            Assert.Greater(rejected, 500);
            Assert.Less(sw.Elapsed.TotalSeconds, 60);
        }

        [Test]
        public void HostileFilesAreRefusedQuicklyAndWithoutExhaustingMemoryOrTheStack()
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Assert.IsFalse(SloFile.TryParse(new string('[', 200_000), out _, out _));
            Assert.IsFalse(SloFile.TryParse("{\"targets\":[" + string.Join(",", Enumerable.Repeat("{}", 100_000)) + "]}", out _, out _));
            Assert.IsFalse(SloFile.TryParse(new string('x', 5_000_000), out _, out _));
            Assert.IsFalse(SloFile.TryParse("{\"basis\":\"" + new string('a', 300_000) + "\"}", out _, out _));
            Assert.IsFalse(SloFile.TryParse("{\"name\":\"" + new string('a', 100) + "\",\"targets\":[]}", out _, out _));
            Assert.Less(sw.Elapsed.TotalSeconds, 10);
        }
    }

    /// <summary>The SLO evaluator: statistics, windows, no-data policy, bounds.</summary>
    public class TelemetrySloEvaluatorTests
    {
        private static KeyValuePair<string, string>[] L(params string[] kv)
        {
            var list = new List<KeyValuePair<string, string>>();
            for (int i = 0; i + 1 < kv.Length; i += 2)
                list.Add(new KeyValuePair<string, string>(kv[i], kv[i + 1]));
            return list.ToArray();
        }

        private static SloTarget T(string id, string metric, SloStatistic stat, double pct, SloComparison cmp, double threshold, long windowMs = 0, SloAggregate agg = SloAggregate.Auto,
            bool missingFails = false, KeyValuePair<string, string>[] labels = null, SloSeverity sev = SloSeverity.Page)
            => new SloTarget(id, metric, labels, stat, pct, cmp, threshold, windowMs, sev, agg, missingFails, "");

        private static SloEvaluator Eval(params SloTarget[] targets) => new SloEvaluator(new SloFile("t", "", targets));

        private static MetricSnapshot Snap(long takenAt, long uptime, params FamilySnapshot[] families) => new MetricSnapshot(takenAt, uptime, 0, families);

        private static FamilySnapshot Counter(string name, double value, params string[] labels) =>
            new FamilySnapshot(name, MetricKind.Counter, "", new[] { SeriesSnapshot.ForValue(L(labels), value) });

        private static FamilySnapshot Gauge(string name, double value, params string[] labels) =>
            new FamilySnapshot(name, MetricKind.Gauge, "", new[] { SeriesSnapshot.ForValue(L(labels), value) });

        private static readonly double[] Bounds = { 10, 100, 1000 };

        private static FamilySnapshot Hist(string name, long[] counts, params string[] labels) =>
            new FamilySnapshot(name, MetricKind.Histogram, "", new[] { SeriesSnapshot.ForHistogram(L(labels), Bounds, counts, 0) });

        [TestCase(SloComparison.Less, 5, 4, true)]
        [TestCase(SloComparison.Less, 5, 5, false)]
        [TestCase(SloComparison.LessOrEqual, 5, 5, true)]
        [TestCase(SloComparison.LessOrEqual, 5, 5.0001, false)]
        [TestCase(SloComparison.Greater, 5, 5, false)]
        [TestCase(SloComparison.Greater, 5, 5.5, true)]
        [TestCase(SloComparison.GreaterOrEqual, 5, 5, true)]
        [TestCase(SloComparison.GreaterOrEqual, 5, 4.9, false)]
        [TestCase(SloComparison.Equal, 0, 0, true)]
        [TestCase(SloComparison.Equal, 0, 1, false)]
        [TestCase(SloComparison.Equal, 0.3, 0.1 + 0.2, true)]
        [TestCase(SloComparison.NotEqual, 0, 1, true)]
        [TestCase(SloComparison.NotEqual, 7, 7, false)]
        public void ComparisonsAreAppliedToTheObservedValue(SloComparison cmp, double threshold, double observed, bool expected)
        {
            SloReport r = Eval(T("g", "sm_g", SloStatistic.Value, 0, cmp, threshold)).Evaluate(Snap(10_000, 10_000, Gauge("sm_g", observed)));
            Assert.AreEqual(expected ? SloOutcome.Pass : SloOutcome.Fail, r.Results[0].Outcome);
            Assert.AreEqual(observed, r.Results[0].Observed);
            Assert.AreEqual(expected, r.AllPassed);
        }

        [Test]
        public void ARateOverARunIsTheIncreaseDividedByItsDuration()
        {
            SloEvaluator e = Eval(T("r", "sm_c_total", SloStatistic.Rate, 0, SloComparison.LessOrEqual, 5));
            MetricSnapshot start = Snap(100_000, 100_000, Counter("sm_c_total", 1000));
            MetricSnapshot end = Snap(110_000, 110_000, Counter("sm_c_total", 1040)); // 40 in 10 s = 4/s
            SloResult r = e.EvaluateBetween(start, end).Results[0];
            Assert.AreEqual(SloOutcome.Pass, r.Outcome);
            Assert.AreEqual(4.0, r.Observed, 1e-9);
            Assert.AreEqual(10_000, r.SpanMs);
            MetricSnapshot busy = Snap(110_000, 110_000, Counter("sm_c_total", 1060));
            Assert.AreEqual(SloOutcome.Fail, e.EvaluateBetween(start, busy).Results[0].Outcome, "6/s");
        }

        [Test]
        public void TheIncreaseOfFencedWritesMustBeZero()
        {
            SloEvaluator e = Eval(T("fenced", "sm_fenced_writes_total", SloStatistic.Increase, 0, SloComparison.Equal, 0));
            MetricSnapshot start = Snap(0, 0, Counter("sm_fenced_writes_total", 3));
            Assert.AreEqual(SloOutcome.Pass, e.EvaluateBetween(start, Snap(60_000, 60_000, Counter("sm_fenced_writes_total", 3))).Results[0].Outcome);
            SloReport bad = e.EvaluateBetween(start, Snap(60_000, 60_000, Counter("sm_fenced_writes_total", 4)));
            Assert.AreEqual(SloOutcome.Fail, bad.Results[0].Outcome);
            Assert.IsFalse(bad.AllPassed);
            Assert.AreEqual(1, bad.Results[0].Observed);
            CollectionAssert.AreEqual(new[] { "fenced" }, bad.FailingIds.ToArray());
        }

        [Test]
        public void ACounterThatWentDownWasResetAndCountsFromZero()
        {
            SloEvaluator e = Eval(T("inc", "sm_c_total", SloStatistic.Increase, 0, SloComparison.LessOrEqual, 100));
            SloResult r = e.EvaluateBetween(Snap(0, 0, Counter("sm_c_total", 5000)), Snap(60_000, 60_000, Counter("sm_c_total", 7))).Results[0];
            Assert.AreEqual(7, r.Observed, "the process restarted: 7 since the reset, not minus 4993");
            Assert.AreEqual(SloOutcome.Pass, r.Outcome);
        }

        [Test]
        public void ARunWithoutABaselineIsJudgedFromTheStart()
        {
            SloEvaluator e = Eval(T("inc", "sm_c_total", SloStatistic.Rate, 0, SloComparison.LessOrEqual, 100));
            SloResult r = e.EvaluateBetween(null, Snap(50_000, 20_000, Counter("sm_c_total", 100))).Results[0];
            Assert.AreEqual(5.0, r.Observed, 1e-9, "100 events in the 20 s since the registry started");
        }

        [Test]
        public void PercentilesComeFromTheBucketsOfTheRunOnly()
        {
            SloEvaluator e = Eval(T("p50", "sm_h_ms", SloStatistic.Quantile, 50, SloComparison.LessOrEqual, 20), T("p99", "sm_h_ms", SloStatistic.Quantile, 99, SloComparison.LessOrEqual, 500));
            // before the run: 1000 fast observations (<= 10). During the run: 1000 at 100-1000.
            MetricSnapshot start = Snap(0, 0, Hist("sm_h_ms", new long[] { 1000, 0, 0, 0 }));
            MetricSnapshot end = Snap(60_000, 60_000, Hist("sm_h_ms", new long[] { 1000, 0, 1000, 0 }));
            SloReport r = e.EvaluateBetween(start, end);
            Assert.AreEqual(SloOutcome.Fail, r.Find("p50").Outcome, "the median of the RUN is in the 100..1000 bucket, not mixed with the fast observations before it");
            Assert.AreEqual(550, r.Find("p50").Observed, 1e-6);
            Assert.AreEqual(SloOutcome.Fail, r.Find("p99").Outcome);
            Assert.Greater(r.Find("p99").Observed, 500);
            // without a baseline all observations count: half are fast
            SloReport all = e.EvaluateBetween(null, end);
            Assert.AreEqual(SloOutcome.Pass, all.Find("p50").Outcome);
        }

        [Test]
        public void ThePercentileEstimateIsWithinTheBucketResolution()
        {
            long clock = 0;
            MetricsRegistry r = TelemetryTestKit.NewRegistry(o => o.ClockMs = () => clock);
            IHistogram h = r.Histogram("sm_lat_ms", "", HistogramBuckets.LogSpaced(0.1, 100_000, 12));
            var rnd = new Random(3);
            var values = new List<double>();
            for (int i = 0; i < 50_000; i++)
            {
                double v = Math.Exp(rnd.NextDouble() * Math.Log(5000) + Math.Log(0.5)); // log-uniform from 0.5 ms to 2500 ms
                values.Add(v);
                h.Observe(v);
            }
            values.Sort();
            clock = 60_000;
            foreach (double p in new[] { 50.0, 90.0, 99.0 })
            {
                SloEvaluator e = Eval(T("p", "sm_lat_ms", SloStatistic.Quantile, p, SloComparison.Less, 1e9));
                double estimate = e.EvaluateBetween(null, r.Snapshot()).Results[0].Observed;
                double exact = values[(int)(values.Count * p / 100.0)];
                Assert.AreEqual(exact, estimate, exact * 0.15, "p" + p + ": 12 buckets per decade is about 21% wide");
            }
        }

        [Test]
        public void NoDataIsNotAFailureUnlessTheTargetSaysSo()
        {
            SloEvaluator e = Eval(
                T("ok", "sm_missing_total", SloStatistic.Increase, 0, SloComparison.Equal, 0, 0, SloAggregate.Auto, false),
                T("strict", "sm_db_up", SloStatistic.Value, 0, SloComparison.GreaterOrEqual, 1, 0, SloAggregate.Auto, true),
                T("empty", "sm_h_ms", SloStatistic.Quantile, 99, SloComparison.Less, 1, 0, SloAggregate.Auto, false));
            SloReport r = e.EvaluateBetween(Snap(0, 0), Snap(60_000, 60_000, Hist("sm_h_ms", new long[] { 0, 0, 0, 0 })));
            Assert.AreEqual(SloOutcome.NoData, r.Find("ok").Outcome);
            Assert.IsTrue(r.Find("ok").Passed);
            Assert.AreEqual(SloOutcome.NoData, r.Find("strict").Outcome);
            Assert.IsFalse(r.Find("strict").Passed, "missing: fail");
            Assert.AreEqual(SloOutcome.NoData, r.Find("empty").Outcome);
            StringAssert.Contains("no observations", r.Find("empty").Note);
            Assert.IsTrue(double.IsNaN(r.Find("ok").Observed));
            Assert.AreEqual(1, r.Failed);
            Assert.IsFalse(r.AllPassed);
        }

        [Test]
        public void LabelFiltersAndAggregatesCombineTheMatchingSeries()
        {
            var fam = new FamilySnapshot("sm_q", MetricKind.Gauge, "", new[]
            {
                SeriesSnapshot.ForValue(L("node", "a", "role", "city"), 10),
                SeriesSnapshot.ForValue(L("node", "b", "role", "city"), 30),
                SeriesSnapshot.ForValue(L("node", "c", "role", "dungeon"), 100),
            });
            MetricSnapshot s = Snap(10_000, 10_000, fam);
            double Obs(SloAggregate agg, KeyValuePair<string, string>[] labels) =>
                Eval(T("x", "sm_q", SloStatistic.Value, 0, SloComparison.Less, 1e9, 0, agg, false, labels)).Evaluate(s).Results[0].Observed;
            Assert.AreEqual(100, Obs(SloAggregate.Auto, null), "a gauge: the largest");
            Assert.AreEqual(140, Obs(SloAggregate.Sum, null));
            Assert.AreEqual(10, Obs(SloAggregate.Min, null));
            Assert.AreEqual(140.0 / 3, Obs(SloAggregate.Average, null), 1e-9);
            Assert.AreEqual(30, Obs(SloAggregate.Auto, L("role", "city")));
            Assert.AreEqual(40, Obs(SloAggregate.Sum, L("role", "city")));
            Assert.AreEqual(30, Obs(SloAggregate.Auto, L("node", "b", "role", "city")));
            Assert.IsTrue(double.IsNaN(Obs(SloAggregate.Auto, L("role", "zone"))), "no matching series");
            var counters = new FamilySnapshot("sm_k_total", MetricKind.Counter, "", new[]
            {
                SeriesSnapshot.ForValue(L("op", "a"), 3), SeriesSnapshot.ForValue(L("op", "b"), 4),
            });
            Assert.AreEqual(7, Eval(T("x", "sm_k_total", SloStatistic.Value, 0, SloComparison.Less, 1e9)).Evaluate(Snap(10_000, 10_000, counters)).Results[0].Observed, "counters are summed");
        }

        [Test]
        public void HistogramsOfSeveralSeriesAreMerged()
        {
            var fam = new FamilySnapshot("sm_h_ms", MetricKind.Histogram, "", new[]
            {
                SeriesSnapshot.ForHistogram(L("op", "a"), Bounds, new long[] { 90, 0, 0, 0 }, 0),
                SeriesSnapshot.ForHistogram(L("op", "b"), Bounds, new long[] { 0, 0, 10, 0 }, 0),
                SeriesSnapshot.ForHistogram(L("op", "odd"), new[] { 1.0 }, new long[] { 5, 5 }, 0), // other bounds: left out, not mixed in
            });
            SloReport r = Eval(T("p99", "sm_h_ms", SloStatistic.Quantile, 99, SloComparison.Less, 1e9)).EvaluateBetween(null, Snap(60_000, 60_000, fam));
            Assert.AreEqual(100 + 900 * 0.9, r.Results[0].Observed, 1e-6, "the 99th of 100 observations lies 90% into the 100..1000 bucket");
            SloReport onlyB = Eval(T("p99", "sm_h_ms", SloStatistic.Quantile, 99, SloComparison.Less, 1e9, 0, SloAggregate.Auto, false, L("op", "b"))).EvaluateBetween(null, Snap(60_000, 60_000, fam));
            Assert.AreEqual(100 + 900 * 0.99, onlyB.Results[0].Observed, 1e-6);
        }

        [Test]
        public void StatisticsOnTheWrongKindOfMetricAreNoData_NotACrash()
        {
            SloEvaluator e = Eval(
                T("rate_gauge", "sm_g", SloStatistic.Rate, 0, SloComparison.Less, 1),
                T("pct_counter", "sm_c_total", SloStatistic.Quantile, 99, SloComparison.Less, 1),
                T("value_hist", "sm_h_ms", SloStatistic.Value, 0, SloComparison.Less, 1));
            SloReport r = e.EvaluateBetween(Snap(0, 0), Snap(60_000, 60_000, Gauge("sm_g", 1), Counter("sm_c_total", 1), Hist("sm_h_ms", new long[] { 1, 0, 0, 0 })));
            foreach (SloResult x in r.Results)
                Assert.AreEqual(SloOutcome.NoData, x.Outcome, x.Target.Id + ": " + x.Note);
        }

        [Test]
        public void AWindowedTargetIsJudgedOverItsWindow_NotOverTheLifeOfTheProcess()
        {
            long clock = 0;
            MetricsRegistry r = TelemetryTestKit.NewRegistry(o => o.ClockMs = () => clock);
            ICounter fenced = r.Counter("sm_fenced_writes_total");
            SloEvaluator e = Eval(
                T("fenced", "sm_fenced_writes_total", SloStatistic.Increase, 0, SloComparison.Equal, 0, 5 * 60_000),
                T("busy", "sm_fenced_writes_total", SloStatistic.Rate, 0, SloComparison.LessOrEqual, 0.01, 60_000));
            var verdicts = new List<string>();
            for (clock = 0; clock <= 20 * 60_000; clock += 5_000)
            {
                if (clock == 2 * 60_000)
                    fenced.Inc(5); // five fenced writes at minute 2
                SloReport rep = e.Evaluate(r.Snapshot());
                verdicts.Add((clock / 1000) + "s " + rep.Find("fenced").Outcome + "/" + rep.Find("busy").Outcome);
                if (clock == 0)
                {
                    Assert.AreEqual(SloOutcome.NoData, rep.Find("fenced").Outcome, "the very first evaluation: no data yet, not a guess");
                    StringAssert.Contains("warming up", rep.Find("fenced").Note);
                }
                if (clock == 60_000)
                    Assert.AreEqual(SloOutcome.Pass, rep.Find("fenced").Outcome, "a minute in, nothing happened yet");
                if (clock >= 2 * 60_000 && clock < 7 * 60_000)
                    Assert.AreEqual(SloOutcome.Fail, rep.Find("fenced").Outcome, "at " + clock / 1000 + " s the burst is inside the 5 minute window");
                if (clock >= 7 * 60_000 + 5_000)
                    Assert.AreEqual(SloOutcome.Pass, rep.Find("fenced").Outcome, "at " + clock / 1000 + " s the burst has left the window: the alert resolves");
                if (clock >= 2 * 60_000 && clock < 3 * 60_000)
                    Assert.AreEqual(SloOutcome.Fail, rep.Find("busy").Outcome, "the 1 minute rate is 5/60 s = 0.083/s > 0.01");
                if (clock >= 3 * 60_000 + 5_000)
                    Assert.AreEqual(SloOutcome.Pass, rep.Find("busy").Outcome);
            }
            Assert.LessOrEqual(e.StoredSampleCount, 2 * 512);
        }

        [Test]
        public void APercentileWindowForgetsSlowObservationsOnceTheyAgeOut()
        {
            long clock = 0;
            MetricsRegistry r = TelemetryTestKit.NewRegistry(o => o.ClockMs = () => clock);
            var hist = r.Histogram("sm_h_ms", "", new[] { 10.0, 100.0, 1000.0 });
            SloEvaluator e = Eval(T("p99", "sm_h_ms", SloStatistic.Quantile, 99, SloComparison.LessOrEqual, 50, 60_000));
            for (clock = 0; clock <= 5 * 60_000; clock += 5_000)
            {
                for (int i = 0; i < 20; i++)
                    hist.Observe(clock < 60_000 ? 500 : 5); // a slow first minute, then fast
                SloReport rep = e.Evaluate(r.Snapshot());
                if (clock >= 15_000 && clock < 60_000)
                    Assert.AreEqual(SloOutcome.Fail, rep.Results[0].Outcome, "slow minute at " + clock);
                if (clock >= 125_000)
                    Assert.AreEqual(SloOutcome.Pass, rep.Results[0].Outcome, "the slow minute is out of the window at " + clock);
            }
        }

        [Test]
        public void TheEvaluatorsMemoryIsBounded_WhateverHowOftenItIsCalled()
        {
            long clock = 0;
            MetricsRegistry r = TelemetryTestKit.NewRegistry(o => o.ClockMs = () => clock);
            r.Counter("sm_c_total").Inc();
            r.Histogram("sm_h_ms").Observe(1);
            SloEvaluator e = Eval(
                T("a", "sm_c_total", SloStatistic.Rate, 0, SloComparison.LessOrEqual, 1, 3_600_000),
                T("b", "sm_h_ms", SloStatistic.Quantile, 99, SloComparison.LessOrEqual, 1e9, 3_600_000),
                T("c", "sm_c_total", SloStatistic.Increase, 0, SloComparison.LessOrEqual, 1e9, 1_000));
            MetricSnapshot s = null;
            for (int i = 0; i < 20_000; i++)
            {
                clock += 700;
                s = r.Snapshot();
                e.Evaluate(s);
            }
            Assert.LessOrEqual(e.StoredSampleCount, 3 * 512);
            Assert.Greater(e.StoredSampleCount, 0);
            e.Reset();
            Assert.AreEqual(0, e.StoredSampleCount);
        }

        [Test]
        public void ASnapshotWhoseClockWentBackwardsDoesNotConfuseTheEvaluator()
        {
            SloEvaluator e = Eval(T("a", "sm_c_total", SloStatistic.Rate, 0, SloComparison.LessOrEqual, 1e9, 60_000));
            e.Evaluate(Snap(100_000, 100_000, Counter("sm_c_total", 10)));
            e.Evaluate(Snap(110_000, 110_000, Counter("sm_c_total", 20)));
            SloReport r = null;
            Assert.DoesNotThrow(() => r = e.Evaluate(Snap(5_000, 5_000, Counter("sm_c_total", 1))));
            Assert.IsNotNull(r);
        }

        [Test]
        public void TheMonitorPublishesOneGaugePerTargetAndTheCountOfFailures()
        {
            MetricsRegistry target = TelemetryTestKit.NewRegistry();
            var file = new SloFile("t", "", new[]
            {
                T("g_ok", "sm_g", SloStatistic.Value, 0, SloComparison.Less, 10),
                T("g_bad", "sm_g", SloStatistic.Value, 0, SloComparison.Greater, 10),
                T("g_missing", "sm_nothing", SloStatistic.Value, 0, SloComparison.Greater, 10),
                T("g_strict", "sm_nothing", SloStatistic.Value, 0, SloComparison.Greater, 10, 0, SloAggregate.Auto, true),
            });
            var monitor = new SloMonitor(file, target);
            Assert.IsNull(monitor.Last);
            SloReport r = monitor.Tick(Snap(10_000, 10_000, Gauge("sm_g", 5)));
            Assert.AreSame(r, monitor.Last);
            Assert.AreEqual(1, TelemetryTestKit.Value(target, "sm_slo_target_ok", "target", "g_ok"));
            Assert.AreEqual(0, TelemetryTestKit.Value(target, "sm_slo_target_ok", "target", "g_bad"));
            Assert.AreEqual(1, TelemetryTestKit.Value(target, "sm_slo_target_ok", "target", "g_missing"));
            Assert.AreEqual(0, TelemetryTestKit.Value(target, "sm_slo_target_ok", "target", "g_strict"));
            Assert.AreEqual(2, TelemetryTestKit.Value(target, "sm_slo_targets_failing"));
            Assert.DoesNotThrow(() => new SloMonitor(file).Tick(Snap(10_000, 10_000)));
        }

        [Test]
        public void TheReportReadsAsTextAndAsJson()
        {
            SloEvaluator e = Eval(
                T("age", "sm_g", SloStatistic.Value, 0, SloComparison.LessOrEqual, 90),
                T("gone", "sm_nothing", SloStatistic.Value, 0, SloComparison.LessOrEqual, 1),
                T("strict", "sm_nothing", SloStatistic.Value, 0, SloComparison.LessOrEqual, 1, 0, SloAggregate.Auto, true, null, SloSeverity.Ticket));
            SloReport r = e.Evaluate(Snap(10_000, 10_000, Gauge("sm_g", 120)));
            Assert.AreEqual(
                "FAIL     age: value of sm_g = 120 (target <= 90)\n" +
                "NO DATA  gone: value of sm_nothing = n/a (target <= 1) - no data: no such metric or no series with these labels\n" +
                "NO DATA! strict: value of sm_nothing = n/a (target <= 1) - no data: no such metric or no series with these labels\n",
                r.ToText());
            JsonValue doc = MiniJson.Parse(r.ToJson());
            Assert.IsFalse(doc.Get("all_passed").Bool);
            Assert.AreEqual(2, doc.Get("failed").Number);
            Assert.AreEqual(3, doc.Get("results").Items.Count);
            Assert.AreEqual("fail", doc.Get("results").Items[0].Get("outcome").String);
            Assert.AreEqual("no_data", doc.Get("results").Items[1].Get("outcome").String);
            Assert.IsTrue(doc.Get("results").Items[1].Get("passed").Bool);
            Assert.IsFalse(doc.Get("results").Items[2].Get("passed").Bool);
            Assert.AreEqual(JsonKind.Null, doc.Get("results").Items[1].Get("observed").Kind);
            Assert.IsTrue(r.AnyFailingAtLeast(SloSeverity.Page));
            Assert.IsTrue(r.AnyFailingAtLeast(SloSeverity.Ticket));
            var ticketOnly = Eval(T("t", "sm_g", SloStatistic.Value, 0, SloComparison.LessOrEqual, 1, 0, SloAggregate.Auto, false, null, SloSeverity.Ticket)).Evaluate(Snap(10_000, 10_000, Gauge("sm_g", 5)));
            Assert.IsFalse(ticketOnly.AnyFailingAtLeast(SloSeverity.Page));
            Assert.IsTrue(ticketOnly.AnyFailingAtLeast(SloSeverity.Ticket));
            Assert.IsNull(r.Find("nope"));
        }

        [Test]
        public void ReportsDoNotDependOnTheCulture()
        {
            SloEvaluator e = Eval(T("age", "sm_g", SloStatistic.Value, 0, SloComparison.LessOrEqual, 0.5));
            MetricSnapshot s = Snap(10_000, 10_000, Gauge("sm_g", 1234.5678));
            string text = e.Evaluate(s).ToText();
            string json = e.Evaluate(s).ToJson();
            StringAssert.Contains("1234.5678", text);
            foreach (string culture in new[] { "tr-TR", "pt-BR", "fr-FR" })
                TelemetryTestKit.WithCulture(culture, () =>
                {
                    Assert.AreEqual(text, e.Evaluate(s).ToText());
                    Assert.AreEqual(json, e.Evaluate(s).ToJson());
                });
        }

        [Test]
        public void ADefaultFileEvaluatesAgainstARealRegistryWithoutAnyData()
        {
            MetricsRegistry r = TelemetryTestKit.NewRegistry();
            SloReport report = new SloEvaluator(SloFile.Default).EvaluateBetween(null, r.Snapshot());
            Assert.AreEqual(SloFile.Default.Targets.Count, report.Results.Count);
            Assert.IsTrue(report.AllPassed, "no data means no verdict, and the default file does not treat it as a failure:\n" + report.ToText());
            foreach (SloResult x in report.Results)
                Assert.AreEqual(SloOutcome.NoData, x.Outcome, x.Target.Id);
        }

        [Test]
        public void ADefaultFileFailsWhenTheDataIsBad()
        {
            MetricsRegistry r = TelemetryTestKit.NewRegistry();
            r.Counter("sm_fenced_writes_total", "").Inc();
            r.Gauge("sm_save_oldest_pending_seconds").Set(400);
            var login = r.Histogram("sm_login_seconds");
            for (int i = 0; i < 100; i++)
                login.Observe(9.0);
            r.Counter("sm_hash_rejected_total").Inc(1000);
            SloReport report = new SloEvaluator(SloFile.Default).EvaluateBetween(Snap(0, 0), Snap(60_000, 60_000, r.Snapshot().Families.ToArray()));
            CollectionAssert.AreEquivalent(new[] { "login_latency_p99", "hash_queue_rejections", "fenced_writes_zero", "save_queue_age" }, report.FailingIds.ToArray(), report.ToText());
        }

        [Test]
        public void ConcurrentEvaluationsAreSafe()
        {
            MetricsRegistry r = TelemetryTestKit.NewRegistry();
            r.Counter("sm_fenced_writes_total");
            var e = new SloEvaluator(SloFile.Default);
            var errors = new List<Exception>();
            var threads = new List<Thread>();
            for (int t = 0; t < 8; t++)
            {
                var th = new Thread(() =>
                {
                    try
                    {
                        for (int i = 0; i < 2000; i++)
                            e.Evaluate(r.Snapshot());
                    }
                    catch (Exception ex)
                    {
                        lock (errors)
                            errors.Add(ex);
                    }
                });
                threads.Add(th);
                th.Start();
            }
            foreach (Thread th in threads)
                Assert.IsTrue(th.Join(60_000));
            Assert.IsEmpty(errors);
        }

        [Test]
        public void RandomSnapshotsNeverBreakTheEvaluator()
        {
            var rnd = new Random(9);
            var e = new SloEvaluator(SloFile.Default);
            string[] names = SloFile.Default.Targets.Select(t => t.Metric).Concat(new[] { "sm_other" }).ToArray();
            for (int n = 0; n < 3000; n++)
            {
                var fams = new List<FamilySnapshot>();
                foreach (string name in names)
                {
                    if (rnd.Next(3) == 0)
                        continue;
                    int kind = rnd.Next(3);
                    var series = new List<SeriesSnapshot>();
                    for (int s = rnd.Next(0, 4); s > 0; s--)
                    {
                        double v = rnd.Next(5) == 0 ? double.NaN : rnd.NextDouble() * rnd.Next(1, 1000) * (rnd.Next(10) == 0 ? -1 : 1);
                        if (kind == 2)
                        {
                            var counts = new long[Bounds.Length + 1];
                            for (int c = 0; c < counts.Length; c++)
                                counts[c] = rnd.Next(5) == 0 ? -rnd.Next(5) : rnd.Next(100);
                            series.Add(SeriesSnapshot.ForHistogram(L("op", "o" + s), Bounds, counts, v));
                        }
                        else
                            series.Add(SeriesSnapshot.ForValue(L("op", "o" + s), v));
                    }
                    fams.Add(new FamilySnapshot(name, (MetricKind)kind, "", series));
                }
                long at = rnd.Next(0, 3_600_000);
                MetricSnapshot snap = Snap(at, Math.Min(at, rnd.Next(0, 3_600_000)), fams.ToArray());
                SloReport rep = null;
                Assert.DoesNotThrow(() => rep = rnd.Next(2) == 0 ? e.Evaluate(snap) : e.EvaluateBetween(rnd.Next(2) == 0 ? null : Snap(Math.Max(0, at - 30_000), 0, fams.ToArray()), snap));
                Assert.AreEqual(SloFile.Default.Targets.Count, rep.Results.Count);
                Assert.DoesNotThrow(() => { rep.ToJson(); rep.ToText(); });
            }
        }
    }
}
#endif
