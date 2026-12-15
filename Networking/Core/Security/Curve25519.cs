using System;

namespace GameNet.Security
{
    /// <summary>An X25519 key pair (32-byte private scalar, 32-byte public u-coordinate).</summary>
    public sealed class KeyPair
    {
        public readonly byte[] Private;
        public readonly byte[] Public;

        public KeyPair(byte[] privateKey, byte[] publicKey)
        {
            if (privateKey == null || privateKey.Length != Curve25519.KeySize)
                throw new ArgumentException("A private key is 32 bytes.", nameof(privateKey));
            if (publicKey == null || publicKey.Length != Curve25519.KeySize)
                throw new ArgumentException("A public key is 32 bytes.", nameof(publicKey));
            Private = privateKey;
            Public = publicKey;
        }

        /// <summary>The key pair of a private scalar (its public key is computed).</summary>
        public static KeyPair FromPrivate(byte[] privateKey)
        {
            if (privateKey == null || privateKey.Length != Curve25519.KeySize)
                throw new ArgumentException("A private key is 32 bytes.", nameof(privateKey));
            var copy = (byte[])privateKey.Clone();
            return new KeyPair(copy, Curve25519.ScalarMultBase(copy));
        }

        /// <summary>Overwrites the private key (best effort; the runtime may have copied it).</summary>
        public void Wipe() => Array.Clear(Private, 0, Private.Length);
    }

    /// <summary>
    /// X25519 (RFC 7748) in managed code: a port of the TweetNaCl field arithmetic (sixteen 16-bit limbs held in <c>long</c>s). It is managed on
    /// purpose: Unity's platforms differ in which elliptic-curve classes they offer, and this one behaves the same everywhere.
    /// <para>Timing: no branch and no array index depends on a secret value (the ladder swaps with masks, the inversion has a fixed exponent), and the
    /// arithmetic is plain 64-bit multiply/add. Managed code gives no formal constant-time guarantee, so the long-lived server key is only ever used
    /// in a Diffie-Hellman with a peer-supplied point once per handshake, behind rate limits (see the design notes), and the shared secret is never
    /// compared with anything.</para>
    /// <para>Checked against the RFC 7748 vectors and against OpenSSL (through Python's cryptography package) in the tests.</para>
    /// </summary>
    public static class Curve25519
    {
        public const int KeySize = 32;

        private static readonly long[] C121665 = { 0xDB41, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 };

        // ------------------------------------------------------------------ public API
        /// <summary>Scalar multiplication <c>scalar * point</c> (the scalar is clamped as RFC 7748 says). The result may be all zeros for low-order points: use <see cref="TryAgree"/> for key agreement.</summary>
        public static byte[] ScalarMult(byte[] scalar, byte[] point)
        {
            if (scalar == null || scalar.Length != KeySize)
                throw new ArgumentException("A scalar is 32 bytes.", nameof(scalar));
            if (point == null || point.Length != KeySize)
                throw new ArgumentException("A point is 32 bytes.", nameof(point));

            var z = new byte[32];
            for (int i = 0; i < 31; i++)
                z[i] = scalar[i];
            z[31] = (byte)((scalar[31] & 127) | 64);
            z[0] &= 248;

            var x = new long[16];
            Unpack(x, point);
            var a = new long[16];
            var b = new long[16];
            var c = new long[16];
            var d = new long[16];
            var e = new long[16];
            var f = new long[16];
            for (int i = 0; i < 16; i++)
                b[i] = x[i];
            a[0] = 1;
            d[0] = 1;

            for (int i = 254; i >= 0; --i)
            {
                long r = (z[i >> 3] >> (i & 7)) & 1;
                Sel(a, b, r);
                Sel(c, d, r);
                Add(e, a, c);
                Sub(a, a, c);
                Add(c, b, d);
                Sub(b, b, d);
                Sqr(d, e);
                Sqr(f, a);
                Mul(a, c, a);
                Mul(c, b, e);
                Add(e, a, c);
                Sub(a, a, c);
                Sqr(b, a);
                Sub(c, d, f);
                Mul(a, c, C121665);
                Add(a, a, d);
                Mul(c, c, a);
                Mul(a, d, f);
                Mul(d, b, x);
                Sqr(b, e);
                Sel(a, b, r);
                Sel(c, d, r);
            }
            Invert(c, c);
            Mul(a, a, c);
            var q = new byte[32];
            Pack(q, a);

            Array.Clear(z, 0, z.Length);
            return q;
        }

        /// <summary><c>scalar * 9</c>: the public key of a private scalar.</summary>
        public static byte[] ScalarMultBase(byte[] scalar)
        {
            var nine = new byte[32];
            nine[0] = 9;
            return ScalarMult(scalar, nine);
        }

        /// <summary>A fresh key pair from <paramref name="rng"/> (the system generator by default).</summary>
        public static KeyPair GenerateKeyPair(IRandomSource rng = null)
        {
            var priv = new byte[KeySize];
            (rng ?? SystemRandom.Instance).GetBytes(priv);
            return new KeyPair(priv, ScalarMultBase(priv));
        }

        /// <summary>
        /// Diffie-Hellman: the shared secret of <paramref name="privateKey"/> and <paramref name="peerPublic"/>. False (and no secret) when either key
        /// has the wrong length or the result is all zeros (a low-order point: the peer would know the "secret" without knowing any key).
        /// </summary>
        public static bool TryAgree(byte[] privateKey, byte[] peerPublic, out byte[] shared)
        {
            shared = null;
            if (privateKey == null || privateKey.Length != KeySize || peerPublic == null || peerPublic.Length != KeySize)
                return false;
            byte[] result = ScalarMult(privateKey, peerPublic);
            int acc = 0;
            for (int i = 0; i < result.Length; i++)
                acc |= result[i];
            if (acc == 0)
                return false;
            shared = result;
            return true;
        }

        // ------------------------------------------------------------------ field arithmetic modulo 2^255 - 19
        private static void Car(long[] o)
        {
            for (int i = 0; i < 16; i++)
            {
                o[i] += 1L << 16;
                long c = o[i] >> 16;
                int next = i < 15 ? i + 1 : 0;
                o[next] += c - 1 + (i == 15 ? 37 * (c - 1) : 0);
                o[i] -= c << 16;
            }
        }

        /// <summary>Swaps p and q when b is 1, leaves them when b is 0 (a mask, no branch).</summary>
        private static void Sel(long[] p, long[] q, long b)
        {
            long c = ~(b - 1);
            for (int i = 0; i < 16; i++)
            {
                long t = c & (p[i] ^ q[i]);
                p[i] ^= t;
                q[i] ^= t;
            }
        }

        private static void Pack(byte[] o, long[] n)
        {
            var m = new long[16];
            var t = new long[16];
            for (int i = 0; i < 16; i++)
                t[i] = n[i];
            Car(t);
            Car(t);
            Car(t);
            for (int j = 0; j < 2; j++)
            {
                m[0] = t[0] - 0xffed;
                for (int i = 1; i < 15; i++)
                {
                    m[i] = t[i] - 0xffff - ((m[i - 1] >> 16) & 1);
                    m[i - 1] &= 0xffff;
                }
                m[15] = t[15] - 0x7fff - ((m[14] >> 16) & 1);
                long b = (m[15] >> 16) & 1;
                m[14] &= 0xffff;
                Sel(t, m, 1 - b);
            }
            for (int i = 0; i < 16; i++)
            {
                o[2 * i] = (byte)(t[i] & 0xff);
                o[2 * i + 1] = (byte)(t[i] >> 8);
            }
        }

        private static void Unpack(long[] o, byte[] n)
        {
            for (int i = 0; i < 16; i++)
                o[i] = n[2 * i] + ((long)n[2 * i + 1] << 8);
            o[15] &= 0x7fff; // the top bit of a u-coordinate is ignored (RFC 7748)
        }

        private static void Add(long[] o, long[] a, long[] b)
        {
            for (int i = 0; i < 16; i++)
                o[i] = a[i] + b[i];
        }

        private static void Sub(long[] o, long[] a, long[] b)
        {
            for (int i = 0; i < 16; i++)
                o[i] = a[i] - b[i];
        }

        [ThreadStatic]
        private static long[] scratch;

        private static void Mul(long[] o, long[] a, long[] b)
        {
            // one 31-limb work area per thread (allocating it here made a scalar multiplication produce ~800 KiB of garbage, which a non-generational GC dislikes)
            long[] t = scratch ?? (scratch = new long[31]);
            Array.Clear(t, 0, 31);
            for (int i = 0; i < 16; i++)
                for (int j = 0; j < 16; j++)
                    t[i + j] += a[i] * b[j];
            for (int i = 0; i < 15; i++)
                t[i] += 38 * t[i + 16];
            for (int i = 0; i < 16; i++)
                o[i] = t[i];
            Car(o);
            Car(o);
        }

        private static void Sqr(long[] o, long[] a) => Mul(o, a, a);

        private static void Invert(long[] o, long[] input)
        {
            var c = new long[16];
            for (int i = 0; i < 16; i++)
                c[i] = input[i];
            for (int a = 253; a >= 0; a--)
            {
                Sqr(c, c);
                if (a != 2 && a != 4)
                    Mul(c, c, input);
            }
            for (int i = 0; i < 16; i++)
                o[i] = c[i];
        }
    }
}
