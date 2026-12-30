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
    /// <summary>The wired-together telemetry host: zero setup opens nothing, an enabled host serves, and stopping leaves nothing behind.</summary>
    public class TelemetryHostTests
    {
        private readonly List<TelemetryHost> hosts = new List<TelemetryHost>();

        [TearDown]
        public void TearDown()
        {
            foreach (TelemetryHost h in hosts)
                h.Stop();
            hosts.Clear();
            if (TelemetryTestKit.NativeThreadsNamed("smtel-") != null)
                Assert.IsTrue(TelemetryTestKit.Eventually(() => TelemetryTestKit.NativeThreadsNamed("smtel-").Count == 0, 5000), "threads left behind");
        }

        private TelemetryHost Make(Action<TelemetryOptions> configure = null)
        {
            var o = new TelemetryOptions { SamplerIntervalMs = 100 };
            configure?.Invoke(o);
            var h = new TelemetryHost(o);
            hosts.Add(h);
            return h;
        }

        private static string Get(int port, string path, string headers = "")
        {
            using (var c = new TcpClient())
            {
                c.Connect(IPAddress.Loopback, port);
                NetworkStream ns = c.GetStream();
                ns.ReadTimeout = 5000;
                byte[] req = Encoding.ASCII.GetBytes("GET " + path + " HTTP/1.0\r\n" + headers + "\r\n");
                ns.Write(req, 0, req.Length);
                var ms = new MemoryStream();
                var buf = new byte[8192];
                int n;
                while ((n = ns.Read(buf, 0, buf.Length)) > 0)
                    ms.Write(buf, 0, n);
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        private static string BodyOf(string response)
        {
            int i = response.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            return i < 0 ? "" : response.Substring(i + 4);
        }

        [Test]
        public void ZeroSetupStartsTheSamplerAndOpensNoPort()
        {
            TelemetryHost h = Make();
            Assert.IsFalse(h.Start(), "the endpoint is off by default");
            Assert.AreEqual(0, h.Server.BoundPort);
            Assert.AreEqual(0, h.Server.LiveThreadCount);
            Assert.IsTrue(h.Sampler.IsRunning);
            Assert.IsTrue(TelemetryTestKit.Eventually(() => h.Sampler.SampleCount >= 2, 5000));
            Assert.IsNotNull(h.Registry.Snapshot().Find("sm_process_gc_heap_bytes"));
            Assert.AreSame(h.Registry, h.Metrics);
            Assert.IsNull(h.CatalogCheck);
            Assert.IsTrue(h.Stop());
            Assert.IsTrue(h.Stop());
        }

        [Test]
        public void AnEnabledHostServesMetricsHealthReadinessAndStatus()
        {
            TelemetryHost h = Make(o =>
            {
                o.Server = new StatusServerOptions { Enabled = true, MetricsCacheMs = 0 };
                o.BuildId = "1.4.2";
            });
            Assert.IsTrue(h.Start());
            int port = h.Server.BoundPort;
            Assert.Greater(port, 0);
            for (int i = 0; i < 100; i++)
                h.Frames.RecordFrame(12 + i % 5);
            h.Frames.NoteStall("save_flush", 80);
            h.Metrics.Counter("sm_guard_kicks_total").Inc(3);
            Assert.IsTrue(TelemetryTestKit.Eventually(() => BodyOf(Get(port, "/metrics")).Contains("sm_ready 1\n"), 5000), "the sampler publishes readiness on its tick");

            string metrics = BodyOf(Get(port, "/metrics"));
            StringAssert.Contains("sm_guard_kicks_total 3\n", metrics);
            StringAssert.Contains("sm_frame_time_ms_count 100\n", metrics);
            StringAssert.Contains("sm_main_thread_stalls_total{op=\"save_flush\"} 1\n", metrics);
            StringAssert.Contains("# TYPE sm_process_gc_heap_bytes gauge\n", metrics);
            StringAssert.Contains("sm_slo_targets_failing 0\n", metrics);

            Assert.IsTrue(Get(port, "/healthz").StartsWith("HTTP/1.0 200", StringComparison.Ordinal));
            Assert.IsTrue(Get(port, "/readyz").StartsWith("HTTP/1.0 200", StringComparison.Ordinal));
            h.Health.SetCheck("database_reachable", false, "no_connection");
            string notReady = Get(port, "/readyz");
            StringAssert.StartsWith("HTTP/1.0 503", notReady);
            StringAssert.Contains("not ready: database_reachable", notReady);
            Assert.IsTrue(Get(port, "/healthz").StartsWith("HTTP/1.0 200", StringComparison.Ordinal), "liveness does not follow readiness");

            JsonValue status = MiniJson.Parse(BodyOf(Get(port, "/status")));
            Assert.AreEqual("1.4.2", status.Get("build").String);
            Assert.IsFalse(status.Get("ready").Bool);
            Assert.IsTrue(status.Get("live").Bool);
            Assert.AreEqual(SloFile.Default.Targets.Count, status.Get("slo").Get("evaluated").Number);
            Assert.AreEqual(0, status.Get("slo").Get("failing").Items.Count);
            Assert.IsNotNull(status.Get("metrics").Get("sm_process_threads"));
            Assert.IsTrue(h.Stop());
            Assert.AreEqual(0, h.Server.LiveThreadCount);
            Assert.IsFalse(h.Sampler.IsRunning);
        }

        [Test]
        public void AFailingTargetShowsInTheStatusAndAsAGauge()
        {
            var slo = new SloFile("t", "", new[]
            {
                new SloTarget("queue_age", "sm_save_oldest_pending_seconds", null, SloStatistic.Value, 0, SloComparison.LessOrEqual, 90, 0, SloSeverity.Page, SloAggregate.Auto, false, ""),
            });
            TelemetryHost h = Make(o =>
            {
                o.Slo = slo;
                o.Server = new StatusServerOptions { Enabled = true, MetricsCacheMs = 0 };
            });
            Assert.IsTrue(h.Start());
            h.Metrics.Gauge("sm_save_oldest_pending_seconds").Set(400);
            int port = h.Server.BoundPort;
            Assert.IsTrue(TelemetryTestKit.Eventually(() => BodyOf(Get(port, "/metrics")).Contains("sm_slo_target_ok{target=\"queue_age\"} 0\n"), 5000));
            StringAssert.Contains("sm_slo_targets_failing 1\n", BodyOf(Get(port, "/metrics")));
            JsonValue status = MiniJson.Parse(BodyOf(Get(port, "/status")));
            CollectionAssert.AreEqual(new[] { "queue_age" }, status.Get("slo").Get("failing").Items.Select(x => x.String).ToArray());
            h.Metrics.Gauge("sm_save_oldest_pending_seconds").Set(10);
            Assert.IsTrue(TelemetryTestKit.Eventually(() => BodyOf(Get(port, "/metrics")).Contains("sm_slo_target_ok{target=\"queue_age\"} 1\n"), 5000), "and it resolves");
            Assert.AreSame(slo, h.Slo.File);
        }

        [Test]
        public void WithoutAnSloFileThereIsNoMonitor()
        {
            TelemetryHost h = Make(o => o.Slo = null);
            Assert.IsNull(h.Slo);
            h.Start();
            Assert.IsTrue(TelemetryTestKit.Eventually(() => h.Sampler.SampleCount >= 2, 5000));
            Assert.IsNull(h.Registry.Snapshot().Find("sm_slo_targets_failing"));
        }

        [Test]
        public void InDevelopmentTheCatalogCheckCountsUnknownMetrics()
        {
            TelemetryHost h = Make(o => o.CheckCatalog = true);
            Assert.IsNotNull(h.CatalogCheck);
            Assert.AreSame(h.CatalogCheck, h.Metrics);
            h.Metrics.Counter("sm_guard_kicks_total").Inc();
            h.Metrics.Counter("sm_not_in_the_catalog_total").Inc();
            Assert.AreEqual(1, h.CatalogCheck.UnknownNames);
            Assert.AreEqual(1, TelemetryTestKit.Value(h.Registry, "sm_guard_kicks_total"));
            Assert.AreEqual(1, TelemetryTestKit.Value(h.Registry, "sm_metric_catalog_violation_total", "kind", "unknown_name"));
        }

        [Test]
        public void AnUnsafeEndpointConfigurationFailsStartAndLeavesNothingRunning()
        {
            TelemetryHost h = Make(o => o.Server = new StatusServerOptions { Enabled = true, BindAddress = "0.0.0.0" });
            Assert.Throws<InvalidOperationException>(() => h.Start());
            Assert.IsFalse(h.Sampler.IsRunning, "the sampler that was started is stopped again");
            Assert.AreEqual(0, h.Server.LiveThreadCount);
            if (TelemetryTestKit.NativeThreadsNamed("smtel-") != null)
                Assert.IsTrue(TelemetryTestKit.Eventually(() => TelemetryTestKit.NativeThreadsNamed("smtel-").Count == 0, 3000));
            Assert.Throws<ObjectDisposedException>(() => h.Start());
        }

        [Test]
        public void StartIsIdempotent_AStoppedHostStaysStopped()
        {
            TelemetryHost h = Make(o => o.Server = new StatusServerOptions { Enabled = true });
            Assert.IsTrue(h.Start());
            Assert.IsTrue(h.Start());
            Assert.AreEqual(1, TelemetryTestKit.NativeThreadsNamed("smtel-accept")?.Count ?? 1);
            Assert.IsTrue(h.Stop());
            Assert.Throws<ObjectDisposedException>(() => h.Start());
            Assert.DoesNotThrow(h.Dispose);
        }

        [Test]
        public void AHostThatIsNeverStartedCanBeStopped()
        {
            TelemetryHost h = Make();
            Assert.IsTrue(h.Stop());
            Assert.Throws<ObjectDisposedException>(() => h.Start());
        }

        [Test]
        public void TheWholeHostWorksUnderAnotherCulture()
        {
            foreach (string culture in new[] { "tr-TR", "pt-BR" })
                TelemetryTestKit.WithCulture(culture, () =>
                {
                    TelemetryHost h = Make(o => o.Server = new StatusServerOptions { Enabled = true, MetricsCacheMs = 0 });
                    Assert.IsTrue(h.Start());
                    h.Metrics.Gauge("sm_defense_level").Set(1.5);
                    Assert.IsTrue(TelemetryTestKit.Eventually(() => BodyOf(Get(h.Server.BoundPort, "/metrics")).Contains("sm_defense_level 1.5\n"), 5000));
                    string text = BodyOf(Get(h.Server.BoundPort, "/metrics"));
                    Assert.IsFalse(System.Text.RegularExpressions.Regex.IsMatch(text, "[0-9],[0-9]"), "no decimal comma anywhere");
                    JsonValue status = MiniJson.Parse(BodyOf(Get(h.Server.BoundPort, "/status")));
                    Assert.IsTrue(status.Get("live").Bool);
                    Assert.IsTrue(h.Stop());
                });
        }
    }
}
#endif
