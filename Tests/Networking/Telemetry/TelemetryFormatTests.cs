#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using GameNet.Diagnostics;
using GameNet.Telemetry;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>The Prometheus text exposition and the JSON snapshot: golden outputs, escaping, culture independence, bounds.</summary>
    public class TelemetryFormatTests
    {
        private static KeyValuePair<string, string>[] L(params string[] kv)
        {
            var list = new List<KeyValuePair<string, string>>();
            for (int i = 0; i + 1 < kv.Length; i += 2)
                list.Add(new KeyValuePair<string, string>(kv[i], kv[i + 1]));
            return list.ToArray();
        }

        private static MetricSnapshot Golden()
        {
            return new MetricSnapshot(5000, 2500, 1_700_000_000_000L, new[]
            {
                // deliberately given out of order: the snapshot sorts
                new FamilySnapshot("sm_sessions", MetricKind.Gauge, "Sessions by state", new[]
                {
                    SeriesSnapshot.ForValue(L("state", "in_world"), 12),
                }),
                new FamilySnapshot("sm_login_total", MetricKind.Counter, "Logins by result", new[]
                {
                    SeriesSnapshot.ForValue(L("result", "ok"), 3),
                    SeriesSnapshot.ForValue(L("result", "bad_credentials"), 1),
                }),
                new FamilySnapshot("sm_ratio", MetricKind.Gauge, "A ratio", new[] { SeriesSnapshot.ForValue(L(), 0.25) }),
                new FamilySnapshot("sm_db_op_ms", MetricKind.Histogram, "DB op latency", new[]
                {
                    SeriesSnapshot.ForHistogram(L("op", "save"), new[] { 1.0, 5.0, 25.0 }, new long[] { 1, 2, 0, 1 }, 106.5),
                }),
            });
        }

        private const string GoldenText =
            "# HELP sm_db_op_ms DB op latency\n" +
            "# TYPE sm_db_op_ms histogram\n" +
            "sm_db_op_ms_bucket{op=\"save\",le=\"1\"} 1\n" +
            "sm_db_op_ms_bucket{op=\"save\",le=\"5\"} 3\n" +
            "sm_db_op_ms_bucket{op=\"save\",le=\"25\"} 3\n" +
            "sm_db_op_ms_bucket{op=\"save\",le=\"+Inf\"} 4\n" +
            "sm_db_op_ms_sum{op=\"save\"} 106.5\n" +
            "sm_db_op_ms_count{op=\"save\"} 4\n" +
            "# HELP sm_login_total Logins by result\n" +
            "# TYPE sm_login_total counter\n" +
            "sm_login_total{result=\"bad_credentials\"} 1\n" +
            "sm_login_total{result=\"ok\"} 3\n" +
            "# HELP sm_ratio A ratio\n" +
            "# TYPE sm_ratio gauge\n" +
            "sm_ratio 0.25\n" +
            "# HELP sm_sessions Sessions by state\n" +
            "# TYPE sm_sessions gauge\n" +
            "sm_sessions{state=\"in_world\"} 12\n";

        private const string GoldenJson =
            "{\"schema\":\"sm-metrics/1\",\"unix_ms\":1700000000000,\"uptime_ms\":2500,\"truncated\":false,\"families\":[" +
            "{\"name\":\"sm_db_op_ms\",\"type\":\"histogram\",\"help\":\"DB op latency\",\"series\":[{\"labels\":{\"op\":\"save\"},\"count\":4,\"sum\":106.5,\"buckets\":[" +
            "{\"le\":1,\"count\":1},{\"le\":5,\"count\":3},{\"le\":25,\"count\":3},{\"le\":\"+Inf\",\"count\":4}]}]}," +
            "{\"name\":\"sm_login_total\",\"type\":\"counter\",\"help\":\"Logins by result\",\"series\":[{\"labels\":{\"result\":\"bad_credentials\"},\"value\":1},{\"labels\":{\"result\":\"ok\"},\"value\":3}]}," +
            "{\"name\":\"sm_ratio\",\"type\":\"gauge\",\"help\":\"A ratio\",\"series\":[{\"labels\":{},\"value\":0.25}]}," +
            "{\"name\":\"sm_sessions\",\"type\":\"gauge\",\"help\":\"Sessions by state\",\"series\":[{\"labels\":{\"state\":\"in_world\"},\"value\":12}]}]}";

        [Test]
        public void PrometheusTextMatchesTheGoldenOutput()
        {
            Assert.AreEqual(GoldenText, PrometheusFormatter.Format(Golden()));
        }

        [Test]
        public void JsonMatchesTheGoldenOutput()
        {
            Assert.AreEqual(GoldenJson, JsonSnapshot.Format(Golden()));
        }

        [Test]
        public void ARegistryProducesTheSameGoldenTextAsAHandBuiltSnapshot()
        {
            long now = 2500;
            MetricsRegistry r = TelemetryTestKit.NewRegistry(o => o.ClockMs = () => now);
            r.Gauge("sm_sessions{state=\"in_world\"}", "Sessions by state").Set(12);
            r.Counter("sm_login_total{result=\"ok\"}", "Logins by result").Inc(3);
            r.Counter("sm_login_total{result=\"bad_credentials\"}", "Logins by result").Inc();
            r.Gauge("sm_ratio", "A ratio").Set(0.25);
            IHistogram hist = r.Histogram("sm_db_op_ms{op=\"save\"}", "DB op latency", new[] { 1.0, 5.0, 25.0 });
            hist.Observe(0.5);
            hist.Observe(3);
            hist.Observe(3);
            hist.Observe(100);
            now = 5000;
            MetricSnapshot snapshot = TelemetryTestKit.WithoutSelfMetrics(r.Snapshot());
            Assert.AreEqual(GoldenText, PrometheusFormatter.Format(snapshot));
            Assert.AreEqual(GoldenJson, JsonSnapshot.Format(snapshot));
        }

        [Test]
        public void HelpAndLabelValuesAreEscaped()
        {
            var s = new MetricSnapshot(0, 0, 0, new[]
            {
                new FamilySnapshot("sm_e_total", MetricKind.Counter, "line one\nline two \\ backslash", new[]
                {
                    SeriesSnapshot.ForValue(L("a", "quote\" backslash\\ newline\n tab\t end"), 1),
                }),
            });
            string text = PrometheusFormatter.Format(s);
            Assert.AreEqual(
                "# HELP sm_e_total line one\\nline two \\\\ backslash\n" +
                "# TYPE sm_e_total counter\n" +
                "sm_e_total{a=\"quote\\\" backslash\\\\ newline\\n tab\t end\"} 1\n", text);
        }

        [Test]
        public void SpecialValuesUseThePrometheusSpellings_AndJsonHasNoNanOrInfinity()
        {
            var s = new MetricSnapshot(0, 0, 0, new[]
            {
                new FamilySnapshot("sm_s", MetricKind.Gauge, "", new[]
                {
                    SeriesSnapshot.ForValue(L("k", "nan"), double.NaN),
                    SeriesSnapshot.ForValue(L("k", "pinf"), double.PositiveInfinity),
                    SeriesSnapshot.ForValue(L("k", "ninf"), double.NegativeInfinity),
                    SeriesSnapshot.ForValue(L("k", "negzero"), -0.0),
                    SeriesSnapshot.ForValue(L("k", "big"), 1e20),
                    SeriesSnapshot.ForValue(L("k", "tiny"), 1e-7),
                    SeriesSnapshot.ForValue(L("k", "third"), 1.0 / 3.0),
                    SeriesSnapshot.ForValue(L("k", "neg"), -42.5),
                }),
            });
            string text = PrometheusFormatter.Format(s);
            StringAssert.Contains("sm_s{k=\"nan\"} NaN\n", text);
            StringAssert.Contains("sm_s{k=\"pinf\"} +Inf\n", text);
            StringAssert.Contains("sm_s{k=\"ninf\"} -Inf\n", text);
            StringAssert.Contains("sm_s{k=\"negzero\"} 0\n", text);
            StringAssert.Contains("sm_s{k=\"big\"} 1E+20\n", text);
            StringAssert.Contains("sm_s{k=\"tiny\"} 1E-07\n", text);
            StringAssert.Contains("sm_s{k=\"third\"} 0.3333333333333333\n", text);
            StringAssert.Contains("sm_s{k=\"neg\"} -42.5\n", text);
            string json = JsonSnapshot.Format(s);
            StringAssert.DoesNotContain("NaN", json);
            StringAssert.DoesNotContain("Inf", json);
            JsonValue doc = MiniJson.Parse(json);
            JsonValue series = doc.Get("families").Items[0].Get("series");
            Assert.AreEqual(JsonKind.Null, series.Items.First(x => x.Get("labels").Get("k").String == "nan").Get("value").Kind);
            Assert.AreEqual(JsonKind.Null, series.Items.First(x => x.Get("labels").Get("k").String == "pinf").Get("value").Kind);
        }

        [TestCase("tr-TR")]
        [TestCase("pt-BR")]
        [TestCase("de-DE")]
        [TestCase("fr-FR")]
        public void TheOutputDoesNotDependOnTheProcessCulture(string culture)
        {
            string invariantText = PrometheusFormatter.Format(Golden());
            string invariantJson = JsonSnapshot.Format(Golden());
            var odd = new MetricSnapshot(0, 0, 0, new[]
            {
                new FamilySnapshot("sm_odd", MetricKind.Gauge, "", new[]
                {
                    SeriesSnapshot.ForValue(L("k", "a"), 0.25),
                    SeriesSnapshot.ForValue(L("k", "b"), 1234567.891),
                    SeriesSnapshot.ForValue(L("k", "c"), 1e-9),
                    SeriesSnapshot.ForValue(L("k", "d"), 123456789012345678.0),
                    SeriesSnapshot.ForValue(L("k", "e"), -0.5),
                }),
                new FamilySnapshot("sm_oddh", MetricKind.Histogram, "", new[]
                {
                    SeriesSnapshot.ForHistogram(L(), new[] { 0.001, 0.0025, 0.5 }, new long[] { 1, 1, 1, 1 }, 0.125),
                }),
            });
            string oddText = PrometheusFormatter.Format(odd);
            string oddJson = JsonSnapshot.Format(odd);
            TelemetryTestKit.WithCulture(culture, () =>
            {
                Assert.AreEqual(invariantText, PrometheusFormatter.Format(Golden()));
                Assert.AreEqual(invariantJson, JsonSnapshot.Format(Golden()));
                Assert.AreEqual(oddText, PrometheusFormatter.Format(odd));
                Assert.AreEqual(oddJson, JsonSnapshot.Format(odd));
                StringAssert.Contains("sm_odd{k=\"a\"} 0.25\n", PrometheusFormatter.Format(odd));
                StringAssert.Contains("le=\"0.0025\"", PrometheusFormatter.Format(odd));
                // a registry fed under this culture reads and prints the same
                MetricsRegistry r = TelemetryTestKit.NewRegistry();
                r.Gauge("sm_g{k=\"x\"}").Set(1234.5);
                r.Histogram("sm_hs_seconds").Observe(0.0075);
                string text = PrometheusFormatter.Format(r.Snapshot());
                StringAssert.Contains("sm_g{k=\"x\"} 1234.5\n", text);
                StringAssert.Contains("sm_hs_seconds_sum 0.0075\n", text);
                Assert.IsFalse(System.Text.RegularExpressions.Regex.IsMatch(text, "[0-9],[0-9]"), "no decimal comma: " + text);
                // the number helpers on their own
                Assert.AreEqual("0.5", NumberText.Prometheus(0.5));
                Assert.AreEqual("0.5", NumberText.Json(0.5));
                Assert.AreEqual("1234567", NumberText.Integer(1234567));
            });
        }

        [Test]
        public void BothFormattersAreBounded_AndCutAtAFamilyBoundary()
        {
            var fams = new List<FamilySnapshot>();
            for (int i = 0; i < 200; i++)
                fams.Add(new FamilySnapshot("sm_f" + i.ToString("D3"), MetricKind.Gauge, "family number " + i, new[] { SeriesSnapshot.ForValue(L("k", new string('x', 40)), i) }));
            var s = new MetricSnapshot(0, 0, 0, fams);
            string full = PrometheusFormatter.Format(s);
            string cut = PrometheusFormatter.Format(s, 3000);
            Assert.LessOrEqual(cut.Length, 3000 + 64);
            StringAssert.EndsWith("# truncated: output limit reached\n", cut);
            string body = cut.Substring(0, cut.Length - "# truncated: output limit reached\n".Length);
            Assert.IsTrue(full.StartsWith(body, StringComparison.Ordinal), "the cut text is a prefix of the full text");
            Assert.IsTrue(body.EndsWith("\n", StringComparison.Ordinal));
            var sb = new StringBuilder();
            Assert.IsFalse(PrometheusFormatter.Write(sb, s, 3000));
            Assert.IsTrue(PrometheusFormatter.Write(new StringBuilder(), s));

            string jsonFull = JsonSnapshot.Format(s);
            string jsonCut = JsonSnapshot.Format(s, 3000);
            Assert.LessOrEqual(jsonCut.Length, 3000);
            JsonValue doc = MiniJson.Parse(jsonCut);
            Assert.IsTrue(doc.Get("truncated").Bool);
            Assert.Less(doc.Get("families").Items.Count, 200);
            Assert.Greater(doc.Get("families").Items.Count, 5);
            Assert.IsFalse(MiniJson.Parse(jsonFull).Get("truncated").Bool);
            Assert.AreEqual(200, MiniJson.Parse(jsonFull).Get("families").Items.Count);
        }

        [Test]
        public void AFamilyWithNoSeriesOrABadNameIsLeftOut()
        {
            var s = new MetricSnapshot(0, 0, 0, new[]
            {
                new FamilySnapshot("sm_empty", MetricKind.Counter, "no series", new SeriesSnapshot[0]),
                new FamilySnapshot("bad name{", MetricKind.Counter, "", new[] { SeriesSnapshot.ForValue(L(), 1) }),
                new FamilySnapshot("sm_ok", MetricKind.Counter, "", new[] { SeriesSnapshot.ForValue(L(), 1) }),
            });
            Assert.AreEqual("# TYPE sm_ok counter\nsm_ok 1\n", PrometheusFormatter.Format(s));
        }

        [Test]
        public void TheExpositionCanBeReadBackExactly_EvenWithHostileLabelValues()
        {
            var rnd = new Random(99);
            string alphabet = "ab \"\\\n\t,={}#" + (char)0xE9 + (char)0x65E5 + (char)0x202e + (char)1;
            MetricsRegistry r = TelemetryTestKit.NewRegistry();
            var expected = new Dictionary<string, double>();
            for (int i = 0; i < 400; i++)
            {
                var chars = new char[rnd.Next(0, 20)];
                for (int k = 0; k < chars.Length; k++)
                    chars[k] = alphabet[rnd.Next(alphabet.Length)];
                string raw = new string(chars);
                string escaped = raw.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n");
                r.Counter("sm_rt_total{a=\"" + escaped + "\"}", "round trip").Inc(i + 1);
            }
            MetricSnapshot snap = r.Snapshot();
            string text = PrometheusFormatter.Format(snap);
            List<PromSample> samples = PromText.Parse(text);
            FamilySnapshot f = snap.Find("sm_rt_total");
            var read = samples.Where(x => x.Name == "sm_rt_total").ToList();
            Assert.AreEqual(f.Series.Count, read.Count);
            foreach (SeriesSnapshot s in f.Series)
            {
                PromSample match = read.Single(x => x.Labels.Count == 1 && x.Labels["a"] == s.LabelValue("a"));
                Assert.AreEqual(s.Value, match.Value);
            }
        }

        [Test]
        public void ARegistryExpositionIsWellFormed_EveryLineParses_HistogramsAreConsistent()
        {
            MetricsRegistry r = TelemetryTestKit.NewRegistry();
            r.Counter("sm_a_total{op=\"x\"}", "A").Inc(7);
            r.Gauge("sm_b", "B").Set(-1.5);
            var h = r.Histogram("sm_c_seconds{op=\"y\"}", "C");
            var rnd = new Random(5);
            for (int i = 0; i < 1000; i++)
                h.Observe(rnd.NextDouble() * 3);
            List<PromSample> samples = PromText.Parse(PrometheusFormatter.Format(r.Snapshot()));
            Assert.Greater(samples.Count, 20);
            double last = -1;
            double inf = double.NaN;
            foreach (PromSample s in samples.Where(x => x.Name == "sm_c_seconds_bucket"))
            {
                Assert.GreaterOrEqual(s.Value, last, "cumulative buckets never decrease");
                last = s.Value;
                if (s.Labels["le"] == "+Inf")
                    inf = s.Value;
            }
            Assert.AreEqual(1000, inf);
            Assert.AreEqual(1000, samples.Single(x => x.Name == "sm_c_seconds_count").Value);
            Assert.AreEqual(inf, samples.Single(x => x.Name == "sm_c_seconds_count").Value);
        }

        // ---- the JSON writer ----

        [Test]
        public void JsonWriterEscapesAndNests()
        {
            var w = new JsonWriter();
            w.BeginObject();
            w.Name("s").String("q\" b\\ n\n r\r t\t " + (char)1 + (char)0x1f + (char)0x7f + (char)0x2028 + (char)0xD800 + (char)0xE9 + (char)0x65E5 + char.ConvertFromUtf32(0x1F600));
            w.Name("n").Number(1.5);
            w.Name("i").Number(-7L);
            w.Name("b").Bool(true);
            w.Name("z").Null();
            w.Name("a").BeginArray().Number(1L).String("x").BeginObject().EndObject().BeginArray().EndArray().EndArray();
            w.Name("nan").Number(double.NaN);
            w.EndObject();
            string json = w.ToString();
            JsonValue v = MiniJson.Parse(json);
            string expected = "q\" b\\ n\n r\r t\t " + (char)1 + (char)0x1f + (char)0x7f + (char)0x2028 + (char)0xFFFD + (char)0xE9 + (char)0x65E5 + char.ConvertFromUtf32(0x1F600);
            Assert.AreEqual(expected, v.Get("s").String, "what the writer wrote reads back as the same text (a lone surrogate became U+FFFD)");
            foreach (char c in json)
                Assert.IsTrue(c >= 0x20 && c != 0x7f && c != 0x2028, "no raw control character in " + (int)c);
            Assert.AreEqual(JsonKind.Null, v.Get("nan").Kind);
            Assert.AreEqual(4, v.Get("a").Items.Count);
        }

        [Test]
        public void JsonWriterMisuseThrows_NotCorruptsSilently()
        {
            Assert.Throws<InvalidOperationException>(() => new JsonWriter().EndObject());
            Assert.Throws<InvalidOperationException>(() => new JsonWriter().Name("x"));
            Assert.Throws<InvalidOperationException>(() => new JsonWriter().BeginObject().String("no name").ToString());
            Assert.Throws<InvalidOperationException>(() => new JsonWriter().BeginArray().EndObject());
            Assert.Throws<InvalidOperationException>(() => new JsonWriter().BeginObject().Name("a").EndObject());
            var deep = new JsonWriter();
            Assert.Throws<InvalidOperationException>(() =>
            {
                for (int i = 0; i < 100; i++)
                    deep.BeginArray();
            });
        }

        // ---- a strict reader of the text format, used only to check the writer ----

        internal sealed class PromSample
        {
            public string Name;
            public Dictionary<string, string> Labels = new Dictionary<string, string>();
            public double Value;
        }

        internal static class PromText
        {
            public static List<PromSample> Parse(string text)
            {
                Assert.IsTrue(text.Length == 0 || text.EndsWith("\n", StringComparison.Ordinal), "every line ends with a newline");
                var samples = new List<PromSample>();
                var types = new Dictionary<string, string>();
                foreach (string line in text.Split('\n').Take(text.Split('\n').Length - 1))
                {
                    Assert.IsTrue(line.Length > 0, "no blank lines");
                    if (line.StartsWith("# HELP ", StringComparison.Ordinal))
                    {
                        Assert.IsTrue(line.IndexOf(' ', 7) > 0 || line.Length > 7);
                        continue;
                    }
                    if (line.StartsWith("# TYPE ", StringComparison.Ordinal))
                    {
                        string[] p = line.Substring(7).Split(' ');
                        Assert.AreEqual(2, p.Length, line);
                        Assert.IsTrue(p[1] == "counter" || p[1] == "gauge" || p[1] == "histogram", line);
                        types[p[0]] = p[1];
                        continue;
                    }
                    if (line.StartsWith("#", StringComparison.Ordinal))
                        continue;
                    var s = new PromSample();
                    int i = 0;
                    while (i < line.Length && line[i] != '{' && line[i] != ' ')
                        i++;
                    s.Name = line.Substring(0, i);
                    Assert.IsTrue(MetricNameParser.IsValidFamilyName(s.Name), line);
                    string family = s.Name;
                    foreach (string suffix in new[] { "_bucket", "_sum", "_count" })
                        if (family.EndsWith(suffix, StringComparison.Ordinal) && types.ContainsKey(family.Substring(0, family.Length - suffix.Length)))
                            family = family.Substring(0, family.Length - suffix.Length);
                    Assert.IsTrue(types.ContainsKey(family), "a TYPE line comes before the samples of " + s.Name);
                    if (i < line.Length && line[i] == '{')
                    {
                        i++;
                        while (true)
                        {
                            if (line[i] == '}')
                            {
                                i++;
                                break;
                            }
                            int eq = line.IndexOf('=', i);
                            string key = line.Substring(i, eq - i);
                            Assert.IsTrue(MetricNameParser.IsValidLabelKey(key), line);
                            Assert.AreEqual('"', line[eq + 1], line);
                            i = eq + 2;
                            var v = new StringBuilder();
                            while (line[i] != '"')
                            {
                                if (line[i] == '\\')
                                {
                                    i++;
                                    v.Append(line[i] == 'n' ? '\n' : line[i]);
                                    Assert.IsTrue(line[i] == 'n' || line[i] == '\\' || line[i] == '"', "only the three defined escapes: " + line);
                                }
                                else
                                    v.Append(line[i]);
                                i++;
                            }
                            i++;
                            s.Labels[key] = v.ToString();
                            if (line[i] == ',')
                                i++;
                        }
                    }
                    Assert.AreEqual(' ', line[i], line);
                    string num = line.Substring(i + 1);
                    s.Value = num == "NaN" ? double.NaN : num == "+Inf" ? double.PositiveInfinity : num == "-Inf" ? double.NegativeInfinity : double.Parse(num, NumberStyles.Float, CultureInfo.InvariantCulture);
                    samples.Add(s);
                }
                return samples;
            }
        }
    }

    /// <summary>The configuration-file JSON parser.</summary>
    public class TelemetryMiniJsonTests
    {
        [Test]
        public void ParsesEveryKindOfValue()
        {
            JsonValue v = MiniJson.Parse(" {\"a\": [1, -2.5, 1e3, 1E-2, 0, true, false, null, \"x\"], \"b\": {\"c\": {}}, \"d\": []} ");
            Assert.AreEqual(JsonKind.Object, v.Kind);
            JsonValue a = v.Get("a");
            Assert.AreEqual(9, a.Items.Count);
            Assert.AreEqual(1, a.Items[0].Number);
            Assert.AreEqual(-2.5, a.Items[1].Number);
            Assert.AreEqual(1000, a.Items[2].Number);
            Assert.AreEqual(0.01, a.Items[3].Number);
            Assert.IsTrue(a.Items[5].Bool);
            Assert.IsFalse(a.Items[6].Bool);
            Assert.AreEqual(JsonKind.Null, a.Items[7].Kind);
            Assert.AreEqual("x", a.Items[8].String);
            Assert.AreEqual(0, v.Get("b").Get("c").Members.Count);
            Assert.AreEqual(0, v.Get("d").Items.Count);
            Assert.IsNull(v.Get("nothing"));
        }

        [Test]
        public void StringEscapesAreDecoded()
        {
            // written with numeric characters, so no escape sequence has to survive an editor
            string json = "\"a\\\"b\\\\c\\/d\\b\\f\\n\\r\\t\\u0041\\u00e9\\ud83d\\ude00\"";
            string expected = "a\"b\\c/d" + "\b\f\n\r\t" + "A" + (char)0xE9 + char.ConvertFromUtf32(0x1F600);
            Assert.AreEqual(expected, MiniJson.Parse(json).String);
            Assert.AreEqual("a" + (char)0xFFFD + "b", MiniJson.Parse("\"a\\ud800b\"").String, "a lone high surrogate");
            Assert.AreEqual("a" + (char)0xFFFD + "b", MiniJson.Parse("\"a\\udc00b\"").String, "a lone low surrogate");
            Assert.AreEqual("a" + (char)0xFFFD + "A", MiniJson.Parse("\"a\\ud800\\u0041\"").String, "a high surrogate followed by something else");
        }

        [TestCase("")]
        [TestCase("   ")]
        [TestCase("{")]
        [TestCase("}")]
        [TestCase("[1,]")]
        [TestCase("{\"a\":1,}")]
        [TestCase("{\"a\" 1}")]
        [TestCase("{a:1}")]
        [TestCase("{'a':1}")]
        [TestCase("{\"a\":1 \"b\":2}")]
        [TestCase("{\"a\":1,\"a\":2}")]
        [TestCase("[1 2]")]
        [TestCase("01")]
        [TestCase("-")]
        [TestCase("1.")]
        [TestCase(".5")]
        [TestCase("1e")]
        [TestCase("+1")]
        [TestCase("1e999")]
        [TestCase("NaN")]
        [TestCase("Infinity")]
        [TestCase("tru")]
        [TestCase("truee")]
        [TestCase("nul")]
        [TestCase("\"abc")]
        [TestCase("\"a\\x\"")]
        [TestCase("\"a\\u12\"")]
        [TestCase("\"a\\u12zz\"")]
        [TestCase("1 2")]
        [TestCase("{} {}")]
        [TestCase("// comment\n{}")]
        [TestCase("{\"a\":1} // comment")]
        [TestCase("/* c */ {}")]
        public void InvalidDocumentsAreRefusedWithAParseException(string json)
        {
            Assert.Throws<JsonParseException>(() => MiniJson.Parse(json));
            Assert.IsFalse(MiniJson.TryParse(json, out JsonValue v, out string error));
            Assert.IsNull(v);
            StringAssert.Contains("line", error);
        }

        [Test]
        public void ARawControlCharacterInAStringIsRefused()
        {
            Assert.Throws<JsonParseException>(() => MiniJson.Parse("\"a" + (char)10 + "b\""));
            Assert.Throws<JsonParseException>(() => MiniJson.Parse("\"a" + (char)0 + "b\""));
            Assert.AreEqual("a\u0001b".Length, MiniJson.Parse("\"a\\u0001b\"").String.Length);
        }

        [Test]
        public void ErrorsSayWhereTheyAre()
        {
            var e = Assert.Throws<JsonParseException>(() => MiniJson.Parse("{\n  \"a\": 1,\n  \"b\": oops\n}"));
            Assert.AreEqual(3, e.Line);
            Assert.AreEqual(8, e.Column);
            e = Assert.Throws<JsonParseException>(() => MiniJson.Parse("{\"a\":1,\n\"a\":2}"));
            Assert.AreEqual(2, e.Line);
            StringAssert.Contains("Duplicate", e.Message);
            JsonValue v = MiniJson.Parse("{\n  \"x\": [\n    7\n  ]\n}");
            Assert.AreEqual(2, v.Members[0].Line);
            Assert.AreEqual(3, v.Members[0].Column);
            Assert.AreEqual(3, v.Get("x").Items[0].Line);
            Assert.AreEqual(5, v.Get("x").Items[0].Column);
        }

        [Test]
        public void ALeadingByteOrderMarkIsSkipped()
        {
            Assert.AreEqual(1, MiniJson.Parse((char)0xFEFF + "{\"a\":1}").Get("a").Number);
        }

        [Test]
        public void LimitsAreEnforced()
        {
            string ok = new string('[', MiniJson.MaxDepth) + new string(']', MiniJson.MaxDepth);
            Assert.DoesNotThrow(() => MiniJson.Parse(ok));
            string deep = new string('[', MiniJson.MaxDepth + 1) + new string(']', MiniJson.MaxDepth + 1);
            Assert.Throws<JsonParseException>(() => MiniJson.Parse(deep));
            string veryDeep = new string('[', 100_000);
            Assert.Throws<JsonParseException>(() => MiniJson.Parse(veryDeep), "a hostile nesting depth must not overflow the stack");
            Assert.Throws<JsonParseException>(() => MiniJson.Parse("\"" + new string('a', MiniJson.MaxChars) + "\""));
            string many = "[" + string.Join(",", Enumerable.Repeat("1", MiniJson.MaxNodes + 10)) + "]";
            Assert.Throws<JsonParseException>(() => MiniJson.Parse(many));
            Assert.Throws<JsonParseException>(() => MiniJson.Parse("1" + new string('0', 100)));
        }

        [Test]
        public void FuzzedDocumentsNeverThrowAnythingButAParseException_AndFinishFast()
        {
            var rnd = new Random(31337);
            string seed = "{\"version\":1,\"targets\":[{\"id\":\"a\",\"metric\":\"sm_x\",\"labels\":{\"k\":\"v\"},\"statistic\":\"p99\",\"threshold\":2.5e0,\"ok\":true,\"n\":null,\"s\":\"x\\u00e9\\n\"}]}";
            string chars = "{}[]\",:\\ \n0123456789.eE+-truefalsnl" + (char)0xE9 + (char)0 + (char)0xD800;
            int accepted = 0;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            for (int n = 0; n < 40_000; n++)
            {
                var sb = new StringBuilder(seed);
                for (int m = rnd.Next(0, 5); m > 0 && sb.Length > 0; m--)
                {
                    int pos = rnd.Next(sb.Length);
                    switch (rnd.Next(4))
                    {
                        case 0: sb.Remove(pos, 1); break;
                        case 1: sb.Insert(pos, chars[rnd.Next(chars.Length)]); break;
                        case 2: sb[pos] = chars[rnd.Next(chars.Length)]; break;
                        default: sb.Remove(pos, Math.Min(sb.Length - pos, rnd.Next(1, 20))); break;
                    }
                }
                try
                {
                    MiniJson.Parse(sb.ToString());
                    accepted++;
                }
                catch (JsonParseException)
                {
                }
            }
            Assert.Greater(accepted, 100, "the fuzzer must also produce valid documents");
            Assert.Less(sw.Elapsed.TotalSeconds, 30, "bounded work per document");
        }

        [Test]
        public void PureGarbageNeverThrowsAnythingButAParseException()
        {
            var rnd = new Random(8);
            for (int n = 0; n < 20_000; n++)
            {
                var chars = new char[rnd.Next(0, 200)];
                for (int i = 0; i < chars.Length; i++)
                    chars[i] = (char)rnd.Next(0, 0x300);
                try
                {
                    MiniJson.Parse(new string(chars));
                }
                catch (JsonParseException)
                {
                }
            }
            Assert.Pass();
        }
    }
}
#endif
