#if SM_CLUSTER
using System;
using System.Threading;
using GameNet.Persistence;
using GameNet.Security;

namespace GameNet.Cluster
{
    /// <summary>Why a link message was refused. The hub maps it to the reason it closes the link with (the transport's <c>LinkCloseReason</c>): <see cref="UnknownOpcode"/> to the unknown-opcode reason, <see cref="NotAllowed"/>, <see cref="WrongDirection"/>, <see cref="WrongPhase"/> to the wrong-state reason, the rest to the malformed-message reason.</summary>
    public enum LinkDecodeError
    {
        None = 0,
        /// <summary>No bytes at all.</summary>
        Empty,
        /// <summary>More than <see cref="ClusterLimits.MaxMessageBytes"/>.</summary>
        TooLarge,
        /// <summary>The first byte is not an opcode of the table.</summary>
        UnknownOpcode,
        /// <summary>An opcode that travels the other way (a node sent a hub-to-node message, or the reverse).</summary>
        WrongDirection,
        /// <summary>A handshake-phase message on an established link.</summary>
        WrongPhase,
        /// <summary>The ACL says this role may not send it.</summary>
        NotAllowed,
        /// <summary>The body is malformed: truncated, too long, a value out of range, bad text, trailing bytes.</summary>
        Malformed,
    }

    /// <summary>
    /// Encodes and decodes whole link messages: <c>opcode byte | body</c>. The decoder reads hostile bytes: it refuses an empty or oversized message, an opcode that is not in the table or that travels the other way, a role that may not send it,
    /// a malformed body and trailing bytes, and it throws ONLY <see cref="ProtocolException"/> (a catch-all turns any other fault of a decoder into one and counts it in <see cref="UnexpectedDecodeFaults"/>, which a test holds at zero).
    /// It keeps no state: any number of threads may use it.
    /// </summary>
    public static class LinkCodec
    {
        private static long unexpected;

        /// <summary>Messages up to this many bytes are checked for canonical form (see <see cref="IsCanonical"/>).</summary>
        public const int CanonicalCheckMaxBytes = 64 * 1024;

        /// <summary>Faults of a decoder other than a <see cref="ProtocolException"/> (a bug: the caught exception is turned into a protocol error so a hostile message cannot take a reader thread down). Tests assert it stays 0.</summary>
        public static long UnexpectedDecodeFaults => Interlocked.Read(ref unexpected);

        /// <summary>The opcode byte and the body. Throws <see cref="ProtocolException"/> when the message would exceed <see cref="ClusterLimits.MaxMessageBytes"/> or a field is invalid.</summary>
        public static byte[] Encode(ClusterMessage message)
        {
            if (message == null)
                throw new ProtocolException("No message.");
            var w = new FrameWriter(64);
            w.U8((byte)message.Opcode);
            try
            {
                message.Write(w);
            }
            catch (ProtocolException)
            {
                throw;
            }
            catch (Exception)
            {
                throw new ProtocolException("The message could not be encoded.");
            }
            if (w.Length > ClusterLimits.MaxMessageBytes)
                throw new ProtocolException("The message is larger than a link message may be.");
            message.NoteEncodedLength(w.Length);
            return w.ToArray();
        }

        /// <summary>Decodes a message that travels in <paramref name="direction"/> (what the receiver expects: the hub reads <see cref="LinkDirection.NodeToHub"/>). Throws <see cref="ProtocolException"/>.</summary>
        public static ClusterMessage Decode(byte[] data, LinkDirection direction, SectionPolicy policy = null)
        {
            if (!Core(data, 0, data != null ? data.Length : 0, direction, false, LinkRole.None, policy, out ClusterMessage m, out LinkDecodeError e))
                throw new ProtocolException(Describe(e));
            return m;
        }

        /// <summary>
        /// The hub's decode of a message from a node of <paramref name="role"/>: direction node-to-hub AND the opcode ACL (<see cref="LinkAcl.Accepts(LinkRole, LinkOpcode)"/>), in one step. The role must be exactly ONE of City, Dungeon, Zone
        /// (see <see cref="LinkAcl.FromNodeRole"/>): <see cref="LinkRole.None"/> (a link whose role was never set) is REFUSED like every other value that is not a role, never "no ACL".
        /// </summary>
        public static ClusterMessage DecodeFromNode(byte[] data, LinkRole role, SectionPolicy policy = null)
        {
            if (!LinkAcl.IsSingleRole(role))
                throw new ProtocolException(Describe(LinkDecodeError.NotAllowed));
            if (!Core(data, 0, data != null ? data.Length : 0, LinkDirection.NodeToHub, true, role, policy, out ClusterMessage m, out LinkDecodeError e))
                throw new ProtocolException(Describe(e));
            return m;
        }

        public static bool TryDecode(byte[] data, LinkDirection direction, out ClusterMessage message, out LinkDecodeError error) =>
            Core(data, 0, data != null ? data.Length : 0, direction, false, LinkRole.None, null, out message, out error);

        /// <summary>
        /// Direction-only decoding of <c>data[offset .. offset+count)</c> WITHOUT the ACL (the hub's own messages as a node reads them, tests and tools). It is a separate entry point on purpose: the overload that takes a role ALWAYS applies the ACL,
        /// and a role that was never set can therefore never mean "no ACL".
        /// </summary>
        public static bool TryDecodeDirectionOnly(byte[] data, int offset, int count, LinkDirection direction, SectionPolicy policy, out ClusterMessage message, out LinkDecodeError error) =>
            Core(data, offset, count, direction, false, LinkRole.None, policy, out message, out error);

        /// <summary>The hub's non-throwing decode of a node's message (see <see cref="DecodeFromNode"/>): a role that is not exactly one of City, Dungeon, Zone is <see cref="LinkDecodeError.NotAllowed"/>.</summary>
        public static bool TryDecodeFromNode(byte[] data, LinkRole role, SectionPolicy policy, out ClusterMessage message, out LinkDecodeError error)
        {
            if (!LinkAcl.IsSingleRole(role))
            {
                message = null;
                error = LinkDecodeError.NotAllowed;
                return false;
            }
            return Core(data, 0, data != null ? data.Length : 0, LinkDirection.NodeToHub, true, role, policy, out message, out error);
        }

        /// <summary>
        /// Decodes <c>data[offset .. offset+count)</c> sent by a node of <paramref name="fromRole"/> and ALWAYS applies the ACL: <paramref name="fromRole"/> must be exactly one of City, Dungeon, Zone (anything else, <see cref="LinkRole.None"/> included, is
        /// <see cref="LinkDecodeError.NotAllowed"/>: a role that was never set must not mean "no ACL"), the role must be allowed to send the opcode and, for a request, the operation. The direction-only decoding of what the HUB sends
        /// (<see cref="Decode"/>, the overload without a role) is a separate entry point. Never throws for hostile input: the reason is in <paramref name="error"/>.
        /// </summary>
        public static bool TryDecode(byte[] data, int offset, int count, LinkDirection direction, LinkRole fromRole, SectionPolicy policy, out ClusterMessage message, out LinkDecodeError error) =>
            Core(data, offset, count, direction, true, fromRole, policy, out message, out error);

        private static bool Core(byte[] data, int offset, int count, LinkDirection direction, bool applyAcl, LinkRole fromRole, SectionPolicy policy, out ClusterMessage message, out LinkDecodeError error)
        {
            message = null;
            error = LinkDecodeError.None;
            if (data == null || count < 1 || offset < 0 || offset > data.Length || count > data.Length - offset)
            {
                error = LinkDecodeError.Empty;
                return false;
            }
            if (count > ClusterLimits.MaxMessageBytes)
            {
                error = LinkDecodeError.TooLarge;
                return false;
            }
            byte opcode = data[offset];
            if (!LinkOpcodes.TryGet(opcode, out LinkOpcodeInfo info))
            {
                error = LinkDecodeError.UnknownOpcode;
                return false;
            }
            if (info.Direction != direction)
            {
                error = LinkDecodeError.WrongDirection;
                return false;
            }
            if ((info.Phase & LinkPhase.Established) == 0)
            {
                error = LinkDecodeError.WrongPhase;
                return false;
            }
            if (applyAcl && !LinkAcl.Accepts(fromRole, info.Opcode))
            {
                error = LinkDecodeError.NotAllowed;
                return false;
            }
            try
            {
                var r = new FrameReader(data, offset + 1, count - 1);
                ClusterMessage m = ReadBody(info.Opcode, r, ModelCodec.Policy(policy));
                r.ExpectEnd();
                if (!IsCanonical(m, count))
                {
                    error = LinkDecodeError.Malformed;
                    return false;
                }
                m.NoteEncodedLength(count);
                if (applyAcl && m is LinkRequest request && !LinkAcl.Accepts(fromRole, request.Op))
                {
                    error = LinkDecodeError.NotAllowed;
                    return false;
                }
                message = m;
                return true;
            }
            catch (ProtocolException)
            {
                error = LinkDecodeError.Malformed;
                return false;
            }
            catch (Exception)
            {
                // a decoder fault that is not a protocol error: a bug. The reader thread must not die of it, and the tests must notice it.
                Interlocked.Increment(ref unexpected);
                error = LinkDecodeError.Malformed;
                return false;
            }
        }

        /// <summary>
        /// CANONICAL FORM: a message has exactly ONE byte spelling, the one <see cref="Encode"/> writes. The shared frame reader accepts over-long LEB128 numbers (0x85 0x00 for 5), so without this check one message would have many spellings
        /// and any comparison, dedupe or signature over bytes would be unsound. An over-long number only ever makes a message LONGER than its canonical form, so a message that decoded is written again and the two LENGTHS must be equal
        /// (nothing is compared byte by byte and nothing is copied: the writer's buffer is the only allocation). The order of the sections of a save is NOT part of this: the readers accept any order (what is stored does not depend on it)
        /// and the writer sorts. If the message cannot be written again with the DEFAULT section policy (a hub that decodes with a more permissive custom policy) the check cannot be made and the decoded message stands.
        /// <para><b>Scope.</b> This is a WORKAROUND for the shared frame reader (<c>Security/Codec.cs</c>, owned by the security code), whose <c>VarUInt</c> should itself refuse a number whose last byte is 0: that is O(1) and exact for every message. Until it does, the
        /// check covers every message up to <see cref="CanonicalCheckMaxBytes"/>, which is all the control and client plane and every ordinary request; the few huge ones (a save, a grant, a report of hundreds of sessions) are single logical objects keyed by ids
        /// (never compared as bytes) and writing them a second time would add a copy of their size plus a garbage string per field to the hub's decode.</para>
        /// </summary>
        private static bool IsCanonical(ClusterMessage m, int count)
        {
            if (count > CanonicalCheckMaxBytes)
                return true;
            try
            {
                var w = new FrameWriter(count + 16);
                w.U8((byte)m.Opcode);
                m.Write(w);
                return w.Length == count;
            }
            catch (ProtocolException)
            {
                return true;
            }
        }

        /// <summary>The fixed text of an error (never any of the message's content).</summary>
        public static string Describe(LinkDecodeError error)
        {
            switch (error)
            {
                case LinkDecodeError.Empty: return "An empty link message.";
                case LinkDecodeError.TooLarge: return "A link message larger than allowed.";
                case LinkDecodeError.UnknownOpcode: return "An unknown link opcode.";
                case LinkDecodeError.WrongDirection: return "A link message that travels the other way.";
                case LinkDecodeError.WrongPhase: return "A handshake message on an established link.";
                case LinkDecodeError.NotAllowed: return "A link message this role may not send.";
                case LinkDecodeError.Malformed: return "A malformed link message.";
                default: return "";
            }
        }

        private static ClusterMessage ReadBody(LinkOpcode opcode, FrameReader r, SectionPolicy p)
        {
            switch (opcode)
            {
                case LinkOpcode.Heartbeat: return LinkHeartbeat.Read(r);
                case LinkOpcode.NodeReport: return LinkNodeReport.Read(r);
                case LinkOpcode.Request: return LinkRequest.Read(r, p);
                case LinkOpcode.ResolveRequest: return LinkResolveRequest.Read(r);
                case LinkOpcode.RunReady: return LinkRunReady.Read(r);
                case LinkOpcode.RunEnded: return LinkRunEnded.Read(r);
                case LinkOpcode.ClientOpen: return LinkClientOpen.Read(r);
                case LinkOpcode.ClientFrame: return LinkClientFrame.Read(r);
                case LinkOpcode.ClientClosed: return LinkClientClosed.Read(r);
                case LinkOpcode.ClientViolation: return LinkClientViolation.Read(r);
                case LinkOpcode.EnterResult: return LinkEnterResult.Read(r);
                case LinkOpcode.WorldLeft: return LinkWorldLeft.Read(r);

                case LinkOpcode.Shutdown: return LinkShutdown.Read(r);
                case LinkOpcode.HeartbeatAck: return LinkHeartbeatAck.Read(r);
                case LinkOpcode.Response: return LinkResponse.Read(r, p);
                case LinkOpcode.Resolved: return LinkResolved.Read(r, p);
                case LinkOpcode.ReleaseCharacter: return LinkReleaseCharacter.Read(r);
                case LinkOpcode.TransferResolved: return LinkTransferResolved.Read(r);
                case LinkOpcode.PrepareRun: return LinkPrepareRun.Read(r);
                case LinkOpcode.CloseRun: return LinkCloseRun.Read(r);
                case LinkOpcode.Policy: return LinkPolicy.Read(r);
                case LinkOpcode.ToClient: return LinkToClient.Read(r);
                case LinkOpcode.GatewayEvent: return LinkGatewayEvent.Read(r);
                default:
                    // NodeHello, Welcome, Reject: reserved for the handshake and never decoded here (TryDecode refused them by phase before getting this far)
                    throw new ProtocolException("A link message that is not decoded here.");
            }
        }
    }
}
#endif
