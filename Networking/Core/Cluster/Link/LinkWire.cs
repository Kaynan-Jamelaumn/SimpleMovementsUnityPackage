#if SM_CLUSTER
using System;
using GameNet.Persistence;
using GameNet.Security;

namespace GameNet.Cluster
{
    /// <summary>Marks every type that is part of the link's wire format (messages, operation bodies, results, nested records). The schema tests enumerate the marked types and check them all.</summary>
    public interface ILinkWire
    {
    }

    /// <summary>
    /// A message of the node link after authentication. Messages are IMMUTABLE and VALIDATED AT CONSTRUCTION: whatever an instance holds satisfies the invariants of its type, so the decoder (which builds it through the
    /// constructor) and the encoder cannot disagree about what is acceptable, and a hostile value never reaches the code that uses it. A violation throws <see cref="ProtocolException"/> with a fixed text that never echoes the value.
    /// <para><see cref="Write"/> writes the BODY; <see cref="LinkCodec"/> adds the opcode byte and reads it back.</para>
    /// </summary>
    public abstract class ClusterMessage : ILinkWire
    {
        public abstract LinkOpcode Opcode { get; }

        private int encodedLength = -1;

        /// <summary>
        /// The priority class: the default of the opcode (a request takes its operation's, a <see cref="LinkResolveRequest"/> the class of the request it asks about). For the opcodes marked <see cref="LinkOpcodeInfo.ClassBySize"/> the class
        /// DEPENDS ON WHAT THE MESSAGE CARRIES: <c>Control</c> messages must fit ONE secure record (the transport refuses anything else at that class), so a grant answer with a character in it or a report of a few hundred sessions travels as
        /// <c>Accept</c> (chunked), a small one as <c>Control</c>. The sender must queue a message at THIS class, never at the table's.
        /// </summary>
        public virtual LinkTrafficClass TrafficClass
        {
            get
            {
                LinkOpcodeInfo row = LinkOpcodes.Get(Opcode);
                return row.ClassBySize ? LinkOpcodes.ClassFor(row, EncodedLength()) : row.Traffic;
            }
        }

        /// <summary>Remembered by <see cref="LinkCodec.Encode"/> (messages are immutable, so the size never changes; a racing write stores the same number).</summary>
        internal void NoteEncodedLength(int length) => encodedLength = length;

        private int EncodedLength()
        {
            int n = encodedLength;
            if (n < 0)
            {
                var w = new FrameWriter(64);
                w.U8((byte)Opcode);
                Write(w);
                n = w.Length;
                encodedLength = n;
            }
            return n;
        }

        /// <summary>Writes the body (everything after the opcode byte).</summary>
        public abstract void Write(FrameWriter w);

        /// <summary>The opcode only: a message may carry a client's frame or a node's text, so its content is never printed.</summary>
        public override string ToString() => Opcode.ToString();
    }

    /// <summary>The checks every constructor and reader of the link uses. Texts are FIXED: a hostile value is never echoed.</summary>
    internal static class Check
    {
        internal static ProtocolException Bad(string what) => new ProtocolException("Invalid " + what + ".");

        /// <summary>1 to <paramref name="max"/> characters of <see cref="Validate.Id(string,int)"/> text (or empty when allowed).</summary>
        internal static string Id(string s, string what, bool allowEmpty = false, int max = ClusterLimits.MaxIdChars)
        {
            s = s ?? "";
            if (s.Length == 0)
            {
                if (allowEmpty)
                    return s;
                throw Bad(what);
            }
            if (!Validate.Id(s, max))
                throw Bad(what);
            return s;
        }

        /// <summary>A run id: an id of at most <see cref="ClusterLimits.MaxRunIdChars"/> characters (so that "dungeon:" + the id is still a legal realm), or empty when allowed.</summary>
        internal static string RunId(string s, string what, bool allowEmpty = false) => Id(s, what, allowEmpty, ClusterLimits.MaxRunIdChars);

        /// <summary>Exactly 32 lower-case hexadecimal digits (the shape of <see cref="Ids.New"/>), or empty when allowed.</summary>
        internal static string Hex32(string s, string what, bool allowEmpty = false)
        {
            s = s ?? "";
            if (s.Length == 0 && allowEmpty)
                return s;
            if (!Ids.IsWellFormed(s))
                throw Bad(what);
            return s;
        }

        /// <summary>Printable text (no control characters, bidirectional overrides, zero-width characters or lone surrogates).</summary>
        internal static string Text(string s, string what, int max, bool allowEmpty = true)
        {
            s = s ?? "";
            if (!Validate.Text(s, allowEmpty ? 0 : 1, max))
                throw Bad(what);
            return s;
        }

        internal static long NonNegative(long v, string what)
        {
            if (v < 0)
                throw Bad(what);
            return v;
        }

        internal static long Positive(long v, string what)
        {
            if (v < 1)
                throw Bad(what);
            return v;
        }

        internal static long InRange(long v, long min, long max, string what)
        {
            if (v < min || v > max)
                throw Bad(what);
            return v;
        }

        internal static uint AtMost(uint v, long max, string what)
        {
            if (v > max)
                throw Bad(what);
            return v;
        }

        internal static T Defined<T>(T v, string what) where T : struct, Enum
        {
            if (!Enum.IsDefined(typeof(T), v))
                throw Bad(what);
            return v;
        }

        /// <summary>Reads one byte as an enumeration member (a value that is not defined is refused).</summary>
        internal static T ReadEnum<T>(FrameReader r, string what) where T : struct, Enum
        {
            byte b = r.U8();
            return Defined((T)Enum.ToObject(typeof(T), b), what);
        }

        /// <summary>A strictly valid UTF-8 text (an invalid sequence is a protocol error, not a replacement character).</summary>
        internal static string Utf8(byte[] bytes)
        {
            try
            {
                return StrictUtf8.GetString(bytes);
            }
            catch (ArgumentException)
            {
                throw new ProtocolException("Text that is not valid UTF-8.");
            }
        }

        internal static byte[] Utf8Bytes(string s, string what)
        {
            try
            {
                return StrictUtf8.GetBytes(s ?? "");
            }
            catch (ArgumentException)
            {
                throw Bad(what);
            }
        }

        private static readonly System.Text.UTF8Encoding StrictUtf8 = new System.Text.UTF8Encoding(false, true);
    }

    /// <summary>
    /// The numbers the persistence enumerations have ON THE WIRE. They are pinned here, in one table per enumeration, and do NOT follow the enumeration's own numbering: inserting a member in the middle of <see cref="DbStatus"/>
    /// must not silently change the wire format. A member without a number here cannot be sent (a test iterates every member of every enumeration), which forces a conscious decision (and a protocol version bump).
    /// </summary>
    public static class WireEnums
    {
        public static byte Encode(DbStatus s)
        {
            switch (s)
            {
                case DbStatus.Ok: return 0;
                case DbStatus.NotFound: return 1;
                case DbStatus.Exists: return 2;
                case DbStatus.Invalid: return 3;
                case DbStatus.Held: return 4;
                case DbStatus.InTransit: return 5;
                case DbStatus.Fenced: return 6;
                case DbStatus.Conflict: return 7;
                case DbStatus.Frozen: return 8;
                case DbStatus.Expired: return 9;
                case DbStatus.LimitReached: return 10;
                case DbStatus.Banned: return 11;
                case DbStatus.Unavailable: return 12;
                case DbStatus.Throttled: return 13;
                case DbStatus.Denied: return 14;
                case DbStatus.TooLarge: return 15;
                case DbStatus.PolicyViolation: return 16;
                default: throw new ProtocolException("A database status without a wire number.");
            }
        }

        public static bool TryDecode(byte b, out DbStatus s)
        {
            switch (b)
            {
                case 0: s = DbStatus.Ok; return true;
                case 1: s = DbStatus.NotFound; return true;
                case 2: s = DbStatus.Exists; return true;
                case 3: s = DbStatus.Invalid; return true;
                case 4: s = DbStatus.Held; return true;
                case 5: s = DbStatus.InTransit; return true;
                case 6: s = DbStatus.Fenced; return true;
                case 7: s = DbStatus.Conflict; return true;
                case 8: s = DbStatus.Frozen; return true;
                case 9: s = DbStatus.Expired; return true;
                case 10: s = DbStatus.LimitReached; return true;
                case 11: s = DbStatus.Banned; return true;
                case 12: s = DbStatus.Unavailable; return true;
                case 13: s = DbStatus.Throttled; return true;
                case 14: s = DbStatus.Denied; return true;
                case 15: s = DbStatus.TooLarge; return true;
                case 16: s = DbStatus.PolicyViolation; return true;
                default: s = DbStatus.Invalid; return false;
            }
        }

        /// <summary>A lease on the wire is Active (1) or InTransit (2); "no lease" is the absence of the lease.</summary>
        public static byte Encode(LeaseState s)
        {
            switch (s)
            {
                case LeaseState.Active: return 1;
                case LeaseState.InTransit: return 2;
                default: throw new ProtocolException("A lease state without a wire number.");
            }
        }

        public static bool TryDecode(byte b, out LeaseState s)
        {
            switch (b)
            {
                case 1: s = LeaseState.Active; return true;
                case 2: s = LeaseState.InTransit; return true;
                default: s = LeaseState.None; return false;
            }
        }

        /// <summary>A transfer on the wire is Begun (1) to Aborted (5); "no transfer" is the absence of the transfer.</summary>
        public static byte Encode(TransferState s)
        {
            switch (s)
            {
                case TransferState.Begun: return 1;
                case TransferState.Delivered: return 2;
                case TransferState.Redeemed: return 3;
                case TransferState.Accepted: return 4;
                case TransferState.Aborted: return 5;
                default: throw new ProtocolException("A transfer state without a wire number.");
            }
        }

        public static bool TryDecode(byte b, out TransferState s)
        {
            switch (b)
            {
                case 1: s = TransferState.Begun; return true;
                case 2: s = TransferState.Delivered; return true;
                case 3: s = TransferState.Redeemed; return true;
                case 4: s = TransferState.Accepted; return true;
                case 5: s = TransferState.Aborted; return true;
                default: s = TransferState.None; return false;
            }
        }

        public static byte Encode(RunState s)
        {
            switch (s)
            {
                case RunState.Preparing: return 0;
                case RunState.Open: return 1;
                case RunState.Active: return 2;
                case RunState.Closed: return 3;
                default: throw new ProtocolException("A run state without a wire number.");
            }
        }

        public static bool TryDecode(byte b, out RunState s)
        {
            switch (b)
            {
                case 0: s = RunState.Preparing; return true;
                case 1: s = RunState.Open; return true;
                case 2: s = RunState.Active; return true;
                case 3: s = RunState.Closed; return true;
                default: s = RunState.Preparing; return false;
            }
        }

        /// <summary>How a redirect ended for its source: the persistence layer's own enumeration (so a node hands it straight to <c>SessionManager</c>), numbered here: Accepted 1, Aborted 2, Expired 3.</summary>
        public static byte Encode(TransferResolution s)
        {
            switch (s)
            {
                case TransferResolution.Accepted: return 1;
                case TransferResolution.Aborted: return 2;
                case TransferResolution.Expired: return 3;
                default: throw new ProtocolException("A transfer resolution without a wire number.");
            }
        }

        public static bool TryDecode(byte b, out TransferResolution s)
        {
            switch (b)
            {
                case 1: s = TransferResolution.Accepted; return true;
                case 2: s = TransferResolution.Aborted; return true;
                case 3: s = TransferResolution.Expired; return true;
                default: s = TransferResolution.Aborted; return false;
            }
        }

        /// <summary>The node's session state as the report carries it.</summary>
        public static LinkSessionState ToWire(SessionState s)
        {
            switch (s)
            {
                case SessionState.Active: return LinkSessionState.Active;
                case SessionState.InTransit: return LinkSessionState.InTransit;
                case SessionState.Closing: return LinkSessionState.Closing;
                case SessionState.Closed: return LinkSessionState.Closed;
                case SessionState.Lost: return LinkSessionState.Lost;
                case SessionState.Parked: return LinkSessionState.Parked;
                default: throw new ProtocolException("A session state without a wire number.");
            }
        }
    }
}
#endif
