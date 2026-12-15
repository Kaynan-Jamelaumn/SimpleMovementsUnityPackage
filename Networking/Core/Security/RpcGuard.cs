using System;
using System.Collections.Generic;
using System.Threading;
using GameNet.Diagnostics;

namespace GameNet.Security
{
    /// <summary>What the guard decided about one remote call.</summary>
    public enum RpcVerdict
    {
        /// <summary>Run the handler.</summary>
        Allow = 0,
        /// <summary>Ignore the call (not logged in, too fast, too large). The caller returns at once.</summary>
        Drop = 1,
        /// <summary>The connection piled up too many strikes: disconnect it (and do not run the handler).</summary>
        Kick = 2,
    }

    /// <summary>How strictly the guard acts.</summary>
    public enum RpcGuardMode
    {
        /// <summary>Drops are real.</summary>
        Enforce = 0,
        /// <summary>Everything is allowed but what WOULD have been dropped is counted and logged: used while calibrating the limits with a load test, never in production.</summary>
        ReportOnly = 1,
        /// <summary>No checks at all (tests and tools only).</summary>
        Off = 2,
    }

    public sealed class RpcGuardOptions
    {
        /// <summary>Connections whose limiter state is kept (least recently used are forgotten): the table can never grow without bound.</summary>
        public int MaxConnections = 1024;
        /// <summary>Strike points at which a connection is kicked.</summary>
        public double KickScore = 6.0;
        /// <summary>Strike points forgiven per second.</summary>
        public double StrikeDecayPerSecond = 0.1;
        /// <summary>
        /// A call dropped by the rate limit is only a STRIKE when the connection has been dropping calls for this long: an honest client after a stall sends its queued calls in one burst, which is over in an instant
        /// (one second of the connection's life); a bot keeps going. "For this long" is counted in SECONDS THAT CONTAINED A DROP, not as one unbroken run, and it leaks away slowly (<see cref="PressureLeakPerSecond"/>):
        /// a flood that stops for a second every two seconds, which an unbroken-run rule never sees, still adds up.
        /// </summary>
        public long SustainedMs = 2000;
        /// <summary>
        /// How fast the connection's drop pressure (seconds that contained a drop) is forgiven, per second. At 0.25 a flood that drops calls in every second reaches <see cref="SustainedMs"/> after the third second
        /// (as an unbroken run does), a flood of 1.9 seconds with 1.1 seconds of rest in between reaches it in its second round, and a client that is over its rate in one second out of four or more never does.
        /// </summary>
        public double PressureLeakPerSecond = 0.25;
        /// <summary>
        /// Does a SUSTAINED rate excess collect strike points (and so, in the end, a kick)? On by default: a flood has to be removable. Off keeps every drop but never disconnects a connection for its rate alone - the
        /// login strike (a stranger calling the game) and the payload strike (an oversized argument) stay: for the weeks in which the limits are still modelled, not measured with real players.
        /// </summary>
        public bool RateStrikes = true;
        public RpcGuardMode Mode = RpcGuardMode.Enforce;
    }

    /// <summary>One remote call a client may make to the server: its limits and what it needs. Defined once per call (a static field next to the handler) and passed to <see cref="RpcGuardCore.Enter"/> by reference: no string or dictionary lookup on the hot path.</summary>
    public sealed class RpcDefinition
    {
        internal long allowed;
        internal long dropped;
        internal long wouldDrop;
        internal ICounter droppedCounter;

        public int Index { get; }
        /// <summary>Stable name (a metric label and the key of the manifest): "inventory.move", "trade.offer".</summary>
        public string Id { get; }
        /// <summary>Calls allowed in a burst.</summary>
        public double Burst { get; }
        /// <summary>Calls per second in the long run.</summary>
        public double PerSecond { get; }
        /// <summary>Strike points a SUSTAINED excess adds per call.</summary>
        public double StrikeOnDeny { get; }
        /// <summary>The call needs a logged-in connection (almost every call does). Only the login relay's own calls are exempt.</summary>
        public bool RequiresLogin { get; }
        /// <summary>The largest payload (bytes of its biggest argument, as the caller measured it) the call may carry; 0 = unchecked.</summary>
        public int MaxPayloadBytes { get; }

        public long Allowed => Interlocked.Read(ref allowed);
        public long Dropped => Interlocked.Read(ref dropped);
        public long WouldDrop => Interlocked.Read(ref wouldDrop);

        internal RpcDefinition(int index, string id, double burst, double perSecond, double strikeOnDeny, bool requiresLogin, int maxPayloadBytes)
        {
            Index = index;
            Id = id;
            Burst = burst;
            PerSecond = perSecond;
            StrikeOnDeny = strikeOnDeny;
            RequiresLogin = requiresLogin;
            MaxPayloadBytes = maxPayloadBytes;
        }
    }

    /// <summary>
    /// The one gate every remote call from a client passes before its handler does any work (a game server: "Net Rpc Guard" in the Unity layer; the tests drive this class directly).
    /// <para>For each call it decides, cheapest check first: is this connection logged in (a stranger holding a socket open may call NOTHING of the game)? is the payload within its bound?
    /// is the connection within its rate for THIS call? A drop is silent; a connection that keeps abusing accumulates fractional strike points that decay over time and is finally kicked.
    /// Honest clients that stall and then send a burst are not punished: the strike only counts when the excess is SUSTAINED, which is measured per connection in seconds that had a real excess in them
    /// (a share of what each call tolerates), leaking slowly (<see cref="RpcGuardOptions.PressureLeakPerSecond"/>). One flush after a stall, however many calls it holds, is one such second; a flood is one a second,
    /// whether it is unbroken or pulses with rests of a second or two (an unbroken-run rule restarted at every rest and never struck such a flood); a client a few per cent over a limit is dropped and never struck.</para>
    /// <para>State per connection is arrays indexed by the call's index (no allocation, no hashing on the hot path) in a table bounded to <see cref="RpcGuardOptions.MaxConnections"/> by
    /// least-recently-used eviction, so an attacker cannot make it grow, and no limiter ever clears itself (the old per-handler tables reset all their entries at a fixed size, which an
    /// attacker with a few dozen connections could trigger on purpose).</para>
    /// All members are thread-safe.
    /// </summary>
    public sealed class RpcGuardCore
    {
        private sealed class ConnState
        {
            public double[] Tokens = new double[0];
            public long[] Refilled = new long[0];
            public double Score;
            public long ScoreAt;
            public long LastSeen;
            // Drop pressure of the whole connection (every call kind together, so a flood cannot spread itself over many calls to stay below the line): seconds that had a real excess in them, leaking slowly.
            public double Pressure;
            public long PressureAt = -1;
            public long DropSecond = -1;
            public double DropShare;
            public bool DropCounted;
        }

        private readonly Func<long> nowMs;
        private readonly RpcGuardOptions o;
        private IMetrics metrics;
        private readonly SMLog log;
        private readonly object gate = new object();
        private readonly List<RpcDefinition> definitions = new List<RpcDefinition>();
        private readonly Dictionary<string, RpcDefinition> byId = new Dictionary<string, RpcDefinition>(StringComparer.Ordinal);
        private readonly Dictionary<long, ConnState> conns = new Dictionary<long, ConnState>();
        private ICounter kicks;
        private ICounter notLoggedIn;
        private long lastWarnMs = -1;
        private long kickCount;

        public RpcGuardCore(Func<long> nowMs, RpcGuardOptions options = null, IMetrics metrics = null, ILogSink sink = null)
        {
            this.nowMs = nowMs ?? throw new ArgumentNullException(nameof(nowMs));
            o = options ?? new RpcGuardOptions();
            this.metrics = metrics ?? NullMetrics.Instance;
            log = new SMLog(sink, "rpc");
            kicks = this.metrics.Counter("sm_rpc_kicks_total", "Connections kicked for abusing remote calls");
            notLoggedIn = this.metrics.Counter("sm_rpc_not_logged_in_total", "Remote calls from connections that had not logged in");
        }

        public RpcGuardMode Mode
        {
            get
            {
                lock (gate)
                    return o.Mode;
            }
            set
            {
                lock (gate)
                    o.Mode = value;
            }
        }

        /// <summary>Does a sustained rate excess collect strike points (changeable at run time)? See <see cref="RpcGuardOptions.RateStrikes"/>.</summary>
        public bool RateStrikes
        {
            get
            {
                lock (gate)
                    return o.RateStrikes;
            }
            set
            {
                lock (gate)
                    o.RateStrikes = value;
            }
        }

        /// <summary>Strike points at which a connection is kicked (changeable at run time).</summary>
        public double KickScore
        {
            get
            {
                lock (gate)
                    return o.KickScore;
            }
            set
            {
                lock (gate)
                    o.KickScore = Math.Max(1.0, value);
            }
        }

        /// <summary>Connections kicked for abusing remote calls since this guard was made (a status line, tests).</summary>
        public long Kicks
        {
            get
            {
                lock (gate)
                    return kickCount;
            }
        }

        public int TrackedConnections
        {
            get
            {
                lock (gate)
                    return conns.Count;
            }
        }

        /// <summary>
        /// Defines a call. Calling it again with the same id returns the SAME definition (the first limits stand), so a type that is loaded twice cannot double-register.
        /// </summary>
        public RpcDefinition Define(string id, double burst = 8, double perSecond = 4, double strikeOnDeny = 0.25, bool requiresLogin = true, int maxPayloadBytes = 0)
        {
            if (string.IsNullOrEmpty(id))
                throw new ArgumentException("A remote call needs an id.", nameof(id));
            if (burst < 1 || perSecond < 0 || strikeOnDeny < 0 || maxPayloadBytes < 0)
                throw new ArgumentOutOfRangeException(nameof(burst), "Burst must be at least 1; the other limits must not be negative.");
            lock (gate)
            {
                if (byId.TryGetValue(id, out RpcDefinition existing))
                    return existing;
                var d = new RpcDefinition(definitions.Count, id, burst, perSecond, strikeOnDeny, requiresLogin, maxPayloadBytes)
                {
                    droppedCounter = DroppedCounter(id),
                };
                definitions.Add(d);
                byId[id] = d;
                return d;
            }
        }

        private static string Label(string id)
        {
            var chars = new char[Math.Min(id.Length, 48)];
            for (int i = 0; i < chars.Length; i++)
            {
                char c = id[i];
                chars[i] = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '.' || c == '_' ? c : '_';
            }
            return new string(chars);
        }

        public IReadOnlyList<RpcDefinition> Definitions
        {
            get
            {
                lock (gate)
                    return definitions.ToArray();
            }
        }

        /// <summary>
        /// A call arrived. <paramref name="authenticated"/>: has the connection logged in. <paramref name="payloadBytes"/>: the size of its largest argument, when the handler knows it (0 = unknown).
        /// Returns what to do; for <see cref="RpcVerdict.Kick"/> the caller disconnects the connection.
        /// </summary>
        public RpcVerdict Enter(long connKey, RpcDefinition rpc, bool authenticated, int payloadBytes = 0)
        {
            if (rpc == null)
                throw new ArgumentNullException(nameof(rpc));
            lock (gate)
            {
                if (o.Mode == RpcGuardMode.Off)
                    return RpcVerdict.Allow;
                long now = nowMs();
                ConnState c = Touch(connKey, now, rpc.Index);
                double strike;
                string why;
                if (rpc.RequiresLogin && !authenticated)
                {
                    // an unmodified client never calls the game before it logged in
                    strike = 1.0;
                    why = "not logged in";
                    notLoggedIn.Inc();
                }
                else if (rpc.MaxPayloadBytes > 0 && payloadBytes > rpc.MaxPayloadBytes)
                {
                    strike = 2.0;
                    why = "payload too large";
                }
                else
                {
                    double perMs = rpc.PerSecond / 1000.0;
                    long last = c.Refilled[rpc.Index];
                    double tokens = c.Tokens[rpc.Index];
                    if (last == 0)
                        tokens = rpc.Burst; // first call of this kind on this connection
                    else if (now > last)
                        tokens = Math.Min(rpc.Burst, tokens + (now - last) * perMs);
                    c.Refilled[rpc.Index] = now <= 0 ? 1 : now;
                    if (tokens >= 1.0)
                    {
                        c.Tokens[rpc.Index] = tokens - 1.0;
                        Interlocked.Increment(ref rpc.allowed);
                        return RpcVerdict.Allow;
                    }
                    c.Tokens[rpc.Index] = tokens;
                    // An honest client's stall flushes its queued calls in one instant (that is one second with drops in it); only drops that keep coming, second after second, are abuse.
                    strike = DropPressure(c, rpc, now) > o.SustainedMs / 1000.0 && o.RateStrikes ? rpc.StrikeOnDeny : 0.0;
                    why = "too many calls";
                }
                Interlocked.Increment(ref rpc.dropped);
                rpc.droppedCounter.Inc();
                if (o.Mode == RpcGuardMode.ReportOnly)
                {
                    Interlocked.Increment(ref rpc.wouldDrop);
                    Warn(rpc, why, connKey, now);
                    return RpcVerdict.Allow;
                }
                if (strike > 0)
                {
                    double decayed = Math.Max(0.0, c.Score - Math.Max(0, now - c.ScoreAt) * o.StrikeDecayPerSecond / 1000.0);
                    c.Score = decayed + strike;
                    c.ScoreAt = now;
                    if (c.Score >= o.KickScore)
                    {
                        kickCount++;
                        kicks.Inc();
                        log.Security("kick", "rpc", rpc.Id, "reason", why, "conn", connKey.ToString());
                        conns.Remove(connKey);
                        return RpcVerdict.Kick;
                    }
                }
                return RpcVerdict.Drop;
            }
        }

        /// <summary>The connection is gone: its limiter state is released.</summary>
        public void Forget(long connKey)
        {
            lock (gate)
                conns.Remove(connKey);
        }

        /// <summary>Every connection's state is released (a new play session in the editor starts its connection ids from the beginning: a strike score must not carry over to a stranger who gets an old id).</summary>
        public void ForgetAll()
        {
            lock (gate)
                conns.Clear();
        }

        /// <summary>
        /// Moves the counters to another registry (the telemetry module installs one after the first call was defined: a counter made earlier would stay on the registry that was current then and never be seen).
        /// Counts made before the switch stay where they were.
        /// </summary>
        public void SetMetrics(IMetrics registry)
        {
            lock (gate)
            {
                metrics = registry ?? NullMetrics.Instance;
                kicks = metrics.Counter("sm_rpc_kicks_total", "Connections kicked for abusing remote calls");
                notLoggedIn = metrics.Counter("sm_rpc_not_logged_in_total", "Remote calls from connections that had not logged in");
                foreach (RpcDefinition d in definitions)
                    d.droppedCounter = DroppedCounter(d.Id);
            }
        }

        private ICounter DroppedCounter(string id) => metrics.Counter("sm_rpc_dropped_total{rpc=\"" + Label(id) + "\"}", "Remote calls dropped by the guard");

        // The connection's pressure: +1 for every wall-clock second in which it was over a call's rate by a real margin, leaking PressureLeakPerSecond. "A real margin" is a share of what that call tolerates: its
        // drops in the second divided by a quarter of its rate (two at least), so one stray drop of an honest client that is a few per cent over a limit is never counted, and the drops of different calls add up. One
        // flush after a stall is one counted second (two when it straddles a second); a flood is a counted second after second and leaks a quarter of it, so it passes the line after the third second whether it is
        // unbroken or pulses with pauses of a second or more.
        private double DropPressure(ConnState c, RpcDefinition rpc, long now)
        {
            long second = now / 1000;
            if (second != c.DropSecond)
            {
                c.DropSecond = second;
                c.DropShare = 0.0;
                c.DropCounted = false;
            }
            if (!c.DropCounted)
            {
                c.DropShare += 1.0 / Math.Max(2.0, 0.25 * rpc.PerSecond);
                if (c.DropShare >= 1.0)
                {
                    c.DropCounted = true;
                    double elapsedSeconds = c.PressureAt >= 0 ? Math.Max(0L, now - c.PressureAt) / 1000.0 : 0.0;
                    c.Pressure = Math.Max(0.0, c.Pressure - elapsedSeconds * Math.Max(0.0, o.PressureLeakPerSecond)) + 1.0;
                    c.PressureAt = now;
                }
            }
            return c.Pressure;
        }

        // one summary line per second at most: a flood must not become a log flood
        private void Warn(RpcDefinition rpc, string why, long connKey, long now)
        {
            if (lastWarnMs >= 0 && now - lastWarnMs < 1000)
                return;
            lastWarnMs = now;
            log.Warn("would drop (report-only)", "rpc", rpc.Id, "reason", why, "conn", connKey.ToString());
        }

        private ConnState Touch(long connKey, long now, int index)
        {
            if (!conns.TryGetValue(connKey, out ConnState c))
            {
                if (conns.Count >= Math.Max(1, o.MaxConnections))
                    MakeRoom();
                c = new ConnState();
                conns[connKey] = c;
            }
            c.LastSeen = now;
            if (c.Tokens.Length <= index)
            {
                int size = Math.Max(definitions.Count, index + 1);
                Array.Resize(ref c.Tokens, size);
                Array.Resize(ref c.Refilled, size);
            }
            return c;
        }

        // forget the least recently used tenth
        private void MakeRoom()
        {
            var all = new List<KeyValuePair<long, ConnState>>(conns);
            all.Sort((a, b) => a.Value.LastSeen.CompareTo(b.Value.LastSeen));
            int remove = Math.Max(1, all.Count / 10);
            for (int i = 0; i < remove; i++)
                conns.Remove(all[i].Key);
        }

        /// <summary>One line per call for a status page: id, allowed, dropped, would-drop (report-only).</summary>
        public List<string> Report()
        {
            var lines = new List<string>();
            lock (gate)
                foreach (RpcDefinition d in definitions)
                    lines.Add(d.Id + " allowed=" + d.Allowed + " dropped=" + d.Dropped + " wouldDrop=" + d.WouldDrop);
            return lines;
        }
    }
}
