#if SM_CLUSTER
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace GameNet.Cluster
{
    /// <summary>One relation of <see cref="ClusterTiming"/> that does not hold, with what to change.</summary>
    public sealed class TimingViolation
    {
        /// <summary>A stable id (one of <see cref="ClusterTiming.AllRules"/>).</summary>
        public string Rule { get; }
        /// <summary>What is wrong, with the numbers.</summary>
        public string Message { get; }
        /// <summary>What to change to make it hold.</summary>
        public string Remedy { get; }

        public TimingViolation(string rule, string message, string remedy)
        {
            Rule = rule ?? "";
            Message = message ?? "";
            Remedy = remedy ?? "";
        }

        public override string ToString() => Rule + ": " + Message + " -> " + Remedy;
    }

    /// <summary>
    /// The TIMING BUDGET of the cluster (spec section J): a handful of BASE values and everything else DERIVED from them as computed properties, never as a second constant. The base values below are PLACEHOLDERS
    /// (nobody measured them on a real deployment); the RELATIONS in <see cref="Validate"/> are what the tests protect, and they are what <c>doctor</c> prints and the hub and the nodes refuse to start without.
    /// <para>All values are milliseconds. A node measures every one of them on its MONOTONIC clock; the hub measures lease and ticket life on its own clock; no wall-clock time ever crosses the link.</para>
    /// <para><b>The picture.</b> The node's last proof of authority is a lease renewal (or save) it SENT at time <c>s</c>. The hub's lease for the character ends no earlier than <c>s + T_lease</c>. The node stops acting
    /// on the character (freezes it) at <c>s + T_freeze</c>, with <c>T_freeze = 80% of T_lease</c>: the rest of the lease is the margin for clock-rate differences and for the node's own pump latency
    /// (rule <see cref="RuleFreezeMargin"/>). A node that cannot renew still has time for one retry and one resolve before the freeze (<see cref="RuleRenewRetry"/>), a hub that restarts within
    /// <see cref="RestartToleranceMs"/> costs nobody their lease (<see cref="RuleRestartBudget"/>), and the hub declares a node dead only after the node must already have frozen itself (<see cref="RuleDeadMin"/>).</para>
    /// </summary>
    public sealed class ClusterTiming
    {
        // ------------------------------------------------------------------ fixed ratios of the design (not timeouts)
        /// <summary>T_freeze is this percentage of T_lease (spec J: 0.8, integer milliseconds, rounded down).</summary>
        public const int FreezePercent = 80;
        /// <summary>T_suspect is this many heartbeat periods.</summary>
        public const int SuspectBeats = 3;
        /// <summary>The floor of T_dead (spec J: at least 50 s).</summary>
        public const int DeadFloorMs = 50_000;
        /// <summary>Every base value is at most this (a day): the arithmetic below cannot overflow a long.</summary>
        public const int MaxBaseMs = 86_400_000;
        /// <summary>The largest clock-rate error the budget accepts, in parts per million (10%: a node whose clock is that wrong is broken, not tuned). Beyond it the margin arithmetic below stops being meaningful.</summary>
        public const int MaxSkewPpm = 100_000;

        // ------------------------------------------------------------------ base values (PLACEHOLDERS)
        /// <summary>T_lease: how long a lease lives without being renewed (every save renews it too).</summary>
        public int LeaseMs = 45_000;
        /// <summary>T_renew: how often an idle session renews.</summary>
        public int RenewMs = 15_000;
        /// <summary>T_rpc: how long a node waits for an answer before it sends <c>ResolveRequest</c>.</summary>
        public int RpcMs = 5_000;
        /// <summary>T_hb: the heartbeat period.</summary>
        public int HeartbeatMs = 2_000;
        /// <summary>T_dead: a node silent for this long may be declared dead (its leases voided by a generation bump on the next registration). Must be at least <see cref="MinDeadMs"/>.</summary>
        public int DeadMs = 50_000;
        /// <summary>The operator's slack in T_dead's lower bound. T_dead never goes below what the clock-rate error and the pump latency require (see <see cref="MinDeadMs"/>): this is the margin for everything else (scheduling, a slow hub), and the larger of the two applies.</summary>
        public int SlackMs = 4_000;
        /// <summary>The longest wait between two reconnect attempts of a node (full jitter below it).</summary>
        public int ReconnectCapMs = 8_000;
        /// <summary>How long a restarting hub needs from process start until it accepts links.</summary>
        public int HubStartMs = 5_000;
        /// <summary>The secure handshake and node authentication (the pre-auth receive timeout).</summary>
        public int AuthMs = 3_000;
        /// <summary>The longest a node's pump (the thread that checks deadlines) may be late.</summary>
        public int PumpMs = 1_000;
        /// <summary>
        /// The clock-rate error tolerated between a node and the hub, in parts per million, in the PESSIMISTIC direction: the node's clock runs SLOW by this much, so that a duration the node measures as T takes T / (1 - ppm/1e6) of real (hub) time
        /// (see <see cref="SkewAllowanceMs"/>). A node whose clock runs fast only freezes earlier, which is safe.
        /// </summary>
        public int ClockSkewPpm = 10_000;
        /// <summary>How long a redirect offered to a client stays valid.</summary>
        public int RedirectTtlMs = 20_000;
        /// <summary>The time a client needs to disconnect, connect to the destination node and finish the secure handshake.</summary>
        public int ClientReconnectMs = 30_000;
        /// <summary>The life of a transfer ticket in the database.</summary>
        public int TransferTtlMs = 60_000;
        /// <summary>The hub's per-operation database deadline.</summary>
        public int DbOpDeadlineMs = 3_000;

        // ------------------------------------------------------------------ derived values (computed, never configured)
        /// <summary>T_freeze: the node stops acting on a character this long after it SENT the request that last proved its authority.</summary>
        public long FreezeMs => (long)LeaseMs * FreezePercent / 100;
        /// <summary>T_suspect: the hub stops PLACING anything on a node silent for this long (nothing destructive).</summary>
        public long SuspectMs => (long)HeartbeatMs * SuspectBeats;
        /// <summary>The hub closes a link that has been silent this long (3 x T_hb).</summary>
        public long IdleTimeoutMs => SuspectMs;
        /// <summary>
        /// The smallest legal T_dead: <c>max(50 s, T_freeze + max(slack, skew allowance + pump) + 2 x T_rpc)</c>. A node may keep acting until T_freeze on ITS clock, which is T_freeze + <see cref="SkewAllowanceMs"/> of real time, plus its own pump latency,
        /// after the last proof it sent; then it may still be resolving its last request (2 x T_rpc). The hub may only declare it dead after that.
        /// </summary>
        public long MinDeadMs => Math.Max(DeadFloorMs, FreezeMs + Math.Max((long)SlackMs, SkewAllowanceMs + PumpMs) + 2L * RpcMs);
        /// <summary>The longest hub outage that costs nobody a lease: <c>T_freeze - T_renew - pump</c>.</summary>
        public long RestartToleranceMs => FreezeMs - RenewMs - PumpMs;
        /// <summary>What a hub restart costs a node: backoff cap + hub start + authentication.</summary>
        public long RestartNeededMs => (long)ReconnectCapMs + HubStartMs + AuthMs;
        /// <summary>Redirect validity plus the client's reconnect time.</summary>
        public long RedirectBudgetMs => (long)RedirectTtlMs + ClientReconnectMs;
        /// <summary>How long the hub keeps an executed request's result: 2 x T_lease (or until the node acks it).</summary>
        public long DedupeRetentionMs => 2L * LeaseMs;
        /// <summary>The part of the lease that is left after the freeze.</summary>
        public long FreezeMarginMs => (long)LeaseMs - FreezeMs;
        /// <summary>
        /// The extra REAL time a node whose clock runs slow by <see cref="ClockSkewPpm"/> acts beyond T_freeze: <c>ceil(T_freeze x ppm / (1e6 - ppm))</c> (T_freeze on the node's clock is T_freeze / (1 - ppm/1e6) of real time). The ppm is limited to
        /// <c>0..MaxSkewPpm</c> here so that the arithmetic cannot divide by zero for a value <see cref="Validate"/> reports anyway.
        /// </summary>
        public long SkewAllowanceMs
        {
            get
            {
                long ppm = Math.Max(0, Math.Min(ClockSkewPpm, MaxSkewPpm));
                long num = FreezeMs * ppm;
                long den = 1_000_000L - ppm;
                return (num + den - 1) / den;
            }
        }
        /// <summary>What a renewal that gets no answer needs before the freeze: the next try at T_renew, an answer or a resolve (2 x T_rpc) and the pump.</summary>
        public long RenewRetryNeededMs => (long)RenewMs + 2L * RpcMs + PumpMs;
        /// <summary>The relative deadline a node gives an ordinary request: it sends <c>ResolveRequest</c> after T_rpc, so a hub that starts it later does work nobody waits for.</summary>
        public long RequestDeadlineMs => RpcMs;

        // ------------------------------------------------------------------ the relations
        public const string RuleRange = "range";
        public const string RuleLeaseRenew = "lease-renew";
        public const string RuleRenewRetry = "renew-retry";
        public const string RuleFreezeMargin = "freeze-margin";
        public const string RuleDeadMin = "dead-min";
        public const string RuleSuspectDead = "suspect-dead";
        public const string RuleRestartBudget = "restart-budget";
        public const string RuleRedirectTransfer = "redirect-transfer";
        public const string RuleDbRenew = "db-renew";
        public const string RuleRpcLimit = "rpc-limit";
        public const string RuleIdlePump = "idle-pump";

        /// <summary>Every rule id <see cref="Validate"/> can report.</summary>
        public static readonly string[] AllRules =
        {
            RuleRange, RuleLeaseRenew, RuleRenewRetry, RuleFreezeMargin, RuleDeadMin, RuleSuspectDead, RuleRestartBudget, RuleRedirectTransfer, RuleDbRenew, RuleRpcLimit, RuleIdlePump,
        };

        private static string F(string format, params object[] args) => string.Format(CultureInfo.InvariantCulture, format, args);

        /// <summary>
        /// Checks every relation and returns the ones that do not hold (empty = consistent). At most one violation per rule. Never throws, whatever the values (they are evaluated in 64-bit arithmetic).
        /// </summary>
        public List<TimingViolation> Validate()
        {
            var v = new List<TimingViolation>();

            var bad = new StringBuilder();
            AddIfOutside(bad, "LeaseMs", LeaseMs, 1, MaxBaseMs);
            AddIfOutside(bad, "RenewMs", RenewMs, 1, MaxBaseMs);
            AddIfOutside(bad, "RpcMs", RpcMs, 1, MaxBaseMs);
            AddIfOutside(bad, "HeartbeatMs", HeartbeatMs, 1, MaxBaseMs);
            AddIfOutside(bad, "DeadMs", DeadMs, 1, MaxBaseMs);
            AddIfOutside(bad, "SlackMs", SlackMs, 0, MaxBaseMs);
            AddIfOutside(bad, "ReconnectCapMs", ReconnectCapMs, 1, MaxBaseMs);
            AddIfOutside(bad, "HubStartMs", HubStartMs, 0, MaxBaseMs);
            AddIfOutside(bad, "AuthMs", AuthMs, 1, MaxBaseMs);
            AddIfOutside(bad, "PumpMs", PumpMs, 0, MaxBaseMs);
            AddIfOutside(bad, "ClockSkewPpm", ClockSkewPpm, 0, MaxSkewPpm);
            AddIfOutside(bad, "RedirectTtlMs", RedirectTtlMs, 1, MaxBaseMs);
            AddIfOutside(bad, "ClientReconnectMs", ClientReconnectMs, 0, MaxBaseMs);
            AddIfOutside(bad, "TransferTtlMs", TransferTtlMs, 1, MaxBaseMs);
            AddIfOutside(bad, "DbOpDeadlineMs", DbOpDeadlineMs, 1, MaxBaseMs);
            if (bad.Length > 0)
                v.Add(new TimingViolation(RuleRange, "These values are outside their range (a day at most, most of them at least 1 ms):" + bad, "Set each of them to a positive number of milliseconds no larger than " + MaxBaseMs.ToString(CultureInfo.InvariantCulture) + " (the skew in parts per million, 0 to 1,000,000)."));

            if (LeaseMs < 3L * RenewMs)
                v.Add(new TimingViolation(RuleLeaseRenew,
                    F("T_lease ({0} ms) must be at least 3 x T_renew ({1} ms): a lease must survive two lost renewals.", LeaseMs, RenewMs),
                    F("Lower RenewMs to at most {0}, or raise LeaseMs to at least {1}.", LeaseMs / 3, 3L * RenewMs)));

            if (RenewRetryNeededMs > FreezeMs)
                v.Add(new TimingViolation(RuleRenewRetry,
                    F("A renewal that gets no answer needs T_renew + 2 x T_rpc + pump = {0} ms, but the node freezes after T_freeze = {1} ms.", RenewRetryNeededMs, FreezeMs),
                    F("Lower RenewMs, RpcMs or PumpMs by {0} ms in all, or raise LeaseMs to at least {1}.", RenewRetryNeededMs - FreezeMs, (RenewRetryNeededMs * 100 + FreezePercent - 1) / FreezePercent)));

            if (FreezeMarginMs < PumpMs + SkewAllowanceMs)
                v.Add(new TimingViolation(RuleFreezeMargin,
                    F("The margin between the node's freeze and the end of the lease ({0} ms) must cover the pump latency and the clock-rate error ({1} ms).", FreezeMarginMs, PumpMs + SkewAllowanceMs),
                    F("Lower PumpMs or ClockSkewPpm, or raise LeaseMs (the margin is {0}% of it).", 100 - FreezePercent)));

            if (DeadMs < MinDeadMs)
                v.Add(new TimingViolation(RuleDeadMin,
                    F("T_dead ({0} ms) must be at least max(50 s, T_freeze + max(slack, clock-rate error + pump) + 2 x T_rpc) = {1} ms: the hub may only declare a node dead after the node must have frozen itself.", DeadMs, MinDeadMs),
                    F("Raise DeadMs to at least {0}, or lower LeaseMs, RpcMs, SlackMs, PumpMs or ClockSkewPpm.", MinDeadMs)));

            if (SuspectMs >= DeadMs)
                v.Add(new TimingViolation(RuleSuspectDead,
                    F("T_suspect (3 x T_hb = {0} ms) must come before T_dead ({1} ms).", SuspectMs, DeadMs),
                    F("Lower HeartbeatMs to at most {0}, or raise DeadMs above {1}.", (DeadMs - 1) / SuspectBeats, SuspectMs)));

            if (RestartNeededMs > RestartToleranceMs)
                v.Add(new TimingViolation(RuleRestartBudget,
                    F("Reconnect cap + hub start + authentication = {0} ms, but a hub restart is only invisible for T_freeze - T_renew - pump = {1} ms.", RestartNeededMs, RestartToleranceMs),
                    F("Lower ReconnectCapMs, HubStartMs or AuthMs by {0} ms in all, or raise LeaseMs.", RestartNeededMs - RestartToleranceMs)));

            if (RedirectBudgetMs > TransferTtlMs)
                v.Add(new TimingViolation(RuleRedirectTransfer,
                    F("Redirect TTL + client reconnect budget = {0} ms must not exceed the transfer TTL ({1} ms): the ticket would run out while the client is still on its way.", RedirectBudgetMs, TransferTtlMs),
                    F("Raise TransferTtlMs to at least {0}, or lower RedirectTtlMs or ClientReconnectMs.", RedirectBudgetMs)));

            if (DbOpDeadlineMs >= RenewMs)
                v.Add(new TimingViolation(RuleDbRenew,
                    F("The database's per-operation deadline ({0} ms) must be shorter than T_renew ({1} ms): a slow database must fail a renewal before the next one is due.", DbOpDeadlineMs, RenewMs),
                    F("Lower DbOpDeadlineMs to at most {0}, or raise RenewMs.", (long)RenewMs - 1)));

            if (HeartbeatMs >= 1 && HeartbeatMs <= MaxBaseMs && PumpMs >= 0 && PumpMs <= MaxBaseMs && IdleTimeoutMs < (long)HeartbeatMs + PumpMs) // (a value outside its range is reported by the range rule alone)
                v.Add(new TimingViolation(RuleIdlePump,
                    F("The hub closes a link that is silent for 3 x T_hb = {0} ms, but a node whose pump is as late as the budget says sends its next heartbeat after T_hb + pump = {1} ms: it would be disconnected (and cost a reconnect and a NodeReport) each time.", IdleTimeoutMs, (long)HeartbeatMs + PumpMs),
                    F("Lower PumpMs to at most {0}, or raise HeartbeatMs.", Math.Max(0, IdleTimeoutMs - HeartbeatMs))));

            if (RpcMs > ClusterLimits.MaxRequestDeadlineMs)
                v.Add(new TimingViolation(RuleRpcLimit,
                    F("T_rpc ({0} ms) is longer than the longest request deadline the wire accepts ({1} ms).", RpcMs, ClusterLimits.MaxRequestDeadlineMs),
                    F("Lower RpcMs to at most {0}.", ClusterLimits.MaxRequestDeadlineMs)));

            return v;
        }

        private static void AddIfOutside(StringBuilder sb, string name, long value, long min, long max)
        {
            if (value < min || value > max)
                sb.Append(' ').Append(name).Append('=').Append(value.ToString(CultureInfo.InvariantCulture));
        }

        /// <summary>Throws <see cref="InvalidOperationException"/> listing every violation with its remedy (what a process start does).</summary>
        public void ThrowIfInvalid()
        {
            List<TimingViolation> v = Validate();
            if (v.Count == 0)
                return;
            var sb = new StringBuilder("The cluster timing is not consistent:");
            foreach (TimingViolation x in v)
                sb.Append("\n  - ").Append(x.ToString());
            throw new InvalidOperationException(sb.ToString());
        }

        /// <summary>The values and what is derived from them, one per line (what <c>doctor</c> prints).</summary>
        public string Describe()
        {
            var sb = new StringBuilder();
            sb.Append("Cluster timing (all values are PLACEHOLDERS, not measurements; milliseconds)\n");
            Line(sb, "T_lease", LeaseMs, "base");
            Line(sb, "T_renew", RenewMs, "base");
            Line(sb, "T_rpc", RpcMs, "base");
            Line(sb, "T_hb", HeartbeatMs, "base");
            Line(sb, "T_dead", DeadMs, "base, at least " + MinDeadMs.ToString(CultureInfo.InvariantCulture));
            Line(sb, "T_freeze", FreezeMs, "derived: " + FreezePercent.ToString(CultureInfo.InvariantCulture) + "% of T_lease");
            Line(sb, "T_suspect", SuspectMs, "derived: " + SuspectBeats.ToString(CultureInfo.InvariantCulture) + " x T_hb");
            Line(sb, "restart tolerance", RestartToleranceMs, "derived: T_freeze - T_renew - pump");
            Line(sb, "restart needs", RestartNeededMs, "derived: reconnect cap + hub start + auth");
            Line(sb, "redirect budget", RedirectBudgetMs, "derived: redirect TTL + client reconnect");
            Line(sb, "dedupe retention", DedupeRetentionMs, "derived: 2 x T_lease");
            Line(sb, "freeze margin", FreezeMarginMs, "derived: T_lease - T_freeze");
            return sb.ToString();
        }

        private static void Line(StringBuilder sb, string name, long value, string how)
        {
            sb.Append("  ").Append(name).Append(" = ").Append(value.ToString(CultureInfo.InvariantCulture)).Append(" (").Append(how).Append(")\n");
        }

        public ClusterTiming Clone() => (ClusterTiming)MemberwiseClone();

        /// <summary>
        /// The timing a node works with: the four durations the hub announces in <c>Welcome</c> and the node's own defaults for the rest, EXCEPT the values only the hub uses. T_dead is the hub's decision about a silent node and the node
        /// never uses it, so it is set to the least restrictive consistent value (<see cref="MinDeadMs"/>): the node's view of any consistent hub budget is then consistent too, whatever T_dead the hub's operator chose. The reconnect cap is
        /// the node's own (<paramref name="reconnectCapMs"/>, default: this class's default) limited to what the ANNOUNCED lease allows, see <see cref="ReconnectCapFor"/>; the hub's database deadline is likewise set to the least restrictive consistent value.
        /// </summary>
        public static ClusterTiming ForNode(int leaseMs, int renewMs, int heartbeatMs, int rpcMs, int reconnectCapMs = -1)
        {
            var t = new ClusterTiming { LeaseMs = leaseMs, RenewMs = renewMs, HeartbeatMs = heartbeatMs, RpcMs = rpcMs };
            if (reconnectCapMs > 0)
                t.ReconnectCapMs = reconnectCapMs;
            t.ReconnectCapMs = ReconnectCapFor(t, t.ReconnectCapMs);
            t.DeadMs = (int)Math.Min(MaxBaseMs, t.MinDeadMs);
            t.DbOpDeadlineMs = (int)Math.Max(1, Math.Min(t.DbOpDeadlineMs, (long)renewMs - 1)); // the hub's own database deadline: the node cannot know it, assume the least restrictive consistent one
            return t;
        }

        /// <summary>
        /// The reconnect cap a node must not exceed so that a hub restart stays invisible for the ANNOUNCED lease: <c>T_freeze - T_renew - pump - hub start - auth</c> (with this budget's hub start and auth: the Welcome carries neither, so the node
        /// assumes the defaults, which are the conservative ones). At least 1 ms (a budget that leaves nothing is reported by <see cref="Validate"/>).
        /// </summary>
        public static int ReconnectCapFor(ClusterTiming announced, int ownCapMs)
        {
            long room = announced.RestartToleranceMs - announced.HubStartMs - announced.AuthMs;
            long cap = Math.Min(ownCapMs, room);
            return (int)Math.Max(1, Math.Min(cap, MaxBaseMs));
        }
    }
}
#endif
