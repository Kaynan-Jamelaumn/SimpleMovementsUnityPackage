#if SM_CLUSTER
using System;

namespace GameNet.Cluster
{
    /// <summary>Why a <see cref="FrameAssembler"/> refused the stream. Both are fatal: the link is closed.</summary>
    public enum FrameError
    {
        None = 0,
        /// <summary>A frame that promises zero bytes (every record is at least a type byte).</summary>
        Empty,
        /// <summary>A frame longer than the cap of the link's current state: refused on its HEADER, before a byte of body is allocated or read.</summary>
        TooLarge,
    }

    /// <summary>The wire framing of the secure TCP link: <c>u32 length (big endian) | body</c>.</summary>
    public static class Framing
    {
        public const int HeaderSize = 4;

        /// <summary><c>length | body</c> as one array (so a frame is written with one call).</summary>
        public static byte[] Wrap(byte[] body)
        {
            if (body == null)
                throw new ArgumentNullException(nameof(body));
            var wire = new byte[HeaderSize + body.Length];
            WriteLength(wire, 0, body.Length);
            Buffer.BlockCopy(body, 0, wire, HeaderSize, body.Length);
            return wire;
        }

        public static void WriteLength(byte[] destination, int offset, int length)
        {
            destination[offset] = (byte)(length >> 24);
            destination[offset + 1] = (byte)(length >> 16);
            destination[offset + 2] = (byte)(length >> 8);
            destination[offset + 3] = (byte)length;
        }
    }

    /// <summary>
    /// Cuts a byte stream into frames, incrementally: feed it whatever slices the network delivered (one byte, a half header, three frames and a fragment) and it yields whole frame bodies. Pure (no sockets), single-threaded.
    /// <para><b>The cap is a property of the link's STATE</b> (<see cref="MaxBody"/>: 256 bytes while awaiting the hello, 1 KiB while awaiting the NodeHello, one sealed record once authenticated) and it is checked on the
    /// 4 byte HEADER: a frame that claims more is a fatal <see cref="FrameError.TooLarge"/> before anything is allocated, so an attacker cannot make the hub allocate by lying about a length. The owner changes
    /// <see cref="MaxBody"/> between frames as the state advances (a frame that is already under way keeps the length that was accepted for it).</para>
    /// </summary>
    public sealed class FrameAssembler
    {
        private readonly byte[] header = new byte[Framing.HeaderSize];
        private int headerFill;
        private byte[] body;
        private int bodyFill;
        private int maxBody;
        private long bytesAllocated;

        public FrameAssembler(int maxBody)
        {
            MaxBody = maxBody;
        }

        /// <summary>The largest frame body accepted for the NEXT header.</summary>
        public int MaxBody
        {
            get => maxBody;
            set
            {
                if (value < 1)
                    throw new ArgumentOutOfRangeException(nameof(value));
                maxBody = value;
            }
        }

        /// <summary>Set once the stream broke the rules; the assembler then refuses everything (sticky).</summary>
        public FrameError Error { get; private set; }

        /// <summary>True while part of a frame (header or body) has been consumed and the rest is awaited.</summary>
        public bool InFrame => headerFill > 0 || body != null;

        /// <summary>Bytes of the frame in progress that have been consumed (header and body so far).</summary>
        public int Buffered => body != null ? Framing.HeaderSize + bodyFill : headerFill;

        /// <summary>The total size of every body buffer this assembler ever allocated (a test reads it to prove that a refused header allocated nothing).</summary>
        public long BytesAllocated => bytesAllocated;

        /// <summary>
        /// Consumes bytes of <c>data[offset..offset+count)</c> until ONE frame is complete, the data runs out, or the stream breaks the rules. Returns how many bytes were consumed; <paramref name="frame"/> is the body of a completed frame, else null.
        /// Call again with the rest (<c>offset + consumed</c>) while <paramref name="frame"/> came back non-null: the owner may change <see cref="MaxBody"/> in between. After an error nothing is consumed any more (check <see cref="Error"/>).
        /// </summary>
        public int Feed(byte[] data, int offset, int count, out byte[] frame)
        {
            frame = null;
            if (data == null)
                throw new ArgumentNullException(nameof(data));
            if (offset < 0 || count < 0 || offset > data.Length - count)
                throw new ArgumentOutOfRangeException(nameof(count));
            if (Error != FrameError.None)
                return 0;
            int consumed = 0;
            while (body == null && consumed < count)
            {
                header[headerFill++] = data[offset + consumed++];
                if (headerFill < Framing.HeaderSize)
                    continue;
                headerFill = 0;
                uint length = ((uint)header[0] << 24) | ((uint)header[1] << 16) | ((uint)header[2] << 8) | header[3];
                if (length == 0)
                {
                    Error = FrameError.Empty;
                    return consumed;
                }
                if (length > (uint)maxBody)
                {
                    Error = FrameError.TooLarge;
                    return consumed;
                }
                body = new byte[length]; // only now: the length has passed the cap of the state
                bodyFill = 0;
                bytesAllocated += length;
            }
            if (body != null)
            {
                int take = Math.Min(body.Length - bodyFill, count - consumed);
                if (take > 0)
                {
                    Buffer.BlockCopy(data, offset + consumed, body, bodyFill, take);
                    bodyFill += take;
                    consumed += take;
                }
                if (bodyFill == body.Length)
                {
                    frame = body;
                    body = null;
                    bodyFill = 0;
                }
            }
            return consumed;
        }

        /// <summary>
        /// Convenience for tests and for callers with a fixed cap: feeds ALL of <c>data[offset..offset+count)</c> and appends every completed frame to <paramref name="frames"/>. Returns false (and stops) when the stream broke the rules.
        /// </summary>
        public bool FeedAll(byte[] data, int offset, int count, System.Collections.Generic.List<byte[]> frames)
        {
            int end = offset + count;
            while (offset < end)
            {
                int n = Feed(data, offset, end - offset, out byte[] frame);
                offset += n;
                if (frame != null)
                    frames.Add(frame);
                if (Error != FrameError.None)
                    return false;
                if (n == 0 && frame == null)
                    break;
            }
            return Error == FrameError.None;
        }
    }
}
#endif
