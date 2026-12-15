using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace GameNet.Security
{
    /// <summary>
    /// How keys are written as text. The TYPE is part of the text, so a private key can never be mistaken for a public one: <c>smprv1:</c> + base64 is a PRIVATE key (it belongs
    /// to a server and nowhere else), <c>smpub1:</c> + base64 is a PUBLIC key (what clients pin, what a settings asset may hold). Loaders refuse the wrong kind with a clear message,
    /// and <see cref="ContainsPrivateKey"/> lets a build step fail if a private key ever lands in an asset.
    /// </summary>
    public static class KeyText
    {
        public const string PrivatePrefix = "smprv1:";
        public const string PublicPrefix = "smpub1:";

        public static string Private(byte[] key) => PrivatePrefix + Convert.ToBase64String(key);

        public static string Public(byte[] key) => PublicPrefix + Convert.ToBase64String(key);

        public static bool TryParsePrivate(string text, out byte[] key, out string error)
        {
            key = null;
            error = "";
            string t = (text ?? "").Trim();
            if (t.StartsWith(PublicPrefix, StringComparison.Ordinal))
            {
                error = "That is a PUBLIC key (" + PublicPrefix + "...); a server needs its PRIVATE key (" + PrivatePrefix + "...).";
                return false;
            }
            if (!t.StartsWith(PrivatePrefix, StringComparison.Ordinal))
            {
                error = "A private key starts with " + PrivatePrefix + " (make one with the server key tool).";
                return false;
            }
            return TryBase64(t.Substring(PrivatePrefix.Length), out key, out error);
        }

        public static bool TryParsePublic(string text, out byte[] key, out string error)
        {
            key = null;
            error = "";
            string t = (text ?? "").Trim();
            if (t.StartsWith(PrivatePrefix, StringComparison.Ordinal))
            {
                error = "That is a PRIVATE key. Never put it in a game build, an asset or a repository: use the server's public key (" + PublicPrefix + "...).";
                return false;
            }
            if (!t.StartsWith(PublicPrefix, StringComparison.Ordinal))
            {
                error = "A public key starts with " + PublicPrefix + ".";
                return false;
            }
            return TryBase64(t.Substring(PublicPrefix.Length), out key, out error);
        }

        private static bool TryBase64(string text, out byte[] key, out string error)
        {
            key = null;
            error = "";
            try
            {
                byte[] b = Convert.FromBase64String(text.Trim());
                if (b.Length != Curve25519.KeySize)
                {
                    error = "A key is 32 bytes.";
                    return false;
                }
                key = b;
                return true;
            }
            catch (FormatException)
            {
                error = "The key is not valid base64.";
                return false;
            }
        }

        /// <summary>True when the text holds anything that looks like a private key: for a build step that must refuse to ship one.</summary>
        public static bool ContainsPrivateKey(string text)
        {
            if (string.IsNullOrEmpty(text))
                return false;
            int at = text.IndexOf(PrivatePrefix, StringComparison.Ordinal);
            while (at >= 0)
            {
                int start = at + PrivatePrefix.Length;
                int n = 0;
                while (start + n < text.Length && (char.IsLetterOrDigit(text[start + n]) || text[start + n] == '+' || text[start + n] == '/' || text[start + n] == '='))
                    n++;
                if (n >= 43)
                    return true;
                at = text.IndexOf(PrivatePrefix, at + 1, StringComparison.Ordinal);
            }
            return false;
        }
    }

    /// <summary>Human-checkable fingerprints of public keys (SHA-256, first 16 bytes, groups of four hex digits): what a player or an operator compares.</summary>
    public static class Fingerprints
    {
        public static string Of(byte[] publicKey)
        {
            if (publicKey == null)
                return "";
            byte[] hash;
            using (SHA256 sha = SHA256.Create())
                hash = sha.ComputeHash(publicKey);
            string hex = Hex.Encode(hash, 0, 16).ToUpperInvariant();
            var sb = new StringBuilder(39);
            for (int i = 0; i < hex.Length; i += 4)
            {
                if (i > 0)
                    sb.Append('-');
                sb.Append(hex, i, 4);
            }
            return sb.ToString();
        }
    }

    /// <summary>
    /// A server's long-lived identity: the X25519 key pair whose PUBLIC half clients pin. <see cref="Current"/> is the key new clients should
    /// pin; <see cref="Accepted"/> also holds retired keys, so a key can be replaced without locking out clients that still pin the old one.
    /// The private key comes from the environment (<c>SM_SERVER_KEY</c>, base64) or a file the operator controls: never from an asset that is built into the game.
    /// </summary>
    public sealed class ServerIdentity
    {
        public const string DefaultEnvironmentName = "SM_SERVER_KEY";

        // the loaders refuse anything that is not a typed private key (smprv1:...)

        private readonly List<KeyPair> accepted = new List<KeyPair>();

        public KeyPair Current => accepted[0];
        public IReadOnlyList<KeyPair> Accepted => accepted;
        /// <summary>The key clients pin, as text (<c>smpub1:...</c>).</summary>
        public string PublicKeyText => KeyText.Public(Current.Public);
        public string PublicKeyBase64 => Convert.ToBase64String(Current.Public);
        public string Fingerprint => Fingerprints.Of(Current.Public);

        private ServerIdentity()
        {
        }

        public static ServerIdentity Generate(IRandomSource rng = null)
        {
            var id = new ServerIdentity();
            id.accepted.Add(Curve25519.GenerateKeyPair(rng));
            return id;
        }

        /// <summary>The identity of a typed private key (<c>smprv1:...</c>) and retired keys, newest first. Throws <see cref="FormatException"/> with a clear message for anything else (a public key, raw base64).</summary>
        public static ServerIdentity FromText(string currentPrivate, IEnumerable<string> retiredPrivate = null)
        {
            var id = new ServerIdentity();
            id.accepted.Add(Parse(currentPrivate));
            if (retiredPrivate != null)
                foreach (string r in retiredPrivate)
                    if (!string.IsNullOrWhiteSpace(r))
                        id.accepted.Add(Parse(r));
            return id;
        }

        private static KeyPair Parse(string text)
        {
            if (!KeyText.TryParsePrivate(text, out byte[] priv, out string error))
                throw new FormatException(error);
            return KeyPair.FromPrivate(priv);
        }

        /// <summary>The private keys, one per line, newest first (the format <see cref="TryLoad"/> reads from a file).</summary>
        public string ToPrivateText()
        {
            var sb = new StringBuilder();
            foreach (KeyPair k in accepted)
                sb.AppendLine(KeyText.Private(k.Private));
            return sb.ToString();
        }

        /// <summary>
        /// Finds the identity: the environment variable (comma-separated: current, then retired keys), else the file (one key per line), else a new one when
        /// <paramref name="createIfMissing"/> (written to <paramref name="filePath"/> when given: protect that file, it IS the server's identity).
        /// False with <paramref name="problem"/> when there is none or it is malformed (the caller must then refuse to serve: fail closed).
        /// </summary>
        public static bool TryLoad(Func<string, string> getEnvironment, string environmentName, string filePath, bool createIfMissing, out ServerIdentity identity, out string problem, out bool created, bool allowInsecurePermissions = false)
        {
            identity = null;
            problem = "";
            created = false;
            try
            {
                string fromEnvironment = getEnvironment != null ? getEnvironment(string.IsNullOrEmpty(environmentName) ? DefaultEnvironmentName : environmentName) : null;
                if (!string.IsNullOrWhiteSpace(fromEnvironment))
                {
                    string[] parts = fromEnvironment.Split(new[] { ',', ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
                    identity = FromText(parts[0], Slice(parts, 1));
                    return true;
                }
                if (!string.IsNullOrEmpty(filePath) && File.Exists(filePath))
                {
                    // the file IS the server's identity: its permissions are tightened to owner-only (best effort) and, where the runtime can read them, a file that its group or others can still read is REFUSED
                    // (unless the operator said so: a development convenience, or a mount that cannot hold permissions)
                    FilePermissions.TryRestrict(filePath, FilePermissions.OwnerOnlyFile);
                    if (!allowInsecurePermissions && FilePermissions.TryGetMode(filePath, out int fileMode) && (fileMode & 0x3F) != 0)
                    {
                        problem = "The server key file '" + filePath + "' is readable by its group or by others and could not be restricted: make it owner-only (chmod 600).";
                        return false;
                    }
                    string[] lines = File.ReadAllLines(filePath);
                    var keys = new List<string>();
                    foreach (string l in lines)
                        if (!string.IsNullOrWhiteSpace(l) && !l.TrimStart().StartsWith("#", StringComparison.Ordinal))
                            keys.Add(l.Trim());
                    if (keys.Count == 0)
                    {
                        problem = "The server key file '" + filePath + "' has no key.";
                        return false;
                    }
                    identity = FromText(keys[0], Slice(keys.ToArray(), 1));
                    return true;
                }
                if (!createIfMissing)
                {
                    problem = "No server key: set the " + (string.IsNullOrEmpty(environmentName) ? DefaultEnvironmentName : environmentName) + " environment variable"
                              + (string.IsNullOrEmpty(filePath) ? "" : " or put a key in '" + filePath + "'") + ".";
                    return false;
                }
                identity = Generate();
                created = true;
                if (!string.IsNullOrEmpty(filePath))
                {
                    string dir = Path.GetDirectoryName(Path.GetFullPath(filePath));
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    {
                        Directory.CreateDirectory(dir);
                        FilePermissions.TryRestrict(dir, FilePermissions.OwnerOnlyDirectory); // a private folder first, so the key file is never readable by others, not even for a moment
                    }
                    FilePermissions.WriteSecretFile(filePath, "# Simple Movements server identity (private key). Keep this file secret and backed up.\n" + identity.ToPrivateText()); // owner-only from the first byte
                }
                return true;
            }
            catch (Exception e) when (e is FormatException || e is IOException || e is UnauthorizedAccessException)
            {
                identity = null;
                problem = e.Message;
                return false;
            }
        }

        private static IEnumerable<string> Slice(string[] items, int from)
        {
            for (int i = from; i < items.Length; i++)
                yield return items[i];
        }
    }

    /// <summary>Where a client remembers the server keys it trusts (a file, PlayerPrefs, a test's dictionary).</summary>
    public interface IKeyStore
    {
        string Get(string endpoint);
        void Set(string endpoint, string publicKeyBase64);
    }

    /// <summary>A key store in memory (tests, and the default when the game gives none).</summary>
    public sealed class MemoryKeyStore : IKeyStore
    {
        private readonly Dictionary<string, string> items = new Dictionary<string, string>(StringComparer.Ordinal);

        public string Get(string endpoint)
        {
            lock (items)
                return items.TryGetValue(endpoint ?? "", out string v) ? v : null;
        }

        public void Set(string endpoint, string publicKeyBase64)
        {
            lock (items)
                items[endpoint ?? ""] = publicKeyBase64;
        }
    }

    public enum TrustOutcome
    {
        /// <summary>A key to use is known (pinned or remembered): start the handshake.</summary>
        Known,
        /// <summary>No key is known and trust-on-first-use is allowed: ask the server for its key, show the fingerprint, then <see cref="ServerTrust.Learn"/>.</summary>
        NeedsFirstUse,
        /// <summary>No key is known and nothing may be learned: the client has no way to authenticate this server.</summary>
        Untrusted,
    }

    /// <summary>
    /// The client's decision of which server key to believe. A key shipped with the game (<c>pinned</c>) is authoritative. Otherwise, when allowed,
    /// the first key a server shows is remembered (trust on first use: weaker, for development and LANs; show its fingerprint) and a DIFFERENT key later
    /// for the same endpoint is REFUSED, never silently accepted.
    /// </summary>
    public sealed class ServerTrust
    {
        private readonly List<byte[]> pinned = new List<byte[]>();
        private readonly bool trustOnFirstUse;
        private readonly IKeyStore store;

        public ServerTrust(IEnumerable<string> pinnedPublicKeys, bool trustOnFirstUse, IKeyStore store)
        {
            if (pinnedPublicKeys != null)
                foreach (string k in pinnedPublicKeys)
                {
                    if (string.IsNullOrWhiteSpace(k))
                        continue;
                    if (!KeyText.TryParsePublic(k, out byte[] b, out string error))
                        throw new FormatException("A pinned server key is not usable: " + error);
                    pinned.Add(b);
                }
            this.trustOnFirstUse = trustOnFirstUse;
            this.store = store ?? new MemoryKeyStore();
        }

        public bool HasPinnedKeys => pinned.Count > 0;

        /// <summary>The keys to try for an endpoint, best first (pinned keys, then the remembered one).</summary>
        public TrustOutcome Candidates(string endpoint, out List<byte[]> keys)
        {
            keys = new List<byte[]>(pinned);
            string remembered = store.Get(endpoint);
            if (!string.IsNullOrEmpty(remembered) && KeyText.TryParsePublic(remembered, out byte[] b, out _) && !keys.Exists(k => ConstantTime.AreEqual(k, b)))
                keys.Add(b);
            if (keys.Count > 0)
                return TrustOutcome.Known;
            return trustOnFirstUse ? TrustOutcome.NeedsFirstUse : TrustOutcome.Untrusted;
        }

        /// <summary>
        /// The server answered a key query with the keys it accepts (current first). Picks the one to use: a pinned key the server offers, else the remembered key, else (first use,
        /// when allowed) the first key offered, which is then remembered. False when the server offers no key we trust: <paramref name="changed"/> says whether we DO know the
        /// server (a pinned or remembered key exists and was not offered: a changed identity or an impersonator) or we simply may not learn it.
        /// </summary>
        public bool Choose(string endpoint, IReadOnlyList<byte[]> offered, out byte[] chosen, out bool changed, out bool learned)
        {
            chosen = null;
            changed = false;
            learned = false;
            if (offered == null || offered.Count == 0)
                return false;
            foreach (byte[] o in offered)
                if (o == null || o.Length != Curve25519.KeySize)
                    return false;
            if (pinned.Count > 0)
            {
                foreach (byte[] o in offered)
                    if (pinned.Exists(k => ConstantTime.AreEqual(k, o)))
                    {
                        chosen = o;
                        return true;
                    }
                changed = true;
                return false;
            }
            string remembered = store.Get(endpoint);
            if (!string.IsNullOrEmpty(remembered))
            {
                KeyText.TryParsePublic(remembered, out byte[] have, out _);
                if (have != null)
                {
                    foreach (byte[] o in offered)
                        if (ConstantTime.AreEqual(have, o))
                        {
                            chosen = o;
                            return true;
                        }
                    changed = true;
                    return false;
                }
            }
            if (!trustOnFirstUse)
                return false;
            chosen = offered[0];
            store.Set(endpoint, KeyText.Public(chosen));
            learned = true;
            return true;
        }

        /// <summary>
        /// The server answered a key query with <paramref name="offered"/>. True when it may be used (and is remembered); false when a DIFFERENT key is already
        /// pinned or remembered for the endpoint (<paramref name="changed"/>: a possible man in the middle) or first use is not allowed.
        /// </summary>
        public bool Learn(string endpoint, byte[] offered, out bool changed)
        {
            changed = false;
            if (offered == null || offered.Length != Curve25519.KeySize)
                return false;
            if (pinned.Count > 0)
            {
                changed = !pinned.Exists(k => ConstantTime.AreEqual(k, offered));
                return !changed;
            }
            string remembered = store.Get(endpoint);
            if (!string.IsNullOrEmpty(remembered))
            {
                KeyText.TryParsePublic(remembered, out byte[] have, out _);
                if (have != null && ConstantTime.AreEqual(have, offered))
                    return true;
                changed = true;
                return false;
            }
            if (!trustOnFirstUse)
                return false;
            store.Set(endpoint, KeyText.Public(offered));
            return true;
        }
    }
}
