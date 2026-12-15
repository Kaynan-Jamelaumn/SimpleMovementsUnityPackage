using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using GameNet.Cluster;
using GameNet.Persistence;
using GameNet.Security;

namespace GameNet.Hub
{
    public enum HubDbKind
    {
        /// <summary>The write-ahead-log file database (zero setup; one hub process on one machine).</summary>
        LocalFile = 0,
        PostgreSql = 1,
        Sqlite = 2,
    }

    /// <summary>
    /// Every bound the hub's core applies to a node: what a node may hold, send and cost. The numbers are PLACEHOLDERS chosen for safety, not measured; the RELATIONS (a bound is finite, a rate is above zero) are what <see cref="HubConfig.Validate"/> checks.
    /// </summary>
    public sealed class HubLimits
    {
        // ---- the client plane (the node relays the clients' secure channels to the hub)
        /// <summary>Client connections one link may have open at once (more are told to go away: a node cannot grow the hub's tables by inventing connections).</summary>
        public int MaxClientConnectionsPerLink = 4096;
        /// <summary>Client frames per second one link may relay (a bucket of twice this).</summary>
        public int MaxClientFramesPerSecondPerLink = 5000;
        /// <summary>Client frame BYTES per second one link may relay (a bucket of twice this).</summary>
        public int MaxClientBytesPerSecondPerLink = 8 * 1024 * 1024;
        /// <summary>Messages about connections the node never opened (or already closed, and the hub did not end itself) that one link may send a MINUTE before it is closed (a rate, not a lifetime count: an innocent race now and then must never add up).</summary>
        public int MaxUnknownClientMessagesPerLink = 64;
        /// <summary>The most strike weight (in whole strikes) a node may charge its clients per minute through <c>ClientViolation</c>.</summary>
        public double MaxViolationWeightPerMinute = 600;
        /// <summary>Handshakes per second the node's clients may start, whatever address the node claims for them (the budget belongs to the NODE).</summary>
        public double HandshakesPerSecondPerNode = 50;

        // ---- the request plane
        public int MaxOutstandingRequestsPerLink = ClusterLimits.MaxOutstandingRequestsPerLink;
        /// <summary>Bytes of requests one link may have queued (decoded saves wait in memory until a worker takes them).</summary>
        public long MaxQueuedBytesPerLink = 32L * 1024 * 1024;
        public int MaxDedupeEntriesPerNode = ClusterLimits.MaxDedupeEntriesPerNode;
        public long MaxDedupeBytesPerNode = ClusterLimits.MaxDedupeBytesPerNode;
        public int MaxTombstonesPerNode = ClusterLimits.MaxDedupeEntriesPerNode;
        /// <summary>Internal work items (reports to reconcile, run notices to check) one link may have waiting.</summary>
        public int MaxSystemItemsPerLink = 64;
        /// <summary>Workers that run database operations (each holds one database call at a time).</summary>
        public int Workers = 8;
        /// <summary>Workers for operations that may wait on other nodes (run allocation): kept apart so a slow orchestration never blocks a save.</summary>
        public int OrchestrationWorkers = 4;
        /// <summary>A waiting request moves up one priority class per this long (nothing starves). Short on purpose: a class that is strictly ahead of the others for whole seconds is a lever (the database pool has the same step).</summary>
        public long AgingStepMs = 250;

        // ---- budgets: what ONE node may make the hub do (PLACEHOLDERS: far above what an honest node does, far below what a compromised one can do to the database). Budgets use the REAL monotonic clock.
        /// <summary>Saves of ONE character a second once its burst is used up (the game lets a character start three value moves a second; an autosave is one every few seconds).</summary>
        public double SavesPerSecondPerCharacter = 10;
        public double SaveBurstPerCharacter = 30;
        /// <summary>State changes (hand-offs, trades, releases, accepts) of ONE character a second: each one writes an audit row and a history row.</summary>
        public double StateChangesPerSecondPerCharacter = 10;
        public double StateChangeBurstPerCharacter = 20;
        /// <summary>State changes of the NODE as a whole (a login storm after a restart must fit the burst).</summary>
        public double StateChangesPerSecondPerNode = 500;
        public double StateChangeBurstPerNode = 1000;
        /// <summary>Bytes of saves, releases and hand-offs a node may make the database write.</summary>
        public long WriteBytesPerSecondPerNode = 16L * 1024 * 1024;
        public long WriteBurstBytesPerNode = 64L * 1024 * 1024;
        /// <summary>Requests of the highest priority class (renew, accept, abort) a node may make a second; the excess is refused, so that no node can keep the workers busy with the one class that is served first.</summary>
        public double PriorityOpsPerSecondPerNode = 600;
        public double PriorityOpsBurstPerNode = 600;
        /// <summary>A request that is within its budget but ahead of its pace is held for at most this long (and never for more than half of its own deadline); a request further away is refused at once.</summary>
        public long PaceHorizonMs = 1_000;
        /// <summary>Characters per node whose pacing the hub remembers at once (a character at rest is forgotten); the rest share one overflow budget.</summary>
        public int MaxPacedCharactersPerNode = 20_000;
        /// <summary>Big answers the hub is made to send AGAIN (a repeat grant, a resolve of a stored character): bytes a second and the burst; answers up to <see cref="RepeatOutputFreeBytes"/> are never counted.</summary>
        public long RepeatOutputBytesPerSecondPerNode = 2L * 1024 * 1024;
        public long RepeatOutputBurstBytesPerNode = 8L * 1024 * 1024;
        public long RepeatOutputFreeBytes = 64 * 1024;
        /// <summary>Header reads a node may make a second that look for proof of its own release (each one reads the character's audit trail).</summary>
        public double ReleaseProofReadsPerSecondPerNode = 20;
        /// <summary>A node that is refused by a budget this many times within <see cref="CeilingWindowMs"/> sits at its ceiling: it earns a strike (five strikes freeze it).</summary>
        public int CeilingStrikeHits = 500;
        public long CeilingWindowMs = 10_000;
        /// <summary>After the hub asked a holder to release a character (a takeover), its renewals of that character are refused once this long has passed: the lease then runs out by itself and the takeover completes.</summary>
        public long TakeoverGraceMs = 5_000;
        /// <summary>Takeovers the hub remembers at once (the oldest are forgotten: the lease runs out anyway).</summary>
        public int MaxPendingTakeovers = 4_096;

        // ---- audit and the freeze
        public int AuditRowsPerSecondPerNode = 20;
        /// <summary>The report rows of ALL nodes together a second (a node's own cap is <see cref="AuditRowsPerSecondPerNode"/>): the database drops silently above its own door, so the hub keeps the sum below it.</summary>
        public int AuditRowsPerSecondTotal = 60;
        /// <summary>The hub's OWN audit rows (a freeze, a parked final set, ...) a second: a separate door, so that no node's reports can crowd them out.</summary>
        public int HubAuditRowsPerSecond = 20;
        /// <summary>Policy strikes (a save the section policy refused, a conservation report) within <see cref="FreezeWindowMs"/> that freeze a node.</summary>
        public int FreezeStrikes = 5;
        public long FreezeWindowMs = 60_000;

        // ---- the database breaker
        public int BreakerFailures = 5;
        public long BreakerOpenMs = 2_000;
        public long BreakerJitterMs = 500;

        /// <summary>
        /// The rows a second the DATABASE's audit door must let through (<see cref="StoragePolicy.AuditLinesPerSecond"/>): everything the hub admits (the nodes' reports and its own rows) plus a margin. The provider drops silently above its own budget, so the hub
        /// admits less than the door allows and nothing it admitted is ever dropped.
        /// </summary>
        public int AuditDoorRowsPerSecond => AuditRowsPerSecondTotal + HubAuditRowsPerSecond + 20;

        /// <summary>Problems with the numbers (empty = fine).</summary>
        public List<string> Validate()
        {
            var p = new List<string>();
            if (SavesPerSecondPerCharacter <= 0 || SaveBurstPerCharacter < 1) p.Add("limits.saves_per_second_per_character must be above zero and its burst at least 1");
            if (StateChangesPerSecondPerCharacter <= 0 || StateChangeBurstPerCharacter < 1) p.Add("limits.state_changes_per_second_per_character must be above zero and its burst at least 1");
            if (StateChangesPerSecondPerNode <= 0 || StateChangeBurstPerNode < 1) p.Add("limits.state_changes_per_second_per_node must be above zero and its burst at least 1");
            if (WriteBytesPerSecondPerNode < 1024 || WriteBurstBytesPerNode < ClusterLimits.MaxSaveBytes) p.Add("limits.write_bytes_per_second_per_node must be at least 1024 and its burst must hold one largest save");
            if (PriorityOpsPerSecondPerNode <= 0 || PriorityOpsBurstPerNode < 1) p.Add("limits.priority_ops_per_second_per_node must be above zero and its burst at least 1");
            if (PaceHorizonMs < 0 || PaceHorizonMs > 60_000) p.Add("limits.pace_horizon_ms must be 0 to 60,000");
            if (MaxPacedCharactersPerNode < 16) p.Add("limits.max_paced_characters_per_node must be at least 16");
            if (RepeatOutputBytesPerSecondPerNode < 1024 || RepeatOutputBurstBytesPerNode < ClusterLimits.MaxRecordBytes || RepeatOutputFreeBytes < 0) p.Add("limits.repeat_output_bytes_per_second_per_node must be at least 1024 and its burst must hold one largest character");
            if (ReleaseProofReadsPerSecondPerNode <= 0) p.Add("limits.release_proof_reads_per_second_per_node must be above zero");
            if (CeilingStrikeHits < 1 || CeilingWindowMs < 1) p.Add("limits.ceiling_strike_hits and limits.ceiling_window_ms must be positive");
            if (TakeoverGraceMs < 0 || MaxPendingTakeovers < 1) p.Add("limits.takeover_grace_ms must not be negative and limits.max_pending_takeovers must be positive");
            if (AuditRowsPerSecondTotal < AuditRowsPerSecondPerNode || HubAuditRowsPerSecond < 1) p.Add("limits.audit_rows_per_second_total must not be below the per-node number and limits.hub_audit_rows_per_second must be at least 1");
            if (MaxClientConnectionsPerLink < 1 || MaxClientConnectionsPerLink > 1_000_000) p.Add("limits.max_clients_per_link must be 1 to 1,000,000");
            if (MaxClientFramesPerSecondPerLink < 1) p.Add("limits.client_frames_per_second must be at least 1");
            if (MaxClientBytesPerSecondPerLink < 1024) p.Add("limits.client_bytes_per_second must be at least 1024");
            if (MaxUnknownClientMessagesPerLink < 1) p.Add("limits.max_unknown_client_messages must be at least 1");
            if (MaxViolationWeightPerMinute <= 0) p.Add("limits.max_violation_weight_per_minute must be above zero");
            if (HandshakesPerSecondPerNode <= 0) p.Add("limits.handshakes_per_second must be above zero");
            if (MaxOutstandingRequestsPerLink < 1) p.Add("limits.max_outstanding must be at least 1");
            if (MaxQueuedBytesPerLink < ClusterLimits.MaxMessageBytes) p.Add("limits.max_queued_bytes must hold at least one largest message");
            if (MaxDedupeEntriesPerNode < 1 || MaxDedupeBytesPerNode < 1 || MaxTombstonesPerNode < 1) p.Add("the dedupe bounds must be positive");
            if (MaxSystemItemsPerLink < 1) p.Add("limits.max_system_items must be at least 1");
            if (Workers < 1 || Workers > 256) p.Add("limits.workers must be 1 to 256");
            if (OrchestrationWorkers < 1 || OrchestrationWorkers > 256) p.Add("limits.orchestration_workers must be 1 to 256");
            if (AgingStepMs < 1) p.Add("limits.aging_step_ms must be at least 1");
            if (AuditRowsPerSecondPerNode < 1) p.Add("limits.audit_rows_per_second must be at least 1");
            if (FreezeStrikes < 1 || FreezeWindowMs < 1) p.Add("limits.freeze_strikes and limits.freeze_window_ms must be positive");
            if (BreakerFailures < 1 || BreakerOpenMs < 0 || BreakerJitterMs < 0) p.Add("the breaker's numbers must be positive");
            return p;
        }

        public HubLimits Clone() => (HubLimits)MemberwiseClone();
    }

    /// <summary>
    /// What the hub's core needs to start (spec A/K, DESIGN2 7): where to listen, the files that hold the allow-list and the secrets, the database, the timing budget and the limits. A plain class: the console app fills it from <see cref="HubConfigLoader"/>.
    /// It holds PATHS to secrets, never a secret: <see cref="Describe"/> and <see cref="ToString"/> show no secret and no connection string.
    /// </summary>
    public sealed class HubConfig
    {
        public string ListenAddress = "127.0.0.1";
        public int ListenPort = 7400;
        /// <summary>The operator's statement that the hub listens on a public (or any) address: the allow-list is then the only filter below the secure channel.</summary>
        public bool AllowPublicBind;

        public string AllowListPath = "";
        /// <summary>The file with the cluster secrets (current, previous). Read by <see cref="HubSecretsLoader"/>.</summary>
        public string ClusterSecretFile = "";
        public string IdentityKeyFile = "";
        public string PseudonymKeyFile = "";
        /// <summary>The file with the password pepper (owner-only; one pepper per line, the current one first, retired ones after it). The hub's account front hashes with it; a database that was set up with a pepper is refused without it.</summary>
        public string PepperFile = "";
        /// <summary>A hub that serves accounts needs a pepper (a stolen database is then useless without it): the program refuses to start without one unless this is turned off, which is for development only.</summary>
        public bool RequirePepper = true;
        /// <summary>The name players see on the login screen.</summary>
        public string ServerName = "Server";
        /// <summary>May players make new accounts? (A hub that closes registration still logs existing accounts in.)</summary>
        public bool AllowRegistration = true;

        public HubDbKind DbKind = HubDbKind.LocalFile;
        /// <summary>The folder of the local-file database.</summary>
        public string DbLocalFolder = "";
        /// <summary>A file that holds the connection string (never the string itself).</summary>
        public string DbConnectionFile = "";
        /// <summary>Independent database connections (the pool's lanes).</summary>
        public int DbLanes = 8;

        public ClusterTiming Timing = new ClusterTiming();
        public HubLimits Limits = new HubLimits();

        /// <summary>How far behind the database's last-seen mark the wall clock may be at start.</summary>
        public long ClockToleranceMs = HubClock.DefaultToleranceMs;
        /// <summary>
        /// A node process that claims generation 0 while the previous incarnation of its node id is not PROVEN dead (it has not been silent for T_dead) is told to wait: an unproven death never bumps a generation (spec I). Leave on; only an operator's fence
        /// proves a death sooner.
        /// </summary>
        public bool RequireProvenDeath = true;
        /// <summary>Allows secret files that other users can read (a development convenience; refused otherwise where the platform can tell).</summary>
        public bool AllowInsecureSecretFiles;

        /// <summary>Problems that make this configuration unusable (empty = fine). Never echoes a secret.</summary>
        public List<string> Validate()
        {
            var p = new List<string>();
            if (!IpCidr.TryParseAddress(ListenAddress ?? "", out _))
                p.Add("listen_address must be an IP address (IPv4 or IPv6 literal)");
            if (ListenPort < 0 || ListenPort > 65535)
                p.Add("listen_port must be 0 to 65535");
            if (string.IsNullOrEmpty(AllowListPath))
                p.Add("allow_list_path is required");
            if (string.IsNullOrEmpty(ClusterSecretFile))
                p.Add("cluster_secret_file is required");
            if (string.IsNullOrEmpty(IdentityKeyFile))
                p.Add("identity_key_file is required");
            if (DbKind == HubDbKind.LocalFile && string.IsNullOrEmpty(DbLocalFolder))
                p.Add("db_local_folder is required for db_kind=local");
            if ((DbKind == HubDbKind.PostgreSql || DbKind == HubDbKind.Sqlite) && string.IsNullOrEmpty(DbConnectionFile))
                p.Add("db_connection_file is required for db_kind=postgres or sqlite");
            if (RequirePepper && string.IsNullOrEmpty(PepperFile))
                p.Add("pepper_file is required (a hub that serves accounts must protect its password hashes with a pepper; set require_pepper = false only for development)");
            if (ServerName == null || ServerName.Length == 0 || ServerName.Length > 40)
                p.Add("server_name must be 1 to 40 characters");
            if (DbLanes < 1 || DbLanes > 64)
                p.Add("db_lanes must be 1 to 64");
            if (ClockToleranceMs < 0)
                p.Add("clock_tolerance_ms must not be negative");
            foreach (TimingViolation v in Timing.Validate())
                p.Add("timing: " + v.ToString());
            p.AddRange(Limits.Validate());
            return p;
        }

        /// <summary>The settings as text for a log or a doctor printout: paths and numbers, never a secret.</summary>
        public string Describe()
        {
            var sb = new StringBuilder();
            sb.Append("listen ").Append(ListenAddress).Append(':').Append(ListenPort.ToString(CultureInfo.InvariantCulture)).Append(AllowPublicBind ? " (public bind allowed)" : "").Append('\n');
            sb.Append("allow list ").Append(AllowListPath).Append('\n');
            sb.Append("cluster secrets file ").Append(ClusterSecretFile).Append(" (contents not shown)\n");
            sb.Append("identity key file ").Append(IdentityKeyFile).Append(" (contents not shown)\n");
            sb.Append("pepper file ").Append(string.IsNullOrEmpty(PepperFile) ? "(none" + (RequirePepper ? ": REQUIRED" : ": development only") + ")" : PepperFile + " (contents not shown)").Append('\n');
            sb.Append("accounts: server name '").Append(ServerName).Append("', registration ").Append(AllowRegistration ? "open" : "closed").Append('\n');
            sb.Append("database ").Append(DbKind).Append(DbKind == HubDbKind.LocalFile ? " folder " + DbLocalFolder : " connection from file " + DbConnectionFile + " (not shown)").Append(", ").Append(DbLanes.ToString(CultureInfo.InvariantCulture)).Append(" lanes\n");
            sb.Append(Timing.Describe());
            return sb.ToString();
        }

        public override string ToString() => "HubConfig(" + ListenAddress + ":" + ListenPort.ToString(CultureInfo.InvariantCulture) + ", secrets redacted)";

        public HubConfig Clone()
        {
            var c = (HubConfig)MemberwiseClone();
            c.Timing = Timing.Clone();
            c.Limits = Limits.Clone();
            return c;
        }
    }

    /// <summary>The result of reading a configuration: the settings and every problem found (the settings are usable only when there is none).</summary>
    public sealed class HubConfigResult
    {
        public HubConfig Config { get; }
        public IReadOnlyList<string> Errors { get; }
        public bool IsValid => Errors.Count == 0;

        public HubConfigResult(HubConfig config, IReadOnlyList<string> errors)
        {
            Config = config;
            Errors = errors;
        }
    }

    /// <summary>
    /// A hand-written loader: <c>key = value</c> lines (<c>#</c> starts a comment), then the environment (<c>SM_HUB_</c> + the key in upper case, dots as underscores) overrides the file. SECRETS ONLY THROUGH FILES: a key that names a secret is accepted
    /// only as <c>*_file</c> (a path), never as a value, in the file or in the environment (a plain <c>db_connection=...</c> or <c>SM_HUB_DB_CONNECTION=...</c> is an error that says so): a secret in an environment variable is readable by every process of the same user,
    /// and one in argv by every user of the machine. Unknown keys are errors (a typo must not silently leave a default). Bounded and strict: never throws for bad input.
    /// </summary>
    public static class HubConfigLoader
    {
        public const string EnvironmentPrefix = "SM_HUB_";
        public const int MaxFileBytes = 64 * 1024;

        /// <summary>Key names that must never be given as plain values: the file variant (<c>name_file</c>) is the only way in.</summary>
        private static readonly string[] SecretNames = { "db_connection", "cluster_secret", "identity_key", "pseudonym_key", "node_secret", "password", "pepper", "secret", "token" };

        private static readonly string[] Keys =
        {
            "listen_address", "listen_port", "allow_public_bind", "allow_list_path", "cluster_secret_file", "identity_key_file", "pseudonym_key_file",
            "pepper_file", "require_pepper", "server_name", "allow_registration",
            "db_kind", "db_local_folder", "db_connection_file", "db_lanes", "clock_tolerance_ms", "require_proven_death", "allow_insecure_secret_files",
            "timing.lease_ms", "timing.renew_ms", "timing.rpc_ms", "timing.heartbeat_ms", "timing.dead_ms", "timing.slack_ms", "timing.reconnect_cap_ms", "timing.hub_start_ms",
            "timing.auth_ms", "timing.pump_ms", "timing.clock_skew_ppm", "timing.redirect_ttl_ms", "timing.client_reconnect_ms", "timing.transfer_ttl_ms", "timing.db_op_deadline_ms",
            "limits.max_clients_per_link", "limits.client_frames_per_second", "limits.client_bytes_per_second", "limits.max_unknown_client_messages", "limits.max_violation_weight_per_minute",
            "limits.handshakes_per_second", "limits.max_outstanding", "limits.max_queued_bytes", "limits.max_system_items", "limits.workers", "limits.orchestration_workers",
            "limits.aging_step_ms", "limits.audit_rows_per_second", "limits.freeze_strikes", "limits.freeze_window_ms", "limits.breaker_failures", "limits.breaker_open_ms", "limits.breaker_jitter_ms",
            "limits.saves_per_second_per_character", "limits.save_burst_per_character", "limits.state_changes_per_second_per_character", "limits.state_change_burst_per_character",
            "limits.state_changes_per_second_per_node", "limits.state_change_burst_per_node", "limits.write_bytes_per_second_per_node", "limits.write_burst_bytes_per_node",
            "limits.priority_ops_per_second_per_node", "limits.priority_ops_burst_per_node", "limits.pace_horizon_ms", "limits.max_paced_characters_per_node",
            "limits.repeat_output_bytes_per_second_per_node", "limits.repeat_output_burst_bytes_per_node", "limits.repeat_output_free_bytes", "limits.release_proof_reads_per_second_per_node",
            "limits.ceiling_strike_hits", "limits.ceiling_window_ms", "limits.takeover_grace_ms", "limits.max_pending_takeovers", "limits.audit_rows_per_second_total", "limits.hub_audit_rows_per_second",
        };

        public static string EnvironmentName(string key) => EnvironmentPrefix + key.ToUpperInvariant().Replace('.', '_');

        /// <summary>Reads a file (bounded, strict UTF-8) and applies the environment. A file that cannot be read is one error.</summary>
        public static HubConfigResult LoadFile(string path, Func<string, string> getEnvironment = null)
        {
            if (string.IsNullOrEmpty(path))
                return Parse(null, getEnvironment, "no configuration file was named");
            try
            {
                if (!File.Exists(path))
                    return Parse(null, getEnvironment, "the configuration file does not exist");
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    var buffer = new byte[MaxFileBytes + 1];
                    int total = 0;
                    while (total < buffer.Length)
                    {
                        int n = stream.Read(buffer, total, buffer.Length - total);
                        if (n <= 0)
                            break;
                        total += n;
                    }
                    if (total > MaxFileBytes)
                        return Parse(null, getEnvironment, "the configuration file is larger than " + MaxFileBytes.ToString(CultureInfo.InvariantCulture) + " bytes");
                    string text = new UTF8Encoding(false, true).GetString(buffer, 0, total);
                    return Parse(text, getEnvironment, null);
                }
            }
            catch (ArgumentException)
            {
                return Parse(null, getEnvironment, "the configuration file is not valid UTF-8 text");
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                return Parse(null, getEnvironment, "the configuration file could not be read");
            }
        }

        /// <summary>Parses <paramref name="text"/> (may be null: only the environment applies) and the environment. <paramref name="startError"/> is added as the first problem when given.</summary>
        public static HubConfigResult Parse(string text, Func<string, string> getEnvironment = null, string startError = null)
        {
            var errors = new List<string>();
            if (startError != null)
                errors.Add(startError);
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            if (text != null)
            {
                string[] lines = text.Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    int number = i + 1;
                    string line = lines[i];
                    int hash = line.IndexOf('#');
                    if (hash >= 0)
                        line = line.Substring(0, hash);
                    line = line.Trim();
                    if (line.Length == 0)
                        continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0)
                    {
                        errors.Add("line " + number.ToString(CultureInfo.InvariantCulture) + ": expected key = value");
                        continue;
                    }
                    string key = line.Substring(0, eq).Trim();
                    string value = line.Substring(eq + 1).Trim();
                    if (!IsKeyShape(key))
                    {
                        errors.Add("line " + number.ToString(CultureInfo.InvariantCulture) + ": not a setting name");
                        continue;
                    }
                    if (IsSecretKey(key))
                    {
                        errors.Add("line " + number.ToString(CultureInfo.InvariantCulture) + ": '" + key + "' must not be given as a value: put the secret in a file with owner-only permissions and name it with " + key + "_file");
                        continue;
                    }
                    if (Array.IndexOf(Keys, key) < 0)
                    {
                        errors.Add("line " + number.ToString(CultureInfo.InvariantCulture) + ": unknown setting '" + key + "'");
                        continue;
                    }
                    if (values.ContainsKey(key))
                    {
                        errors.Add("line " + number.ToString(CultureInfo.InvariantCulture) + ": '" + key + "' appears twice");
                        continue;
                    }
                    values[key] = value;
                }
            }
            if (getEnvironment != null)
            {
                foreach (string secret in SecretNames)
                {
                    string env = EnvironmentName(secret);
                    string v = SafeGet(getEnvironment, env);
                    if (!string.IsNullOrEmpty(v))
                        errors.Add(env + " must not carry a secret: put it in a file and set " + env + "_FILE to the path");
                }
                foreach (string key in Keys)
                {
                    string v = SafeGet(getEnvironment, EnvironmentName(key));
                    if (!string.IsNullOrEmpty(v))
                        values[key] = v.Trim();
                }
            }

            var c = new HubConfig();
            foreach (KeyValuePair<string, string> kv in values)
                Apply(c, kv.Key, kv.Value, errors);
            errors.AddRange(c.Validate());
            return new HubConfigResult(c, errors);
        }

        private static string SafeGet(Func<string, string> getEnvironment, string name)
        {
            try
            {
                return getEnvironment(name);
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static bool IsKeyShape(string key)
        {
            if (key.Length == 0 || key.Length > 64)
                return false;
            foreach (char ch in key)
                if (!((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9') || ch == '_' || ch == '.'))
                    return false;
            return true;
        }

        private static bool IsSecretKey(string key)
        {
            foreach (string s in SecretNames)
                if (string.Equals(key, s, StringComparison.Ordinal))
                    return true;
            return false;
        }

        private static void Apply(HubConfig c, string key, string value, List<string> errors)
        {
            bool Int(out int result)
            {
                if (int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out result))
                    return true;
                errors.Add(key + " is not a whole number");
                return false;
            }

            bool Long(out long result)
            {
                if (long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out result))
                    return true;
                errors.Add(key + " is not a whole number");
                return false;
            }

            bool Dbl(out double result)
            {
                if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out result) && !double.IsNaN(result) && !double.IsInfinity(result))
                    return true;
                errors.Add(key + " is not a number");
                return false;
            }

            bool Bool(out bool result)
            {
                if (string.Equals(value, "true", StringComparison.OrdinalIgnoreCase) || value == "1" || string.Equals(value, "yes", StringComparison.OrdinalIgnoreCase))
                {
                    result = true;
                    return true;
                }
                if (string.Equals(value, "false", StringComparison.OrdinalIgnoreCase) || value == "0" || string.Equals(value, "no", StringComparison.OrdinalIgnoreCase))
                {
                    result = false;
                    return true;
                }
                result = false;
                errors.Add(key + " must be true or false");
                return false;
            }

            int i;
            long l;
            double d;
            bool b;
            switch (key)
            {
                case "listen_address": c.ListenAddress = value; break;
                case "listen_port": if (Int(out i)) c.ListenPort = i; break;
                case "allow_public_bind": if (Bool(out b)) c.AllowPublicBind = b; break;
                case "allow_list_path": c.AllowListPath = value; break;
                case "cluster_secret_file": c.ClusterSecretFile = value; break;
                case "identity_key_file": c.IdentityKeyFile = value; break;
                case "pseudonym_key_file": c.PseudonymKeyFile = value; break;
                case "pepper_file": c.PepperFile = value; break;
                case "require_pepper": if (Bool(out b)) c.RequirePepper = b; break;
                case "server_name": c.ServerName = value; break;
                case "allow_registration": if (Bool(out b)) c.AllowRegistration = b; break;
                case "db_kind":
                    if (value == "local") c.DbKind = HubDbKind.LocalFile;
                    else if (value == "postgres") c.DbKind = HubDbKind.PostgreSql;
                    else if (value == "sqlite") c.DbKind = HubDbKind.Sqlite;
                    else errors.Add("db_kind must be local, postgres or sqlite");
                    break;
                case "db_local_folder": c.DbLocalFolder = value; break;
                case "db_connection_file": c.DbConnectionFile = value; break;
                case "db_lanes": if (Int(out i)) c.DbLanes = i; break;
                case "clock_tolerance_ms": if (Long(out l)) c.ClockToleranceMs = l; break;
                case "require_proven_death": if (Bool(out b)) c.RequireProvenDeath = b; break;
                case "allow_insecure_secret_files": if (Bool(out b)) c.AllowInsecureSecretFiles = b; break;
                case "timing.lease_ms": if (Int(out i)) c.Timing.LeaseMs = i; break;
                case "timing.renew_ms": if (Int(out i)) c.Timing.RenewMs = i; break;
                case "timing.rpc_ms": if (Int(out i)) c.Timing.RpcMs = i; break;
                case "timing.heartbeat_ms": if (Int(out i)) c.Timing.HeartbeatMs = i; break;
                case "timing.dead_ms": if (Int(out i)) c.Timing.DeadMs = i; break;
                case "timing.slack_ms": if (Int(out i)) c.Timing.SlackMs = i; break;
                case "timing.reconnect_cap_ms": if (Int(out i)) c.Timing.ReconnectCapMs = i; break;
                case "timing.hub_start_ms": if (Int(out i)) c.Timing.HubStartMs = i; break;
                case "timing.auth_ms": if (Int(out i)) c.Timing.AuthMs = i; break;
                case "timing.pump_ms": if (Int(out i)) c.Timing.PumpMs = i; break;
                case "timing.clock_skew_ppm": if (Int(out i)) c.Timing.ClockSkewPpm = i; break;
                case "timing.redirect_ttl_ms": if (Int(out i)) c.Timing.RedirectTtlMs = i; break;
                case "timing.client_reconnect_ms": if (Int(out i)) c.Timing.ClientReconnectMs = i; break;
                case "timing.transfer_ttl_ms": if (Int(out i)) c.Timing.TransferTtlMs = i; break;
                case "timing.db_op_deadline_ms": if (Int(out i)) c.Timing.DbOpDeadlineMs = i; break;
                case "limits.max_clients_per_link": if (Int(out i)) c.Limits.MaxClientConnectionsPerLink = i; break;
                case "limits.client_frames_per_second": if (Int(out i)) c.Limits.MaxClientFramesPerSecondPerLink = i; break;
                case "limits.client_bytes_per_second": if (Int(out i)) c.Limits.MaxClientBytesPerSecondPerLink = i; break;
                case "limits.max_unknown_client_messages": if (Int(out i)) c.Limits.MaxUnknownClientMessagesPerLink = i; break;
                case "limits.max_violation_weight_per_minute": if (Dbl(out d)) c.Limits.MaxViolationWeightPerMinute = d; break;
                case "limits.handshakes_per_second": if (Dbl(out d)) c.Limits.HandshakesPerSecondPerNode = d; break;
                case "limits.max_outstanding": if (Int(out i)) c.Limits.MaxOutstandingRequestsPerLink = i; break;
                case "limits.max_queued_bytes": if (Long(out l)) c.Limits.MaxQueuedBytesPerLink = l; break;
                case "limits.max_system_items": if (Int(out i)) c.Limits.MaxSystemItemsPerLink = i; break;
                case "limits.workers": if (Int(out i)) c.Limits.Workers = i; break;
                case "limits.orchestration_workers": if (Int(out i)) c.Limits.OrchestrationWorkers = i; break;
                case "limits.aging_step_ms": if (Long(out l)) c.Limits.AgingStepMs = l; break;
                case "limits.audit_rows_per_second": if (Int(out i)) c.Limits.AuditRowsPerSecondPerNode = i; break;
                case "limits.freeze_strikes": if (Int(out i)) c.Limits.FreezeStrikes = i; break;
                case "limits.freeze_window_ms": if (Long(out l)) c.Limits.FreezeWindowMs = l; break;
                case "limits.breaker_failures": if (Int(out i)) c.Limits.BreakerFailures = i; break;
                case "limits.breaker_open_ms": if (Long(out l)) c.Limits.BreakerOpenMs = l; break;
                case "limits.breaker_jitter_ms": if (Long(out l)) c.Limits.BreakerJitterMs = l; break;
                case "limits.saves_per_second_per_character": if (Dbl(out d)) c.Limits.SavesPerSecondPerCharacter = d; break;
                case "limits.save_burst_per_character": if (Dbl(out d)) c.Limits.SaveBurstPerCharacter = d; break;
                case "limits.state_changes_per_second_per_character": if (Dbl(out d)) c.Limits.StateChangesPerSecondPerCharacter = d; break;
                case "limits.state_change_burst_per_character": if (Dbl(out d)) c.Limits.StateChangeBurstPerCharacter = d; break;
                case "limits.state_changes_per_second_per_node": if (Dbl(out d)) c.Limits.StateChangesPerSecondPerNode = d; break;
                case "limits.state_change_burst_per_node": if (Dbl(out d)) c.Limits.StateChangeBurstPerNode = d; break;
                case "limits.write_bytes_per_second_per_node": if (Long(out l)) c.Limits.WriteBytesPerSecondPerNode = l; break;
                case "limits.write_burst_bytes_per_node": if (Long(out l)) c.Limits.WriteBurstBytesPerNode = l; break;
                case "limits.priority_ops_per_second_per_node": if (Dbl(out d)) c.Limits.PriorityOpsPerSecondPerNode = d; break;
                case "limits.priority_ops_burst_per_node": if (Dbl(out d)) c.Limits.PriorityOpsBurstPerNode = d; break;
                case "limits.pace_horizon_ms": if (Long(out l)) c.Limits.PaceHorizonMs = l; break;
                case "limits.max_paced_characters_per_node": if (Int(out i)) c.Limits.MaxPacedCharactersPerNode = i; break;
                case "limits.repeat_output_bytes_per_second_per_node": if (Long(out l)) c.Limits.RepeatOutputBytesPerSecondPerNode = l; break;
                case "limits.repeat_output_burst_bytes_per_node": if (Long(out l)) c.Limits.RepeatOutputBurstBytesPerNode = l; break;
                case "limits.repeat_output_free_bytes": if (Long(out l)) c.Limits.RepeatOutputFreeBytes = l; break;
                case "limits.release_proof_reads_per_second_per_node": if (Dbl(out d)) c.Limits.ReleaseProofReadsPerSecondPerNode = d; break;
                case "limits.ceiling_strike_hits": if (Int(out i)) c.Limits.CeilingStrikeHits = i; break;
                case "limits.ceiling_window_ms": if (Long(out l)) c.Limits.CeilingWindowMs = l; break;
                case "limits.takeover_grace_ms": if (Long(out l)) c.Limits.TakeoverGraceMs = l; break;
                case "limits.max_pending_takeovers": if (Int(out i)) c.Limits.MaxPendingTakeovers = i; break;
                case "limits.audit_rows_per_second_total": if (Int(out i)) c.Limits.AuditRowsPerSecondTotal = i; break;
                case "limits.hub_audit_rows_per_second": if (Int(out i)) c.Limits.HubAuditRowsPerSecond = i; break;
            }
        }
    }

    /// <summary>The secrets the hub holds, read from the files <see cref="HubConfig"/> names. <see cref="ToString"/> shows none of them.</summary>
    public sealed class HubSecrets : IDisposable
    {
        public ClusterSecrets Cluster { get; internal set; }
        public ServerIdentity Identity { get; internal set; }
        public PseudonymService Pseudonyms { get; internal set; }
        /// <summary>The password pepper (<see cref="NoPepper"/> when the configuration names none and a pepper is not required).</summary>
        public IPepperProvider Pepper { get; internal set; } = NoPepper.Instance;
        /// <summary>The database connection string (empty for the local-file database). Never log it.</summary>
        public string DbConnection { get; internal set; } = "";

        public override string ToString() => "HubSecrets(redacted)";

        public void Dispose() => Cluster?.Dispose();
    }

    /// <summary>Reads the secret files of a configuration. Every problem text names a FILE or a setting, never a content.</summary>
    public static class HubSecretsLoader
    {
        public static bool TryLoad(HubConfig config, out HubSecrets secrets, out string problem, IFileModeProbe probe = null)
        {
            secrets = null;
            problem = "";
            if (config == null)
            {
                problem = "no configuration";
                return false;
            }
            var s = new HubSecrets();
            try
            {
                if (!ClusterSecrets.TryLoadFile(config.ClusterSecretFile, out ClusterSecrets cluster, out string clusterProblem, probe, config.AllowInsecureSecretFiles))
                {
                    problem = "cluster_secret_file: " + clusterProblem;
                    return false;
                }
                s.Cluster = cluster;
                if (!ServerIdentity.TryLoad(null, null, config.IdentityKeyFile, false, out ServerIdentity identity, out string identityProblem, out _))
                {
                    problem = "identity_key_file: " + SafeProblem(identityProblem);
                    s.Dispose();
                    return false;
                }
                s.Identity = identity;
                if (string.IsNullOrEmpty(config.PseudonymKeyFile))
                    s.Pseudonyms = PseudonymService.CreateRandom();
                else
                {
                    if (!TryReadSecretFile(config.PseudonymKeyFile, 1024, config.AllowInsecureSecretFiles, probe, out string keyText, out string keyProblem))
                    {
                        problem = "pseudonym_key_file: " + keyProblem;
                        s.Dispose();
                        return false;
                    }
                    if (keyText.Length != 2 * PseudonymService.KeySize || !Hex.TryDecode(keyText, out byte[] key))
                    {
                        problem = "pseudonym_key_file: the key must be exactly 64 hex digits";
                        s.Dispose();
                        return false;
                    }
                    s.Pseudonyms = new PseudonymService(key);
                    Array.Clear(key, 0, key.Length);
                }
                if (!string.IsNullOrEmpty(config.PepperFile))
                {
                    if (!StaticPepper.TryFromFile(config.PepperFile, out IPepperProvider pepper, out string pepperProblem, config.AllowInsecureSecretFiles))
                    {
                        problem = "pepper_file: " + SafeProblem(pepperProblem);
                        s.Dispose();
                        return false;
                    }
                    s.Pepper = pepper;
                }
                else if (config.RequirePepper)
                {
                    problem = "pepper_file: a pepper is required";
                    s.Dispose();
                    return false;
                }
                if (config.DbKind != HubDbKind.LocalFile)
                {
                    if (!TryReadSecretFile(config.DbConnectionFile, 8192, config.AllowInsecureSecretFiles, probe, out string connection, out string dbProblem))
                    {
                        problem = "db_connection_file: " + dbProblem;
                        s.Dispose();
                        return false;
                    }
                    s.DbConnection = connection;
                }
                secrets = s;
                return true;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                s.Dispose();
                problem = "a secret file could not be read";
                return false;
            }
        }

        /// <summary>Reads the first non-empty, non-comment line of a file after tightening its permissions (and, where the runtime can tell, refusing one that others can read). The problem text never echoes content.</summary>
        public static bool TryReadSecretFile(string path, int maxBytes, bool allowInsecure, IFileModeProbe probe, out string text, out string problem)
        {
            text = "";
            problem = "";
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                problem = "the file does not exist";
                return false;
            }
            FilePermissions.TryRestrict(path, FilePermissions.OwnerOnlyFile);
            if ((probe ?? ReflectionFileModeProbe.Instance).TryGetMode(path, out int mode) && (mode & 0x3F) != 0 && !allowInsecure)
            {
                problem = "the file is readable by its group or by others and could not be restricted: make it owner-only (0600)";
                return false;
            }
            var info = new FileInfo(path);
            if (info.Length > maxBytes)
            {
                problem = "the file is larger than expected";
                return false;
            }
            foreach (string line in File.ReadAllText(path).Split('\n'))
            {
                string l = line.Trim();
                if (l.Length == 0 || l.StartsWith("#", StringComparison.Ordinal))
                    continue;
                text = l;
                return true;
            }
            problem = "the file holds nothing";
            return false;
        }

        private static string SafeProblem(string p) => string.IsNullOrEmpty(p) ? "could not be read" : (p.Length > 120 ? p.Substring(0, 120) : p);
    }
}
