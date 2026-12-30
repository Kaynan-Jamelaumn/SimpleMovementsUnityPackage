#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using GameNet.Diagnostics;
using GameNet.Telemetry;
using NUnit.Framework;
using TestCompat = SimpleMovements.TestSupport.TestCompat;

namespace GameNet.Tests
{
    /// <summary>
    /// A small scanner for C# source text that finds the metric names passed to <c>Counter(</c>, <c>Gauge(</c> and <c>Histogram(</c>. It understands comments, regular and verbatim strings, char literals and string concatenation:
    /// <c>"sm_x{a=\"" + value + "\"}"</c> becomes the template <c>sm_x{a="x"}</c> (every non-literal operand is replaced by the letter x), which the real name parser then takes apart. A call whose first argument does not START with a
    /// string literal (a variable, a declaration) cannot be checked and is reported as not verifiable.
    /// </summary>
    internal static class TelemetrySourceScanner
    {
        public sealed class MetricCall
        {
            public string File;
            public int Line;
            public MetricKind Kind;
            public string Template;
            public bool Verifiable;
        }

        public static List<MetricCall> Scan(string file, string src)
        {
            var result = new List<MetricCall>();
            int n = src.Length;
            int line = 1;
            int i = 0;
            while (i < n)
            {
                char c = src[i];
                if (c == '\n')
                {
                    line++;
                    i++;
                    continue;
                }
                if (c == '/' && i + 1 < n && src[i + 1] == '/')
                {
                    while (i < n && src[i] != '\n')
                        i++;
                    continue;
                }
                if (c == '/' && i + 1 < n && src[i + 1] == '*')
                {
                    i += 2;
                    while (i + 1 < n && !(src[i] == '*' && src[i + 1] == '/'))
                    {
                        if (src[i] == '\n')
                            line++;
                        i++;
                    }
                    i += 2;
                    continue;
                }
                if (StartsString(src, i))
                {
                    ReadString(src, ref i, ref line, out _);
                    continue;
                }
                if (c == '\'')
                {
                    i++;
                    if (i < n && src[i] == '\\')
                        i += 2;
                    else
                        i++;
                    while (i < n && src[i] != '\'' && src[i] != '\n')
                        i++;
                    i++;
                    continue;
                }
                if (char.IsLetter(c) || c == '_')
                {
                    int start = i;
                    while (i < n && (char.IsLetterOrDigit(src[i]) || src[i] == '_'))
                        i++;
                    string id = src.Substring(start, i - start);
                    if (id == "Counter" || id == "Gauge" || id == "Histogram")
                    {
                        int j = i;
                        while (j < n && (src[j] == ' ' || src[j] == '\t'))
                            j++;
                        if (j < n && src[j] == '(')
                        {
                            int k = j + 1;
                            int argLine = line;
                            ParseFirstArgument(src, ref k, ref argLine, out string template, out bool startsWithLiteral);
                            result.Add(new MetricCall
                            {
                                File = file,
                                Line = line,
                                Kind = id == "Counter" ? MetricKind.Counter : id == "Gauge" ? MetricKind.Gauge : MetricKind.Histogram,
                                Template = template,
                                Verifiable = startsWithLiteral,
                            });
                        }
                    }
                    continue;
                }
                i++;
            }
            return result;
        }

        private static bool StartsString(string s, int i)
        {
            char c = s[i];
            if (c == '"')
                return true;
            if ((c == '@' || c == '$') && i + 1 < s.Length)
            {
                if (s[i + 1] == '"')
                    return true;
                if ((s[i + 1] == '@' || s[i + 1] == '$') && i + 2 < s.Length && s[i + 2] == '"')
                    return true;
            }
            return false;
        }

        /// <summary>Reads the string literal that starts at <paramref name="i"/> and leaves <paramref name="i"/> after it. Returns its text with the escapes decoded.</summary>
        private static string ReadString(string s, ref int i, ref int line, out bool interpolated)
        {
            bool verbatim = false;
            interpolated = false;
            while (s[i] != '"')
            {
                if (s[i] == '@')
                    verbatim = true;
                else if (s[i] == '$')
                    interpolated = true;
                i++;
            }
            i++; // the opening quote
            var sb = new StringBuilder();
            while (i < s.Length)
            {
                char c = s[i];
                if (c == '\n')
                    line++;
                if (verbatim)
                {
                    if (c == '"')
                    {
                        if (i + 1 < s.Length && s[i + 1] == '"')
                        {
                            sb.Append('"');
                            i += 2;
                            continue;
                        }
                        i++;
                        return sb.ToString();
                    }
                    sb.Append(c);
                    i++;
                    continue;
                }
                if (c == '"')
                {
                    i++;
                    return sb.ToString();
                }
                if (c == '\\' && i + 1 < s.Length)
                {
                    char e = s[i + 1];
                    i += 2;
                    switch (e)
                    {
                        case 'n': sb.Append('\n'); break;
                        case 't': sb.Append('\t'); break;
                        case 'r': sb.Append('\r'); break;
                        case '0': sb.Append((char)0); break;
                        default: sb.Append(e); break; // \" \\ \'
                    }
                    continue;
                }
                sb.Append(c);
                i++;
            }
            return sb.ToString();
        }

        private static void ParseFirstArgument(string s, ref int k, ref int line, out string template, out bool startsWithLiteral)
        {
            var sb = new StringBuilder();
            startsWithLiteral = false;
            bool first = true;
            while (k < s.Length)
            {
                char c = s[k];
                if (c == '\n')
                {
                    line++;
                    k++;
                    continue;
                }
                if (c == ' ' || c == '\t' || c == '\r' || c == '+')
                {
                    k++;
                    continue;
                }
                if (c == ')' || c == ',')
                    break;
                if (StartsString(s, k))
                {
                    string text = ReadString(s, ref k, ref line, out bool interpolated);
                    if (interpolated)
                    {
                        sb.Append('x');
                    }
                    else
                    {
                        sb.Append(text);
                        if (first)
                            startsWithLiteral = true;
                    }
                    first = false;
                    continue;
                }
                // an operand: everything up to the next top-level + , or )
                int depth = 0;
                while (k < s.Length)
                {
                    char d = s[k];
                    if (StartsString(s, k))
                    {
                        ReadString(s, ref k, ref line, out _);
                        continue;
                    }
                    if (d == '\'')
                    {
                        k++;
                        if (k < s.Length && s[k] == '\\')
                            k += 2;
                        else
                            k++;
                        while (k < s.Length && s[k] != '\'')
                            k++;
                        k++;
                        continue;
                    }
                    if (d == '(' || d == '[' || d == '{')
                        depth++;
                    else if (d == ')' || d == ']' || d == '}')
                    {
                        if (depth == 0)
                            break;
                        depth--;
                    }
                    else if (depth == 0 && (d == ',' || d == '+'))
                        break;
                    if (d == '\n')
                        line++;
                    k++;
                }
                sb.Append('x');
                first = false;
            }
            template = sb.ToString();
        }
    }

    /// <summary>The metric catalog: its own consistency, the agreement between the catalog and the sources of Networking/Core, and the run-time decorator.</summary>
    public class TelemetryCatalogTests
    {
        private static string FindRepoRoot([CallerFilePath] string here = "")
        {
            var starts = new List<string>();
            try
            {
                starts.Add(TestContext.CurrentContext.TestDirectory);
            }
            catch (Exception)
            {
            }
            if (!string.IsNullOrEmpty(here))
                starts.Add(Path.GetDirectoryName(here));
            starts.Add(Environment.GetEnvironmentVariable("SM_REPO_ROOT"));
            foreach (string start in starts)
            {
                if (string.IsNullOrEmpty(start))
                    continue;
                string dir = start;
                for (int depth = 0; depth < 12 && !string.IsNullOrEmpty(dir); depth++)
                {
                    if (Directory.Exists(Path.Combine(dir, "Networking", "Core")))
                        return dir;
                    dir = Path.GetDirectoryName(dir);
                }
            }
            return null;
        }

        private static List<TelemetrySourceScanner.MetricCall> ScanCore(out string root, out int fileCount)
        {
            root = FindRepoRoot();
            if (root == null)
            {
                Assert.Ignore("the repository root (the folder that holds Networking/Core) was not found from the test assembly, the test source or SM_REPO_ROOT");
            }
            string core = Path.Combine(root, "Networking", "Core");
            var calls = new List<TelemetrySourceScanner.MetricCall>();
            string[] files = Directory.GetFiles(core, "*.cs", SearchOption.AllDirectories);
            fileCount = files.Length;
            foreach (string f in files)
                calls.AddRange(TelemetrySourceScanner.Scan(Path.GetRelativePath(root, f).Replace('\\', '/'), File.ReadAllText(f)));
            return calls;
        }

        // ---- the catalog itself ----

        [Test]
        public void TheCatalogIsInternallyConsistent()
        {
            IReadOnlyList<string> problems = MetricCatalog.Default.Validate();
            Assert.IsEmpty(problems, string.Join("\n", problems));
            Assert.Greater(MetricCatalog.Default.All.Count, 70);
        }

        [Test]
        public void ValidateCatchesABadCatalog()
        {
            var bad = new MetricCatalog(new[]
            {
                new MetricInfo("sm_ok_total", MetricKind.Counter, new[] { "reason" }, "", "help", "sli", "owner", false),
                new MetricInfo("sm_ok_total", MetricKind.Counter, new string[0], "", "help", "sli", "owner", false),
                new MetricInfo("sm_account_total", MetricKind.Counter, new[] { "account" }, "", "help", "sli", "owner", false),
                new MetricInfo("sm_noname", MetricKind.Counter, new string[0], "", "help", "sli", "owner", false),
                new MetricInfo("sm_gauge_total", MetricKind.Gauge, new string[0], "", "help", "sli", "owner", false),
                new MetricInfo("other_total", MetricKind.Counter, new string[0], "", "help", "sli", "owner", false),
                new MetricInfo("sm_time_seconds", MetricKind.Histogram, new string[0], "ms", "help", "sli", "owner", false),
                new MetricInfo("sm_nohelp_total", MetricKind.Counter, new string[0], "", "", "sli", "owner", false),
                new MetricInfo("sm_nosli_total", MetricKind.Counter, new string[0], "", "help", "", "owner", false),
                new MetricInfo("sm bad", MetricKind.Counter, new string[0], "", "help", "sli", "owner", false),
                new MetricInfo("sm_le_ms", MetricKind.Histogram, new[] { "le" }, "ms", "help", "sli", "owner", false),
            });
            string all = string.Join("\n", bad.Validate());
            StringAssert.Contains("listed twice", all);
            StringAssert.Contains("'account' names an identifier", all);
            StringAssert.Contains("sm_noname: a counter's name ends in _total", all);
            StringAssert.Contains("sm_gauge_total: only counters end in _total", all);
            StringAssert.Contains("other_total: metric names start with sm_", all);
            StringAssert.Contains("sm_time_seconds: the name says seconds", all);
            StringAssert.Contains("sm_nohelp_total: no help text", all);
            StringAssert.Contains("sm_nosli_total: says nothing about the SLI", all);
            StringAssert.Contains("sm bad: not a valid metric name", all);
            StringAssert.Contains("'le' is the bucket label", all);
        }

        [Test]
        public void CheckFindsEveryKindOfProblem()
        {
            MetricCatalog c = MetricCatalog.Default;
            Assert.IsEmpty(c.Check("sm_rpc_dropped_total{rpc=\"inventory.move\"}", MetricKind.Counter));
            Assert.IsEmpty(c.Check("sm_guard_connections", MetricKind.Gauge));
            Assert.AreEqual(CatalogProblemKind.UnknownName, c.Check("sm_not_a_metric_total", MetricKind.Counter).Single().Kind);
            Assert.AreEqual(CatalogProblemKind.KindMismatch, c.Check("sm_guard_connections", MetricKind.Counter).Single().Kind);
            Assert.AreEqual(CatalogProblemKind.UnknownLabel, c.Check("sm_rpc_dropped_total{reason=\"x\"}", MetricKind.Counter).Single().Kind);
            Assert.AreEqual(CatalogProblemKind.UnknownLabel, c.Check("sm_guard_kicks_total{rpc=\"x\"}", MetricKind.Counter).Single().Kind, "a label on a metric that has none");
            IReadOnlyList<CatalogProblem> ident = c.Check("sm_rpc_dropped_total{rpc=\"x\",account=\"bob\"}", MetricKind.Counter);
            Assert.AreEqual(1, ident.Count);
            StringAssert.Contains("identifier", ident[0].Message);
            Assert.AreEqual(CatalogProblemKind.Malformed, c.Check("sm_rpc_dropped_total{rpc=", MetricKind.Counter).Single().Kind);
            Assert.AreEqual(CatalogProblemKind.Malformed, c.Check(null, MetricKind.Counter).Single().Kind);
        }

        [Test]
        public void TheMarkdownTableHasOneRowPerMetric()
        {
            string md = MetricCatalog.Default.ToMarkdown();
            string[] lines = md.TrimEnd('\n').Split('\n');
            Assert.AreEqual(MetricCatalog.Default.All.Count + 2, lines.Length);
            foreach (string l in lines)
            {
                Assert.IsTrue(l.StartsWith("|", StringComparison.Ordinal) && l.EndsWith("|", StringComparison.Ordinal), l);
                Assert.AreEqual(8, l.Count(ch => ch == '|'), "seven columns: " + l);
            }
            StringAssert.Contains("| `sm_rpc_dropped_total` | counter | rpc | - | emitted |", md);
            StringAssert.Contains("| `sm_fenced_writes_total` | counter | - | - | planned |", md);
        }

        [Test]
        public void TheDefaultSloFileNamesOnlyCataloguedMetrics_OfTheRightType()
        {
            IReadOnlyList<string> problems = SloFile.Default.Validate(MetricCatalog.Default);
            Assert.IsEmpty(problems, string.Join("\n", problems));
        }

        // ---- the sources and the catalog agree ----

        [Test]
        public void EveryMetricNameInTheSourcesIsInTheCatalog_WithOnlyAllowedLabels()
        {
            List<TelemetrySourceScanner.MetricCall> calls = ScanCore(out string root, out int files);
            Assert.Greater(files, 20, "the scan must see the modules: " + root);
            var problems = new List<string>();
            int checkedCalls = 0;
            foreach (TelemetrySourceScanner.MetricCall call in calls)
            {
                if (!call.Verifiable)
                    continue;
                checkedCalls++;
                foreach (CatalogProblem p in MetricCatalog.Default.Check(call.Template, call.Kind))
                    problems.Add(call.File + ":" + call.Line + ": " + p.Message + "   [" + call.Template + "]");
            }
            TestContext.Out.WriteLine("scanned " + files + " files, " + checkedCalls + " metric call sites with a literal name, " + (calls.Count - checkedCalls) + " not verifiable (variable names)");
            Assert.Greater(checkedCalls, 40, "the scan must find the existing metrics");
            Assert.IsEmpty(problems, "Add the metric to MetricCatalog (Networking/Core/Telemetry/MetricCatalog.cs) or fix the call:\n" + string.Join("\n", problems));
        }

        [Test]
        public void EveryEmittedCatalogEntryIsStillEmittedBySomeCode()
        {
            List<TelemetrySourceScanner.MetricCall> calls = ScanCore(out _, out _);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (TelemetrySourceScanner.MetricCall call in calls)
                if (call.Verifiable && MetricNameParser.TryParse(call.Template, out ParsedMetricName p, out _))
                    seen.Add(p.Family);
            // the Unity layer (Networking/Runtime) emits metrics too: a name there is a string literal anywhere in the line (it is often picked by a conditional), so every "sm_..." literal counts as emitted
            string runtime = Path.Combine(FindRepoRoot() ?? "", "Networking", "Runtime");
            if (Directory.Exists(runtime))
            {
                var literal = new System.Text.RegularExpressions.Regex("\"(sm_[a-z0-9_]+)[\"{]", System.Text.RegularExpressions.RegexOptions.CultureInvariant);
                foreach (string f in Directory.GetFiles(runtime, "*.cs", SearchOption.AllDirectories))
                    foreach (string line in File.ReadAllLines(f))
                    {
                        if (line.TrimStart().StartsWith("//", StringComparison.Ordinal))
                            continue;
                        foreach (System.Text.RegularExpressions.Match m in literal.Matches(line))
                            seen.Add(m.Groups[1].Value);
                    }
            }
            var stale = MetricCatalog.Default.All.Where(m => !m.Planned && !seen.Contains(m.Name)).Select(m => m.Name).ToList();
            Assert.IsEmpty(stale, "catalog entries that no code emits (remove them, or mark them Planned): " + string.Join(", ", stale));
            var nowEmitted = MetricCatalog.Default.All.Where(m => m.Planned && seen.Contains(m.Name)).Select(m => m.Name).ToList();
            if (nowEmitted.Count > 0)
                TestCompat.Warn("these catalog entries are marked Planned but code emits them now (clear the flag): " + string.Join(", ", nowEmitted));
        }

        [Test]
        public void TheCallSitesThatCannotBeCheckedAreFewAndKnown()
        {
            List<TelemetrySourceScanner.MetricCall> calls = ScanCore(out _, out _);
            var dynamic = calls.Where(c => !c.Verifiable).Select(c => c.File + ":" + c.Line + " " + c.Kind + "(" + c.Template + ")").ToList();
            TestContext.Out.WriteLine("not verifiable by the scan (variable names or declarations):\n" + string.Join("\n", dynamic));
            // the decorators and the registry define Counter/Gauge/Histogram themselves, and the helpers pass a name through: a handful, never dozens
            Assert.Less(dynamic.Count, 25, string.Join("\n", dynamic));
        }

        [Test]
        public void EveryMetricTheTelemetryModuleEmitsAtRunTimeIsInTheCatalog()
        {
            // a registry, the sampler with frame statistics and an SLO monitor, the health model, a server with some traffic: every family that appears must be catalogued, as the right type, with allowed labels
            MetricsRegistry r = TelemetryTestKit.NewRegistry();
            var frames = new FrameStats(r);
            for (int i = 0; i < 200; i++)
                frames.RecordFrame(10 + i % 7);
            frames.NoteStall("scene_load", 120);
            frames.NoteStall("a b c", 90);
            var health = new HealthModel();
            health.SetCheck("database_reachable", false, "no_connection");
            var sampler = new ProcessSampler(r, health, frames, new ProcessSamplerOptions { IntervalMs = 100 });
            var monitor = new SloMonitor(SloFile.Default, r);
            sampler.AddTickHandler(() => monitor.Tick(r.Snapshot()));
            sampler.SampleOnce();
            sampler.SampleOnce();
            var checkedMetrics = new CatalogCheckedMetrics(r);
            checkedMetrics.Counter("sm_guard_kicks_total").Inc();
            using (var server = new LoopbackStatusServer(new StatusServerOptions { Enabled = false }, r.Snapshot, health, r))
                Assert.IsFalse(server.Start());

            var problems = new List<string>();
            foreach (FamilySnapshot f in r.Snapshot().Families)
            {
                foreach (SeriesSnapshot s in f.Series)
                {
                    string name = f.Name + "{" + string.Join(",", s.Labels.Select(l => l.Key + "=\"" + l.Value.Replace("\"", "x") + "\"")) + "}";
                    foreach (CatalogProblem p in MetricCatalog.Default.Check(name, f.Kind))
                        problems.Add(p.Message);
                }
            }
            Assert.IsEmpty(problems.Distinct(), string.Join("\n", problems.Distinct()));
            Assert.AreEqual(0, checkedMetrics.UnknownNames + checkedMetrics.UnknownLabels + checkedMetrics.KindMismatches + checkedMetrics.MalformedNames);
        }

        // ---- the scanner itself ----

        [Test]
        public void TheScannerHandlesConcatenationCommentsStringsAndCharLiterals()
        {
            string src = @"
class A {
    void M(IMetrics m, string op, int i)
    {
        // m.Counter(""sm_in_comment_total"").Inc();
        /* m.Gauge(""sm_in_block_comment"") */
        string s = ""m.Counter(\""sm_in_string_total\"")"";
        char q = '""';
        m.Counter(""sm_a_total"", ""help"").Inc();
        m.Counter(""sm_b_total{op=\"""" + op + ""\""}"", ""help"");
        m.Gauge(""sm_c{x=\"""" + Names[(int)i] + ""\"",y=\"""" + Label(op, 3) + ""\""}"");
        m.Histogram(@""sm_d_ms{k=""""v""""}"", ""h"", new[] { 1.0, 2.0 });
        m.Counter(name, help).Inc();
        m.Counter(prefix + ""_total"").Inc();
        m.Counter(
            ""sm_multi_total"" +
            ""{a=\"""" + op + ""\""}"");
        var d = ICounter Counter(string name, string help = """");
    }
}";
            List<TelemetrySourceScanner.MetricCall> calls = TelemetrySourceScanner.Scan("t.cs", src);
            var verifiable = calls.Where(c => c.Verifiable).ToList();
            CollectionAssert.AreEqual(
                new[] { "sm_a_total", "sm_b_total{op=\"x\"}", "sm_c{x=\"x\",y=\"x\"}", "sm_d_ms{k=\"v\"}", "sm_multi_total{a=\"x\"}" },
                verifiable.Select(c => c.Template).ToArray());
            CollectionAssert.AreEqual(
                new[] { MetricKind.Counter, MetricKind.Counter, MetricKind.Gauge, MetricKind.Histogram, MetricKind.Counter },
                verifiable.Select(c => c.Kind).ToArray());
            Assert.AreEqual(9, verifiable[0].Line);
            Assert.AreEqual(3, calls.Count(c => !c.Verifiable), "name, prefix + ..., and the declaration");
            foreach (TelemetrySourceScanner.MetricCall c in verifiable)
                Assert.IsTrue(MetricNameParser.TryParse(c.Template, out _, out _), c.Template);
        }

        // ---- the run-time decorator ----

        [Test]
        public void TheDecoratorCountsUnknownNamesLabelsAndTypes_AndPassesEverythingThrough()
        {
            MetricsRegistry r = TelemetryTestKit.NewRegistry();
            var messages = new List<string>();
            var d = new CatalogCheckedMetrics(r, null, messages.Add);
            ICounter known = d.Counter("sm_guard_kicks_total", "h");
            known.Inc(3);
            d.Counter("sm_rpc_dropped_total{rpc=\"inventory.move\"}").Inc();
            Assert.AreEqual(0, d.UnknownNames + d.UnknownLabels + d.KindMismatches + d.MalformedNames);

            d.Counter("sm_made_up_total").Inc();
            d.Counter("sm_guard_kicks_total{account=\"bob\"}").Inc();
            d.Counter("sm_rpc_dropped_total{reason=\"x\"}").Inc();
            d.Gauge("sm_guard_kicks_total").Set(1);
            d.Counter("sm_broken{").Inc();
            Assert.AreEqual(1, d.UnknownNames);
            Assert.AreEqual(2, d.UnknownLabels);
            Assert.AreEqual(1, d.KindMismatches);
            Assert.AreEqual(1, d.MalformedNames);
            Assert.AreEqual(5, messages.Count);
            Assert.AreEqual(5, d.Violations.Count);
            // the same bad name again is not counted again
            d.Counter("sm_made_up_total").Inc();
            Assert.AreEqual(1, d.UnknownNames);

            // the wrapped registry got everything, and the counts are visible there
            Assert.AreEqual(3 + 1, TelemetryTestKit.Value(r, "sm_guard_kicks_total"), "the decorator never changes what is recorded (the identifier label was dropped by the registry)");
            Assert.AreEqual(1, TelemetryTestKit.Value(r, "sm_metric_catalog_violation_total", "kind", "unknown_name"));
            Assert.AreEqual(2, TelemetryTestKit.Value(r, "sm_metric_catalog_violation_total", "kind", "unknown_label"));
            Assert.AreEqual(1, TelemetryTestKit.Value(r, "sm_metric_catalog_violation_total", "kind", "kind_mismatch"));
            Assert.AreEqual(1, TelemetryTestKit.Value(r, "sm_metric_catalog_violation_total", "kind", "malformed"));
        }

        [Test]
        public void TheDecoratorReturnsTheVeryHandleOfTheWrappedMetrics()
        {
            MetricsRegistry r = TelemetryTestKit.NewRegistry();
            var d = new CatalogCheckedMetrics(r);
            Assert.AreSame(r.Counter("sm_guard_kicks_total"), d.Counter("sm_guard_kicks_total"));
            Assert.AreSame(r.Gauge("sm_guard_connections"), d.Gauge("sm_guard_connections"));
            Assert.AreSame(r.Histogram("sm_frame_time_ms"), d.Histogram("sm_frame_time_ms"));
        }

        [Test]
        public void TheDecoratorOverNullMetricsAndWithACallbackThatThrowsStillWorks()
        {
            var d = new CatalogCheckedMetrics(NullMetrics.Instance, null, m => throw new InvalidOperationException("boom"));
            Assert.DoesNotThrow(() => d.Counter("sm_nothing_total").Inc());
            Assert.AreEqual(1, d.UnknownNames);
            Assert.DoesNotThrow(() => new CatalogCheckedMetrics(null).Counter(null));
        }

        [Test]
        public void TheDecoratorIsBoundedAgainstInventedNames_AndThreadSafe()
        {
            MetricsRegistry r = TelemetryTestKit.NewRegistry();
            var d = new CatalogCheckedMetrics(r);
            var threads = new List<Thread>();
            for (int t = 0; t < 8; t++)
            {
                int id = t;
                var th = new Thread(() =>
                {
                    for (int i = 0; i < 20_000; i++)
                        d.Counter("sm_invented_" + id + "_" + i + "_total").Inc();
                });
                threads.Add(th);
                th.Start();
            }
            foreach (Thread th in threads)
                Assert.IsTrue(th.Join(60_000));
            Assert.AreEqual(8 * 20_000, d.UnknownNames, "every distinct unknown name is counted once");
            Assert.LessOrEqual(d.Violations.Count, 64);
            Assert.LessOrEqual(r.FamilyCount, 512);
        }
    }
}
#endif
