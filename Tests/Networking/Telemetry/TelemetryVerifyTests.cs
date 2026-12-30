#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using GameNet.Diagnostics;
using GameNet.Telemetry;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// ADVERSARIAL VERIFICATION of the Telemetry module (engineering quality lens). Every test here asserts the behaviour a professional online-game operator needs; a test that FAILS documents a defect in the module under
    /// test (the production code is not edited by the verifier). Test names start with Verify_. Self-contained: nothing here depends on another test file.
    /// </summary>
    public class TelemetryVerifyTests
    {
        // ------------------------------------------------------------------------------------------------ helpers

        private static readonly MethodInfo TotalAllocated = typeof(GC).GetMethod("GetTotalAllocatedBytes", new[] { typeof(bool) });

        /// <summary>Bytes allocated by the whole process so far (every thread); falls back to the managed heap size where the runtime has no such call (Unity).</summary>
        private static long ProcessAllocated()
        {
            if (TotalAllocated != null)
                return (long)TotalAllocated.Invoke(null, new object[] { true });
            return GC.GetTotalMemory(false);
        }

        private static int StatusOf(string reply)
        {
            if (reply == null || reply.Length < 12 || !reply.StartsWith("HTTP/1.", StringComparison.Ordinal))
                return 0;
            int code;
            return int.TryParse(reply.Substring(9, 3), NumberStyles.None, CultureInfo.InvariantCulture, out code) ? code : 0;
        }

        /// <summary>Sends exactly <paramref name="request"/> and reads until the server closes (or the timeout). Returns "" when nothing came back.</summary>
        private static string Raw(int port, string request, int timeoutMs = 5000)
        {
            try
            {
                using (var c = new TcpClient())
                {
                    c.Connect(IPAddress.Loopback, port);
                    c.ReceiveTimeout = timeoutMs;
                    c.SendTimeout = timeoutMs;
                    NetworkStream ns = c.GetStream();
                    byte[] b = Encoding.ASCII.GetBytes(request);
                    ns.Write(b, 0, b.Length);
                    var ms = new MemoryStream();
                    var buf = new byte[8192];
                    try
                    {
                        int n;
                        while ((n = ns.Read(buf, 0, buf.Length)) > 0)
                            ms.Write(buf, 0, n);
                    }
                    catch (IOException)
                    {
                    }
                    return Encoding.UTF8.GetString(ms.ToArray());
                }
            }
            catch (SocketException)
            {
                return "";
            }
        }

        private static string RepoRoot([CallerFilePath] string here = "")
        {
            string dir = string.IsNullOrEmpty(here) ? null : Path.GetDirectoryName(here);
            for (int depth = 0; depth < 12 && !string.IsNullOrEmpty(dir); depth++)
            {
                if (Directory.Exists(Path.Combine(dir, "Networking", "Core")))
                    return dir;
                dir = Path.GetDirectoryName(dir);
            }
            string env = Environment.GetEnvironmentVariable("SM_REPO_ROOT");
            return !string.IsNullOrEmpty(env) && Directory.Exists(Path.Combine(env, "Networking", "Core")) ? env : null;
        }

        private static LoopbackStatusServer StartServer(MetricsRegistry registry, HealthModel health, Action<StatusServerOptions> configure = null)
        {
            var o = new StatusServerOptions { Enabled = true };
            configure?.Invoke(o);
            var s = new LoopbackStatusServer(o, registry.Snapshot, health, registry, null);
            Assert.IsTrue(s.Start(), "the status server must start");
            return s;
        }

        // ------------------------------------------------------------------------------------------------ health: liveness and readiness must stay independent of a stuck check

        [Test]
        public void Verify_Readiness_AHungCheckDoesNotFreezeTheAnswerAtReady()
        {
            // The database check blocks (the usual way a database outage shows up). The model hands every later caller "the previous answer" for as long as the check is stuck, and that
            // answer is READY: the node keeps receiving players while its database is gone.
            long now = 1000;
            var health = new HealthModel(() => Interlocked.Read(ref now), 30_000, 250);
            int calls = 0;
            var release = new ManualResetEventSlim(false);
            var inCheck = new ManualResetEventSlim(false);
            health.AddCheck("database_reachable", () =>
            {
                if (Interlocked.Increment(ref calls) == 1)
                    return HealthCheckResult.Healthy;
                inCheck.Set();
                release.Wait();
                return HealthCheckResult.Healthy;
            });
            Assert.IsTrue(health.Readiness().Ready, "the first evaluation is healthy");
            Interlocked.Add(ref now, 1000); // the 250 ms cache has expired
            var prober = new Thread(() => health.Readiness()) { IsBackground = true, Name = "verify-prober" };
            prober.Start();
            try
            {
                Assert.IsTrue(inCheck.Wait(5000), "the second evaluation must reach the check");
                Interlocked.Add(ref now, 10 * 60 * 1000); // ten minutes pass while the check is stuck
                ReadinessReport report = health.Readiness();
                Assert.IsFalse(report.Ready, "ten minutes after the last real answer the model still says READY (its report is " + (Interlocked.Read(ref now) - report.AtMs) / 1000 + " s old): a stuck check must make readiness fail, not freeze it");
            }
            finally
            {
                release.Set();
                prober.Join(5000);
            }
        }

        [Test]
        public void Verify_Liveness_DoesNotDependOnAReadinessCheckThatBlocks()
        {
            // DESIGN: /healthz is the only probe an orchestrator may RESTART on, and it must never depend on a dependency (the database). The sampler thread beats the heartbeat and then, on the same
            // thread, publishes readiness, which runs the pull checks. A check that blocks therefore stops the heartbeat and, after the stale limit, /healthz answers 503: the restart-on-database-blip
            // failure the design says it avoids.
            long now = 1000;
            var health = new HealthModel(() => Interlocked.Read(ref now), 30_000, 0);
            var registry = new MetricsRegistry();
            var release = new ManualResetEventSlim(false);
            var inCheck = new ManualResetEventSlim(false);
            health.AddCheck("database_reachable", () =>
            {
                inCheck.Set();
                release.Wait();
                return HealthCheckResult.Healthy;
            });
            var reading = new ProcessReading { GcHeapBytes = 1 };
            var sampler = new ProcessSampler(registry, health, null, new ProcessSamplerOptions { IntervalMs = 100, ClockMs = () => Interlocked.Read(ref now) }, () => reading);
            var tick = new Thread(() => sampler.SampleOnce()) { IsBackground = true, Name = "verify-sampler" };
            tick.Start();
            try
            {
                Assert.IsTrue(inCheck.Wait(5000), "the sampler tick must reach the readiness check");
                Interlocked.Add(ref now, 60_000); // a minute of a stuck dependency
                Assert.IsTrue(health.IsAlive, "the process is perfectly alive (only its database check is stuck), but liveness went false: a liveness probe would restart it");
            }
            finally
            {
                release.Set();
                tick.Join(5000);
            }
        }

        [Test]
        public void Verify_StatusServer_StuckReadinessChecksCannotStarveTheLivenessProbe()
        {
            // The very first evaluation hangs (database down at start-up), so there is no previous answer to hand out and every /readyz caller blocks inside the model for good. A readiness probe every few
            // seconds then fills all connection slots, and /healthz is answered 503 "busy": the liveness probe fails because READINESS is stuck.
            var registry = new MetricsRegistry();
            var health = new HealthModel(null, 30_000, 0);
            var release = new ManualResetEventSlim(false);
            var inCheck = new ManualResetEventSlim(false);
            health.AddCheck("database_reachable", () =>
            {
                inCheck.Set();
                release.Wait();
                return HealthCheckResult.Healthy;
            });
            LoopbackStatusServer server = StartServer(registry, health, o => o.MaxConnections = 8);
            var clients = new List<Thread>();
            try
            {
                for (int i = 0; i < 8; i++)
                {
                    var t = new Thread(() => Raw(server.BoundPort, "GET /readyz HTTP/1.0\r\n\r\n", 8000)) { IsBackground = true, Name = "verify-ready-probe" };
                    t.Start();
                    clients.Add(t);
                    if (i == 0)
                        Assert.IsTrue(inCheck.Wait(5000));
                }
                Thread.Sleep(500);
                string live = Raw(server.BoundPort, "GET /healthz HTTP/1.0\r\n\r\n", 3000);
                Assert.AreEqual(200, StatusOf(live), "liveness must answer while readiness is stuck; got: " + (live.Length > 60 ? live.Substring(0, 60) : live).Replace("\r\n", "|"));
            }
            finally
            {
                release.Set();
                foreach (Thread t in clients)
                    t.Join(10_000);
                server.Stop();
            }
        }

        // ------------------------------------------------------------------------------------------------ status server

        [Test]
        public void Verify_StatusServer_RefusesAForeignHostHeader_DnsRebinding()
        {
            // Default configuration: loopback, NO token. A web page the operator visits can make the browser talk to 127.0.0.1:port under the page's own host name (DNS rebinding) and read /status
            // and /metrics: the browser sends "Host: attacker.example". Every local HTTP service has to check the Host header against the names it is reachable under.
            var registry = new MetricsRegistry();
            var health = new HealthModel();
            LoopbackStatusServer server = StartServer(registry, health);
            try
            {
                foreach (string path in new[] { "/status", "/metrics" })
                {
                    string reply = Raw(server.BoundPort, "GET " + path + " HTTP/1.1\r\nHost: attacker.example:" + server.BoundPort + "\r\n\r\n");
                    Assert.GreaterOrEqual(StatusOf(reply), 400, path + " was served to a request for Host: attacker.example");
                }
                // the honest names still work
                Assert.AreEqual(200, StatusOf(Raw(server.BoundPort, "GET /healthz HTTP/1.1\r\nHost: 127.0.0.1:" + server.BoundPort + "\r\n\r\n")));
                Assert.AreEqual(200, StatusOf(Raw(server.BoundPort, "GET /healthz HTTP/1.1\r\nHost: localhost:" + server.BoundPort + "\r\n\r\n")));
            }
            finally
            {
                server.Stop();
            }
        }

        [Test]
        public void Verify_StatusServer_ScrapeBodyIsNotCopiedTwiceForEveryRequest()
        {
            // The class summary says "nothing else is allocated per client". Every scrape allocates the UTF-8 copy of the body and a second array that holds head + body. With a real registry (tens of thousands
            // of series, megabytes of text) that is megabytes of large-object garbage per request, on a process whose main thread is the game loop (Unity's collector is stop-the-world).
            var registry = new MetricsRegistry();
            for (int f = 0; f < 80; f++)
                for (int s = 0; s < 100; s++)
                    registry.Counter("sm_verify_family_" + f.ToString(CultureInfo.InvariantCulture) + "_total{reason=\"r" + s.ToString(CultureInfo.InvariantCulture) + "\"}", "verify").Inc();
            var health = new HealthModel();
            LoopbackStatusServer server = StartServer(registry, health, o => o.MetricsCacheMs = 600_000);
            try
            {
                var rx = new byte[4 * 1024 * 1024];
                byte[] request = Encoding.ASCII.GetBytes("GET /metrics HTTP/1.0\r\n\r\n");
                Func<int> scrape = () =>
                {
                    using (var s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp))
                    {
                        s.Connect(new IPEndPoint(IPAddress.Loopback, server.BoundPort));
                        s.ReceiveTimeout = 5000;
                        s.Send(request);
                        int total = 0, n;
                        while ((n = s.Receive(rx, total, rx.Length - total, SocketFlags.None)) > 0)
                            total += n;
                        return total;
                    }
                };
                int bodyBytes = scrape(); // builds the snapshot and the text once
                scrape();
                Assert.Greater(bodyBytes, 200_000, "the fixture must produce a large body");
                GC.Collect();
                long before = ProcessAllocated();
                const int Requests = 30;
                for (int i = 0; i < Requests; i++)
                    scrape();
                long perRequest = (ProcessAllocated() - before) / Requests;
                Assert.Less(perRequest, bodyBytes / 2, "each scrape of a " + bodyBytes + " byte body allocated " + perRequest + " bytes on the server side: cache the encoded bytes (or stream the cached text) instead of copying it twice per request");
            }
            finally
            {
                server.Stop();
            }
        }

        // ------------------------------------------------------------------------------------------------ registry

        [Test]
        public void Verify_Registry_IdentifierLabelKeysAreDroppedWhateverTheSpelling()
        {
            // The module promises that a label whose KEY names an identifier (account, ip, character...) is dropped. These are the spellings that really appear in code (client ip, device id, steam id...).
            string[] identifierKeys = { "clientip", "remoteip", "peerip", "ipv4", "ipv6", "deviceid", "steamid", "charid", "connid", "hwid", "apikey", "endpoint", "client_endpoint" };
            var leaked = new List<string>();
            foreach (string key in identifierKeys)
            {
                var r = new MetricsRegistry();
                r.Counter("sm_verify_total{" + key + "=\"203.0.113.9\"}", "h").Inc();
                MetricSnapshot snap = r.Snapshot();
                FamilySnapshot fam = snap.Find("sm_verify_total");
                if (fam != null && fam.Series.Any(s => s.Labels.Any(l => l.Key == key)))
                    leaked.Add(key);
            }
            Assert.IsEmpty(leaked, "label keys that name an identifier but were kept (each value would be one series per player until the series cap): " + string.Join(", ", leaked));
        }

        [Test]
        public void Verify_Registry_ANameCachePoisonedWithLabelValuesDoesNotPutLaterNamesOnTheSlowPath()
        {
            // 4096 name strings are cached; past that every call parses the name (allocates) and takes the registry-wide lock. Names whose label values were folded into the overflow series fill the cache
            // with junk, so every metric first used AFTER an attack (or after a few thousand legitimate dynamic names) loses the "one hash lookup" hot path for good.
            var r = new MetricsRegistry(new MetricsRegistryOptions { MaxSeriesPerFamily = 50, MaxCachedNames = 4096 });
            for (int i = 0; i < 6000; i++)
                r.Counter("sm_verify_dropped_total{rpc=\"x" + i.ToString(CultureInfo.InvariantCulture) + "\"}").Inc();
            const string Legit = "sm_verify_later_total{reason=\"ok\"}";
            r.Counter(Legit).Inc();
            Assert.Greater(r.CachedNameCount, 4000, "the fixture must have filled the name cache");
            for (int i = 0; i < 1000; i++)
                r.Counter(Legit).Inc(); // warm up
            GC.Collect();
            long before = ProcessAllocated();
            for (int i = 0; i < 100_000; i++)
                r.Counter(Legit).Inc();
            long perCall = (ProcessAllocated() - before) / 100_000;
            Assert.LessOrEqual(perCall, 8, "a repeated Counter(name) call allocates " + perCall + " bytes once the name cache is full (and takes the global registry lock): overflowed names must not consume cache slots, or the cache must evict");
        }

        [Test]
        public void Verify_Registry_ACounterCannotCollideWithAHistogramSeriesName()
        {
            // The text format has no way to tell the counter sm_verify_latency_seconds_count from the _count series of the histogram sm_verify_latency_seconds: the scrape would contain the sample name twice.
            var r = new MetricsRegistry();
            r.Histogram("sm_verify_latency_seconds", "h").Observe(0.2);
            r.Counter("sm_verify_latency_seconds_count", "h").Inc();
            r.Gauge("sm_verify_latency_seconds_sum", "h").Set(1);
            string text = PrometheusFormatter.Format(r.Snapshot());
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var duplicates = new List<string>();
            foreach (string line in text.Split('\n'))
            {
                if (line.Length == 0 || line[0] == '#')
                    continue;
                int sp = line.LastIndexOf(' ');
                string series = sp < 0 ? line : line.Substring(0, sp);
                if (!seen.Add(series))
                    duplicates.Add(series);
            }
            Assert.IsEmpty(duplicates, "the scrape contains the same series twice: " + string.Join(", ", duplicates));
        }

        // ------------------------------------------------------------------------------------------------ SLO: "nothing measured" must not look like "everything fine"

        [Test]
        public void Verify_Slo_TheDefaultTargetsOnMissingMetricsAreNotIndistinguishableFromHealthy()
        {
            // None of the default SLO metrics except the frame ones is emitted by any code yet (see Verify_Catalog_*): every page-level target is NO DATA, which the monitor publishes as ok=1 and counts as not failing.
            // A dashboard or an alert on sm_slo_targets_failing is green on a server nobody measures. The scrape must say how many targets have no data.
            var r = new MetricsRegistry();
            var monitor = new SloMonitor(SloFile.Default, r);
            SloReport report = monitor.Tick(r.Snapshot());
            int noData = report.Results.Count(x => x.Outcome == SloOutcome.NoData);
            Assert.Greater(noData, 0, "fixture: with an empty registry every target has no data");
            Assert.AreEqual(0, report.Failed, "fixture: no data is not a failure by default");
            string text = PrometheusFormatter.Format(r.Snapshot());
            StringAssert.IsMatch("(?i)no_?data|unmeasured|unknown", text, noData + " of " + report.Results.Count + " SLO targets have no data, and the exposition says nothing about it");
        }

        [Test]
        public void Verify_Slo_TheDefaultFileHasTheNodeDeadAndUnvalidatedCapacityPagesOfDesignCH47()
        {
            // CH47: "page on hub down, node Dead > 2 min, sustained sm_fenced_writes_total, save backlog age, DB down, bad_node_proof > 0 and unvalidated capacity in production". The default slo.json is the single
            // source of the alert rules; two of the paging conditions have a catalogued metric (Planned) and no target at all, so the rule will not exist on the day the metric appears.
            var missing = new List<string>();
            foreach (string metric in new[] { "sm_node_heartbeat_age_seconds", "sm_capacity_validated" })
            {
                Assert.IsNotNull(MetricCatalog.Default.Find(metric), "fixture: " + metric + " must be catalogued");
                if (!SloFile.Default.Targets.Any(t => t.Metric == metric && t.Severity == SloSeverity.Page))
                    missing.Add(metric);
            }
            Assert.IsEmpty(missing, "no page-severity target in SloFile.Default for: " + string.Join(", ", missing));
        }

        // ------------------------------------------------------------------------------------------------ catalog drift outside the scanned folder

        [Test]
        public void Verify_Catalog_EveryMetricNameInUnityRuntimeCodeIsInTheCatalog()
        {
            // The catalog test scans Networking/Core only. Networking/Runtime (the Unity layer) emits metrics too: names built in a variable are "not verifiable" and, being outside the folder, not even listed.
            string root = RepoRoot();
            if (root == null)
                Assert.Ignore("repository root not found");
            string runtime = Path.Combine(root, "Networking", "Runtime");
            Assert.IsTrue(Directory.Exists(runtime));
            var problems = new List<string>();
            var literal = new Regex("\"(sm_[a-z0-9_]+)(\\{[^\"]*)?", RegexOptions.CultureInvariant);
            foreach (string file in Directory.GetFiles(runtime, "*.cs", SearchOption.AllDirectories))
            {
                string[] lines = File.ReadAllLines(file);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i];
                    string trimmed = line.TrimStart();
                    if (trimmed.StartsWith("//", StringComparison.Ordinal) || trimmed.StartsWith("///", StringComparison.Ordinal))
                        continue;
                    foreach (Match m in literal.Matches(line))
                        if (MetricCatalog.Default.Find(m.Groups[1].Value) == null)
                            problems.Add(Path.GetRelativePath(root, file).Replace('\\', '/') + ":" + (i + 1) + " " + m.Groups[1].Value);
                }
            }
            Assert.IsEmpty(problems, "metric names emitted by Unity runtime code that the catalog does not know (the code/catalog agreement test cannot see them):\n" + string.Join("\n", problems));
        }

        [Test]
        public void Verify_Catalog_EveryMetricCallOutsideTheMetricImplementationsNamesItsMetricAsALiteral()
        {
            // The catalog scan can only check a call whose name STARTS with a string literal. A name that comes from a const, a static field, an interpolated string, string.Format or a wrapper method is "not verifiable" and
            // is skipped, and the only guard is "fewer than 25 such calls": mutation experiments (a new metric through a const, a field, a wrapper, string.Format) left the whole catalog suite GREEN. The unverifiable
            // call sites must be pinned to the three files that define Counter/Gauge/Histogram themselves.
            string root = RepoRoot();
            if (root == null)
                Assert.Ignore("repository root not found");
            string core = Path.Combine(root, "Networking", "Core");
            var call = new Regex("\\b(?:Counter|Gauge|Histogram)\\s*\\(\\s*(\\$?@?\"|[^\"\\s)])", RegexOptions.CultureInvariant);
            var offenders = new List<string>();
            foreach (string file in Directory.GetFiles(core, "*.cs", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (rel.EndsWith("Diagnostics/Metrics.cs", StringComparison.Ordinal) || rel.EndsWith("Telemetry/MetricsRegistry.cs", StringComparison.Ordinal) || rel.EndsWith("Telemetry/CatalogCheckedMetrics.cs", StringComparison.Ordinal))
                    continue;
                string text = Regex.Replace(File.ReadAllText(file), "/\\*.*?\\*/", m => new string(' ', m.Length), RegexOptions.Singleline);
                string[] lines = text.Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i];
                    int slashes = line.IndexOf("//", StringComparison.Ordinal);
                    if (slashes >= 0 && line.Substring(0, slashes).Count(c => c == '"') % 2 == 0)
                        line = line.Substring(0, slashes);
                    foreach (Match m in call.Matches(line))
                    {
                        string first = m.Groups[1].Value;
                        bool literal = first == "\"" || first == "@\"";
                        string before = line.Substring(0, m.Index).TrimEnd();
                        bool declaration = before.EndsWith("ICounter", StringComparison.Ordinal) || before.EndsWith("IGauge", StringComparison.Ordinal) || before.EndsWith("IHistogram", StringComparison.Ordinal);
                        if (!literal && !declaration)
                            offenders.Add(rel + ":" + (i + 1) + "  " + line.Trim());
                    }
                }
            }
            Assert.IsEmpty(offenders, "metric calls whose name is not a string literal (the catalog scan cannot check them):\n" + string.Join("\n", offenders));
        }

        [Test]
        public void Verify_Catalog_TheDefaultSloTargetsAreEmittedBySomething()
        {
            // The default SLO file names nine metrics; if the code that should emit one is absent, the target is permanently NO DATA (= pass). The catalog flags those "Planned"; a page-severity target on a
            // Planned metric is a green light on nothing and the file must at least say so.
            var planned = new List<string>();
            foreach (SloTarget t in SloFile.Default.Targets)
            {
                MetricInfo info = MetricCatalog.Default.Find(t.Metric);
                if (info != null && info.Planned && t.Severity == SloSeverity.Page && !t.MissingFails)
                    planned.Add(t.Id + " -> " + t.Metric);
            }
            Assert.IsEmpty(planned, "page-severity SLO targets whose metric no code emits yet and whose 'no data' counts as a pass (they cannot ever fire): " + string.Join("; ", planned));
        }

        // ------------------------------------------------------------------------------------------------ public API clarity

        [Test]
        public void Verify_Api_NoPublicTypeNameIsDeclaredInTwoGameNetNamespaces()
        {
            // Everything compiles into one Unity assembly: two public types with one simple name in two namespaces make every file that imports both namespaces fail with CS0104.
            Type[] types = typeof(MetricsRegistry).Assembly.GetTypes();
            var clashes = types.Where(t => t.IsPublic && !t.IsNested && t.Namespace != null && t.Namespace.StartsWith("GameNet.", StringComparison.Ordinal) && !t.Namespace.StartsWith("GameNet.Tests", StringComparison.Ordinal))
                .GroupBy(t => t.Name)
                .Where(g => g.Select(t => t.Namespace).Distinct().Count() > 1)
                .Select(g => g.Key + " in " + string.Join(" and ", g.Select(t => t.FullName)))
                .ToList();
            Assert.IsEmpty(clashes, string.Join("\n", clashes));
        }
    }
}
#endif
