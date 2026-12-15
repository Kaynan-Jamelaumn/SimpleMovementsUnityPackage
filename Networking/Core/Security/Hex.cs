using System;
using System.Text;

namespace GameNet.Security
{
    /// <summary>Hexadecimal text without <c>Convert.ToHexString</c> (not available on every Unity runtime).</summary>
    public static class Hex
    {
        private const string Digits = "0123456789abcdef";

        public static string Encode(byte[] data) => data == null ? "" : Encode(data, 0, data.Length);

        public static string Encode(byte[] data, int offset, int count)
        {
            if (data == null)
                return "";
            var sb = new StringBuilder(count * 2);
            for (int i = offset; i < offset + count; i++)
            {
                sb.Append(Digits[data[i] >> 4]);
                sb.Append(Digits[data[i] & 15]);
            }
            return sb.ToString();
        }

        /// <summary>False when <paramref name="text"/> is not an even number of hex digits.</summary>
        public static bool TryDecode(string text, out byte[] data)
        {
            data = null;
            if (text == null || (text.Length & 1) != 0)
                return false;
            var result = new byte[text.Length / 2];
            for (int i = 0; i < result.Length; i++)
            {
                int hi = Value(text[2 * i]), lo = Value(text[2 * i + 1]);
                if (hi < 0 || lo < 0)
                    return false;
                result[i] = (byte)((hi << 4) | lo);
            }
            data = result;
            return true;
        }

        public static byte[] Decode(string text)
        {
            if (!TryDecode(text, out byte[] data))
                throw new FormatException("Not a hexadecimal string.");
            return data;
        }

        private static int Value(char c)
        {
            if (c >= '0' && c <= '9') return c - '0';
            if (c >= 'a' && c <= 'f') return c - 'a' + 10;
            if (c >= 'A' && c <= 'F') return c - 'A' + 10;
            return -1;
        }
    }
}
