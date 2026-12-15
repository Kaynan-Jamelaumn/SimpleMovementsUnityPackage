using System;
using System.Text;

namespace GameNet.Security
{
    /// <summary>A message that does not follow the protocol (too long, truncated, bad text, trailing bytes). Handlers catch it, count a strike and drop the peer; it never escapes as an IndexOutOfRange or an out-of-memory.</summary>
    public sealed class ProtocolException : Exception
    {
        public ProtocolException(string message) : base(message)
        {
        }
    }

    /// <summary>
    /// Builds a binary message. Integers are big endian; text is UTF-8 with a length prefix and a maximum; byte strings have a length prefix and a maximum.
    /// The maximums are checked here too, so a bug on the sending side fails loudly instead of producing a message the other side must refuse.
    /// </summary>
    public sealed class FrameWriter
    {
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        private byte[] buffer;
        private int length;

        public FrameWriter(int capacity = 64)
        {
            buffer = new byte[Math.Max(16, capacity)];
        }

        public int Length => length;

        public byte[] ToArray()
        {
            var result = new byte[length];
            Buffer.BlockCopy(buffer, 0, result, 0, length);
            return result;
        }

        private void Ensure(int more)
        {
            if (length + more <= buffer.Length)
                return;
            long wanted = Math.Max((long)buffer.Length * 2, (long)length + more);
            if (wanted > int.MaxValue / 2)
                throw new ProtocolException("The message is too large.");
            Array.Resize(ref buffer, (int)wanted);
        }

        public FrameWriter U8(byte v)
        {
            Ensure(1);
            buffer[length++] = v;
            return this;
        }

        public FrameWriter Bool(bool v) => U8(v ? (byte)1 : (byte)0);

        public FrameWriter U16(ushort v)
        {
            Ensure(2);
            buffer[length++] = (byte)(v >> 8);
            buffer[length++] = (byte)v;
            return this;
        }

        public FrameWriter U32(uint v)
        {
            Ensure(4);
            for (int i = 3; i >= 0; i--)
                buffer[length++] = (byte)(v >> (8 * i));
            return this;
        }

        public FrameWriter U64(ulong v)
        {
            Ensure(8);
            for (int i = 7; i >= 0; i--)
                buffer[length++] = (byte)(v >> (8 * i));
            return this;
        }

        public FrameWriter I32(int v) => U32(unchecked((uint)v));

        public FrameWriter I64(long v) => U64(unchecked((ulong)v));

        /// <summary>A float as its IEEE bits (what <see cref="FrameReader.F32"/> reads).</summary>
        public FrameWriter F32(float v) => U32(unchecked((uint)BitConverter.SingleToInt32Bits(v)));

        /// <summary>LEB128: 1 byte below 128, up to 10 bytes.</summary>
        public FrameWriter VarUInt(ulong v)
        {
            Ensure(10);
            while (v >= 0x80)
            {
                buffer[length++] = (byte)(v | 0x80);
                v >>= 7;
            }
            buffer[length++] = (byte)v;
            return this;
        }

        public FrameWriter String(string s, int maxChars)
        {
            s = s ?? "";
            if (s.Length > maxChars)
                throw new ProtocolException("Text longer than " + maxChars + " characters.");
            byte[] bytes = Utf8.GetBytes(s);
            VarUInt((ulong)bytes.Length);
            return Raw(bytes);
        }

        public FrameWriter Bytes(byte[] b, int maxLength)
        {
            b = b ?? new byte[0];
            if (b.Length > maxLength)
                throw new ProtocolException("A byte string longer than " + maxLength + ".");
            VarUInt((ulong)b.Length);
            return Raw(b);
        }

        public FrameWriter Raw(byte[] b)
        {
            if (b == null || b.Length == 0)
                return this;
            Ensure(b.Length);
            Buffer.BlockCopy(b, 0, buffer, length, b.Length);
            length += b.Length;
            return this;
        }
    }

    /// <summary>
    /// Reads a binary message. EVERY read is bounded by what is left in the message and by the caller's maximum: a length that promises more than
    /// there is, or more than allowed, throws <see cref="ProtocolException"/> BEFORE anything is allocated (no attacker-sized arrays, no huge strings).
    /// </summary>
    public sealed class FrameReader
    {
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        private readonly byte[] data;
        private readonly int end;
        private int position;

        public FrameReader(byte[] data, int offset = 0, int count = -1)
        {
            if (data == null)
                throw new ProtocolException("No message.");
            if (count < 0)
                count = data.Length - offset;
            if (offset < 0 || offset > data.Length || count > data.Length - offset)
                throw new ProtocolException("Bad message bounds.");
            this.data = data;
            position = offset;
            end = offset + count;
        }

        public int Remaining => end - position;
        public bool AtEnd => position >= end;

        private void Need(int n)
        {
            if (n < 0 || n > end - position)
                throw new ProtocolException("The message is shorter than it says.");
        }

        public byte U8()
        {
            Need(1);
            return data[position++];
        }

        public bool Bool()
        {
            byte b = U8();
            if (b > 1)
                throw new ProtocolException("Not a boolean.");
            return b == 1;
        }

        public ushort U16()
        {
            Need(2);
            int v = (data[position] << 8) | data[position + 1];
            position += 2;
            return (ushort)v;
        }

        public uint U32()
        {
            Need(4);
            uint v = 0;
            for (int i = 0; i < 4; i++)
                v = (v << 8) | data[position++];
            return v;
        }

        public ulong U64()
        {
            Need(8);
            ulong v = 0;
            for (int i = 0; i < 8; i++)
                v = (v << 8) | data[position++];
            return v;
        }

        public int I32() => unchecked((int)U32());

        public long I64() => unchecked((long)U64());

        public float F32() => BitConverter.Int32BitsToSingle(unchecked((int)U32()));

        public ulong VarUInt()
        {
            ulong result = 0;
            for (int shift = 0; shift < 70; shift += 7)
            {
                byte b = U8();
                if (shift == 63 && b > 1)
                    throw new ProtocolException("A number that does not fit 64 bits.");
                result |= (ulong)(b & 0x7f) << shift;
                if ((b & 0x80) == 0)
                {
                    // ONE spelling per number: the writer never ends a multi-byte number with a zero group (0x85 0x00 is an over-long 5), so a
                    // reader that accepted it would give one message many byte forms and any comparison, dedupe or signature over bytes would be unsound.
                    if (b == 0 && shift > 0)
                        throw new ProtocolException("A number that is not in its shortest form.");
                    return result;
                }
            }
            throw new ProtocolException("A number that never ends.");
        }

        /// <summary>A length or count, at most <paramref name="max"/> and at most what the message can still hold at <paramref name="minBytesPerItem"/> each.</summary>
        public int Count(int max, int minBytesPerItem = 1)
        {
            ulong v = VarUInt();
            if (v > (ulong)max)
                throw new ProtocolException("A count above the limit of " + max + ".");
            if (minBytesPerItem > 0 && (long)v * minBytesPerItem > Remaining)
                throw new ProtocolException("A count the message cannot hold.");
            return (int)v;
        }

        public string String(int maxChars)
        {
            ulong n = VarUInt();
            if (n > (ulong)maxChars * 3UL || n > (ulong)Remaining)
                throw new ProtocolException("Text longer than allowed.");
            string s;
            try
            {
                s = Utf8.GetString(data, position, (int)n);
            }
            catch (ArgumentException)
            {
                throw new ProtocolException("Text that is not valid UTF-8.");
            }
            position += (int)n;
            if (s.Length > maxChars)
                throw new ProtocolException("Text longer than " + maxChars + " characters.");
            return s;
        }

        public byte[] Bytes(int maxLength)
        {
            ulong n = VarUInt();
            if (n > (ulong)maxLength || n > (ulong)Remaining)
                throw new ProtocolException("A byte string longer than allowed.");
            var b = new byte[(int)n];
            Buffer.BlockCopy(data, position, b, 0, b.Length);
            position += b.Length;
            return b;
        }

        /// <summary>Exactly <paramref name="n"/> bytes.</summary>
        public byte[] Fixed(int n)
        {
            Need(n);
            var b = new byte[n];
            Buffer.BlockCopy(data, position, b, 0, n);
            position += n;
            return b;
        }

        /// <summary>The rest of the message.</summary>
        public byte[] Rest() => Fixed(Remaining);

        /// <summary>Throws when bytes are left over (a message must be consumed exactly).</summary>
        public void ExpectEnd()
        {
            if (position != end)
                throw new ProtocolException("Unexpected bytes at the end of the message.");
        }
    }
}
