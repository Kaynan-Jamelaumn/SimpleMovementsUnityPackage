#if SM_CLUSTER
using System;
using System.Collections.Generic;
using System.Globalization;
using GameNet.Diagnostics;
using GameNet.Persistence;
using GameNet.Security;

namespace GameNet.Cluster
{
    // The node side of the cluster: everything a game-server process needs to talk to the hub (Networking/Core/Cluster/Node).
    // Threading summary (the whole folder): ONE dedicated background thread per HubClient owns the link; every application callback is queued and raised from
    // NodeAgent.Pump() on the caller's (main) thread; the synchronous database methods of RemoteCharacterDatabase block THEIR caller (a pool thread of the session
    // executor, NEVER Unity's main thread) and are completed by the link thread.

    /// <summary>One address of the hub's node link (<c>host:port</c>; an IPv6 address is written in brackets).</summary>
    public sealed class NodeEndpoint
    {
        public string Host { get; }
        public int Port { get; }

        public NodeEndpoint(string host, int port)
        {
            if (string.IsNullOrWhiteSpace(host) || port < 1 || port > 65535)
                throw new ArgumentException("A hub endpoint needs a host and a port from 1 to 65535.");
            Host = host.Trim();
            Port = port;
        }

        /// <summary><c>host:port</c> or <c>[v6]:port</c>. False for anything else (no scheme, no path).</summary>
        public static bool TryParse(string text, out NodeEndpoint endpoint)
        {
            endpoint = null;
            if (string.IsNullOrWhiteSpace(text))
                return false;
            string t = text.Trim();
            string host;
            string portText;
            if (t[0] == '[')
            {
                int close = t.IndexOf(']');
                if (close < 2 || close + 2 >= t.Length || t[close + 1] != ':')
                    return false;
                host = t.Substring(1, close - 1);
                portText = t.Substring(close + 2);
            }
            else
            {
                int colon = t.LastIndexOf(':');
                if (colon <= 0 || colon == t.Length - 1 || t.IndexOf(':') != colon)
                    return false;
                host = t.Substring(0, colon);
                portText = t.Substring(colon + 1);
            }
            if (portText.Length > 5 || !int.TryParse(portText, NumberStyles.None, CultureInfo.InvariantCulture, out int port) || port < 1 || port > 65535)
                return false;
            for (int i = 0; i < host.Length; i++)
            {
                char c = host[i];
                bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '.' || c == '-' || c == '_' || c == ':';
                if (!ok)
                    return false;
            }
            endpoint = new NodeEndpoint(host, port);
            return true;
        }

        public override string ToString() => (Host.IndexOf(':') >= 0 ? "[" + Host + "]" : Host) + ":" + Port.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Where the node gets its credentials (identity and node secret). The secret is read from a FILE the operator protects (owner-only permissions); never from the command line.</summary>
    public interface INodeCredentialsProvider
    {
        /// <summary>The credentials, or false with a problem that never echoes the secret.</summary>
        bool TryGet(out NodeCredentials credentials, out string problem);
    }

    /// <summary>Reads the credentials from a file (<see cref="NodeCredentials.TryLoad"/>: the file's permissions are tightened and checked; an environment variable is read only for a DEVELOPMENT launcher).</summary>
    public sealed class FileNodeCredentialsProvider : INodeCredentialsProvider
    {
        private readonly string path;
        private readonly Func<string, string> getEnvironment;
        private readonly string environmentName;
        private readonly bool allowDevelopmentEnvironment;
        private readonly bool allowInsecurePermissions;
        private readonly IFileModeProbe probe;

        public FileNodeCredentialsProvider(string path, Func<string, string> getEnvironment = null, string environmentName = null, bool allowDevelopmentEnvironment = false, bool allowInsecurePermissions = false, IFileModeProbe probe = null)
        {
            this.path = path ?? "";
            this.getEnvironment = getEnvironment;
            this.environmentName = environmentName;
            this.allowDevelopmentEnvironment = allowDevelopmentEnvironment;
            this.allowInsecurePermissions = allowInsecurePermissions;
            this.probe = probe;
        }

        public bool TryGet(out NodeCredentials credentials, out string problem) =>
            NodeCredentials.TryLoad(getEnvironment, environmentName, path, out credentials, out problem, probe, allowInsecurePermissions, allowDevelopmentEnvironment);
    }

    /// <summary>Credentials that are already in hand (a launcher that read them from its own stdin, a test).</summary>
    public sealed class StaticNodeCredentialsProvider : INodeCredentialsProvider
    {
        private readonly NodeCredentials credentials;

        public StaticNodeCredentialsProvider(NodeCredentials credentials)
        {
            this.credentials = credentials ?? throw new ArgumentNullException(nameof(credentials));
        }

        public bool TryGet(out NodeCredentials result, out string problem)
        {
            result = credentials;
            problem = "";
            return true;
        }
    }

    /// <summary>
    /// Everything a node is configured with. Plain data; <see cref="Validate"/> lists what is wrong (never echoing a secret). The numbers marked PLACEHOLDER are not measured: the RELATIONS (see <see cref="ClusterTiming"/>) are what the tests protect.
    /// </summary>
    public sealed class NodeOptions
    {
        // ---------------------------------------------------------------- who and where
        /// <summary>The hub's link endpoints (tried in turn after a failure; the first that connects is kept).</summary>
        public List<NodeEndpoint> Hubs = new List<NodeEndpoint>();
        /// <summary>The hub's PUBLIC identity keys to pin, current first (32 bytes each). A node never trusts a key on first use: none given is a configuration error.</summary>
        public List<byte[]> PinnedHubKeys = new List<byte[]>();
        /// <summary>The node's credentials (id, role, serial, key id and node secret), read from a file.</summary>
        public INodeCredentialsProvider Credentials;
        /// <summary>Optional expectations: when set they must equal what the credentials say (the secret is bound to them). Empty / None = take them from the credentials.</summary>
        public string NodeId = "";
        public NodeRole Role = NodeRole.None;
        public uint Serial;
        /// <summary>The build id both ends must share (no N-1). Default: <see cref="GameNet.Cluster.BuildId.Current"/>.</summary>
        public string BuildId = GameNet.Cluster.BuildId.Current;
        /// <summary>128 random bits made ONCE per process (empty = <see cref="NodeAgent"/> makes it from <see cref="Random"/> at construction). Two nodes in one test process need two.</summary>
        public string IncarnationId = "";

        // ---------------------------------------------------------------- injectable collaborators
        /// <summary>The random source of the backoff, the secure handshake and the incarnation id (null = the operating system's). Tests inject a deterministic one.</summary>
        public IRandomSource Random;
        public ILogSink LogSink;
        public IMetrics Metrics;
        /// <summary>The section policy the link codecs apply (null = the game's own allow-list and the default caps).</summary>
        public SectionPolicy SectionPolicy;

        // ---------------------------------------------------------------- transport and timing
        /// <summary>The transport's numbers (connect and handshake timeouts, polling, reconnect backoff, send queue bounds). Cloned and validated at start. The default message limit is the link profile's.</summary>
        public SecureTcpOptions Transport = new SecureTcpOptions();
        /// <summary>The timing used until the first Welcome (a PLACEHOLDER budget, see <see cref="ClusterTiming.Describe"/>); the Welcome's four durations then replace its base values.</summary>
        public ClusterTiming Timing = new ClusterTiming();
        /// <summary>How often the link thread looks at its timers and queues when nothing wakes it (a wake-up is immediate; this only bounds the latency of timers). PLACEHOLDER.</summary>
        public int TickMs = 20;
        /// <summary>
        /// No Welcome within this long of the start ends the process (<see cref="NodeExitTrigger.StartupTimeout"/>, exit code <see cref="ClusterExitCodes.HubUnreachable"/>). 0 = never. It must OUTLAST the time the hub needs to prove the node's predecessor dead: a new process of a
        /// node id is told Busy until the old incarnation has been silent for T_dead (at least 50 s, counted from the hub's own start when the hub restarted too), then needs a connection and an authentication: <see cref="ClusterTiming.MinDeadMs"/> + hub start + authentication
        /// + two reconnect caps is about 74 s, so the default is 120 s. PLACEHOLDER.
        /// </summary>
        public int StartupBudgetMs = 120_000;
        /// <summary>This many refusals in a row (Version or Auth) with no connection in between end the process (<see cref="NodeTerminalKind.RefusedByHub"/>): a restart loop would only hammer the hub. 0 = never.</summary>
        public int RefusalLimit = 5;
        /// <summary>
        /// A reply that NOBODY authenticated (the hub's key does not verify, a one-byte "reject" or "outdated", noise) is no evidence about the hub: anyone on the path, or whoever answers while the hub restarts, can send it without holding a single key. It is treated like no answer (the node
        /// backs off and tries again, with a security log line and a counter). Only a run of such replies this long, with no connection in between, ends the process (<see cref="NodeTerminalKind.PinMismatch"/>): a key rotation nobody announced looks exactly like that.
        /// 0 = end it at once (the old behaviour). PLACEHOLDER.
        /// </summary>
        public int UnauthenticatedVerdictLimitMs = 600_000;

        // ---------------------------------------------------------------- call budgets (0 = derived from the announced timing)
        /// <summary>How long a renewal or a header read may take in all (waiting for the link included). 0 = 2 x T_rpc (one try, one resolve).</summary>
        public int ControlCallBudgetMs;
        /// <summary>How long a write (save, release, hand-off, grant) may take in all. 0 = T_freeze - T_renew - pump (the hub-restart tolerance, 20 s by default): a hub that restarts within it costs no save.</summary>
        public int WriteCallBudgetMs;
        /// <summary>
        /// How long an unanswered request whose caller has given up is still resolved in the background (then forgotten: the session layer reconciles by reading). 0 = T_lease. Keep it much longer than the time a request can wait in the link's own send queue
        /// (a stalled write ends the link after <see cref="SecureTcpOptions.WriteTimeoutMs"/>): forgetting an orphan acknowledges its id, and a request that reaches the hub after that is refused there as a replay (it never runs, but the hub counts it).
        /// </summary>
        public int OrphanTtlMs;

        // ---------------------------------------------------------------- bounded queues (an attacker or a stuck hub must not grow memory)
        /// <summary>Requests waiting for the link (count and estimated bytes) while it is down or busy.</summary>
        public int MaxQueuedCalls = 1024;
        public long MaxQueuedCallBytes = 32L * 1024 * 1024;
        /// <summary>Requests the hub has not answered yet (at most <see cref="ClusterLimits.MaxOutstandingRequestsPerLink"/>: the hub's own cap).</summary>
        public int MaxInFlight = 128;
        /// <summary>Requests whose caller has given up and whose fate is still being resolved.</summary>
        public int MaxOrphans = 256;
        /// <summary>Complete messages read from the hub and not processed yet; over either bound the link is closed (a hub that floods the node).</summary>
        public int MaxInboundMessages = 4096;
        public long MaxInboundBytes = 16L * 1024 * 1024;
        /// <summary>Messages the application handed over and the link has not taken yet (client frames, run reports): over a bound they are refused, never queued without limit.</summary>
        public int MaxOutboundMessages = 4096;
        public long MaxOutboundBytes = 16L * 1024 * 1024;
        /// <summary>Events waiting for <see cref="NodeAgent.Pump"/>: client frames by bytes, everything else by count; over a bound the event is dropped and counted (control events: the link is closed).</summary>
        public int MaxEventMessages = 8192;
        public long MaxEventBytes = 16L * 1024 * 1024;
        /// <summary>Client connections the relay tracks (the node report carries at most <see cref="ClusterLimits.MaxReportSessions"/> sessions).</summary>
        public int MaxClients = 4096;
        /// <summary>Per client connection, a backstop for the hub's own guards: frames and bytes per second (a token bucket of twice that). PLACEHOLDERS.</summary>
        public int ClientFramesPerSecond = 200;
        public int ClientBytesPerSecond = 512 * 1024;
        /// <summary>How often <see cref="NodeAgent.Pump"/> refreshes the snapshots (load, report) the link thread reads, in milliseconds.</summary>
        public int SnapshotRefreshMs = 250;
        /// <summary>
        /// Characters whose last proof of authority and recent write nonces <see cref="RemoteCharacterDatabase"/> remembers (the freeze rule's input and the two-writer check). Bounded against invented keys: past it the least recently touched eighth is forgotten.
        /// It must hold every character the node can play at once (<see cref="MaxClients"/>), and every renewal and save touches its entry, so only characters nobody has renewed for a long time are ever forgotten.
        /// </summary>
        public int MaxTrackedCharacters = 16384;

        /// <summary>What is wrong with these options (empty = usable). Texts never echo a value that could be a secret.</summary>
        public List<string> Validate()
        {
            var problems = new List<string>();
            if (Hubs == null || Hubs.Count == 0)
                problems.Add("no hub endpoint is configured");
            if (PinnedHubKeys == null || PinnedHubKeys.Count == 0)
                problems.Add("no pinned hub key is configured (a node never trusts a key on first use)");
            else
                foreach (byte[] k in PinnedHubKeys)
                    if (k == null || k.Length != Curve25519.KeySize)
                    {
                        problems.Add("a pinned hub key is not 32 bytes");
                        break;
                    }
            if (Credentials == null)
                problems.Add("no node credentials provider is configured");
            if (!string.IsNullOrEmpty(NodeId) && !NodeIds.IsNodeId(NodeId))
                problems.Add("the node id is not valid");
            if (!NodeIds.IsBuildId(BuildId ?? ""))
                problems.Add("the build id is not valid");
            if (!string.IsNullOrEmpty(IncarnationId) && !NodeIds.IsIncarnation(IncarnationId))
                problems.Add("the incarnation id is not 32 lower-case hex digits");
            if (Transport == null)
                problems.Add("no transport options");
            else
            {
                try
                {
                    SecureTcpOptions t = Transport.Clone();
                    t.BuildId = BuildId ?? "";
                    t.Validate();
                    if (t.MaxMessageBytes != ClusterLimits.MaxMessageBytes)
                        problems.Add("the transport's message limit must be the link profile's (" + ClusterLimits.MaxMessageBytes.ToString(CultureInfo.InvariantCulture) + ")");
                    // the node hands a non-control message to the link only while half of the send queue is free (so that a burst can never make the transport close the link): a queue that cannot even hold two largest messages would starve every big save
                    if (t.MaxSendQueueBytes < 2L * ClusterLimits.MaxMessageBytes)
                        problems.Add("the transport's send queue must hold at least two largest messages (" + (2L * ClusterLimits.MaxMessageBytes).ToString(CultureInfo.InvariantCulture) + " bytes)");
                }
                catch (ArgumentException e)
                {
                    problems.Add(e.Message);
                }
            }
            if (Timing == null)
                problems.Add("no timing");
            else
                foreach (TimingViolation v in Timing.Validate())
                    problems.Add("timing " + v.Rule);
            if (TickMs < 1 || TickMs > 1000)
                problems.Add("TickMs must be 1 to 1000");
            if (StartupBudgetMs < 0)
                problems.Add("StartupBudgetMs must not be negative");
            if (RefusalLimit < 0)
                problems.Add("RefusalLimit must not be negative");
            if (UnauthenticatedVerdictLimitMs < 0)
                problems.Add("UnauthenticatedVerdictLimitMs must not be negative");
            if (ControlCallBudgetMs < 0 || WriteCallBudgetMs < 0 || OrphanTtlMs < 0)
                problems.Add("a call budget must not be negative");
            if (MaxQueuedCalls < 1 || MaxQueuedCallBytes < 1024)
                problems.Add("the request queue bounds are too small");
            if (MaxInFlight < 1 || MaxInFlight > ClusterLimits.MaxOutstandingRequestsPerLink)
                problems.Add("MaxInFlight must be 1 to " + ClusterLimits.MaxOutstandingRequestsPerLink.ToString(CultureInfo.InvariantCulture));
            if (MaxOrphans < 0 || MaxOrphans > 4096)
                problems.Add("MaxOrphans must be 0 to 4096");
            if (MaxInboundMessages < 16 || MaxInboundBytes < 4L * ClusterLimits.MaxMessageBytes)
                problems.Add("the inbound bounds must hold at least four largest messages and 16 messages");
            if (MaxOutboundMessages < 16 || MaxOutboundBytes < 1024 * 1024)
                problems.Add("the outbound bounds are too small");
            if (MaxEventMessages < 64 || MaxEventBytes < 1024 * 1024)
                problems.Add("the event bounds are too small");
            if (MaxClients < 1 || MaxClients > ClusterLimits.MaxReportSessions)
                problems.Add("MaxClients must be 1 to " + ClusterLimits.MaxReportSessions.ToString(CultureInfo.InvariantCulture));
            if (ClientFramesPerSecond < 1 || ClientBytesPerSecond < 1024)
                problems.Add("the per-client budgets are too small");
            if (SnapshotRefreshMs < 1)
                problems.Add("SnapshotRefreshMs must be positive");
            if (MaxTrackedCharacters < 16 || MaxTrackedCharacters < MaxClients)
                problems.Add("MaxTrackedCharacters must be at least 16 and at least MaxClients");
            return problems;
        }

        /// <summary>The call budget of an operation, derived from <paramref name="timing"/> unless overridden (see the fields).</summary>
        public int CallBudgetMs(RpcOp op, ClusterTiming timing)
        {
            ClusterTiming t = timing ?? Timing;
            bool control = op == RpcOp.RenewLease || op == RpcOp.GetCharacterHeader;
            if (control)
                return ControlCallBudgetMs > 0 ? ControlCallBudgetMs : (int)Math.Min(int.MaxValue / 2, 2L * t.RpcMs);
            if (WriteCallBudgetMs > 0)
                return WriteCallBudgetMs;
            return (int)Math.Max(2L * t.RpcMs, Math.Min(int.MaxValue / 2, t.RestartToleranceMs));
        }

        public NodeOptions Clone()
        {
            var c = (NodeOptions)MemberwiseClone();
            c.Hubs = new List<NodeEndpoint>(Hubs ?? new List<NodeEndpoint>());
            c.PinnedHubKeys = new List<byte[]>();
            if (PinnedHubKeys != null)
                foreach (byte[] k in PinnedHubKeys)
                    c.PinnedHubKeys.Add(k == null ? null : (byte[])k.Clone());
            c.Transport = Transport?.Clone();
            c.Timing = Timing?.Clone();
            return c;
        }
    }
}
#endif
