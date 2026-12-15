using System;
using System.Collections.Generic;
using System.Linq;
using GameNet.Diagnostics;
using GameNet.Persistence;
using GameNet.Security;

namespace GameNet.Accounts
{
    /// <summary>
    /// The account gateway inside the game process (single-process mode: the quick local run, a LAN host, a dedicated server with its own database). It owns the server's
    /// identity key, the guard that refuses abusive connections, and one <see cref="AccountSessionHandler"/> per client. The same class runs in the hub in cluster mode, fed by
    /// the relays of the game servers; either way the process that RELAYS frames never sees what is in them.
    /// All entry points are safe to call from any thread.
    /// <para><b>Threads and locks.</b> Replies that are produced at once (the answer to a key query, a cookie, "busy", "outdated", "refused", the kick of an oversized frame, the refusal or eviction of a connection in
    /// <see cref="OpenClient"/>) are raised through <see cref="SendToClient"/> and <see cref="Event"/> on the thread that CALLED <see cref="OnClientFrame"/> or <see cref="OpenClient"/>; results of slow work (a login, a character list) are raised
    /// on the thread that calls <see cref="Pump"/>. EVERY callback runs while the gateway's private lock is held: a subscriber must not wait for another thread that calls into the gateway (it would deadlock), and
    /// should hand the work to its own thread (a game's main thread, a queue) rather than do it inline. A subscriber that throws is isolated: the exception is logged and counted (<c>sm_gateway_relay_errors_total</c>),
    /// the gateway's state machine carries on, and a failed <see cref="GatewayEventKind.EnterWorld"/> is answered with a refusal for the client.</para>
    /// <para><b>Order of checks for a frame, cheapest first.</b> (1) the size the connection's STATE allows, looked at on the raw array before anything is copied, queued or MAC-checked (an oversized frame is a
    /// strike of 5 and a kick); (2) the connection's frame and byte buckets and its address's pre-login byte budget; (3) the session handler: before the channel is up only a key query, a first hello (answered with a
    /// retry cookie: one HMAC) and a cookie hello (version, hello budget, handshake slot, then the elliptic-curve work; with <see cref="HandshakeAdmissionOptions.RequireRetryCookie"/> switched off a first hello is
    /// admitted the same way at once); afterwards the MAC and the operation.</para>
    /// <para>The gateway OWNS the work queue of its context: <see cref="Dispose"/> stops its threads.</para>
    /// </summary>
    public sealed class LocalAccountGateway : IAccountGateway
    {
        private readonly AccountHandlerContext ctx;
        private readonly ConnectionGuard guard;
        private readonly Dictionary<long, AccountSessionHandler> handlers = new Dictionary<long, AccountSessionHandler>();
        private readonly object gate = new object();
        private readonly SMLog log;
        private readonly LogLimiter limiter;
        private readonly IGauge defenseGauge;
        private readonly ICounter oversizeCounter;
        private readonly ICounter evictedCounter;
        private readonly ICounter relayErrors;
        private readonly Action<string, string> revokedHandler;
        private long nextOverdueCheck;
        private bool disposed;

        public event Action<long, byte[]> SendToClient;
        public event Action<GatewayEvent> Event;

        public byte[] ServerPublicKey => ctx.ServerPublicKey;
        public ConnectionGuard Guard => guard;
        public int ClientCount
        {
            get
            {
                lock (gate)
                    return handlers.Count;
            }
        }

        /// <summary>How hard the server defends itself now (see <see cref="SetDefenseLevel"/>).</summary>
        public DefenseLevel DefenseLevel => ctx.Defense.Level;

        /// <param name="guard">Null = a default guard (connection caps, deadlines, rate limits).</param>
        public LocalAccountGateway(AccountHandlerContext context, ConnectionGuard guard = null)
        {
            ctx = context ?? throw new ArgumentNullException(nameof(context));
            if (ctx.Responder == null || ctx.ServerPublicKey == null || ctx.Db == null || ctx.Accounts == null)
                throw new ArgumentException("The context needs a responder, the server public key, a database and an account service.");
            this.guard = guard ?? new ConnectionGuard(new ConnectionGuardOptions(), ctx.MonotonicMs, null, ctx.Sink, ctx.Metrics);
            // one defence level, one log limiter and one guard for everything that belongs to this gateway
            ctx.Defense = this.guard.Defense;
            ctx.Guard = this.guard;
            ctx.LogLimiter = this.guard.Limiter;
            limiter = this.guard.Limiter;
            log = new SMLog(ctx.Sink, "gateway");
            defenseGauge = ctx.Metrics.Gauge("sm_defense_level", "The server's defence level: 0 normal, 1 elevated, 2 under attack");
            oversizeCounter = ctx.Metrics.Counter("sm_gateway_frames_dropped_total{reason=\"oversize\"}", "Frames refused by the gateway before any work was done on them");
            evictedCounter = ctx.Metrics.Counter("sm_gateway_evicted_total", "Unproven connections disconnected to make room for a newcomer");
            relayErrors = ctx.Metrics.Counter("sm_gateway_relay_errors_total", "Times the relay (the code that subscribed to the gateway's events) threw");
            ctx.Work.OnCompletionError = e => RelayFailed("a completion", e);
            defenseGauge.Set((int)ctx.Defense.Level);
            ctx.Sessions.Kicker = EndSession; // the registry ends the OLDEST session of an account on a third login, and the others on a password change
            // an operator's reset or ban, or a detected token theft, ends EVERY live session of the account now (not at its next login)
            // (raised on whatever thread the account service ran on, often a worker: the sessions are ended by a completion, on the thread that pumps like every other result, so a relay's subscribers are never called from a worker.
            // A queue with no room ends them here at once: the revocation is never dropped.)
            revokedHandler = (accountId, reason) =>
            {
                try
                {
                    ctx.Work.RunPriority(() => 0, done => ctx.Sessions.Revoked(accountId, reason));
                }
                catch (BusyException)
                {
                    ctx.Sessions.Revoked(accountId, reason);
                }
            };
            ctx.Accounts.SessionsRevoked += revokedHandler;
            // The hello budget is sized from a MEASURED cost (a few real X25519 multiplications, about a fifth of a second, once per process): do it now, at start-up, not inside the first stranger's hello.
            _ = ctx.Hellos;
        }

        /// <summary>Builds a gateway for a server identity: the standard wiring.</summary>
        /// <param name="nowMs">Null = the wall clock for the database's timestamps and the MONOTONIC clock for every limit and deadline. A test passes one clock that drives both.</param>
        /// <param name="work">Null = a default queue (worker threads = half the cores, a queue as long as the workers). The gateway owns it and stops it on <see cref="Dispose"/>.</param>
        /// <param name="handshake">How handshakes are admitted (the retry cookie is required by default; the hello budget is sized from it). Null = the defaults.</param>
        /// <param name="abuse">The per-account limits (sessions, enter/leave, character creates and deletes). Null = the defaults (placeholders to calibrate).</param>
        public static LocalAccountGateway Create(ICharacterDatabase db, AccountService accounts, ServerIdentity identity, AccountSettings settings, IProfileValidator profiles = null,
                                                  ILogSink sink = null, IMetrics metrics = null, Func<long> nowMs = null, AccountWorkQueue work = null, HashingGate handshakeGate = null,
                                                  ConnectionGuardOptions guardOptions = null, IpBanList bans = null, HelloBudget hellos = null, HandshakeAdmissionOptions handshake = null, AccountAbuseOptions abuse = null)
        {
            var context = new AccountHandlerContext
            {
                Db = db,
                Accounts = accounts,
                Settings = settings ?? new AccountSettings(),
                Profiles = profiles ?? new OpaqueProfileValidator(),
                Responder = new SecureResponder(identity.Accepted),
                ServerPublicKey = identity.Current.Public,
                AcceptedPublicKeys = identity.Accepted.Select(k => k.Public).ToList(),
                Sink = sink ?? NullLogSink.Instance,
                Metrics = metrics ?? NullMetrics.Instance,
            };
            if (nowMs != null)
                context.NowMs = nowMs;
            if (work != null)
                context.Work = work;
            if (handshakeGate != null)
                context.HandshakeGate = handshakeGate;
            if (handshake != null)
                context.Handshake = handshake;
            if (hellos != null)
                context.Hellos = hellos;
            if (abuse != null)
                context.Abuse = abuse;
            ConnectionGuard guard = guardOptions == null && bans == null ? null : new ConnectionGuard(guardOptions ?? new ConnectionGuardOptions(), context.MonotonicMs, bans, context.Sink, context.Metrics);
            return new LocalAccountGateway(context, guard);
        }

        /// <summary>
        /// Sets how hard the server defends itself (see <see cref="Security.DefenseLevel"/>): an operator, the hub or an anti-cheat detector calls this; nothing here changes it by itself. Safe from any thread.
        /// The change is logged as a Security event and shown in the gauge <c>sm_defense_level</c>. Returns false when it already was that level.
        /// </summary>
        public bool SetDefenseLevel(DefenseLevel level, string reason = "")
        {
            DefenseLevel before = ctx.Defense.Level;
            if (!ctx.Defense.Set(level))
                return false;
            // The gauge shows the level the server is at NOW: two threads that set different levels at the same moment each write the gauge after their own change, so the one that wrote last could leave the level
            // that LOST on the dashboard. Whoever writes re-reads the level afterwards and writes again until the gauge and the level agree (no lock is held while a metrics sink runs).
            int written;
            do
            {
                written = (int)ctx.Defense.Level;
                defenseGauge.Set(written);
            }
            while ((int)ctx.Defense.Level != written);
            log.Security("defense level changed", "from", before.ToString(), "to", level.ToString(), "reason", reason ?? "");
            return true;
        }

        public void OpenClient(long connKey, string remoteIp, bool isLocalHost)
        {
            lock (gate)
            {
                if (disposed || handlers.ContainsKey(connKey))
                    return;
                // the host's own client is the ONLY connection exempt from the per-address caps, and only because the network library says so (isLocalHost)
                GuardVerdict v = guard.Admit(connKey, remoteIp, isLocalHost, out long evict);
                if (evict != ConnectionGuard.NoEviction)
                    Evict(evict);
                if (v != GuardVerdict.Allow)
                {
                    RaiseEvent(new GatewayEvent { Kind = GatewayEventKind.Kick, ConnKey = connKey, Reason = v.ToString() });
                    return;
                }
                handlers[connKey] = new AccountSessionHandler(ctx, connKey, remoteIp, isLocalHost, bytes => SendFrame(connKey, bytes), OnHandlerEvent, state => OnHandlerState(connKey, state));
            }
        }

        /// <summary>An unproven connection was removed from the guard to make room for a newcomer: disconnect it.</summary>
        private void Evict(long key)
        {
            evictedCounter.Inc();
            if (handlers.TryGetValue(key, out AccountSessionHandler h))
                Kick(h, "evicted", "The server is full: try again in a moment.");
            else
                RaiseEvent(new GatewayEvent { Kind = GatewayEventKind.Kick, ConnKey = key, Reason = "evicted" });
        }

        /// <summary>Hands a frame to the relay (called under the gateway's lock). A relay that throws does not break the conversation: it is logged and counted.</summary>
        private void SendFrame(long connKey, byte[] bytes)
        {
            try
            {
                SendToClient?.Invoke(connKey, bytes);
            }
            catch (Exception e)
            {
                RelayFailed("send", e);
            }
        }

        /// <summary>Tells the relay about an event (called under the gateway's lock). A relay that throws does not leave the state machine half way: it is logged and counted, and a failed enter is answered with a refusal.</summary>
        private void RaiseEvent(GatewayEvent e)
        {
            try
            {
                Event?.Invoke(e);
            }
            catch (Exception ex)
            {
                RelayFailed("event " + e.Kind, ex);
                if ((e.Kind == GatewayEventKind.EnterWorld || e.Kind == GatewayEventKind.Redeemed) && handlers.TryGetValue(e.ConnKey, out AccountSessionHandler h))
                    h.ReportEnter(false, "The server could not open that character: try again in a moment.");
            }
        }

        private void RelayFailed(string what, Exception e)
        {
            relayErrors.Inc();
            limiter.Write(log, LogLevel.Error, "relay_failed", "the relay threw while the gateway was using it", "what", what, "error", e == null ? "" : LogSanitizer.Field(e.GetType().Name + ": " + e.Message));
        }

        public void OnClientFrame(long connKey, byte[] frame)
        {
            lock (gate)
            {
                if (disposed || !handlers.TryGetValue(connKey, out AccountSessionHandler h))
                    return;
                int length = frame == null ? 0 : frame.Length;
                // 1. the size THIS state allows, on the raw array: nothing has been copied, queued or MAC-checked yet
                if (length > 0 && !h.IsFrameSizeAllowed(length))
                {
                    // a client of another wire layout (an older game's 85-byte hello or 1-byte key query) is told to update, not treated as an attacker: a few such frames per connection are answered
                    // with the one-byte "outdated" (never larger than the request); the frame limits still apply to them
                    if (h.LooksLikeOlderClient(frame))
                    {
                        GuardVerdict first = guard.OnFrame(connKey, length);
                        if (first == GuardVerdict.RateLimited)
                            return;
                        if (first != GuardVerdict.Allow)
                        {
                            Kick(h, KickText(first), KickText(first));
                            return;
                        }
                        if (h.TryAnswerOutdated(frame))
                            return;
                    }
                    oversizeCounter.Inc();
                    limiter.Security(log, "frame_size", "frame of a size the connection's state does not allow", "state", h.State.ToString(), "address", h.AddressKeyText);
                    guard.Strike(connKey, "oversized frame", 5);
                    guard.OnKicked(connKey, "oversized frame"); // the kick below counts against a PROVEN address too (a repeat offender is banned for a while)
                    Kick(h, "oversized frame", "Disconnected for abuse.");
                    return;
                }
                // 2. the buckets: frames, bytes, and the address's pre-login bytes
                GuardVerdict v = guard.OnFrame(connKey, length);
                if (v == GuardVerdict.RateLimited)
                    return;
                if (v != GuardVerdict.Allow)
                {
                    Kick(h, KickText(v), KickText(v));
                    return;
                }
                // 3. the session
                h.OnFrame(frame);
            }
        }

        private static string KickText(GuardVerdict v) => v == GuardVerdict.Ban ? "Disconnected for abuse." : "Disconnected: too many requests.";

        /// <summary>
        /// Ends a session. <paramref name="evidence"/> (the log, and <see cref="GatewayEvent.Reason"/> for the relay) may be specific; <paramref name="clientText"/> is a short FIXED sentence: nothing a relay or a
        /// client chose is ever sent back to the client.
        /// </summary>
        private void Kick(AccountSessionHandler h, string evidence, string clientText)
        {
            limiter.Security(log, "kick", "kick", "conn", h.ConnKey.ToString(), "reason", LogSanitizer.Field(evidence));
            h.Close(evidence, clientText);
        }

        /// <summary>The session registry ends a session (a newer login, a password change). Safe from any thread (the gateway's lock is taken); a connection that is already gone is ignored.</summary>
        private void EndSession(long connKey, string evidence, string clientText)
        {
            lock (gate)
            {
                if (disposed || !handlers.TryGetValue(connKey, out AccountSessionHandler h))
                    return;
                Kick(h, evidence, clientText);
            }
        }

        public void CloseClient(long connKey)
        {
            lock (gate)
            {
                if (!handlers.TryGetValue(connKey, out AccountSessionHandler h))
                    return;
                h.Abort("disconnected");
            }
        }

        public void Violation(long connKey, string reason, double weight)
        {
            lock (gate)
            {
                if (disposed || !handlers.TryGetValue(connKey, out AccountSessionHandler h))
                    return;
                string evidence = LogSanitizer.Field(string.IsNullOrEmpty(reason) ? "violation" : reason);
                GuardVerdict v = guard.Strike(connKey, evidence, weight);
                if (v == GuardVerdict.Kick || v == GuardVerdict.Ban)
                    Kick(h, evidence, "Disconnected: too many invalid requests.");
            }
        }

        public void ReportEnter(long connKey, bool ok, string message)
        {
            lock (gate)
            {
                if (handlers.TryGetValue(connKey, out AccountSessionHandler h))
                    h.ReportEnter(ok, message);
            }
        }

        public void ReportWorldLeft(long connKey)
        {
            lock (gate)
            {
                if (handlers.TryGetValue(connKey, out AccountSessionHandler h))
                    h.ReportWorldLeft();
            }
        }

        /// <summary>Redirects a client (the hub's redirect service). False when the client is not in a state to be sent anywhere.</summary>
        public bool SendRedirect(long connKey, RedirectMessage message)
        {
            lock (gate)
                return handlers.TryGetValue(connKey, out AccountSessionHandler h) && h.SendRedirect(message);
        }

        public void SendNotice(long connKey, string text)
        {
            lock (gate)
            {
                if (handlers.TryGetValue(connKey, out AccountSessionHandler h))
                    h.SendNotice(text);
            }
        }

        /// <summary>
        /// Applies finished work (a bounded amount per call: a burst of logins cannot hitch a frame; the rest waits for the next call), disconnects the connections that missed a deadline (checked about four
        /// times a second) and writes the summaries of log lines that were left out. Call it from the thread that should receive the results (a game's main thread, every frame).
        /// </summary>
        public void Pump()
        {
            lock (gate)
            {
                if (disposed)
                    return;
                if (ctx.Work.OnCompletionError == null)
                    ctx.Work.OnCompletionError = e => RelayFailed("a completion", e); // (a queue assigned to the context after the gateway was built gets the same isolation and the same trace)
                ctx.Work.Pump();
                long now = ctx.MonotonicMs();
                if (now >= nextOverdueCheck || now < nextOverdueCheck - 1000)
                {
                    nextOverdueCheck = now + 250;
                    foreach (long key in guard.Overdue())
                        if (handlers.TryGetValue(key, out AccountSessionHandler h))
                            Kick(h, "timeout", "Disconnected: no activity.");
                }
                limiter.Flush();
            }
        }

        private void OnHandlerState(long connKey, HandlerState state)
        {
            // called under the gate (handlers run under it)
            ConnectionStage stage;
            switch (state)
            {
                case HandlerState.NeedHello: stage = ConnectionStage.NeedHello; break;
                case HandlerState.Secure:
                    // (the handler tells the guard when the connection is PROVEN: its cookie came back, or its first frame opened under the new keys)
                    stage = ConnectionStage.Secure;
                    break;
                case HandlerState.LoggedIn: stage = ConnectionStage.LoggedIn; break;
                case HandlerState.Entering: stage = ConnectionStage.Entering; break;
                case HandlerState.InWorld: stage = ConnectionStage.InWorld; break;
                case HandlerState.Redirecting: stage = ConnectionStage.Redirecting; break;
                default: return; // Closed: the Closed event tells the guard
            }
            guard.OnStateChanged(connKey, stage);
        }

        private void OnHandlerEvent(GatewayEvent e)
        {
            // called under the gate (handlers run under it)
            switch (e.Kind)
            {
                case GatewayEventKind.Authenticated:
                    guard.OnAuthenticated(e.ConnKey, e.AccountId, e.AccountEstablished); // only an established account (not a throwaway made a minute ago) vouches for an address
                    ctx.Sessions.Register(e.AccountId, e.ConnKey); // a third login ends the OLDEST session of the account (the kicker below)
                    break;
                case GatewayEventKind.Closed:
                    handlers.Remove(e.ConnKey);
                    ctx.Sessions.Remove(e.ConnKey); // exactly once: the handler raises Closed once, and Remove says whether there was anything to remove
                    if (e.Abuse)
                        guard.OnKicked(e.ConnKey, e.Reason); // count it against the address when the guard may (proven, not shared, not logged in)
                    guard.OnDisconnect(e.ConnKey);
                    if (!e.ByRelay)
                        RaiseEvent(new GatewayEvent { Kind = GatewayEventKind.Kick, ConnKey = e.ConnKey, AccountId = e.AccountId, Reason = e.Reason }); // the relay must disconnect the client
                    break;
            }
            RaiseEvent(e);
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (disposed)
                    return;
                disposed = true;
                ctx.Accounts.SessionsRevoked -= revokedHandler;
                foreach (AccountSessionHandler h in new List<AccountSessionHandler>(handlers.Values))
                    h.Abort("gateway stopped");
                handlers.Clear();
            }
            ctx.Work.Dispose(); // outside the lock: a worker that is finishing must not wait for it
        }
    }
}
