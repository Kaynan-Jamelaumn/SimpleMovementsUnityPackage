#if SM_CLUSTER
using System;
using System.Collections.Generic;
using GameNet.Security;

namespace GameNet.Cluster
{
    /// <summary>
    /// The priority class of a link message. The sender interleaves the CHUNKS of different messages by class (a lower number is sent first), so a 512 KiB save never delays a <see cref="Control"/> message by more than the one chunk that is
    /// already being written. Messages of one class leave in the order they were queued; messages of different classes may overtake each other. A <see cref="Control"/> message is ALWAYS a single record (it must fit
    /// <see cref="LinkLimits.SingleCapacity"/> bytes), which is what makes that guarantee unconditional.
    /// </summary>
    public enum LinkPriority : byte
    {
        /// <summary>Heartbeats, lease renewals, shutdown, takeover: small, never delayed.</summary>
        Control = 0,
        /// <summary>Accepting a character (a transfer or a lease): the player is waiting.</summary>
        Accept = 1,
        /// <summary>Saves and releases.</summary>
        Save = 2,
        /// <summary>Login, character lists, the relayed client plane.</summary>
        Login = 3,
        /// <summary>Operator and audit traffic.</summary>
        Admin = 4,
    }

    /// <summary>Sizes and counts of the link message layer (one place, so the sender, the receiver and the tests agree).</summary>
    public static class LinkLimits
    {
        /// <summary>Largest plaintext of one secure record (the secure channel's own bound).</summary>
        public const int RecordMax = SecureChannelProtocol.MaxPlaintext;

        /// <summary>The largest FRAME BODY an authenticated link accepts: one sealed record of <see cref="RecordMax"/> bytes.</summary>
        public const int AuthenticatedFrameMax = SecureChannelProtocol.MaxPlaintext + SecureChannelProtocol.DataFrameOverhead;

        /// <summary>Frame body cap while the server awaits the node's first hello (<see cref="SecureChannelProtocol.HelloSize"/> is 86 bytes).</summary>
        public const int AwaitHelloFrameMax = 256;

        /// <summary>Frame body cap while the server awaits the NodeHello (the first sealed record).</summary>
        public const int AwaitNodeHelloFrameMax = 1024;

        /// <summary>Frame body cap while the node awaits the hub's reply to its hello (a 81 byte reply or a one byte refusal).</summary>
        public const int AwaitReplyFrameMax = 256;

        /// <summary>Frame body cap while the node awaits Welcome, Reject or Shutdown.</summary>
        public const int AwaitWelcomeFrameMax = 1024;

        /// <summary>Header of a record that carries a whole message: just the kind.</summary>
        public const int SingleHeader = 1;

        /// <summary>Header of a chunk: <c>kind u8 | msgId u32 | index u16 | total u16</c>.</summary>
        public const int ChunkHeader = 9;

        /// <summary>The largest message that goes as ONE record.</summary>
        public const int SingleCapacity = RecordMax - SingleHeader;

        /// <summary>Payload bytes of every chunk except the last (which carries 1 to this many).</summary>
        public const int ChunkPayload = RecordMax - ChunkHeader;

        /// <summary>The receiver reassembles at most this many messages at once (First, Middle..., Last of different messages may interleave).</summary>
        public const int MaxConcurrentReassemblies = 4;

        /// <summary>Default <c>MaxMessageBytes</c>: a character is up to 2 MiB, a save up to 512 KiB, a SaveMany up to 8 saves.</summary>
        public const int DefaultMaxMessageBytes = 4 * 1024 * 1024;

        /// <summary>The smallest <c>MaxMessageBytes</c> an endpoint accepts.</summary>
        public const int MinMaxMessageBytes = 64 * 1024;

        /// <summary>The largest <c>MaxMessageBytes</c> an endpoint accepts (a hub that announces more is refused by a node).</summary>
        public const int CeilingMaxMessageBytes = 64 * 1024 * 1024;

        /// <summary>Chunks needed for a message of <paramref name="length"/> bytes (1 when it fits one record).</summary>
        public static int ChunksFor(int length) => length <= SingleCapacity ? 1 : (int)(((long)length + ChunkPayload - 1) / ChunkPayload);
    }

    /// <summary>
    /// Why an AUTHENTICATED link ended. The names are the VALUES of the <c>reason</c> label of <c>sm_hub_link_closed_total</c>: a small fixed set, never an id (a test pins them).
    /// The listener (the message set of the hub) may close a link with the reasons in the second half of the list.
    /// </summary>
    public enum LinkCloseReason
    {
        None = 0,
        // -- ended by the transport
        PeerClosed,
        IdleTimeout,
        /// <summary>A frame or record that is not what the state allows (bad length, wrong type).</summary>
        BadFrame,
        /// <summary>A secure frame that did not open (tampered, replayed, reordered, wrong direction).</summary>
        ChannelFailure,
        /// <summary>A chunk that breaks the reassembly rules (gap, duplicate, lying total, too many reassemblies, too many bytes).</summary>
        ReassemblyViolation,
        ReassemblyTimeout,
        SendQueueFull,
        WriteTimeout,
        WriteFailed,
        ReadFailed,
        /// <summary>More records per second than the link allows.</summary>
        RateLimit,
        // -- asked for by the layer above (the hub's message handling, the operator)
        /// <summary>A payload that cannot be decoded, has trailing bytes, or a value out of range.</summary>
        MalformedMessage,
        UnknownOpcode,
        /// <summary>A message that is not allowed in the link's state or for its role.</summary>
        WrongState,
        /// <summary>A second link for the same node id replaced this one.</summary>
        Superseded,
        Revoked,
        Fenced,
        Drain,
        Maintenance,
        HubStopping,
        /// <summary>Any other decision of the application.</summary>
        Application,
        /// <summary>The listener threw: the link is closed (its state may be inconsistent) and the fault is logged.</summary>
        ListenerFault,
    }

    /// <summary>
    /// Why a connection was refused or failed BEFORE it became an authenticated link. The names are the values of the <c>reason</c> label of <c>sm_hub_node_rejected_total</c>. The WIRE only ever shows a node one generic
    /// <c>Reject{Auth}</c> for every <c>Auth*</c> value: the detail lives in the hub's log and in this label (which is only served on the loopback status endpoint).
    /// </summary>
    public enum NodeRejectReason
    {
        None = 0,
        /// <summary>The source address is not inside any allowed network, or is not an address at all.</summary>
        Address,
        /// <summary>The source address connected too often.</summary>
        ConnectRate,
        /// <summary>Too many sockets that had not authenticated yet.</summary>
        UnauthLimit,
        /// <summary>Too many links.</summary>
        LinkLimit,
        /// <summary>The first hello was not a usable hello (wrong size, wrong type, a key the hub does not hold, damaged).</summary>
        Handshake,
        /// <summary>The peer was too slow (the receive timeout before the node proof verified).</summary>
        Timeout,
        /// <summary>The NodeHello could not be decoded.</summary>
        Malformed,
        /// <summary>Protocol version or build id differs (answered with <c>Reject{Version}</c>, only to a peer that proved its identity).</summary>
        Version,
        AuthUnknownNode,
        AuthRole,
        AuthSerial,
        AuthRevoked,
        AuthSource,
        AuthKid,
        AuthProof,
        Busy,
        Fenced,
        Maintenance,
        /// <summary>The hub is stopping.</summary>
        Stopping,
        /// <summary>A fault inside the hub while admitting the node (the admitter threw).</summary>
        Internal,
    }

    /// <summary>The fixed label values of the two metrics.</summary>
    public static class ClusterReasons
    {
        private static readonly string[] CloseNames =
        {
            "none", "peer_closed", "idle_timeout", "bad_frame", "channel_failure", "reassembly_violation", "reassembly_timeout", "send_queue_full",
            "write_timeout", "write_failed", "read_failed", "rate_limit", "malformed_message", "unknown_opcode", "wrong_state", "superseded", "revoked",
            "fenced", "drain", "maintenance", "hub_stopping", "application", "listener_fault",
        };

        private static readonly string[] RejectNames =
        {
            "none", "address", "connect_rate", "unauth_limit", "link_limit", "handshake", "timeout", "malformed", "version", "auth_unknown_node", "auth_role",
            "auth_serial", "auth_revoked", "auth_source", "auth_kid", "auth_proof", "busy", "fenced", "maintenance", "stopping", "internal",
        };

        public static int CloseReasonCount => CloseNames.Length;

        public static int RejectReasonCount => RejectNames.Length;

        public static string Name(LinkCloseReason reason)
        {
            int i = (int)reason;
            return i >= 0 && i < CloseNames.Length ? CloseNames[i] : "none";
        }

        public static string Name(NodeRejectReason reason)
        {
            int i = (int)reason;
            return i >= 0 && i < RejectNames.Length ? RejectNames[i] : "none";
        }

        /// <summary>Every label value of <c>sm_hub_link_closed_total</c> (without <c>none</c>).</summary>
        public static IReadOnlyList<string> AllCloseNames()
        {
            var l = new List<string>(CloseNames);
            l.RemoveAt(0);
            return l;
        }

        /// <summary>Every label value of <c>sm_hub_node_rejected_total</c> (without <c>none</c>).</summary>
        public static IReadOnlyList<string> AllRejectNames()
        {
            var l = new List<string>(RejectNames);
            l.RemoveAt(0);
            return l;
        }
    }
}
#endif
