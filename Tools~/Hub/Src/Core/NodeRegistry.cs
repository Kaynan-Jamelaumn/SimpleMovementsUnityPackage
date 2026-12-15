using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using GameNet.Cluster;
using GameNet.Diagnostics;
using GameNet.Persistence;
using GameNet.Security;

namespace GameNet.Hub
{
    /// <summary>
    /// What the hub thinks of a node's life (spec I). <see cref="Live"/>: an open link and a message within T_suspect. <see cref="Suspect"/>: silent for 3 x T_hb (or its link is down and it is not dead yet): the hub stops PLACING there, nothing destructive.
    /// <see cref="Dead"/>: silent for T_dead: only now may the next registration of that node id bump a generation. <b>Dead alone never bumps a generation and never kills anything</b>; a message revives the node.
    /// </summary>
    public enum NodeLiveness
    {
        Live = 0,
        Suspect = 1,
        Dead = 2,
    }

    /// <summary>The registry's memory of ONE node id (bounded by the allow-list: only a node that authenticated gets one). Internal: the seams see <see cref="NodeSession"/> and <see cref="NodeInfo"/>.</summary>
    internal sealed class HubNode
    {
        public readonly string NodeId;
        public LinkRole Role;
        public NodeRole TransportRole;
        public uint Serial;
        public volatile string Incarnation = "";
        public long Generation;
        public volatile NodeSession Current;
        public long LastSeenMs;
        public volatile bool Seen;
        public volatile RequestLedger Ledger;
        public volatile bool Frozen;
        public volatile bool Draining;
        /// <summary>The banned pseudonyms (of THIS node) the hub last told it about (the policy is a snapshot: every push repeats the list).</summary>
        public volatile IReadOnlyList<string> Banned = new string[0];
        /// <summary>An operator fenced the host: whatever process held it is dead for certain, so the next registration need not wait.</summary>
        public volatile bool OperatorFenced;
        public StrikeWindow Strikes;
        public TokenBucket ReportBucket;
        public TokenBucket ViolationBucket;
        public TokenBucket HandshakeBucket;
        /// <summary>What this node may make the hub do (write path, priority class, repeated output): the hub's own limits, kept across link flaps.</summary>
        public NodeBudgets Budgets;
        public long FrozenSinceMs;
        /// <summary>The characters a worker is running a request for NOW, on any link of this node (guarded by the database scheduler's gate): one request per character at a time, across a link flap too.</summary>
        public readonly HashSet<string> RunningLanes = new HashSet<string>(StringComparer.Ordinal);

        public HubNode(string nodeId)
        {
            NodeId = nodeId;
        }
    }

    /// <summary>An immutable picture of a node for the seams (placement, status).</summary>
    public sealed class NodeInfo
    {
        public string NodeId { get; internal set; } = "";
        public LinkRole Role { get; internal set; }
        public NodeLiveness State { get; internal set; }
        public long Generation { get; internal set; }
        public string Incarnation { get; internal set; } = "";
        public bool Connected { get; internal set; }
        public ulong NodeSessionId { get; internal set; }
        public bool ReportAccepted { get; internal set; }
        public bool Placeable { get; internal set; }
        public bool Draining { get; internal set; }
        public bool Frozen { get; internal set; }
        public long LastSeenAgeMs { get; internal set; }
        public int ClientCount { get; internal set; }
        public LinkLoad Load { get; internal set; }
        public LinkCapacity Capacity { get; internal set; }
        public string AdvertiseHost { get; internal set; } = "";
        public int AdvertisePort { get; internal set; }
    }

    /// <summary>
    /// ONE authenticated link of a node, as the hub's core and the seams see it: who it is (all of it from the AUTHENTICATED handshake, none of it from a message), what it has said (load, capacity, report), what it holds (client connections) and how to talk to it.
    /// Created when the link opens, closed when it ends; a link flap of the same process gives a NEW session (a new <see cref="Id"/>) with the same <see cref="Incarnation"/> and <see cref="Generation"/>.
    /// </summary>
    public sealed class NodeSession
    {
        private readonly HubContext hub;
        private readonly AuthenticatedNode auth;
        private volatile LinkLoad load;
        private volatile LinkCapacity capacity;
        private volatile bool closed;
        private volatile bool reportAccepted;
        private volatile bool gateOpen;
        private long hubSeq;

        internal HubNode Record { get; }
        internal ulong LastHeartbeatSeq;
        internal long LastFenceCheckMs;
        internal bool ReportSeen;
        internal readonly List<ulong> HeldResolves = new List<ulong>();
        /// <summary>Requests of this link accepted and not finished (queued or running). Touched under the database service's lock.</summary>
        internal int Outstanding;
        internal long QueuedBytes;
        internal int SystemItems;
        internal bool GateTimedOut;

        internal NodeSession(HubContext hub, HubNode record, ILink link, AuthenticatedNode auth, long generation, bool resumed, long welcomeMs)
        {
            this.hub = hub;
            Record = record;
            Link = link;
            this.auth = auth;
            Generation = generation;
            Resumed = resumed;
            WelcomeMs = welcomeMs;
            Role = LinkAcl.FromNodeRole(auth.Role);
            Clients = new ClientTable(hub.Limits.MaxClientConnectionsPerLink, hub.Limits.MaxUnknownClientMessagesPerLink, hub.Limits.MaxClientFramesPerSecondPerLink, hub.Limits.MaxClientBytesPerSecondPerLink, () => hub.Clock.NowMs);
            load = new LinkLoad(0, 0, 0, 0);
            capacity = new LinkCapacity(0, 0);
        }

        /// <summary>The hub-assigned node session id of this link (never reused in a hub process).</summary>
        public ulong Id => Link.LinkId;

        public string NodeId => auth.NodeId;
        /// <summary>The ACL role (exactly one of City, Dungeon, Zone).</summary>
        public LinkRole Role { get; }
        public NodeRole TransportRole => auth.Role;
        public uint Serial => auth.Serial;
        public string Incarnation => auth.IncarnationId;
        /// <summary>The generation the database gave this process (from the authenticated registration, never from a message).</summary>
        public long Generation { get; }
        /// <summary>The same incarnation and generation as before: a link flap, not a new process.</summary>
        public bool Resumed { get; }
        public ILink Link { get; }
        /// <summary>The allow-list entry as it was when the node authenticated (the hub's word on where the node lives).</summary>
        public NodeEntry Entry => auth.Entry;
        /// <summary>The <see cref="AddressKey"/> key of the source address (never the raw address).</summary>
        public string RemoteKey => auth.RemoteKey;
        /// <summary>The hub's clock when the Welcome was sent.</summary>
        public long WelcomeMs { get; }

        public bool IsOpen => !closed && Link.IsOpen;

        internal bool Closed => closed;

        public NodeLiveness State => hub.Registry.Classify(Record, hub.Clock.NowMs);

        /// <summary>The node's last heartbeat load (a hint; ignored for placement until the report is accepted).</summary>
        public LinkLoad Load => load;

        /// <summary>The capacity the node reported (zero until the report is accepted).</summary>
        public LinkCapacity Capacity => capacity;

        /// <summary>The node's report was accepted on this link (once).</summary>
        public bool ReportAccepted => reportAccepted;

        /// <summary>Requests are executed (the report is complete, or its deadline passed and the node is treated as having reported nothing).</summary>
        public bool GateOpen => gateOpen;

        public bool Draining => Record.Draining;

        public bool Frozen => Record.Frozen;

        /// <summary>The ledger of this node incarnation (exactly-once memory).</summary>
        public RequestLedger Ledger => Record.Ledger;

        /// <summary>May the hub place something here? An open link, Live, a report accepted, not draining, not frozen, and the hub accepts nodes.</summary>
        public bool Placeable => IsOpen && reportAccepted && !Record.Draining && !Record.Frozen && State == NodeLiveness.Live && hub.Registry.AcceptingNodes;

        public int ClientCount => Clients.Count;

        public ClientTable Clients { get; }

        /// <summary>
        /// May a client relay this account operation through THIS node (the DECRYPTED op byte against the link's role)? The shared account front must ask for every frame it decrypts: a dungeon node can never relay Login, Register, ChangePassword or EnterWorld,
        /// whatever the node's own code claims.
        /// </summary>
        public bool MayRelayAccountOp(byte accountOp) => LinkAcl.MayRelayAccountOp(Role, accountOp);

        /// <summary>
        /// A handshake budget that belongs to the NODE: however many addresses the node claims for its clients, together they get <see cref="HubLimits.HandshakesPerSecondPerNode"/>. The account front takes one before it starts a handshake for a connection of this node
        /// (the per-address guards are the front's own; this is the backstop against a node that lies about addresses).
        /// </summary>
        public bool TryTakeHandshake() => Record.HandshakeBucket.TryTake(1.0);

        /// <summary>Gives back a token <see cref="TryTakeHandshake"/> took for a hello that then cost no work (the address's own budget refused it).</summary>
        public void RefundHandshake() => Record.HandshakeBucket.Refund(1.0);

        /// <summary>Strike weight the node may still charge its clients this minute, and how much of <paramref name="weight"/> it may charge now (capped per node).</summary>
        internal double ChargeViolation(double weight)
        {
            if (weight <= 0)
                return 0;
            double allowed = Math.Min(weight, Record.ViolationBucket.Available);
            if (allowed <= 0 || !Record.ViolationBucket.TryTake(allowed))
                return 0;
            return allowed;
        }

        internal void SetLoad(LinkLoad l) => load = l;

        internal void AcceptReport(LinkCapacity c)
        {
            capacity = c;
            reportAccepted = true;
        }

        internal void OpenGate() => gateOpen = true;

        internal void MarkClosed() => closed = true;

        internal ulong NextHubSeq() => (ulong)Interlocked.Increment(ref hubSeq);

        /// <summary>Queues a hub-to-node message on this link at the class of the message. False when it could not be queued (the link is closing, the queue is full: a full queue closes the link) or the message is invalid.</summary>
        public bool Send(ClusterMessage message)
        {
            if (message == null || closed)
                return false;
            byte[] bytes;
            try
            {
                bytes = LinkCodec.Encode(message);
            }
            catch (ProtocolException)
            {
                hub.Alarm("encode_failed", NodeId, "a message for a node could not be encoded");
                return false;
            }
            return Link.Send(bytes, (LinkPriority)(byte)message.TrafficClass) == EnqueueResult.Queued;
        }

        /// <summary>A secure frame for the client of <paramref name="connKey"/> (opaque to the node).</summary>
        public bool SendToClient(long connKey, byte[] frame)
        {
            try
            {
                return Send(new LinkToClient(connKey, frame));
            }
            catch (ProtocolException)
            {
                return false;
            }
        }

        /// <summary>
        /// Tells the node what the account service decided about a client connection. A <c>Kick</c> or a <c>Closed</c> ENDS the connection: the hub forgets it at once (its slot in <see cref="Clients"/> is free again, its grants die with it) and remembers the key for a while,
        /// so that whatever the node still says about it (the relay's own close, a frame in flight) is not mistaken for a message about a connection that never existed. The node sends no ClientClosed for a connection the hub ended.
        /// </summary>
        public bool SendGatewayEvent(LinkGatewayEvent gatewayEvent)
        {
            if (gatewayEvent != null && (gatewayEvent.Kind == LinkGatewayKind.Kick || gatewayEvent.Kind == LinkGatewayKind.Closed))
            {
                Clients.EndedByHub(gatewayEvent.ConnKey);
                hub.Grants.RevokeConnection(Id, gatewayEvent.ConnKey);
            }
            return Send(gatewayEvent);
        }

        /// <summary>Tells the node to stop (the message goes out first, then the link closes with <paramref name="closeReason"/> after the queue drained).</summary>
        public void Shutdown(ShutdownReason reason, LinkCloseReason closeReason)
        {
            Send(new LinkShutdown(reason));
            Link.CloseAfterFlush(closeReason, 1000);
        }

        public void Close(LinkCloseReason reason) => Link.Close(reason);

        public override string ToString() => "node " + NodeId + " session " + Id.ToString(CultureInfo.InvariantCulture);
    }

    internal sealed class PendingAdmission
    {
        public AuthenticatedNode Node;
        public HubNode Record;
        public long Generation;
        public bool Resumed;
        public long AtMs;
    }

    /// <summary>
    /// The hub's table of nodes and the admitter of the secure transport (<see cref="INodeAdmitter"/>): it decides, for a node whose proof just verified, whether it is taken and under which generation (spec D4, DESIGN2 3.3), keeps the live link of each node, classifies
    /// its liveness (Live, Suspect, Dead), and holds the per-node state that survives a link flap (the exactly-once ledger, the freeze, the budgets).
    /// <para><b>Registration.</b> <c>claimedGeneration</c> 0 (a new process) gets generation + 1 from the database and voids the previous incarnation's leases, but only when that incarnation is PROVEN dead (silent for T_dead, or fenced by an operator, or never
    /// known): an unproven death never bumps a generation, so a second process with a valid secret cannot void a live node's leases; it is told Busy. The same incarnation with its generation resumes silently (a link flap or a hub restart); anything else is Fenced.
    /// A newcomer that would be refused never evicts the live link (<see cref="Screen"/> is side-effect free).</para>
    /// </summary>
    public sealed class NodeRegistry : INodeAdmitter
    {
        private readonly HubContext hub;
        private readonly object gate = new object();
        private readonly Dictionary<string, HubNode> records = new Dictionary<string, HubNode>(StringComparer.Ordinal);
        private readonly Dictionary<ulong, NodeSession> sessions = new Dictionary<ulong, NodeSession>();
        private readonly Dictionary<ulong, PendingAdmission> pending = new Dictionary<ulong, PendingAdmission>();
        private readonly long startedMs;
        private readonly long provenDeathMs;
        private int frozenCount;
        private volatile bool acceptingNodes = true;
        private long admitBusy;
        private long admitFenced;
        private long admitted;

        internal NodeRegistry(HubContext hub, long provenDeathMs)
        {
            this.hub = hub;
            this.provenDeathMs = provenDeathMs;
            startedMs = hub.Clock.NowMs;
        }

        /// <summary>False while the hub is in maintenance: new links are refused (Maintenance).</summary>
        public bool AcceptingNodes
        {
            get => acceptingNodes;
            set => acceptingNodes = value;
        }

        private volatile bool maintenance;
        private long policySeq;

        /// <summary>True while the hub is in maintenance: no new lease is given (AcquireLease is refused with Maintenance); nodes keep their links and the characters they hold. Change it with <see cref="SetMaintenance"/>, which also tells every node.</summary>
        public bool Maintenance => maintenance;

        /// <summary>Maintenance on or off. Every live node is sent the new policy (the nodes stop taking logins, the hub refuses new leases and run allocations).</summary>
        public void SetMaintenance(bool on)
        {
            maintenance = on;
            List<NodeSession> open;
            lock (gate)
                open = new List<NodeSession>(sessions.Values);
            foreach (NodeSession s in open)
                PushPolicyTo(s);
        }

        /// <summary>
        /// Sends the node's live link the current policy: maintenance, whether the node is draining and its banned pseudonyms (a SNAPSHOT: <paramref name="bannedPseudonyms"/> replaces the list the hub last sent this node, null keeps it). A node applies the policy with the highest
        /// sequence number. False when the node has no live link or the list is not acceptable (more than <see cref="ClusterLimits.MaxBannedPseudonyms"/>, or an entry that is not an id).
        /// </summary>
        public bool PushPolicy(string nodeId, IReadOnlyList<string> bannedPseudonyms = null)
        {
            HubNode r;
            lock (gate)
                if (nodeId == null || !records.TryGetValue(nodeId, out r))
                    return false;
            if (bannedPseudonyms != null)
            {
                try
                {
                    var copy = new List<string>(new LinkPolicy(1, false, false, bannedPseudonyms).Banned); // validates: a count, an alphabet, no duplicates
                    r.Banned = copy;
                }
                catch (ProtocolException)
                {
                    return false;
                }
            }
            NodeSession s = r.Current;
            return s != null && s.IsOpen && PushPolicyTo(s);
        }

        private bool PushPolicyTo(NodeSession s)
        {
            try
            {
                return s.Send(new LinkPolicy((ulong)Interlocked.Increment(ref policySeq), maintenance, s.Record.Draining, s.Record.Banned));
            }
            catch (ProtocolException)
            {
                return false;
            }
        }

        /// <summary>A node just connected: it learns the policy at once when there is anything to tell (a maintenance, a drain or a ban that began while it was away).</summary>
        internal void PushPolicyIfNeeded(NodeSession s)
        {
            if (maintenance || s.Record.Draining || s.Record.Banned.Count > 0)
                PushPolicyTo(s);
        }

        /// <summary>
        /// The hub is about to stop: every live node is sent <c>Shutdown{HubStopping}</c> (keep your state and reconnect: do NOT exit) and the queues are given up to <paramref name="waitMs"/> to drain before the links are closed, so that the message gets out. New links are refused from now on.
        /// </summary>
        public void NotifyStopping(int waitMs)
        {
            acceptingNodes = false;
            List<NodeSession> open;
            lock (gate)
                open = new List<NodeSession>(sessions.Values);
            foreach (NodeSession s in open)
                s.Send(new LinkShutdown(ShutdownReason.HubStopping));
            long end = Environment.TickCount64 + Math.Max(0, waitMs);
            while (Environment.TickCount64 < end)
            {
                bool pending = false;
                foreach (NodeSession s in open)
                    if (s.IsOpen && s.Link.QueuedBytes > 0)
                        pending = true;
                if (!pending)
                    break;
                Thread.Sleep(5);
            }
        }

        public long AdmittedCount => Interlocked.Read(ref admitted);

        /// <summary>Registrations refused because the previous incarnation is not proven dead (or the database could not answer).</summary>
        public long BusyRefusals => Interlocked.Read(ref admitBusy);

        public long FencedRefusals => Interlocked.Read(ref admitFenced);

        public int OpenSessionCount
        {
            get
            {
                lock (gate)
                    return sessions.Count;
            }
        }

        public int FrozenCount => Volatile.Read(ref frozenCount);

        // ====================================================================== the admitter (INodeAdmitter)
        public NodeAdmission Admit(AuthenticatedNode node) => Decide(node, true);

        /// <summary>The side-effect-free pre-check: null = no objection, otherwise the refusal <see cref="Admit"/> would give.</summary>
        public NodeAdmission Screen(AuthenticatedNode node)
        {
            NodeAdmission a = Decide(node, false);
            return a != null && !a.Accepted ? a : null;
        }

        private NodeAdmission Refuse(RejectReason reason)
        {
            if (reason == RejectReason.Fenced)
                Interlocked.Increment(ref admitFenced);
            else if (reason == RejectReason.Busy)
                Interlocked.Increment(ref admitBusy);
            return NodeAdmission.Refuse(reason);
        }

        private NodeAdmission Decide(AuthenticatedNode node, bool commit)
        {
            try
            {
                if (node == null || !NodeIds.IsNodeId(node.NodeId) || !NodeIds.IsIncarnation(node.IncarnationId) || node.ClaimedGeneration > long.MaxValue)
                    return Refuse(RejectReason.Busy);
                if (!acceptingNodes)
                    return NodeAdmission.Refuse(RejectReason.Maintenance);
                long now = hub.Clock.NowMs;
                long claimed = (long)node.ClaimedGeneration;
                HubNode rec;
                lock (gate)
                    records.TryGetValue(node.NodeId, out rec);

                long registerClaim = claimed;
                if (claimed == 0)
                {
                    HostInfo registered = null;
                    if (rec != null && rec.Generation > 0 && string.Equals(rec.Incarnation, node.IncarnationId, StringComparison.Ordinal))
                        registerClaim = rec.Generation; // the same process asking again before it ever saw its Welcome: no second bump
                    else if (rec == null && (registered = hub.Db.GetHost(node.NodeId)) != null && registered.Generation > 0 && string.Equals(registered.Incarnation, node.IncarnationId, StringComparison.Ordinal))
                        registerClaim = registered.Generation; // the same, after a hub restart (the hub has no record): the registration the DATABASE holds is this very process's own, there is no earlier process to prove dead
                    else if (!IsPreviousIncarnationDead(rec, node.NodeId, now, out long waitMs))
                    {
                        hub.Note(LogLevel.Warn, "register_wait", "a new process of a node waits for its previous incarnation to be proven dead (an unproven death never bumps a generation)",
                            "node", node.NodeId, "wait_s", (waitMs / 1000).ToString(CultureInfo.InvariantCulture));
                        return Refuse(RejectReason.Busy);
                    }
                }
                else
                {
                    // a stale claim is refused before anything is evicted or written
                    HostInfo host = hub.Db.GetHost(node.NodeId);
                    if (host == null || host.Generation != claimed || !string.Equals(host.Incarnation, node.IncarnationId, StringComparison.Ordinal))
                    {
                        if (commit)
                            hub.Alarm("fenced_registration", node.NodeId, "a node presented a stale generation or another incarnation and was told to exit");
                        return Refuse(RejectReason.Fenced);
                    }
                }
                if (!commit)
                    return NodeAdmission.Accept(new WelcomeInfo());

                DbResult<HostRegistration> reg = hub.Db.RegisterIncarnation(node.NodeId, node.IncarnationId, registerClaim, now);
                if (!reg.IsOk)
                {
                    if (reg.Status == DbStatus.Fenced)
                    {
                        hub.Alarm("fenced_registration", node.NodeId, "a node presented a stale generation or another incarnation and was told to exit");
                        return Refuse(RejectReason.Fenced);
                    }
                    if (reg.Status == DbStatus.Denied)
                        hub.Alarm("hub_epoch", node.NodeId, "the database refused to register a node: another hub has claimed it");
                    return Refuse(RejectReason.Busy);
                }

                var pend = new PendingAdmission { Node = node, Generation = reg.Value.Generation, Resumed = reg.Value.Resumed, AtMs = now };
                ulong ackedUpTo;
                lock (gate)
                {
                    if (!records.TryGetValue(node.NodeId, out rec))
                    {
                        rec = new HubNode(node.NodeId)
                        {
                            Strikes = new StrikeWindow(hub.Limits.FreezeStrikes, hub.Limits.FreezeWindowMs),
                            ReportBucket = new TokenBucket(hub.Limits.AuditRowsPerSecondPerNode, hub.Limits.AuditRowsPerSecondPerNode, () => hub.Clock.NowMs),
                            ViolationBucket = new TokenBucket(Math.Max(1, hub.Limits.MaxViolationWeightPerMinute), hub.Limits.MaxViolationWeightPerMinute / 60.0, () => hub.Clock.NowMs),
                            HandshakeBucket = new TokenBucket(Math.Max(2, 2 * hub.Limits.HandshakesPerSecondPerNode), hub.Limits.HandshakesPerSecondPerNode, () => hub.Clock.NowMs),
                            Budgets = new NodeBudgets(hub.Limits, MonotonicClock.Source),
                        };
                        records[node.NodeId] = rec;
                    }
                    rec.Role = LinkAcl.FromNodeRole(node.Role);
                    rec.TransportRole = node.Role;
                    rec.Serial = node.Serial;
                    bool sameIncarnation = string.Equals(rec.Incarnation, node.IncarnationId, StringComparison.Ordinal);
                    if (rec.Ledger == null || !sameIncarnation || !reg.Value.Resumed)
                    {
                        // a new process (every request id of it passed through here: complete history) or an incarnation this hub meets for the first time after a restart (no memory before now)
                        rec.Ledger = new RequestLedger(hub.Limits.MaxDedupeEntriesPerNode, hub.Limits.MaxDedupeBytesPerNode, hub.Limits.MaxTombstonesPerNode, !reg.Value.Resumed, () => hub.Clock.NowMs);
                    }
                    rec.Incarnation = node.IncarnationId;
                    rec.Generation = reg.Value.Generation;
                    rec.OperatorFenced = false;
                    pend.Record = rec;
                    pending[node.LinkId] = pend;
                    ackedUpTo = Math.Min(rec.Ledger.ContiguousFinishedUpTo(), (ulong)long.MaxValue); // the transport sends a signed 64-bit number: a node that acknowledged ids near 2^64 must still be able to come back
                    PrunePendingLocked(now);
                }
                Interlocked.Increment(ref admitted);
                var t = hub.Timing;
                hub.Note(LogLevel.Info, "registered", "a node was registered", "node", node.NodeId, "generation", reg.Value.Generation.ToString(CultureInfo.InvariantCulture), "resumed", reg.Value.Resumed ? "yes" : "no");
                return NodeAdmission.Accept(new WelcomeInfo
                {
                    Generation = (ulong)reg.Value.Generation,
                    Resumed = reg.Value.Resumed,
                    TLeaseMs = (uint)t.LeaseMs,
                    TRenewMs = (uint)t.RenewMs,
                    THbMs = (uint)t.HeartbeatMs,
                    TRpcMs = (uint)t.RpcMs,
                    HubInstanceId = hub.HubInstanceId,
                    AckedUpTo = ackedUpTo,
                });
            }
            catch (Exception e)
            {
                hub.Note(LogLevel.Error, "admit_fault", "registering a node failed", "type", e.GetType().Name);
                return Refuse(RejectReason.Busy);
            }
        }

        /// <summary>Is the previous incarnation of this node id proven dead (so a new process may take generation + 1)? Never known, fenced by an operator, silent for T_dead: yes. Otherwise how long to wait.</summary>
        private bool IsPreviousIncarnationDead(HubNode rec, string nodeId, long now, out long waitMs)
        {
            waitMs = 0;
            if (provenDeathMs <= 0)
                return true;
            if (rec != null && rec.OperatorFenced)
                return true;
            HostInfo host = hub.Db.GetHost(nodeId);
            if (host == null || string.IsNullOrEmpty(host.Incarnation))
                return true; // nothing alive to protect: the host never registered, or an operator cleared it
            long lastSeen = rec != null && rec.Seen ? rec.LastSeenMs : startedMs; // a hub that restarted has not seen the node: it counts from its own start
            long silent = now - lastSeen;
            if (silent >= provenDeathMs)
                return true;
            waitMs = provenDeathMs - silent;
            return false;
        }

        private void PrunePendingLocked(long now)
        {
            if (pending.Count < 64)
                return;
            List<ulong> old = null;
            foreach (KeyValuePair<ulong, PendingAdmission> kv in pending)
                if (now - kv.Value.AtMs > 60_000)
                {
                    if (old == null)
                        old = new List<ulong>();
                    old.Add(kv.Key);
                }
            if (old != null)
                foreach (ulong id in old)
                    pending.Remove(id);
        }

        // ====================================================================== the link's life
        /// <summary>The link was admitted and the Welcome sent (called by <see cref="HubLinkHandler.OnLinkOpen"/>). Null for a link the registry never admitted.</summary>
        internal NodeSession Attach(ILink link)
        {
            lock (gate)
            {
                if (!pending.TryGetValue(link.LinkId, out PendingAdmission p))
                    return null;
                pending.Remove(link.LinkId);
                var session = new NodeSession(hub, p.Record, link, p.Node, p.Generation, p.Resumed, hub.Clock.NowMs);
                p.Record.Current = session;
                p.Record.Seen = true;
                p.Record.LastSeenMs = hub.Clock.NowMs; // the Welcome is a proof of life
                sessions[session.Id] = session;
                return session;
            }
        }

        /// <summary>The link ended. Returns its session (null for a link that was never attached).</summary>
        internal NodeSession Detach(ILink link)
        {
            lock (gate)
            {
                pending.Remove(link.LinkId);
                if (!sessions.TryGetValue(link.LinkId, out NodeSession s))
                    return null;
                sessions.Remove(link.LinkId);
                s.MarkClosed();
                if (ReferenceEquals(s.Record.Current, s))
                    s.Record.Current = null;
                return s;
            }
        }

        public NodeSession FindSession(ulong nodeSessionId)
        {
            lock (gate)
                return sessions.TryGetValue(nodeSessionId, out NodeSession s) ? s : null;
        }

        /// <summary>The live (open) session of a node id, or null.</summary>
        public NodeSession GetSession(string nodeId)
        {
            lock (gate)
            {
                if (nodeId != null && records.TryGetValue(nodeId, out HubNode r))
                {
                    NodeSession s = r.Current;
                    if (s != null && s.IsOpen)
                        return s;
                }
                return null;
            }
        }

        /// <summary>Proof of life: any valid message of a link counts.</summary>
        internal void Touch(NodeSession s)
        {
            long now = hub.Clock.NowMs;
            HubNode r = s.Record;
            if (now > Volatile.Read(ref r.LastSeenMs))
                Volatile.Write(ref r.LastSeenMs, now);
            r.Seen = true;
        }

        // ====================================================================== liveness
        internal NodeLiveness Classify(HubNode r, long now) => ClassifyLocked(r, now);

        /// <summary>The liveness of a node id (null when the hub never met it).</summary>
        public NodeLiveness? LivenessOf(string nodeId)
        {
            HubNode r;
            lock (gate)
                if (nodeId == null || !records.TryGetValue(nodeId, out r))
                    return null;
            return Classify(r, hub.Clock.NowMs);
        }

        /// <summary>The periodic in-memory pass: gauges by state, the request gate's deadline (T_rpc after the Welcome a node that has not reported is treated as having reported nothing). Call about once a second; it never touches the database.</summary>
        public void Sweep()
        {
            long now = hub.Clock.NowMs;
            int live = 0, suspect = 0, dead = 0;
            List<NodeSession> toOpen = null;
            lock (gate)
            {
                foreach (HubNode r in records.Values)
                {
                    if (string.IsNullOrEmpty(r.Incarnation))
                        continue;
                    NodeLiveness l = ClassifyLocked(r, now);
                    if (l == NodeLiveness.Live) live++;
                    else if (l == NodeLiveness.Suspect) suspect++;
                    else dead++;
                }
                foreach (NodeSession s in sessions.Values)
                    if (!s.GateOpen && now - s.WelcomeMs >= hub.Timing.RpcMs)
                    {
                        if (toOpen == null)
                            toOpen = new List<NodeSession>();
                        toOpen.Add(s);
                    }
                PrunePendingLocked(now);
            }
            hub.Metrics.SetNodes(live, suspect, dead);
            if (toOpen != null)
                foreach (NodeSession s in toOpen)
                    hub.Database.OpenGate(s, true);
        }

        private NodeLiveness ClassifyLocked(HubNode r, long now)
        {
            long seen = r.Seen ? Volatile.Read(ref r.LastSeenMs) : startedMs;
            long silent = Math.Max(0, now - seen);
            if (silent >= hub.Timing.DeadMs)
                return NodeLiveness.Dead;
            NodeSession cur = r.Current;
            bool open = cur != null && cur.IsOpen;
            if (!open)
                return NodeLiveness.Suspect;
            return silent >= hub.Timing.SuspectMs ? NodeLiveness.Suspect : NodeLiveness.Live;
        }

        /// <summary>
        /// The periodic pass that reads the database (about every 5 s per node; it may block: never from a link thread): a live link whose generation or incarnation is no longer the database's (an operator fenced the host, another hub registered it) is told
        /// <c>Shutdown{Fenced}</c> and closed. (The database already refuses every write of such a node; this tells it to exit.) Returns how many links it fenced.
        /// </summary>
        public int CheckFences(long everyMs = 5_000)
        {
            List<NodeSession> open;
            long now = hub.Clock.NowMs;
            lock (gate)
            {
                open = new List<NodeSession>();
                foreach (NodeSession s in sessions.Values)
                    if (now - s.LastFenceCheckMs >= everyMs)
                    {
                        s.LastFenceCheckMs = now;
                        open.Add(s);
                    }
            }
            int fenced = 0;
            foreach (NodeSession s in open)
            {
                if (!s.IsOpen)
                    continue;
                HostInfo h;
                try
                {
                    h = hub.Db.GetHost(s.NodeId);
                }
                catch (Exception)
                {
                    return fenced; // the database cannot answer: nothing is decided on silence
                }
                if (h == null || h.Generation != s.Generation || !string.Equals(h.Incarnation, s.Incarnation, StringComparison.Ordinal))
                {
                    hub.Alarm("fenced_link", s.NodeId, "a live node's generation is no longer the database's: it is told to exit");
                    s.Shutdown(ShutdownReason.Fenced, LinkCloseReason.Fenced);
                    fenced++;
                }
            }
            return fenced;
        }

        /// <summary>Results held by all ledgers (the <c>sm_hub_dedupe_entries</c> gauge).</summary>
        public int LedgerEntryTotal()
        {
            int n = 0;
            lock (gate)
                foreach (HubNode r in records.Values)
                {
                    RequestLedger l = r.Ledger;
                    if (l != null)
                        n += l.Count;
                }
            return n;
        }

        /// <summary>Forgets what every ledger holds that is older than <paramref name="retentionMs"/> (2 x T_lease). Returns how many entries went.</summary>
        public int PruneLedgers(long retentionMs)
        {
            var ledgers = new List<RequestLedger>();
            lock (gate)
                foreach (HubNode r in records.Values)
                    if (r.Ledger != null)
                        ledgers.Add(r.Ledger);
            int n = 0;
            foreach (RequestLedger l in ledgers)
                n += l.Prune(retentionMs);
            return n;
        }

        // ====================================================================== operator and policy hooks
        /// <summary>An operator fenced this host in the database (<see cref="IHubDatabase.FenceHost"/>): its live link is told to exit, and the next process of that node id need not wait for a death that is now certain.</summary>
        public void NodeFenced(string nodeId)
        {
            HubNode r;
            lock (gate)
                if (nodeId == null || !records.TryGetValue(nodeId, out r))
                    return;
            r.OperatorFenced = true;
            NodeSession s = r.Current;
            if (s != null && s.IsOpen)
                s.Shutdown(ShutdownReason.Fenced, LinkCloseReason.Fenced);
        }

        /// <summary>Marks a node as draining (no new placements, no new leases) or not, and tells it. False when the hub never met the node.</summary>
        public bool SetDraining(string nodeId, bool draining)
        {
            HubNode r;
            lock (gate)
                if (nodeId == null || !records.TryGetValue(nodeId, out r))
                    return false;
            r.Draining = draining;
            NodeSession s = r.Current;
            if (s != null && s.IsOpen)
                PushPolicyTo(s);
            return true;
        }

        public bool IsFrozen(string nodeId)
        {
            lock (gate)
                return nodeId != null && records.TryGetValue(nodeId, out HubNode r) && r.Frozen;
        }

        /// <summary>
        /// FREEZES a node (the circuit breaker of spec E6): its Save, SaveMany and BeginTransfer are refused with <c>Refused(Frozen)</c>; renew and release stay allowed so that it can give characters back. An alarm is counted and logged and an audit row written.
        /// The freeze lasts until <see cref="Unfreeze"/> (it survives link flaps and restarts of the node; a restart of the HUB clears it). False when the node is unknown. May block on the database (the audit row): never call it from a link thread.
        /// </summary>
        public bool Freeze(string nodeId, string reason)
        {
            HubNode r;
            lock (gate)
            {
                if (nodeId == null || !records.TryGetValue(nodeId, out r))
                    return false;
                if (r.Frozen)
                    return true;
                r.Frozen = true;
                r.FrozenSinceMs = hub.Clock.NowMs;
                frozenCount++;
                hub.Metrics.FrozenNodes.Set(frozenCount);
            }
            hub.Alarm("node_frozen", nodeId, "a node was frozen: its saves are refused until an operator unfreezes it");
            try
            {
                hub.Db.Audit("node.frozen", null, null, nodeId, Clip(reason, 200), hub.Clock.NowMs);
            }
            catch (Exception)
            {
                // the alarm and the metric stand; the audit row is best effort
            }
            return true;
        }

        /// <summary>Lifts a freeze (an operator's decision).</summary>
        public bool Unfreeze(string nodeId, string operatorId)
        {
            HubNode r;
            lock (gate)
            {
                if (nodeId == null || !records.TryGetValue(nodeId, out r) || !r.Frozen)
                    return false;
                r.Frozen = false;
                r.Strikes.Clear();
                frozenCount = Math.Max(0, frozenCount - 1);
                hub.Metrics.FrozenNodes.Set(frozenCount);
            }
            try
            {
                hub.Db.Audit("node.unfrozen", null, null, nodeId, "by " + Clip(operatorId, 60), hub.Clock.NowMs);
            }
            catch (Exception)
            {
            }
            return true;
        }

        private static string Clip(string s, int max)
        {
            if (string.IsNullOrEmpty(s))
                return "";
            string clean = LogText.Clean(s, max);
            return clean.Length <= max ? clean : clean.Substring(0, max);
        }

        // ====================================================================== looking nodes up (placement, sending)
        public IReadOnlyList<NodeInfo> Snapshot()
        {
            long now = hub.Clock.NowMs;
            var list = new List<NodeInfo>();
            lock (gate)
            {
                foreach (HubNode r in records.Values)
                {
                    NodeSession s = r.Current;
                    bool open = s != null && s.IsOpen;
                    long seen = r.Seen ? r.LastSeenMs : startedMs;
                    var info = new NodeInfo
                    {
                        NodeId = r.NodeId, Role = r.Role, State = ClassifyLocked(r, now), Generation = r.Generation, Incarnation = r.Incarnation, Connected = open,
                        NodeSessionId = open ? s.Id : 0, ReportAccepted = open && s.ReportAccepted, Placeable = open && s.Placeable, Draining = r.Draining, Frozen = r.Frozen,
                        LastSeenAgeMs = Math.Max(0, now - seen), ClientCount = open ? s.ClientCount : 0, Load = open ? s.Load : null, Capacity = open ? s.Capacity : null,
                        AdvertiseHost = open && s.Entry != null ? s.Entry.AdvertiseHost : "", AdvertisePort = open && s.Entry != null ? s.Entry.AdvertisePort : 0,
                    };
                    list.Add(info);
                }
            }
            list.Sort((a, b) => string.CompareOrdinal(a.NodeId, b.NodeId));
            return list;
        }

        /// <summary>
        /// The placeable node of <paramref name="role"/> with the FEWEST players, never <paramref name="excludeNodeId"/>. Null when there is none. What a node SAYS about itself is a hint, never a lever: the players counted are the larger of what it reports and the client
        /// connections the HUB sees on its link (a node that claims to be empty while it carries sixty connections does not win), its capacity is clamped to what one link may carry at all (<see cref="HubLimits.MaxClientConnectionsPerLink"/>: a node that claims
        /// a million seats gains nothing by it), and capacity only decides whether a node is FULL; among the rest the fewest players win, then the lower load ratio, then the lowest node id (a stable tie-break).
        /// </summary>
        public NodeSession PickPlaceable(LinkRole role, string excludeNodeId = null)
        {
            NodeSession best = null;
            long bestPlayers = long.MaxValue;
            double bestRatio = double.MaxValue;
            lock (gate)
            {
                foreach (HubNode r in records.Values)
                {
                    NodeSession s = r.Current;
                    if (s == null || r.Role != role || string.Equals(r.NodeId, excludeNodeId, StringComparison.Ordinal) || !s.Placeable)
                        continue;
                    long claimed = s.Capacity.MaxPlayers;
                    long cap = claimed == 0 ? 0 : Math.Min(claimed, Math.Max(1, hub.Limits.MaxClientConnectionsPerLink));
                    long players = Math.Max((long)s.Load.Players, (long)s.ClientCount);
                    if (cap != 0 && players >= cap)
                        continue; // full
                    double ratio = cap == 0 ? 1.0 : (double)players / cap;
                    bool better = best == null || players < bestPlayers
                        || (players == bestPlayers && (ratio < bestRatio || (ratio == bestRatio && string.CompareOrdinal(r.NodeId, best.NodeId) < 0)));
                    if (better)
                    {
                        best = s;
                        bestPlayers = players;
                        bestRatio = ratio;
                    }
                }
            }
            return best;
        }

        /// <summary>Sends a message to the live link of a node id. False when it has none or the message could not be queued.</summary>
        public bool Send(string nodeId, ClusterMessage message)
        {
            NodeSession s = GetSession(nodeId);
            return s != null && s.Send(message);
        }

        /// <summary>A secure frame for the client of <paramref name="client"/> (by the composite key). False when the link is gone.</summary>
        public bool SendToClient(ClientRef client, byte[] frame)
        {
            NodeSession s = FindSession(client.NodeSessionId);
            return s != null && s.SendToClient(client.ConnKey, frame);
        }

        public bool SendGatewayEvent(ClientRef client, LinkGatewayEvent gatewayEvent)
        {
            NodeSession s = FindSession(client.NodeSessionId);
            return s != null && s.SendGatewayEvent(gatewayEvent);
        }

        // The takeovers the hub has asked for and not yet seen end: (character, node) -> the moment the holder's renewals stop being honoured. Bounded; a takeover that is forgotten only means the lease runs out by itself, as it always did.
        private readonly object takeoverGate = new object();
        private readonly Dictionary<string, KeyValuePair<string, long>> takeovers = new Dictionary<string, KeyValuePair<string, long>>(StringComparer.Ordinal);
        private readonly Queue<string> takeoverOrder = new Queue<string>();

        /// <summary>Takeover (spec H): asks the node that holds a character to capture, close and release it. False when the node has no live link. The holder has <see cref="HubLimits.TakeoverGraceMs"/> to do it: after that its renewals of the character are refused (<see cref="TakeoverOverdue"/>).</summary>
        public bool SendReleaseCharacter(string nodeId, string characterId, long epoch)
        {
            try
            {
                bool sent = Send(nodeId, new LinkReleaseCharacter(characterId, epoch));
                if (sent && !string.IsNullOrEmpty(characterId))
                    NoteTakeover(nodeId, characterId);
                return sent;
            }
            catch (ProtocolException)
            {
                return false;
            }
        }

        private void NoteTakeover(string nodeId, string characterId)
        {
            long due = hub.Clock.NowMs + Math.Max(0, hub.Limits.TakeoverGraceMs);
            lock (takeoverGate)
            {
                if (!takeovers.ContainsKey(characterId))
                {
                    takeoverOrder.Enqueue(characterId);
                    while (takeovers.Count >= Math.Max(16, hub.Limits.MaxPendingTakeovers) && takeoverOrder.Count > 0)
                        takeovers.Remove(takeoverOrder.Dequeue());
                    takeovers[characterId] = new KeyValuePair<string, long>(nodeId, due);
                }
                // a repeated request keeps the FIRST deadline: asking again never gives the holder more time
            }
        }

        /// <summary>
        /// Is this node (the one the hub asked to release the character) past its grace? Then its renewal is refused, so the lease runs out within T_lease and the takeover can complete. A holder that does not renew is not assumed dead; one that renews and
        /// ignores the request must not keep the character for ever. Forgotten once the node no longer holds it (<see cref="ClearTakeover"/>), or when it is overdue for the first time after a long while (the lease ran out anyway).
        /// </summary>
        public bool TakeoverOverdue(string nodeId, string characterId, long nowMs)
        {
            if (string.IsNullOrEmpty(characterId))
                return false;
            lock (takeoverGate)
            {
                if (!takeovers.TryGetValue(characterId, out KeyValuePair<string, long> t) || !string.Equals(t.Key, nodeId, StringComparison.Ordinal))
                    return false;
                return nowMs >= t.Value;
            }
        }

        /// <summary>The takeover of a character is over (the holder released it, or somebody else holds it now).</summary>
        public void ClearTakeover(string characterId)
        {
            if (string.IsNullOrEmpty(characterId))
                return;
            lock (takeoverGate)
                takeovers.Remove(characterId);
        }

        /// <summary>Closes the live link of a node id (a revocation, an operator's action). False when it has none.</summary>
        public bool CloseNode(string nodeId, LinkCloseReason reason)
        {
            NodeSession s = GetSession(nodeId);
            if (s == null)
                return false;
            s.Close(reason);
            return true;
        }
    }
}
