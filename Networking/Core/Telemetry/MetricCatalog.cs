using System;
using System.Collections.Generic;
using System.Text;

namespace GameNet.Telemetry
{
    /// <summary>One metric the game server (or a hub, or a node) is allowed to emit: what it is, which labels it may carry, and which operational question it answers.</summary>
    public sealed class MetricInfo
    {
        public string Name { get; }
        public MetricKind Kind { get; }

        /// <summary>The ONLY label keys the metric may carry (sorted). Values come from small fixed sets, never from a player.</summary>
        public IReadOnlyList<string> LabelKeys { get; }

        /// <summary>"seconds", "ms", "bytes", "ratio" or "" (a plain count). A histogram's default buckets follow it.</summary>
        public string Unit { get; }

        public string Help { get; }

        /// <summary>The SLI (service level indicator) or question this metric serves, starting with the SLI's id.</summary>
        public string Sli { get; }

        /// <summary>The module that emits it.</summary>
        public string Owner { get; }

        /// <summary>True for a metric the design asks for but no code emits yet: it is listed so that the code that adds it, the SLO file and the dashboards agree on its name from the start.</summary>
        public bool Planned { get; }

        public MetricInfo(string name, MetricKind kind, string[] labelKeys, string unit, string help, string sli, string owner, bool planned)
        {
            Name = name;
            Kind = kind;
            var keys = new List<string>(labelKeys ?? new string[0]);
            keys.Sort(StringComparer.Ordinal);
            LabelKeys = keys;
            Unit = unit ?? "";
            Help = help ?? "";
            Sli = sli ?? "";
            Owner = owner ?? "";
            Planned = planned;
        }

        public bool AllowsLabel(string key)
        {
            for (int i = 0; i < LabelKeys.Count; i++)
                if (string.Equals(LabelKeys[i], key, StringComparison.Ordinal))
                    return true;
            return false;
        }
    }

    public enum CatalogProblemKind
    {
        /// <summary>The name is not in the form <c>name{key="value"}</c>.</summary>
        Malformed,
        /// <summary>The metric name is not in the catalog.</summary>
        UnknownName,
        /// <summary>The metric is in the catalog as another type (a counter used as a gauge).</summary>
        KindMismatch,
        /// <summary>A label key that the catalog does not allow for this metric (this includes every identifier key: account, ip, character...).</summary>
        UnknownLabel,
    }

    public sealed class CatalogProblem
    {
        public CatalogProblemKind Kind { get; }
        public string Message { get; }

        public CatalogProblem(CatalogProblemKind kind, string message)
        {
            Kind = kind;
            Message = message;
        }

        public override string ToString() => Message;
    }

    /// <summary>
    /// The catalog of every metric the pure modules emit (type, allowed label keys, help, the SLI it serves) plus the ones the design adds next, as DATA. It is the single place that says what a metric is called: the Prometheus help text,
    /// the SLO file, the dashboards, the documentation table and the tests all read it. A test scans the sources of <c>Networking/Core</c> for metric names and fails when one is missing here or uses a label key that is not allowed,
    /// so the code and the catalog cannot drift apart; <see cref="CatalogCheckedMetrics"/> does the same check at run time in development.
    /// </summary>
    public sealed class MetricCatalog
    {
        private readonly List<MetricInfo> all;
        private readonly Dictionary<string, MetricInfo> byName;

        public IReadOnlyList<MetricInfo> All => all;

        public MetricCatalog(IEnumerable<MetricInfo> entries)
        {
            all = new List<MetricInfo>(entries ?? throw new ArgumentNullException(nameof(entries)));
            all.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
            byName = new Dictionary<string, MetricInfo>(all.Count, StringComparer.Ordinal);
            foreach (MetricInfo m in all)
                byName[m.Name] = m; // a duplicate is reported by Validate()
        }

        /// <summary>The catalog of this package.</summary>
        public static MetricCatalog Default { get; } = new MetricCatalog(DefaultEntries());

        public MetricInfo Find(string name) => name != null && byName.TryGetValue(name, out MetricInfo m) ? m : null;

        /// <summary>
        /// Checks one metric name (as passed to <c>Counter</c>, <c>Gauge</c> or <c>Histogram</c>) against the catalog: it must parse, be listed, be listed as that kind, and carry only the label keys the entry allows.
        /// An identifier key (account, ip...) is never allowed, even if somebody listed it. Empty = fine.
        /// </summary>
        public IReadOnlyList<CatalogProblem> Check(string rawName, MetricKind kind)
        {
            var problems = new List<CatalogProblem>();
            if (!MetricNameParser.TryParse(rawName, out ParsedMetricName p, out MetricNameError error))
            {
                problems.Add(new CatalogProblem(CatalogProblemKind.Malformed, "malformed metric name (" + error + "): " + Shorten(rawName)));
                return problems;
            }
            MetricInfo info = Find(p.Family);
            if (info == null)
            {
                problems.Add(new CatalogProblem(CatalogProblemKind.UnknownName, "metric '" + p.Family + "' is not in the MetricCatalog"));
                return problems;
            }
            if (info.Kind != kind)
                problems.Add(new CatalogProblem(CatalogProblemKind.KindMismatch, "metric '" + p.Family + "' is a " + info.Kind + " in the catalog but is used as a " + kind));
            for (int i = 0; i < p.Labels.Length; i++)
                if (!info.AllowsLabel(p.Labels[i].Key))
                    problems.Add(new CatalogProblem(CatalogProblemKind.UnknownLabel, "metric '" + p.Family + "' uses label key '" + p.Labels[i].Key + "' which its catalog entry does not allow"));
            for (int i = 0; i < p.RejectedKeys.Length; i++)
                problems.Add(new CatalogProblem(CatalogProblemKind.UnknownLabel, "metric '" + p.Family + "' uses the identifier label key '" + p.RejectedKeys[i] + "' (one value per player or connection: never allowed)"));
            return problems;
        }

        private static string Shorten(string s) => s == null ? "(null)" : s.Length <= 80 ? s : s.Substring(0, 80) + "...";

        /// <summary>Problems in the catalog itself: bad or duplicate names, identifier label keys, a counter that is not <c>*_total</c>, a unit that contradicts the name's suffix, missing help or SLI. Empty = consistent.</summary>
        public IReadOnlyList<string> Validate()
        {
            var problems = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (MetricInfo m in all)
            {
                string n = m.Name ?? "(null)";
                if (!MetricNameParser.IsValidFamilyName(m.Name))
                {
                    problems.Add(n + ": not a valid metric name");
                    continue;
                }
                if (!seen.Add(m.Name))
                    problems.Add(n + ": listed twice");
                if (!m.Name.StartsWith("sm_", StringComparison.Ordinal))
                    problems.Add(n + ": metric names start with sm_");
                if (m.Kind == MetricKind.Counter && !m.Name.EndsWith("_total", StringComparison.Ordinal))
                    problems.Add(n + ": a counter's name ends in _total");
                if (m.Kind != MetricKind.Counter && m.Name.EndsWith("_total", StringComparison.Ordinal))
                    problems.Add(n + ": only counters end in _total");
                if (m.Name.EndsWith("_seconds", StringComparison.Ordinal) && m.Unit != "seconds")
                    problems.Add(n + ": the name says seconds");
                if (m.Name.EndsWith("_ms", StringComparison.Ordinal) && m.Unit != "ms")
                    problems.Add(n + ": the name says ms");
                if (m.Name.EndsWith("_bytes", StringComparison.Ordinal) && m.Unit != "bytes")
                    problems.Add(n + ": the name says bytes");
                if (m.Help.Length == 0)
                    problems.Add(n + ": no help text");
                if (m.Sli.Length == 0)
                    problems.Add(n + ": says nothing about the SLI it serves");
                if (m.Owner.Length == 0)
                    problems.Add(n + ": no owner");
                foreach (string key in m.LabelKeys)
                {
                    if (!MetricNameParser.IsValidLabelKey(key))
                        problems.Add(n + ": bad label key '" + key + "'");
                    else if (MetricNameParser.IsForbiddenLabelKey(key))
                        problems.Add(n + ": label key '" + key + "' names an identifier (one value per player): never allowed");
                    else if (m.Kind == MetricKind.Histogram && key == "le")
                        problems.Add(n + ": 'le' is the bucket label of a histogram");
                }
            }
            // a histogram "x" produces the sample names x_bucket, x_sum and x_count: no other entry may be called that (the text format would carry one sample name twice)
            foreach (MetricInfo h in all)
            {
                if (h.Kind != MetricKind.Histogram || h.Name == null)
                    continue;
                foreach (string suffix in new[] { "_bucket", "_sum", "_count" })
                    if (byName.ContainsKey(h.Name + suffix))
                        problems.Add(h.Name + suffix + ": collides with a series of the histogram " + h.Name);
            }
            return problems;
        }

        /// <summary>The catalog as a Markdown table (for the documentation: generated, so it cannot drift).</summary>
        public string ToMarkdown()
        {
            var sb = new StringBuilder();
            sb.Append("| Metric | Type | Labels | Unit | Status | Meaning | SLI |\n");
            sb.Append("|---|---|---|---|---|---|---|\n");
            foreach (MetricInfo m in all)
            {
                sb.Append("| `").Append(m.Name).Append("` | ").Append(m.Kind.ToString().ToLowerInvariant()).Append(" | ");
                sb.Append(m.LabelKeys.Count == 0 ? "-" : string.Join(", ", m.LabelKeys)).Append(" | ");
                sb.Append(m.Unit.Length == 0 ? "-" : m.Unit).Append(" | ");
                sb.Append(m.Planned ? "planned" : "emitted").Append(" | ");
                sb.Append(m.Help.Replace("|", "/")).Append(" | ");
                sb.Append(m.Sli.Replace("|", "/")).Append(" |\n");
            }
            return sb.ToString();
        }

        // ------------------------------------------------------------------------------------------------------------------------------------
        // The data. Names are exactly what the code passes to Counter/Gauge/Histogram (the source-scan test enforces it for every
        // entry that is not Planned). Planned entries are the metrics of design change CH47 and the operability review (F13, F20, F19).
        // ------------------------------------------------------------------------------------------------------------------------------------

        private static MetricInfo Ctr(string name, string owner, string sli, string help, params string[] labels) =>
            new MetricInfo(name, MetricKind.Counter, labels, "", help, sli, owner, false);

        private static MetricInfo Gge(string name, string owner, string sli, string help, params string[] labels) =>
            new MetricInfo(name, MetricKind.Gauge, labels, UnitOf(name), help, sli, owner, false);

        private static MetricInfo Hst(string name, string owner, string sli, string help, params string[] labels) =>
            new MetricInfo(name, MetricKind.Histogram, labels, UnitOf(name), help, sli, owner, false);

        private static MetricInfo PlannedCounter(string name, string owner, string sli, string help, params string[] labels) =>
            new MetricInfo(name, MetricKind.Counter, labels, "", help, sli, owner, true);

        private static MetricInfo PlannedGauge(string name, string owner, string sli, string help, params string[] labels) =>
            new MetricInfo(name, MetricKind.Gauge, labels, UnitOf(name), help, sli, owner, true);

        private static MetricInfo PlannedHist(string name, string owner, string sli, string help, params string[] labels) =>
            new MetricInfo(name, MetricKind.Histogram, labels, UnitOf(name), help, sli, owner, true);

        private static string UnitOf(string name)
        {
            if (name.EndsWith("_seconds", StringComparison.Ordinal))
                return "seconds";
            if (name.EndsWith("_ms", StringComparison.Ordinal))
                return "ms";
            if (name.EndsWith("_bytes", StringComparison.Ordinal))
                return "bytes";
            if (name.EndsWith("_ratio", StringComparison.Ordinal))
                return "ratio";
            return "";
        }

        private static List<MetricInfo> DefaultEntries()
        {
            const string Rpc = "Security/RpcGuard";
            const string Guard = "Security/ConnectionGuard";
            const string Acct = "Accounts/AccountSessionHandler";
            const string Gate = "Accounts/LocalAccountGateway";
            const string Tele = "Telemetry/MetricsRegistry";
            const string Proc = "Telemetry/ProcessSampler";
            const string Frame = "Telemetry/FrameStats";
            const string Http = "Telemetry/LoopbackStatusServer";
            const string Health = "Telemetry/HealthModel";
            const string Slo = "Telemetry/SloMonitor";
            const string Db = "Persistence/DatabaseService";
            const string Hub = "Cluster/Hub";
            const string Node = "Cluster/NodeAgent";
            const string Anti = "AntiCheat";
            const string Cap = "Capacity/CapacityMetrics";

            return new List<MetricInfo>
            {
                // ---- Security: remote-call guard ----
                Ctr("sm_rpc_kicks_total", Rpc, "abuse: kicks per hour per node (the false-positive estimate before enforcement)", "Connections kicked for abusing remote calls"),
                Ctr("sm_rpc_not_logged_in_total", Rpc, "abuse: traffic from connections that never logged in", "Remote calls from connections that had not logged in"),
                Ctr("sm_payload_budget_refused_total", "Runtime/NetPayloadBudget", "abuse: server replies dropped by the per-connection output budget (Enforce)", "Server replies dropped by the per-connection output budget"),
                Ctr("sm_payload_budget_would_refuse_total", "Runtime/NetPayloadBudget", "abuse: server replies over the output budget that Enforce would drop (report-only: the false-positive estimate)", "Server replies over the output budget that Enforce would drop (report-only)"),
                Ctr("sm_rpc_dropped_total", Rpc, "abuse: which remote calls hit their rate budget (calibrate budgets from this)", "Remote calls dropped by the guard", "rpc"),

                // ---- Security: connection guard ----
                Ctr("sm_guard_rejected_total", Guard, "admission: connections refused, by reason", "Connections refused by the connection guard", "reason"),
                Ctr("sm_guard_deadline_total", Guard, "admission: connections that missed a pre-login deadline (slow-connection attacks)", "Connections that missed a deadline", "reason"),
                Ctr("sm_guard_frames_dropped_total", Guard, "abuse: frames dropped by a limit, by reason", "Frames dropped by a limit", "reason"),
                Ctr("sm_guard_kicks_total", Guard, "abuse: connections kicked", "Connections kicked for abuse"),
                Ctr("sm_guard_bans_total", Guard, "abuse: addresses banned", "Addresses banned for abuse"),
                Ctr("sm_guard_evicted_total", Guard, "admission: unproven connections evicted to make room (a flood in progress)", "Unproven connections evicted to make room for a newcomer"),
                Ctr("sm_guard_unknown_address_total", Guard, "admission: connections whose address could not be read (a bug or a hiding proxy)", "Connections whose address could not be read (they share one limited pool: a bug or a hiding proxy)"),
                Ctr("sm_guard_loopback_claim_total", Guard, "admission: non-local connections that read as loopback (a local reverse proxy hides every client: they share one pooled limit)", "Non-local connections whose address reads as loopback (every client behind a local reverse proxy looks like this: they share one pooled limit)"),
                Gge("sm_guard_connections", Guard, "admission: connections the guard tracks", "Connections the guard tracks"),
                Gge("sm_guard_preauth_connections", Guard, "admission: connections that have not logged in yet", "Connections that have not logged in yet"),

                // ---- Accounts ----
                Ctr("sm_account_channel_failures_total", Acct, "security: secure frames that failed to open (tampering, wrong keys)", "Secure frames that failed to open"),
                Ctr("sm_account_handshake_busy_total", Acct, "login_availability: handshakes refused because the server was busy", "Handshakes refused because the server was busy"),
                Ctr("sm_account_handshake_failures_total", Acct, "security: secure hellos that were refused", "Secure hellos that were refused"),
                Ctr("sm_account_amplification_blocked_total", Acct, "security: replies withheld because they were larger than the request", "Replies that were withheld because they were larger than the request"),
                Ctr("sm_account_hello_total", Acct, "login_availability: hellos by what became of them", "Hellos by what became of them", "result"),
                Ctr("sm_account_busy_total", Acct, "login_availability: requests answered 'busy' because the work queue was full", "Requests answered with 'busy' because the work queue was full", "op"),
                Ctr("sm_account_login_failures_total", Acct, "login_availability: logins and registrations that failed", "Logins and registrations that failed"),
                Ctr("sm_account_logins_total", Acct, "login_availability: successful logins and registrations", "Successful logins and registrations"),
                Ctr("sm_account_redeem_failures_total", Acct, "security: redirect secrets that were refused", "Redirect secrets that were refused"),
                Ctr("sm_account_violations_total", Acct, "abuse: invalid or unexpected account messages, by reason", "Invalid or unexpected account messages", "reason"),
                Ctr("sm_account_registration_refused_total", Acct, "abuse: registrations refused, by reason (address, network, ceiling, invite, taken, busy...): calibrate the registration limits from this", "Registrations that were refused, by reason", "reason"),
                Ctr("sm_account_build_refused_total", Acct, "login_availability: logins refused because the game build is not one the server accepts (players still on an old game after an update show here)", "Logins refused because the game build is not one the server accepts"),
                Ctr("sm_account_budget_refused_total", "Accounts/AccountSessions", "abuse: requests refused by a per-account budget (enter, create, delete): calibrate the budgets from this", "Requests refused by a per-account budget", "op"),
                Ctr("sm_account_sessions_ended_total", "Accounts/AccountSessions", "abuse: sessions the server ended on purpose (a newer login, a password change)", "Sessions the server ended on purpose", "reason"),
                Gge("sm_account_sessions", "Accounts/AccountSessions", "login_availability: authenticated account sessions", "Authenticated account sessions"),
                Ctr("sm_account_resumes_total", "Accounts/AccountService", "login_availability: resume-token logins by result (ok, need_password, wait): a mass reconnect after a hub restart shows here", "Resume-token logins, by result", "result"),
                Ctr("sm_account_resume_replays_total", "Accounts/AccountService", "security: a resume token that was already replaced was presented again (a copy exists); that device's tokens were revoked and the account's live sessions ended: theft evidence", "Resume tokens presented again after they were replaced (a copy exists): that device's tokens were revoked and the account's live sessions ended"),
                Ctr("sm_account_rate_limited_total", "Accounts/LoginThrottle", "abuse: an account entered the state of a distributed guess (strangers get one attempt per interval): an operator alert, its owner on a new device may be held out by a fast poller", "Accounts that entered the rate-limited state of a distributed guess"),
                Ctr("sm_account_tokens_issued_total", "Accounts/AccountService", "abuse: resume tokens issued to remembered logins", "Resume tokens issued to remembered logins"),
                Ctr("sm_account_logout_revocations_dropped_total", "Accounts/AccountSessionHandler", "abuse: logout token revocations dropped because every work queue was full (the token lives until it expires): the account work queues are saturated", "Logout token revocations dropped because every queue was full (the token lives until it expires)"),
                Ctr("sm_account_spray_penalties_total", "Accounts/LoginThrottle", "abuse: source addresses penalised for failing with many distinct accounts (password spraying): calibrate the limit from this", "Source addresses penalised for failing with many distinct accounts"),
                Gge("sm_defense_level", Gate, "admission: the defence level (0 normal, 1 elevated, 2 under attack)", "The server's defence level: 0 normal, 1 elevated, 2 under attack"),
                Ctr("sm_gateway_frames_dropped_total", Gate, "admission: frames refused before any work was done on them", "Frames refused by the gateway before any work was done on them", "reason"),
                Ctr("sm_gateway_evicted_total", Gate, "admission: unproven connections disconnected to make room", "Unproven connections disconnected to make room for a newcomer"),
                Ctr("sm_gateway_relay_errors_total", Gate, "reliability: times the relay (the subscriber of the gateway's events) threw: a bug in the game server's login relay", "Times the relay (the code that subscribed to the gateway's events) threw"),

                // ---- Telemetry itself ----
                Ctr("sm_metric_name_rejected_total", Tele, "telemetry: metric names refused (malformed, type clash, family limit): a bug in a caller", "Metric names refused: malformed, a type clash, or past the family limit"),
                Ctr("sm_metric_label_rejected_total", Tele, "telemetry: labels dropped for naming an identifier (account, ip, character...): a bug in a caller", "Labels dropped because their key names an identifier (account, ip, character, ...)"),
                Ctr("sm_metric_series_overflow_total", Tele, "telemetry: label combinations folded into an overflow series (unbounded label values): a bug or an attack", "Label combinations folded into the overflow series because a family hit its series limit"),
                Ctr("sm_metric_family_overflow_total", Tele, "telemetry: metric names refused because the registry is full", "Metric names refused because the registry hit its family limit"),
                Ctr("sm_metric_invalid_value_total", Tele, "telemetry: NaN, infinite or negative-increment values ignored", "NaN, infinite or negative-increment values ignored by a metric"),
                Gge("sm_metric_families", Tele, "telemetry: metric families in the registry (cardinality watch)", "Metric families in the registry"),
                Gge("sm_metric_series", Tele, "telemetry: series in the registry (cardinality watch)", "Series (label combinations) in the registry"),
                Ctr("sm_metric_catalog_violation_total", "Telemetry/CatalogCheckedMetrics", "telemetry: names or labels that are not in the catalog (development builds)", "Metric names, types or labels that are not in the MetricCatalog", "kind"),
                Ctr("sm_status_requests_total", Http, "telemetry: requests to the status endpoint, by result", "Requests to the loopback status endpoint", "result"),
                Gge("sm_status_active_connections", Http, "telemetry: connections the status endpoint is serving now", "Connections the status endpoint is serving now"),
                Gge("sm_ready", Health, "readiness: 1 when every readiness check passes", "1 when every readiness check passes, 0 otherwise"),
                Gge("sm_health_check_ok", Health, "readiness: one readiness check (1 ok, 0 failing)", "1 when this readiness check passes, 0 when it fails", "check"),
                Gge("sm_slo_target_ok", Slo, "slo: 1 when an SLO target holds, 0 when it is violated", "1 when this SLO target holds, 0 when it is violated", "target"),
                Gge("sm_slo_targets_failing", Slo, "slo: how many SLO targets are violated", "How many SLO targets are violated"),
                Gge("sm_slo_target_no_data", Slo, "slo: 1 when nothing measures an SLO target (its ok value then means unknown)", "1 when nothing measures this SLO target (its ok value then means unknown), 0 when it has data", "target"),
                Gge("sm_slo_targets_no_data", Slo, "slo: how many SLO targets have no data (planned metrics, or a metric that stopped)", "How many SLO targets have no data (nothing measures them: planned metrics, or a metric that stopped)"),

                // ---- the process and the main thread ----
                Ctr("sm_process_cpu_seconds_total", Proc, "process: CPU time used by the process", "CPU time used by the process"),
                Gge("sm_process_cpu_ratio", Proc, "process: CPU use since the last sample (1 = one core fully busy)", "CPU time used since the last sample divided by elapsed time (1 = one core)"),
                Gge("sm_process_working_set_bytes", Proc, "process: resident memory", "Working set of the process"),
                Gge("sm_process_gc_heap_bytes", Proc, "process: managed heap size", "Managed heap size"),
                Ctr("sm_process_gc_collections_total", Proc, "process: garbage collections by generation", "Garbage collections by generation", "gen"),
                Gge("sm_process_threads", Proc, "process: threads in the process", "Threads in the process"),
                Gge("sm_process_uptime_seconds", Proc, "process: seconds since the sampler started (restart detection)", "Seconds since the sampler started"),
                Ctr("sm_process_sampler_errors_total", Proc, "process: samples that failed (the platform does not give the number)", "Process samples that failed"),
                Hst("sm_frame_time_ms", Frame, "main_thread: frame time", "Frame time of the main thread"),
                Gge("sm_frame_time_p50_ms", Frame, "main_thread: median frame time over the recent window", "Median frame time over the recent window"),
                Gge("sm_frame_time_p99_ms", Frame, "main_thread: p99 frame time over the recent window (compare with the tick budget)", "99th percentile frame time over the recent window"),
                Hst("sm_main_thread_blocked_ms", Frame, "main_thread: how long operations blocked the main thread (only those over the stall threshold)", "Duration of main-thread operations over the stall threshold"),
                Ctr("sm_main_thread_stalls_total", Frame, "main_thread: operations that blocked the main thread, by operation", "Main-thread operations over the stall threshold", "op"),

                // ---- Anti-cheat (Shadow mode first: what Enforce WOULD do is the false-positive estimate) ----
                Ctr("sm_anticheat_events_total", Anti, "abuse: events handed to each detector", "Events handed to a detector", "detector"),
                Ctr("sm_anticheat_findings_total", Anti, "abuse: findings each detector raised", "Findings a detector raised", "detector"),
                Ctr("sm_anticheat_actions_total", Anti, "abuse: automatic decisions (mode shadow: what Enforce WOULD have done; mode enforce: what was done)", "Automatic decisions by detector, action and mode", "action", "detector", "mode"),
                Ctr("sm_anticheat_downgraded_total", Anti, "abuse: actions the policy turned into a lesser one, by reason", "Actions the policy turned into a lesser one", "reason"),
                Ctr("sm_anticheat_enforcement_errors_total", Anti, "abuse: enforcement calls that threw, by action", "Enforcement calls that threw", "action"),
                Ctr("sm_anticheat_version_skew_total", Anti, "abuse: invalid requests not counted because the client had another protocol or content version", "Invalid requests not counted because the client was of another protocol or content version"),
                Ctr("sm_anticheat_breaker_trips_total", Anti, "abuse: times the circuit breaker tripped (page: automatic actions became flags)", "Times the anti-cheat circuit breaker tripped"),
                Ctr("sm_anticheat_node_trips_total", Anti, "abuse: times a node exceeded its cap of automatic bans (page)", "Times a node exceeded its cap of automatic bans"),
                Ctr("sm_anticheat_evidence_written_total", Anti, "abuse: evidence lines written", "Evidence lines handed to the sink"),
                Ctr("sm_anticheat_evidence_dropped_total", Anti, "abuse: evidence lines dropped by the write-rate limit", "Evidence lines dropped by the write-rate limit"),
                Ctr("sm_anticheat_state_evictions_total", Anti, "abuse: subjects a detector's state table forgot to stay within its size (a detector is blind to those players): non-zero means MaxSubjects is below the population", "Subjects a state table forgot to stay within its size: its detector loses that player's history (size MaxSubjects for the population)", "table"),
                Ctr("sm_anticheat_internal_errors_total", Anti, "abuse: reports that failed inside the engine (a bug)", "Reports that failed inside the anti-cheat engine"),
                Gge("sm_anticheat_mode", Anti, "abuse: the anti-cheat mode (0 off, 1 shadow, 2 enforce)", "0 off, 1 shadow, 2 enforce"),
                Gge("sm_anticheat_subjects", Anti, "abuse: subjects the ledger remembers (memory watch)", "Subjects the ledger currently remembers"),
                Gge("sm_anticheat_breaker_open", Anti, "abuse: 1 while the circuit breaker is open", "1 while the circuit breaker is open"),
                Gge("sm_anticheat_nodes_tripped", Anti, "abuse: nodes downgraded to flags after exceeding their ban cap", "Nodes currently downgraded to flags after exceeding their ban cap"),
                Ctr("sm_anticheat_node_events_dropped_total", Anti, "abuse: node reports the hub refused, by reason", "Node reports refused by the hub aggregator", "reason"),

                // ---- planned: login, hashing, handshakes ----
                PlannedCounter("sm_login_total", Acct, "login_availability: logins by result (ok, bad_credentials, throttled, busy, error)", "Login attempts by result", "result"),
                PlannedHist("sm_login_seconds", Acct, "login_latency: time from login request to result", "Time from a login request to its result"),
                PlannedHist("sm_hash_queue_wait_seconds", Acct, "login_latency: time a password hash waited for a worker (the auth plane's saturation)", "Time a password hash waited in the queue"),
                PlannedCounter("sm_hash_rejected_total", Acct, "hash_queue: hashes rejected because the queue was full (the auth plane is saturated)", "Password hashes rejected because the queue was full"),
                PlannedCounter("sm_handshake_total", Acct, "login_availability: secure handshakes by result", "Secure handshakes by result", "result"),
                PlannedGauge("sm_sessions", Acct, "capacity: sessions by state", "Sessions by state", "state"),

                // ---- planned: database ----
                PlannedCounter("sm_db_requests_total", Db, "db_latency: database requests by operation and result", "Database requests by operation and result", "op", "result"),
                PlannedHist("sm_db_op_seconds", Db, "db_latency: database operation latency", "Latency of a database operation", "op"),
                PlannedHist("sm_db_queue_wait_seconds", Db, "db_latency: time a request waited in the database queue, by priority class", "Time a request waited in the database queue", "class"),
                PlannedGauge("sm_db_up", Db, "db_availability: 1 when the database answers", "1 when the database answers, 0 when it does not"),
                PlannedCounter("sm_fenced_writes_total", Db, "data_safety: writes refused because the writer was fenced (a zombie or split brain: must be zero)", "Writes refused because the writer's epoch, incarnation or generation was stale"),
                PlannedCounter("sm_conflicts_total", Db, "data_safety: version conflicts on save", "Saves refused because the version had moved"),
                PlannedCounter("sm_unknown_outcome_total", Db, "data_safety: requests whose outcome is unknown (timeout after send)", "Requests whose outcome is unknown"),
                PlannedGauge("sm_save_queue_depth", Db, "save_freshness: characters waiting to be saved", "Characters waiting to be saved"),
                PlannedGauge("sm_save_oldest_pending_seconds", Db, "save_freshness: age of the oldest unsaved change (the data-loss window)", "Age of the oldest change that is not saved yet"),

                // ---- planned: hand-off, nodes, hub ----
                PlannedCounter("sm_transfer_total", Hub, "handoff_success: character transfers by result", "Character transfers between hosts by result", "result"),
                PlannedHist("sm_transfer_seconds", Hub, "handoff_latency: time of a transfer", "Time a transfer took"),
                PlannedGauge("sm_nodes", Hub, "availability: nodes by state and role", "Nodes by state and role", "state", "role"),
                PlannedGauge("sm_node_heartbeat_age_seconds", Hub, "availability: seconds since a node's last heartbeat", "Seconds since a node's last heartbeat", "node"),
                PlannedGauge("sm_node_tick_p99_ms", Node, "main_thread: node tick time p99", "99th percentile of the node's tick time"),
                PlannedGauge("sm_node_players", Node, "capacity: players on this node", "Players on this node"),
                PlannedGauge("sm_node_runs", Node, "capacity: dungeon runs on this node", "Dungeon runs on this node"),
                PlannedHist("sm_alloc_wait_seconds", Hub, "capacity: time a run waited for a free host", "Time a run allocation waited"),
                PlannedHist("sm_spawn_seconds", Hub, "capacity: time to start a run", "Time to start a run"),
                PlannedCounter("sm_node_restarts_total", Hub, "availability: node restarts", "Node restarts"),
                Ctr("sm_hub_node_rejected_total", Hub, "security: node connections refused, by reason (a fixed set, see ClusterReasons)", "Node connections the hub refused", "reason"),
                Ctr("sm_hub_link_closed_total", Hub, "availability: why authenticated node links ended, by reason (a fixed set, see ClusterReasons)", "Authenticated node links that ended", "reason"),
                // the node side of the link (Networking/Core/Cluster/Node, CLUSTER_SPEC section M): emitted by every game-server node
                Gge("sm_node_hub_link_up", Node, "availability: 1 while this node's link to the hub is established (0 = the node is degraded: it keeps its players but cannot renew)", "1 while the node's link to the hub is established"),
                Ctr("sm_node_link_failures_total", Node, "availability: failed attempts to connect to the hub, by reason (a fixed set)", "Failed attempts to connect to the hub", "reason"),
                Ctr("sm_node_fenced_total", Node, "data_safety: times the hub fenced or revoked this node (page: players were frozen and the process exits)", "Times the hub fenced or revoked this node"),
                Gge("sm_node_frozen_players", Node, "data_safety: players frozen because their lease was not confirmed within T_freeze (non-zero = the hub is unreachable or slow)", "Players the node has frozen because their lease was not confirmed within T_freeze"),
                Ctr("sm_node_corruption_total", Node, "data_safety: versions no write of this node explains while its lease is held (two writers: page)", "Versions no write of this node explains while its lease is held"),
                Ctr("sm_node_events_dropped_total", Node, "abuse: hub messages the node dropped because its event queue was full, by kind (client or control)", "Hub messages dropped because the event queue was full", "kind"),
                Ctr("sm_node_gateway_dropped_total", Node, "abuse: client-plane messages the node's relay dropped (unknown or closed client, over a budget, too long), by reason", "Client-plane messages the node's relay dropped", "reason"),
                Ctr("sm_node_rpc_total", Node, "db_latency: this node's requests to the hub by operation and result (a database status, or why it did not run)", "Requests of this node to the hub, by operation and result", "op", "result"),
                Hst("sm_node_rpc_seconds", Node, "db_latency: time of a node request to the hub, from the call to its end", "Time of a node request to the hub", "op"),
                Ctr("sm_node_resolve_total", Node, "data_safety: what the hub said about requests the node had to ask about (a hub that restarts shows as unknown)", "What the hub said about requests the node asked about, by verdict", "result"),
                Ctr("sm_node_reconcile_total", Node, "data_safety: reconcile reads after a hub forgot a write, by verdict (corruption = two writers: page)", "Reconcile reads after a hub that forgot a write, by verdict", "result"),
                Ctr("sm_node_rpc_orphans_total", Node, "data_safety: requests whose caller gave up and that were forgotten unresolved (the session layer reconciles by reading)", "Requests whose caller gave up, by how they ended", "result"),
                Ctr("sm_node_rpc_unexpected_total", Node, "security: answers that contradicted or did not match a request (a broken or hostile hub), by kind", "Answers that contradicted or did not match a request", "kind"),
                // the hub core (Tools~/Hub/Src/Core, CLUSTER_SPEC section M): emitted by the hub process, which the source scan of Networking/Core does not see, hence "planned" here
                PlannedGauge("sm_hub_nodes", Hub, "availability: nodes by liveness state (live, suspect, dead)", "Nodes the hub knows, by liveness state", "state"),
                PlannedCounter("sm_hub_rpc_total", Db, "db_latency: node requests by operation and result (a database status, or why it did not run)", "Node requests by operation and result", "op", "result"),
                PlannedHist("sm_hub_rpc_seconds", Db, "db_latency: time from a node request's arrival to its answer", "Time from a node request's arrival to its answer", "op"),
                PlannedGauge("sm_hub_rpc_queue_depth", Db, "db_latency: node requests waiting for a worker", "Node requests waiting for a worker"),
                PlannedGauge("sm_hub_dedupe_entries", Db, "data_safety: results the hub remembers for exactly-once answers (memory watch)", "Results the hub remembers for exactly-once answers"),
                PlannedCounter("sm_hub_expired_total", Db, "db_latency: requests dropped because their deadline passed before they could start", "Requests dropped because their deadline passed before they could start"),
                PlannedGauge("sm_hub_grants_outstanding", Hub, "capacity: grants made and not yet used, revoked or expired", "Enter grants outstanding"),
                PlannedCounter("sm_hub_takeovers_total", Hub, "availability: takeovers of a character held by another node, by result", "Takeovers by result", "result"),
                PlannedCounter("sm_hub_redirects_total", Hub, "handoff_success: redirects by result", "Redirects by result", "result"),
                PlannedGauge("sm_hub_runs", Hub, "capacity: dungeon runs by state", "Dungeon runs by state", "state"),
                PlannedGauge("sm_hub_db_breaker_open", Db, "db_availability: 1 while the hub's database circuit breaker is open", "1 while the hub's database circuit breaker is open"),
                PlannedGauge("sm_hub_frozen_nodes", Hub, "data_safety: nodes the hub froze after policy or conservation strikes (page)", "Nodes the hub froze (their saves are refused)"),
                PlannedCounter("sm_hub_alarms_total", Hub, "security: things a person should look at (a frozen node, a node speaking for what it does not own...), by kind", "Hub alarms by kind", "kind"),
                PlannedCounter("sm_hub_client_refused_total", Hub, "abuse: client-plane messages refused by a per-link bound, by reason", "Client-plane messages the hub refused", "reason"),
                PlannedCounter("sm_hub_audit_dropped_total", Hub, "abuse: node reports not stored because the node spent its per-second budget", "Node reports not stored (budget spent)"),
                PlannedCounter("sm_security_events_total", "Security", "security: security events by kind (bad_node_proof, tampered_frame, banned, lockout, redeem_refused, grant_refused, rpc_throttled)", "Security events by kind", "kind"),

                // ---- planned: capacity, abuse, load test ----
                Gge("sm_capacity_limit", Cap, "capacity: the effective limit per dimension (label dim: players_node, runs_node or queue_node)", "The effective capacity limit of a dimension", "dim"),
                Gge("sm_capacity_validated", Cap, "capacity: 1 when a dimension's limit comes from a validated load report", "1 when the dimension's limit is backed by a validated load report, 0 when it is a placeholder", "dim"),
                Gge("sm_capacity_configured", Cap, "capacity: what the operator configured for a dimension, before the governor clamps it", "The capacity the operator configured for a dimension (before the governor)", "dim"),
                Gge("sm_capacity_file_state", Cap, "capacity: 1 on the state of capacity.json (absent, loaded or refused)", "1 on the current state of the capacity file (absent, loaded or refused)", "state"),
                PlannedCounter("sm_admission_rejected_total", Hub, "capacity: admissions refused because of a limit", "Admissions refused because of a capacity limit", "dim"),
                PlannedCounter("sm_rpc_throttled_total", Rpc, "abuse: what the guard WOULD drop in observe mode", "Remote calls that exceeded their budget", "rpc"),
                PlannedGauge("sm_loadtest", "LoadTest", "safety: 1 while load-test relaxations are active", "1 while load-test relaxations are active"),
            };
        }
    }
}
