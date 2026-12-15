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
    /// <summary>The module as a whole, under load: scrapes while everything writes, every component over <see cref="NullMetrics"/>, and a flood of idle connections.</summary>
    public class TelemetryEndToEndTests
    {
        [TearDown]
        public void TearDown()
        {
            if (TelemetryTestKit.NativeThreadsNamed("smtel-") != null)
                Assert.IsTrue(TelemetryTestKit.Eventually(() => TelemetryTestKit.NativeThreadsNamed("smtel-").Count == 0, 5000), "threads left behind: " + string.Join(",", TelemetryTestKit.NativeThreadsNamed("smtel-")));
        }

        private sealed class Http
        {
            public int Status;
            public string Body = "";
            public string ContentLength;
        }

        private static Http Get(int port, string path)
        {
            var result = new Http();
            using (var c = new TcpClient())
            {
                c.Connect(IPAddress.Loopback, port);
                NetworkStream ns = c.GetStream();
                ns.ReadTimeout = 10_000;
                byte[] req = Encoding.ASCII.GetBytes("GET " + path + " HTTP/1.0\r\n\r\n");
                ns.Write(req, 0, req.Length);
                var ms = new MemoryStream();
                var buf = new byte[16384];
                int n;
                while ((n = ns.Read(buf, 0, buf.Length)) > 0)
                    ms.Write(buf, 0, n);
                string text = Encoding.UTF8.GetString(ms.ToArray());
                int head = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                if (text.StartsWith("HTTP/1.0 ", StringComparison.Ordinal) && head > 0)
                {
                    result.Status = int.Parse(text.Substring(9, 3), CultureInfo.InvariantCulture);
                    result.Body = text.Substring(head + 4);
                    foreach (string line in text.Substring(0, head).Split(new[] { "\r\n" }, StringSplitOptions.None))
                        if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                            result.ContentLength = line.Substring(15).Trim();
                }
            }
            return result;
        }

        // ---- scrapes while everything writes ----

        [Test]
        public void ScrapesWhileEverythingWrites_AreAlwaysWellFormed_AndCountersNeverGoBackwards()
        {
            var host = new TelemetryHost(new TelemetryOptions
            {
                SamplerIntervalMs = 100,
                Server = new StatusServerOptions { Enabled = true, MetricsCacheMs = 0 },
                Registry = new MetricsRegistryOptions { MaxSeriesPerFamily = 40 },
            });
            try
            {
                Assert.IsTrue(host.Start());
                int port = host.Server.BoundPort;
                var errors = new List<string>();
                var stop = new ManualResetEventSlim(false);
                var writers = new List<Thread>();
                for (int t = 0; t < 4; t++)
                {
                    int id = t;
                    var th = new Thread(() =>
                    {
                        var rnd = new Random(id + 1);
                        try
                        {
                            while (!stop.IsSet)
                            {
                                IMetrics m = host.Metrics;
                                // more label values than the cap allows: the surplus goes to the overflow series
                                m.Counter("sm_e2e_total{op=\"op" + rnd.Next(300) + "\",result=\"ok\"}", "End to end").Inc();
                                m.Counter("sm_e2e_total{account=\"acct" + rnd.Next(100000) + "\",ip=\"10.0.0." + rnd.Next(256) + "\",result=\"ok\",op=\"op1\"}").Inc(); // identifier labels: dropped
                                m.Counter("sm_e2e_bad{op=\"x").Inc();                                                                                           // malformed: refused
                                m.Counter("sm_e2e_quote_total{a=\"q\\\"b\\\\c\\nd" + rnd.Next(5) + "\"}").Inc();                                                   // hostile value: escaped on output
                                m.Gauge("sm_e2e_level{slot=\"s" + rnd.Next(10) + "\"}").Set(rnd.NextDouble() * 100);
                                m.Histogram("sm_e2e_seconds{op=\"o" + rnd.Next(3) + "\"}").Observe(rnd.NextDouble() * 3);
                                host.Frames.RecordFrame(8 + rnd.NextDouble() * 10);
                                if (rnd.Next(500) == 0)
                                    host.Frames.NoteStall("op_" + rnd.Next(50), 60 + rnd.Next(100));
                                if (rnd.Next(2000) == 0)
                                    host.Health.SetCheck("check_" + rnd.Next(5), rnd.Next(2) == 0, "no_connection");
                            }
                        }
                        catch (Exception e)
                        {
                            lock (errors)
                                errors.Add("writer: " + e);
                        }
                    });
                    writers.Add(th);
                    th.Start();
                }

                long scrapes = 0;
                var scrapers = new List<Thread>();
                for (int t = 0; t < 4; t++)
                {
                    var th = new Thread(() =>
                    {
                        var last = new Dictionary<string, double>();
                        try
                        {
                            for (int i = 0; i < 25; i++)
                            {
                                Http metrics = Get(port, "/metrics");
                                Assert.AreEqual(200, metrics.Status);
                                Assert.AreEqual(Encoding.UTF8.GetByteCount(metrics.Body).ToString(CultureInfo.InvariantCulture), metrics.ContentLength);
                                List<TelemetryFormatTests.PromSample> samples = TelemetryFormatTests.PromText.Parse(metrics.Body);
                                Assert.Greater(samples.Count, 30);
                                var infBucket = new Dictionary<string, double>();
                                var count = new Dictionary<string, double>();
                                var lastBucket = new Dictionary<string, double>();
                                foreach (TelemetryFormatTests.PromSample s in samples)
                                {
                                    string series = s.Name + "{" + string.Join(",", s.Labels.Where(l => l.Key != "le").OrderBy(l => l.Key, StringComparer.Ordinal).Select(l => l.Key + "=" + l.Value)) + "}";
                                    bool monotone = s.Name.EndsWith("_total", StringComparison.Ordinal) || s.Name.EndsWith("_count", StringComparison.Ordinal) || s.Name.EndsWith("_bucket", StringComparison.Ordinal);
                                    if (monotone)
                                    {
                                        string key = series + (s.Labels.ContainsKey("le") ? "le=" + s.Labels["le"] : "");
                                        if (last.TryGetValue(key, out double before))
                                            Assert.GreaterOrEqual(s.Value, before, "a counter went backwards between two scrapes: " + key);
                                        last[key] = s.Value;
                                    }
                                    if (s.Name.EndsWith("_bucket", StringComparison.Ordinal))
                                    {
                                        if (lastBucket.TryGetValue(series, out double previousBucket))
                                            Assert.GreaterOrEqual(s.Value, previousBucket, "buckets are cumulative: " + series);
                                        lastBucket[series] = s.Value;
                                        if (s.Labels["le"] == "+Inf")
                                            infBucket[series.Replace("_bucket{", "{")] = s.Value;
                                    }
                                    else if (s.Name.EndsWith("_count", StringComparison.Ordinal))
                                        count[series.Replace("_count{", "{")] = s.Value;
                                }
                                foreach (KeyValuePair<string, double> inf in infBucket)
                                    if (count.TryGetValue(inf.Key, out double c))
                                        Assert.AreEqual(c, inf.Value, "+Inf bucket equals the count: " + inf.Key);
                                Http status = Get(port, "/status");
                                Assert.AreEqual(200, status.Status);
                                Assert.DoesNotThrow(() => MiniJson.Parse(status.Body));
                                Assert.AreEqual(200, Get(port, "/healthz").Status, "liveness holds whatever readiness says");
                                int ready = Get(port, "/readyz").Status;
                                Assert.IsTrue(ready == 200 || ready == 503);
                                Interlocked.Increment(ref scrapes);
                            }
                        }
                        catch (Exception e)
                        {
                            lock (errors)
                                errors.Add("scraper: " + e.Message);
                        }
                    });
                    scrapers.Add(th);
                    th.Start();
                }
                foreach (Thread th in scrapers)
                    Assert.IsTrue(th.Join(120_000), "a scraper did not finish");
                stop.Set();
                foreach (Thread th in writers)
                    Assert.IsTrue(th.Join(30_000));
                Assert.IsEmpty(errors, string.Join("\n", errors));
                Assert.AreEqual(100, Interlocked.Read(ref scrapes), "4 scrapers x 25 rounds, all of them well formed");
                // what the writers did to the limits is visible, and bounded
                MetricSnapshot final = host.Registry.Snapshot();
                Assert.LessOrEqual(final.Find("sm_e2e_total").Series.Count, 40 + 1);
                Assert.Greater(host.Registry.SeriesOverflows, 0);
                Assert.Greater(host.Registry.RejectedLabels, 0, "the identifier labels were dropped and counted");
                Assert.Greater(host.Registry.RejectedNames, 0, "the malformed name was refused and counted");
                foreach (SeriesSnapshot s in final.Find("sm_e2e_total").Series)
                    Assert.IsNull(s.LabelValue("account"));
            }
            finally
            {
                Assert.IsTrue(host.Stop());
            }
        }

        // ---- NullMetrics everywhere ----

        [Test]
        public void EveryComponentRunsOverNullMetrics_TheRegistryIsOnlyOneImplementation()
        {
            IMetrics none = NullMetrics.Instance;
            var frames = new FrameStats(none);
            frames.RecordFrame(12);
            frames.NoteStall("scene_load", 90);
            Assert.AreEqual(1, frames.FrameCount, "the frame statistics keep their own histogram: they do not need a registry");
            Assert.AreEqual(1, frames.StallCount);
            Assert.IsFalse(double.IsNaN(frames.P99));

            var health = new HealthModel();
            health.SetCheck("database_reachable", false, "no_connection");
            Assert.DoesNotThrow(() => health.Publish(none));

            var sampler = new ProcessSampler(none, health, frames, new ProcessSamplerOptions { IntervalMs = 100 });
            int ticks = 0;
            sampler.AddTickHandler(() => Interlocked.Increment(ref ticks));
            sampler.SampleOnce();
            Assert.IsTrue(sampler.Start());
            Assert.IsTrue(TelemetryTestKit.Eventually(() => Volatile.Read(ref ticks) >= 3, 5000));
            Assert.IsTrue(sampler.Stop());
            Assert.IsNotNull(sampler.Last, "the readings are taken even though nothing records them");

            var monitor = new SloMonitor(SloFile.Default, none);
            SloReport report = monitor.Tick(MetricSnapshot.Empty);
            Assert.AreEqual(SloFile.Default.Targets.Count, report.Results.Count);
            Assert.IsTrue(report.AllPassed, "no data is not a failure by default");

            var checkedMetrics = new CatalogCheckedMetrics(none);
            Assert.DoesNotThrow(() => checkedMetrics.Counter("sm_not_catalogued_total").Inc());
            Assert.AreEqual(1, checkedMetrics.UnknownNames, "the catalog check works without a registry behind it");

            // the endpoint over nothing but an empty snapshot source
            var server = new LoopbackStatusServer(new StatusServerOptions { Enabled = true }, () => MetricSnapshot.Empty, health, none);
            try
            {
                Assert.IsTrue(server.Start());
                Http m = Get(server.BoundPort, "/metrics");
                Assert.AreEqual(200, m.Status);
                Assert.AreEqual("", m.Body, "nothing to say");
                Http st = Get(server.BoundPort, "/status");
                Assert.AreEqual(200, st.Status);
                Assert.IsFalse(MiniJson.Parse(st.Body).Get("ready").Bool);
                Assert.AreEqual(200, Get(server.BoundPort, "/healthz").Status);
                Assert.AreEqual(503, Get(server.BoundPort, "/readyz").Status);
            }
            finally
            {
                Assert.IsTrue(server.Stop());
            }
        }

        // ---- a flood of idle connections ----

        [Test]
        public void ManyIdleConnectionsCostEightThreadsAndNothingElse()
        {
            var registry = new MetricsRegistry();
            var health = new HealthModel();
            // a long read deadline: the eight clients that do get a slot keep it for the whole test, so the count of who got one is exact however slowly this machine opens connections
            var server = new LoopbackStatusServer(new StatusServerOptions { Enabled = true, ReadTimeoutMs = 60_000 }, registry.Snapshot, health, registry);
            var held = new List<TcpClient>();
            try
            {
                Assert.IsTrue(server.Start());
                long memoryBefore = GC.GetTotalMemory(true);
                // 150 clients connect and then say nothing at all
                for (int i = 0; i < 150; i++)
                {
                    var c = new TcpClient();
                    c.Connect(IPAddress.Loopback, server.BoundPort);
                    held.Add(c);
                }
                Assert.IsTrue(TelemetryTestKit.Eventually(() => TelemetryTestKit.Value(registry, "sm_status_requests_total", "result", "busy") >= 142, 30_000),
                    "the connections beyond the eighth are answered 503 and closed at once: " + TelemetryTestKit.Value(registry, "sm_status_requests_total", "result", "busy"));
                Assert.LessOrEqual(server.PeakThreadCount, 1 + 8, "one accept thread and at most eight connection threads, however many clients there are");
                Assert.AreEqual(8, server.ActiveConnections, "the eight that got a slot are still waiting for a request that never comes");
                List<string> native = TelemetryTestKit.NativeThreadsNamed("smtel-");
                if (native != null)
                    Assert.LessOrEqual(native.Count, 1 + 8 + 1, "native threads: " + native.Count);

                // what the clients got: the eight waiting ones have heard nothing yet; every other client was told busy and hung up on
                int busy = 0, waiting = 0, other = 0;
                foreach (TcpClient c in held)
                {
                    NetworkStream ns = c.GetStream();
                    ns.ReadTimeout = 300;
                    var buf = new byte[256];
                    int total = 0;
                    try
                    {
                        int n;
                        while (total < buf.Length && (n = ns.Read(buf, total, buf.Length - total)) > 0)
                            total += n;
                    }
                    catch (IOException e) when (e.InnerException is SocketException se && se.SocketErrorCode == SocketError.TimedOut)
                    {
                        // nothing (more) to read within the wait: this one is still being held
                    }
                    catch (IOException)
                    {
                        // a reset counts as closed
                    }
                    string text = Encoding.ASCII.GetString(buf, 0, total);
                    if (text.StartsWith("HTTP/1.0 503", StringComparison.Ordinal))
                        busy++;
                    else if (total == 0)
                        waiting++;
                    else
                        other++;
                }
                Assert.AreEqual(150, busy + waiting + other);
                Assert.AreEqual(142, busy, "busy " + busy + ", waiting " + waiting + ", other " + other);
                Assert.AreEqual(8, waiting, "no more than eight were ever served at once");
                Assert.AreEqual(0, other);
                long memoryAfter = GC.GetTotalMemory(true);
                Assert.Less(memoryAfter - memoryBefore, 10L * 1024 * 1024, "memory after 150 idle connections: " + (memoryAfter - memoryBefore) + " bytes more");

                // the clients leave: the slots are free again at once, long before the read deadline, and the server is fine
                foreach (TcpClient c in held)
                    c.Close();
                held.Clear();
                Assert.IsTrue(TelemetryTestKit.Eventually(() => server.ActiveConnections == 0, 10_000), "active " + server.ActiveConnections);
                Assert.AreEqual(200, Get(server.BoundPort, "/healthz").Status, "and the server is fine afterwards");
            }
            finally
            {
                foreach (TcpClient c in held)
                    c.Close();
                Assert.IsTrue(server.Stop());
            }
        }
    }
}
#endif
