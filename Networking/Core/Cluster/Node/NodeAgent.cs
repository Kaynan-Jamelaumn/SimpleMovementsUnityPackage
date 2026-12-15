#if SM_CLUSTER
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using GameNet.Diagnostics;
using GameNet.Persistence;
using GameNet.Security;

namespace GameNet.Cluster
{
    /// <summary>
    /// The node's side of the cluster in one object: a <see cref="HubClient"/> (the link thread), the request machine (<see cref="RpcClient"/>), the character database a <c>SessionManager</c> uses (<see cref="Database"/>), the blind account relay
    /// (<see cref="Gateway"/>), the node's identity as the hub assigned it, the state, and every event the game must react to.
    /// <para><b>Start-up.</b> <c>new NodeAgent(options)</c> validates everything (no pinned key, no credentials, an inconsistent timing: an <see cref="ArgumentException"/> that never echoes a secret), <see cref="Start"/> starts the link thread, <see cref="WaitForWelcome"/> (or the
    /// <see cref="LinkChanged"/> event) says when the hub accepted the node: <see cref="Identity"/> is then the host identity to hand to the session manager (in cluster mode it does not register itself):
    /// <c>SessionManager.Adopt(agent.Database, agent.Identity, null, agent.CreatePersistenceOptions(), agent.Clock, executor)</c>, where <see cref="CreatePersistenceOptions"/> gives it the timing the hub announced (T_lease, T_renew, T_freeze = 0.8 x T_lease),
    /// <see cref="Clock"/> makes the session layer and the link measure time on the SAME monotonic clock, and the executor must be a pool (<c>ISessionExecutor</c>): <see cref="Database"/> calls block their caller until the hub answers.</para>
    /// <para><b>Every frame.</b> Call <see cref="Pump"/> on the main thread: it raises, in order, the events of the link thread (<see cref="LinkChanged"/>, <see cref="Fenced"/>, <see cref="Terminal"/>, <see cref="ShutdownRequested"/>, <see cref="ReleaseCharacterRequested"/>,
    /// <see cref="TransferResolved"/>, <see cref="PrepareRun"/>, <see cref="CloseRun"/>, <see cref="PolicyChanged"/>, <see cref="Corruption"/>, <see cref="Rejected"/>) and the gateway's (<see cref="RemoteAccountGateway.SendToClient"/>, <see cref="RemoteAccountGateway.Event"/>), and refreshes
    /// the snapshots the link thread reads (the heartbeat's load, the node report). <b>No callback ever runs on a thread this agent owns.</b></para>
    /// <para><b>Terminal events</b> (<see cref="Fenced"/>: Fenced or Revoked; <see cref="Terminal"/>: every event that ends the link for good) carry a <see cref="NodeExitPlan"/> (<see cref="NodeExitPolicy"/>): exit code, freeze, kick, flush. After a fence the agent NEVER registers again in place.</para>
    /// <para>Threading: every property and <see cref="State"/> may be read from any thread at any time; <see cref="Database"/> methods block their caller (pool threads only).</para>
    /// </summary>
    public sealed class NodeAgent : IDisposable
    {
        private readonly NodeOptions options;
        private readonly NodeCredentials credentials;
        private readonly string incarnation;
        private readonly IMonotonicClock clock;
        private readonly SMLog log;
        private readonly LogLimiter limiter;
        private readonly IMetrics metrics;
        private readonly RpcClient rpc;
        private readonly HubClient hub;
        private readonly RemoteCharacterDatabase database;
        private readonly RemoteAccountGateway gateway;
        private readonly IGauge frozenGauge;
        private readonly object corruptionGate = new object();
        private readonly Queue<NodeCorruption> corruptions = new Queue<NodeCorruption>();
        private HostIdentity identity;
        private volatile NodeExitPlan exitPlan;
        private volatile bool drainRequested;
        private volatile bool maintenanceRequested;
        private volatile bool disposed;
        // the hub's policy: a SNAPSHOT numbered by the hub instance that sent it (a restarted hub numbers from 1 again). It belongs to ONE LINK: every new link starts from the default (see OnLinkUp)
        private ulong policySeq;
        private volatile NodePolicy policy;
        private volatile HashSet<string> banned = new HashSet<string>(StringComparer.Ordinal);
        private long lastSnapshotMs;
        private volatile Func<NodeSnapshot> snapshotProvider;

        // ---- raised from Pump (the caller's thread)
        /// <summary>The link came up or went down.</summary>
        public event Action<NodeLinkChange> LinkChanged;
        /// <summary>TERMINAL: the hub fenced or revoked the node. Freeze, kick, store nothing, exit (see <see cref="NodeExitPlan"/>). Raised once, before <see cref="Terminal"/>.</summary>
        public event Action<NodeTerminalEvent> Fenced;
        /// <summary>TERMINAL: the link ended for good for any reason (including a fence).</summary>
        public event Action<NodeTerminalEvent> Terminal;
        /// <summary>A connection attempt the hub refused (Version, Auth, Busy, Maintenance...).</summary>
        public event Action<NodeRejection> Rejected;
        /// <summary>The hub asked the node to drain, to take no new players, or announced its own restart (the plan says what to do).</summary>
        public event Action<NodeShutdownRequest> ShutdownRequested;
        /// <summary>Takeover: capture the character, close its session (kicking the old connection) and release it (the release is the acknowledgement).</summary>
        public event Action<NodeReleaseRequest> ReleaseCharacterRequested;
        /// <summary>How a redirect that began on this node ended: hand it to <c>SessionManager.TransferResolved(transferId, outcome)</c>.</summary>
        public event Action<NodeTransferResolved> TransferResolved;
        /// <summary>A run was allocated on this dungeon node (R3).</summary>
        public event Action<LinkPrepareRun> PrepareRun;
        public event Action<string> CloseRun;
        /// <summary>
        /// The policy in force changed: a snapshot newer than the last one (maintenance, draining, banned pseudonyms), or the fall back to the default (<see cref="NodePolicy.Seq"/> 0, everything off) that every new link starts with when a policy was in force before: the hub
        /// pushes what differs from the default right after the Welcome, so a node that stays in maintenance hears "off" and "on" again within a moment.
        /// </summary>
        public event Action<NodePolicy> PolicyChanged;
        /// <summary>Two writers on one character (see <see cref="NodeCorruption"/>): treat the session as lost and alarm.</summary>
        public event Action<NodeCorruption> Corruption;

        /// <summary>Validates the options and builds the agent, or returns false with the problems (which never echo a secret). The link is not started.</summary>
        public static bool TryCreate(NodeOptions options, out NodeAgent agent, out List<string> problems, IMonotonicClock clock = null)
        {
            agent = null;
            problems = new List<string>();
            if (options == null)
            {
                problems.Add("no options");
                return false;
            }
            problems.AddRange(options.Validate());
            NodeCredentials creds = null;
            if (problems.Count == 0)
            {
                if (!options.Credentials.TryGet(out creds, out string problem))
                    problems.Add(string.IsNullOrEmpty(problem) ? "the node credentials could not be read" : problem);
                else
                {
                    if (!string.IsNullOrEmpty(options.NodeId) && !string.Equals(options.NodeId, creds.NodeId, StringComparison.Ordinal))
                        problems.Add("the configured node id differs from the one in the credentials");
                    if (options.Role != NodeRole.None && options.Role != creds.Role)
                        problems.Add("the configured role differs from the one in the credentials");
                    if (options.Serial != 0 && options.Serial != creds.Serial)
                        problems.Add("the configured serial differs from the one in the credentials");
                    if (creds.Role == NodeRole.None)
                        problems.Add("the credentials name no role");
                }
            }
            if (problems.Count > 0)
                return false;
            agent = new NodeAgent(options, creds, clock);
            return true;
        }

        public NodeAgent(NodeOptions options, IMonotonicClock clock = null)
            : this(Check(options, out NodeCredentials c), c, clock)
        {
        }

        private static NodeOptions Check(NodeOptions options, out NodeCredentials credentials)
        {
            if (!TryCreateCredentials(options, out credentials, out string problem))
                throw new ArgumentException(problem);
            return options;
        }

        private static bool TryCreateCredentials(NodeOptions options, out NodeCredentials credentials, out string problem)
        {
            credentials = null;
            if (options == null)
            {
                problem = "no options";
                return false;
            }
            List<string> problems = options.Validate();
            if (problems.Count > 0)
            {
                problem = "The node options are not usable: " + string.Join("; ", problems);
                return false;
            }
            if (!options.Credentials.TryGet(out credentials, out string p))
            {
                problem = "The node credentials could not be loaded: " + (string.IsNullOrEmpty(p) ? "unknown problem" : p);
                return false;
            }
            if ((!string.IsNullOrEmpty(options.NodeId) && !string.Equals(options.NodeId, credentials.NodeId, StringComparison.Ordinal)) || (options.Role != NodeRole.None && options.Role != credentials.Role)
                || (options.Serial != 0 && options.Serial != credentials.Serial) || credentials.Role == NodeRole.None)
            {
                problem = "The node id, role or serial of the options differ from the credentials.";
                return false;
            }
            problem = "";
            return true;
        }

        private NodeAgent(NodeOptions options, NodeCredentials credentials, IMonotonicClock clock)
        {
            this.options = options.Clone();
            this.credentials = credentials;
            this.clock = clock ?? StopwatchMonotonicClock.Instance;
            IRandomSource rng = this.options.Random ?? SystemRandom.Instance;
            incarnation = string.IsNullOrEmpty(this.options.IncarnationId) ? NodeIds.NewIncarnationId(rng) : this.options.IncarnationId;
            log = new SMLog(this.options.LogSink, "node");
            limiter = new LogLimiter();
            metrics = this.options.Metrics ?? NullMetrics.Instance;
            frozenGauge = metrics.Gauge("sm_node_frozen_players", "Players the node has frozen because their lease was not confirmed within T_freeze");
            frozenGauge.Set(0);
            LinkRole linkRole = LinkAcl.FromNodeRole(credentials.Role);
            rpc = new RpcClient(this.options, linkRole, this.clock, log.Child("rpc"), limiter, metrics);
            hub = new HubClient(this.options, credentials, incarnation, rpc, this.clock, log.Child("link"), limiter, metrics, rng);
            database = new RemoteCharacterDatabase(rpc, () => Identity, this.options, this.clock, OnCorruption, log.Child("db"), limiter, metrics);
            gateway = new RemoteAccountGateway(hub, this.options, this.options.PinnedHubKeys[0], credentials.Role, this.clock, log.Child("gateway"), limiter, metrics);
            hub.LinkUp += OnLinkUp;
            hub.LinkDown += OnLinkDown;
            hub.Rejected += n => Rejected?.Invoke(n);
            hub.Terminal += OnTerminal;
            hub.ShutdownRequested += OnShutdown;
            hub.MessageReceived += OnMessage;
            hub.OnGatewayEventReceived = gateway.NoteGatewayEvent;
        }

        // =============================================================== identity, state, timing
        public string NodeId => credentials.NodeId;

        public NodeRole Role => credentials.Role;

        /// <summary>The random id of this process start (128 bits, made once).</summary>
        public string IncarnationId => incarnation;

        /// <summary>
        /// The monotonic clock of this node (the one every interval of the node uses: the freeze rule, the call budgets, the backoff). Hand it to <c>SessionManager.Adopt</c> so that the session layer and the link measure time on the SAME clock (a test injects a manual one).
        /// </summary>
        public IMonotonicClock Clock => clock;

        /// <summary>This process as the hub knows it, or null until the first Welcome. The generation is the hub's: it never changes in this process (anything else is a fence).</summary>
        public HostIdentity Identity
        {
            get
            {
                HostIdentity id = Volatile.Read(ref identity);
                if (id != null)
                    return id;
                ulong g = hub.Generation;
                if (g == 0 || g > long.MaxValue)
                    return null;
                id = new HostIdentity(credentials.NodeId, (long)g, incarnation);
                return Interlocked.CompareExchange(ref identity, id, null) ?? id;
            }
        }

        public bool TryGetIdentity(out HostIdentity value)
        {
            value = Identity;
            return value != null;
        }

        /// <summary>
        /// The state of the node (readable from any thread at any time; it does not wait for Pump). See <see cref="NodeState"/>. A terminal event wins over everything: <see cref="NodeState.Fenced"/> after a fence or revocation, <see cref="NodeState.Stopping"/> after any other terminal event or a dispose.
        /// </summary>
        public NodeState State
        {
            get
            {
                if (disposed)
                    return NodeState.Stopping;
                if (hub.IsTerminal)
                    return hub.TerminalTrigger == NodeExitTrigger.Fenced || hub.TerminalTrigger == NodeExitTrigger.Revoked ? NodeState.Fenced : NodeState.Stopping;
                switch (hub.State)
                {
                    case HubClientState.Live:
                        return NodeState.Live;
                    case HubClientState.Connecting:
                        return hub.EverLive ? NodeState.Degraded : NodeState.Authenticating;
                    case HubClientState.Backoff:
                        return hub.EverLive ? NodeState.Degraded : NodeState.Connecting;
                    case HubClientState.Terminal:
                    case HubClientState.Disposed:
                        return NodeState.Stopping;
                    default:
                        return NodeState.Connecting;
                }
            }
        }

        /// <summary>The timing the hub announced in the last Welcome (the node's view: see <see cref="ClusterTiming.ForNode"/>), or the configured one before.</summary>
        public ClusterTiming Timing => rpc.Timing.Clone();

        /// <summary>T_freeze in milliseconds: the node stops acting on a character this long after it SENT the request that last proved its authority.</summary>
        public long FreezeMs => rpc.Timing.FreezeMs;

        /// <summary>The persistence options that match the hub's announced timing: lease time to live = T_lease, renew interval = T_renew, freeze threshold = T_freeze, a drift allowance from the budget, the redirect and transfer lifetimes.</summary>
        public PersistenceOptions CreatePersistenceOptions()
        {
            ClusterTiming t = rpc.Timing;
            var p = new PersistenceOptions
            {
                LeaseTtlMs = t.LeaseMs,
                RenewIntervalMs = t.RenewMs,
                FreezeThresholdMs = t.FreezeMs,
                DriftAllowanceMs = t.SkewAllowanceMs + t.PumpMs,
                RedirectTtlMs = t.RedirectTtlMs,
                TransferTtlMs = t.TransferTtlMs,
            };
            List<string> problems = p.Validate();
            if (problems.Count > 0)
                throw new InvalidOperationException("The announced timing does not make safe persistence options: " + string.Join("; ", problems));
            return p;
        }

        /// <summary>The hub client (the link thread's owner): its queues and counters.</summary>
        public HubClient Hub => hub;

        /// <summary>The request machine.</summary>
        public RpcClient Rpc => rpc;

        /// <summary>The <see cref="INodeDatabase"/> for <c>SessionManager.Adopt</c>. Its methods BLOCK their caller: pool threads only.</summary>
        public RemoteCharacterDatabase Database => database;

        /// <summary>The blind account relay (an <see cref="GameNet.Accounts.IAccountGateway"/>).</summary>
        public RemoteAccountGateway Gateway => gateway;

        /// <summary>The plan of the most recent terminal event or of a drain (null when there is none).</summary>
        public NodeExitPlan ExitPlan => exitPlan;

        /// <summary>The hub asked this node to drain with <c>Shutdown{Drain}</c> (flush and exit: see <see cref="ExitPlan"/>). A DRAINING flag of the policy is not that: it only stops new players (<see cref="Policy"/>, <see cref="AcceptsNewPlayers"/>).</summary>
        public bool DrainRequested => drainRequested;

        /// <summary>The hub sent <c>Shutdown{Maintenance}</c> (sticky for this process). The hub's own way to say it is a <see cref="Policy"/> with maintenance on (and later off again).</summary>
        public bool MaintenanceRequested => maintenanceRequested;

        /// <summary>
        /// The policy snapshot in force: null while it is the default (before the hub says one, and again on EVERY new link until the hub says one: it tells a node that connects only what differs from the defaults, and a restarted hub numbers its snapshots from 1 again).
        /// Within one link a snapshot with a higher number replaces the one before; <see cref="NodePolicy.Maintenance"/> and <see cref="NodePolicy.Draining"/> stop new players (<see cref="AcceptsNewPlayers"/>), <see cref="NodePolicy.Banned"/> is what <see cref="IsBanned"/> answers.
        /// </summary>
        public NodePolicy Policy => policy;

        /// <summary>Is this pseudonym banned by the hub's last policy?</summary>
        public bool IsBanned(string pseudonym) => pseudonym != null && banned.Contains(pseudonym);

        /// <summary>May this node take a new player now (a fixed reason when not: the flows answer the client at once)?</summary>
        public bool AcceptsNewPlayers(out LinkEnterReason reason)
        {
            reason = LinkEnterReason.Ok;
            if (disposed || hub.IsTerminal)
            {
                reason = LinkEnterReason.Failed;
                return false;
            }
            NodePolicy p = policy;
            if (drainRequested || maintenanceRequested || (p != null && (p.Maintenance || p.Draining)))
            {
                // the wire has one word for "not now" (a drain, a maintenance: the hub says the words)
                reason = LinkEnterReason.Maintenance;
                return false;
            }
            if (!hub.IsLive)
            {
                reason = LinkEnterReason.Failed;
                return false;
            }
            return true;
        }

        // =============================================================== control
        /// <summary>
        /// Starts the link thread. When a <see cref="SnapshotProvider"/> is set it is asked ONCE here, on the caller's thread, so that the node report of the first link says what the application holds already (a restarted game server that restores
        /// players before it connects must not report an empty node); the later refreshes happen in <see cref="Pump"/>.
        /// </summary>
        public void Start()
        {
            RefreshSnapshot(clock.NowMs);
            hub.Start();
        }

        /// <summary>Blocks until the hub accepted the node (the identity is then available), the link ended for good, or the time is up. For start-up (never from a frame).</summary>
        public bool WaitForWelcome(int timeoutMs) => hub.WaitLive(timeoutMs);

        /// <summary>Replaces the picture of what the node holds, its capacity and its load (used by the next heartbeat and node report). Any thread.</summary>
        public void SetSnapshot(NodeSnapshot snapshot) => hub.SetSnapshot(snapshot);

        /// <summary>A function <see cref="Pump"/> calls (at most every <see cref="NodeOptions.SnapshotRefreshMs"/>) to refresh the snapshot, so that the link thread never calls the application.</summary>
        public Func<NodeSnapshot> SnapshotProvider
        {
            get => snapshotProvider;
            set => snapshotProvider = value;
        }

        /// <summary>
        /// Raises the pending events on the CALLER's thread (the main thread) and refreshes the snapshots. Call it from ONE thread, every frame: idle it costs well under a microsecond and allocates nothing (measured: <c>ClusterNodeAuditTests</c>).
        /// A handler may call anything on the agent, <see cref="Dispose"/> included. Returns how many events were raised.
        /// </summary>
        public int Pump()
        {
            int n = hub.Pump();
            NodeCorruption c;
            while (TryDequeueCorruption(out c))
            {
                n++;
                try
                {
                    Corruption?.Invoke(c);
                }
                catch (Exception e)
                {
                    limiter.Write(log, LogLevel.Error, "handler-fault", "a corruption handler threw", "type", e.GetType().Name);
                }
            }
            long now = clock.NowMs;
            if (now - lastSnapshotMs >= options.SnapshotRefreshMs)
                RefreshSnapshot(now);
            frozenGauge.Set(database.CountFrozen(now, rpc.Timing.FreezeMs));
            gateway.Pump();
            return n;
        }

        /// <summary>Asks the snapshot provider (the caller's thread) and hands the answer to the link thread. A provider that throws is logged and ignored: the link keeps the last picture.</summary>
        private void RefreshSnapshot(long now)
        {
            Func<NodeSnapshot> provider = snapshotProvider;
            if (provider == null)
                return;
            lastSnapshotMs = now;
            try
            {
                hub.SetSnapshot(provider());
            }
            catch (Exception e)
            {
                limiter.Write(log, LogLevel.Error, "snapshot-fault", "the snapshot provider threw", "type", e.GetType().Name);
            }
        }

        /// <summary>A dungeon node tells the hub it accepted <see cref="PrepareRun"/> (the ack of the allocation). Kept for the next link when there is none (a hub restart must not lose it).</summary>
        public HubSendResult ReportRunReady(string runId) => hub.Send(new LinkRunReady(runId), true);

        /// <summary>A dungeon node tells the hub a run is over (the hub closes it and frees its capacity). Kept for the next link when there is none.</summary>
        public HubSendResult ReportRunEnded(string runId, RunEndKind how) => hub.Send(new LinkRunEnded(runId, how), true);

        /// <summary>
        /// City only: ask the hub for a dungeon run (spec O2). Blocks the caller (pool thread only) for at most the write budget. The same share key returns the SAME run until it closes, so a repeat after <see cref="RunAllocation.OutcomeUnknown"/> is safe.
        /// </summary>
        public RunAllocation AllocateRun(string shareKey, string presetKey, IReadOnlyList<string> members)
        {
            RpcAllocateRun body;
            try
            {
                body = new RpcAllocateRun(shareKey, presetKey, members);
            }
            catch (ProtocolException)
            {
                return new RunAllocation(false, AllocateOutcome.Refused, AllocateRefusal.BadPreset, "", "", false);
            }
            RpcCallResult r = rpc.Execute(body, options.CallBudgetMs(RpcOp.AllocateRun, rpc.Timing), null);
            switch (r.End)
            {
                case RpcCallEnd.Executed:
                    if (r.Response.Status == DbStatus.Ok)
                    {
                        var a = (RpcAllocateRunResult)r.Response.Body;
                        return new RunAllocation(true, a.Outcome, a.Refusal, a.RunId, a.DestNodeId, false);
                    }
                    return new RunAllocation(false, AllocateOutcome.Unknown, AllocateRefusal.None, "", "", false);
                case RpcCallEnd.Unknown:
                    return new RunAllocation(false, AllocateOutcome.Unknown, AllocateRefusal.None, "", "", true);
                case RpcCallEnd.NotRun:
                    if (r.NotRunOutcome == RpcOutcome.Refused && (r.Refuse == RefuseReason.Draining || r.Refuse == RefuseReason.Maintenance))
                        return new RunAllocation(true, AllocateOutcome.Refused, r.Refuse == RefuseReason.Draining ? AllocateRefusal.Draining : AllocateRefusal.Maintenance, "", "", false);
                    return new RunAllocation(false, AllocateOutcome.Unknown, AllocateRefusal.None, "", "", false);
                default:
                    return new RunAllocation(false, AllocateOutcome.Unknown, AllocateRefusal.None, "", "", false);
            }
        }

        public void Dispose()
        {
            if (disposed)
                return;
            disposed = true;
            hub.Dispose();
            gateway.Dispose();
            frozenGauge.Set(0);
        }

        // =============================================================== events of the link thread (raised from Pump)
        private void OnLinkUp(NodeLinkChange change)
        {
            // EVERY link starts from the DEFAULT policy. The hub tells a node that connects only what DIFFERS from the defaults (a maintenance, a drain or a ban in force: NodeRegistry.PushPolicyIfNeeded) and pushes a change only to the nodes that are connected at that
            // moment, so what this node remembers from an earlier link may be stale: a maintenance that ended while the node was away is never told to it again (a node that kept the old flags would refuse players for ever), a ban that was lifted likewise. A hub that
            // RESTARTED numbers its policies from 1 again (a node that kept the old numbers would ignore every snapshot of the new instance numbered below them): the same reset covers it. The hub's push, when there is one, comes right after the Welcome and is applied
            // after this reset (the link thread queues the link-up first, and Pump hands the events out in order).
            NodePolicy before = policy;
            policySeq = 0;
            policy = null;
            banned = new HashSet<string>(StringComparer.Ordinal);
            Raise(LinkChanged, change);
            if (before != null && (before.Maintenance || before.Draining || before.Banned.Count > 0))
            {
                log.Info("a new link starts from the default policy (the hub pushes what differs from it)");
                Raise(PolicyChanged, new NodePolicy(0, false, false, Array.Empty<string>()));
            }
        }

        private void OnLinkDown(NodeLinkChange change)
        {
            gateway.OnLinkDown(change.LinkSeq);
            Raise(LinkChanged, change);
        }

        private void OnTerminal(NodeTerminalEvent e)
        {
            exitPlan = e.Plan;
            if (e.Trigger == NodeExitTrigger.Fenced || e.Trigger == NodeExitTrigger.Revoked)
                Raise(Fenced, e);
            Raise(Terminal, e);
        }

        private void OnShutdown(NodeShutdownRequest request)
        {
            if (request.Reason == ShutdownReason.Drain)
            {
                drainRequested = true;
                exitPlan = request.Plan;
            }
            else if (request.Reason == ShutdownReason.Maintenance)
                maintenanceRequested = true;
            Raise(ShutdownRequested, request);
        }

        private void OnMessage(ClusterMessage message)
        {
            switch (message)
            {
                case LinkReleaseCharacter release:
                    Raise(ReleaseCharacterRequested, new NodeReleaseRequest(release.CharacterId, release.Epoch));
                    break;
                case LinkTransferResolved resolved:
                    Raise(TransferResolved, new NodeTransferResolved(resolved.TransferId, resolved.CharacterId, resolved.Outcome));
                    break;
                case LinkPrepareRun prepare:
                    if (credentials.Role != NodeRole.Dungeon)
                    {
                        limiter.Write(log, LogLevel.Security, "run-role", "the hub sent a run to a node that does not host runs: ignored");
                        break;
                    }
                    Raise(PrepareRun, prepare);
                    break;
                case LinkCloseRun close:
                    if (credentials.Role == NodeRole.Dungeon)
                        Raise(CloseRun, close.RunId);
                    break;
                case LinkPolicy policy:
                    if (policy.Seq <= policySeq)
                        break;
                    policySeq = policy.Seq;
                    banned = new HashSet<string>(policy.Banned, StringComparer.Ordinal);
                    var applied = new NodePolicy(policy.Seq, policy.Maintenance, policy.Draining, policy.Banned);
                    this.policy = applied;
                    log.Info("the hub sent a new policy", "seq", applied.Seq.ToString(CultureInfo.InvariantCulture), "maintenance", applied.Maintenance ? "on" : "off", "draining", applied.Draining ? "on" : "off",
                        "banned", applied.Banned.Count.ToString(CultureInfo.InvariantCulture));
                    Raise(PolicyChanged, applied);
                    break;
                case LinkToClient toClient:
                    gateway.Deliver(toClient);
                    break;
                case LinkGatewayEvent gatewayEvent:
                    gateway.Deliver(gatewayEvent);
                    break;
            }
        }

        private void Raise<T>(Action<T> handlers, T arg)
        {
            if (handlers == null)
                return;
            foreach (Delegate d in handlers.GetInvocationList())
            {
                try
                {
                    ((Action<T>)d)(arg);
                }
                catch (Exception e)
                {
                    limiter.Write(log, LogLevel.Error, "handler-fault", "an event handler threw", "type", e.GetType().Name);
                }
            }
        }

        private void OnCorruption(NodeCorruption c)
        {
            lock (corruptionGate)
            {
                if (corruptions.Count < 1024)
                    corruptions.Enqueue(c);
            }
        }

        private bool TryDequeueCorruption(out NodeCorruption c)
        {
            lock (corruptionGate)
            {
                if (corruptions.Count > 0)
                {
                    c = corruptions.Dequeue();
                    return true;
                }
            }
            c = null;
            return false;
        }
    }
}
#endif
