using System;
using System.Collections.Generic;
using GameNet.Cluster;
using GameNet.Persistence;

namespace GameNet.Hub
{
    // The SEAMS of the hub core. Task H1 (this folder) owns the link, the registry and the exactly-once database service; task H2 builds the account front, the enter/takeover coordinator, the redirect saga and the run
    // orchestrator BEHIND these interfaces. Every interface has a trivial REFUSING default (see HubServices.Refusing) so that the core runs and is tested alone. Calls come from the reader thread of a link or from a worker:
    // an implementation must be quick, must not block on the network and must not throw (a throwing seam is caught, logged and counted; it never takes a link down).

    /// <summary>One client connection of one node: the composite key the shared account front uses (the node's connKey alone is not unique across nodes).</summary>
    public readonly struct ClientRef : IEquatable<ClientRef>
    {
        public ulong NodeSessionId { get; }
        public long ConnKey { get; }

        public ClientRef(ulong nodeSessionId, long connKey)
        {
            NodeSessionId = nodeSessionId;
            ConnKey = connKey;
        }

        public bool Equals(ClientRef other) => NodeSessionId == other.NodeSessionId && ConnKey == other.ConnKey;

        public override bool Equals(object obj) => obj is ClientRef c && Equals(c);

        public override int GetHashCode() => unchecked((int)(NodeSessionId * 31UL + (ulong)ConnKey));

        public override string ToString() => NodeSessionId.ToString(System.Globalization.CultureInfo.InvariantCulture) + "/" + ConnKey.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// The client plane: the node is a BLIND relay of its clients' secure channels and the hub terminates them. The core has already checked, for every call, that the connection is one the node opened on THIS link and that the link is within its per-link bounds
    /// (connections, frames, bytes, violation weight); an implementation receives only well-formed, bounded traffic. To send to a client or tell the node what to do, use <see cref="NodeSession.SendToClient"/> and <see cref="NodeSession.SendGatewayEvent"/>
    /// (or the registry's <see cref="NodeRegistry.SendToClient"/> by <see cref="ClientRef"/>). The account op of every decrypted frame must be checked with <see cref="NodeSession.MayRelayAccountOp"/> (a dungeon node can never relay Login, Register, ChangePassword or EnterWorld).
    /// </summary>
    public interface IClientPlane
    {
        /// <summary>A client connected to the node (<paramref name="claimedIp"/> is the node's claim: a hint). The connection is within the link's bound and its key is new.</summary>
        void ClientOpen(NodeSession node, long connKey, string claimedIp);

        /// <summary>A frame of the client's channel (at most 8 KiB, never empty).</summary>
        void ClientFrame(NodeSession node, long connKey, byte[] frame);

        /// <summary>The client's connection ended (the connection is forgotten by the core).</summary>
        void ClientClosed(NodeSession node, long connKey);

        /// <summary>The relay saw the client misbehave. <paramref name="weight"/> is in strikes (the wire's thousandths divided by 1000), already capped per message and per node.</summary>
        void ClientViolation(NodeSession node, long connKey, string reason, double weight);

        /// <summary>The node's answer to an EnterWorld or Redeemed event for this connection.</summary>
        void EnterResult(NodeSession node, long connKey, LinkEnterReason reason);

        /// <summary>The node's answer to a LeaveWorld event (city only: the ACL already refused every other role).</summary>
        void WorldLeft(NodeSession node, long connKey);

        /// <summary>The link ended: every client connection on it is gone (the front must end their sessions; the grants of the link were already revoked).</summary>
        void LinkClosed(NodeSession node);
    }

    /// <summary>What <see cref="IRedirectService.CanBegin"/> answers.</summary>
    public readonly struct RedirectDecision
    {
        public bool Allowed { get; }
        public RefuseReason Refusal { get; }

        private RedirectDecision(bool allowed, RefuseReason refusal)
        {
            Allowed = allowed;
            Refusal = refusal;
        }

        public static RedirectDecision Allow() => new RedirectDecision(true, RefuseReason.None);

        public static RedirectDecision Refuse(RefuseReason reason) => new RedirectDecision(false, reason == RefuseReason.None ? RefuseReason.Invalid : reason);
    }

    /// <summary>A hand-off the database committed (spec G2): everything the saga needs to deliver the redirect to the client. <see cref="Secret"/> is the hub-made secret: it must travel only to the client, over the client's channel, and is never logged, stored or sent to a node.</summary>
    public sealed class TransferBegun
    {
        public NodeSession Source { get; internal set; }
        public string CharacterId { get; internal set; } = "";
        public string AccountId { get; internal set; } = "";
        public string TransferId { get; internal set; } = "";
        /// <summary>32 random bytes. Owned by the callee after the call (the core clears its own copy).</summary>
        public byte[] Secret { get; internal set; }
        public string DestNodeId { get; internal set; } = "";
        /// <summary>The address clients are sent to: from the destination's allow-list entry (the hub says where a node lives, the node does not).</summary>
        public string DestHost { get; internal set; } = "";
        public int DestPort { get; internal set; }
        public long DestGeneration { get; internal set; }
        public string DestRealm { get; internal set; } = "";
        public string RunId { get; internal set; } = "";
        public uint ExpiresInMs { get; internal set; }
        public long Epoch { get; internal set; }

        /// <summary>Never shows the secret.</summary>
        public override string ToString() => "TransferBegun(secret redacted)";
    }

    /// <summary>The redirect saga's side of the node's transfer calls (the part beyond plain database calls).</summary>
    public interface IRedirectService
    {
        /// <summary>Asked BEFORE the database commit of a BeginTransfer: can the saga deliver a redirect for this character right now? A refusal costs nothing (nothing is frozen for a redirect nobody can deliver).</summary>
        RedirectDecision CanBegin(NodeSession source, string characterId, string accountId);

        /// <summary>The commit happened: deliver the redirect (with the secret) to the client. Called once, from the worker that ran the request.</summary>
        void TransferBegun(TransferBegun transfer);

        /// <summary>The destination took the character (an AcceptTransfer that succeeded, the first time or as a repeat).</summary>
        void TransferAccepted(NodeSession destination, string characterId, string transferId);

        /// <summary>The source took the character back (an AbortTransfer that succeeded).</summary>
        void TransferAborted(NodeSession source, string characterId, string transferId);
    }

    /// <summary>The enter/takeover coordinator's side of the node's lease calls.</summary>
    public interface IEnterService
    {
        /// <summary>A grant paid for a lease (<paramref name="repeat"/>: the node asked again and the lease it already held was returned).</summary>
        void LeaseAcquired(NodeSession node, HubGrant grant, bool repeat);

        /// <summary>A grant was used but the lease was not given (held elsewhere, the character is gone...): the enter failed with <paramref name="status"/>.</summary>
        void LeaseRefused(NodeSession node, HubGrant grant, DbStatus status);

        /// <summary>A node's Release executed (the takeover step waits for exactly this).</summary>
        void CharacterReleased(NodeSession node, string characterId, DbStatus status);
    }

    /// <summary>Reconciles what a node reports with the database (spec I). The report is a CLAIM: an implementation checks every character against the database's lease before it believes it.</summary>
    public interface IReconciler
    {
        /// <summary>The node's link is established (after the Welcome).</summary>
        void NodeConnected(NodeSession node);

        /// <summary>The node's report arrived (once per link, complete and consistent with the link's incarnation and generation). Runs on a worker, may use the database.</summary>
        void Reconcile(NodeSession node, LinkNodeReport report);

        void NodeDisconnected(NodeSession node, LinkCloseReason reason);
    }

    /// <summary>What <see cref="IRunService.AuthorizeEntry"/> answers.</summary>
    public readonly struct RunEntryDecision
    {
        public bool Allowed { get; }
        public RefuseReason Refusal { get; }

        private RunEntryDecision(bool allowed, RefuseReason refusal)
        {
            Allowed = allowed;
            Refusal = refusal;
        }

        public static RunEntryDecision Allow() => new RunEntryDecision(true, RefuseReason.None);

        public static RunEntryDecision Refuse(RefuseReason reason = RefuseReason.Invalid) => new RunEntryDecision(false, reason == RefuseReason.None ? RefuseReason.Invalid : reason);
    }

    /// <summary>
    /// The share keys of the run orchestrator. A share key is the PORTAL's text, chosen by a node: two cities could use the same one, and a node that guesses another city's key must not be handed that city's run. The core therefore never gives the orchestrator the node's text:
    /// it gives <see cref="Scope"/>, a one-way hash of (the AUTHENTICATED node id, the realm, the node's key), so one node's key is another key than any other node's, whatever they write.
    /// </summary>
    public static class RunKeys
    {
        private static readonly byte[] Label = System.Text.Encoding.ASCII.GetBytes("SMHUB1|share|");

        /// <summary>32 lower-case hex digits; the same (node, realm, key) always gives the same value, a different node or realm never does (with overwhelming probability).</summary>
        public static string Scope(string nodeId, string realm, string shareKey)
        {
            if (string.IsNullOrEmpty(nodeId) || string.IsNullOrEmpty(shareKey))
                throw new ArgumentException("A scoped share key needs a node id and a share key.");
            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                var data = new System.Collections.Generic.List<byte>(Label);
                foreach (string part in new[] { nodeId, realm ?? "", shareKey })
                {
                    byte[] utf8 = System.Text.Encoding.UTF8.GetBytes(part);
                    data.Add((byte)(utf8.Length >> 8));
                    data.Add((byte)utf8.Length);
                    data.AddRange(utf8);
                }
                byte[] hash = sha.ComputeHash(data.ToArray());
                return GameNet.Security.Hex.Encode(hash, 0, 16);
            }
        }
    }

    /// <summary>What the orchestrator is asked (spec O2), after the core checked the role and the maintenance state. <see cref="ScopedKey"/> is the ONLY key to look runs up by (see <see cref="RunKeys"/>).</summary>
    public sealed class RunAllocationRequest
    {
        /// <summary>The city that asks (its authenticated link).</summary>
        public NodeSession City { get; }
        /// <summary>The share key scoped to this city: use it for every lookup, never the node's own text.</summary>
        public string ScopedKey { get; }
        /// <summary>A key of the preset catalog (the node's claim: the orchestrator checks it).</summary>
        public string PresetKey { get; }
        /// <summary>Pseudonyms OF THIS NODE (the node's claim: the orchestrator checks that every one is a live, logged-in client of this link).</summary>
        public IReadOnlyList<string> Members { get; }

        public RunAllocationRequest(NodeSession city, string scopedKey, string presetKey, IReadOnlyList<string> members)
        {
            City = city;
            ScopedKey = scopedKey ?? "";
            PresetKey = presetKey ?? "";
            Members = members ?? new string[0];
        }
    }

    /// <summary>The run orchestrator's side of the node's run calls (spec O).</summary>
    public interface IRunService
    {
        /// <summary>The city asks for a run (idempotent by the scoped share key). May wait (up to about T_rpc) for the host to answer: it runs on the orchestration workers.</summary>
        RpcAllocateRunResult Allocate(RunAllocationRequest request);

        /// <summary>A character goes to a dungeon: does the run exist, is its host the destination, is the account a member, is there room (spec O3)? Asked before the database commit.</summary>
        RunEntryDecision AuthorizeEntry(NodeSession source, NodeSession destination, string runId, string characterId, string accountId);

        /// <summary>A dungeon node says its run is ready. The core already checked that the database shows the run as hosted by THAT node incarnation.</summary>
        void RunReady(NodeSession host, string runId);

        /// <summary>A dungeon node says its run is over (the same ownership check was made).</summary>
        void RunEnded(NodeSession host, string runId, RunEndKind how);
    }

    /// <summary>The five seams. Never null members.</summary>
    public interface IHubServices
    {
        IClientPlane Clients { get; }
        IRedirectService Redirects { get; }
        IEnterService Enters { get; }
        IReconciler Reconciler { get; }
        IRunService Runs { get; }
    }

    /// <summary>A set of seams (assign what H2 provides; the rest stay the refusing defaults).</summary>
    public sealed class HubServices : IHubServices
    {
        public IClientPlane Clients { get; set; } = new RefusingClientPlane();
        public IRedirectService Redirects { get; set; } = new RefusingRedirectService();
        public IEnterService Enters { get; set; } = new NullEnterService();
        public IReconciler Reconciler { get; set; } = new NullReconciler();
        public IRunService Runs { get; set; } = new RefusingRunService();

        /// <summary>Every seam is the trivial refusing (or ignoring) default: the core alone.</summary>
        public static HubServices Refusing() => new HubServices();
    }

    /// <summary>Tells the node to drop every client connection it opens (there is no account front yet).</summary>
    public sealed class RefusingClientPlane : IClientPlane
    {
        /// <summary>The fixed text the node's client is shown (hub-owned).</summary>
        public const string Text = "The server is not ready. Try again in a moment.";

        public void ClientOpen(NodeSession node, long connKey, string claimedIp) =>
            node.SendGatewayEvent(new LinkGatewayEvent(connKey, LinkGatewayKind.Kick, "", "", "", "", 0, Text, false));

        public void ClientFrame(NodeSession node, long connKey, byte[] frame) { }

        public void ClientClosed(NodeSession node, long connKey) { }

        public void ClientViolation(NodeSession node, long connKey, string reason, double weight) { }

        public void EnterResult(NodeSession node, long connKey, LinkEnterReason reason) { }

        public void WorldLeft(NodeSession node, long connKey) { }

        public void LinkClosed(NodeSession node) { }
    }

    /// <summary>Refuses every transfer before the database commit (nobody can deliver the redirect).</summary>
    public sealed class RefusingRedirectService : IRedirectService
    {
        public RedirectDecision CanBegin(NodeSession source, string characterId, string accountId) => RedirectDecision.Refuse(RefuseReason.Maintenance);

        public void TransferBegun(TransferBegun transfer)
        {
            if (transfer != null && transfer.Secret != null)
                Array.Clear(transfer.Secret, 0, transfer.Secret.Length);
        }

        public void TransferAccepted(NodeSession destination, string characterId, string transferId) { }

        public void TransferAborted(NodeSession source, string characterId, string transferId) { }
    }

    public sealed class NullEnterService : IEnterService
    {
        public void LeaseAcquired(NodeSession node, HubGrant grant, bool repeat) { }

        public void LeaseRefused(NodeSession node, HubGrant grant, DbStatus status) { }

        public void CharacterReleased(NodeSession node, string characterId, DbStatus status) { }
    }

    /// <summary>Accepts every report and applies nothing.</summary>
    public sealed class NullReconciler : IReconciler
    {
        public void NodeConnected(NodeSession node) { }

        public void Reconcile(NodeSession node, LinkNodeReport report) { }

        public void NodeDisconnected(NodeSession node, LinkCloseReason reason) { }
    }

    /// <summary>No orchestrator: no run is ever allocated, entered or reported.</summary>
    public sealed class RefusingRunService : IRunService
    {
        public RpcAllocateRunResult Allocate(RunAllocationRequest request) => RpcAllocateRunResult.NoCapacity();

        public RunEntryDecision AuthorizeEntry(NodeSession source, NodeSession destination, string runId, string characterId, string accountId) => RunEntryDecision.Refuse();

        public void RunReady(NodeSession host, string runId) { }

        public void RunEnded(NodeSession host, string runId, RunEndKind how) { }
    }
}
