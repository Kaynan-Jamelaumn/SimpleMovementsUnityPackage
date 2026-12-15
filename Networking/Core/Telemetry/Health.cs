using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using GameNet.Diagnostics;

namespace GameNet.Telemetry
{
    /// <summary>The answer of one readiness check: ok, or not ok with a short REASON CODE (lower-case letters, digits and underscores, up to 40: "no_connection", "key_missing"). Free text is not accepted: see <see cref="HealthModel.SafeCode"/>.</summary>
    public sealed class HealthCheckResult
    {
        public static readonly HealthCheckResult Healthy = new HealthCheckResult(true, "");

        public bool Ok { get; }
        public string Reason { get; }

        private HealthCheckResult(bool ok, string reason)
        {
            Ok = ok;
            Reason = reason;
        }

        /// <summary>Not ok. <paramref name="reason"/> must already be a reason code; anything else (a sentence, an address, a name) is replaced by "unspecified" so that a status page can never leak what a check knew.</summary>
        public static HealthCheckResult Fail(string reason = "failing") => new HealthCheckResult(false, HealthModel.SafeCode(reason));

        public static HealthCheckResult From(bool ok, string reason = null) => ok ? Healthy : Fail(reason ?? "failing");
    }

    /// <summary>One check in a <see cref="ReadinessReport"/>.</summary>
    public sealed class CheckReport
    {
        public string Name { get; }
        public bool Ok { get; }
        public string Reason { get; }

        internal CheckReport(string name, bool ok, string reason)
        {
            Name = name;
            Ok = ok;
            Reason = reason;
        }
    }

    /// <summary>Readiness at one moment: ready when no check fails and the server is not draining.</summary>
    public sealed class ReadinessReport
    {
        public bool Ready { get; }
        public bool Draining { get; }
        public IReadOnlyList<CheckReport> Checks { get; }
        public long AtMs { get; }
        internal int Version { get; }

        internal ReadinessReport(bool ready, bool draining, IReadOnlyList<CheckReport> checks, long atMs, int version)
        {
            Ready = ready;
            Draining = draining;
            Checks = checks;
            AtMs = atMs;
            Version = version;
        }

        /// <summary>The names of the failing checks, comma separated (empty when none): safe to print.</summary>
        public string FailingNames
        {
            get
            {
                var parts = new List<string>();
                if (Draining)
                    parts.Add("draining");
                foreach (CheckReport c in Checks)
                    if (!c.Ok)
                        parts.Add(c.Name);
                return string.Join(",", parts);
            }
        }
    }

    /// <summary>
    /// Liveness and readiness, which are different questions and must stay different: an orchestrator may RESTART a process that is not LIVE, and may only stop sending traffic to one that is not READY
    /// (a probe that restarts on readiness takes the whole world down whenever the database blips).
    /// <para>LIVENESS: the process is alive. It is true as long as the sampler thread keeps calling <see cref="Beat"/> (or until the first beat: no sampler, nothing to judge by); it turns false only when the beat is older than
    /// <c>livenessStaleMs</c> (default 30 s): every thread of the process starved or hung.</para>
    /// <para>READINESS: a list of NAMED checks ("server_key_loaded", "database_reachable", "hub_linked"...), pushed with <see cref="SetCheck"/> or pulled with <see cref="AddCheck"/>; any failing check, or <see cref="SetDraining"/>,
    /// means not ready. Pull checks must be quick and non-blocking (read a cached state, do not open a connection): they run at most every <c>minEvalIntervalMs</c> (default 250 ms) however many probes arrive, an exception in one is a
    /// failing check, and a probe that arrives while another thread is evaluating gets the previous answer (never one older than a few seconds).</para>
    /// <para>A STUCK CHECK cannot stall anything: the pull checks run on a pool thread, one evaluation at a time, and every caller waits for at most <c>evalDeadlineMs</c> (default 2 s) for it. A check that is still running then (a database call
    /// that hangs) makes the model NOT READY with the failing check named and the reason code <c>check_stuck</c>; it never freezes the answer at "ready", and no caller (an HTTP probe thread, the sampler) blocks for longer than the deadline.
    /// Liveness does not depend on any of this: the sampler beats BEFORE it runs readiness or any tick handler, and time spent waiting for those (bounded in real time) does not count against the heartbeat.</para>
    /// Check names and reason codes are restricted to <c>[a-z][a-z0-9_]{0,39}</c>: nothing a check says can carry a name, an address or a secret into a status page. Thread-safe.
    /// </summary>
    public sealed class HealthModel
    {
        public const int MaxChecks = 32;

        /// <summary>How long a caller waits for a readiness evaluation before it reports the stuck check (milliseconds).</summary>
        public const long DefaultEvalDeadlineMs = 2_000;

        private readonly Func<long> clockMs;
        private readonly long livenessStaleMs;
        private readonly long minEvalIntervalMs;
        private readonly long evalDeadlineMs;
        private readonly long maxReportAgeMs;
        private readonly object gate = new object();
        private readonly object evalGate = new object();
        private Evaluation inflight; // guarded by evalGate: the evaluation that is running now (at most one)
        private int callbackPhase;
        private readonly SortedDictionary<string, Func<HealthCheckResult>> checks = new SortedDictionary<string, Func<HealthCheckResult>>(StringComparer.Ordinal);
        private readonly Dictionary<string, HealthCheckResult> pushed = new Dictionary<string, HealthCheckResult>(StringComparer.Ordinal);
        private long lastBeatMs;
        private bool beating;
        private bool draining;
        private int version;
        private volatile ReadinessReport last;

        public HealthModel(Func<long> clockMs = null, long livenessStaleMs = 30_000, long minEvalIntervalMs = 250, long evalDeadlineMs = DefaultEvalDeadlineMs)
        {
            this.clockMs = clockMs ?? StopwatchClock.NowMs;
            this.livenessStaleMs = Math.Max(1, livenessStaleMs);
            this.minEvalIntervalMs = Math.Max(0, minEvalIntervalMs);
            this.evalDeadlineMs = Math.Min(60_000, Math.Max(1, evalDeadlineMs));
            maxReportAgeMs = Math.Max(2 * this.evalDeadlineMs, 4 * this.minEvalIntervalMs);
        }

        /// <summary>True when <paramref name="text"/> is a code this module accepts as a check name or a reason: <c>[a-z][a-z0-9_]{0,39}</c>.</summary>
        public static bool IsCode(string text)
        {
            if (string.IsNullOrEmpty(text) || text.Length > 40)
                return false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                bool ok = (c >= 'a' && c <= 'z') || (i > 0 && ((c >= '0' && c <= '9') || c == '_'));
                if (!ok)
                    return false;
            }
            return true;
        }

        /// <summary>The text itself when it is a code, else "unspecified".</summary>
        public static string SafeCode(string text) => IsCode(text) ? text : "unspecified";

        // ---- liveness ----

        /// <summary>Called by the sampler thread on every tick: the process is running and its threads are scheduled.</summary>
        public void Beat()
        {
            long now = clockMs();
            lock (gate)
            {
                lastBeatMs = now;
                beating = true;
            }
        }

        /// <summary>The sampler stopped on purpose: stop judging liveness by its heartbeat.</summary>
        public void BeatsStopped()
        {
            lock (gate)
                beating = false;
        }

        /// <summary>
        /// The sampler is about to wait for readiness checks and tick handlers (user code, each bounded by a deadline in REAL time): while it waits, the heartbeat is not judged. Beat first, then Enter; Exit beats again.
        /// A thread that hangs anywhere else (the probe, the arithmetic of a sample) is still caught by the stale limit.
        /// </summary>
        internal void EnterCallbackPhase() => Interlocked.Increment(ref callbackPhase);

        internal void ExitCallbackPhase()
        {
            Interlocked.Decrement(ref callbackPhase);
            Beat();
        }

        public bool IsAlive
        {
            get
            {
                long now = clockMs();
                if (Volatile.Read(ref callbackPhase) > 0)
                    return true;
                lock (gate)
                    return !beating || now - lastBeatMs <= livenessStaleMs;
            }
        }

        // ---- readiness ----

        /// <summary>Sets a check to a state somebody else decided ("server_key_loaded" once the key is read). Replaces a check of the same name.</summary>
        public void SetCheck(string name, bool ok, string reason = null)
        {
            RequireName(name);
            lock (gate)
            {
                EnsureRoom(name);
                checks.Remove(name);
                pushed[name] = HealthCheckResult.From(ok, reason);
                version++;
            }
        }

        /// <summary>Adds a check that is asked every time readiness is evaluated (see the class remarks: quick, non-blocking, cached state only). Replaces a check of the same name.</summary>
        public void AddCheck(string name, Func<HealthCheckResult> check)
        {
            RequireName(name);
            if (check == null)
                throw new ArgumentNullException(nameof(check));
            lock (gate)
            {
                EnsureRoom(name);
                pushed.Remove(name);
                checks[name] = check;
                version++;
            }
        }

        public void RemoveCheck(string name)
        {
            lock (gate)
            {
                bool removed = checks.Remove(name ?? "");
                removed |= pushed.Remove(name ?? "");
                if (removed)
                    version++;
            }
        }

        /// <summary>While draining (maintenance, shutdown) the server is not ready but still alive.</summary>
        public void SetDraining(bool value)
        {
            lock (gate)
            {
                if (draining != value)
                {
                    draining = value;
                    version++;
                }
            }
        }

        private static void RequireName(string name)
        {
            if (!IsCode(name))
                throw new ArgumentException("A check name is lower-case letters, digits and underscores, starting with a letter, up to 40 characters.", nameof(name));
        }

        private void EnsureRoom(string name)
        {
            if (!checks.ContainsKey(name) && !pushed.ContainsKey(name) && checks.Count + pushed.Count >= MaxChecks)
                throw new InvalidOperationException("At most " + MaxChecks.ToString(CultureInfo.InvariantCulture) + " readiness checks.");
        }

        /// <summary>One evaluation of the pull checks: started by one caller, awaited by the others, and abandoned (never killed) when a check hangs.</summary>
        private sealed class Evaluation
        {
            public readonly long StartedMs;
            public readonly int Version;
            public readonly ManualResetEventSlim Done = new ManualResetEventSlim(false);
            public volatile ReadinessReport Result;
            public volatile string RunningCheck;

            public Evaluation(long startedMs, int version)
            {
                StartedMs = startedMs;
                Version = version;
            }
        }

        /// <summary>
        /// Evaluates the checks (or returns the answer evaluated less than <c>minEvalIntervalMs</c> ago and not invalidated since). Never blocks for longer than the evaluation deadline: a check that is still running then is reported as
        /// failing with the reason <c>check_stuck</c> (the model is NOT ready), and a caller that finds an evaluation in progress gets the previous answer only while it is younger than a few seconds.
        /// </summary>
        public ReadinessReport Readiness()
        {
            long now = clockMs();
            ReadinessReport cached = last;
            int currentVersion;
            lock (gate)
                currentVersion = version;
            if (cached != null && cached.Version == currentVersion && now - cached.AtMs < minEvalIntervalMs && now >= cached.AtMs)
                return cached;
            Evaluation ev;
            bool started = false;
            lock (evalGate)
            {
                ev = inflight;
                if (ev == null)
                {
                    bool anyPull;
                    lock (gate)
                        anyPull = checks.Count > 0;
                    if (!anyPull)
                        return Finish(Evaluate(now, currentVersion, null)); // only pushed state: no user code runs, nothing can hang
                    ev = new Evaluation(now, currentVersion);
                    inflight = ev;
                    started = true;
                }
            }
            if (started)
            {
                try
                {
                    ThreadPool.UnsafeQueueUserWorkItem(RunEvaluation, ev);
                }
                catch (Exception)
                {
                    RunEvaluation(ev); // no pool (should not happen): run it here, as the older versions did
                }
            }
            else if (cached != null && cached.Version == currentVersion && now >= cached.AtMs && now - cached.AtMs <= maxReportAgeMs)
            {
                return cached; // somebody else is evaluating: the previous answer is the best one available, while it is recent
            }
            long age = Math.Max(0, now - ev.StartedMs);
            long remaining = evalDeadlineMs - age;
            if (remaining > 0 && ev.Done.Wait((int)Math.Min(remaining, evalDeadlineMs)))
            {
                ReadinessReport done = ev.Result;
                if (done != null)
                    return done;
            }
            return Stuck(ev, currentVersion);
        }

        private ReadinessReport Finish(ReadinessReport report)
        {
            last = report;
            return report;
        }

        private void RunEvaluation(object state)
        {
            var ev = (Evaluation)state;
            try
            {
                ReadinessReport r = Evaluate(ev.StartedMs, ev.Version, ev);
                ev.Result = r;
                last = r;
            }
            catch (Exception)
            {
                // Evaluate catches what the checks throw; this is the model's own failure (memory): not ready is the safe answer
                ev.Result = Stuck(ev, ev.Version, "evaluation_failed");
            }
            finally
            {
                lock (evalGate)
                {
                    if (ReferenceEquals(inflight, ev))
                        inflight = null;
                }
                ev.Done.Set();
            }
        }

        private ReadinessReport Stuck(Evaluation ev, int currentVersion, string reason = "check_stuck")
        {
            var results = new SortedDictionary<string, HealthCheckResult>(StringComparer.Ordinal);
            bool isDraining;
            lock (gate)
            {
                foreach (KeyValuePair<string, HealthCheckResult> p in pushed)
                    results[p.Key] = p.Value;
                isDraining = draining;
            }
            string name = ev?.RunningCheck;
            results[IsCode(name) ? name : "readiness_check"] = HealthCheckResult.Fail(reason);
            var list = new List<CheckReport>(results.Count);
            foreach (KeyValuePair<string, HealthCheckResult> r in results)
                list.Add(new CheckReport(r.Key, r.Value.Ok, r.Value.Ok ? "" : r.Value.Reason));
            return new ReadinessReport(false, isDraining, list, clockMs(), currentVersion);
        }

        private ReadinessReport Evaluate(long now, int expectedVersion, Evaluation ev)
        {
            var pulls = new List<KeyValuePair<string, Func<HealthCheckResult>>>();
            var results = new SortedDictionary<string, HealthCheckResult>(StringComparer.Ordinal);
            bool isDraining;
            int v;
            lock (gate)
            {
                foreach (KeyValuePair<string, HealthCheckResult> p in pushed)
                    results[p.Key] = p.Value;
                foreach (KeyValuePair<string, Func<HealthCheckResult>> c in checks)
                    pulls.Add(c);
                isDraining = draining;
                v = version;
            }
            // pull checks run outside the lock: a slow one must not block SetCheck or Beat
            foreach (KeyValuePair<string, Func<HealthCheckResult>> c in pulls)
            {
                if (ev != null)
                    ev.RunningCheck = c.Key;
                HealthCheckResult r;
                try
                {
                    r = c.Value() ?? HealthCheckResult.Fail("no_answer");
                }
                catch (Exception)
                {
                    r = HealthCheckResult.Fail("check_threw");
                }
                results[c.Key] = r;
            }
            var list = new List<CheckReport>(results.Count);
            bool ready = !isDraining;
            foreach (KeyValuePair<string, HealthCheckResult> r in results)
            {
                list.Add(new CheckReport(r.Key, r.Value.Ok, r.Value.Ok ? "" : r.Value.Reason));
                if (!r.Value.Ok)
                    ready = false;
            }
            return new ReadinessReport(ready, isDraining, list, now, v);
        }

        /// <summary>Writes <c>sm_ready</c> and <c>sm_health_check_ok{check}</c> into <paramref name="metrics"/> (the sampler does it on every tick) so that an alert can be written on the metric instead of on a probe.</summary>
        public void Publish(IMetrics metrics)
        {
            if (metrics == null)
                return;
            ReadinessReport r = Readiness();
            metrics.Gauge("sm_ready", "1 when every readiness check passes, 0 otherwise").Set(r.Ready ? 1 : 0);
            foreach (CheckReport c in r.Checks)
                metrics.Gauge("sm_health_check_ok{check=\"" + c.Name + "\"}", "1 when this readiness check passes, 0 when it fails").Set(c.Ok ? 1 : 0);
        }
    }

    /// <summary>What <see cref="StatusReport.Build"/> is told besides the health model and the metrics.</summary>
    public sealed class StatusOptions
    {
        /// <summary>A build or version label, <c>[A-Za-z0-9._+-]</c> up to 40 characters; anything else is shown as "unknown".</summary>
        public string BuildId { get; set; }

        /// <summary>How many SLO targets were evaluated and which ones fail (their ids are validated tokens), or null for no SLO section.</summary>
        public int SloEvaluated { get; set; }
        public IReadOnlyList<string> SloFailing { get; set; }

        /// <summary>The ids of the targets that have NO DATA (nothing measures them: a dashboard that says "all green" must also say how many of its targets are blind). Null = not reported.</summary>
        public IReadOnlyList<string> SloNoData { get; set; }
    }

    /// <summary>
    /// The REDACTED status of the server for <c>/status</c> and for an operator: liveness, readiness with the check names and reason codes, a few process and frame numbers, the registry's own health counters and the failing SLO targets.
    /// It is built from numbers, booleans and validated tokens ONLY: no account or character name, no address, no secret can get in, because nothing free-form is ever copied. The metrics it shows are a fixed allow-list of unlabelled
    /// families (<see cref="ShownMetrics"/>), not a filter over everything.
    /// </summary>
    public sealed class StatusReport
    {
        public const string Schema = "sm-status/1";

        /// <summary>The only metric families a status report ever shows (all without labels).</summary>
        public static readonly IReadOnlyList<string> ShownMetrics = new[]
        {
            "sm_process_cpu_ratio", "sm_process_working_set_bytes", "sm_process_gc_heap_bytes", "sm_process_threads", "sm_process_uptime_seconds",
            "sm_frame_time_p50_ms", "sm_frame_time_p99_ms",
            "sm_metric_families", "sm_metric_series", "sm_metric_name_rejected_total", "sm_metric_label_rejected_total", "sm_metric_series_overflow_total",
            "sm_metric_family_overflow_total", "sm_metric_invalid_value_total",
            "sm_defense_level", "sm_guard_connections", "sm_guard_preauth_connections",
            "sm_status_active_connections",
        };

        public bool Live { get; }
        public bool Ready { get; }
        public bool Draining { get; }
        public double UptimeSeconds { get; }
        public string BuildId { get; }
        public IReadOnlyList<CheckReport> Checks { get; }
        public IReadOnlyList<KeyValuePair<string, double>> Metrics { get; }
        public int SloEvaluated { get; }
        public IReadOnlyList<string> SloFailing { get; }
        public IReadOnlyList<string> SloNoData { get; }

        private StatusReport(bool live, ReadinessReport readiness, double uptime, string build, List<KeyValuePair<string, double>> metrics, int sloEvaluated, List<string> sloFailing, List<string> sloNoData)
        {
            Live = live;
            Ready = readiness.Ready;
            Draining = readiness.Draining;
            Checks = readiness.Checks;
            UptimeSeconds = uptime;
            BuildId = build;
            Metrics = metrics;
            SloEvaluated = sloEvaluated;
            SloFailing = sloFailing;
            SloNoData = sloNoData;
        }

        public static StatusReport Build(HealthModel health, MetricSnapshot metrics, StatusOptions options = null)
        {
            if (health == null)
                throw new ArgumentNullException(nameof(health));
            ReadinessReport readiness = health.Readiness();
            var shown = new List<KeyValuePair<string, double>>();
            if (metrics != null)
            {
                foreach (string name in ShownMetrics)
                {
                    double v = metrics.ValueOf(name);
                    if (!double.IsNaN(v))
                        shown.Add(new KeyValuePair<string, double>(name, v));
                }
            }
            string build = options?.BuildId;
            if (!IsBuildId(build))
                build = "unknown";
            var failing = new List<string>();
            if (options?.SloFailing != null)
                foreach (string id in options.SloFailing)
                    if (IsTargetId(id) && failing.Count < 64)
                        failing.Add(id);
            var noData = new List<string>();
            if (options?.SloNoData != null)
                foreach (string id in options.SloNoData)
                    if (IsTargetId(id) && noData.Count < 64)
                        noData.Add(id);
            double uptime = metrics == null ? 0 : metrics.UptimeMs / 1000.0;
            return new StatusReport(health.IsAlive, readiness, uptime, build, shown, options?.SloEvaluated ?? 0, failing, noData);
        }

        private static bool IsBuildId(string s)
        {
            if (string.IsNullOrEmpty(s) || s.Length > 40)
                return false;
            foreach (char c in s)
            {
                bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '.' || c == '_' || c == '+' || c == '-';
                if (!ok)
                    return false;
            }
            return true;
        }

        private static bool IsTargetId(string s)
        {
            if (string.IsNullOrEmpty(s) || s.Length > 48)
                return false;
            foreach (char c in s)
            {
                bool ok = (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_';
                if (!ok)
                    return false;
            }
            return true;
        }

        public string ToJson()
        {
            var w = new JsonWriter();
            w.BeginObject();
            w.Name("schema").String(Schema);
            w.Name("live").Bool(Live);
            w.Name("ready").Bool(Ready);
            w.Name("draining").Bool(Draining);
            w.Name("uptime_s").Number(Math.Round(UptimeSeconds, 1));
            w.Name("build").String(BuildId);
            w.Name("checks").BeginArray();
            foreach (CheckReport c in Checks)
            {
                w.BeginObject();
                w.Name("name").String(c.Name);
                w.Name("ok").Bool(c.Ok);
                if (!c.Ok)
                    w.Name("reason").String(c.Reason);
                w.EndObject();
            }
            w.EndArray();
            w.Name("metrics").BeginObject();
            foreach (KeyValuePair<string, double> m in Metrics)
                w.Name(m.Key).Number(m.Value);
            w.EndObject();
            w.Name("slo").BeginObject();
            w.Name("evaluated").Number((long)SloEvaluated);
            w.Name("failing").BeginArray();
            foreach (string id in SloFailing)
                w.String(id);
            w.EndArray();
            w.Name("no_data").BeginArray();
            foreach (string id in SloNoData)
                w.String(id);
            w.EndArray();
            w.EndObject();
            w.EndObject();
            return w.ToString();
        }
    }
}
