using System;
using System.Security.Cryptography;

namespace GameNet.Security
{
    /// <summary>HKDF (RFC 5869) over HMAC-SHA256, and the HMAC helper the secure channel uses.</summary>
    public static class Hkdf
    {
        public const int HashSize = 32;

        public static byte[] Hmac(byte[] key, params byte[][] parts)
        {
            using (var h = new HMACSHA256(key ?? new byte[0]))
            {
                if (parts == null || parts.Length == 0)
                    return h.ComputeHash(new byte[0]);
                int total = 0;
                foreach (byte[] p in parts)
                    total += p != null ? p.Length : 0;
                var all = new byte[total];
                int at = 0;
                foreach (byte[] p in parts)
                    if (p != null)
                    {
                        Buffer.BlockCopy(p, 0, all, at, p.Length);
                        at += p.Length;
                    }
                return h.ComputeHash(all);
            }
        }

        /// <summary>PRK = HMAC(salt, ikm); an empty salt means a string of zeros.</summary>
        public static byte[] Extract(byte[] salt, byte[] ikm)
        {
            byte[] s = salt != null && salt.Length > 0 ? salt : new byte[HashSize];
            return Hmac(s, ikm ?? new byte[0]);
        }

        /// <summary>The first <paramref name="length"/> bytes of T(1) | T(2) | ... (at most 255 blocks).</summary>
        public static byte[] Expand(byte[] prk, byte[] info, int length)
        {
            if (prk == null || prk.Length < HashSize)
                throw new ArgumentException("The pseudo-random key must be at least 32 bytes.", nameof(prk));
            if (length < 0 || length > 255 * HashSize)
                throw new ArgumentOutOfRangeException(nameof(length));
            var okm = new byte[length];
            byte[] previous = new byte[0];
            int offset = 0;
            byte counter = 1;
            while (offset < length)
            {
                previous = Hmac(prk, previous, info ?? new byte[0], new[] { counter });
                int n = Math.Min(HashSize, length - offset);
                Buffer.BlockCopy(previous, 0, okm, offset, n);
                offset += n;
                counter++;
            }
            return okm;
        }

        public static byte[] Derive(byte[] salt, byte[] ikm, byte[] info, int length) => Expand(Extract(salt, ikm), info, length);
    }
}
