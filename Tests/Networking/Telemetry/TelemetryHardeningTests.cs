#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using GameNet.Diagnostics;
using GameNet.Telemetry;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// Tests of the fixes for the engineering verification of the Telemetry module (see TelemetryVerifyTests for the repro tests): a stuck readiness check, the heartbeat that never waits for user code, the Host header, the
    /// cached scrape bytes, the evictable name cache, histogram series name collisions, identifier label spellings and the SLO file that says how many of its targets measure nothing. Self-contained apart from TelemetryTestKit.
    /// </summary>
    public class TelemetryHardeningTests
    {
        private static readonly System.Reflection.MethodInfo TotalAllocated = typeof(GC).GetMethod("GetAllocatedBytesForCurrentThread", Type.EmptyTypes);

        /// <summary>Bytes allocated by the current thread so far (reflection: the call does not exist in Unity's profile); -1 where the runtime cannot say.</summary>
        private static long ThreadAllocated() => TotalAllocated != null ? (long)TotalAllocated.Invoke(null, null) : -1;

        private static string Raw(int port, string request, int timeoutMs = 5000)
        {
            try
            {
                using (var c = new TcpClient())
                {
                    c.Connect(IPAddress.Loopback, port);
                    c.ReceiveTimeout = timeoutMs;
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

        private static int Status(string reply) => reply.Length >= 12 && reply.StartsWith("HTTP/1.", StringComparison.Ordinal) ? int.Parse(reply.Substring(9, 3), CultureInfo.InvariantCulture) : 0;

        private static LoopbackStatusServer Start(MetricsRegistry registry, HealthModel health, Action<StatusServerOptions> configure = null)
        {
            var o = new StatusServerOptions { Enabled = true };
            configure?.Invoke(o);
            var s = new LoopbackStatusServer(o, registry.Snapshot, health, registry, null);
            Assert.IsTrue(s.Start());
            return s;
        }

        // ------------------------------------------------------------------------------------------------ readiness with a stuck check

        [Test]
        public void ACheckThatIsStuckForALongTime_ThenReturns_MakesReadinessRecover()
        {
            var health = new HealthModel(null, 30_000, 0, 300);
            var gate = new ManualResetEventSlim(false);
            int calls = 0;
            health.AddCheck("database_reachable", () =>
            {
                if (Interlocked.Increment(ref calls) == 1)
                    gate.Wait();
                return HealthCheckResult.Healthy;
            });
            var sw = System.Diagnostics.Stopwatch.StartNew();
            ReadinessReport stuck = health.Readiness();
            Assert.Less(sw.ElapsedMilliseconds, 3000, "a stuck check must cost a caller its deadline, not forever");
            Assert.IsFalse(stuck.Ready);
            Assert.AreEqual("database_reachable", stuck.FailingNames);
            Assert.AreEqual("check_stuck", stuck.Checks.First(c => c.Name == "database_reachable").Reason);
            // another probe while it is still stuck: answered within its deadline too, from the same single evaluation (no second thread is started behind the first)
            Assert.IsFalse(health.Readiness().Ready);
            Assert.AreEqual(1, Volatile.Read(ref calls), "one evaluation at a time: a hung check never piles up threads");
            gate.Set();
            Assert.IsTrue(TelemetryTestKit.Eventually(() => health.Readiness().Ready, 5000), "the check returned: readiness recovers");
        }

        [Test]
        public void ManyConcurrentProbes_RunTheChecksOnce_AndAllGetAnAnswer()
        {
            var health = new HealthModel(null, 30_000, 5_000);
            int calls = 0;
            health.AddCheck("slow_but_fine", () =>
            {
                Interlocked.Increment(ref calls);
                Thread.Sleep(100);
                return HealthCheckResult.Healthy;
            });
            var results = new bool[16];
            var threads = Enumerable.Range(0, results.Length).Select(i => new Thread(() => results[i] = health.Readiness().Ready) { IsBackground = true }).ToList();
            threads.ForEach(t => t.Start());
            threads.ForEach(t => Assert.IsTrue(t.Join(10_000)));
            Assert.IsTrue(results.All(r => r));
            Assert.AreEqual(1, Volatile.Read(ref calls), "the answer of one evaluation serves every concurrent probe");
        }

        [Test]
        public void AThrowingCheck_IsAFailingCheck_NotAnException()
        {
            var health = new HealthModel(null, 30_000, 0);
            health.AddCheck("boom", () => throw new InvalidOperationException("secret detail that must not leak"));
            ReadinessReport r = health.Readiness();
            Assert.IsFalse(r.Ready);
            Assert.AreEqual("check_threw", r.Checks.Single().Reason);
        }

        // ------------------------------------------------------------------------------------------------ the sampler thread never waits for user code

        [Test]
        public void ATickHandlerThatNeverReturns_DoesNotStopTheSamplerOrTheHeartbeat_AndStopStillJoins()
        {
            var health = new HealthModel(null, 1000, 0);
            var registry = new MetricsRegistry();
            var release = new ManualResetEventSlim(false);
            int handlerCalls = 0;
            var sampler = new ProcessSampler(registry, health, null, new ProcessSamplerOptions { IntervalMs = 100, CallbackDeadlineMs = 200 }, () => new ProcessReading { GcHeapBytes = 1 });
            sampler.AddTickHandler(() =>
            {
                Interlocked.Increment(ref handlerCalls);
                release.Wait(); // hangs for good
            });
            try
            {
                Assert.IsTrue(sampler.Start());
                Assert.IsTrue(TelemetryTestKit.Eventually(() => sampler.SampleCount >= 8, 8000), "the sampler keeps sampling while a handler hangs");
                Assert.IsTrue(health.IsAlive, "and the heartbeat keeps beating (a stale limit of one second would have fired)");
                Assert.AreEqual(1, Volatile.Read(ref handlerCalls), "the hung handler is not started again behind itself");
                Assert.Greater(TelemetryTestKit.Value(registry, "sm_process_sampler_errors_total"), 0, "the skipped phases are counted");
            }
            finally
            {
                Assert.IsTrue(sampler.Stop(), "the sampler thread itself is free, so Stop joins it");
                release.Set();
            }
        }

        // ------------------------------------------------------------------------------------------------ status server

        [Test]
        public void TheHostHeader_IsCheckedCaseInsensitively_IncludingIpv6AndAnOperatorAllowList()
        {
            var registry = new MetricsRegistry();
            LoopbackStatusServer s = Start(registry, new HealthModel(), o => o.AllowedHosts = new List<string> { "status.internal" });
            try
            {
                int p = s.BoundPort;
                Assert.AreEqual(200, Status(Raw(p, "GET /healthz HTTP/1.1\r\nHost: LocalHost:" + p + "\r\n\r\n")));
                Assert.AreEqual(200, Status(Raw(p, "GET /healthz HTTP/1.1\r\nHost: [::1]:" + p + "\r\n\r\n")));
                Assert.AreEqual(200, Status(Raw(p, "GET /healthz HTTP/1.1\r\nHost: STATUS.internal\r\n\r\n")), "the allow-list");
                Assert.AreEqual(200, Status(Raw(p, "GET /healthz HTTP/1.0\r\n\r\n")), "no Host header at all: a probe or curl --http1.0");
                Assert.AreEqual(421, Status(Raw(p, "GET /healthz HTTP/1.1\r\nHost: attacker.example\r\n\r\n")));
                Assert.AreEqual(421, Status(Raw(p, "GET /metrics HTTP/1.1\r\nHost: 127.0.0.1.attacker.example:" + p + "\r\n\r\n")), "a name that merely starts like a loopback name");
                Assert.AreEqual(400, Status(Raw(p, "GET /healthz HTTP/1.1\r\nHost: localhost\r\nHost: localhost\r\n\r\n")), "two Host headers");
                Assert.AreEqual(400, Status(Raw(p, "GET /healthz HTTP/1.1\r\nHost: local host\r\n\r\n")), "not a host name");
                Assert.AreEqual(400, Status(Raw(p, "GET /healthz HTTP/1.1\r\nHost: localhost:99999999\r\n\r\n")), "not a port");
                Assert.Greater(TelemetryTestKit.Value(registry, "sm_status_requests_total", "result", "bad_host"), 0, "refused hosts are counted");
            }
            finally
            {
                s.Stop();
            }
        }

        [Test]
        public void AServerWhoseMetricsThrow_StillServesAndNeverCrashesTheProcess()
        {
            var registry = new MetricsRegistry();
            var health = new HealthModel();
            var o = new StatusServerOptions { Enabled = true };
            var s = new LoopbackStatusServer(o, registry.Snapshot, health, new ThrowingMetrics(), null);
            Assert.IsTrue(s.Start());
            try
            {
                for (int i = 0; i < 5; i++)
                    Assert.AreEqual(200, Status(Raw(s.BoundPort, "GET /healthz HTTP/1.0\r\n\r\n")), "request " + i);
                Assert.IsTrue(TelemetryTestKit.Eventually(() => s.ActiveConnections == 0, 5000), "no slot leaked");
            }
            finally
            {
                Assert.IsTrue(s.Stop());
            }
        }

        private sealed class ThrowingMetrics : IMetrics
        {
            private sealed class Bomb : ICounter, IGauge, IHistogram
            {
                public void Inc(double by = 1.0) => throw new InvalidOperationException("metrics are broken");
                public void Set(double value) => throw new InvalidOperationException("metrics are broken");
                public void Add(double delta) => throw new InvalidOperationException("metrics are broken");
                public void Observe(double value) => throw new InvalidOperationException("metrics are broken");
            }

            public ICounter Counter(string name, string help = "") => new Bomb();
            public IGauge Gauge(string name, string help = "") => new Bomb();
            public IHistogram Histogram(string name, string help = "", double[] bounds = null) => new Bomb();
        }

        [Test]
        public void TheMetricsBody_IsTheSameBytesForTheWholeCacheInterval_AndChangesAfterIt()
        {
            var registry = new MetricsRegistry();
            ICounter c = registry.Counter("sm_hardening_total");
            c.Inc();
            LoopbackStatusServer s = Start(registry, new HealthModel(), o => o.MetricsCacheMs = 400);
            try
            {
                string first = Raw(s.BoundPort, "GET /metrics HTTP/1.0\r\n\r\n");
                c.Inc(41);
                string second = Raw(s.BoundPort, "GET /metrics HTTP/1.0\r\n\r\n");
                StringAssert.Contains("sm_hardening_total 1\n", first);
                Assert.AreEqual(first.Substring(first.IndexOf("\r\n\r\n", StringComparison.Ordinal)), second.Substring(second.IndexOf("\r\n\r\n", StringComparison.Ordinal)), "inside the cache interval: the cached bytes");
                Assert.IsTrue(TelemetryTestKit.Eventually(() => Raw(s.BoundPort, "GET /metrics HTTP/1.0\r\n\r\n").Contains("sm_hardening_total 42\n"), 5000), "after it: fresh numbers");
                StringAssert.Contains("Content-Length: " + Encoding.UTF8.GetByteCount(first.Substring(first.IndexOf("\r\n\r\n", StringComparison.Ordinal) + 4)).ToString(CultureInfo.InvariantCulture), first);
            }
            finally
            {
                s.Stop();
            }
        }

        // ------------------------------------------------------------------------------------------------ registry

        [Test]
        public void ANameCacheFullOfJunk_StillCachesTheRealNames_AndStaysBounded()
        {
            var r = new MetricsRegistry(new MetricsRegistryOptions { MaxSeriesPerFamily = 20, MaxCachedNames = 256 });
            for (int i = 0; i < 50_000; i++)
                r.Counter("sm_junk_total{rpc=\"x" + i.ToString(CultureInfo.InvariantCulture) + "\"}").Inc();
            Assert.LessOrEqual(r.CachedNameCount, 256, "the junk is bounded");
            for (int i = 0; i < 200; i++)
                r.Counter("sm_real_" + i.ToString(CultureInfo.InvariantCulture) + "_total").Inc(); // 200 real names, first used after the attack
            long before = ThreadAllocated();
            for (int round = 0; round < 50; round++)
                for (int i = 0; i < 200; i++)
                    r.Counter("sm_real_" + i.ToString(CultureInfo.InvariantCulture) + "_total");
            // the two string concatenations allocate; the lookup itself must not parse (a parse allocates hundreds of bytes per call)
            if (before < 0)
                Assert.Pass("this runtime cannot count allocations");
            long perCall = (ThreadAllocated() - before) / (50 * 200);
            Assert.Less(perCall, 200, "real names are cached even though junk filled the cache first (allocated " + perCall + " bytes per call, concatenation included)");
        }

        [Test]
        public void ARefusedHistogramCollision_IsCountedAndNeverCached_InBothOrders()
        {
            var r = new MetricsRegistry();
            r.Counter("sm_h_count_total"); // unrelated: ends in _total
            r.Counter("sm_hh_count", "h").Inc();
            Assert.IsTrue(r.Histogram("sm_hh", "h") is object);
            r.Histogram("sm_hh", "h").Observe(1);
            Assert.AreEqual(1, r.RejectedNames, "a histogram whose _count series would collide with an existing family is refused");
            r.Histogram("sm_zz", "h").Observe(1);
            r.Gauge("sm_zz_bucket", "h").Set(1);
            Assert.AreEqual(2, r.RejectedNames, "and the other way round");
            string text = PrometheusFormatter.Format(r.Snapshot());
            var seen = new HashSet<string>();
            foreach (string line in text.Split('\n').Where(l => l.Length > 0 && l[0] != '#'))
                Assert.IsTrue(seen.Add(line.Substring(0, line.LastIndexOf(' '))), "duplicate series: " + line);
        }

        [Test]
        public void TheCatalog_RefusesAnEntryThatCollidesWithAHistogramSeries()
        {
            var entries = new List<MetricInfo>(MetricCatalog.Default.All)
            {
                new MetricInfo("sm_frame_time_ms_count", MetricKind.Gauge, null, "", "h", "sli", "owner", false),
            };
            IReadOnlyList<string> problems = new MetricCatalog(entries).Validate();
            Assert.IsTrue(problems.Any(p => p.Contains("sm_frame_time_ms_count") && p.Contains("collides")), string.Join("\n", problems));
            Assert.IsEmpty(MetricCatalog.Default.Validate().Where(p => p.Contains("collides")));
        }

        [Test]
        public void IdentifierLabelKeys_AreDropped_WhileOrdinaryKeysThatMerelyEndTheSameWayAreKept()
        {
            foreach (string key in new[] { "ClientIP", "remote_ip", "peerIp", "ipv4", "ipv6", "deviceId", "steam_id", "charId", "ConnId", "hwid", "apiKey", "endpoint", "ClientEndpoint", "playerGuid", "srcAddr", "peername", "remote", "conn" })
                Assert.IsTrue(MetricNameParser.IsForbiddenLabelKey(key), key);
            foreach (string key in new[] { "reason", "rpc", "op", "result", "kind", "gen", "check", "target", "dim", "state", "role", "class", "mode", "detector", "action", "table", "valid", "skip", "grid", "paid" })
                Assert.IsFalse(MetricNameParser.IsForbiddenLabelKey(key), key);
        }

        // ------------------------------------------------------------------------------------------------ SLO: what nothing measures is visible

        [Test]
        public void APlannedTarget_NeverFailsForLackOfData_ButIsCountedAsBlind_AndTheFlagRoundTrips()
        {
            var planned = new SloTarget("p", "sm_nothing_yet", null, SloStatistic.Value, 0, SloComparison.LessOrEqual, 1, 0, SloSeverity.Page, SloAggregate.Max, true, "d", true);
            var armed = new SloTarget("a", "sm_nothing_either", null, SloStatistic.Value, 0, SloComparison.LessOrEqual, 1, 0, SloSeverity.Page, SloAggregate.Max, true, "d");
            var file = new SloFile("t", "b", new[] { planned, armed });
            var r = new MetricsRegistry();
            var monitor = new SloMonitor(file, r);
            SloReport rep = monitor.Tick(r.Snapshot());
            Assert.IsTrue(rep.Find("p").Passed, "planned: nothing emits it yet, so no verdict");
            StringAssert.StartsWith("planned", rep.Find("p").Note);
            Assert.IsFalse(rep.Find("a").Passed, "armed with missing=fail: a silent metric fails");
            Assert.AreEqual(2, rep.NoData);
            Assert.AreEqual(1, rep.Failed);
            Assert.AreEqual(2, TelemetryTestKit.Value(r, "sm_slo_targets_no_data"));
            Assert.AreEqual(1, TelemetryTestKit.Value(r, "sm_slo_target_no_data", "target", "p"));
            Assert.AreEqual(1, TelemetryTestKit.Value(r, "sm_slo_target_ok", "target", "p"), "ok says 'nothing wrong known'; no_data says it is unknown");
            SloFile again = SloFile.Parse(file.ToJson());
            Assert.IsTrue(again.Find("p").Planned);
            Assert.IsFalse(again.Find("a").Planned);
            Assert.AreEqual(file.ToJson(), again.ToJson());
        }

        [Test]
        public void TheDefaultFile_TakesItsPlannedFlagFromTheCatalog_SoTheyCannotDrift()
        {
            foreach (SloTarget t in SloFile.Default.Targets)
            {
                MetricInfo info = MetricCatalog.Default.Find(t.Metric);
                Assert.IsNotNull(info, t.Id);
                Assert.AreEqual(info.Planned, t.Planned, t.Id + ": the SLO file and the catalog must agree about whether the metric is emitted yet");
                if (t.Planned)
                    Assert.IsTrue(t.MissingFails, t.Id + ": armed for the day the emitter ships");
            }
        }

        [Test]
        public void TheStatusEndpoint_SaysWhichTargetsAreBlind()
        {
            var host = new TelemetryHost(new TelemetryOptions { SamplerIntervalMs = 100, Server = new StatusServerOptions { Enabled = true } });
            try
            {
                host.Start();
                Assert.IsTrue(TelemetryTestKit.Eventually(() => host.Slo.Last != null, 5000));
                string reply = Raw(host.Server.BoundPort, "GET /status HTTP/1.0\r\n\r\n");
                StringAssert.Contains("\"no_data\":[", reply);
                StringAssert.Contains("login_latency_p99", reply);
            }
            finally
            {
                host.Stop();
            }
        }
    }
}
#endif
