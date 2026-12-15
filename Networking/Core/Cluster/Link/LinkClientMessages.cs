#if SM_CLUSTER
using System;
using GameNet.Security;

namespace GameNet.Cluster
{
    // The client plane: the node is a BLIND relay of the clients' secure channels; the hub terminates them. A node never receives an account name or a password, and
    // everything it says about a client (its address, its misbehaviour) is a HINT the hub weighs.

    /// <summary>Node to hub: a client connected. <see cref="ClaimedIp"/> is what the node saw (a hint: the hub keys its guards on it together with per-node budgets). There is no "is the host's own client" flag on the node link.</summary>
    public sealed class LinkClientOpen : ClusterMessage
    {
        /// <summary>The node's key for the connection: counts up from 1, never reused in the node's life.</summary>
        public long ConnKey { get; }
        /// <summary>The client's address as text (any form; empty = unknown). An unauthenticated claim.</summary>
        public string ClaimedIp { get; }

        public LinkClientOpen(long connKey, string claimedIp)
        {
            ConnKey = Check.Positive(connKey, "connKey");
            ClaimedIp = Check.Text(claimedIp, "claimedIp", ClusterLimits.MaxClaimedIpChars);
        }

        public override LinkOpcode Opcode => LinkOpcode.ClientOpen;

        public override void Write(FrameWriter w) => w.U64((ulong)ConnKey).String(ClaimedIp, ClusterLimits.MaxClaimedIpChars);

        public static LinkClientOpen Read(FrameReader r) => new LinkClientOpen(LinkSessionInfo.ReadKey(r), r.String(ClusterLimits.MaxClaimedIpChars));
    }

    /// <summary>Node to hub: a frame the client sent (a hello, a cookie hello or a secure frame), opaque to the node. At most <see cref="ClusterLimits.MaxClientFrameBytes"/>: a node drops anything longer and reports a violation.</summary>
    public sealed class LinkClientFrame : ClusterMessage
    {
        private readonly byte[] frame;

        public long ConnKey { get; }
        /// <summary>The bytes (do not modify).</summary>
        public byte[] Frame => frame;
        public int Length => frame.Length;

        public LinkClientFrame(long connKey, byte[] frame)
        {
            ConnKey = Check.Positive(connKey, "connKey");
            if (frame == null || frame.Length == 0 || frame.Length > ClusterLimits.MaxClientFrameBytes)
                throw Check.Bad("client frame");
            this.frame = (byte[])frame.Clone();
        }

        public override LinkOpcode Opcode => LinkOpcode.ClientFrame;

        public override void Write(FrameWriter w) => w.U64((ulong)ConnKey).Bytes(frame, ClusterLimits.MaxClientFrameBytes);

        public static LinkClientFrame Read(FrameReader r)
        {
            long key = LinkSessionInfo.ReadKey(r);
            return new LinkClientFrame(key, r.Bytes(ClusterLimits.MaxClientFrameBytes));
        }
    }

    /// <summary>Node to hub: the client's connection ended.</summary>
    public sealed class LinkClientClosed : ClusterMessage
    {
        public long ConnKey { get; }

        public LinkClientClosed(long connKey)
        {
            ConnKey = Check.Positive(connKey, "connKey");
        }

        public override LinkOpcode Opcode => LinkOpcode.ClientClosed;

        public override void Write(FrameWriter w) => w.U64((ulong)ConnKey);

        public static LinkClientClosed Read(FrameReader r) => new LinkClientClosed(LinkSessionInfo.ReadKey(r));
    }

    /// <summary>Node to hub: the relay saw the client misbehave (an RPC before logging in, a flood, an oversized frame). Strike points in thousandths; a node cannot make one message worth more than <see cref="ClusterLimits.MaxViolationWeightMilli"/>.</summary>
    public sealed class LinkClientViolation : ClusterMessage
    {
        public long ConnKey { get; }
        /// <summary>A short machine-friendly reason (printable text).</summary>
        public string Reason { get; }
        public ushort WeightMilli { get; }

        public LinkClientViolation(long connKey, string reason, ushort weightMilli)
        {
            ConnKey = Check.Positive(connKey, "connKey");
            Reason = Check.Text(reason, "reason", ClusterLimits.MaxReasonChars, allowEmpty: false);
            WeightMilli = (ushort)Check.InRange(weightMilli, 0, ClusterLimits.MaxViolationWeightMilli, "weight");
        }

        public override LinkOpcode Opcode => LinkOpcode.ClientViolation;

        public override void Write(FrameWriter w) => w.U64((ulong)ConnKey).String(Reason, ClusterLimits.MaxReasonChars).U16(WeightMilli);

        public static LinkClientViolation Read(FrameReader r) => new LinkClientViolation(LinkSessionInfo.ReadKey(r), r.String(ClusterLimits.MaxReasonChars), r.U16());
    }

    /// <summary>
    /// Why a node could not put a player into the world: a CLOSED set. The wire carries this code and nothing else; the HUB maps it to its own text (<see cref="LinkEnterReasons.Text"/>) before it tells the player. A node never writes
    /// text a player reads: the player trusts what arrives on the channel the hub terminates (the client pinned the HUB's key), so a compromised game server must not be able to put words on the character screen.
    /// </summary>
    public enum LinkEnterReason : byte
    {
        /// <summary>The player was spawned.</summary>
        Ok = 0,
        /// <summary>The character could not be taken (the lease is held, the data could not be read, the character is gone).</summary>
        CharacterUnavailable = 1,
        /// <summary>The node has no room.</summary>
        WorldFull = 2,
        /// <summary>The node is in maintenance or draining.</summary>
        Maintenance = 3,
        /// <summary>The destination refused the arrival (a run that is over, a realm that is not the character's).</summary>
        DestinationRefused = 4,
        /// <summary>Anything else that went wrong on the node (the details are in the node's own log).</summary>
        Failed = 5,
    }

    /// <summary>The hub's own words for a <see cref="LinkEnterReason"/> (fixed text, printable, within <see cref="ClusterLimits.MaxMessageChars"/>).</summary>
    public static class LinkEnterReasons
    {
        public static string Text(LinkEnterReason reason)
        {
            switch (reason)
            {
                case LinkEnterReason.Ok: return "";
                case LinkEnterReason.CharacterUnavailable: return "This character is not available right now. Try again in a moment.";
                case LinkEnterReason.WorldFull: return "The world is full. Try again in a moment.";
                case LinkEnterReason.Maintenance: return "The server is in maintenance. Try again later.";
                case LinkEnterReason.DestinationRefused: return "The destination is not available.";
                default: return "Could not enter the world. Try again in a moment.";
            }
        }
    }

    /// <summary>Node to hub: the answer to an EnterWorld or Redeemed gateway event. The node says WHETHER and, if not, a code from a closed set: no free text (see <see cref="LinkEnterReason"/>).</summary>
    public sealed class LinkEnterResult : ClusterMessage
    {
        public long ConnKey { get; }
        public LinkEnterReason Reason { get; }
        public bool Ok => Reason == LinkEnterReason.Ok;

        public LinkEnterResult(long connKey, LinkEnterReason reason)
        {
            ConnKey = Check.Positive(connKey, "connKey");
            Reason = Check.Defined(reason, "reason");
        }

        public static LinkEnterResult Success(long connKey) => new LinkEnterResult(connKey, LinkEnterReason.Ok);

        public override LinkOpcode Opcode => LinkOpcode.EnterResult;

        public override void Write(FrameWriter w) => w.U64((ulong)ConnKey).U8((byte)Reason);

        public static LinkEnterResult Read(FrameReader r) => new LinkEnterResult(LinkSessionInfo.ReadKey(r), Check.ReadEnum<LinkEnterReason>(r, "reason"));
    }

    /// <summary>Node to hub (city only): the player was stored and removed.</summary>
    public sealed class LinkWorldLeft : ClusterMessage
    {
        public long ConnKey { get; }

        public LinkWorldLeft(long connKey)
        {
            ConnKey = Check.Positive(connKey, "connKey");
        }

        public override LinkOpcode Opcode => LinkOpcode.WorldLeft;

        public override void Write(FrameWriter w) => w.U64((ulong)ConnKey);

        public static LinkWorldLeft Read(FrameReader r) => new LinkWorldLeft(LinkSessionInfo.ReadKey(r));
    }

    /// <summary>Hub to node: a frame for the client of <see cref="ConnKey"/> (a sealed secure frame, opaque to the node).</summary>
    public sealed class LinkToClient : ClusterMessage
    {
        private readonly byte[] frame;

        public long ConnKey { get; }
        /// <summary>The bytes (do not modify).</summary>
        public byte[] Frame => frame;
        public int Length => frame.Length;

        public LinkToClient(long connKey, byte[] frame)
        {
            ConnKey = Check.Positive(connKey, "connKey");
            if (frame == null || frame.Length == 0 || frame.Length > ClusterLimits.MaxToClientFrameBytes)
                throw Check.Bad("client frame");
            this.frame = (byte[])frame.Clone();
        }

        public override LinkOpcode Opcode => LinkOpcode.ToClient;

        public override void Write(FrameWriter w) => w.U64((ulong)ConnKey).Bytes(frame, ClusterLimits.MaxToClientFrameBytes);

        public static LinkToClient Read(FrameReader r)
        {
            long key = LinkSessionInfo.ReadKey(r);
            return new LinkToClient(key, r.Bytes(ClusterLimits.MaxToClientFrameBytes));
        }
    }

    /// <summary>
    /// Hub to node: what the hub's account service decided about a client connection. Mirrors the in-process gateway event, with a PSEUDONYM where the process-local event carries an account id and a name: the node
    /// never learns either. What is required depends on the kind: Authenticated needs the pseudonym, EnterWorld the pseudonym, the character and a grant id, Redeemed the pseudonym, the character and the transfer.
    /// </summary>
    public sealed class LinkGatewayEvent : ClusterMessage
    {
        public long ConnKey { get; }
        public LinkGatewayKind Kind { get; }
        public string Pseudonym { get; }
        public string CharacterId { get; }
        public string TransferId { get; }
        /// <summary>For Redeemed at a dungeon: the run the character joins (empty for a city destination and for every other kind). Not secret, but only ever sent to the node that hosts the run, so a dungeon node never searches runs by membership (spec O4).</summary>
        public string RunId { get; }
        /// <summary>The hub's id of the grant behind an EnterWorld (0 otherwise).</summary>
        public ulong GrantId { get; }
        public string Reason { get; }
        /// <summary>For Closed: the session ended because the client misbehaved.</summary>
        public bool Abuse { get; }

        public LinkGatewayEvent(long connKey, LinkGatewayKind kind, string pseudonym, string characterId, string transferId, string runId, ulong grantId, string reason, bool abuse)
        {
            ConnKey = Check.Positive(connKey, "connKey");
            Kind = Check.Defined(kind, "kind");
            Pseudonym = Check.Id(pseudonym, "pseudonym", allowEmpty: true);
            CharacterId = Check.Hex32(characterId, "characterId", allowEmpty: true);
            TransferId = Check.Hex32(transferId, "transferId", allowEmpty: true);
            RunId = Check.RunId(runId, "runId", allowEmpty: true);
            if (RunId.Length != 0 && kind != LinkGatewayKind.Redeemed)
                throw Check.Bad("runId");
            GrantId = grantId;
            Reason = Check.Text(reason, "reason", ClusterLimits.MaxMessageChars);
            Abuse = abuse;
            // a field belongs to the kinds that use it: a node that dispatches on "grantId != 0", "transferId != empty" or "characterId != empty" instead of on the kind must not be able to act on an event of another kind
            bool pseud = Pseudonym.Length != 0, character = CharacterId.Length != 0, transfer = TransferId.Length != 0, grant = GrantId != 0;
            if (grant && kind != LinkGatewayKind.EnterWorld)
                throw Check.Bad("grantId");
            if (transfer && kind != LinkGatewayKind.Redeemed)
                throw Check.Bad("transferId");
            if (character && kind != LinkGatewayKind.EnterWorld && kind != LinkGatewayKind.Redeemed && kind != LinkGatewayKind.LeaveWorld)
                throw Check.Bad("characterId");
            if (abuse && kind != LinkGatewayKind.Closed)
                throw Check.Bad("abuse");
            switch (kind)
            {
                case LinkGatewayKind.Authenticated:
                    if (!pseud)
                        throw Check.Bad("pseudonym");
                    break;
                case LinkGatewayKind.EnterWorld:
                    if (!pseud || !character || !grant)
                        throw Check.Bad("enter event");
                    break;
                case LinkGatewayKind.Redeemed:
                    if (!pseud || !character || !transfer)
                        throw Check.Bad("redeem event");
                    break;
            }
        }

        public override LinkOpcode Opcode => LinkOpcode.GatewayEvent;

        public override void Write(FrameWriter w)
        {
            w.U64((ulong)ConnKey).U8((byte)Kind).String(Pseudonym, ClusterLimits.MaxIdChars).String(CharacterId, ClusterLimits.HexIdChars).String(TransferId, ClusterLimits.HexIdChars);
            w.String(RunId, ClusterLimits.MaxRunIdChars).U64(GrantId).String(Reason, ClusterLimits.MaxMessageChars).Bool(Abuse);
        }

        public static LinkGatewayEvent Read(FrameReader r)
        {
            long key = LinkSessionInfo.ReadKey(r);
            LinkGatewayKind kind = Check.ReadEnum<LinkGatewayKind>(r, "kind");
            string pseudonym = r.String(ClusterLimits.MaxIdChars);
            string characterId = r.String(ClusterLimits.HexIdChars);
            string transferId = r.String(ClusterLimits.HexIdChars);
            string runId = r.String(ClusterLimits.MaxRunIdChars);
            ulong grant = r.U64();
            string reason = r.String(ClusterLimits.MaxMessageChars);
            return new LinkGatewayEvent(key, kind, pseudonym, characterId, transferId, runId, grant, reason, r.Bool());
        }
    }
}
#endif
