using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using GameNet.Diagnostics;

namespace GameNet.Telemetry
{
    /// <summary>Settings of the <see cref="LoopbackStatusServer"/>. The defaults are the safe ones: OFF, loopback only, small limits.</summary>
    public sealed class StatusServerOptions
    {
        /// <summary>The server does nothing unless this is true (the zero-setup rule: a fresh install opens no port).</summary>
        public bool Enabled { get; set; } = false;

        /// <summary>An IP address (not a host name). Default 127.0.0.1. Anything that is not a loopback address needs <see cref="BearerToken"/>.</summary>
        public string BindAddress { get; set; } = "127.0.0.1";

        /// <summary>0 = any free port (tests); read <see cref="LoopbackStatusServer.BoundPort"/>.</summary>
        public int Port { get; set; } = 0;

        /// <summary>When set, EVERY request must carry <c>Authorization: Bearer &lt;token&gt;</c> (compared in constant time); at least <see cref="MinTokenChars"/> printable ASCII characters, no spaces. Required for a non-loopback bind.</summary>
        public string BearerToken { get; set; }

        public const int MinTokenChars = 16;

        /// <summary>Connections served at once; the next one is answered 503 and closed. Default 8.</summary>
        public int MaxConnections { get; set; } = 8;

        public int MaxRequestLineBytes { get; set; } = 2048;
        public int MaxHeaderBytes { get; set; } = 8192;

        /// <summary>The WHOLE request (line and headers) must arrive within this time, however slowly it is sent. Default 2000.</summary>
        public int ReadTimeoutMs { get; set; } = 2000;

        /// <summary>The whole response must be taken by the client within this time. Default 3000.</summary>
        public int WriteTimeoutMs { get; set; } = 3000;

        /// <summary>The metrics snapshot and its text are reused for this long, so a flood of scrapes costs one formatting per interval. Default 1000.</summary>
        public int MetricsCacheMs { get; set; } = 1000;

        /// <summary>How long <see cref="LoopbackStatusServer.Stop"/> waits for the threads. Default 3000.</summary>
        public int StopTimeoutMs { get; set; } = 3000;

        /// <summary>
        /// Extra values of the <c>Host</c> header the server answers to (host names or addresses, no port; compared case-insensitively). A loopback server always accepts 127.0.0.1, [::1], localhost and its own bind address and refuses every other
        /// Host with 421 (a web page that makes the operator's browser reach the port by DNS rebinding sends the attacker's name). A request WITHOUT a Host header is still served (probes, curl --http1.0). On a non-loopback bind (a token is
        /// mandatory there) the Host is not checked unless this list is non-empty.
        /// </summary>
        public IList<string> AllowedHosts { get; set; } = new List<string>();
    }

    /// <summary>
    /// A minimal HTTP/1.0 endpoint on a raw <see cref="TcpListener"/> (NOT HttpListener: no URL ACLs, no hidden thread pool) for <c>/metrics</c> (Prometheus text), <c>/healthz</c> (liveness only), <c>/readyz</c> (readiness) and <c>/status</c> (redacted JSON).
    /// <para>DEFAULT OFF (<see cref="StatusServerOptions.Enabled"/>). Binds 127.0.0.1 unless told otherwise; a non-loopback address is REFUSED (<see cref="InvalidOperationException"/> from <see cref="Start"/>) unless a bearer token of at least 16 characters is set,
    /// and the token is then required on every request and compared in constant time (hashes of both sides, so not even its length leaks).</para>
    /// <para>HOSTILE CLIENTS. GET only (anything else: 405), four exact paths (anything else: 404), no request body, request line at most 2 KiB (414), headers at most 8 KiB and 64 lines (431), the whole request within 2 s however slowly it
    /// trickles in (408: a slowloris holds a slot for 2 s at most), at most 8 connections at once (the ninth is answered 503 and closed; there is one thread and one 10 KiB buffer per connection; a request costs a few small strings and the response head, and the body of /metrics is built and UTF-8 encoded once per <see cref="StatusServerOptions.MetricsCacheMs"/> and sent from that cached array, never copied per request),
    /// the connection is closed after every response (no keep-alive), the Host header must be a name the server is reachable under (421 otherwise: DNS rebinding), nothing is logged per request (a flood must not become a log flood; requests are counted in <c>sm_status_requests_total{result}</c>), and a repeated scrape within
    /// <see cref="StatusServerOptions.MetricsCacheMs"/> is answered from a cached snapshot.</para>
    /// <para>LIVENESS NEVER WAITS FOR READINESS. When every slot is taken (by slow clients, or by /readyz requests waiting on a stuck check), a connection that is asking for <c>GET /healthz</c> is answered by the accept thread itself, without a slot or a thread (the
    /// request is read non-blocking for at most 3 ms; a connection that has not said anything yet is answered busy as before). Readiness waits at most <see cref="HealthModel.DefaultEvalDeadlineMs"/> for a check, so a handler cannot hold a slot for good.
    /// Not for a server that requires a bearer token (the token check needs the headers): there /healthz is served from a slot like everything else.</para>
    /// <para>THREADS. One accept thread (<c>smtel-accept</c>) that waits with <c>Socket.Poll</c> for 100 ms at a time and checks a flag in between, plus one short-lived thread per connection (<c>smtel-conn</c>, at most 8). <see cref="Stop"/> sets the flag and
    /// joins them with a timeout; it never aborts or interrupts a thread and does not rely on closing the listener to wake a blocked accept (Mono does not do that reliably). When it returns true no thread of the server is left and the port is free again.</para>
    /// Traffic is PLAIN HTTP: bind loopback, or put it behind something that terminates TLS. Thread-safe.
    /// </summary>
    public sealed class LoopbackStatusServer : IStoppable
    {
        private const int AuthFailureDelayMs = 100;

        private static readonly byte[] BusyResponse = Encoding.ASCII.GetBytes("HTTP/1.0 503 Service Unavailable\r\nRetry-After: 1\r\nContent-Type: text/plain; charset=utf-8\r\nContent-Length: 5\r\nConnection: close\r\n\r\nbusy\n");

        private static readonly byte[] AliveResponse = Encoding.ASCII.GetBytes("HTTP/1.0 200 OK\r\nContent-Type: text/plain; charset=utf-8\r\nContent-Length: 3\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nConnection: close\r\n\r\nok\n");
        private static readonly byte[] NotAliveResponse = Encoding.ASCII.GetBytes("HTTP/1.0 503 Service Unavailable\r\nContent-Type: text/plain; charset=utf-8\r\nContent-Length: 10\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nConnection: close\r\n\r\nnot alive\n");

        private static readonly string[] Results =
        {
            "ok", "unavailable", "unauthorized", "not_found", "method_not_allowed", "bad_request", "too_large", "timeout", "busy", "error", "bad_host",
        };

        private enum Result
        {
            Ok = 0,
            Unavailable,
            Unauthorized,
            NotFound,
            MethodNotAllowed,
            BadRequest,
            TooLarge,
            Timeout,
            Busy,
            Error,
            BadHost,
        }

        private enum ReadOutcome
        {
            Complete,
            Timeout,
            LineTooLong,
            HeadersTooLarge,
            Closed,
            Stopped,
        }

        private sealed class CachedMetrics
        {
            public long AtMs;
            public MetricSnapshot Snapshot;
            // the exposition, UTF-8 encoded once, and its response head: a scrape sends these two arrays and allocates nothing for the body (the text itself is dropped as soon as it is encoded)
            public byte[] TextBytes;
            public byte[] TextHead;
        }

        private readonly StatusServerOptions options;
        private readonly Func<MetricSnapshot> snapshot;
        private readonly HealthModel health;
        private readonly Func<StatusOptions> statusOptions;
        private readonly SMLog log;
        private readonly ICounter[] resultCounters = new ICounter[Results.Length];
        private readonly IGauge activeGauge;
        private readonly object lifecycle = new object();
        private readonly object slotGate = new object();
        private readonly object cacheGate = new object();
        private readonly ManualResetEventSlim stopEvent = new ManualResetEventSlim(false);
        private readonly byte[][] buffers;
        private readonly bool[] slotBusy;
        private readonly byte[] tokenDigest;
        // every connection thread that may still be alive (guarded by slotGate): Stop() joins them, so "stopped" means the OS threads are gone and not merely that a counter reached zero
        private readonly List<Thread> connectionThreads = new List<Thread>();
        private readonly int maxLineBytes;
        private readonly int maxHeaderBytes;
        private readonly int readTimeoutMs;
        private readonly int writeTimeoutMs;
        private readonly int metricsCacheMs;
        private readonly int stopTimeoutMs;
        private readonly HashSet<string> allowedHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private bool checkHost;
        private TcpListener listener;
        private Thread acceptThread;
        private int state; // 0 new, 1 started, 2 stopped
        private int stopFlag;
        private int active;
        private int liveThreads;
        private int peakThreads;
        private long served;
        private CachedMetrics cache;
        private int boundPort;

        public LoopbackStatusServer(StatusServerOptions options, Func<MetricSnapshot> snapshot, HealthModel health, IMetrics metrics = null, ILogSink sink = null, Func<StatusOptions> statusOptions = null)
        {
            this.options = options ?? new StatusServerOptions();
            this.snapshot = snapshot ?? throw new ArgumentNullException(nameof(snapshot));
            this.health = health ?? throw new ArgumentNullException(nameof(health));
            this.statusOptions = statusOptions;
            log = new SMLog(sink, "telemetry.status");
            IMetrics m = metrics ?? NullMetrics.Instance;
            for (int i = 0; i < Results.Length; i++)
                resultCounters[i] = m.Counter("sm_status_requests_total{result=\"" + Results[i] + "\"}", "Requests to the loopback status endpoint");
            activeGauge = m.Gauge("sm_status_active_connections", "Connections the status endpoint is serving now");
            // nonsense settings (zero, negative, int.MaxValue) are clamped, never trusted: a request must always be able to fit in a bounded buffer and every wait must be finite
            int slots = Clamp(this.options.MaxConnections, 1, 64);
            maxLineBytes = Clamp(this.options.MaxRequestLineBytes, 256, 65_536);
            maxHeaderBytes = Clamp(this.options.MaxHeaderBytes, 256, 262_144);
            readTimeoutMs = Clamp(this.options.ReadTimeoutMs, 50, 120_000);
            writeTimeoutMs = Clamp(this.options.WriteTimeoutMs, 100, 120_000);
            metricsCacheMs = Clamp(this.options.MetricsCacheMs, 0, 3_600_000);
            stopTimeoutMs = Clamp(this.options.StopTimeoutMs, 100, 60_000);
            buffers = new byte[slots][];
            slotBusy = new bool[slots];
            int bufferSize = maxLineBytes + maxHeaderBytes + 16;
            for (int i = 0; i < slots; i++)
                buffers[i] = new byte[bufferSize];
            if (!string.IsNullOrEmpty(this.options.BearerToken))
                tokenDigest = Digest(this.options.BearerToken);
            allowedHosts.Add("127.0.0.1");
            allowedHosts.Add("::1");
            allowedHosts.Add("localhost");
            if (this.options.AllowedHosts != null)
                foreach (string h in this.options.AllowedHosts)
                    if (!string.IsNullOrWhiteSpace(h) && h.Length <= 255)
                        allowedHosts.Add(h.Trim().TrimStart('[').TrimEnd(']'));
        }

        private static int Clamp(int value, int min, int max) => value < min ? min : value > max ? max : value;

        /// <summary>The port actually listening (useful with port 0); 0 before <see cref="Start"/>.</summary>
        public int BoundPort => Volatile.Read(ref boundPort);

        public bool IsRunning
        {
            get
            {
                lock (lifecycle)
                    return state == 1;
            }
        }

        /// <summary>Threads of this server that are alive now (the accept thread and the connection threads).</summary>
        public int LiveThreadCount => Volatile.Read(ref liveThreads);

        /// <summary>The most threads this server ever had alive at once (the bound is 1 + MaxConnections).</summary>
        public int PeakThreadCount => Volatile.Read(ref peakThreads);

        public int ActiveConnections => Volatile.Read(ref active);

        /// <summary>Requests that got a normal answer (a 2xx or a 503 from a probe).</summary>
        public long ServedCount => Interlocked.Read(ref served);

        /// <summary>
        /// Starts listening. Returns false when the server is disabled in the options, or when the port could not be bound (logged). Throws <see cref="InvalidOperationException"/> when the settings are unsafe or invalid: a bind address that
        /// is not an IP address, a non-loopback address without a bearer token, a token shorter than 16 characters. Calling it again on a running server returns true.
        /// </summary>
        public bool Start()
        {
            lock (lifecycle)
            {
                if (state == 1)
                    return true;
                if (state == 2)
                    throw new ObjectDisposedException(nameof(LoopbackStatusServer), "A stopped status server cannot be started again: make a new one.");
                if (!options.Enabled)
                {
                    log.Info("the status endpoint is disabled");
                    return false;
                }
                if (!IPAddress.TryParse(options.BindAddress ?? "", out IPAddress address))
                    throw new InvalidOperationException("The status endpoint's bind address must be an IP address such as 127.0.0.1.");
                bool loopback = IPAddress.IsLoopback(address);
                bool hasToken = !string.IsNullOrEmpty(options.BearerToken);
                if (hasToken && options.BearerToken.Length < StatusServerOptions.MinTokenChars)
                    throw new InvalidOperationException("The status endpoint's bearer token must be at least " + StatusServerOptions.MinTokenChars.ToString(CultureInfo.InvariantCulture) + " characters.");
                if (hasToken)
                {
                    // a header value is read as ASCII and trimmed: a token with a space, a control character or a non-ASCII character could never be presented back
                    foreach (char c in options.BearerToken)
                        if (c < 0x21 || c > 0x7e)
                            throw new InvalidOperationException("The status endpoint's bearer token must consist of printable ASCII characters without spaces.");
                }
                if (!loopback && !hasToken)
                {
                    log.Error("refusing to open the status endpoint on a non-loopback address without a bearer token");
                    throw new InvalidOperationException("Refusing to bind the status endpoint to a non-loopback address without a bearer token.");
                }
                if (options.Port < 0 || options.Port > 65535)
                    throw new InvalidOperationException("The status endpoint's port must be between 0 and 65535.");
                allowedHosts.Add(address.ToString());
                checkHost = loopback || (options.AllowedHosts != null && options.AllowedHosts.Count > 0);

                try
                {
                    listener = new TcpListener(address, options.Port);
                    if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                        listener.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true); // a restart must not wait for TIME_WAIT; on Windows this option would let another process share the port
                    listener.Start(128); // a backlog big enough for a burst of connections to wait for the accept thread instead of being dropped (and retried a second later); the kernel caps it at its own limit
                    listener.Server.Blocking = false;
                }
                catch (Exception e)
                {
                    log.Error("the status endpoint could not listen", "error", e.GetType().Name, "port", options.Port.ToString(CultureInfo.InvariantCulture));
                    try
                    {
                        listener?.Stop();
                    }
                    catch (Exception)
                    {
                    }
                    listener = null;
                    return false;
                }
                Volatile.Write(ref boundPort, ((IPEndPoint)listener.LocalEndpoint).Port);
                Interlocked.Increment(ref liveThreads);
                NotePeak();
                acceptThread = new Thread(AcceptLoop) { IsBackground = true, Name = "smtel-accept" };
                try
                {
                    acceptThread.Start();
                }
                catch (Exception)
                {
                    Interlocked.Decrement(ref liveThreads);
                    listener.Stop();
                    listener = null;
                    throw;
                }
                state = 1;
                log.Info("the status endpoint is listening", "address", address.ToString(), "port", BoundPort.ToString(CultureInfo.InvariantCulture), "token", hasToken ? "required" : "none");
                if (!loopback)
                    log.Security("the status endpoint is listening on a non-loopback address over plain HTTP: the token and the data are visible to anyone on the path; put TLS in front of it");
                return true;
            }
        }

        /// <summary>
        /// Stops accepting, lets the connection threads finish (each leaves within about 100 ms: they check the flag between short waits), closes the listener and JOINS every thread of the server (the accept thread first, so that no new connection
        /// thread can appear, then the connection threads): when it returns true every thread of the server has ended (a counter that reached zero would not prove that), and the port is free. False means a thread was still alive after
        /// <see cref="StatusServerOptions.StopTimeoutMs"/> (it is abandoned, never aborted). Safe to call more than once, from any thread but the server's own.
        /// </summary>
        public bool Stop()
        {
            Thread accept;
            TcpListener l;
            lock (lifecycle)
            {
                if (state == 2)
                    return Volatile.Read(ref liveThreads) == 0;
                bool wasStarted = state == 1;
                state = 2;
                if (!wasStarted)
                    return true;
                accept = acceptThread;
                l = listener;
            }
            Volatile.Write(ref stopFlag, 1);
            stopEvent.Set();
            var deadline = Stopwatch.StartNew();
            if (accept != null && accept != Thread.CurrentThread)
                accept.Join(stopTimeoutMs);
            // the accept thread is gone (or ignored): only now close the listener, which frees the port
            try
            {
                l?.Stop();
            }
            catch (Exception)
            {
            }
            // the accept thread added every connection thread it started to the list before it left, so what is in the list now is all there can be
            Thread[] remaining;
            lock (slotGate)
                remaining = connectionThreads.ToArray();
            for (int i = 0; i < remaining.Length; i++)
            {
                if (remaining[i] == Thread.CurrentThread)
                    continue;
                int left = (int)Math.Max(1, stopTimeoutMs - deadline.ElapsedMilliseconds);
                remaining[i].Join(left);
            }
            bool clean = Volatile.Read(ref liveThreads) == 0;
            for (int i = 0; i < remaining.Length && clean; i++)
                clean = remaining[i] == Thread.CurrentThread || !remaining[i].IsAlive;
            log.Info("the status endpoint stopped", "clean", clean ? "true" : "false");
            return clean;
        }

        public void Dispose() => Stop();

        // ---------------------------------------------------------------------------------------------------------------------------------
        // accepting
        // ---------------------------------------------------------------------------------------------------------------------------------

        private void AcceptLoop()
        {
            try
            {
                while (Volatile.Read(ref stopFlag) == 0)
                {
                    bool ready;
                    try
                    {
                        ready = listener.Server.Poll(100_000, SelectMode.SelectRead);
                    }
                    catch (Exception)
                    {
                        break; // the listener was closed
                    }
                    if (!ready)
                        continue;
                    Socket s;
                    try
                    {
                        s = listener.AcceptSocket(); // the listener is non-blocking: a connection that vanished gives WouldBlock, never a hang
                    }
                    catch (SocketException e)
                    {
                        // WouldBlock: the connection that made the socket readable is gone. Anything else (no file descriptors left, no memory) would
                        // make Poll answer "readable" again at once: wait a little instead of spinning
                        if (e.SocketErrorCode != SocketError.WouldBlock)
                            stopEvent.Wait(50);
                        continue;
                    }
                    catch (ObjectDisposedException)
                    {
                        break;
                    }
                    catch (InvalidOperationException)
                    {
                        break;
                    }
                    try
                    {
                        Accepted(s);
                    }
                    catch (Exception)
                    {
                        // whatever the accept path threw (a metrics implementation that throws, no memory): this connection is lost, the accept thread must not be, and a process-wide unhandled exception least of all
                        CloseQuietly(s);
                    }
                }
            }
            finally
            {
                Interlocked.Decrement(ref liveThreads);
            }
        }

        private void Accepted(Socket s)
        {
            long acceptedAt = Stopwatch.GetTimestamp();
            int slot = TryAcquireSlot();
            if (slot < 0)
            {
                AnswerWithoutSlot(s);
                return;
            }
            bool activeCounted = false;
            bool threadCounted = false;
            bool threadStarted = false;
            try
            {
                Interlocked.Increment(ref active);
                activeCounted = true;
                try
                {
                    activeGauge.Set(Volatile.Read(ref active));
                }
                catch (Exception)
                {
                    // a metrics implementation that throws must not cost the connection
                }
                Interlocked.Increment(ref liveThreads);
                threadCounted = true;
                NotePeak();
                var t = new Thread(() => Serve(s, slot, acceptedAt)) { IsBackground = true, Name = "smtel-conn" };
                t.Start();
                threadStarted = true; // from here the thread owns the socket, the slot and both counts
                lock (slotGate)
                {
                    // forget the threads that have really ended (IsAlive is false only once the operating system thread is gone), then remember this one: Stop() joins the list
                    for (int i = connectionThreads.Count - 1; i >= 0; i--)
                        if (!connectionThreads[i].IsAlive)
                            connectionThreads.RemoveAt(i);
                    connectionThreads.Add(t);
                }
            }
            catch (Exception)
            {
                if (threadStarted)
                    return;
                if (threadCounted)
                    Interlocked.Decrement(ref liveThreads);
                if (activeCounted)
                    Release(slot);
                else
                    lock (slotGate)
                        slotBusy[slot] = false;
                CloseQuietly(s);
            }
        }

        /// <summary>
        /// Every slot is busy. A connection that is already asking for <c>GET /healthz</c> (and a server without a token) is answered here, by the accept thread, with a few bytes: liveness must not depend on the slots that readiness requests,
        /// stuck checks or slow clients may be holding. Anything else gets the busy answer at once.
        /// </summary>
        private void AnswerWithoutSlot(Socket s)
        {
            bool liveness = false;
            if (tokenDigest == null)
            {
                try
                {
                    s.Blocking = false;
                    if (s.Poll(3_000, SelectMode.SelectRead))
                    {
                        var head = new byte[96];
                        int n = s.Receive(head, 0, head.Length, SocketFlags.None);
                        liveness = n >= 20 && StartsWith(head, n, "GET /healthz HTTP/1.");
                    }
                }
                catch (Exception)
                {
                    liveness = false;
                }
            }
            try
            {
                if (liveness)
                {
                    bool alive = health.IsAlive;
                    Count(alive ? Result.Ok : Result.Unavailable);
                    if (alive)
                        Interlocked.Increment(ref served);
                    s.Send(alive ? AliveResponse : NotAliveResponse);
                }
                else
                {
                    Count(Result.Busy);
                    s.Send(BusyResponse);
                }
                s.Shutdown(SocketShutdown.Send); // a FIN before the close, so that the answer is not lost to a reset
            }
            catch (Exception)
            {
            }
            CloseQuietly(s);
        }

        private static bool StartsWith(byte[] b, int length, string text)
        {
            if (length < text.Length)
                return false;
            for (int i = 0; i < text.Length; i++)
                if (b[i] != (byte)text[i])
                    return false;
            return true;
        }

        private int TryAcquireSlot()
        {
            lock (slotGate)
            {
                for (int i = 0; i < slotBusy.Length; i++)
                    if (!slotBusy[i])
                    {
                        slotBusy[i] = true;
                        return i;
                    }
            }
            return -1;
        }

        private void Release(int slot)
        {
            lock (slotGate)
                slotBusy[slot] = false;
            Interlocked.Decrement(ref active);
            try
            {
                activeGauge.Set(Math.Max(0, Volatile.Read(ref active)));
            }
            catch (Exception)
            {
                // a metrics implementation that throws must not cost the slot
            }
        }

        private void NotePeak()
        {
            int now = Volatile.Read(ref liveThreads);
            int seen;
            while ((seen = Volatile.Read(ref peakThreads)) < now)
                if (Interlocked.CompareExchange(ref peakThreads, now, seen) == seen)
                    break;
        }

        private static void CloseQuietly(Socket s)
        {
            try
            {
                s.Close();
            }
            catch (Exception)
            {
            }
        }

        private void Count(Result r)
        {
            try
            {
                resultCounters[(int)r].Inc();
            }
            catch (Exception)
            {
                // IMetrics is an interface: an implementation that throws must not take a connection thread (and the process) down with it
            }
        }

        // ---------------------------------------------------------------------------------------------------------------------------------
        // one connection
        // ---------------------------------------------------------------------------------------------------------------------------------

        private void Serve(Socket s, int slot, long acceptedAt)
        {
            try
            {
                s.Blocking = true;
                s.NoDelay = true;
                s.SendTimeout = writeTimeoutMs;
                byte[] buffer = buffers[slot];
                int length = 0;
                long deadlineTicks = acceptedAt + readTimeoutMs * Stopwatch.Frequency / 1000;
                ReadOutcome outcome = ReadHead(s, buffer, ref length, deadlineTicks, out int lineEnd, out int headEnd);
                switch (outcome)
                {
                    case ReadOutcome.Complete:
                        Respond(s, buffer, length, lineEnd, headEnd);
                        break;
                    case ReadOutcome.Timeout:
                        Count(Result.Timeout);
                        SendText(s, 408, "Request Timeout", "request timeout\n", null);
                        break;
                    case ReadOutcome.LineTooLong:
                        Count(Result.TooLarge);
                        SendText(s, 414, "URI Too Long", "request line too long\n", null);
                        break;
                    case ReadOutcome.HeadersTooLarge:
                        Count(Result.TooLarge);
                        SendText(s, 431, "Request Header Fields Too Large", "headers too large\n", null);
                        break;
                    default:
                        break; // the client left, or the server is stopping
                }
                Linger(s, buffer);
            }
            catch (Exception)
            {
                Count(Result.Error);
            }
            finally
            {
                CloseQuietly(s);
                // the thread leaves the count BEFORE its slot becomes free: a new connection can only take the slot after this thread is no longer counted, so "at most MaxConnections connection threads" holds at every instant
                Interlocked.Decrement(ref liveThreads);
                Release(slot);
            }
        }

        /// <summary>Reads until the blank line that ends the headers, within the limits and the deadline.</summary>
        private ReadOutcome ReadHead(Socket s, byte[] buffer, ref int length, long deadlineTicks, out int lineEnd, out int headEnd)
        {
            lineEnd = -1;
            headEnd = -1;
            int maxLine = maxLineBytes;
            int maxHeaders = maxHeaderBytes;
            int lineScanned = 0; // bytes already searched for the end of the request line: a client that trickles one byte at a time costs O(n), not O(n^2)
            int headScanFrom = 0;
            while (true)
            {
                if (lineEnd < 0)
                {
                    for (int i = lineScanned; i < length; i++)
                        if (buffer[i] == (byte)'\n')
                        {
                            lineEnd = i;
                            break;
                        }
                    lineScanned = length;
                    if (lineEnd < 0 && length > maxLine + 1)
                        return ReadOutcome.LineTooLong;
                }
                if (lineEnd >= 0)
                {
                    int lineLength = lineEnd > 0 && buffer[lineEnd - 1] == (byte)'\r' ? lineEnd - 1 : lineEnd;
                    if (lineLength > maxLine)
                        return ReadOutcome.LineTooLong;
                    headEnd = FindHeadEnd(buffer, Math.Max(lineEnd + 1, headScanFrom), length, lineEnd + 1);
                    headScanFrom = Math.Max(lineEnd + 1, length - 2); // a blank line can start in the last two bytes already read
                    if (headEnd >= 0)
                    {
                        if (headEnd - (lineEnd + 1) > maxHeaders)
                            return ReadOutcome.HeadersTooLarge;
                        return ReadOutcome.Complete;
                    }
                    if (length - (lineEnd + 1) > maxHeaders)
                        return ReadOutcome.HeadersTooLarge;
                }
                if (length >= buffer.Length)
                    return lineEnd < 0 ? ReadOutcome.LineTooLong : ReadOutcome.HeadersTooLarge;
                if (Volatile.Read(ref stopFlag) != 0)
                    return ReadOutcome.Stopped;
                long remainingTicks = deadlineTicks - Stopwatch.GetTimestamp();
                if (remainingTicks <= 0)
                    return ReadOutcome.Timeout;
                long remainingMs = remainingTicks * 1000 / Stopwatch.Frequency;
                int waitMs = (int)Math.Max(1, Math.Min(100, remainingMs));
                bool readable;
                try
                {
                    readable = s.Poll(waitMs * 1000, SelectMode.SelectRead);
                }
                catch (Exception)
                {
                    return ReadOutcome.Closed;
                }
                if (!readable)
                    continue;
                int n;
                try
                {
                    n = s.Receive(buffer, length, buffer.Length - length, SocketFlags.None);
                }
                catch (Exception)
                {
                    return ReadOutcome.Closed;
                }
                if (n <= 0)
                    return ReadOutcome.Closed;
                length += n;
            }
        }

        /// <summary>The index just after the blank line that ends the header block (a line break directly followed by another), or -1 while it has not arrived.</summary>
        private static int FindHeadEnd(byte[] b, int scanFrom, int length, int from)
        {
            // no headers at all: the request line is directly followed by the blank line
            if (from < length && b[from] == (byte)'\n')
                return from + 1;
            if (from + 1 < length && b[from] == (byte)'\r' && b[from + 1] == (byte)'\n')
                return from + 2;
            for (int i = scanFrom; i < length; i++)
            {
                if (b[i] != (byte)'\n')
                    continue;
                // the end of a header line followed by an empty line: "\n\n" or "\n\r\n"
                if (i + 1 < length && b[i + 1] == (byte)'\n')
                    return i + 2;
                if (i + 2 < length && b[i + 1] == (byte)'\r' && b[i + 2] == (byte)'\n')
                    return i + 3;
            }
            return -1;
        }

        private void Respond(Socket s, byte[] buffer, int length, int lineEnd, int headEnd)
        {
            int lineLength = lineEnd > 0 && buffer[lineEnd - 1] == (byte)'\r' ? lineEnd - 1 : lineEnd;
            if (!ParseRequestLine(buffer, lineLength, out string method, out string target))
            {
                Count(Result.BadRequest);
                SendText(s, 400, "Bad Request", "bad request\n", null);
                return;
            }
            if (!ParseHeaders(buffer, lineEnd + 1, headEnd, out string authorization, out bool hasBody, out string host, out bool badHost))
            {
                Count(Result.BadRequest);
                SendText(s, 400, "Bad Request", "bad request\n", null);
                return;
            }
            if (tokenDigest != null && !TokenMatches(authorization))
            {
                Count(Result.Unauthorized);
                stopEvent.Wait(AuthFailureDelayMs); // slows a guessing client down, and wakes at once when the server stops
                SendText(s, 401, "Unauthorized", "unauthorized\n", "WWW-Authenticate: Bearer\r\n");
                return;
            }
            if (badHost)
            {
                Count(Result.BadRequest);
                SendText(s, 400, "Bad Request", "bad host header\n", null);
                return;
            }
            if (checkHost && host != null && !HostAllowed(host))
            {
                // DNS rebinding: the browser reached this port under the attacker's name. Nothing is served, whatever the path.
                Count(Result.BadHost);
                SendText(s, 421, "Misdirected Request", "unknown host\n", null);
                return;
            }
            if (hasBody)
            {
                Count(Result.BadRequest);
                SendText(s, 400, "Bad Request", "request bodies are not accepted\n", null);
                return;
            }
            if (!string.Equals(method, "GET", StringComparison.Ordinal))
            {
                Count(Result.MethodNotAllowed);
                SendText(s, 405, "Method Not Allowed", "only GET is allowed\n", "Allow: GET\r\n");
                return;
            }
            int cut = target.IndexOfAny(new[] { '?', '#' });
            string path = cut >= 0 ? target.Substring(0, cut) : target;
            try
            {
                switch (path)
                {
                    case "/metrics":
                    {
                        CachedMetrics scrape = MetricsBytes();
                        Count(Result.Ok);
                        Interlocked.Increment(ref served);
                        SendBytes(s, scrape.TextHead, scrape.TextBytes);
                        break;
                    }
                    case "/healthz":
                        if (health.IsAlive)
                        {
                            Count(Result.Ok);
                            Interlocked.Increment(ref served);
                            SendText(s, 200, "OK", "ok\n", null);
                        }
                        else
                        {
                            Count(Result.Unavailable);
                            SendText(s, 503, "Service Unavailable", "not alive\n", null);
                        }
                        break;
                    case "/readyz":
                    {
                        ReadinessReport r = health.Readiness();
                        if (r.Ready)
                        {
                            Count(Result.Ok);
                            Interlocked.Increment(ref served);
                            SendText(s, 200, "OK", "ready\n", null);
                        }
                        else
                        {
                            Count(Result.Unavailable);
                            SendText(s, 503, "Service Unavailable", "not ready: " + r.FailingNames + "\n", null);
                        }
                        break;
                    }
                    case "/status":
                    {
                        MetricSnapshot snap = CachedSnapshot().Snapshot;
                        string json = StatusReport.Build(health, snap, statusOptions?.Invoke()).ToJson();
                        Count(Result.Ok);
                        Interlocked.Increment(ref served);
                        Send(s, 200, "OK", "application/json; charset=utf-8", json, null);
                        break;
                    }
                    default:
                        Count(Result.NotFound);
                        SendText(s, 404, "Not Found", "not found\n", null);
                        break;
                }
            }
            catch (Exception)
            {
                Count(Result.Error);
                SendText(s, 500, "Internal Server Error", "error\n", null);
            }
        }

        private static bool ParseRequestLine(byte[] b, int length, out string method, out string target)
        {
            method = null;
            target = null;
            int sp1 = -1, sp2 = -1;
            for (int i = 0; i < length; i++)
            {
                byte c = b[i];
                if (c < 0x20 || c >= 0x7f)
                    return false; // binary garbage, a control character, a non-ASCII byte
                if (c == (byte)' ')
                {
                    if (sp1 < 0)
                        sp1 = i;
                    else if (sp2 < 0)
                        sp2 = i;
                    else
                        return false;
                }
            }
            if (sp1 <= 0 || sp2 < 0 || sp2 == sp1 + 1)
                return false;
            string version = Encoding.ASCII.GetString(b, sp2 + 1, length - sp2 - 1);
            if (version != "HTTP/1.0" && version != "HTTP/1.1")
                return false;
            method = Encoding.ASCII.GetString(b, 0, sp1);
            for (int i = 0; i < method.Length; i++)
                if (method[i] < 'A' || method[i] > 'Z')
                    return false;
            target = Encoding.ASCII.GetString(b, sp1 + 1, sp2 - sp1 - 1);
            return target[0] == '/';
        }

        /// <summary>The Host header value (without a port or brackets) is one of the names this server answers to.</summary>
        private bool HostAllowed(string host) => allowedHosts.Contains(host);

        /// <summary>Reads the header lines for the ones that matter (Authorization, Host, and whether a body is announced); refuses malformed ones and more than 64. A second Host header, or one that is not a plain host[:port], sets <paramref name="badHost"/>.</summary>
        private static bool ParseHeaders(byte[] b, int from, int headEnd, out string authorization, out bool hasBody, out string host, out bool badHost)
        {
            authorization = null;
            hasBody = false;
            host = null;
            badHost = false;
            bool sawHost = false;
            int i = from;
            int count = 0;
            while (i < headEnd)
            {
                int e = i;
                while (e < headEnd && b[e] != (byte)'\n')
                    e++;
                int lineLength = e > i && b[e - 1] == (byte)'\r' ? e - 1 - i : e - i;
                if (lineLength == 0)
                    break; // the blank line
                if (++count > 64)
                    return false;
                if (b[i] == (byte)' ' || b[i] == (byte)'\t')
                    return false; // folded header lines are not accepted
                int colon = -1;
                for (int k = i; k < i + lineLength; k++)
                {
                    byte c = b[k];
                    if ((c < 0x20 && c != (byte)'\t') || c == 0x7f)
                        return false;
                    if (colon < 0 && c == (byte)':')
                        colon = k;
                }
                if (colon <= i)
                    return false;
                int nameLength = colon - i;
                string name = Encoding.ASCII.GetString(b, i, Math.Min(nameLength, 64));
                if (nameLength <= 64)
                {
                    if (string.Equals(name, "authorization", StringComparison.OrdinalIgnoreCase))
                    {
                        if (authorization == null)
                            authorization = Encoding.ASCII.GetString(b, colon + 1, i + lineLength - colon - 1).Trim(' ', '\t');
                    }
                    else if (string.Equals(name, "host", StringComparison.OrdinalIgnoreCase))
                    {
                        if (sawHost)
                            badHost = true;
                        sawHost = true;
                        string raw = Encoding.ASCII.GetString(b, colon + 1, i + lineLength - colon - 1).Trim(' ', '\t');
                        if (!TrySplitHost(raw, out host))
                            badHost = true;
                    }
                    else if (string.Equals(name, "transfer-encoding", StringComparison.OrdinalIgnoreCase))
                        hasBody = true;
                    else if (string.Equals(name, "content-length", StringComparison.OrdinalIgnoreCase))
                    {
                        string v = Encoding.ASCII.GetString(b, colon + 1, i + lineLength - colon - 1).Trim(' ', '\t');
                        if (v != "0")
                            hasBody = true;
                    }
                }
                i = e + 1;
            }
            return true;
        }

        /// <summary>Takes "name", "name:port", "[v6]" or "[v6]:port" apart: the host without brackets. False for anything else (empty, a bad port, stray characters, more than 255 characters).</summary>
        private static bool TrySplitHost(string raw, out string host)
        {
            host = null;
            if (string.IsNullOrEmpty(raw) || raw.Length > 255)
                return false;
            string name = raw;
            string port = null;
            if (raw[0] == '[')
            {
                int close = raw.IndexOf(']');
                if (close < 2)
                    return false;
                name = raw.Substring(1, close - 1);
                if (close + 1 < raw.Length)
                {
                    if (raw[close + 1] != ':')
                        return false;
                    port = raw.Substring(close + 2);
                }
            }
            else
            {
                int colon = raw.LastIndexOf(':');
                if (colon >= 0)
                {
                    name = raw.Substring(0, colon);
                    port = raw.Substring(colon + 1);
                }
            }
            if (name.Length == 0)
                return false;
            if (port != null)
            {
                if (port.Length == 0 || port.Length > 5)
                    return false;
                foreach (char c in port)
                    if (c < '0' || c > '9')
                        return false;
            }
            foreach (char c in name)
            {
                bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '.' || c == '-' || c == '_' || c == ':' || c == '%';
                if (!ok)
                    return false;
            }
            host = name;
            return true;
        }

        // ---------------------------------------------------------------------------------------------------------------------------------
        // the token
        // ---------------------------------------------------------------------------------------------------------------------------------

        private static byte[] Digest(string text)
        {
            using (SHA256 sha = SHA256.Create())
                return sha.ComputeHash(Encoding.UTF8.GetBytes(text));
        }

        /// <summary>Constant time: both sides are hashed to 32 bytes first, so neither the content nor the length of the real token shows in the time taken.</summary>
        private bool TokenMatches(string authorization)
        {
            string presented = "";
            if (authorization != null)
            {
                int sp = authorization.IndexOf(' ');
                if (sp > 0 && string.Equals(authorization.Substring(0, sp), "Bearer", StringComparison.OrdinalIgnoreCase))
                    presented = authorization.Substring(sp + 1).Trim(' ', '\t');
            }
            byte[] a = Digest(presented);
            return FixedTimeEquals(a, tokenDigest) && presented.Length > 0;
        }

        internal static bool FixedTimeEquals(byte[] a, byte[] b)
        {
            int diff = a.Length ^ b.Length;
            int n = Math.Min(a.Length, b.Length);
            for (int i = 0; i < n; i++)
                diff |= a[i] ^ b[i];
            return diff == 0;
        }

        // ---------------------------------------------------------------------------------------------------------------------------------
        // the data
        // ---------------------------------------------------------------------------------------------------------------------------------

        private CachedMetrics CachedSnapshot()
        {
            lock (cacheGate)
            {
                long now = StopwatchClock.NowMs();
                if (cache == null || now < cache.AtMs || now - cache.AtMs >= metricsCacheMs)
                    cache = new CachedMetrics { AtMs = now, Snapshot = snapshot() };
                return cache;
            }
        }

        /// <summary>The cached snapshot with its exposition encoded (once per cache interval, under the cache lock; the lock is held only for the text of the current interval).</summary>
        private CachedMetrics MetricsBytes()
        {
            lock (cacheGate)
            {
                CachedMetrics c = CachedSnapshot();
                if (c.TextBytes == null)
                {
                    byte[] bytes = Encoding.UTF8.GetBytes(PrometheusFormatter.Format(c.Snapshot));
                    c.TextHead = Encoding.ASCII.GetBytes(Head(200, "OK", PrometheusFormatter.ContentType, bytes.Length, null));
                    c.TextBytes = bytes;
                }
                return c;
            }
        }

        // ---------------------------------------------------------------------------------------------------------------------------------
        // answering
        // ---------------------------------------------------------------------------------------------------------------------------------

        private void SendText(Socket s, int code, string reason, string body, string extraHeaders) => Send(s, code, reason, "text/plain; charset=utf-8", body, extraHeaders);

        private static string Head(int code, string reason, string contentType, int length, string extraHeaders) =>
            "HTTP/1.0 " + code.ToString(CultureInfo.InvariantCulture) + " " + reason + "\r\n" +
            "Content-Type: " + contentType + "\r\n" +
            "Content-Length: " + length.ToString(CultureInfo.InvariantCulture) + "\r\n" +
            "Cache-Control: no-store\r\n" +
            "X-Content-Type-Options: nosniff\r\n" +
            (extraHeaders ?? "") +
            "Connection: close\r\n\r\n";

        private void Send(Socket s, int code, string reason, string contentType, string body, string extraHeaders)
        {
            byte[] payload = Encoding.UTF8.GetBytes(body);
            byte[] headBytes = Encoding.ASCII.GetBytes(Head(code, reason, contentType, payload.Length, extraHeaders));
            SendBytes(s, headBytes, payload);
        }

        /// <summary>Sends the head and then the body (two arrays, no combined copy), within the write deadline.</summary>
        private void SendBytes(Socket s, byte[] head, byte[] payload)
        {
            long deadline = Stopwatch.GetTimestamp() + writeTimeoutMs * Stopwatch.Frequency / 1000;
            int total = head.Length + payload.Length;
            int sent = 0;
            while (sent < total)
            {
                long remaining = (deadline - Stopwatch.GetTimestamp()) * 1000 / Stopwatch.Frequency;
                if (remaining <= 0 || Volatile.Read(ref stopFlag) != 0 && sent > 0)
                    return; // a client that does not take its answer, or a server that is stopping: give up
                int n;
                try
                {
                    s.SendTimeout = (int)Math.Max(50, Math.Min(remaining, writeTimeoutMs));
                    if (sent < head.Length)
                        n = s.Send(head, sent, head.Length - sent, SocketFlags.None);
                    else
                    {
                        int at = sent - head.Length;
                        n = s.Send(payload, at, Math.Min(65536, payload.Length - at), SocketFlags.None);
                    }
                }
                catch (SocketException)
                {
                    return; // the client left or stopped reading
                }
                catch (ObjectDisposedException)
                {
                    return;
                }
                if (n <= 0)
                    return;
                sent += n;
            }
        }

        /// <summary>Tells the client we are done, then reads and discards what it still sends for a moment, so that closing does not reset the connection and cut off the answer.</summary>
        private void Linger(Socket s, byte[] scratch)
        {
            try
            {
                s.Shutdown(SocketShutdown.Send);
                long until = Stopwatch.GetTimestamp() + Stopwatch.Frequency / 10;
                int total = 0;
                while (Stopwatch.GetTimestamp() < until && total < 16 * 1024 && Volatile.Read(ref stopFlag) == 0)
                {
                    if (!s.Poll(20_000, SelectMode.SelectRead))
                        continue;
                    int n = s.Receive(scratch, 0, Math.Min(512, scratch.Length), SocketFlags.None);
                    if (n <= 0)
                        break;
                    total += n;
                }
            }
            catch (Exception)
            {
            }
        }
    }
}
