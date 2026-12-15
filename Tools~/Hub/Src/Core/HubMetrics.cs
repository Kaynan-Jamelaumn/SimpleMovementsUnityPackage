using System;
using System.Threading;
using GameNet.Cluster;
using GameNet.Diagnostics;
using GameNet.Persistence;

namespace GameNet.Hub
{
    /// <summary>The hub's metric names, exactly as CLUSTER_SPEC section M spells them (plus the two this task adds, <see cref="Alarms"/> and <see cref="ClientRefused"/>). Label values come from small fixed sets, never from an id.</summary>
    public static class HubMetricNames
    {
        public const string Nodes = "sm_hub_nodes";
        public const string NodeRejected = "sm_hub_node_rejected_total";
        public const string LinkClosed = "sm_hub_link_closed_total";
        public const string RpcTotal = "sm_hub_rpc_total";
        public const string RpcSeconds = "sm_hub_rpc_seconds";
        public const string RpcQueueDepth = "sm_hub_rpc_queue_depth";
        public const string DedupeEntries = "sm_hub_dedupe_entries";
        public const string Expired = "sm_hub_expired_total";
        public const string GrantsOutstanding = "sm_hub_grants_outstanding";
        public const string Takeovers = "sm_hub_takeovers_total";
        public const string Redirects = "sm_hub_redirects_total";
        public const string Runs = "sm_hub_runs";
        public const string DbBreakerOpen = "sm_hub_db_breaker_open";
        public const string FrozenNodes = "sm_hub_frozen_nodes";
        /// <summary>Things a person should look at (a node frozen, a node that spoke for a run or a connection it does not own...), by kind.</summary>
        public const string Alarms = "sm_hub_alarms_total";
        /// <summary>Client-plane messages the hub refused because of a per-link bound, by reason.</summary>
        public const string ClientRefused = "sm_hub_client_refused_total";
        /// <summary>Node reports (audit rows) not stored because the node spent its per-second budget.</summary>
        public const string AuditDropped = "sm_hub_audit_dropped_total";
    }

    /// <summary>
    /// Typed handles to the hub's metrics (so that no call site spells a name or invents a label value). Every label value comes from a closed set; a handle is made on first use and cached. Thread-safe; never throws.
    /// </summary>
    public sealed class HubMetrics
    {
        public static readonly string[] NodeStates = { "live", "suspect", "dead" };
        public static readonly string[] OutcomeLabels = { "not_executed", "deadline", "busy", "refused", "duplicate", "unknown_outcome" };
        private static readonly double[] SecondsBuckets = { 0.0005, 0.001, 0.0025, 0.005, 0.01, 0.025, 0.05, 0.1, 0.25, 0.5, 1, 2.5, 5, 10 };

        private static readonly string[] OpNames = BuildOpNames();
        private static readonly string[] StatusNames = BuildStatusNames();

        private readonly IMetrics metrics;
        private readonly ICounter[] rpc;
        private readonly IHistogram[] rpcSeconds;
        private readonly IGauge[] nodes;
        private readonly object cacheGate = new object();

        public HubMetrics(IMetrics metrics)
        {
            this.metrics = metrics ?? NullMetrics.Instance;
            rpc = new ICounter[256 * (StatusNames.Length + OutcomeLabels.Length)];
            rpcSeconds = new IHistogram[256];
            nodes = new IGauge[NodeStates.Length];
            Expired = this.metrics.Counter(HubMetricNames.Expired, "Requests dropped because their deadline passed before they could start");
            RpcQueueDepth = this.metrics.Gauge(HubMetricNames.RpcQueueDepth, "Requests waiting for a worker");
            DedupeEntries = this.metrics.Gauge(HubMetricNames.DedupeEntries, "Results the hub remembers for exactly-once answers");
            GrantsOutstanding = this.metrics.Gauge(HubMetricNames.GrantsOutstanding, "Grants made and not yet used, revoked or expired");
            DbBreakerOpen = this.metrics.Gauge(HubMetricNames.DbBreakerOpen, "1 while the database circuit breaker is open");
            FrozenNodes = this.metrics.Gauge(HubMetricNames.FrozenNodes, "Nodes the hub froze (their saves are refused)");
            AuditDropped = this.metrics.Counter(HubMetricNames.AuditDropped, "Node reports not stored because the node spent its per-second budget");
        }

        public ICounter Expired { get; }
        public IGauge RpcQueueDepth { get; }
        public IGauge DedupeEntries { get; }
        public IGauge GrantsOutstanding { get; }
        public IGauge DbBreakerOpen { get; }
        public IGauge FrozenNodes { get; }
        public ICounter AuditDropped { get; }

        /// <summary>The underlying registry (for the seams that emit their own series: takeovers, redirects, runs).</summary>
        public IMetrics Inner => metrics;

        private static string[] BuildOpNames()
        {
            var names = new string[256];
            foreach (RpcOpInfo row in RpcOps.Rows)
                names[row.Value] = row.Name.ToLowerInvariant();
            return names;
        }

        private static string[] BuildStatusNames()
        {
            Array values = Enum.GetValues(typeof(DbStatus));
            var names = new string[values.Length];
            foreach (DbStatus s in values)
                names[(int)s] = s.ToString().ToLowerInvariant();
            return names;
        }

        /// <summary>The label of a database status (a lower-case name from a closed set).</summary>
        public static string StatusLabel(DbStatus status)
        {
            int i = (int)status;
            return i >= 0 && i < StatusNames.Length ? StatusNames[i] : "other";
        }

        /// <summary>The label of an outcome that is not "it ran".</summary>
        public static string OutcomeLabel(RpcOutcome outcome)
        {
            switch (outcome)
            {
                case RpcOutcome.NotExecuted: return "not_executed";
                case RpcOutcome.Expired: return "deadline";
                case RpcOutcome.Busy: return "busy";
                case RpcOutcome.Refused: return "refused";
                case RpcOutcome.InFlight: return "duplicate";
                default: return "not_executed";
            }
        }

        public void CountRpc(RpcOp op, string resultLabel)
        {
            try
            {
                string opName = OpNames[(byte)op] ?? "other";
                int index = ResultIndex(resultLabel);
                int slot = (byte)op * (StatusNames.Length + OutcomeLabels.Length) + index;
                ICounter c = Volatile.Read(ref rpc[slot]);
                if (c == null)
                {
                    c = metrics.Counter(HubMetricNames.RpcTotal + "{op=\"" + opName + "\",result=\"" + LabelOf(index) + "\"}", "Node requests by operation and result");
                    Interlocked.CompareExchange(ref rpc[slot], c, null);
                }
                c.Inc();
            }
            catch (Exception)
            {
                // metrics never break the hub
            }
        }

        public void CountRpc(RpcOp op, RpcOutcome outcome, DbStatus status)
        {
            CountRpc(op, outcome == RpcOutcome.Executed ? StatusLabel(status) : OutcomeLabel(outcome));
        }

        public void ObserveRpcSeconds(RpcOp op, double seconds)
        {
            try
            {
                int slot = (byte)op;
                IHistogram h = Volatile.Read(ref rpcSeconds[slot]);
                if (h == null)
                {
                    h = metrics.Histogram(HubMetricNames.RpcSeconds + "{op=\"" + (OpNames[slot] ?? "other") + "\"}", "Time from a request's arrival to its answer", SecondsBuckets);
                    Interlocked.CompareExchange(ref rpcSeconds[slot], h, null);
                }
                h.Observe(seconds);
            }
            catch (Exception)
            {
            }
        }

        public void SetNodes(int live, int suspect, int dead)
        {
            Node(0).Set(live);
            Node(1).Set(suspect);
            Node(2).Set(dead);
        }

        private IGauge Node(int i)
        {
            IGauge g = Volatile.Read(ref nodes[i]);
            if (g == null)
            {
                g = metrics.Gauge(HubMetricNames.Nodes + "{state=\"" + NodeStates[i] + "\"}", "Nodes by liveness state");
                Interlocked.CompareExchange(ref nodes[i], g, null);
            }
            return g;
        }

        /// <summary>One alarm (a thing a person should look at). <paramref name="kind"/> is a short fixed word.</summary>
        public void Alarm(string kind)
        {
            try
            {
                metrics.Counter(HubMetricNames.Alarms + "{kind=\"" + SafeWord(kind) + "\"}", "Things a person should look at, by kind").Inc();
            }
            catch (Exception)
            {
            }
        }

        public void ClientRefusedCount(string reason)
        {
            try
            {
                metrics.Counter(HubMetricNames.ClientRefused + "{reason=\"" + SafeWord(reason) + "\"}", "Client-plane messages refused by a per-link bound, by reason").Inc();
            }
            catch (Exception)
            {
            }
        }

        /// <summary>For the redirect saga's coordinator: <c>sm_hub_redirects_total{result}</c>.</summary>
        public void Redirect(string result)
        {
            try
            {
                metrics.Counter(HubMetricNames.Redirects + "{result=\"" + SafeWord(result) + "\"}", "Redirects by result").Inc();
            }
            catch (Exception)
            {
            }
        }

        /// <summary>For the enter coordinator: <c>sm_hub_takeovers_total{result}</c>.</summary>
        public void Takeover(string result)
        {
            try
            {
                metrics.Counter(HubMetricNames.Takeovers + "{result=\"" + SafeWord(result) + "\"}", "Takeovers by result").Inc();
            }
            catch (Exception)
            {
            }
        }

        /// <summary>For the run orchestrator: <c>sm_hub_runs{state}</c>.</summary>
        public void SetRuns(string state, int count)
        {
            try
            {
                metrics.Gauge(HubMetricNames.Runs + "{state=\"" + SafeWord(state) + "\"}", "Dungeon runs by state").Set(count);
            }
            catch (Exception)
            {
            }
        }

        private static int ResultIndex(string label)
        {
            for (int i = 0; i < StatusNames.Length; i++)
                if (string.Equals(StatusNames[i], label, StringComparison.Ordinal))
                    return i;
            for (int i = 0; i < OutcomeLabels.Length; i++)
                if (string.Equals(OutcomeLabels[i], label, StringComparison.Ordinal))
                    return StatusNames.Length + i;
            return 0;
        }

        private static string LabelOf(int index) => index < StatusNames.Length ? StatusNames[index] : OutcomeLabels[index - StatusNames.Length];

        /// <summary>A label value made of lower-case letters, digits and underscores only (anything else becomes '_'), at most 32 characters: a label can never carry an id or free text.</summary>
        private static string SafeWord(string s)
        {
            if (string.IsNullOrEmpty(s))
                return "other";
            var sb = new System.Text.StringBuilder(Math.Min(32, s.Length));
            for (int i = 0; i < s.Length && i < 32; i++)
            {
                char c = s[i];
                sb.Append((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_' ? c : '_');
            }
            return sb.ToString();
        }
    }
}
