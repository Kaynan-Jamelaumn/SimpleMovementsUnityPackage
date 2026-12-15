using System;
using System.Text;
using GameNet.Security;

namespace GameNet.Hub
{
    /// <summary>
    /// The opaque per-node stand-in for an account id (spec O1): <c>pseudonym(nodeId, accountId) = first 16 bytes of HMAC-SHA256(hubPseudonymKey, "SMHUB1|pseud|" || LP(nodeId) || LP(accountId))</c>, as lower-case hex. A node only ever sees ITS pseudonyms: it
    /// cannot invert one (the key is the hub's) and cannot link its pseudonym for an account to another node's. The same account has the same pseudonym on one node for ever (the key is stable across hub restarts); conversion between nodes happens only inside the hub.
    /// </summary>
    public sealed class PseudonymService
    {
        public const int KeySize = 32;
        private static readonly byte[] Label = Encoding.ASCII.GetBytes("SMHUB1|pseud|");

        private readonly byte[] key;

        public PseudonymService(byte[] key)
        {
            if (key == null || key.Length != KeySize)
                throw new ArgumentException("A pseudonym key is 32 bytes.", nameof(key));
            this.key = (byte[])key.Clone();
        }

        /// <summary>A service with a fresh random key (tests, and a hub that has no key file yet: pseudonyms then change at every restart).</summary>
        public static PseudonymService CreateRandom() => new PseudonymService(SystemRandom.Bytes(KeySize));

        /// <summary>The pseudonym of <paramref name="accountId"/> on <paramref name="nodeId"/> (32 hex digits).</summary>
        public string For(string nodeId, string accountId)
        {
            if (string.IsNullOrEmpty(nodeId) || string.IsNullOrEmpty(accountId))
                throw new ArgumentException("A pseudonym needs a node id and an account id.");
            byte[] mac = Hkdf.Hmac(key, Label, Lp(nodeId), Lp(accountId));
            return Hex.Encode(mac, 0, 16);
        }

        /// <summary>Never shows the key.</summary>
        public override string ToString() => "PseudonymService(key redacted)";

        private static byte[] Lp(string text)
        {
            byte[] utf8 = Encoding.UTF8.GetBytes(text);
            if (utf8.Length > ushort.MaxValue)
                throw new ArgumentException("An identifier is too long.");
            var b = new byte[2 + utf8.Length];
            b[0] = (byte)(utf8.Length >> 8);
            b[1] = (byte)utf8.Length;
            Buffer.BlockCopy(utf8, 0, b, 2, utf8.Length);
            return b;
        }
    }
}
