#if SM_CLUSTER
using System;
using GameNet.Security;

namespace GameNet.Cluster
{
    /// <summary>The opcodes of the HANDSHAKE phase: the sealed records that cross the link between the secure handshake and the first link message. They are bare (<c>opcode | body</c>); after Welcome every record is a message-layer record.</summary>
    public static class HandshakeOps
    {
        /// <summary>Node to hub: the first sealed record.</summary>
        public const byte NodeHello = 0x01;
        /// <summary>Hub to node: accepted.</summary>
        public const byte Welcome = 0x81;
        /// <summary>Hub to node: refused.</summary>
        public const byte Reject = 0x82;
        /// <summary>Hub to node: the hub is going away (or the node must).</summary>
        public const byte Shutdown = 0x83;
    }

    /// <summary>Why the hub refused a node. The wire has exactly ONE reason for every authentication failure (<see cref="Auth"/>): unknown node, wrong role, wrong serial, revoked, bad source address, unknown key id and bad proof are indistinguishable to the peer.</summary>
    public enum RejectReason : byte
    {
        /// <summary>The protocol version or the build id differs (no N-1). Only a peer that PROVED its identity is told.</summary>
        Version = 1,
        /// <summary>Not authenticated, whatever the cause.</summary>
        Auth = 2,
        /// <summary>The hub cannot take the node now (try again with the usual backoff).</summary>
        Busy = 3,
        /// <summary>The node's generation is stale: it must freeze its players and EXIT (terminal for the process).</summary>
        Fenced = 4,
        /// <summary>The hub is in maintenance: no new nodes.</summary>
        Maintenance = 5,
    }

    /// <summary>The reasons of a handshake-phase <see cref="HandshakeShutdown"/> (the same five names as the link's Shutdown message).</summary>
    public enum HandshakeShutdownReason : byte
    {
        Fenced = 1,
        Drain = 2,
        Maintenance = 3,
        Revoked = 4,
        HubStopping = 5,
    }

    /// <summary>The node's first sealed record. The hub trusts nothing in it until the proof verified.</summary>
    public sealed class NodeHello
    {
        public ushort ProtocolVersion;
        public string BuildId = "";
        public string NodeId = "";
        public string Role = "";
        public uint Serial;
        public string Kid = "";
        /// <summary>Random 128 bits per process start, as 32 lower case hex digits.</summary>
        public string IncarnationId = "";
        /// <summary>0 for a node that starts: the hub assigns a generation. Otherwise the generation the node holds (a generation counts from 1 and fits a signed 64-bit number: the decoder refuses anything above <c>long.MaxValue</c>, which no hub has issued).</summary>
        public ulong ClaimedGeneration;
        /// <summary>HMAC-SHA256 over the channel binding and the identity (see <see cref="NodeAuth"/>): 32 bytes.</summary>
        public byte[] Proof = new byte[NodeAuth.ProofSize];

        public override string ToString() => "NodeHello(" + (NodeIds.IsNodeId(NodeId) ? NodeId : "?") + ")"; // never the proof
    }

    /// <summary>The hub's acceptance. Durations are DURATIONS in milliseconds: the wire never carries a wall-clock timestamp.</summary>
    public sealed class Welcome
    {
        /// <summary>Assigned by the hub per authenticated link; never reused in a hub process.</summary>
        public ulong NodeSessionId;
        public ulong Generation;
        /// <summary>The same incarnation and generation as before: a link flap, not a new process.</summary>
        public bool Resumed;
        public uint TLeaseMs;
        public uint TRenewMs;
        public uint THbMs;
        public uint TRpcMs;
        public uint MaxMessageBytes;
        public uint AclVersion;
        public string HubInstanceId = "";
        /// <summary>The hub has executed every request of this node up to this id.</summary>
        public ulong AckedUpTo;

        /// <summary>
        /// What a node checks about a Welcome before it starts to use it, for the LINK profile (the one every real node runs): ranges, numbers that count from 1 and fit a signed 64-bit number (generation, node session id, ack), the message limit
        /// EQUAL to what the Link codecs enforce (<see cref="ClusterLimits.MaxMessageBytes"/>: a smaller one makes a legal character unsendable, a larger one lets a node build messages its own decoder refuses) and the announced durations
        /// CONSISTENT with each other (<see cref="ClusterTiming.ForNode"/>: a renewal due after the freeze would let the node act on a lease it must already have given up).
        /// </summary>
        public bool TryValidate(out string problem) => Validate(true, out problem);

        /// <summary>The same checks for a transport that deliberately runs a message layer with another limit (tests and tools of the transport alone): the message limit only has to be inside the supported range.</summary>
        public bool TryValidateTransportOnly(out string problem) => Validate(false, out problem);

        private bool Validate(bool linkProfile, out string problem)
        {
            problem = "";
            const uint OneHourMs = 3_600_000;
            if (TLeaseMs == 0 || TLeaseMs > OneHourMs || TRenewMs == 0 || TRenewMs > OneHourMs || THbMs == 0 || THbMs > OneHourMs || TRpcMs == 0 || TRpcMs > OneHourMs)
            {
                problem = "a timing outside 1 ms to 1 hour";
                return false;
            }
            if (MaxMessageBytes < LinkLimits.MinMaxMessageBytes || MaxMessageBytes > LinkLimits.CeilingMaxMessageBytes)
            {
                problem = "a message size limit outside the supported range";
                return false;
            }
            if (linkProfile && MaxMessageBytes != (uint)ClusterLimits.MaxMessageBytes)
            {
                problem = "a message size limit other than the one the link codecs enforce";
                return false;
            }
            if (!NodeIds.IsHubInstanceId(HubInstanceId))
            {
                problem = "a malformed hub instance id";
                return false;
            }
            if (Generation == 0 || Generation > long.MaxValue || NodeSessionId == 0 || NodeSessionId > long.MaxValue || AckedUpTo > long.MaxValue)
            {
                problem = "a generation, a session id or an acknowledgement that no hub issues";
                return false;
            }
            if (ClusterTiming.ForNode((int)TLeaseMs, (int)TRenewMs, (int)THbMs, (int)TRpcMs).Validate().Count != 0)
            {
                problem = "durations that break the timing budget";
                return false;
            }
            return true;
        }
    }

    /// <summary>The hub's refusal.</summary>
    public sealed class Reject
    {
        public RejectReason Reason;

        public Reject()
        {
        }

        public Reject(RejectReason reason)
        {
            Reason = reason;
        }
    }

    public sealed class HandshakeShutdown
    {
        public HandshakeShutdownReason Reason;
    }

    /// <summary>
    /// Encodes and decodes the handshake-phase records. Every decoder reads hostile bytes through <see cref="FrameReader"/> with explicit caps, checks every field, demands the exact end of the record and throws only
    /// <see cref="ProtocolException"/>. No message text carries a secret.
    /// </summary>
    public static class HandshakeCodec
    {
        /// <summary>One byte spelling per record: the shared frame reader accepts over-long numbers, so a decoded record is written again and must equal what arrived.</summary>
        private static void RequireCanonical(byte[] received, byte[] canonical)
        {
            if (received.Length != canonical.Length)
                throw new ProtocolException("A handshake record that is not in canonical form.");
            for (int i = 0; i < received.Length; i++)
                if (received[i] != canonical[i])
                    throw new ProtocolException("A handshake record that is not in canonical form.");
        }

        public static byte[] Encode(NodeHello h)
        {
            if (h == null)
                throw new ArgumentNullException(nameof(h));
            return new FrameWriter(256).U8(HandshakeOps.NodeHello).U16(h.ProtocolVersion).String(h.BuildId, NodeIds.MaxBuildId).String(h.NodeId, NodeIds.MaxNodeId).String(h.Role, NodeIds.MaxRole)
                .U32(h.Serial).String(h.Kid, NodeIds.MaxKid).String(h.IncarnationId, NodeIds.IncarnationChars).U64(h.ClaimedGeneration).Bytes(h.Proof, NodeAuth.ProofSize).ToArray();
        }

        /// <summary>The opcode of a record (the first byte). Throws for an empty record.</summary>
        public static byte PeekOp(byte[] plaintext)
        {
            if (plaintext == null || plaintext.Length == 0)
                throw new ProtocolException("An empty handshake record.");
            return plaintext[0];
        }

        public static NodeHello DecodeNodeHello(byte[] plaintext)
        {
            var r = new FrameReader(plaintext);
            if (r.U8() != HandshakeOps.NodeHello)
                throw new ProtocolException("Not a NodeHello.");
            var h = new NodeHello
            {
                ProtocolVersion = r.U16(),
                BuildId = r.String(NodeIds.MaxBuildId),
                NodeId = r.String(NodeIds.MaxNodeId),
                Role = r.String(NodeIds.MaxRole),
                Serial = r.U32(),
                Kid = r.String(NodeIds.MaxKid),
                IncarnationId = r.String(NodeIds.IncarnationChars),
                ClaimedGeneration = r.U64(),
                Proof = r.Bytes(NodeAuth.ProofSize),
            };
            r.ExpectEnd();
            if (h.ClaimedGeneration > long.MaxValue)
                throw new ProtocolException("A NodeHello generation that no hub has issued.");
            RequireCanonical(plaintext, Encode(h));
            if (!NodeIds.IsBuildId(h.BuildId) || !NodeIds.IsNodeId(h.NodeId) || !NodeIds.IsRoleText(h.Role) || !NodeIds.IsKid(h.Kid) || !NodeIds.IsIncarnation(h.IncarnationId))
                throw new ProtocolException("A NodeHello field is malformed.");
            if (h.Proof.Length != NodeAuth.ProofSize)
                throw new ProtocolException("A NodeHello proof of the wrong size.");
            return h;
        }

        public static byte[] Encode(Welcome w)
        {
            if (w == null)
                throw new ArgumentNullException(nameof(w));
            return new FrameWriter(96).U8(HandshakeOps.Welcome).U64(w.NodeSessionId).U64(w.Generation).Bool(w.Resumed).U32(w.TLeaseMs).U32(w.TRenewMs).U32(w.THbMs).U32(w.TRpcMs)
                .U32(w.MaxMessageBytes).U32(w.AclVersion).String(w.HubInstanceId, NodeIds.MaxHubInstanceId).U64(w.AckedUpTo).ToArray();
        }

        public static Welcome DecodeWelcome(byte[] plaintext)
        {
            var r = new FrameReader(plaintext);
            if (r.U8() != HandshakeOps.Welcome)
                throw new ProtocolException("Not a Welcome.");
            var w = new Welcome
            {
                NodeSessionId = r.U64(),
                Generation = r.U64(),
                Resumed = r.Bool(),
                TLeaseMs = r.U32(),
                TRenewMs = r.U32(),
                THbMs = r.U32(),
                TRpcMs = r.U32(),
                MaxMessageBytes = r.U32(),
                AclVersion = r.U32(),
                HubInstanceId = r.String(NodeIds.MaxHubInstanceId),
                AckedUpTo = r.U64(),
            };
            r.ExpectEnd();
            if (!NodeIds.IsHubInstanceId(w.HubInstanceId))
                throw new ProtocolException("A Welcome hub instance id is malformed.");
            RequireCanonical(plaintext, Encode(w));
            return w;
        }

        public static byte[] Encode(Reject m)
        {
            if (m == null)
                throw new ArgumentNullException(nameof(m));
            return new FrameWriter(8).U8(HandshakeOps.Reject).U8((byte)m.Reason).ToArray();
        }

        public static Reject DecodeReject(byte[] plaintext)
        {
            var r = new FrameReader(plaintext);
            if (r.U8() != HandshakeOps.Reject)
                throw new ProtocolException("Not a Reject.");
            byte reason = r.U8();
            r.ExpectEnd();
            if (reason < (byte)RejectReason.Version || reason > (byte)RejectReason.Maintenance)
                throw new ProtocolException("An unknown reject reason.");
            return new Reject((RejectReason)reason);
        }

        public static byte[] Encode(HandshakeShutdown m)
        {
            if (m == null)
                throw new ArgumentNullException(nameof(m));
            return new FrameWriter(8).U8(HandshakeOps.Shutdown).U8((byte)m.Reason).ToArray();
        }

        public static HandshakeShutdown DecodeShutdown(byte[] plaintext)
        {
            var r = new FrameReader(plaintext);
            if (r.U8() != HandshakeOps.Shutdown)
                throw new ProtocolException("Not a Shutdown.");
            byte reason = r.U8();
            r.ExpectEnd();
            if (reason < (byte)HandshakeShutdownReason.Fenced || reason > (byte)HandshakeShutdownReason.HubStopping)
                throw new ProtocolException("An unknown shutdown reason.");
            return new HandshakeShutdown { Reason = (HandshakeShutdownReason)reason };
        }
    }
}
#endif
