#if SM_CLUSTER
using System;
using System.Collections.Generic;
using GameNet.Persistence;

namespace GameNet.Cluster
{
    /// <summary>
    /// The messages of the node link: a CLOSED set with stable numbers. The first byte of every link message. Values below 0x80 go from a node to the hub, the others from the hub to a node
    /// (the same convention as the account protocol). A number is never reused for another meaning; a value that is not listed here is refused (the link is closed).
    /// <para><see cref="NodeHello"/>, <see cref="Welcome"/> and <see cref="Reject"/> are RESERVED here so that the numbers cannot collide: their bodies belong to the transport (handshake phase) and they are never valid on an established link.
    /// <see cref="Shutdown"/> is valid in both phases.</para>
    /// </summary>
    public enum LinkOpcode : byte
    {
        /// <summary>RESERVED (handshake): the first DATA message of a link. Body owned by the transport folder.</summary>
        NodeHello = 0x01,
        /// <summary>Liveness and load every T_hb, with the highest requestId whose response the node has fully processed.</summary>
        Heartbeat = 0x10,
        /// <summary>The node's sessions, runs and capacity, sent right after every Welcome so the hub can reconcile.</summary>
        NodeReport = 0x11,
        /// <summary>One database operation (an <see cref="RpcOp"/>) with its relative deadline and lane.</summary>
        Request = 0x12,
        /// <summary>"I got no answer for requestId N": the hub answers with <see cref="Resolved"/>.</summary>
        ResolveRequest = 0x13,
        /// <summary>A dungeon node accepted <see cref="PrepareRun"/>: the run exists and members may be sent (the ack of the allocation, spec O5).</summary>
        RunReady = 0x14,
        /// <summary>A dungeon node reports that a run is over (completed, failed, left, empty): the hub closes it and frees the capacity (spec O5).</summary>
        RunEnded = 0x15,
        /// <summary>A client connected to the node (its connKey and the address the node saw: a hint).</summary>
        ClientOpen = 0x20,
        /// <summary>An opaque frame of the client's secure channel, relayed to the hub which terminates it.</summary>
        ClientFrame = 0x21,
        /// <summary>The client's connection ended.</summary>
        ClientClosed = 0x22,
        /// <summary>The relay saw the client misbehave: strike points (a hint, capped).</summary>
        ClientViolation = 0x23,
        /// <summary>The answer to an EnterWorld or Redeemed gateway event: the player was spawned, or why not.</summary>
        EnterResult = 0x24,
        /// <summary>The answer to a LeaveWorld gateway event: the player was stored and removed.</summary>
        WorldLeft = 0x25,

        /// <summary>RESERVED (handshake): the hub accepts the node. Body owned by the transport folder.</summary>
        Welcome = 0x81,
        /// <summary>RESERVED (handshake): the hub refuses the node. Body owned by the transport folder.</summary>
        Reject = 0x82,
        /// <summary>The hub tells the node to stop (fenced, drain, maintenance, revoked) or that it is stopping itself. Valid before and after Welcome.</summary>
        Shutdown = 0x83,
        /// <summary>The hub's answer to a heartbeat.</summary>
        HeartbeatAck = 0x90,
        /// <summary>The answer to a <see cref="Request"/>: outcome, database status and the result.</summary>
        Response = 0x91,
        /// <summary>The answer to a <see cref="ResolveRequest"/>: executed (with the result), not executed (and never will be), in flight, or unknown.</summary>
        Resolved = 0x92,
        /// <summary>Takeover: the character is wanted elsewhere; capture, close and release it.</summary>
        ReleaseCharacter = 0xA0,
        /// <summary>The source side of a redirect learns how it ended (accepted, aborted, expired).</summary>
        TransferResolved = 0xA1,
        /// <summary>A dungeon run was allocated on this node (the preset, the members by pseudonym, the hub's capacity for it, how long it may stay unopened).</summary>
        PrepareRun = 0xA2,
        /// <summary>A run is over.</summary>
        CloseRun = 0xA3,
        /// <summary>Maintenance, drain and the banned pseudonyms (a versioned snapshot).</summary>
        Policy = 0xA4,
        /// <summary>An opaque frame of the client's secure channel, from the hub to the client through the node.</summary>
        ToClient = 0xB0,
        /// <summary>What the hub's account service decided about a client connection (enter, leave, redeemed, kick, closed).</summary>
        GatewayEvent = 0xB1,
    }

    /// <summary>Which way a message travels.</summary>
    public enum LinkDirection : byte
    {
        NodeToHub = 1,
        HubToNode = 2,
    }

    /// <summary>The role of a node (from the hub's allow-list), as bits so that a row of a table can name several. A link has exactly ONE of the three role bits.</summary>
    [Flags]
    public enum LinkRole : byte
    {
        None = 0,
        City = 1,
        Dungeon = 2,
        /// <summary>DEFERRED (no zone servers this stage); the rows exist so that the table is complete.</summary>
        Zone = 4,
        All = City | Dungeon | Zone,
    }

    /// <summary>The state of a link a message is valid in.</summary>
    [Flags]
    public enum LinkPhase : byte
    {
        /// <summary>Before the node is authenticated (owned by the transport).</summary>
        Handshake = 1,
        /// <summary>After Welcome.</summary>
        Established = 2,
        Any = Handshake | Established,
    }

    /// <summary>The priority class of a message (the transport interleaves chunks by it). Same five classes and order as the transport's own enumeration.</summary>
    public enum LinkTrafficClass : byte
    {
        Control = 0,
        Accept = 1,
        Save = 2,
        Login = 3,
        Admin = 4,
    }

    /// <summary>The database operations a node asks of the hub inside a <see cref="LinkOpcode.Request"/>. Each maps 1:1 to a method of <c>INodeDatabase</c>; the hub ignores any time a node supplies and uses its own clock.</summary>
    public enum RpcOp : byte
    {
        /// <summary>Take a character with the grant the hub made for this connection (the grant is consumed).</summary>
        AcquireLease = 1,
        /// <summary>Extend a lease.</summary>
        RenewLease = 2,
        /// <summary>Commit sections if the lease and the version match.</summary>
        Save = 3,
        /// <summary>The last save and the end of the lease.</summary>
        Release = 4,
        /// <summary>Several characters in one transaction (a trade).</summary>
        SaveMany = 5,
        /// <summary>Commit the final state and hand the character off; the hub chooses the destination's address, the transfer id and the secret.</summary>
        BeginTransfer = 6,
        /// <summary>The destination takes the character; the hub supplies the destination identity and the redeemed secret's hash.</summary>
        AcceptTransfer = 7,
        /// <summary>The source takes the character back.</summary>
        AbortTransfer = 8,
        /// <summary>Read a character's header (no sections) to reconcile.</summary>
        GetCharacterHeader = 9,
        /// <summary>Evidence for the hub's aggregation (a hint, never a decision of the node).</summary>
        Report = 10,
        /// <summary>Ask the hub for a dungeon run (spec O2). City only. Idempotent by the share key.</summary>
        AllocateRun = 11,
    }

    /// <summary>How the hub dealt with a request.</summary>
    public enum RpcOutcome : byte
    {
        /// <summary>It ran; the database status and the result say how it ended.</summary>
        Executed = 1,
        /// <summary>It did not run and never will (tombstoned).</summary>
        NotExecuted = 2,
        /// <summary>It is running now: ask again.</summary>
        InFlight = 3,
        /// <summary>Its deadline passed before it could start.</summary>
        Expired = 4,
        /// <summary>A bound was reached (the node's queue, dedupe table or budget): back off. Nothing ran.</summary>
        Busy = 5,
        /// <summary>The hub will not do it for this node (see <see cref="RefuseReason"/>). Nothing ran.</summary>
        Refused = 6,
    }

    /// <summary>Why a request was refused (only with <see cref="RpcOutcome.Refused"/>).</summary>
    public enum RefuseReason : byte
    {
        None = 0,
        /// <summary>The node was frozen by the hub's circuit breaker (its saves are refused; renew and release stay allowed).</summary>
        Frozen = 1,
        /// <summary>The node holds no lease, ticket or grant for that character.</summary>
        NotHeld = 2,
        /// <summary>The node's role may not do this.</summary>
        Role = 3,
        Draining = 4,
        Maintenance = 5,
        /// <summary>The arguments are not acceptable to the hub (an unknown destination, a bad realm).</summary>
        Invalid = 6,
        /// <summary>A per-node budget is spent (audit rows per second).</summary>
        Budget = 7,
    }

    /// <summary>The hub's answer to a <see cref="LinkOpcode.ResolveRequest"/>.</summary>
    public enum ResolveState : byte
    {
        /// <summary>It ran: the result is attached.</summary>
        Executed = 1,
        /// <summary>It did not run and never will: the node may decide again.</summary>
        NotExecuted = 2,
        /// <summary>It is running: ask again.</summary>
        InFlight = 3,
        /// <summary>The hub has no memory of it (a hub that restarted): the node must READ before it repeats anything that is not idempotent.</summary>
        Unknown = 4,
    }

    public enum ShutdownReason : byte
    {
        /// <summary>The node's incarnation or generation is stale: freeze players, kick, EXIT (never re-register in place).</summary>
        Fenced = 1,
        /// <summary>Save and release everybody, then exit.</summary>
        Drain = 2,
        /// <summary>Stop taking new logins.</summary>
        Maintenance = 3,
        /// <summary>The node's allow-list entry was revoked: freeze and exit.</summary>
        Revoked = 4,
        /// <summary>The hub is stopping: keep state and reconnect (do NOT exit).</summary>
        HubStopping = 5,
    }

    /// <summary>How an <see cref="RpcOp.AllocateRun"/> ended (spec O2). Only with status Ok: a database that could not answer carries no body.</summary>
    public enum AllocateOutcome : byte
    {
        /// <summary>The run exists and its host accepted it: the result carries the run id and the destination node id.</summary>
        Ok = 1,
        /// <summary>No dungeon host has room. The portal shows a refusal: there is NO fallback to a local run.</summary>
        NoCapacity = 2,
        /// <summary>The hub will not allocate it (see <see cref="AllocateRefusal"/>).</summary>
        Refused = 3,
        /// <summary>The hub cannot say how it ended (the host did not answer in time): ask again with the SAME share key (idempotent).</summary>
        Unknown = 4,
    }

    /// <summary>Why an allocation was refused (only with <see cref="AllocateOutcome.Refused"/>).</summary>
    public enum AllocateRefusal : byte
    {
        None = 0,
        /// <summary>A member is not a connected, logged-in client of the calling link.</summary>
        MemberNotConnected = 1,
        /// <summary>A member is already in a live run (at most one per account) that the share key does not name.</summary>
        MemberInRun = 2,
        /// <summary>The preset key is not in the catalog both processes ship, or the members do not fit it.</summary>
        BadPreset = 3,
        Draining = 4,
        Maintenance = 5,
        /// <summary>A per-node budget is spent (allocations per minute).</summary>
        Budget = 6,
    }

    /// <summary>How a run ended, as its dungeon node reports it (spec O5).</summary>
    public enum RunEndKind : byte
    {
        Completed = 1,
        Failed = 2,
        /// <summary>Everybody left before it finished.</summary>
        Left = 3,
        /// <summary>Nobody ever entered (the node's own expiry).</summary>
        Empty = 4,
    }

    /// <summary>The kinds of evidence a node may report: a closed list (the hub aggregates, clips and rate-limits; it never writes a node's words into the audit trail as they are).</summary>
    public enum ReportKind : byte
    {
        /// <summary>Anti-cheat evidence.</summary>
        Evidence = 1,
        /// <summary>Items or currency changed in a way the node cannot explain.</summary>
        ConservationDelta = 2,
        /// <summary>An aggregate of client abuse.</summary>
        ClientAbuse = 3,
        /// <summary>The node saw an inconsistency (for instance two-writer corruption: a version nothing explains).</summary>
        NodeAnomaly = 4,
        Info = 5,
    }

    /// <summary>The state of a session in a <see cref="LinkOpcode.NodeReport"/> (same meanings as the node's own session states).</summary>
    public enum LinkSessionState : byte
    {
        Active = 1,
        InTransit = 2,
        Closing = 3,
        Closed = 4,
        Lost = 5,
        /// <summary>The player left to redeem a redirect elsewhere and the session waits for the hub to say how the hand-off ended (<c>TransferResolved</c>).</summary>
        Parked = 6,
    }

    /// <summary>What a gateway event is about. Numbers and names mirror <c>GameNet.Accounts.GatewayEventKind</c> (a test pins that).</summary>
    public enum LinkGatewayKind : byte
    {
        Authenticated = 0,
        EnterWorld = 1,
        LeaveWorld = 2,
        Redeemed = 3,
        Kick = 4,
        Closed = 5,
    }

    /// <summary>How the hub orders the requests of a lane.</summary>
    public enum LaneKind : byte
    {
        /// <summary>No ordering (the lane key is empty).</summary>
        None = 0,
        /// <summary>One in-order lane per character: the lane key IS the character id of the body.</summary>
        Character = 1,
        /// <summary>The operation spans several characters: the lane key is empty and the hub runs it as a barrier across their lanes.</summary>
        Barrier = 2,
    }

    /// <summary>One row of the opcode table.</summary>
    public sealed class LinkOpcodeInfo
    {
        public LinkOpcode Opcode { get; }
        public byte Value => (byte)Opcode;
        public string Name => Opcode.ToString();
        public LinkDirection Direction { get; }
        public LinkPhase Phase { get; }
        /// <summary>Which roles may SEND it to the hub (none for a hub-to-node message).</summary>
        public LinkRole Senders { get; }
        /// <summary>The default class (a <c>Request</c> takes the class of its operation).</summary>
        public LinkTrafficClass Traffic { get; }
        /// <summary>A duplicate delivery has the same effect as one (false: a duplicate is refused or changes state).</summary>
        public bool Idempotent { get; }
        /// <summary>
        /// The class depends on the size: <see cref="Traffic"/> is the class of a message that fits ONE secure record, anything bigger travels as <c>Accept</c> (a Control message may not be chunked). See <see cref="ClusterMessage.TrafficClass"/>.
        /// </summary>
        public bool ClassBySize { get; }
        /// <summary>Who handles it (component names of the design).</summary>
        public string Handler { get; }
        public string Doc { get; }

        internal LinkOpcodeInfo(LinkOpcode opcode, LinkDirection direction, LinkPhase phase, LinkRole senders, LinkTrafficClass traffic, bool idempotent, string handler, string doc, bool classBySize = false)
        {
            ClassBySize = classBySize;
            Opcode = opcode;
            Direction = direction;
            Phase = phase;
            Senders = senders;
            Traffic = traffic;
            Idempotent = idempotent;
            Handler = handler;
            Doc = doc;
        }
    }

    /// <summary>The opcode table: ONE row for every <see cref="LinkOpcode"/> (a test iterates the enum). This table IS the ACL of the opcodes (see <see cref="LinkAcl"/>).</summary>
    public static class LinkOpcodes
    {
        private static readonly LinkOpcodeInfo[] RowList = Build();
        private static readonly LinkOpcodeInfo[] ByValue = Index(RowList);

        public static IReadOnlyList<LinkOpcodeInfo> Rows => RowList;

        /// <summary>The row of a wire value; false for a value that is not an opcode.</summary>
        public static bool TryGet(byte value, out LinkOpcodeInfo info)
        {
            info = ByValue[value];
            return info != null;
        }

        public static LinkOpcodeInfo Get(LinkOpcode opcode)
        {
            if (!TryGet((byte)opcode, out LinkOpcodeInfo info))
                throw new ArgumentOutOfRangeException(nameof(opcode));
            return info;
        }

        /// <summary>The class a message of this opcode and this ENCODED length (opcode byte included) travels at: the table's class when it fits one secure record, <c>Accept</c> (chunked) when it is a <see cref="LinkOpcodeInfo.ClassBySize"/> message of class Control that does not.</summary>
        public static LinkTrafficClass ClassFor(LinkOpcodeInfo row, int encodedLength) =>
            row.ClassBySize && row.Traffic == LinkTrafficClass.Control && encodedLength > LinkLimits.SingleCapacity ? LinkTrafficClass.Accept : row.Traffic;

        public static LinkTrafficClass ClassFor(LinkOpcode opcode, int encodedLength) => ClassFor(Get(opcode), encodedLength);

        private static LinkOpcodeInfo[] Index(LinkOpcodeInfo[] rows)
        {
            var index = new LinkOpcodeInfo[256];
            foreach (LinkOpcodeInfo r in rows)
                index[r.Value] = r;
            return index;
        }

        private static LinkOpcodeInfo[] Build()
        {
            const LinkDirection up = LinkDirection.NodeToHub;
            const LinkDirection down = LinkDirection.HubToNode;
            const LinkPhase est = LinkPhase.Established;
            const LinkRole all = LinkRole.All;
            const LinkRole none = LinkRole.None;
            const string client = "hub: remote account gateway (one shared front, composite keys)";
            return new[]
            {
                new LinkOpcodeInfo(LinkOpcode.NodeHello, up, LinkPhase.Handshake, none, LinkTrafficClass.Control, false, "transport: admission (task T), then hub: NodeRegistry", "Reserved: first DATA message; never valid once authenticated."),
                new LinkOpcodeInfo(LinkOpcode.Heartbeat, up, est, all, LinkTrafficClass.Control, true, "hub: NodeRegistry (liveness, load, acks)", "Liveness, load and the highest requestId whose response was processed."),
                new LinkOpcodeInfo(LinkOpcode.NodeReport, up, est, all, LinkTrafficClass.Control, true, "hub: NodeRegistry + reconciliation with the database", "Snapshot of sessions, runs and capacity after every Welcome. Class Control when it fits one record, else Accept (chunked): a Heartbeat or a Request may then overtake it, so the hub does not rely on arrival order (see CLUSTER_WIRE.md, ordering).", classBySize: true),
                new LinkOpcodeInfo(LinkOpcode.Request, up, est, all, LinkTrafficClass.Save, false, "hub: DatabaseService (lanes, dedupe; per-op rows in RpcOps)", "One database operation; class and idempotency come from the operation."),
                new LinkOpcodeInfo(LinkOpcode.ResolveRequest, up, est, all, LinkTrafficClass.Control, true, "hub: DedupeTable", "Ask what became of a request that got no answer. Travels in the class of the request it asks about, so it can never overtake that request (see CLUSTER_WIRE.md, ordering)."),
                new LinkOpcodeInfo(LinkOpcode.RunReady, up, est, LinkRole.Dungeon, LinkTrafficClass.Accept, true, "hub: RunOrchestrator", "A dungeon node accepted PrepareRun (the ack of the allocation). Dungeon only."),
                new LinkOpcodeInfo(LinkOpcode.RunEnded, up, est, LinkRole.Dungeon, LinkTrafficClass.Accept, true, "hub: RunOrchestrator", "A run is over: the hub closes it and releases its capacity. Dungeon only."),
                new LinkOpcodeInfo(LinkOpcode.ClientOpen, up, est, all, LinkTrafficClass.Login, false, client, "A client connected; the address is the node's claim (a hint)."),
                new LinkOpcodeInfo(LinkOpcode.ClientFrame, up, est, all, LinkTrafficClass.Login, false, client, "An opaque client frame (a hello or a secure frame) for the hub to terminate."),
                new LinkOpcodeInfo(LinkOpcode.ClientClosed, up, est, all, LinkTrafficClass.Login, true, client, "The client's connection ended."),
                new LinkOpcodeInfo(LinkOpcode.ClientViolation, up, est, all, LinkTrafficClass.Login, false, client, "Strike points for a client (capped per message and per node)."),
                new LinkOpcodeInfo(LinkOpcode.EnterResult, up, est, all, LinkTrafficClass.Login, false, "hub: HubEnterCoordinator", "The player was spawned (or not): the answer to EnterWorld and Redeemed events."),
                new LinkOpcodeInfo(LinkOpcode.WorldLeft, up, est, LinkRole.City, LinkTrafficClass.Login, false, "hub: HubEnterCoordinator", "The player was stored and removed: the answer to a LeaveWorld event (city only)."),

                new LinkOpcodeInfo(LinkOpcode.Welcome, down, LinkPhase.Handshake, none, LinkTrafficClass.Control, false, "node: HubClient (transport, task T)", "Reserved: the hub accepts the node."),
                new LinkOpcodeInfo(LinkOpcode.Reject, down, LinkPhase.Handshake, none, LinkTrafficClass.Control, false, "node: HubClient (transport, task T)", "Reserved: the hub refuses the node."),
                new LinkOpcodeInfo(LinkOpcode.Shutdown, down, LinkPhase.Any, none, LinkTrafficClass.Control, true, "node: NodeAgent", "Fenced, drain, maintenance, revoked or hub stopping."),
                new LinkOpcodeInfo(LinkOpcode.HeartbeatAck, down, est, none, LinkTrafficClass.Control, true, "node: HubClient", "Answer to a heartbeat (echoes its sequence number)."),
                new LinkOpcodeInfo(LinkOpcode.Response, down, est, none, LinkTrafficClass.Control, true, "node: RemoteCharacterDatabase", "Outcome, database status and result of a request. Class Control when it fits one record, else Accept (a grant carries a whole character).", classBySize: true),
                new LinkOpcodeInfo(LinkOpcode.Resolved, down, est, none, LinkTrafficClass.Control, true, "node: RemoteCharacterDatabase", "What became of a request: executed (result), not executed, in flight, unknown. Class Control when it fits one record, else Accept.", classBySize: true),
                new LinkOpcodeInfo(LinkOpcode.ReleaseCharacter, down, est, none, LinkTrafficClass.Accept, true, "node: NodeAgent -> SessionManager", "Takeover: capture, close and release the character."),
                new LinkOpcodeInfo(LinkOpcode.TransferResolved, down, est, none, LinkTrafficClass.Accept, true, "node: SessionManager (Parked)", "How a redirect ended: accepted, aborted, expired."),
                new LinkOpcodeInfo(LinkOpcode.PrepareRun, down, est, none, LinkTrafficClass.Accept, true, "node: run host (R3)", "Allocate a run for these members (preset, capacity and expiry are the hub's)."),
                new LinkOpcodeInfo(LinkOpcode.CloseRun, down, est, none, LinkTrafficClass.Accept, true, "node: run host (R3)", "The run is over."),
                new LinkOpcodeInfo(LinkOpcode.Policy, down, est, none, LinkTrafficClass.Accept, true, "node: NodeAgent", "Maintenance, drain and banned pseudonyms (versioned snapshot)."),
                new LinkOpcodeInfo(LinkOpcode.ToClient, down, est, none, LinkTrafficClass.Login, false, "node: client relay", "An opaque secure frame for a client."),
                new LinkOpcodeInfo(LinkOpcode.GatewayEvent, down, est, none, LinkTrafficClass.Login, false, "node: client relay (NetLogin)", "What the account service decided about a client connection."),
            };
        }
    }

    /// <summary>One row of the operation table.</summary>
    public sealed class RpcOpInfo
    {
        public RpcOp Op { get; }
        public byte Value => (byte)Op;
        public string Name => Op.ToString();
        public LaneKind Lane { get; }
        public LinkTrafficClass Traffic { get; }
        /// <summary>A blind resend after an <c>Unknown</c> answer is safe (the database or the hub gives a repeat the same result). False: READ first (the operation's reconcile).</summary>
        public bool Idempotent { get; }
        /// <summary>Which roles may ask for it.</summary>
        public LinkRole Roles { get; }
        /// <summary>The <c>INodeDatabase</c> method it maps to, and what the hub supplies itself.</summary>
        public string Database { get; }
        public string Doc { get; }

        internal RpcOpInfo(RpcOp op, LaneKind lane, LinkTrafficClass traffic, bool idempotent, LinkRole roles, string database, string doc)
        {
            Op = op;
            Lane = lane;
            Traffic = traffic;
            Idempotent = idempotent;
            Roles = roles;
            Database = database;
            Doc = doc;
        }
    }

    /// <summary>The operation table: ONE row for every <see cref="RpcOp"/>.</summary>
    public static class RpcOps
    {
        private static readonly RpcOpInfo[] RowList = Build();
        private static readonly RpcOpInfo[] ByValue = Index(RowList);

        public static IReadOnlyList<RpcOpInfo> Rows => RowList;

        public static bool TryGet(byte value, out RpcOpInfo info)
        {
            info = ByValue[value];
            return info != null;
        }

        public static RpcOpInfo Get(RpcOp op)
        {
            if (!TryGet((byte)op, out RpcOpInfo info))
                throw new ArgumentOutOfRangeException(nameof(op));
            return info;
        }

        private static RpcOpInfo[] Index(RpcOpInfo[] rows)
        {
            var index = new RpcOpInfo[256];
            foreach (RpcOpInfo r in rows)
                index[r.Value] = r;
            return index;
        }

        private static RpcOpInfo[] Build()
        {
            const LaneKind ch = LaneKind.Character;
            const LinkRole all = LinkRole.All;
            return new[]
            {
                new RpcOpInfo(RpcOp.AcquireLease, ch, LinkTrafficClass.Accept, true, LinkRole.City, "AcquireLease(characterId, realm): the hub adds the account (from the grant), its own clock and the lease TTL; the grant is consumed. Same host asking again: the hub must return the same grant (spec E3; the providers' CharacterRules.Acquire answers Held today).", "Take a character with a grant. City only: nobody else is ever sent an EnterWorld event."),
                new RpcOpInfo(RpcOp.RenewLease, ch, LinkTrafficClass.Control, true, all, "RenewLease(token)", "Extend the lease."),
                new RpcOpInfo(RpcOp.Save, ch, LinkTrafficClass.Save, false, all, "Save(token, expectedVersion, set): the hub enforces SectionPolicy before the provider", "Commit sections; reconcile with GetCharacterHeader (adopt the version when LastNonce is one of the session's last 8 nonces)."),
                new RpcOpInfo(RpcOp.Release, ch, LinkTrafficClass.Save, false, all, "Release(token, expectedVersion, finalSet|null)", "Last save and end of lease; reconcile: the header shows the lease is not ours any more."),
                new RpcOpInfo(RpcOp.SaveMany, LaneKind.Barrier, LinkTrafficClass.Save, false, all, "SaveMany(items) (at most 8 characters, one transaction)", "A trade; lane key empty, the hub runs it as a barrier across the lanes of its characters."),
                new RpcOpInfo(RpcOp.BeginTransfer, ch, LinkTrafficClass.Accept, false, all, "BeginTransfer(token, expectedVersion, finalSet, destNodeId | destRole=city, runId): the hub resolves the destination from ITS registry (a live city node for destRole=city), checks the run (it exists, host == destination, the account is a member, there is room), makes the transfer id and the secret, stores only the hash", "Hand the character off; the result carries the transfer id, the expiry, the epoch and the run id of a dungeon destination: no secret, no hash, no address."),
                new RpcOpInfo(RpcOp.AcceptTransfer, ch, LinkTrafficClass.Accept, true, all, "AcceptTransfer(characterId, transferId): the hub supplies the destination identity from the link and the presented hash from the redeem step", "The destination takes the character; a repeat by the same host gets the same grant."),
                new RpcOpInfo(RpcOp.AbortTransfer, ch, LinkTrafficClass.Accept, false, all, "AbortTransfer(token, transferId)", "The source takes the character back (a new epoch each time)."),
                new RpcOpInfo(RpcOp.GetCharacterHeader, ch, LinkTrafficClass.Accept, true, all, "GetCharacterHeader(characterId): only for a character the node holds a lease, ticket or grant for, else Refused(NotHeld)", "Read lease, version, nonce and transfers (no sections) to reconcile."),
                new RpcOpInfo(RpcOp.Report, LaneKind.None, LinkTrafficClass.Admin, true, all, "Audit(kind, characterId, detail): the hub allow-lists the kind, clips the detail, forces serverId, rate-limits and aggregates", "Evidence: a hint, never a decision of the node."),
                new RpcOpInfo(RpcOp.AllocateRun, LaneKind.None, LinkTrafficClass.Accept, true, LinkRole.City, "RunOrchestrator.Allocate(shareKey, presetKey, members, maxPlayers): the hub validates the members against the link's live clients, picks the dungeon node, reserves capacity, persists the run, sends PrepareRun and waits for RunReady", "Ask for a dungeon run (spec O2); the same share key returns the same run until it closes. City only."),
            };
        }
    }
}
#endif
