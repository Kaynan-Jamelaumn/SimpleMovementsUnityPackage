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
    /// <summary>The loopback status endpoint, tested over real sockets on port 0.</summary>
    public class TelemetryServerTests
    {
        private readonly List<LoopbackStatusServer> servers = new List<LoopbackStatusServer>();
        private MetricsRegistry registry;
        private HealthModel health;
        private ListSink sink;

        [SetUp]
        public void SetUp()
        {
            registry = TelemetryTestKit.NewRegistry();
            health = new HealthModel(null, 30_000, 0);
            sink = new ListSink();
        }

        [TearDown]
        public void TearDown()
        {
            foreach (LoopbackStatusServer s in servers)
                s.Stop();
            servers.Clear();
            List<string> left = TelemetryTestKit.NativeThreadsNamed("smtel-");
            if (left != null)
                Assert.IsTrue(TelemetryTestKit.Eventually(() => TelemetryTestKit.NativeThreadsNamed("smtel-").Count == 0, 5000), "a test left server threads running: " + string.Join(",", TelemetryTestKit.NativeThreadsNamed("smtel-")));
        }

        private sealed class ListSink : ILogSink
        {
            public readonly List<string> Lines = new List<string>();

            public void Write(LogLevel level, string category, string message, IReadOnlyList<KeyValuePair<string, string>> fields)
            {
                lock (Lines)
                    Lines.Add(level + " " + category + " " + message + " " + string.Join(" ", fields.Select(f => f.Key + "=" + f.Value)));
            }

            public int Count
            {
                get
                {
                    lock (Lines)
                        return Lines.Count;
                }
            }
        }

        private LoopbackStatusServer Start(Action<StatusServerOptions> configure = null, Func<MetricSnapshot> snapshot = null, Func<StatusOptions> status = null)
        {
            var o = new StatusServerOptions { Enabled = true };
            configure?.Invoke(o);
            var s = new LoopbackStatusServer(o, snapshot ?? registry.Snapshot, health, registry, sink, status);
            servers.Add(s);
            Assert.IsTrue(s.Start(), "the server must start");
            Assert.Greater(s.BoundPort, 0);
            return s;
        }

        // ---- a plain client that sends exactly what it is told ----

        private sealed class Reply
        {
            public byte[] Bytes = new byte[0];
            public bool ServerClosed;
            public bool ConnectFailed;
            public long ElapsedMs;
            public string Text => Encoding.UTF8.GetString(Bytes);
            public int Status
            {
                get
                {
                    string t = Text;
                    if (!t.StartsWith("HTTP/1.0 ", StringComparison.Ordinal) || t.Length < 12)
                        return 0;
                    int code;
                    return int.TryParse(t.Substring(9, 3), NumberStyles.None, CultureInfo.InvariantCulture, out code) ? code : 0;
                }
            }
            public string Head
            {
                get
                {
                    int i = Text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                    return i < 0 ? Text : Text.Substring(0, i);
                }
            }
            public string Body
            {
                get
                {
                    int i = Bytes.Length < 4 ? -1 : IndexOfHeadEnd(Bytes);
                    return i < 0 ? "" : Encoding.UTF8.GetString(Bytes, i + 4, Bytes.Length - i - 4);
                }
            }
            public string Header(string name)
            {
                foreach (string line in Head.Split(new[] { "\r\n" }, StringSplitOptions.None))
                {
                    int c = line.IndexOf(':');
                    if (c > 0 && string.Equals(line.Substring(0, c), name, StringComparison.OrdinalIgnoreCase))
                        return line.Substring(c + 1).Trim();
                }
                return null;
            }

            private static int IndexOfHeadEnd(byte[] b)
            {
                for (int i = 0; i + 3 < b.Length; i++)
                    if (b[i] == '\r' && b[i + 1] == '\n' && b[i + 2] == '\r' && b[i + 3] == '\n')
                        return i;
                return -1;
            }
        }

        private static Reply Exchange(int port, byte[] request, int timeoutMs = 8000, IPAddress ip = null, int chunk = 0, int chunkDelayMs = 0)
        {
            var reply = new Reply();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var ms = new MemoryStream();
            try
            {
                using (var c = new TcpClient(ip != null ? ip.AddressFamily : AddressFamily.InterNetwork))
                {
                    c.NoDelay = true;
                    c.Connect(ip ?? IPAddress.Loopback, port);
                    NetworkStream ns = c.GetStream();
                    ns.ReadTimeout = 250;
                    try
                    {
                        if (chunk <= 0)
                            ns.Write(request, 0, request.Length);
                        else
                            for (int i = 0; i < request.Length && sw.ElapsedMilliseconds < timeoutMs; i += chunk)
                            {
                                ns.Write(request, i, Math.Min(chunk, request.Length - i));
                                Thread.Sleep(chunkDelayMs);
                            }
                    }
                    catch (IOException)
                    {
                        // the server closed on us while we were still sending: read what it said
                    }
                    var buf = new byte[8192];
                    while (sw.ElapsedMilliseconds < timeoutMs)
                    {
                        try
                        {
                            int n = ns.Read(buf, 0, buf.Length);
                            if (n == 0)
                            {
                                reply.ServerClosed = true;
                                break;
                            }
                            ms.Write(buf, 0, n);
                        }
                        catch (IOException e) when (e.InnerException is SocketException se && se.SocketErrorCode == SocketError.TimedOut)
                        {
                            // keep waiting until the overall timeout
                        }
                        catch (IOException)
                        {
                            reply.ServerClosed = true; // a reset counts as the server closing
                            break;
                        }
                    }
                }
            }
            catch (SocketException)
            {
                reply.ConnectFailed = true;
            }
            reply.Bytes = ms.ToArray();
            reply.ElapsedMs = sw.ElapsedMilliseconds;
            return reply;
        }

        private static Reply Get(int port, string path, string headers = "", string version = "HTTP/1.0", IPAddress ip = null)
            => Exchange(port, Encoding.ASCII.GetBytes("GET " + path + " " + version + "\r\n" + headers + "\r\n"), 8000, ip);

        // ---- off by default, safe to configure ----

        [Test]
        public void TheDefaultsAreTheSafeOnes()
        {
            var o = new StatusServerOptions();
            Assert.IsFalse(o.Enabled, "DEFAULT OFF");
            Assert.AreEqual("127.0.0.1", o.BindAddress);
            Assert.IsNull(o.BearerToken);
            Assert.AreEqual(8, o.MaxConnections);
            Assert.AreEqual(2048, o.MaxRequestLineBytes);
            Assert.AreEqual(8192, o.MaxHeaderBytes);
            Assert.AreEqual(2000, o.ReadTimeoutMs);
        }

        [Test]
        public void ADisabledServerOpensNothing()
        {
            var s = new LoopbackStatusServer(new StatusServerOptions(), registry.Snapshot, health, registry, sink);
            Assert.IsFalse(s.Start());
            Assert.IsFalse(s.IsRunning);
            Assert.AreEqual(0, s.BoundPort);
            Assert.AreEqual(0, s.LiveThreadCount);
            Assert.AreEqual(0, TelemetryTestKit.NativeThreadsNamed("smtel-")?.Count ?? 0);
            Assert.IsTrue(s.Stop());
        }

        [Test]
        public void ANonLoopbackBindIsRefusedWithoutAToken()
        {
            foreach (string address in new[] { "0.0.0.0", "::", "192.168.1.10", "10.0.0.1", "8.8.8.8" })
            {
                var s = new LoopbackStatusServer(new StatusServerOptions { Enabled = true, BindAddress = address }, registry.Snapshot, health, registry, sink);
                var e = Assert.Throws<InvalidOperationException>(() => s.Start(), address);
                StringAssert.Contains("bearer token", e.Message);
                Assert.AreEqual(0, s.LiveThreadCount);
                Assert.IsFalse(s.IsRunning);
            }
            Assert.IsTrue(sink.Lines.Any(l => l.StartsWith("Error", StringComparison.Ordinal) && l.Contains("refusing")), "the refusal is logged");
        }

        [Test]
        public void ATokenThatIsTooShortIsRefused_EvenOnLoopback()
        {
            var s = new LoopbackStatusServer(new StatusServerOptions { Enabled = true, BearerToken = "short" }, registry.Snapshot, health);
            Assert.Throws<InvalidOperationException>(() => s.Start());
        }

        [TestCase("")]
        [TestCase("localhost")]
        [TestCase("not an address")]
        [TestCase("999.1.1.1")]
        [TestCase("127.0.0.1:9000")]
        public void ABindAddressThatIsNotAnIpAddressIsRefused(string address)
        {
            var s = new LoopbackStatusServer(new StatusServerOptions { Enabled = true, BindAddress = address }, registry.Snapshot, health);
            Assert.Throws<InvalidOperationException>(() => s.Start());
        }

        [Test]
        public void ABadPortIsRefused()
        {
            Assert.Throws<InvalidOperationException>(() => new LoopbackStatusServer(new StatusServerOptions { Enabled = true, Port = 70000 }, registry.Snapshot, health).Start());
            Assert.Throws<InvalidOperationException>(() => new LoopbackStatusServer(new StatusServerOptions { Enabled = true, Port = -1 }, registry.Snapshot, health).Start());
        }

        [Test]
        public void APortThatIsInUseMakesStartReturnFalse_NotThrow()
        {
            var blocker = new TcpListener(IPAddress.Loopback, 0);
            blocker.Start();
            try
            {
                int port = ((IPEndPoint)blocker.LocalEndpoint).Port;
                var s = new LoopbackStatusServer(new StatusServerOptions { Enabled = true, Port = port }, registry.Snapshot, health, registry, sink);
                Assert.IsFalse(s.Start());
                Assert.AreEqual(0, s.LiveThreadCount);
                Assert.IsTrue(sink.Lines.Any(l => l.Contains("could not listen")));
                Assert.IsTrue(s.Stop());
            }
            finally
            {
                blocker.Stop();
            }
        }

        [Test]
        public void ConstructionNeedsASnapshotSourceAndAHealthModel()
        {
            Assert.Throws<ArgumentNullException>(() => new LoopbackStatusServer(new StatusServerOptions(), null, health));
            Assert.Throws<ArgumentNullException>(() => new LoopbackStatusServer(new StatusServerOptions(), registry.Snapshot, null));
        }

        // ---- the four endpoints ----

        [Test]
        public void MetricsServesThePrometheusText()
        {
            registry.Counter("sm_login_total{result=\"ok\"}", "Logins").Inc(3);
            registry.Gauge("sm_ratio", "A ratio").Set(0.25);
            LoopbackStatusServer s = Start();
            Reply r = Get(s.BoundPort, "/metrics");
            Assert.AreEqual(200, r.Status, r.Text);
            Assert.AreEqual("text/plain; version=0.0.4; charset=utf-8", r.Header("Content-Type"));
            Assert.AreEqual(Encoding.UTF8.GetByteCount(r.Body).ToString(CultureInfo.InvariantCulture), r.Header("Content-Length"));
            Assert.AreEqual("no-store", r.Header("Cache-Control"));
            Assert.AreEqual("nosniff", r.Header("X-Content-Type-Options"));
            Assert.AreEqual("close", r.Header("Connection"));
            StringAssert.StartsWith("HTTP/1.0 200 OK\r\n", r.Text);
            StringAssert.Contains("# TYPE sm_login_total counter\n", r.Body);
            StringAssert.Contains("sm_login_total{result=\"ok\"} 3\n", r.Body);
            StringAssert.Contains("sm_ratio 0.25\n", r.Body);
            Assert.IsTrue(r.ServerClosed, "no keep-alive: the connection is closed after the response");
        }

        [Test]
        public void HealthzIsLivenessOnly_ReadyzIsReadiness()
        {
            LoopbackStatusServer s = Start();
            Assert.AreEqual(200, Get(s.BoundPort, "/healthz").Status);
            Assert.AreEqual("ok\n", Get(s.BoundPort, "/healthz").Body);
            Reply ready = Get(s.BoundPort, "/readyz");
            Assert.AreEqual(200, ready.Status);
            Assert.AreEqual("ready\n", ready.Body);

            health.SetCheck("database_reachable", false, "no_connection");
            health.SetCheck("hub_linked", false);
            Reply notReady = Get(s.BoundPort, "/readyz");
            Assert.AreEqual(503, notReady.Status);
            Assert.AreEqual("not ready: database_reachable,hub_linked\n", notReady.Body);
            Assert.AreEqual(200, Get(s.BoundPort, "/healthz").Status, "a failing database must never make the liveness probe fail: that is what restarts a process");

            health.SetCheck("database_reachable", true);
            health.SetCheck("hub_linked", true);
            health.SetDraining(true);
            Reply draining = Get(s.BoundPort, "/readyz");
            Assert.AreEqual(503, draining.Status);
            Assert.AreEqual("not ready: draining\n", draining.Body);
            Assert.AreEqual(200, Get(s.BoundPort, "/healthz").Status);
        }

        [Test]
        public void HealthzFailsOnlyWhenTheHeartbeatHasStopped()
        {
            long now = 1_000;
            var h = new HealthModel(() => Interlocked.Read(ref now), 10_000, 0);
            var o = new StatusServerOptions { Enabled = true };
            var s = new LoopbackStatusServer(o, registry.Snapshot, h, registry, sink);
            servers.Add(s);
            Assert.IsTrue(s.Start());
            h.Beat();
            Assert.AreEqual(200, Get(s.BoundPort, "/healthz").Status);
            now += 20_000;
            Reply dead = Get(s.BoundPort, "/healthz");
            Assert.AreEqual(503, dead.Status);
            Assert.AreEqual("not alive\n", dead.Body);
        }

        [Test]
        public void StatusIsRedactedJson()
        {
            const string Name = "bob_the_player";
            const string Ip = "203.0.113.77";
            health.SetCheck("database_reachable", false, "no route to " + Ip + " for " + Name);
            registry.Counter("sm_login_total{account=\"" + Name + "\",ip=\"" + Ip + "\",result=\"ok\"}").Inc();
            registry.Gauge("sm_guard_connections").Set(5);
            LoopbackStatusServer s = Start(null, null, () => new StatusOptions { BuildId = "1.0.0", SloEvaluated = 3, SloFailing = new[] { "fenced_writes_zero" } });
            Reply r = Get(s.BoundPort, "/status");
            Assert.AreEqual(200, r.Status, "status is the report: it is 200 even when not ready");
            Assert.AreEqual("application/json; charset=utf-8", r.Header("Content-Type"));
            StringAssert.DoesNotContain(Name, r.Body);
            StringAssert.DoesNotContain(Ip, r.Body);
            JsonValue doc = MiniJson.Parse(r.Body);
            Assert.AreEqual("sm-status/1", doc.Get("schema").String);
            Assert.IsTrue(doc.Get("live").Bool);
            Assert.IsFalse(doc.Get("ready").Bool);
            Assert.AreEqual("1.0.0", doc.Get("build").String);
            Assert.AreEqual(5, doc.Get("metrics").Get("sm_guard_connections").Number);
            Assert.AreEqual("fenced_writes_zero", doc.Get("slo").Get("failing").Items[0].String);
        }

        [TestCase("/")]
        [TestCase("/metrics/")]
        [TestCase("/METRICS")]
        [TestCase("/metric")]
        [TestCase("/metrics%20")]
        [TestCase("/status/x")]
        [TestCase("/../metrics")]
        [TestCase("/healthz/")]
        [TestCase("/admin")]
        [TestCase("/debug/pprof")]
        [TestCase("//metrics")]
        public void OnlyTheFourPathsExist(string path)
        {
            LoopbackStatusServer s = Start();
            Reply r = Get(s.BoundPort, path);
            Assert.AreEqual(404, r.Status, path);
            Assert.AreEqual("not found\n", r.Body);
        }

        [TestCase("/metrics?x=1")]
        [TestCase("/metrics?format=prometheus&debug=true")]
        [TestCase("/metrics#frag")]
        public void AQueryStringOrFragmentIsIgnored(string target)
        {
            LoopbackStatusServer s = Start();
            Assert.AreEqual(200, Get(s.BoundPort, target).Status);
        }

        [TestCase("POST")]
        [TestCase("PUT")]
        [TestCase("DELETE")]
        [TestCase("PATCH")]
        [TestCase("OPTIONS")]
        [TestCase("HEAD")]
        [TestCase("TRACE")]
        [TestCase("CONNECT")]
        [TestCase("BREW")]
        public void OnlyGetIsAllowed(string method)
        {
            LoopbackStatusServer s = Start();
            Reply r = Exchange(s.BoundPort, Encoding.ASCII.GetBytes(method + " /metrics HTTP/1.0\r\n\r\n"));
            Assert.AreEqual(405, r.Status, method);
            Assert.AreEqual("GET", r.Header("Allow"));
        }

        [TestCase("get")]
        [TestCase("Get")]
        [TestCase("G3T")]
        public void TheMethodIsCaseSensitive(string method)
        {
            LoopbackStatusServer s = Start();
            Reply r = Exchange(s.BoundPort, Encoding.ASCII.GetBytes(method + " /metrics HTTP/1.0\r\n\r\n"));
            Assert.IsTrue(r.Status == 400 || r.Status == 405, method + " -> " + r.Status);
        }

        [Test]
        public void Http11ClientsWithTheUsualHeadersAreServed_AndStillClosed()
        {
            LoopbackStatusServer s = Start();
            Reply r = Get(s.BoundPort, "/metrics", "Host: 127.0.0.1:9100\r\nUser-Agent: Prometheus/2.45\r\nAccept: text/plain\r\nAccept-Encoding: gzip\r\nConnection: keep-alive\r\n", "HTTP/1.1");
            Assert.AreEqual(200, r.Status);
            Assert.IsTrue(r.ServerClosed, "HTTP/1.1 keep-alive is not honoured: one request per connection");
            Assert.AreEqual("close", r.Header("Connection"));
        }

        [Test]
        public void BareLineFeedsAndNoHeadersAreAccepted()
        {
            LoopbackStatusServer s = Start();
            Assert.AreEqual(200, Exchange(s.BoundPort, Encoding.ASCII.GetBytes("GET /healthz HTTP/1.0\n\n")).Status);
            Assert.AreEqual(200, Exchange(s.BoundPort, Encoding.ASCII.GetBytes("GET /healthz HTTP/1.0\r\n\r\n")).Status);
            Assert.AreEqual(200, Exchange(s.BoundPort, Encoding.ASCII.GetBytes("GET /healthz HTTP/1.0\nHost: 127.0.0.1\n\n")).Status);
            Assert.AreEqual(200, Exchange(s.BoundPort, Encoding.ASCII.GetBytes("GET /healthz HTTP/1.1\r\nHost: 127.0.0.1\r\n\r\n")).Status);
        }

        [Test]
        public void OnlyTheFirstOfPipelinedRequestsIsAnswered()
        {
            LoopbackStatusServer s = Start();
            Reply r = Exchange(s.BoundPort, Encoding.ASCII.GetBytes("GET /healthz HTTP/1.1\r\n\r\nGET /readyz HTTP/1.1\r\n\r\nGET /metrics HTTP/1.1\r\n\r\n"));
            Assert.AreEqual(200, r.Status);
            Assert.AreEqual("ok\n", r.Body, "the second and third request were not answered");
            Assert.IsTrue(r.ServerClosed);
        }

        [Test]
        public void ARequestWithABodyIsRefused()
        {
            LoopbackStatusServer s = Start();
            Assert.AreEqual(400, Exchange(s.BoundPort, Encoding.ASCII.GetBytes("GET /metrics HTTP/1.1\r\nContent-Length: 5\r\n\r\nhello")).Status);
            Assert.AreEqual(400, Exchange(s.BoundPort, Encoding.ASCII.GetBytes("GET /metrics HTTP/1.1\r\nTransfer-Encoding: chunked\r\n\r\n0\r\n\r\n")).Status);
            Assert.AreEqual(200, Exchange(s.BoundPort, Encoding.ASCII.GetBytes("GET /metrics HTTP/1.1\r\nContent-Length: 0\r\n\r\n")).Status, "an explicit zero is no body");
        }

        // ---- limits ----

        private static string PaddedTarget(int totalRequestLineChars)
        {
            // "GET /metrics?<padding> HTTP/1.0" has this many characters
            const string Fixed = "GET /metrics? HTTP/1.0";
            return "/metrics?" + new string('a', totalRequestLineChars - Fixed.Length);
        }

        [Test]
        public void TheRequestLineIsLimitedTo2KiB()
        {
            LoopbackStatusServer s = Start();
            Assert.AreEqual(200, Exchange(s.BoundPort, Encoding.ASCII.GetBytes("GET " + PaddedTarget(2048).Substring(0) + " HTTP/1.0\r\n\r\n")).Status, "exactly 2048 characters is allowed");
            Reply tooLong = Exchange(s.BoundPort, Encoding.ASCII.GetBytes("GET " + PaddedTarget(2049) + " HTTP/1.0\r\n\r\n"));
            Assert.AreEqual(414, tooLong.Status);
            Reply huge = Exchange(s.BoundPort, Encoding.ASCII.GetBytes("GET /" + new string('a', 5_000_000)));
            Assert.AreEqual(414, huge.Status, "five megabytes without a line break");
            Reply noBreak = Exchange(s.BoundPort, Encoding.ASCII.GetBytes("GET /" + new string('a', 3000)));
            Assert.AreEqual(414, noBreak.Status);
            Assert.AreEqual(200, Get(s.BoundPort, "/healthz").Status, "and the server is still fine");
        }

        [Test]
        public void TheHeadersAreLimitedTo8KiB()
        {
            LoopbackStatusServer s = Start();
            string ok = "X-Pad: " + new string('a', 8192 - 7 - 2 - 2) + "\r\n"; // header block of exactly 8192 bytes with the final blank line
            Assert.AreEqual(200, Exchange(s.BoundPort, Encoding.ASCII.GetBytes("GET /healthz HTTP/1.0\r\n" + ok + "\r\n")).Status);
            Reply tooBig = Exchange(s.BoundPort, Encoding.ASCII.GetBytes("GET /healthz HTTP/1.0\r\nX-Pad: " + new string('a', 8200) + "\r\n\r\n"));
            Assert.AreEqual(431, tooBig.Status);
            var many = new StringBuilder("GET /healthz HTTP/1.0\r\n");
            for (int i = 0; i < 2000; i++)
                many.Append("X-H").Append(i).Append(": v\r\n");
            Reply manyHeaders = Exchange(s.BoundPort, Encoding.ASCII.GetBytes(many.ToString() + "\r\n"));
            Assert.AreEqual(431, manyHeaders.Status, "2000 short headers are over 8 KiB too");
            var sixtyFive = new StringBuilder("GET /healthz HTTP/1.0\r\n");
            for (int i = 0; i < 65; i++)
                sixtyFive.Append("X-H").Append(i).Append(": v\r\n");
            Assert.AreEqual(400, Exchange(s.BoundPort, Encoding.ASCII.GetBytes(sixtyFive.ToString() + "\r\n")).Status, "more than 64 header lines");
            Reply endless = Exchange(s.BoundPort, Encoding.ASCII.GetBytes("GET /healthz HTTP/1.0\r\nX-Pad: " + new string('a', 5_000_000)));
            Assert.AreEqual(431, endless.Status);
            Assert.AreEqual(200, Get(s.BoundPort, "/healthz").Status);
        }

        [Test]
        public void MalformedRequestsAreAnswered400_AndNeverCrashAnything()
        {
            LoopbackStatusServer s = Start();
            var bad = new[]
            {
                "\r\n\r\n", "GET\r\n\r\n", "GET /\r\n\r\n", "GET / HTTP/9.9\r\n\r\n", "GET / FTP/1.0\r\n\r\n", "GET  / HTTP/1.0\r\n\r\n", "GET / HTTP/1.0 extra\r\n\r\n",
                "GET metrics HTTP/1.0\r\n\r\n", "GET /metrics HTTP/1.0\r\nno colon here\r\n\r\n", "GET /metrics HTTP/1.0\r\n: empty name\r\n\r\n",
                "GET /metrics HTTP/1.0\r\n folded: header\r\n\r\n", "GET /metrics HTTP/1.0\r\nBad\u0001Header: x\r\n\r\n", "GET /metrics HTTP/1.0\u0001\r\n\r\n",
                "GET /metrics HTTP/1.0\r\nX: \u007f\r\n\r\n", "GET /caf\u00e9 HTTP/1.0\r\n\r\n",
            };
            foreach (string request in bad)
            {
                Reply r = Exchange(s.BoundPort, Encoding.UTF8.GetBytes(request));
                Assert.IsTrue(r.Status == 400, request.Replace("\r", "\\r").Replace("\n", "\\n") + " -> " + r.Status);
            }
            Assert.AreEqual(200, Get(s.BoundPort, "/healthz").Status);
        }

        [Test]
        public void GarbageAndFuzzedRequestsNeverHurtTheServer()
        {
            // a short read deadline: most garbage never completes a request line, and the server (rightly) waits for its deadline before it gives up
            LoopbackStatusServer s = Start(o => o.ReadTimeoutMs = 150);
            var rnd = new Random(2026);
            string alphabet = "GET POST/ HTTP/1.01\r\n:abcdefXYZ?&=%-_.\t" + (char)0 + (char)1 + (char)0x7f + (char)0xe9;
            int ok = 0;
            for (int n = 0; n < 160; n++)
            {
                byte[] data;
                switch (n % 4)
                {
                    case 0: // pure random bytes
                        data = new byte[rnd.Next(1, 3000)];
                        rnd.NextBytes(data);
                        break;
                    case 1: // random text from a request-like alphabet
                    {
                        var chars = new char[rnd.Next(1, 300)];
                        for (int i = 0; i < chars.Length; i++)
                            chars[i] = alphabet[rnd.Next(alphabet.Length)];
                        data = Encoding.UTF8.GetBytes(new string(chars));
                        break;
                    }
                    case 2: // a valid request with a few bytes changed
                    {
                        data = Encoding.ASCII.GetBytes("GET /metrics HTTP/1.1\r\nHost: 127.0.0.1\r\nAccept: */*\r\n\r\n");
                        for (int m = rnd.Next(1, 4); m > 0; m--)
                            data[rnd.Next(data.Length)] = (byte)rnd.Next(256);
                        break;
                    }
                    default: // a valid request cut short, then the client leaves
                    {
                        byte[] full = Encoding.ASCII.GetBytes("GET /metrics HTTP/1.1\r\nHost: 127.0.0.1\r\n\r\n");
                        data = full.Take(rnd.Next(0, full.Length - 1)).ToArray();
                        break;
                    }
                }
                Reply r = Exchange(s.BoundPort, data, 1500);
                if (r.Status != 0)
                {
                    Assert.IsTrue(r.Status == 200 || r.Status == 400 || r.Status == 404 || r.Status == 405 || r.Status == 408 || r.Status == 414 || r.Status == 431 || r.Status == 401 || r.Status == 421, "status " + r.Status);
                    // every answer is a complete, well-formed one
                    Assert.AreEqual(Encoding.UTF8.GetByteCount(r.Body).ToString(CultureInfo.InvariantCulture), r.Header("Content-Length"));
                    ok++;
                }
            }
            Assert.Greater(ok, 60);
            Assert.AreEqual(200, Get(s.BoundPort, "/readyz").Status, "healthy after 160 hostile connections");
            Assert.IsTrue(TelemetryTestKit.Eventually(() => s.ActiveConnections == 0 && s.LiveThreadCount == 1, 5000), "active " + s.ActiveConnections + ", threads " + s.LiveThreadCount);
            Assert.LessOrEqual(s.PeakThreadCount, 1 + 8);
        }

        // ---- slow clients ----

        [Test]
        public void ASlowlorisIsCutOffAfterTwoSeconds_WhateverItsPace()
        {
            LoopbackStatusServer s = Start();
            // one byte every 300 ms: every single read is fast, the request as a whole never finishes
            Reply r = Exchange(s.BoundPort, Encoding.ASCII.GetBytes("GET /metrics HTTP/1.0\r\nX-A: " + new string('b', 60) + "\r\n\r\n"), 9000, null, 1, 300);
            Assert.IsTrue(r.ServerClosed, "the server hung up");
            Assert.GreaterOrEqual(r.ElapsedMs, 1500, "not before its 2 s deadline");
            Assert.LessOrEqual(r.ElapsedMs, 4000, "and not long after it: " + r.ElapsedMs + " ms");
            Assert.AreEqual(408, r.Status);
            Assert.AreEqual(200, Get(s.BoundPort, "/healthz").Status);
        }

        [Test]
        public void AConnectionThatSendsNothingIsClosedAfterTwoSeconds()
        {
            LoopbackStatusServer s = Start();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            using (var c = new TcpClient())
            {
                c.Connect(IPAddress.Loopback, s.BoundPort);
                NetworkStream ns = c.GetStream();
                ns.ReadTimeout = 6000;
                var buf = new byte[1024];
                int total = 0;
                int n;
                while ((n = ns.Read(buf, 0, buf.Length)) > 0)
                    total += n;
                Assert.AreEqual(0, n);
                StringAssert.StartsWith("HTTP/1.0 408", Encoding.ASCII.GetString(buf, 0, Math.Min(total, 12)));
            }
            Assert.GreaterOrEqual(sw.ElapsedMilliseconds, 1500);
            Assert.LessOrEqual(sw.ElapsedMilliseconds, 4000);
        }

        [Test]
        public void EightSlowClientsFillTheServer_TheNinthIsToldBusyAtOnce_AndItRecovers()
        {
            LoopbackStatusServer s = Start(o => o.ReadTimeoutMs = 2000);
            var held = new List<TcpClient>();
            try
            {
                for (int i = 0; i < 8; i++)
                {
                    var c = new TcpClient();
                    c.Connect(IPAddress.Loopback, s.BoundPort);
                    c.GetStream().Write(Encoding.ASCII.GetBytes("GET /metrics HTTP/1.0\r\nX-Slow: "), 0, 31);
                    held.Add(c);
                }
                Assert.IsTrue(TelemetryTestKit.Eventually(() => s.ActiveConnections == 8, 3000), "active " + s.ActiveConnections);
                var sw = System.Diagnostics.Stopwatch.StartNew();
                Reply ninth = Get(s.BoundPort, "/readyz");
                Assert.AreEqual(503, ninth.Status, ninth.Text);
                Assert.AreEqual("busy\n", ninth.Body);
                Assert.Less(sw.ElapsedMilliseconds, 1000, "told at once, not after a deadline");
                Assert.LessOrEqual(s.PeakThreadCount, 9, "one accept thread and at most eight connection threads");
                Assert.AreEqual(8, s.ActiveConnections);
                // liveness is answered by the accept thread itself when every slot is taken: no thread, no slot
                Reply live = Get(s.BoundPort, "/healthz");
                Assert.AreEqual(200, live.Status, live.Text);
                Assert.LessOrEqual(s.PeakThreadCount, 9, "the liveness answer did not take a thread");
                Assert.AreEqual(8, s.ActiveConnections);
            }
            finally
            {
                // the slow clients are timed out by the server
                Assert.IsTrue(TelemetryTestKit.Eventually(() => s.ActiveConnections == 0, 6000), "the slots are freed by the deadline: " + s.ActiveConnections);
                foreach (TcpClient c in held)
                    c.Close();
            }
            Assert.AreEqual(200, Get(s.BoundPort, "/healthz").Status, "after the slow clients are gone the server serves again");
            Assert.AreEqual(1, TelemetryTestKit.Value(registry, "sm_status_requests_total", "result", "busy"));
            Assert.GreaterOrEqual(TelemetryTestKit.Value(registry, "sm_status_requests_total", "result", "timeout"), 8);
        }

        [Test]
        public void AClientThatDoesNotReadTheAnswerCannotHoldTheServerHostage()
        {
            // an answer of megabytes (thousands of histogram series) to clients that never read it
            registry = TelemetryTestKit.NewRegistry(o =>
            {
                o.MaxSeriesPerFamily = 10_000;
                o.MaxTotalSeries = 50_000;
                o.MaxCachedNames = 50_000;
            });
            for (int i = 0; i < 4000; i++)
                registry.Histogram("sm_hostage_ms{rpc=\"r" + i + "\"}").Observe(i % 50);
            LoopbackStatusServer s = Start(o =>
            {
                o.WriteTimeoutMs = 1000;
                o.MetricsCacheMs = 60_000;
            });
            var held = new List<TcpClient>();
            try
            {
                for (int i = 0; i < 8; i++)
                {
                    var c = new TcpClient();
                    c.ReceiveBufferSize = 1024;
                    c.Connect(IPAddress.Loopback, s.BoundPort);
                    byte[] request = Encoding.ASCII.GetBytes("GET /metrics HTTP/1.0\r\n\r\n");
                    c.GetStream().Write(request, 0, request.Length);
                    held.Add(c);
                }
                Assert.IsTrue(TelemetryTestKit.Eventually(() => s.ActiveConnections == 8, 5000), "all eight are being served: " + s.ActiveConnections);
                Thread.Sleep(300);
                Assert.AreEqual(8, s.ActiveConnections, "the server is blocked sending to clients that do not read (if this fails, the answer fits in the socket buffers and the test proves nothing)");
                Assert.IsTrue(TelemetryTestKit.Eventually(() => s.ActiveConnections == 0, 8000), "the slots are freed by the write deadline, not held for ever: " + s.ActiveConnections);
            }
            finally
            {
                foreach (TcpClient c in held)
                    c.Close();
            }
            Assert.AreEqual(200, Get(s.BoundPort, "/healthz").Status);
        }

        // ---- floods ----

        [Test]
        public void AConcurrentFloodIsBounded_ThreadsMemoryAndCorrectness()
        {
            LoopbackStatusServer s = Start();
            long memoryBefore = GC.GetTotalMemory(true);
            int baselineThreads = TelemetryTestKit.NativeThreadsNamed("smtel-")?.Count ?? 0;
            long ok = 0, busy = 0, failed = 0, malformed = 0;
            var maxNative = 0;
            var threads = new List<Thread>();
            var stop = new ManualResetEventSlim(false);
            for (int t = 0; t < 32; t++)
            {
                var th = new Thread(() =>
                {
                    for (int i = 0; i < 40; i++)
                    {
                        Reply r = Exchange(s.BoundPort, Encoding.ASCII.GetBytes("GET /healthz HTTP/1.0\r\n\r\n"), 8000);
                        if (r.ConnectFailed || r.Bytes.Length == 0)
                            Interlocked.Increment(ref failed);
                        else if (r.Status == 200 && r.Body == "ok\n")
                            Interlocked.Increment(ref ok);
                        else if (r.Status == 503 && r.Body == "busy\n")
                            Interlocked.Increment(ref busy);
                        else
                            Interlocked.Increment(ref malformed);
                    }
                });
                threads.Add(th);
                th.Start();
            }
            var watcher = new Thread(() =>
            {
                while (!stop.IsSet)
                {
                    List<string> names = TelemetryTestKit.NativeThreadsNamed("smtel-");
                    if (names != null)
                        maxNative = Math.Max(maxNative, names.Count);
                    Thread.Sleep(2);
                }
            });
            watcher.Start();
            foreach (Thread th in threads)
                Assert.IsTrue(th.Join(120_000));
            stop.Set();
            watcher.Join();
            TestContext.Out.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "MEASURED flood (32 client threads x 40 requests, 4-core shared container, .NET 8): {0} served, {1} told busy, {2} failed to connect or were reset, {3} malformed; peak server threads {4}; peak native smtel threads {5}",
                ok, busy, failed, malformed, s.PeakThreadCount, maxNative));
            Assert.AreEqual(0, malformed, "every answer is a complete 200 or 503, never anything else");
            Assert.Greater(ok, 32 * 40 / 4, "a good share of a flood is still served");
            Assert.LessOrEqual(s.PeakThreadCount, 1 + 8, "bounded: one accept thread and at most eight connection threads");
            if (TelemetryTestKit.NativeThreadsNamed("smtel-") != null)
                Assert.LessOrEqual(maxNative, 1 + 8 + 1, "native threads seen by the OS");
            Assert.IsTrue(TelemetryTestKit.Eventually(() => s.ActiveConnections == 0 && s.LiveThreadCount == 1, 5000));
            Assert.AreEqual(200, Get(s.BoundPort, "/metrics").Status, "the server is healthy after the flood");
            long memoryAfter = GC.GetTotalMemory(true);
            Assert.Less(memoryAfter - memoryBefore, 25L * 1024 * 1024, "memory after the flood: " + (memoryAfter - memoryBefore) + " bytes more");
            Assert.LessOrEqual(sink.Count, 5, "a flood is not a log flood: nothing is logged per request");
        }

        [Test]
        public void AFloodOfMetricsScrapesCostsOneFormattingPerCacheInterval()
        {
            int snapshots = 0;
            LoopbackStatusServer s = Start(o => o.MetricsCacheMs = 60_000, () =>
            {
                Interlocked.Increment(ref snapshots);
                return registry.Snapshot();
            });
            for (int i = 0; i < 60; i++)
                Assert.AreEqual(200, Get(s.BoundPort, "/metrics").Status);
            Assert.AreEqual(200, Get(s.BoundPort, "/status").Status);
            Assert.AreEqual(1, snapshots, "61 requests, one snapshot");
        }

        [Test]
        public void WithNoCacheEveryScrapeSeesFreshData()
        {
            var c = registry.Counter("sm_fresh_total");
            LoopbackStatusServer s = Start(o => o.MetricsCacheMs = 0);
            c.Inc();
            StringAssert.Contains("sm_fresh_total 1\n", Get(s.BoundPort, "/metrics").Body);
            c.Inc(4);
            StringAssert.Contains("sm_fresh_total 5\n", Get(s.BoundPort, "/metrics").Body);
        }

        [Test]
        public void AFailingSnapshotSourceIsA500_NotACrash()
        {
            int calls = 0;
            LoopbackStatusServer s = Start(o => o.MetricsCacheMs = 0, () =>
            {
                if (Interlocked.Increment(ref calls) <= 2)
                    throw new InvalidOperationException("secret connection string Password=hunter2");
                return registry.Snapshot();
            });
            Reply r = Get(s.BoundPort, "/metrics");
            Assert.AreEqual(500, r.Status);
            StringAssert.DoesNotContain("hunter2", r.Text, "an exception's text never reaches a client");
            Assert.AreEqual(500, Get(s.BoundPort, "/status").Status);
            Assert.AreEqual(200, Get(s.BoundPort, "/metrics").Status, "and the next request works");
            Assert.AreEqual(200, Get(s.BoundPort, "/healthz").Status);
        }

        [Test]
        public void RequestsAreCountedByResult()
        {
            LoopbackStatusServer s = Start();
            Get(s.BoundPort, "/healthz");
            Get(s.BoundPort, "/metrics");
            Get(s.BoundPort, "/nope");
            Exchange(s.BoundPort, Encoding.ASCII.GetBytes("POST /metrics HTTP/1.0\r\n\r\n"));
            Exchange(s.BoundPort, Encoding.ASCII.GetBytes("garbage\r\n\r\n"));
            health.SetCheck("hub_linked", false);
            Get(s.BoundPort, "/readyz");
            Exchange(s.BoundPort, Encoding.ASCII.GetBytes("GET /" + new string('a', 3000)));
            Assert.AreEqual(2, TelemetryTestKit.Value(registry, "sm_status_requests_total", "result", "ok"));
            Assert.AreEqual(1, TelemetryTestKit.Value(registry, "sm_status_requests_total", "result", "not_found"));
            Assert.AreEqual(1, TelemetryTestKit.Value(registry, "sm_status_requests_total", "result", "method_not_allowed"));
            Assert.AreEqual(1, TelemetryTestKit.Value(registry, "sm_status_requests_total", "result", "bad_request"));
            Assert.AreEqual(1, TelemetryTestKit.Value(registry, "sm_status_requests_total", "result", "unavailable"));
            Assert.AreEqual(1, TelemetryTestKit.Value(registry, "sm_status_requests_total", "result", "too_large"));
            Assert.AreEqual(s.ServedCount, 2);
        }

        [Test]
        public void ConnectionsAreBoundedByTheOptionAlso()
        {
            LoopbackStatusServer s = Start(o => o.MaxConnections = 2);
            var held = new List<TcpClient>();
            try
            {
                for (int i = 0; i < 2; i++)
                {
                    var c = new TcpClient();
                    c.Connect(IPAddress.Loopback, s.BoundPort);
                    c.GetStream().Write(Encoding.ASCII.GetBytes("GET "), 0, 4);
                    held.Add(c);
                }
                Assert.IsTrue(TelemetryTestKit.Eventually(() => s.ActiveConnections == 2, 3000));
                Assert.AreEqual(503, Get(s.BoundPort, "/metrics").Status);
            }
            finally
            {
                foreach (TcpClient c in held)
                    c.Close();
            }
            Assert.IsTrue(TelemetryTestKit.Eventually(() => s.ActiveConnections == 0, 5000));
            Assert.AreEqual(200, Get(s.BoundPort, "/healthz").Status);
        }

        // ---- the token ----

        [Test]
        public void ANonLoopbackBindWithATokenRequiresItOnEveryRequest()
        {
            const string Token = "correct-horse-battery-staple";
            LoopbackStatusServer s = Start(o =>
            {
                o.BindAddress = "0.0.0.0";
                o.BearerToken = Token;
            });
            foreach (string path in new[] { "/metrics", "/healthz", "/readyz", "/status", "/nope" })
            {
                Reply none = Get(s.BoundPort, path);
                Assert.AreEqual(401, none.Status, path);
                Assert.AreEqual("Bearer", none.Header("WWW-Authenticate"));
                Assert.AreEqual(401, Get(s.BoundPort, path, "Authorization: Bearer wrong-token-value-1234\r\n").Status);
            }
            Assert.AreEqual(200, Get(s.BoundPort, "/healthz", "Authorization: Bearer " + Token + "\r\n").Status);
            Assert.AreEqual(200, Get(s.BoundPort, "/metrics", "Authorization: Bearer " + Token + "\r\n").Status);
            Assert.AreEqual(404, Get(s.BoundPort, "/nope", "Authorization: Bearer " + Token + "\r\n").Status, "with the token, a missing path is a 404; without it nothing is revealed");
            Assert.AreEqual(405, Exchange(s.BoundPort, Encoding.ASCII.GetBytes("POST /metrics HTTP/1.0\r\nAuthorization: Bearer " + Token + "\r\n\r\n")).Status);
            Assert.AreEqual(401, Exchange(s.BoundPort, Encoding.ASCII.GetBytes("POST /metrics HTTP/1.0\r\n\r\n")).Status, "an anonymous client learns nothing about methods either");
            Assert.IsTrue(sink.Lines.Any(l => l.StartsWith("Security", StringComparison.Ordinal) && l.Contains("plain HTTP")), "the plaintext warning is logged");
        }

        [TestCase("Authorization: bearer {0}\r\n", 200)]
        [TestCase("authorization: Bearer {0}\r\n", 200)]
        [TestCase("AUTHORIZATION:   BEARER    {0}   \r\n", 200)]
        [TestCase("Authorization:Bearer {0}\r\n", 200)]
        [TestCase("Authorization: Basic {0}\r\n", 401)]
        [TestCase("Authorization: {0}\r\n", 401)]
        [TestCase("Authorization: Bearer\r\n", 401)]
        [TestCase("Authorization: Bearer \r\n", 401)]
        [TestCase("Authorization: Bearer {0}x\r\n", 401)]
        [TestCase("Authorization: Bearer x{0}\r\n", 401)]
        [TestCase("Authorization: Bearer {0} {0}\r\n", 401)]
        [TestCase("X-Authorization: Bearer {0}\r\n", 401)]
        [TestCase("Proxy-Authorization: Bearer {0}\r\n", 401)]
        public void TheTokenIsMatchedExactly(string headerTemplate, int expected)
        {
            const string Token = "0123456789abcdef-token";
            LoopbackStatusServer s = Start(o => o.BearerToken = Token);
            Assert.AreEqual(expected, Get(s.BoundPort, "/healthz", string.Format(CultureInfo.InvariantCulture, headerTemplate, Token)).Status, headerTemplate);
        }

        [Test]
        public void AFirstAuthorizationHeaderWins_ADuplicateCannotSmuggleAToken()
        {
            const string Token = "0123456789abcdef-token";
            LoopbackStatusServer s = Start(o => o.BearerToken = Token);
            Assert.AreEqual(401, Get(s.BoundPort, "/healthz", "Authorization: Bearer nope-nope-nope-nope\r\nAuthorization: Bearer " + Token + "\r\n").Status);
            Assert.AreEqual(200, Get(s.BoundPort, "/healthz", "Authorization: Bearer " + Token + "\r\nAuthorization: Bearer nope\r\n").Status);
        }

        [Test]
        public void TokensOfEveryLengthAreRefusedTheSameWay()
        {
            const string Token = "0123456789abcdef-token";
            LoopbackStatusServer s = Start(o => o.BearerToken = Token);
            for (int len = 0; len <= 100; len += 7)
            {
                string guess = new string('x', len);
                Assert.AreEqual(401, Get(s.BoundPort, "/healthz", "Authorization: Bearer " + guess + "\r\n").Status, "length " + len);
            }
            // prefixes and extensions of the real token
            for (int len = 1; len < Token.Length; len++)
                Assert.AreEqual(401, Get(s.BoundPort, "/healthz", "Authorization: Bearer " + Token.Substring(0, len) + "\r\n").Status, "prefix " + len);
            Assert.AreEqual(401, Get(s.BoundPort, "/healthz", "Authorization: Bearer " + Token + Token + "\r\n").Status);
        }

        [Test]
        public void GuessingTheTokenIsSlowedDown()
        {
            LoopbackStatusServer s = Start(o => o.BearerToken = "0123456789abcdef-token");
            var sw = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < 5; i++)
                Assert.AreEqual(401, Get(s.BoundPort, "/healthz", "Authorization: Bearer guess" + i + "\r\n").Status);
            Assert.GreaterOrEqual(sw.ElapsedMilliseconds, 5 * 90, "every wrong guess costs the guesser about 100 ms");
        }

        [Test]
        public void ATokenOnLoopbackIsRequiredToo()
        {
            LoopbackStatusServer s = Start(o => o.BearerToken = "0123456789abcdef-token");
            Assert.AreEqual(401, Get(s.BoundPort, "/healthz").Status);
            Assert.AreEqual(200, Get(s.BoundPort, "/healthz", "Authorization: Bearer 0123456789abcdef-token\r\n").Status);
        }

        // ---- addresses ----

        [Test]
        public void IPv6LoopbackWorksWhereTheMachineHasIt()
        {
            if (!Socket.OSSupportsIPv6)
                Assert.Ignore("no IPv6 here");
            LoopbackStatusServer s;
            try
            {
                s = Start(o => o.BindAddress = "::1");
            }
            catch (AssertionException)
            {
                Assert.Ignore("::1 cannot be bound here");
                return;
            }
            Assert.AreEqual(200, Get(s.BoundPort, "/healthz", "", "HTTP/1.0", IPAddress.IPv6Loopback).Status);
            Assert.IsTrue(TelemetryTestKit.Eventually(() => s.LiveThreadCount - 1 - s.ActiveConnections == 0, 5000), "threads " + s.LiveThreadCount + ", active " + s.ActiveConnections);
        }

        [Test]
        public void TheDefaultBindingIsReachableOnLoopbackOnly()
        {
            LoopbackStatusServer s = Start();
            IPEndPoint ep = null;
            using (var probe = new TcpClient())
            {
                probe.Connect(IPAddress.Loopback, s.BoundPort);
                ep = (IPEndPoint)probe.Client.RemoteEndPoint;
            }
            Assert.IsTrue(IPAddress.IsLoopback(ep.Address));
            // every non-loopback address of this machine refuses the connection: the listener is not bound to it
            foreach (System.Net.NetworkInformation.NetworkInterface nic in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
                foreach (System.Net.NetworkInformation.UnicastIPAddressInformation ua in nic.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(ua.Address))
                        continue;
                    Reply r = Exchange(s.BoundPort, Encoding.ASCII.GetBytes("GET /healthz HTTP/1.0\r\n\r\n"), 3000, ua.Address);
                    Assert.IsTrue(r.ConnectFailed || r.Bytes.Length == 0, "a non-loopback address (" + (ua.Address.ToString().Length > 0 ? "redacted" : "") + ") must not be served");
                }
        }

        // ---- stopping ----

        [Test]
        public void StopLeavesNoThreadAndFreesThePort()
        {
            LoopbackStatusServer s = Start();
            int port = s.BoundPort;
            for (int i = 0; i < 5; i++)
                Assert.AreEqual(200, Get(port, "/metrics").Status);
            // the client has the whole answer once it sees the server close, but the connection thread may still be lingering for a moment (it drains what the client might still send before it closes): wait for it
            Assert.IsTrue(TelemetryTestKit.Eventually(() => s.ActiveConnections == 0 && s.LiveThreadCount == 1, 5000), "idle again: active " + s.ActiveConnections + ", threads " + s.LiveThreadCount);
            List<string> native = TelemetryTestKit.NativeThreadsNamed("smtel-");
            if (native != null)
                Assert.IsTrue(TelemetryTestKit.Eventually(() => TelemetryTestKit.NativeThreadsNamed("smtel-").Count == 1, 5000), "the accept thread, nothing else, while idle: " + string.Join(",", TelemetryTestKit.NativeThreadsNamed("smtel-")));
            Assert.IsTrue(s.Stop());
            Assert.AreEqual(0, s.LiveThreadCount);
            Assert.IsFalse(s.IsRunning);
            if (native != null)
                Assert.IsTrue(TelemetryTestKit.Eventually(() => TelemetryTestKit.NativeThreadsNamed("smtel-").Count == 0, 3000), "no thread of the server is left");
            Assert.IsTrue(s.Stop(), "stopping twice is fine");

            // the port is free: a plain listener can take it at once ...
            var again = new TcpListener(IPAddress.Loopback, port);
            again.Start();
            again.Stop();
            // ... and so can a new server
            var second = new LoopbackStatusServer(new StatusServerOptions { Enabled = true, Port = port }, registry.Snapshot, health, registry, sink);
            servers.Add(second);
            Assert.IsTrue(second.Start(), "the same port again, immediately");
            Assert.AreEqual(port, second.BoundPort);
            Assert.AreEqual(200, Get(port, "/healthz").Status);
            Assert.IsTrue(second.Stop());
            // and nobody answers any more
            Reply gone = Get(port, "/healthz");
            Assert.IsTrue(gone.ConnectFailed || gone.Bytes.Length == 0);
        }

        [Test]
        public void StopWhileClientsAreStillConnectedFinishesQuickly()
        {
            LoopbackStatusServer s = Start(o => o.ReadTimeoutMs = 60_000);
            var held = new List<TcpClient>();
            for (int i = 0; i < 8; i++)
            {
                var c = new TcpClient();
                c.Connect(IPAddress.Loopback, s.BoundPort);
                c.GetStream().Write(Encoding.ASCII.GetBytes("GET /metrics HTTP/1.0\r\nX-Slow: "), 0, 31);
                held.Add(c);
            }
            Assert.IsTrue(TelemetryTestKit.Eventually(() => s.ActiveConnections == 8, 3000));
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Assert.IsTrue(s.Stop(), "every connection thread leaves: they check the stop flag between short waits");
            Assert.Less(sw.ElapsedMilliseconds, 2000, "stopped in " + sw.ElapsedMilliseconds + " ms although the read deadline was a minute");
            Assert.AreEqual(0, s.LiveThreadCount);
            foreach (TcpClient c in held)
                c.Close();
        }

        [Test]
        public void StopWithClientsInEveryStateLeavesNoThreadBehind_RoundAfterRound()
        {
            // Stop() joins the accept thread and every connection thread, so it returns true only when the managed threads are really gone (a counter reaching zero would not prove that). The operating system lists a thread
            // until its native exit has finished, a moment after the join, so the native check waits a short, bounded time
            if (TelemetryTestKit.NativeThreadsNamed("smtel-") == null)
                Assert.Ignore("/proc is not available here");
            for (int round = 0; round < 40; round++)
            {
                LoopbackStatusServer s = Start();
                var held = new List<TcpClient>();
                try
                {
                    for (int i = 0; i < 6; i++)
                    {
                        var c = new TcpClient();
                        c.Connect(IPAddress.Loopback, s.BoundPort);
                        byte[] data = Encoding.ASCII.GetBytes(i % 2 == 0 ? "GET /healthz HTTP/1.0\r\n\r\n" : "GET /heal"); // half of them complete, half of them are cut short
                        c.GetStream().Write(data, 0, data.Length);
                        held.Add(c);
                    }
                    Thread.Sleep(round % 4 * 4);
                    Assert.IsTrue(s.Stop(), "round " + round);
                    Assert.AreEqual(0, s.LiveThreadCount, "round " + round);
                    Assert.IsTrue(TelemetryTestKit.Eventually(() => TelemetryTestKit.NativeThreadsNamed("smtel-").Count == 0, 3000), "round " + round + ": still listed after Stop: " + string.Join(",", TelemetryTestKit.NativeThreadsNamed("smtel-")));
                }
                finally
                {
                    foreach (TcpClient c in held)
                        c.Close();
                }
            }
        }

        [Test]
        public void NonsenseLimitsAreClamped_NotTrusted()
        {
            // zero, negative and gigantic settings must not make a server that answers nobody, waits for ever, or allocates gigabytes: they are clamped to sane bounds
            LoopbackStatusServer s = Start(o =>
            {
                o.MaxConnections = 0;
                o.MaxRequestLineBytes = int.MaxValue;
                o.MaxHeaderBytes = int.MaxValue;
                o.WriteTimeoutMs = -5;
                o.MetricsCacheMs = -1;
                o.StopTimeoutMs = int.MinValue;
            });
            Assert.AreEqual(200, Get(s.BoundPort, "/healthz").Status, "a zero connection limit still means one connection");
            Assert.IsTrue(TelemetryTestKit.Eventually(() => s.ActiveConnections == 0, 5000), "the only slot is free again (the finished connection may still be draining for a moment)");
            Assert.AreEqual(200, Get(s.BoundPort, "/metrics").Status, "a negative write timeout and cache time are bounded, not trusted");
            Assert.IsTrue(TelemetryTestKit.Eventually(() => s.ActiveConnections == 0, 5000));
            // the request line limit is capped at 64 KiB and the header limit at 256 KiB even though 2 GiB was asked for
            Reply tooLong = Exchange(s.BoundPort, Encoding.ASCII.GetBytes("GET /" + new string('a', 70_000) + " HTTP/1.0\r\n\r\n"));
            Assert.AreEqual(414, tooLong.Status);
            Assert.IsTrue(TelemetryTestKit.Eventually(() => s.ActiveConnections == 0, 5000));
            Reply hugeHeader = Exchange(s.BoundPort, Encoding.ASCII.GetBytes("GET /healthz HTTP/1.0\r\nX-Pad: " + new string('a', 400_000) + "\r\n\r\n"));
            Assert.AreEqual(431, hugeHeader.Status);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Assert.IsTrue(s.Stop());
            Assert.Less(sw.ElapsedMilliseconds, 3000, "a negative stop timeout does not make Stop wait for ever or not at all");

            // a read timeout of zero is raised to the minimum (50 ms): a client that says nothing is answered 408 after about that long, neither at once nor never
            LoopbackStatusServer zero = Start(o => o.ReadTimeoutMs = 0);
            var silent = System.Diagnostics.Stopwatch.StartNew();
            using (var c = new TcpClient())
            {
                c.Connect(IPAddress.Loopback, zero.BoundPort);
                NetworkStream ns = c.GetStream();
                ns.ReadTimeout = 5000;
                var buf = new byte[256];
                int total = 0;
                int n;
                while ((n = ns.Read(buf, 0, buf.Length)) > 0)
                    total += n;
                StringAssert.StartsWith("HTTP/1.0 408", Encoding.ASCII.GetString(buf, 0, Math.Min(total, 12)));
            }
            Assert.GreaterOrEqual(silent.ElapsedMilliseconds, 40, "not an instant timeout");
            Assert.Less(silent.ElapsedMilliseconds, 2000);

            // the other end: absurdly large timeouts are bounded too (two minutes at most), so a client cannot hold a slot for a day
            LoopbackStatusServer big = Start(o =>
            {
                o.ReadTimeoutMs = int.MaxValue;
                o.WriteTimeoutMs = int.MaxValue;
                o.StopTimeoutMs = int.MaxValue;
            });
            Assert.AreEqual(200, Get(big.BoundPort, "/healthz").Status);
            Assert.IsTrue(big.Stop(), "stopping works with the biggest numbers too");
        }

        [Test]
        public void AStoppedServerCannotBeStartedAgain_AndStartIsIdempotent()
        {
            LoopbackStatusServer s = Start();
            Assert.IsTrue(s.Start(), "starting a running server returns true and changes nothing");
            Assert.AreEqual(1, s.LiveThreadCount);
            s.Stop();
            Assert.Throws<ObjectDisposedException>(() => s.Start());
            Assert.DoesNotThrow(s.Dispose);
        }

        [Test]
        public void StopWithoutStartIsFine()
        {
            var s = new LoopbackStatusServer(new StatusServerOptions { Enabled = true }, registry.Snapshot, health);
            Assert.IsTrue(s.Stop());
            Assert.Throws<ObjectDisposedException>(() => s.Start());
        }

        // ---- culture ----

        [Test]
        public void TheServedTextDoesNotDependOnTheCultureOfTheServerThreads()
        {
            foreach (string culture in new[] { "tr-TR", "pt-BR" })
                TelemetryTestKit.WithCulture(culture, () =>
                {
                    // the threads the server creates inherit DefaultThreadCurrentCulture
                    var r = TelemetryTestKit.NewRegistry();
                    r.Gauge("sm_g{k=\"x\"}", "A gauge").Set(1234.5);
                    r.Histogram("sm_h_seconds", "A histogram").Observe(0.0075);
                    var o = new StatusServerOptions { Enabled = true, MetricsCacheMs = 0 };
                    var s = new LoopbackStatusServer(o, r.Snapshot, new HealthModel(), r, sink);
                    servers.Add(s);
                    Assert.IsTrue(s.Start());
                    Reply m = Get(s.BoundPort, "/metrics");
                    Assert.AreEqual(200, m.Status);
                    StringAssert.Contains("sm_g{k=\"x\"} 1234.5\n", m.Body);
                    StringAssert.Contains("sm_h_seconds_sum 0.0075\n", m.Body);
                    Assert.AreEqual(Encoding.UTF8.GetByteCount(m.Body).ToString(CultureInfo.InvariantCulture), m.Header("Content-Length"));
                    Reply st = Get(s.BoundPort, "/status");
                    Assert.AreEqual(200, st.Status);
                    Assert.DoesNotThrow(() => MiniJson.Parse(st.Body));
                    s.Stop();
                });
        }
    }
}
#endif
