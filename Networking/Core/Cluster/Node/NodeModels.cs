#if SM_CLUSTER
using System;
using System.Collections.Generic;
using GameNet.Persistence;

namespace GameNet.Cluster
{
    /// <summary>
    /// Where the node stands with the hub. Readable from any thread at any time (it does not wait for <see cref="NodeAgent.Pump"/>).
    /// <list type="bullet">
    /// <item><b>Connecting</b>: no link has been established yet and the client waits for its next attempt (or has not started).</item>
    /// <item><b>Authenticating</b>: an attempt is under way (TCP connect, pinned secure handshake, NodeHello, Welcome).</item>
    /// <item><b>Live</b>: the link is established, the Welcome was accepted and the node report was queued.</item>
    /// <item><b>Degraded</b>: the node WAS live and the link is gone; it keeps its players (their leases run on the hub's clock) and retries; the freeze rule protects the data.</item>
    /// <item><b>Fenced</b>: TERMINAL. The hub fenced or revoked the node; it never registers again in place (the process exits, see <see cref="NodeExitPolicy"/>).</item>
    /// <item><b>Stopping</b>: another terminal event ended the link for good (a pin mismatch, an ACL mismatch, repeated refusals, no Welcome at start) or the agent was disposed.</item>
    /// </list>
    /// </summary>
    public enum NodeState
    {
        Connecting = 0,
        Authenticating,
        Live,
        Degraded,
        Fenced,
        Stopping,
    }

    /// <summary>The state of the link thread (see <see cref="HubClient"/>).</summary>
    public enum HubClientState
    {
        NotStarted = 0,
        /// <summary>Waiting for the next attempt (a full-jitter backoff).</summary>
        Backoff,
        /// <summary>Inside a connection attempt.</summary>
        Connecting,
        Live,
        /// <summary>The loop ended for good (fenced, revoked, pinned key mismatch...): nothing is retried.</summary>
        Terminal,
        Disposed,
    }

    /// <summary>The link came up or went down (raised from <see cref="NodeAgent.Pump"/>).</summary>
    public sealed class NodeLinkChange
    {
        public bool Up { get; }
        /// <summary>The hub's id of this link (up), or of the link that ended (down).</summary>
        public ulong NodeSessionId { get; }
        /// <summary>The generation the hub assigned this process (0 before the first Welcome).</summary>
        public ulong Generation { get; }
        /// <summary>Up: the hub continued this process's registration (a link flap or a hub restart) instead of registering it anew.</summary>
        public bool Resumed { get; }
        /// <summary>Down: why the transport ended the link.</summary>
        public LinkCloseReason CloseReason { get; }
        /// <summary>The first link of the process (Up) after which <see cref="NodeAgent.Identity"/> is available.</summary>
        public bool First { get; }
        /// <summary>
        /// The node-local sequence number of the link (1, 2, 3...: never reused, unlike the hub's link ids, which may start over when the hub restarts). A client connection belongs to the link it was opened on: when this link is down,
        /// every client of it (or of an older link) is gone at the hub.
        /// </summary>
        public long LinkSeq { get; }
        /// <summary>
        /// The instance id of the hub that sent the Welcome of this link. A different value than the link before means the hub RESTARTED: everything it kept in memory is gone, its policy numbers included (it numbers them from 1 again), and it tells a node
        /// about maintenance, draining or bans only when there is something to tell, so what an earlier instance said does not outlive it (see <see cref="NodeAgent.Policy"/>).
        /// </summary>
        public string HubInstanceId { get; }

        public NodeLinkChange(bool up, ulong nodeSessionId, ulong generation, bool resumed, LinkCloseReason closeReason, bool first, long linkSeq = 0, string hubInstanceId = "")
        {
            Up = up;
            NodeSessionId = nodeSessionId;
            Generation = generation;
            Resumed = resumed;
            CloseReason = closeReason;
            First = first;
            LinkSeq = linkSeq;
            HubInstanceId = hubInstanceId ?? "";
        }

        public override string ToString() => (Up ? "link up" : "link down (" + CloseReason + ")") + " generation " + Generation + (Resumed ? " resumed" : "");
    }

    /// <summary>A connection attempt the hub refused or that failed in a way worth a louder alarm than a retry (raised from Pump). The transport's own words, never the hub's text.</summary>
    public sealed class NodeRejection
    {
        public ConnectOutcome Outcome { get; }
        /// <summary>Refusals in a row with no connection in between.</summary>
        public int Consecutive { get; }

        public NodeRejection(ConnectOutcome outcome, int consecutive)
        {
            Outcome = outcome;
            Consecutive = consecutive;
        }

        public override string ToString() => Outcome + " x" + Consecutive;
    }

    /// <summary>The link ended for good (see <see cref="NodeExitPolicy"/> for what to do about it).</summary>
    public sealed class NodeTerminalEvent
    {
        public NodeExitTrigger Trigger { get; }
        public NodeExitPlan Plan { get; }
        /// <summary>A fixed phrase for logs.</summary>
        public string Detail { get; }

        public NodeTerminalEvent(NodeExitTrigger trigger, NodeExitPlan plan, string detail)
        {
            Trigger = trigger;
            Plan = plan;
            Detail = detail ?? "";
        }

        public override string ToString() => Trigger + ": " + Detail;
    }

    /// <summary>The hub asked the node to change what it does (a drain, maintenance, a restart of the hub): the plan says what.</summary>
    public sealed class NodeShutdownRequest
    {
        public ShutdownReason Reason { get; }
        public NodeExitPlan Plan { get; }

        public NodeShutdownRequest(ShutdownReason reason, NodeExitPlan plan)
        {
            Reason = reason;
            Plan = plan;
        }

        public override string ToString() => Reason + " -> " + Plan;
    }

    /// <summary>Takeover: the character is wanted elsewhere. Capture it, close the session (kicking its connection) and release it with the normal Release (which acks the hub).</summary>
    public sealed class NodeReleaseRequest
    {
        public string CharacterId { get; }
        public long Epoch { get; }

        public NodeReleaseRequest(string characterId, long epoch)
        {
            CharacterId = characterId;
            Epoch = epoch;
        }
    }

    /// <summary>How a redirect that began on this node ended (hand it to <c>SessionManager.TransferResolved</c>).</summary>
    public sealed class NodeTransferResolved
    {
        public string TransferId { get; }
        public string CharacterId { get; }
        public TransferResolution Outcome { get; }

        public NodeTransferResolved(string transferId, string characterId, TransferResolution outcome)
        {
            TransferId = transferId;
            CharacterId = characterId;
            Outcome = outcome;
        }
    }

    /// <summary>The hub's policy snapshot (maintenance, draining, banned pseudonyms). Only a snapshot newer than the last one is raised.</summary>
    public sealed class NodePolicy
    {
        public ulong Seq { get; }
        public bool Maintenance { get; }
        public bool Draining { get; }
        public IReadOnlyList<string> Banned { get; }

        public NodePolicy(ulong seq, bool maintenance, bool draining, IReadOnlyList<string> banned)
        {
            Seq = seq;
            Maintenance = maintenance;
            Draining = draining;
            Banned = banned ?? new string[0];
        }
    }

    /// <summary>
    /// Two writers on one character: the database's version is not explained by anything this node wrote while the lease is still the node's. The session must be treated as LOST (stop acting on the character, alarm); never retried in a loop.
    /// Raised from Pump; the session layer reaches the same conclusion by its own read and does the marking, this is the node-level alarm.
    /// </summary>
    public sealed class NodeCorruption
    {
        public string CharacterId { get; }
        /// <summary>A fixed phrase.</summary>
        public string Detail { get; }

        public NodeCorruption(string characterId, string detail)
        {
            CharacterId = characterId ?? "";
            Detail = detail ?? "";
        }

        public override string ToString() => "two writers on " + CharacterId + ": " + Detail;
    }

    /// <summary>The numbers a node says about itself in every heartbeat (a hint for placement). Set by the application, read by the link thread.</summary>
    public sealed class NodeLoad
    {
        public uint Players { get; }
        public uint RunsActive { get; }
        public uint TickMsP99 { get; }
        public uint QueueDepth { get; }

        public NodeLoad(uint players, uint runsActive, uint tickMsP99, uint queueDepth)
        {
            Players = players;
            RunsActive = runsActive;
            TickMsP99 = tickMsP99;
            QueueDepth = queueDepth;
        }

        internal LinkLoad ToWire() => new LinkLoad(
            Math.Min(Players, (uint)ClusterLimits.MaxLoadPlayers), Math.Min(RunsActive, (uint)ClusterLimits.MaxLoadRuns), Math.Min(TickMsP99, (uint)ClusterLimits.MaxTickMsP99), Math.Min(QueueDepth, (uint)ClusterLimits.MaxQueueDepth));
    }

    /// <summary>What a node holds, for the node report it sends after every Welcome (the hub reconciles it with the database). Immutable; swap a new one in when things change.</summary>
    public sealed class NodeSnapshot
    {
        public IReadOnlyList<LinkSessionInfo> Sessions { get; }
        public IReadOnlyList<LinkRunInfo> Runs { get; }
        public LinkCapacity Capacity { get; }
        public NodeLoad Load { get; }

        public NodeSnapshot(IReadOnlyList<LinkSessionInfo> sessions, IReadOnlyList<LinkRunInfo> runs, LinkCapacity capacity, NodeLoad load)
        {
            Sessions = sessions ?? new LinkSessionInfo[0];
            Runs = runs ?? new LinkRunInfo[0];
            Capacity = capacity ?? new LinkCapacity(0, 0);
            Load = load ?? new NodeLoad(0, 0, 0, 0);
        }

        public static readonly NodeSnapshot Empty = new NodeSnapshot(null, null, null, null);
    }

    /// <summary>The outcome of <see cref="NodeAgent.AllocateRun"/> (city only).</summary>
    public sealed class RunAllocation
    {
        /// <summary>The hub answered (the other fields are then meaningful); false = it could not be asked (link down, the request got no answer: <see cref="OutcomeUnknown"/> says whether it may have been executed).</summary>
        public bool Answered { get; }
        public AllocateOutcome Outcome { get; }
        public AllocateRefusal Refusal { get; }
        public string RunId { get; }
        public string DestNodeId { get; }
        /// <summary>The request was sent and got no answer within the budget: ask again with the SAME share key (idempotent).</summary>
        public bool OutcomeUnknown { get; }

        public RunAllocation(bool answered, AllocateOutcome outcome, AllocateRefusal refusal, string runId, string destNodeId, bool unknown)
        {
            Answered = answered;
            Outcome = outcome;
            Refusal = refusal;
            RunId = runId ?? "";
            DestNodeId = destNodeId ?? "";
            OutcomeUnknown = unknown;
        }
    }
}
#endif
