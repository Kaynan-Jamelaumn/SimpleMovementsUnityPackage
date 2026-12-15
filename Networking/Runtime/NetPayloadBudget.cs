#if FISHNET
using System;
using System.Threading;
using FishNet.Connection;
using GameNet.Security;
using Debug = UnityEngine.Debug;

namespace GameNet
{
    /// <summary>
    /// The OUTPUT budget of one connection: how many bytes of request-driven replies the server is willing to push at it. <see cref="NetRpcGuard"/> bounds what a client SENDS; this bounds what one request (or a flood
    /// of cheap ones) can make the server send back: a few bytes in, a whole field picture, a carcass, a housing view out. Every place that cuts a payload into parts with <see cref="NetPayload.Split"/> and sends it to ONE
    /// connection asks first: <c>if (!NetPayloadBudget.TrySpend(conn, packed.Length)) return;</c> - over budget means the reply is dropped (the clients of these relays ask again by themselves, a request that gets no
    /// answer times out in its window), never queued.
    /// <para>The budget protects BYTES, not the work of building them: a picture that is built, serialised and compressed and only then refused has cost the server nearly everything. A relay that knows roughly what it is
    /// about to send (the last picture's size) asks <see cref="CanSpend"/> first and builds nothing for a connection that cannot take it, then backs off for a while instead of trying again at every interval.</para>
    /// <para>Like the guard it is static, runs on the monotonic clock (<see cref="MonotonicClock"/>, long milliseconds), keeps its table bounded (least recently used connections are forgotten, nothing ever clears itself)
    /// and is shared by every relay, so the budget is per CONNECTION, not per request or per object. The numbers and the mode come from the Security Settings (<c>outputBudgetMode</c>, <c>outputBurstKiB</c>,
    /// <c>outputKiBPerSecond</c>): the defaults are placeholders until a load test says what honest players really receive, so run it in Report Only first - everything is sent, what would have been refused is
    /// counted and shown on the server's status line (<see cref="StatusLine"/>) - and only then Enforce.</para>
    /// </summary>
    public static class NetPayloadBudget
    {
        /// <summary>Bytes a connection may be sent in one burst by default (a district's worth of pictures arriving at once).</summary>
        public const int BurstBytes = 2 * 1024 * 1024;

        /// <summary>Bytes a connection may be sent per second in the long run by default.</summary>
        public const int BytesPerSecond = 256 * 1024;

        /// <summary>Connections whose bucket is kept (the least recently used are forgotten: the table can never grow without bound).</summary>
        public const int MaxConnections = 1024;

        /// <summary>What a message costs besides its bytes (headers; keeps a flood of tiny parts from being free).</summary>
        public const int PerMessageBytes = 32;

        /// <summary>How long a relay leaves a connection alone after a refusal before it builds the next picture for it (the budget refills at its own pace; trying at every interval only costs the build).</summary>
        public const double BackoffSeconds = 1.0;

        private static KeyedRateLimiter<int> buckets;
        private static RpcGuardMode mode = RpcGuardMode.Enforce;
        private static int burstBytes = BurstBytes;
        private static int bytesPerSecond = BytesPerSecond;
        private static readonly object configureGate = new object();
        private static long refused;
        private static long refusedBytes;
        private static long wouldRefuse;
        private static long wouldRefuseBytes;
        private static long lastWarnMs;

        [UnityEngine.RuntimeInitializeOnLoadMethod(UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            // the budgets of a new play session start full, and the settings are read again
            lock (configureGate)
                buckets = null;
            Interlocked.Exchange(ref refused, 0);
            Interlocked.Exchange(ref refusedBytes, 0);
            Interlocked.Exchange(ref wouldRefuse, 0);
            Interlocked.Exchange(ref wouldRefuseBytes, 0);
            Interlocked.Exchange(ref lastWarnMs, 0);
        }

        /// <summary>Replies dropped for lack of budget since the process started (a status page, tests).</summary>
        public static long Refused => Interlocked.Read(ref refused);

        /// <summary>Bytes of the replies that were dropped.</summary>
        public static long RefusedBytes => Interlocked.Read(ref refusedBytes);

        /// <summary>Report Only: replies that were sent although they were over budget (what Enforce would have dropped).</summary>
        public static long WouldRefuse => Interlocked.Read(ref wouldRefuse);

        /// <summary>Report Only: bytes of those replies.</summary>
        public static long WouldRefuseBytes => Interlocked.Read(ref wouldRefuseBytes);

        /// <summary>The mode in force (from the Security Settings).</summary>
        public static RpcGuardMode Mode
        {
            get
            {
                Limiter();
                return mode;
            }
        }

        // made on first use from the Security Settings (reading an asset is not allowed while a scene is loading, so not from a static initialiser)
        private static KeyedRateLimiter<int> Limiter()
        {
            KeyedRateLimiter<int> made = buckets;
            if (made != null)
                return made;
            lock (configureGate)
            {
                if (buckets == null)
                {
                    SecuritySettings s = SecuritySettings.Active;
                    mode = s.outputBudgetMode;
                    burstBytes = (int)Math.Min(int.MaxValue / 2L, Math.Max(64L, (long)s.outputBurstKiB) * 1024L);
                    bytesPerSecond = (int)Math.Min(int.MaxValue / 2L, Math.Max(16L, (long)s.outputKiBPerSecond) * 1024L);
                    buckets = new KeyedRateLimiter<int>(burstBytes, bytesPerSecond, MaxConnections, MonotonicClock.Source);
                }
                return buckets;
            }
        }

        private static double Cost(int bytes) => Math.Min((double)burstBytes, (double)Math.Max(0, bytes) + PerMessageBytes);

        /// <summary>
        /// Would <paramref name="bytes"/> go to <paramref name="conn"/> if it were sent now? Takes nothing and counts nothing: for a relay that wants to know BEFORE it builds a picture it already knows the rough size of.
        /// False: no such connection, or (Enforce) over budget - build nothing, and try again after <see cref="BackoffSeconds"/>. True always in Report Only and Off, for the host's own client (it has no wire) and for 0 bytes.
        /// </summary>
        public static bool CanSpend(NetworkConnection conn, int bytes)
        {
            if (conn == null || !conn.IsActive)
                return false;
            KeyedRateLimiter<int> limiter = Limiter();
            if (mode != RpcGuardMode.Enforce || conn.IsLocalClient || bytes <= 0)
                return true;
            return limiter.CanTake(conn.ClientId, Cost(bytes));
        }

        /// <summary>
        /// Takes <paramref name="bytes"/> (the size of what is about to be sent to <paramref name="conn"/>, as packed) from the connection's budget. True: send it. False: over budget or no such connection: do not send.
        /// A single payload bigger than the whole burst is charged the whole burst (it can go once the bucket is full, never twice in a row). The host's own client costs nothing (it has no wire).
        /// In Report Only an over-budget reply is counted (<see cref="WouldRefuse"/>) and sent anyway; Off sends everything.
        /// </summary>
        public static bool TrySpend(NetworkConnection conn, int bytes)
        {
            if (conn == null || !conn.IsActive)
                return false;
            KeyedRateLimiter<int> limiter = Limiter();
            if (conn.IsLocalClient || mode == RpcGuardMode.Off)
                return true;
            if (limiter.TryTake(conn.ClientId, Cost(bytes)))
                return true;
            string label = mode == RpcGuardMode.ReportOnly ? "sm_payload_budget_would_refuse_total" : "sm_payload_budget_refused_total";
            NetRpcGuard.Metrics.Counter(label, mode == RpcGuardMode.ReportOnly ? "Server replies over the output budget that Enforce would drop (report-only)" : "Server replies dropped by the per-connection output budget").Inc();
            if (mode == RpcGuardMode.ReportOnly)
            {
                Interlocked.Increment(ref wouldRefuse);
                Interlocked.Add(ref wouldRefuseBytes, Math.Max(0, bytes));
                Warn(conn);
                return true;
            }
            Interlocked.Increment(ref refused);
            Interlocked.Add(ref refusedBytes, Math.Max(0, bytes));
            Warn(conn);
            return false;
        }

        /// <summary>A connection left: its budget is released (the table is bounded anyway).</summary>
        public static void Forget(NetworkConnection conn)
        {
            KeyedRateLimiter<int> limiter = buckets;
            if (conn != null && limiter != null)
                limiter.Remove(conn.ClientId);
        }

        /// <summary>One line for the server's status log, or null while nothing was refused (or, in Report Only, nothing would have been).</summary>
        public static string StatusLine()
        {
            long dropped = Refused, would = WouldRefuse;
            if (dropped == 0 && would == 0)
                return null;
            string settings = mode + ", " + (burstBytes / 1024) + " KiB burst, " + (bytesPerSecond / 1024) + " KiB/s";
            return dropped > 0
                ? "[Net] Output budget (" + settings + "): " + dropped + " reply(ies) dropped (" + (RefusedBytes / 1024) + " KiB)" + (would > 0 ? ", " + would + " more would have been in Report Only" : "") + "."
                : "[Net] Output budget (" + settings + "): " + would + " reply(ies) over budget were sent anyway (" + (WouldRefuseBytes / 1024) + " KiB): raise the budget, or Enforce would drop them.";
        }

        // one line per 30 seconds at most: a flood must not become a log flood
        private static void Warn(NetworkConnection conn)
        {
            long now = MonotonicClock.NowMs();
            long last = Interlocked.Read(ref lastWarnMs);
            if (last != 0 && now - last < 30_000)
                return;
            if (Interlocked.CompareExchange(ref lastWarnMs, now, last) != last)
                return;
            Debug.LogWarning("[Security] Client " + conn.ClientId + " is over its output budget (" + (bytesPerSecond / 1024) + " KiB/s, " + (burstBytes / 1024) + " KiB burst): " +
                             (mode == RpcGuardMode.ReportOnly ? "report only, replies are still sent (" + WouldRefuse + " so far)." : "replies are dropped (" + Refused + " so far)."));
        }
    }
}
#endif
