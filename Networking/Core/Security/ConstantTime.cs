using System;

namespace GameNet.Security
{
    /// <summary>
    /// Comparisons whose running time does not depend on WHERE two secrets differ. Use these for MACs, tokens, secrets and password hashes; never
    /// <c>==</c> or <c>SequenceEqual</c>. (Only the LENGTHS are allowed to influence the time: they are not secret.)
    /// </summary>
    public static class ConstantTime
    {
        public static bool AreEqual(byte[] a, byte[] b)
        {
            if (a == null || b == null)
                return false;
            if (a.Length != b.Length)
                return false;
            return AreEqual(a, 0, b, 0, a.Length);
        }

        public static bool AreEqual(byte[] a, int aOffset, byte[] b, int bOffset, int count)
        {
            if (a == null || b == null || count < 0 || aOffset < 0 || bOffset < 0 || aOffset + count > a.Length || bOffset + count > b.Length)
                return false;
            int diff = 0;
            for (int i = 0; i < count; i++)
                diff |= a[aOffset + i] ^ b[bOffset + i];
            return diff == 0;
        }

        /// <summary>Compares two strings (UTF-16 code units) in constant time for equal lengths.</summary>
        public static bool AreEqual(string a, string b)
        {
            if (a == null || b == null)
                return false;
            if (a.Length != b.Length)
                return false;
            int diff = 0;
            for (int i = 0; i < a.Length; i++)
                diff |= a[i] ^ b[i];
            return diff == 0;
        }
    }
}
