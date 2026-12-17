using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace GameNet.Security
{
    /// <summary>What <see cref="SelfTest.Run"/> found.</summary>
    public sealed class SelfTestResult
    {
        public readonly List<string> Passed = new List<string>();
        public readonly List<string> Failures = new List<string>();
        /// <summary>One X25519 scalar multiplication (a secure hello costs three), in milliseconds on THIS runtime (0 when not measured).</summary>
        public double X25519Ms;
        /// <summary>One PBKDF2-HMAC-SHA256 run of 80,000 iterations on this runtime (0 when not measured).</summary>
        public double Pbkdf2Ms80000;
        /// <summary>A complete secure handshake, both sides, in milliseconds.</summary>
        public double HandshakeMs;

        public bool Ok => Failures.Count == 0;

        /// <summary>What one password hash of <paramref name="iterations"/> will cost here, extrapolated from the measured run (0 when not measured).</summary>
        public double EstimatePasswordHashMs(int iterations) => Pbkdf2Ms80000 * iterations / 80000.0;

        public string Summary()
        {
            var sb = new StringBuilder();
            sb.Append(Ok ? "Security self-test passed (" + Passed.Count + " checks)" : "Security self-test FAILED");
            if (X25519Ms > 0)
                sb.Append("; X25519 " + X25519Ms.ToString("0.00") + " ms");
            if (Pbkdf2Ms80000 > 0)
                sb.Append("; PBKDF2 x80000 " + Pbkdf2Ms80000.ToString("0") + " ms");
            if (HandshakeMs > 0)
                sb.Append("; handshake " + HandshakeMs.ToString("0.0") + " ms");
            foreach (string f in Failures)
                sb.Append("\n  FAILED: " + f);
            return sb.ToString();
        }
    }

    /// <summary>
    /// Proves that the cryptography this runtime provides computes the RIGHT answers, using published test vectors that were also checked with OpenSSL: SHA-256, HMAC-SHA256 (RFC 4231), HKDF (RFC 5869),
    /// PBKDF2-HMAC-SHA256 (RFC 7914), AES-256-CBC (NIST SP 800-38A) and X25519 (RFC 7748) - plus one complete secure handshake and message exchange.
    /// <para>Everything in this package that protects a password rests on these primitives, and a managed runtime that is stripped, ported or simply different (Mono, IL2CPP, a console) could in theory get one wrong
    /// or be missing it. A server runs this before it opens its gateway and a client before it shows the login screen: a build that fails does not log in at all ("fail closed") and says which check failed.
    /// With <c>measure</c> it also times the expensive operations on THIS runtime, so password hashing and handshake budgets come from a measurement and not a guess.</para>
    /// </summary>
    public static class SelfTest
    {
        public static SelfTestResult Run(bool measure = true)
        {
            var r = new SelfTestResult();
            Check(r, "SHA-256", () => Hex(Sha256(Encoding.ASCII.GetBytes("abc"))) == "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad");
            Check(r, "HMAC-SHA256 (RFC 4231)", () => Hex(Hkdf.Hmac(Encoding.ASCII.GetBytes("Jefe"), Encoding.ASCII.GetBytes("what do ya want for nothing?"))) == "5bdcc146bf60754e6a042426089575c75a003f089d2739839dec58b964ec3843");
            Check(r, "HKDF-SHA256 (RFC 5869)", () =>
            {
                var ikm = Fill(0x0b, 22);
                var salt = Range(0x00, 13);
                var info = Range(0xf0, 10);
                return Hex(Hkdf.Derive(salt, ikm, info, 42)) == "3cb25f25faacd57a90434f64d0362f2a2d2d0a90cf1a5a4c5db02d56ecc4c5bf34007208d5b887185865";
            });
            Check(r, "PBKDF2-HMAC-SHA256 (RFC 7914, 1 iteration)", () => Hex(Pbkdf2("passwd", "salt", 1, 64)) == "55ac046e56e3089fec1691c22544b605f94185216dde0465e68b9d57c20dacbc49ca9cccf179b645991664b39d77ef317c71b845b1e30bd509112041d3a19783");
            Check(r, "AES-256-CBC (NIST SP 800-38A)", () =>
            {
                byte[] key = FromHex("603deb1015ca71be2b73aef0857d77811f352c073b6108d72d9810a30914dff4");
                byte[] iv = FromHex("000102030405060708090a0b0c0d0e0f");
                byte[] plain = FromHex("6bc1bee22e409f96e93d7e117393172a");
                using (Aes aes = Aes.Create())
                {
                    aes.Mode = CipherMode.CBC;
                    aes.Padding = PaddingMode.None;
                    aes.Key = key;
                    aes.IV = iv;
                    using (ICryptoTransform enc = aes.CreateEncryptor())
                    {
                        byte[] ct = enc.TransformFinalBlock(plain, 0, plain.Length);
                        if (Hex(ct) != "f58c4c04d6e5f1ba779eabfb5f7bfbd6")
                            return false;
                    }
                    using (ICryptoTransform dec = aes.CreateDecryptor())
                    {
                        byte[] back = dec.TransformFinalBlock(FromHex("f58c4c04d6e5f1ba779eabfb5f7bfbd6"), 0, 16);
                        return Hex(back) == Hex(plain);
                    }
                }
            });
            Check(r, "X25519 (RFC 7748, scalar multiplication)", () => Hex(Curve25519.ScalarMult(FromHex("a546e36bf0527c9d3b16154b82465edd62144c0ac1fc5a18506a2244ba449ac4"), FromHex("e6db6867583030db3594c1a424b15f7c726624ec26b3353b10a903a6d0ab1c4c")))
                                                  == "c3da55379de9c6908e94ea4df28d084f32eccf03491c71f754b4075577a28552");
            Check(r, "X25519 (RFC 7748, key agreement)", () =>
            {
                byte[] a = FromHex("77076d0a7318a57d3c16c17251b26645df4c2f87ebc0992ab177fba51db92c2a");
                byte[] b = FromHex("5dab087e624a8a4b79e17f8b83800ee66f3bb1292618b6fd1c2f8b27ff88e0eb");
                byte[] pa = Curve25519.ScalarMultBase(a);
                byte[] pb = Curve25519.ScalarMultBase(b);
                if (Hex(pa) != "8520f0098930a754748b7ddcb43ef75a0dbf3a0d26381af4eba4a98eaa9b4e6a" || Hex(pb) != "de9edb7d7b7dc1b4d35b61c2ece435373f8343c85b78674dadfc7e146f882b4f")
                    return false;
                return Curve25519.TryAgree(a, pb, out byte[] k1) && Curve25519.TryAgree(b, pa, out byte[] k2) && Hex(k1) == "4a5d9d5ba4ce2de1728e3bf480350f25e07e21c947d19e3376f09b3c1e161742" && Hex(k2) == Hex(k1);
            });
            Check(r, "random numbers", () =>
            {
                byte[] x = SystemRandom.Bytes(32);
                byte[] y = SystemRandom.Bytes(32);
                return Hex(x) != Hex(y) && Hex(x) != new string('0', 64) && Hex(y) != new string('0', 64);
            });
            Check(r, "constant-time comparison", () => ConstantTime.AreEqual(new byte[] { 1, 2, 3 }, new byte[] { 1, 2, 3 }) && !ConstantTime.AreEqual(new byte[] { 1, 2, 3 }, new byte[] { 1, 2, 4 }) && !ConstantTime.AreEqual(new byte[] { 1, 2, 3 }, new byte[] { 1, 2 }));
            Check(r, "secure channel handshake and messages", () => Handshake(r, measure));

            if (measure)
            {
                try
                {
                    byte[] k = Curve25519.ScalarMultBase(SystemRandom.Bytes(32));
                    byte[] s = SystemRandom.Bytes(32);
                    s[0] &= 248;
                    s[31] &= 127;
                    s[31] |= 64;
                    Curve25519.ScalarMult(s, k); // warm up
                    var sw = Stopwatch.StartNew();
                    const int n = 8;
                    for (int i = 0; i < n; i++)
                        Curve25519.ScalarMult(s, k);
                    r.X25519Ms = sw.Elapsed.TotalMilliseconds / n;
                    sw.Restart();
                    Check(r, "PBKDF2-HMAC-SHA256 (RFC 7914, 80000 iterations)", () => Hex(Pbkdf2("Password", "NaCl", 80000, 64)) == "4ddcd8f60b98be21830cee5ef22701f9641a4418d04c0414aeff08876b34ab56a1d425a1225833549adb841b51c9b3176a272bdebba1d078478f62b397f33c8d");
                    r.Pbkdf2Ms80000 = sw.Elapsed.TotalMilliseconds;
                }
                catch (Exception e)
                {
                    r.Failures.Add("timing: " + e.GetType().Name + " " + e.Message);
                }
            }
            return r;
        }

        private static bool Handshake(SelfTestResult r, bool measure)
        {
            KeyPair server = Curve25519.GenerateKeyPair();
            var sw = Stopwatch.StartNew();
            var initiator = new SecureInitiator(server.Public);
            var responder = new SecureResponder(new List<KeyPair> { server });
            byte[] hello = initiator.CreateHello();
            if (!responder.TryAccept(hello, out byte[] reply, out SecureSession serverSide))
                return false;
            if (!initiator.TryFinish(reply, out SecureSession clientSide))
                return false;
            if (measure)
                r.HandshakeMs = sw.Elapsed.TotalMilliseconds;
            byte[] frame = clientSide.Seal(Encoding.UTF8.GetBytes("self-test message"));
            if (!serverSide.TryOpen(frame, null, out byte[] plain) || Encoding.UTF8.GetString(plain) != "self-test message")
                return false;
            byte[] back = serverSide.Seal(Encoding.UTF8.GetBytes("and back"));
            if (!clientSide.TryOpen(back, null, out byte[] plain2) || Encoding.UTF8.GetString(plain2) != "and back")
                return false;
            frame[frame.Length - 1] ^= 1; // a flipped bit must be refused
            return !serverSide.TryOpen(frame, null, out _);
        }

        private static void Check(SelfTestResult r, string name, Func<bool> test)
        {
            try
            {
                if (test())
                    r.Passed.Add(name);
                else
                    r.Failures.Add(name + " gave the wrong answer");
            }
            catch (Exception e)
            {
                r.Failures.Add(name + " threw " + e.GetType().Name + ": " + e.Message);
            }
        }

        private static byte[] Sha256(byte[] data)
        {
            using (SHA256 sha = SHA256.Create())
                return sha.ComputeHash(data);
        }

        private static byte[] Pbkdf2(string password, string salt, int iterations, int length)
        {
            // The same bytes either way. .NET 10 (newer Unity) obsoletes the constructor in favour of the one-shot
            // Rfc2898DeriveBytes.Pbkdf2, which older Unity versions' .NET profile doesn't have.
#if NET6_0_OR_GREATER
            return Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), Encoding.UTF8.GetBytes(salt), iterations, HashAlgorithmName.SHA256, length);
#else
#pragma warning disable SYSLIB0060
            using (var kdf = new Rfc2898DeriveBytes(Encoding.UTF8.GetBytes(password), Encoding.UTF8.GetBytes(salt), iterations, HashAlgorithmName.SHA256))
                return kdf.GetBytes(length);
#pragma warning restore SYSLIB0060
#endif
        }

        private static byte[] Fill(byte value, int count)
        {
            var b = new byte[count];
            for (int i = 0; i < count; i++)
                b[i] = value;
            return b;
        }

        private static byte[] Range(int from, int count)
        {
            var b = new byte[count];
            for (int i = 0; i < count; i++)
                b[i] = (byte)(from + i);
            return b;
        }

        private static string Hex(byte[] b)
        {
            const string digits = "0123456789abcdef";
            var sb = new StringBuilder(b.Length * 2);
            foreach (byte x in b)
                sb.Append(digits[x >> 4]).Append(digits[x & 15]);
            return sb.ToString();
        }

        private static byte[] FromHex(string s)
        {
            var b = new byte[s.Length / 2];
            for (int i = 0; i < b.Length; i++)
                b[i] = (byte)((Nibble(s[2 * i]) << 4) | Nibble(s[2 * i + 1]));
            return b;
        }

        private static int Nibble(char c) => c >= '0' && c <= '9' ? c - '0' : c - 'a' + 10;
    }
}
