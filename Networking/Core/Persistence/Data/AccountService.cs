using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using GameNet.Diagnostics;
using GameNet.Security;

namespace GameNet.Persistence
{
    /// <summary>Where the password PEPPER comes from: a secret that lives outside the database (an environment variable on the server), so a stolen database alone cannot be attacked offline.</summary>
    public interface IPepperProvider
    {
        /// <summary>A pepper is configured (new hashes use it).</summary>
        bool HasPepper { get; }
        /// <summary>The id stored with hashes made with the current pepper ("" when none).</summary>
        string CurrentId { get; }
        /// <summary>The pepper with this id (current or retired), or null.</summary>
        byte[] Get(string id);
    }

    /// <summary>No pepper (the weaker, Stage 1 scheme). Servers that face players should not run like this: see <see cref="AccountPolicy.RequirePepper"/>.</summary>
    public sealed class NoPepper : IPepperProvider
    {
        public static readonly NoPepper Instance = new NoPepper();
        public bool HasPepper => false;
        public string CurrentId => "";
        public byte[] Get(string id) => null;
    }

    /// <summary>One or more peppers, newest first. The id of a pepper is derived from it (the first four bytes of a hash), so it names the pepper without revealing it.</summary>
    public sealed class StaticPepper : IPepperProvider
    {
        private readonly List<byte[]> peppers = new List<byte[]>();
        private readonly List<string> ids = new List<string>();

        public StaticPepper(IEnumerable<byte[]> peppersNewestFirst)
        {
            foreach (byte[] p in peppersNewestFirst)
            {
                if (p == null || p.Length < 16)
                    throw new ArgumentException("A pepper needs at least 16 bytes (32 recommended).");
                peppers.Add((byte[])p.Clone());
                using (SHA256 sha = SHA256.Create())
                    ids.Add(Hex.Encode(sha.ComputeHash(Combine(Encoding.ASCII.GetBytes("SMPEPPER1"), p)), 0, 4));
            }
            if (peppers.Count == 0)
                throw new ArgumentException("At least one pepper.");
        }

        private static byte[] Combine(byte[] a, byte[] b)
        {
            var r = new byte[a.Length + b.Length];
            Buffer.BlockCopy(a, 0, r, 0, a.Length);
            Buffer.BlockCopy(b, 0, r, a.Length, b.Length);
            return r;
        }

        public bool HasPepper => true;
        public string CurrentId => ids[0];

        public byte[] Get(string id)
        {
            for (int i = 0; i < ids.Count; i++)
                if (ids[i] == id)
                    return peppers[i];
            return null;
        }

        /// <summary>Reads <c>SM_PASSWORD_PEPPER</c> (base64) and the retired <c>SM_PASSWORD_PEPPER_OLD</c> (comma-separated). No variable: <see cref="NoPepper"/>. A malformed one is an error (the caller must refuse to start).</summary>
        public static bool TryFromEnvironment(Func<string, string> getEnvironment, out IPepperProvider provider, out string problem)
        {
            provider = NoPepper.Instance;
            problem = "";
            string current = getEnvironment != null ? getEnvironment("SM_PASSWORD_PEPPER") : null;
            if (string.IsNullOrWhiteSpace(current))
                return true;
            try
            {
                var list = new List<byte[]> { Convert.FromBase64String(current.Trim()) };
                string old = getEnvironment("SM_PASSWORD_PEPPER_OLD");
                if (!string.IsNullOrWhiteSpace(old))
                    foreach (string part in old.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
                        list.Add(Convert.FromBase64String(part.Trim()));
                provider = new StaticPepper(list);
                return true;
            }
            catch (Exception e) when (e is FormatException || e is ArgumentException)
            {
                problem = "SM_PASSWORD_PEPPER is not valid: " + e.Message;
                return false;
            }
        }

        /// <summary>
        /// Reads the pepper from a FILE (one base64 pepper per line, the current one first, then the retired ones; blank lines and lines that start with <c>#</c> are ignored). The file is a secret like the server's identity key: it is
        /// tightened to owner-only (best effort) and, where the runtime can read the mode, a file its group or others can still read is REFUSED (unless <paramref name="allowInsecurePermissions"/>). An environment variable is visible in
        /// <c>/proc/&lt;pid&gt;/environ</c>, in <c>docker inspect</c> and in crash reports and is inherited by every child process: a file is the way to give a server its pepper.
        /// </summary>
        public static bool TryFromFile(string path, out IPepperProvider provider, out string problem, bool allowInsecurePermissions = false)
        {
            provider = NoPepper.Instance;
            problem = "";
            try
            {
                if (string.IsNullOrWhiteSpace(path) || !System.IO.File.Exists(path))
                {
                    problem = "The pepper file '" + path + "' does not exist.";
                    return false;
                }
                FilePermissions.TryRestrict(path, FilePermissions.OwnerOnlyFile);
                if (!allowInsecurePermissions && FilePermissions.TryGetMode(path, out int mode) && (mode & 0x3F) != 0)
                {
                    problem = "The pepper file '" + path + "' is readable by its group or by others and could not be restricted: make it owner-only (chmod 600).";
                    return false;
                }
                var list = new List<byte[]>();
                foreach (string line in System.IO.File.ReadAllLines(path))
                {
                    string t = line.Trim();
                    if (t.Length == 0 || t.StartsWith("#", StringComparison.Ordinal))
                        continue;
                    list.Add(Convert.FromBase64String(t));
                }
                if (list.Count == 0)
                {
                    problem = "The pepper file '" + path + "' holds no pepper.";
                    return false;
                }
                provider = new StaticPepper(list);
                return true;
            }
            catch (Exception e) when (e is FormatException || e is ArgumentException || e is System.IO.IOException || e is UnauthorizedAccessException)
            {
                provider = NoPepper.Instance;
                problem = "The pepper file is not valid: " + e.Message;
                return false;
            }
        }

        /// <summary>
        /// The server's way to find its pepper: <c>SM_PASSWORD_PEPPER_FILE</c> (a file, see <see cref="TryFromFile"/>) when set, else the environment variables of <see cref="TryFromEnvironment"/> (for development). Naming both is a
        /// problem (which one is meant?). Neither: <see cref="NoPepper"/>.
        /// </summary>
        public static bool TryFromEnvironmentOrFile(Func<string, string> getEnvironment, out IPepperProvider provider, out string problem)
        {
            string file = getEnvironment != null ? getEnvironment("SM_PASSWORD_PEPPER_FILE") : null;
            if (string.IsNullOrWhiteSpace(file))
                return TryFromEnvironment(getEnvironment, out provider, out problem);
            if (!string.IsNullOrWhiteSpace(getEnvironment("SM_PASSWORD_PEPPER")))
            {
                provider = NoPepper.Instance;
                problem = "Both SM_PASSWORD_PEPPER and SM_PASSWORD_PEPPER_FILE are set: name one (the file is the safer).";
                return false;
            }
            return TryFromFile(file.Trim(), out provider, out problem, string.Equals(getEnvironment("SM_ALLOW_INSECURE_KEY_FILE"), "1", StringComparison.Ordinal));
        }
    }

    /// <summary>
    /// Password hashing: PBKDF2-HMAC-SHA256 with a random 16-byte salt per password.
    /// <list type="bullet">
    /// <item>v1 (no pepper): <c>pbkdf2-sha256$iterations$salt$hash</c> (base 64).</item>
    /// <item>v2 (with a pepper): the PBKDF2 output is WRAPPED with the pepper, <c>HMAC-SHA256(pepper, "SMPW1|" || derivedKey || salt)</c>, so the stored value cannot be attacked
    /// without the pepper even with the whole database: <c>pbkdf2-sha256-w$iterations$salt$wrapped$pepperId</c>. Because the pepper is applied AFTER the slow function, every
    /// existing v1 hash can be wrapped offline, without anybody's password (<see cref="WrapV1"/>): dormant accounts are protected too, not just the ones that log in again.</item>
    /// </list>
    /// The iteration count (default 600,000, the current OWASP figure for PBKDF2-HMAC-SHA256) and the pepper id are part of the stored text, so both can be raised or
    /// rotated later; a hash with fewer iterations, no pepper or a retired pepper is upgraded the next time its owner logs in (<see cref="NeedsUpgrade"/>).
    /// Hashing is slow by design: run it on a worker thread, behind a <see cref="HashingGate"/>.
    /// </summary>
    public static class PasswordHasher
    {
        public const string Scheme = "pbkdf2-sha256";
        public const string SchemePepper = "pbkdf2-sha256-w";
        public const int DefaultIterations = 600_000;
        public const int MinIterations = 1_000;
        private const int SaltBytes = 16;
        private const int HashBytes = 32;
        private const int MaxLegacyHashBytes = 64;
        private static readonly byte[] WrapLabel = Encoding.ASCII.GetBytes("SMPW1|");

        /// <summary>
        /// The password as it is hashed and compared (CH25): Unicode NFKC, then UTF-8. The same visible password typed as NFC or NFD (a macOS keyboard, some IMEs and Android keyboards) or in full-width Latin is one password. ASCII is
        /// unchanged by NFKC, so every hash of an ASCII password made before this existed still verifies. A runtime without normalisation tables carries on with the text as typed (like <see cref="NameKeys"/>).
        /// </summary>
        public static string Canonical(string password)
        {
            if (string.IsNullOrEmpty(password))
                return password ?? "";
            bool ascii = true;
            foreach (char c in password)
                if (c >= 0x80)
                {
                    ascii = false;
                    break;
                }
            if (ascii)
                return password;
            try
            {
                return password.Normalize(NormalizationForm.FormKC);
            }
            catch (Exception e) when (e is ArgumentException || e is PlatformNotSupportedException)
            {
                return password;
            }
        }

        public static string Hash(string password, int iterations = DefaultIterations, IPepperProvider pepper = null)
        {
            if (password == null) throw new ArgumentNullException(nameof(password));
            iterations = Math.Max(MinIterations, iterations);
            var salt = new byte[SaltBytes];
            using (RandomNumberGenerator rng = RandomNumberGenerator.Create())
                rng.GetBytes(salt);
            byte[] input = Encoding.UTF8.GetBytes(Canonical(password));
            byte[] dk = Derive(input, salt, iterations, HashBytes);
            Array.Clear(input, 0, input.Length);
            bool peppered = pepper != null && pepper.HasPepper;
            string body = iterations + "$" + Convert.ToBase64String(salt) + "$";
            if (!peppered)
                return Scheme + "$" + body + Convert.ToBase64String(dk);
            byte[] wrapped = Wrap(pepper.Get(pepper.CurrentId), dk, salt);
            Array.Clear(dk, 0, dk.Length);
            return SchemePepper + "$" + body + Convert.ToBase64String(wrapped) + "$" + pepper.CurrentId;
        }

        /// <summary>Is <paramref name="password"/> the one <paramref name="stored"/> was made from? (Constant time in the hash.) A v2 hash needs the pepper it was made with.</summary>
        public static bool Verify(string password, string stored, IPepperProvider pepper = null) => Verify(password, stored, pepper, out _);

        /// <summary>
        /// As <see cref="Verify(string, string, IPepperProvider)"/>. <paramref name="legacyForm"/> is true when the password matched only as it was TYPED and not in its canonical form (<see cref="Canonical"/>): the hash was made before passwords were
        /// canonicalised (a non-ASCII password), and the caller should make it again. The fallback costs a second derivation only for a password whose typed form is not already canonical.
        /// </summary>
        public static bool Verify(string password, string stored, IPepperProvider pepper, out bool legacyForm)
        {
            legacyForm = false;
            if (password == null || !TryParse(stored, out int iterations, out byte[] salt, out byte[] expected, out string pepperId))
                return false;
            byte[] key = null;
            if (pepperId != null)
            {
                key = pepper != null ? pepper.Get(pepperId) : null;
                if (key == null)
                {
                    // a pepper this process does not hold (retired without SM_PASSWORD_PEPPER_OLD, a restored backup): the answer is "no", but it costs what any other wrong password costs, so the account cannot be told from
                    // an invented name by how fast the refusal comes
                    byte[] typed = Encoding.UTF8.GetBytes(Canonical(password));
                    Derive(typed, salt, iterations, HashBytes);
                    Array.Clear(typed, 0, typed.Length);
                    return false;
                }
            }
            // A Stage 1 (unpeppered) hash derived as many bytes as it stores and verified by deriving that many again, so a hash of another key length still verifies;
            // everything made since is 32 bytes (a wrapped hash is an HMAC-SHA256 output, always 32). Never derive more than the largest key any version made (the cost grows with it).
            int length = key == null && expected.Length <= MaxLegacyHashBytes ? expected.Length : HashBytes;
            string canonical = Canonical(password);
            if (VerifyOne(canonical, salt, iterations, length, key, expected))
                return true;
            if (!string.Equals(canonical, password, StringComparison.Ordinal) && VerifyOne(password, salt, iterations, length, key, expected))
            {
                legacyForm = true;
                return true;
            }
            return false;
        }

        private static bool VerifyOne(string text, byte[] salt, int iterations, int length, byte[] key, byte[] expected)
        {
            byte[] input = Encoding.UTF8.GetBytes(text);
            byte[] dk = Derive(input, salt, iterations, length);
            Array.Clear(input, 0, input.Length);
            byte[] actual = key != null ? Wrap(key, dk, salt) : dk;
            return ConstantTime.AreEqual(actual, expected);
        }

        /// <summary>
        /// Wraps a v1 hash with the current pepper WITHOUT the password (the pepper is applied to the stored derived key). Null when <paramref name="storedV1"/> is not a v1 hash or
        /// there is no pepper. Run it over every account once after turning the pepper on, so nobody's hash stays unpeppered just because they have not logged in.
        /// </summary>
        public static string WrapV1(string storedV1, IPepperProvider pepper)
        {
            if (pepper == null || !pepper.HasPepper || !TryParse(storedV1, out int iterations, out byte[] salt, out byte[] dk, out string pepperId) || pepperId != null)
                return null;
            byte[] wrapped = Wrap(pepper.Get(pepper.CurrentId), dk, salt);
            return SchemePepper + "$" + iterations + "$" + Convert.ToBase64String(salt) + "$" + Convert.ToBase64String(wrapped) + "$" + pepper.CurrentId;
        }

        /// <summary>The scheme rank of a stored hash: 1 = <see cref="Scheme"/> (PBKDF2 only), 2 = <see cref="SchemePepper"/> (wrapped with a pepper), 0 = not a hash this code makes. The database's minimum scheme (<see cref="MetaKeys.MinScheme"/>) is a rank.</summary>
        public static int SchemeRank(string stored)
        {
            if (string.IsNullOrEmpty(stored))
                return 0;
            if (stored.StartsWith(SchemePepper + "$", StringComparison.Ordinal))
                return RankPepper;
            return stored.StartsWith(Scheme + "$", StringComparison.Ordinal) ? RankPlain : 0;
        }

        public const int RankPlain = 1;
        public const int RankPepper = 2;

        /// <summary>The iteration count a stored hash was made with (0 when it is not one).</summary>
        public static int IterationsOf(string stored) => TryParse(stored, out int iterations, out _, out _, out _) ? iterations : 0;

        /// <summary>The id of the pepper a stored v2 hash was made with (null for a v1 hash or text that is not a hash).</summary>
        public static string PepperIdOf(string stored) => TryParse(stored, out _, out _, out _, out string pepperId) ? pepperId : null;

        /// <summary>Spends the time of <paramref name="iterations"/> PBKDF2 rounds and keeps nothing: the equalising work of a check that was cheaper than the others (an account whose hash has fewer iterations than the server now uses).</summary>
        public static void Burn(int iterations)
        {
            if (iterations <= 0)
                return;
            Derive(BurnInput, BurnSalt, Math.Min(iterations, 100_000_000), HashBytes);
        }

        private static readonly byte[] BurnInput = Encoding.ASCII.GetBytes("burn-input-nobody-knows");
        private static readonly byte[] BurnSalt = Encoding.ASCII.GetBytes("burn-salt-16byte");

        /// <summary>The stored hash should be made again at the owner's next login: fewer iterations than wanted, no pepper though one is configured, or an older pepper.</summary>
        public static bool NeedsUpgrade(string stored, int iterations, IPepperProvider pepper = null)
        {
            if (!TryParse(stored, out int have, out _, out _, out string pepperId))
                return true;
            if (have < iterations)
                return true;
            if (pepper != null && pepper.HasPepper)
                return pepperId != pepper.CurrentId;
            return false;
        }

        private static byte[] Wrap(byte[] pepper, byte[] derivedKey, byte[] salt)
        {
            var data = new byte[WrapLabel.Length + derivedKey.Length + salt.Length];
            Buffer.BlockCopy(WrapLabel, 0, data, 0, WrapLabel.Length);
            Buffer.BlockCopy(derivedKey, 0, data, WrapLabel.Length, derivedKey.Length);
            Buffer.BlockCopy(salt, 0, data, WrapLabel.Length + derivedKey.Length, salt.Length);
            using (var h = new HMACSHA256(pepper))
                return h.ComputeHash(data);
        }

        private static byte[] Derive(byte[] password, byte[] salt, int iterations, int length)
        {
            // The same bytes either way. .NET 10 (newer Unity) obsoletes the constructor in favour of the one-shot
            // Rfc2898DeriveBytes.Pbkdf2, which older Unity versions' .NET profile doesn't have.
#if NET6_0_OR_GREATER
            return Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, length);
#else
#pragma warning disable SYSLIB0060
            using (var kdf = new Rfc2898DeriveBytes(password, salt, iterations, HashAlgorithmName.SHA256))
                return kdf.GetBytes(length);
#pragma warning restore SYSLIB0060
#endif
        }

        private static bool TryParse(string stored, out int iterations, out byte[] salt, out byte[] hash, out string pepperId)
        {
            iterations = 0;
            salt = null;
            hash = null;
            pepperId = null;
            if (string.IsNullOrEmpty(stored) || stored.Length > 512)
                return false;
            string[] parts = stored.Split('$');
            bool v2 = parts.Length == 5 && parts[0] == SchemePepper;
            bool v1 = parts.Length == 4 && parts[0] == Scheme;
            if (!(v1 || v2) || !int.TryParse(parts[1], out iterations) || iterations < MinIterations || iterations > 100_000_000)
                return false;
            if (v2)
            {
                pepperId = parts[4];
                if (pepperId.Length == 0 || pepperId.Length > 32)
                    return false;
            }
            try
            {
                salt = Convert.FromBase64String(parts[2]);
                hash = Convert.FromBase64String(parts[3]);
            }
            catch (FormatException)
            {
                return false;
            }
            return salt.Length >= 8 && hash.Length >= 16;
        }
    }

    /// <summary>What a password has to be.</summary>
    public static class PasswordRules
    {
        public const int MinLength = 8;
        public const int MaxLength = 128;

        private static readonly HashSet<string> Common = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "password", "password1", "passw0rd", "12345678", "123456789", "1234567890", "qwertyui", "qwerty123", "11111111", "00000000",
            "iloveyou", "letmein1", "welcome1", "abc12345", "admin123", "changeme", "p@ssw0rd", "password123", "senha123", "12341234",
            "qwertyuiop", "1q2w3e4r", "zaq12wsx", "football", "baseball", "superman", "trustno1", "monkey123", "dragon123", "minecraft",
            "11223344", "88888888", "987654321", "123123123", "aaaaaaaa", "abcdefgh", "asdfghjk", "passwort", "contrasena", "motdepasse",
        };

        /// <summary>
        /// Is this password acceptable for this account? The checks, cheapest first, each with ONE short fixed reason that says why in a phrase and never what is on a list: the length bounds; the small
        /// <see cref="Common"/> set; the account name (the password IS the name, CONTAINS it when the name has four or more characters, or is the name reversed); one character repeated; a simple sequence or
        /// keyboard walk (<c>abcdefgh</c>, <c>12345678</c>, <c>qwertyui</c>); a short block repeated (<c>abababab</c>); and the breached-password list (<see cref="BreachedPasswords"/>: the embedded 10,000, with the
        /// normalisation described there). Shown to the PLAYER at registration and password change only. This overload uses the embedded list; <see cref="AccountService"/> passes its own (embedded plus the operator's).
        /// </summary>
        public static bool IsAcceptable(string accountName, string password, out string reason) => IsAcceptable(accountName, password, null, out reason);

        /// <param name="list">The list to check against; null = the embedded one.</param>
        public static bool IsAcceptable(string accountName, string password, PasswordBlocklist list, out string reason)
        {
            reason = "";
            password = PasswordHasher.Canonical(password); // the rules judge the password as it will be hashed (NFKC): a full-width spelling of a listed password is that password
            if (string.IsNullOrEmpty(password) || password.Length < MinLength)
            {
                reason = $"A password has at least {MinLength} characters.";
                return false;
            }
            if (password.Length > MaxLength)
            {
                reason = $"A password has at most {MaxLength} characters.";
                return false;
            }
            if (Common.Contains(password))
            {
                reason = "That password is too common.";
                return false;
            }
            string name = accountName == null ? "" : accountName.Trim();
            if (name.Length > 0 && string.Equals(name, password, StringComparison.OrdinalIgnoreCase))
            {
                reason = "The password cannot be the account name.";
                return false;
            }
            if (name.Length >= MinNameForWordMatch)
            {
                string lowerPassword = BreachedPasswords.AsciiLower(password);
                string lowerName = BreachedPasswords.AsciiLower(name);
                if (ContainsName(lowerPassword, lowerName) || string.Equals(lowerPassword, Reverse(lowerName), StringComparison.Ordinal))
                {
                    reason = "The password cannot contain the account name.";
                    return false;
                }
            }
            bool allSame = true;
            for (int i = 1; i < password.Length; i++)
                if (password[i] != password[0])
                {
                    allSame = false;
                    break;
                }
            if (allSame)
            {
                reason = "A password cannot be one character repeated.";
                return false;
            }
            if (IsSequenceOrKeyboardWalk(password))
            {
                reason = "That password is a simple sequence or keyboard pattern.";
                return false;
            }
            if (IsShortBlockRepeated(password))
            {
                reason = "A password cannot be a short block repeated.";
                return false;
            }
            if ((list ?? BreachedPasswords.Embedded).IsListed(password))
            {
                reason = "That password is too common.";
                return false;
            }
            return true;
        }

        /// <summary>An account name of at least this many characters refuses every password that CONTAINS it anywhere (a longer name inside a password is a pattern, not a coincidence).</summary>
        public const int MinNameForSimilarity = 5;
        /// <summary>A name of this many characters up to <see cref="MinNameForSimilarity"/> minus one refuses a password only when it appears as a WORD of it (not next to a letter or a digit): a short legal name such as "tion" or "ther" sits inside honest passphrases by chance (12% of three-to-five word passphrases for "tion"), a standalone "-test-" does not.</summary>
        public const int MinNameForWordMatch = 4;

        private static bool ContainsName(string lowerPassword, string lowerName)
        {
            int from = 0;
            while (true)
            {
                int at = lowerPassword.IndexOf(lowerName, from, StringComparison.Ordinal);
                if (at < 0)
                    return false;
                if (lowerName.Length >= MinNameForSimilarity)
                    return true;
                bool before = at == 0 || !char.IsLetterOrDigit(lowerPassword[at - 1]);
                bool after = at + lowerName.Length >= lowerPassword.Length || !char.IsLetterOrDigit(lowerPassword[at + lowerName.Length]);
                if (before && after)
                    return true;
                from = at + 1;
            }
        }
        /// <summary>The longest block that, repeated, makes a password "a short block repeated".</summary>
        public const int MaxRepeatedBlock = 4;

        private static readonly string[] Sequences =
        {
            "abcdefghijklmnopqrstuvwxyz", "0123456789", "1234567890", "qwertyuiop", "asdfghjkl", "zxcvbnm", "qwertzuiop", "azertyuiop", "1qaz2wsx3edc4rfv5tgb6yhn7ujm8ik9ol0p",
        };

        private static string Reverse(string s)
        {
            char[] c = s.ToCharArray();
            Array.Reverse(c);
            return new string(c);
        }

        /// <summary>The whole password (ASCII-lower-cased) is a stretch of the alphabet, the digits or a keyboard row, forwards or backwards.</summary>
        public static bool IsSequenceOrKeyboardWalk(string password)
        {
            if (string.IsNullOrEmpty(password))
                return false;
            string p = BreachedPasswords.AsciiLower(password);
            foreach (string seq in Sequences)
                if (seq.IndexOf(p, StringComparison.Ordinal) >= 0 || Reverse(seq).IndexOf(p, StringComparison.Ordinal) >= 0)
                    return true;
            return false;
        }

        /// <summary>The password is a block of at most <see cref="MaxRepeatedBlock"/> characters repeated at least twice (the last repeat may be cut short): <c>abababab</c>, <c>12341234</c>, <c>abcabcab</c>.</summary>
        public static bool IsShortBlockRepeated(string password)
        {
            if (string.IsNullOrEmpty(password))
                return false;
            string p = BreachedPasswords.AsciiLower(password);
            for (int block = 1; block <= MaxRepeatedBlock && block * 2 <= p.Length; block++)
            {
                bool same = true;
                for (int i = block; i < p.Length && same; i++)
                    same = p[i] == p[i - block];
                if (same)
                    return true;
            }
            return false;
        }
    }

    /// <summary>
    /// Slows down guessing without handing an attacker who is NOT behind the owner's own address a way to lock the owner out. (Somebody who shares the owner's public address, a household, a dorm or a carrier's NAT, and knows the account name can keep
    /// failing at the (account, address) pair and hold the owner off THAT address: the owner and he are indistinguishable to a throttle, because the only difference is the password, and checking it is the guess. Every way of letting the owner
    /// through means letting the neighbour guess at the same rate, so the pair keeps its lock; the owner's escapes are a resume token, another network and the operator's reset. See <c>FinalVerifySecretsFixTests</c>, L1-F5.) Failures are counted three ways:
    /// <list type="bullet">
    /// <item>per ACCOUNT AND ADDRESS: five wrong passwords from one address lock that address out of that account (growing waits);</item>
    /// <item>per ADDRESS across accounts: twenty wrong passwords from one address lock the address (credential stuffing);</item>
    /// <item>per ACCOUNT overall (a high limit): a distributed guess against one account slows everybody down on that account EXCEPT addresses the owner
    /// has logged in from recently (so a botnet cannot lock the real player out of their own account from their usual address).</item>
    /// </list>
    /// The counters live in FIXED-SIZE tables indexed by a keyed hash (a per-process secret seed): nothing is ever evicted, so flooding the server with invented names or
    /// addresses cannot reset a victim's count, and an attacker who cannot predict the seed cannot aim collisions at a chosen player. (A collision merely over-throttles
    /// someone for a while.) Memory is constant. A right password clears the pair and remembers the address. Memory only (a restart forgets). Thread-safe.
    /// <para><b>Two additions for the resume-token work (CH24, CH26).</b> (1) An account that is under a distributed guess no longer answers a hard "locked" to a stranger: an attempt from an address the owner never used
    /// is let through at most once every <see cref="LockedAccountAttemptIntervalMs"/> per account and the others are told to wait that long (a rate, not a lock that a botnet can hold for ever against a player on a new device;
    /// the owner's other devices resume with a token and are not counted here at all). (2) SPRAYING: one source address that fails with more than <see cref="SprayDistinctAccounts"/> DISTINCT accounts within
    /// <see cref="SprayWindowMs"/> gets a source penalty through the existing per-address lock, doubling with each repeat. The distinct count is kept in a fixed table of small rings of keyed account fingerprints
    /// (<see cref="SprayRing"/> per source slot: a name counts once per source per window, constant time per update, no eviction); a shared address (the connection guard's signal, passed by the caller) tolerates more, and
    /// distinct accounts that LOG IN from the same address add tolerance (a classroom or a carrier's NAT), up to a cap.</para>
    /// </summary>
    public sealed class LoginThrottle
    {
        private sealed class Table
        {
            public readonly int[] Failures;
            public readonly long[] LockedUntil;
            public readonly long[] LastFailure;

            public Table(int size)
            {
                Failures = new int[size];
                LockedUntil = new long[size];
                LastFailure = new long[size];
            }
        }

        private readonly IClock clock;
        private readonly object gate = new object();
        private readonly byte[] seed = new byte[16];
        private readonly int mask;
        private readonly Table accounts;
        private readonly Table pairs;
        private readonly Table remotes;
        // (account, address) pairs a PASSWORD login (or a registration) succeeded for: exact 64-bit keyed hashes in a bounded table, oldest first out. A collision table made every address look "known" to a stranger once enough pairs were set.
        private readonly Dictionary<ulong, long> known = new Dictionary<ulong, long>();
        private readonly Queue<ulong> knownOrder = new Queue<ulong>();
        private readonly long[] accountNext;
        // junk resumes (a token nobody knows): exact keyed hashes of the ADDRESS in a bounded table, oldest first out. Read and written only by the resume path: the password login never sees it.
        private struct JunkEntry
        {
            public int Failures;
            public long Last;
            public long LockedUntil;
        }

        private readonly Dictionary<ulong, JunkEntry> junk = new Dictionary<ulong, JunkEntry>();
        private readonly Queue<ulong> junkOrder = new Queue<ulong>();
        // the spraying table: per SOURCE slot, a window, a ring of fingerprints of the accounts that failed from it, a ring of those that succeeded, and the penalties so far
        private readonly int sprayMask;
        private readonly long[] sprayWindow;
        private readonly int[] sprayDistinct;
        private readonly int[] sprayRing;
        private readonly int[] sprayOk;
        private readonly int[] sprayOkCount;
        private readonly int[] sprayStrikes;
        private readonly long[] sprayLastStrike;
        private long sprayPenalties;

        /// <summary>The fingerprints one source slot remembers (the most distinct accounts that can be counted exactly: the effective limit never exceeds it minus one).</summary>
        public const int SprayRing = 64;
        private const int SprayOkRing = 8;

        /// <summary>Wrong passwords one ADDRESS may have for one account; the next attempt after them waits.</summary>
        public int FreeAccountFailures = 5;
        /// <summary>Wrong passwords one address may have (across accounts); the next attempt after them waits.</summary>
        public int FreeRemoteFailures = 20;
        /// <summary>Wrong passwords an account may have overall (from all addresses) before unknown addresses wait.</summary>
        public int FreeGlobalAccountFailures = 30;
        public long BaseLockMs = 30_000;
        /// <summary>The default longest lock any counter applies (15 minutes).</summary>
        public const long DefaultMaxLockMs = 15 * 60_000;
        public long MaxLockMs = DefaultMaxLockMs;
        /// <summary>Failures are forgotten after this long without another.</summary>
        public long ForgetAfterMs = 30 * 60_000;
        /// <summary>How long an address stays "the owner uses this" after a successful login.</summary>
        public long KnownAddressMs = 30L * 24 * 60 * 60 * 1000;
        /// <summary>The most addresses whose junk resumes are remembered (the oldest are forgotten first).</summary>
        public int ResumeJunkCapacity = 65_536;
        /// <summary>The most (account, address) pairs remembered as known (the oldest are forgotten first: a flood of invented accounts can only make honest players lose a privilege, never gain one).</summary>
        public int KnownPairCapacity = 65_536;
        /// <summary>While an account is under a distributed guess (<see cref="FreeGlobalAccountFailures"/> failures from everywhere), an address the owner never used may make ONE attempt per this long (per account); the others wait the rest of it.</summary>
        public long LockedAccountAttemptIntervalMs = 5_000;
        /// <summary>More than this many DISTINCT accounts failing from one source within <see cref="SprayWindowMs"/> is spraying (a source penalty).</summary>
        public int SprayDistinctAccounts = 10;
        /// <summary>The window the distinct accounts are counted in.</summary>
        public long SprayWindowMs = 10 * 60_000;
        /// <summary>The first spraying penalty (the address is locked this long); each repeat within <see cref="SprayStrikeForgetMs"/> doubles it, up to <see cref="MaxLockMs"/>.</summary>
        public long SprayBaseLockMs = 120_000;
        /// <summary>Penalties are forgotten (the next one starts from the base again) after this long without another.</summary>
        public long SprayStrikeForgetMs = 60 * 60_000;
        /// <summary>A source the connection guard knows to be SHARED may fail with this many times as many distinct accounts.</summary>
        public int SpraySharedFactor = 3;
        /// <summary>Each distinct account that logged in from the source within the window adds this much tolerance...</summary>
        public int SprayCreditPerSuccess = 2;
        /// <summary>...up to this much in all.</summary>
        public int SprayMaxCredit = 16;

        /// <summary>Spraying penalties applied since this throttle was made.</summary>
        public long SprayPenalties => Interlocked.Read(ref sprayPenalties);

        /// <summary>Raised (outside the throttle's lock) with the source's ADDRESS KEY each time a spraying penalty is applied: the service counts it and writes one rate-limited security line.</summary>
        public event Action<string> SprayPenaltyApplied;

        /// <summary>
        /// Raised (outside the throttle's lock) with the NAME KEY each time an account ENTERS the state of a distributed guess (the overall failure count reached its limit: strangers get one attempt per
        /// <see cref="LockedAccountAttemptIntervalMs"/> from then on). The operator alert: somebody is guessing at this account from many addresses, and its owner on a new device may be held out. The key is whatever name was tried:
        /// a subscriber must not log it unless the account exists.
        /// </summary>
        public event Action<string> AccountRateLimited;

        /// <param name="clock">Null = the MONOTONIC clock (these counters and locks are intervals that live in memory: the wall clock, which can be set back, must not be able to shorten or extend a lock).</param>
        /// <param name="tableBits">log2 of the slots per table (16 = 65,536 slots, about 1.3 MB per table).</param>
        /// <param name="seed">The keyed-hash seed (16 bytes or more; only the first 16 are used). Null = a random one per process, which is what a server must use (an attacker who cannot predict it cannot aim collisions); a test passes a fixed one so slot collisions are repeatable.</param>
        public LoginThrottle(IClock clock = null, int tableBits = 16, byte[] seed = null)
        {
            this.clock = clock ?? MonotonicIntervalClock.Instance;
            int size = 1 << Math.Max(8, Math.Min(22, tableBits));
            mask = size - 1;
            if (seed != null && seed.Length >= this.seed.Length)
                Buffer.BlockCopy(seed, 0, this.seed, 0, this.seed.Length);
            else
                using (RandomNumberGenerator rng = RandomNumberGenerator.Create())
                    rng.GetBytes(this.seed);
            accounts = new Table(size);
            pairs = new Table(size);
            remotes = new Table(size);
            accountNext = new long[size];
            int sprayBits = Math.Max(8, Math.Min(14, Math.Max(8, tableBits) - 2));
            int sprayCount = 1 << sprayBits;
            sprayMask = sprayCount - 1;
            sprayWindow = new long[sprayCount];
            sprayDistinct = new int[sprayCount];
            sprayRing = new int[sprayCount * SprayRing];
            sprayOk = new int[sprayCount * SprayOkRing];
            sprayOkCount = new int[sprayCount];
            sprayStrikes = new int[sprayCount];
            sprayLastStrike = new long[sprayCount];
        }

        private int Slot(string kind, string a, string b = null)
        {
            using (var h = new HMACSHA256(seed))
            {
                byte[] hash = h.ComputeHash(Encoding.UTF8.GetBytes(kind + "|" + (a ?? "") + "|" + (b ?? "")));
                return (hash[0] | (hash[1] << 8) | (hash[2] << 16) | (hash[3] << 24)) & mask;
            }
        }

        /// <summary>
        /// 0 = go ahead; else how long to wait (ms). Note that a 0 answered for an account that is under a distributed guess, to an address the owner never used, TAKES that account's one attempt per
        /// <see cref="LockedAccountAttemptIntervalMs"/>: call it once per attempt (the service does), not as a pure query.
        /// </summary>
        public long RetryAfterMs(string accountKey, string remoteKey)
        {
            lock (gate)
            {
                long now = clock.NowMs;
                long wait = 0;
                // A pair a password login succeeded for (the owner at his usual address) is not held by the ADDRESS lock: a sprayer or a clumsy neighbour behind the same NAT must not lock the players who are known to log in from it.
                // The pair's own limit still applies to it (five wrong passwords for this account from here).
                bool ownerAddress = accountKey != null && remoteKey != null && IsKnownLocked(accountKey, remoteKey, now);
                if (accountKey != null && remoteKey != null)
                    wait = Math.Max(wait, Remaining(pairs, Slot("p", accountKey, remoteKey), now));
                if (remoteKey != null && !ownerAddress)
                    wait = Math.Max(wait, Remaining(remotes, Slot("r", remoteKey), now));
                if (accountKey != null && wait == 0)
                {
                    if (!ownerAddress && Remaining(accounts, Slot("a", accountKey), now) > 0)
                    {
                        // the account is under a distributed guess: a RATE for strangers, not a lock (see the class summary). It is a rate and NOT a promise: it is a slot that whoever asks first takes, an
                        // attacker who polls fast and uses fresh addresses can hold it, and an owner on a new device then waits; the owner's other devices (a resume token) and his usual addresses are not affected.
                        int t = Slot("t", accountKey);
                        long next = accountNext[t];
                        if (now >= next || next - now > LockedAccountAttemptIntervalMs)
                            accountNext[t] = now + LockedAccountAttemptIntervalMs;
                        else
                            wait = next - now;
                    }
                }
                return wait;
            }
        }

        /// <summary>
        /// How long this address's RESUMES must wait because it presented too many junk tokens (0 = go ahead). Only the resume path asks: a junk token costs no hash and one indexed read, and an address that sprays them is told to wait
        /// for ITS RESUMES, never for its password logins (a household or a campus behind one address must still be able to type a password). The allowance is <see cref="FreeRemoteFailures"/> and leaks away like the other counters.
        /// </summary>
        public long ResumeJunkRetryAfterMs(string remoteKey)
        {
            if (remoteKey == null)
                return 0;
            lock (gate)
            {
                long now = clock.NowMs;
                return junk.TryGetValue(JunkKey(remoteKey), out JunkEntry e) && e.LockedUntil > now ? e.LockedUntil - now : 0;
            }
        }

        /// <summary>One junk token (a token nobody knows) from this address. A SHARED address is not counted by the caller at all.</summary>
        public void NoteResumeJunk(string remoteKey)
        {
            if (remoteKey == null)
                return;
            lock (gate)
            {
                long now = clock.NowMs;
                ulong key = JunkKey(remoteKey);
                if (!junk.TryGetValue(key, out JunkEntry e))
                {
                    junkOrder.Enqueue(key);
                    int cap = Math.Max(16, ResumeJunkCapacity);
                    while (junk.Count >= cap && junkOrder.Count > 0)
                        junk.Remove(junkOrder.Dequeue());
                }
                BumpCounter(ref e.Failures, ref e.Last, ref e.LockedUntil, now, FreeRemoteFailures);
                junk[key] = e;
            }
        }

        private ulong JunkKey(string remoteKey)
        {
            using (var h = new HMACSHA256(seed))
            {
                byte[] hash = h.ComputeHash(Encoding.UTF8.GetBytes("j|" + remoteKey));
                return BitConverter.ToUInt64(hash, 0);
            }
        }

        /// <summary>Did a PASSWORD login (or a registration) of this account succeed from this address within <see cref="KnownAddressMs"/> (the owner's usual address)? A resume token never makes an address known.</summary>
        public bool IsKnownAddress(string accountKey, string remoteKey)
        {
            if (accountKey == null || remoteKey == null)
                return false;
            lock (gate)
                return IsKnownLocked(accountKey, remoteKey, clock.NowMs);
        }

        private bool IsKnownLocked(string accountKey, string remoteKey, long now) => known.TryGetValue(PairKey(accountKey, remoteKey), out long until) && until > now;

        private ulong PairKey(string accountKey, string remoteKey)
        {
            using (var h = new HMACSHA256(seed))
            {
                byte[] hash = h.ComputeHash(Encoding.UTF8.GetBytes("k|" + accountKey + "|" + remoteKey));
                return BitConverter.ToUInt64(hash, 0);
            }
        }

        private void MarkKnownLocked(string accountKey, string remoteKey, long now)
        {
            ulong key = PairKey(accountKey, remoteKey);
            if (!known.ContainsKey(key))
            {
                knownOrder.Enqueue(key);
                int cap = Math.Max(16, KnownPairCapacity);
                while (known.Count >= cap && knownOrder.Count > 0)
                    known.Remove(knownOrder.Dequeue());
            }
            known[key] = now + KnownAddressMs;
        }

        /// <summary>An account was just made from this address by somebody who chose its password: it is the owner's address (nothing else about it is learned: no failure is cleared, no spraying credit is given).</summary>
        public void Registered(string accountKey, string remoteKey)
        {
            if (accountKey == null || remoteKey == null)
                return;
            lock (gate)
                MarkKnownLocked(accountKey, remoteKey, clock.NowMs);
        }

        /// <param name="sharedAddress">The connection guard says this address is shared (a household, a classroom, a carrier's NAT): the spraying limit and the address's failure allowance are higher for it.</param>
        public void Failed(string accountKey, string remoteKey, bool sharedAddress = false)
        {
            bool penalty = false, accountLimited = false, accountWasLimited = true;
            lock (gate)
            {
                long now = clock.NowMs;
                bool ownerAddress = accountKey != null && remoteKey != null && IsKnownLocked(accountKey, remoteKey, now);
                accountWasLimited = accountKey == null || Remaining(accounts, Slot("a", accountKey), now) > 0;
                if (accountKey != null && remoteKey != null)
                    Bump(pairs, Slot("p", accountKey, remoteKey), now, FreeAccountFailures);
                if (accountKey != null)
                    Bump(accounts, Slot("a", accountKey), now, FreeGlobalAccountFailures);
                if (remoteKey != null)
                    Bump(remotes, Slot("r", remoteKey), now, RemoteAllowance(remoteKey, sharedAddress));
                if (accountKey != null && !accountWasLimited && Remaining(accounts, Slot("a", accountKey), now) > 0)
                    accountLimited = true;
                // an account the owner is known to log in from here that fails is a typo, not a name a sprayer is trying
                if (accountKey != null && remoteKey != null && !ownerAddress)
                    penalty = NoteSpray(accountKey, remoteKey, now, sharedAddress);
            }
            if (penalty)
            {
                Interlocked.Increment(ref sprayPenalties);
                SprayPenaltyApplied?.Invoke(remoteKey);
            }
            if (accountLimited)
                AccountRateLimited?.Invoke(accountKey);
        }

        /// <summary>The wrong passwords one address may have before the next attempt waits: <see cref="FreeRemoteFailures"/>, several times as many for a shared address, plus the credit that distinct accounts logging in from it earn (the same tolerance the spraying limit has).</summary>
        private int RemoteAllowance(string remoteKey, bool sharedAddress)
        {
            long free = (long)Math.Max(1, FreeRemoteFailures) * (sharedAddress ? Math.Max(1, SpraySharedFactor) : 1);
            int s = SpraySlot(remoteKey);
            free += Math.Min((long)SprayMaxCredit, (long)sprayOkCount[s] * SprayCreditPerSuccess);
            return (int)Math.Min(int.MaxValue / 2, free);
        }

        public void Succeeded(string accountKey, string remoteKey)
        {
            lock (gate)
            {
                if (accountKey == null)
                    return;
                if (remoteKey != null)
                {
                    long now = clock.NowMs;
                    int p = Slot("p", accountKey, remoteKey);
                    pairs.Failures[p] = 0;
                    pairs.LockedUntil[p] = 0;
                    MarkKnownLocked(accountKey, remoteKey, now);
                    NoteSuccess(accountKey, remoteKey, now);
                }
            }
        }

        private int SpraySlot(string remoteKey)
        {
            using (var h = new HMACSHA256(seed))
            {
                byte[] hash = h.ComputeHash(Encoding.UTF8.GetBytes("s|" + remoteKey));
                return (hash[0] | (hash[1] << 8) | (hash[2] << 16) | (hash[3] << 24)) & sprayMask;
            }
        }

        private int Fingerprint(string accountKey)
        {
            using (var h = new HMACSHA256(seed))
            {
                byte[] hash = h.ComputeHash(Encoding.UTF8.GetBytes("f|" + accountKey));
                int f = hash[4] | (hash[5] << 8) | (hash[6] << 16) | (hash[7] << 24);
                return f == 0 ? 1 : f; // 0 is "empty"
            }
        }

        private void SprayWindowCheck(int s, long now)
        {
            if (sprayWindow[s] == 0 || now - sprayWindow[s] > SprayWindowMs || now < sprayWindow[s])
            {
                sprayWindow[s] = now == 0 ? 1 : now;
                sprayDistinct[s] = 0;
                sprayOkCount[s] = 0;
            }
        }

        /// <summary>One wrong password for this account from this source: counts the account once per source per window; true when that makes the source a sprayer (the penalty is applied here).</summary>
        private bool NoteSpray(string accountKey, string remoteKey, long now, bool shared)
        {
            int s = SpraySlot(remoteKey);
            SprayWindowCheck(s, now);
            int fp = Fingerprint(accountKey);
            int ringBase = s * SprayRing;
            int d = sprayDistinct[s];
            int known = Math.Min(d, SprayRing);
            for (int i = 0; i < known; i++)
                if (sprayRing[ringBase + i] == fp)
                    return false; // this name has counted already in this window
            sprayRing[ringBase + (d % SprayRing)] = fp;
            if (d < int.MaxValue - 1)
                sprayDistinct[s] = ++d;
            long credit = Math.Min((long)SprayMaxCredit, (long)sprayOkCount[s] * SprayCreditPerSuccess);
            long limit = (long)Math.Max(1, SprayDistinctAccounts) * (shared ? Math.Max(1, SpraySharedFactor) : 1) + credit;
            limit = Math.Min(limit, SprayRing - 1);
            if (d <= limit)
                return false;
            // a sprayer: the address is locked, longer each time it repeats, and counting starts over
            if (sprayStrikes[s] > 0 && now - sprayLastStrike[s] > SprayStrikeForgetMs)
                sprayStrikes[s] = 0;
            if (sprayStrikes[s] < int.MaxValue - 1)
                sprayStrikes[s]++;
            sprayLastStrike[s] = now;
            int over = Math.Min(sprayStrikes[s], 20);
            long lockMs = SaturatingLock(SprayBaseLockMs, over - 1, MaxLockMs);
            int r = Slot("r", remoteKey);
            remotes.LockedUntil[r] = Math.Max(remotes.LockedUntil[r], now + lockMs);
            sprayDistinct[s] = 0;
            sprayOkCount[s] = 0;
            sprayWindow[s] = now == 0 ? 1 : now;
            return true;
        }

        /// <summary>A right password for this account from this source: a DISTINCT account that logs in from a source adds tolerance for it (a shared address has several honest players).</summary>
        private void NoteSuccess(string accountKey, string remoteKey, long now)
        {
            int s = SpraySlot(remoteKey);
            SprayWindowCheck(s, now);
            int fp = Fingerprint(accountKey);
            int okBase = s * SprayOkRing;
            int n = sprayOkCount[s];
            int known = Math.Min(n, SprayOkRing);
            for (int i = 0; i < known; i++)
                if (sprayOk[okBase + i] == fp)
                    return;
            if (n < SprayOkRing)
            {
                sprayOk[okBase + n] = fp;
                sprayOkCount[s] = n + 1;
            }
        }

        /// <summary>Compatibility: a success without an address clears nothing that matters.</summary>
        public void Succeeded(string accountKey)
        {
        }

        private static long Remaining(Table t, int slot, long now) => t.LockedUntil[slot] > now ? t.LockedUntil[slot] - now : 0;

        /// <summary>base * 2^doublings, never more than <paramref name="max"/> and never overflowing.</summary>
        private static long SaturatingLock(long baseMs, int doublings, long max)
        {
            long ms = Math.Max(0, baseMs);
            for (int i = 0; i < doublings && ms < max; i++)
                ms = ms > long.MaxValue / 2 ? long.MaxValue : ms * 2;
            return Math.Min(max, ms);
        }

        /// <summary>
        /// One more failure in this slot. The count LEAKS: one failure is forgotten for every <c>ForgetAfterMs / free</c> that passed since the last one (a table of twenty drains in thirty minutes of silence, as before, and a slow trickle
        /// of honest typos from a busy shared address never builds up to a lock), and all of it after <see cref="ForgetAfterMs"/> of silence.
        /// </summary>
        private void Bump(Table t, int slot, long now, int free) => BumpCounter(ref t.Failures[slot], ref t.LastFailure[slot], ref t.LockedUntil[slot], now, free);

        private void BumpCounter(ref int failuresRef, ref long lastRef, ref long lockedUntilRef, long now, int free)
        {
            int failures = failuresRef;
            if (failures > 0)
            {
                long idle = now - lastRef;
                if (idle < 0)
                    idle = 0; // the clock stepped back: no credit for it
                if (idle > ForgetAfterMs)
                    failures = 0;
                else
                {
                    long leakMs = Math.Max(1_000, ForgetAfterMs / Math.Max(1, free));
                    long leaked = idle / leakMs;
                    failures = leaked >= failures ? 0 : failures - (int)leaked;
                }
            }
            if (failures < int.MaxValue - 1)
                failures++; // a saturating counter
            failuresRef = failures;
            lastRef = now;
            if (failures >= free)
            {
                // the attempts after the free ones wait: 30 s, then 1 min, 2 min... up to the maximum
                int over = Math.Min(failures - free + 1, 20);
                long lockMs = SaturatingLock(BaseLockMs, over - 1, MaxLockMs);
                lockedUntilRef = Math.Max(lockedUntilRef, now + lockMs);
            }
        }
    }

    /// <summary>
    /// A token bucket in HASHES per second whose rate follows the real cost of a hash on this machine (the gate's moving average of how long one took): registrations, logins and password changes TOGETHER
    /// may use at most <c>share</c> of what the gate's slots can do (<c>share x slots x 1000 / average milliseconds per hash</c>), so the people who are already playing (their saves, their own logins) are
    /// never starved by a flood of strangers. The burst is <c>burstSeconds</c> worth. Until the first hash has been timed there is no budget (the gate alone bounds it). A fixed rate may be given instead.
    /// <para>The OWNER LANE: a login from an address where this very account logged in successfully before (the throttle keeps that set) may also use a small reserved lane of its own
    /// (<c>ownerShare</c> of the gate, on top of the main budget) when the main budget is spent. A distributed guessing flood from addresses that this account never used cannot touch it, so the real owner is not
    /// told "busy" for as long as the flood lasts. (A flood from addresses that DID log in to this account can: the lane is per budget, not per account.)</para>
    /// Thread-safe.
    /// </summary>
    public sealed class HashBudget
    {
        private sealed class Lane
        {
            public double Tokens;
            public long Last;
            public bool Primed;
        }

        private readonly HashingGate gate;
        private readonly double share;
        private readonly double ownerShare;
        private readonly double burstSeconds;
        private readonly double fixedPerSecond;
        private readonly Func<long> now;
        private readonly object sync = new object();
        private readonly Lane main = new Lane();
        private readonly Lane owner = new Lane();

        /// <param name="share">The fraction of the gate's capacity that may be used (0.8 = at most 80%); 0 or less = no budget.</param>
        /// <param name="fixedPerSecond">A fixed budget in hashes per second instead of the derived one (0 = derive it).</param>
        /// <param name="ownerShare">The fraction of the gate's capacity reserved for logins from an address the account's owner is known to use, on top of <paramref name="share"/> (0 = no owner lane).</param>
        public HashBudget(HashingGate gate, double share, double burstSeconds, double fixedPerSecond, Func<long> nowMs, double ownerShare = 0.1)
        {
            this.gate = gate ?? throw new ArgumentNullException(nameof(gate));
            this.share = share;
            this.ownerShare = Math.Max(0.0, ownerShare);
            this.burstSeconds = burstSeconds;
            this.fixedPerSecond = fixedPerSecond;
            now = nowMs ?? MonotonicClock.Source;
        }

        /// <summary>Hashes per second allowed right now (infinity when there is no budget or nothing has been timed yet).</summary>
        public double PerSecond
        {
            get
            {
                if (fixedPerSecond > 0)
                    return fixedPerSecond;
                if (share <= 0)
                    return double.PositiveInfinity;
                double averageMs = gate.AverageWorkMs;
                if (averageMs <= 0)
                    return double.PositiveInfinity;
                return Math.Min(share, 1.0) * gate.Capacity * 1000.0 / averageMs;
            }
        }

        /// <summary>Hashes per second of the owner lane (0 when there is none).</summary>
        public double OwnerPerSecond
        {
            get
            {
                if (ownerShare <= 0)
                    return 0.0;
                if (fixedPerSecond > 0)
                    return fixedPerSecond * ownerShare / Math.Max(0.01, Math.Min(share <= 0 ? 1.0 : share, 1.0));
                double averageMs = gate.AverageWorkMs;
                return averageMs <= 0 ? 0.0 : Math.Min(ownerShare, 1.0) * gate.Capacity * 1000.0 / averageMs;
            }
        }

        /// <summary>Takes one hash from the main budget.</summary>
        public bool TryTake() => TryTake(false);

        /// <summary>Takes one hash: from the main budget, or, for <paramref name="ownerAddress"/> (the account's owner is known to log in from this address), from the owner lane when the main budget is spent.</summary>
        public bool TryTake(bool ownerAddress)
        {
            lock (sync)
            {
                double perSecond = PerSecond;
                if (double.IsInfinity(perSecond))
                {
                    main.Last = now();
                    return true;
                }
                if (Take(main, perSecond))
                    return true;
                double lane = ownerAddress ? OwnerPerSecond : 0.0;
                return lane > 0 && Take(owner, lane);
            }
        }

        private bool Take(Lane l, double perSecond)
        {
            long t = now();
            double capacity = Math.Max(2.0, perSecond * Math.Max(0.5, burstSeconds));
            if (!l.Primed)
            {
                l.Tokens = capacity;
                l.Primed = true;
            }
            else
            {
                if (t > l.Last)
                    l.Tokens += (t - l.Last) * perSecond / 1000.0;
                l.Tokens = Math.Min(l.Tokens, capacity);
            }
            l.Last = t;
            if (l.Tokens < 1.0)
                return false;
            l.Tokens -= 1.0;
            return true;
        }
    }

    /// <summary>The monotonic clock as an <see cref="IClock"/> (the default of the login throttle: its locks are intervals kept in memory).</summary>
    internal sealed class MonotonicIntervalClock : IClock
    {
        public static readonly MonotonicIntervalClock Instance = new MonotonicIntervalClock();
        public long NowMs => MonotonicClock.NowMs();
    }

    /// <summary>A delegate as an <see cref="IClock"/>.</summary>
    internal sealed class FuncClock : IClock
    {
        private readonly Func<long> f;

        public FuncClock(Func<long> f)
        {
            this.f = f ?? throw new ArgumentNullException(nameof(f));
        }

        public long NowMs => f();
    }

    public sealed class AccountPolicy
    {
        public int PasswordIterations = PasswordHasher.DefaultIterations;
        /// <summary>Anybody may make an account (off: accounts are made by the operator).</summary>
        public bool AllowRegistration = true;
        /// <summary>The pepper provider (see <see cref="IPepperProvider"/>). Without one the hashes are the weaker v1.</summary>
        public IPepperProvider Pepper = NoPepper.Instance;
        /// <summary>Refuse to run without a pepper (a server that faces players should set this).</summary>
        public bool RequirePepper;
        /// <summary>
        /// Caps the CPU that password hashing can use. Mandatory: when null the account service makes <see cref="HashingGate.CreateDefault"/> (half the cores, NO waiting queue: a hash that finds every slot busy
        /// answers "busy" at once instead of parking a thread) and stores it here.
        /// </summary>
        public HashingGate Gate;
        /// <summary>The share of the gate's capacity that registrations, logins and password changes TOGETHER may use (a token bucket in hashes per second derived from the measured cost of a hash: 0.8 = at most 80%). The rest stays free for the people already logged in. 0 = no global budget.</summary>
        public double GlobalHashShare = 0.8;
        /// <summary>Seconds' worth of the global hash budget that may be used in one burst.</summary>
        public double GlobalHashBurstSeconds = 2.0;
        /// <summary>A fixed global budget in hashes per second instead of one derived from the measured cost (0 = derive it). For tests and for operators who have measured their own machine.</summary>
        public double GlobalHashesPerSecond;
        /// <summary>
        /// Accounts one address may make per hour (0 = unlimited): the bucket holds this many and refills at this many an hour. Eight: a household of six, a classroom or a carrier's NAT shares one address and its members
        /// make their accounts within a few minutes of each other. (Every attempt that gets past the cheap checks spends one, so probing names is not free.) A PLACEHOLDER to calibrate.
        /// </summary>
        public int RegistrationsPerAddressPerHour = 8;
        /// <summary>A SHARED address (the connection guard has seen several accounts use it) pays 1 / this much per registration, so it may make this many times as many (the caller says it is shared).</summary>
        public int RegistrationSharedFactor = 4;
        /// <summary>The share of the gate's capacity reserved for logins from an address where the account's owner logged in before, on top of <see cref="GlobalHashShare"/> (see <see cref="HashBudget"/>). 0 = no owner lane.</summary>
        public double GlobalHashOwnerShare = 0.1;
        /// <summary>Accounts the whole server may be asked to make per minute (0 = unlimited): a ceiling against botnets. Split into a reserved and a best-effort share (see <see cref="RegistrationReservedShare"/>). A PLACEHOLDER to calibrate with the load test.</summary>
        public int RegistrationsPerMinute = 60;
        /// <summary>The part of <see cref="RegistrationsPerMinute"/> that only a request in good standing (a valid invitation code, or a network that has made few attempts lately) may use; the rest is best-effort for everybody. A PLACEHOLDER to calibrate with the load test.</summary>
        public double RegistrationReservedShare = 0.4;
        /// <summary>Accounts one NETWORK (an IPv4 /24, an IPv6 /48) may make per hour, in addition to <see cref="RegistrationsPerAddressPerHour"/> for the exact address (0 = unlimited): an attacker who rotates the low bits of an address is still one network. A PLACEHOLDER to calibrate.</summary>
        public int RegistrationsPerNetworkPerHour = 20;
        /// <summary>A network that has made at most this many registration attempts in the last ten minutes is "quiet" and may use the reserved share of the registration ceiling. A PLACEHOLDER to calibrate.</summary>
        public int QuietNetworkAttempts = 3;
        /// <summary>Password attempts (logins, registrations, password changes: each costs a slow hash) one address may make in a burst, then <see cref="HashAttemptsPerSecond"/> after it. 0 = unlimited.</summary>
        public int HashAttemptsBurst = 20;
        public double HashAttemptsPerSecond = 0.5;
        /// <summary>The lowest iteration count that is ever used, whatever <see cref="PasswordIterations"/> says (an asset saved long ago keeps its old number: a server sets this to 600,000). 0 = none.</summary>
        public int IterationFloor;

        public int EffectiveIterations => Math.Max(PasswordIterations, IterationFloor);

        // ------------------------------------------------------------------ resume (device) tokens (CH24). Every number is a PLACEHOLDER chosen for safety and to be calibrated, not a measurement.
        /// <summary>
        /// Issue resume tokens (a login that asks to be remembered gets one) and accept them. A token skips the password hashing, so a mass reconnect after a hub restart costs lookups only. Off: no token is ever issued
        /// or accepted and the wire is exactly as it was before tokens (the server then does not even advertise the feature).
        /// </summary>
        public bool ResumeTokens = true;
        /// <summary>How long a token lives after its last use (sliding: every use renews it). 30 days: a player who has not opened the game for a month types the password again; a stolen token dies by itself in about that time.</summary>
        public long ResumeTokenTtlMs = 30L * 24 * 60 * 60 * 1000;
        /// <summary>
        /// After a token is rotated the OLD one still works for this long, so a client whose answer was lost does not lock its owner out; the old token presented AFTER it is a replay (somebody holds a copy): every token of the account
        /// is revoked. Two minutes: a reconnect after a dropped answer takes seconds; a longer grace only helps a thief who has a copy.
        /// </summary>
        public long ResumeReplayGraceMs = 2 * 60 * 1000;
        /// <summary>What a token is bound to besides the account and its session generation: the SOURCE PREFIX it was issued to (an IPv4 /24, an IPv6 /48; hashed into the token's lookup key, never stored raw). Prefix: a stolen token is useless from another network.</summary>
        public TokenBinding TokenBinding = TokenBinding.Prefix;
        /// <summary>Resume attempts one address may make in a burst (each costs one indexed lookup, no hash), then <see cref="ResumeAttemptsPerSecond"/>. 30: a classroom or a carrier's NAT reconnecting together after a restart. 0 = unlimited.</summary>
        public int ResumeAttemptsBurst = 30;
        /// <summary>The steady rate of resume attempts per address. 2 a second: 7,200 an hour from one address is far more than any household, far less than a flood.</summary>
        public double ResumeAttemptsPerSecond = 2.0;
        /// <summary>Resume lookups per second the WHOLE server accepts (each is one indexed read): a distributed flood of junk tokens cannot make the database, or the work queue behind it, the thing honest players wait for. 0 = unlimited. A placeholder to calibrate with the load test.</summary>
        public double ResumeGlobalPerSecond = 1000;
        /// <summary>The part of <see cref="ResumeGlobalPerSecond"/> only addresses where somebody logged in recently may use (a remembered player on a known network is not shed by a flood of strangers).</summary>
        public double ResumeGlobalTrustedShare = 0.3;
        /// <summary>The source of the 128-bit tokens (null = the operating system's CSPRNG). A test supplies a deterministic one.</summary>
        public IRandomSource TokenRandom;

        // ------------------------------------------------------------------ guessing controls (CH24/CH26)
        /// <summary>
        /// While an account is under a DISTRIBUTED guess an address the owner never used may make one attempt per this long (a rate, a hard lock would be a lock the botnet holds for ever). 5 s: a botnet gets at most 720 guesses an hour at
        /// one account. HONESTY: the attempt is a SLOT that whoever asks first after it opens takes, the owner on a NEW device (no resume token, no known address) included; an attacker who polls fast with fresh addresses can hold every slot
        /// and keep that one player out for as long as the attack lasts (a seeded simulation of the throttle itself, not a measurement, shows it). A pure throttle cannot fix that: anything exclusive that anonymous callers contend for can be
        /// monopolised. What protects the owner is everything that does NOT go through the slot: a resume token (his other devices), the addresses his password was used from (a known address is never held by the address lock or this rate), the
        /// operator's password reset, and the operator ALERT (<see cref="LoginThrottle.AccountRateLimited"/>: the metric and the log line) that tells somebody while an account sits in this state.
        /// </summary>
        public long LockedAccountAttemptIntervalMs = 5_000;
        /// <summary>More than this many DISTINCT accounts failing from one source address within <see cref="SprayWindowMs"/> is password spraying. 10: a household or a classroom mistypes a few names; ten different accounts in ten minutes from one address is a script.</summary>
        public int SprayDistinctAccounts = 10;
        /// <summary>The window the distinct accounts are counted in (10 minutes).</summary>
        public long SprayWindowMs = 10 * 60_000;
        /// <summary>The first spraying penalty (the source is locked this long; every repeat within an hour doubles it up to the throttle's maximum). Two minutes: long enough to make a script slow, short enough that a shared address recovers.</summary>
        public long SprayBaseLockMs = 120_000;

        // ------------------------------------------------------------------ password list (CH25/CH26)
        /// <summary>
        /// An operator's list of passwords that may not be chosen, merged on top of the embedded 10,000 (one per line, at most 5 MB, compared ASCII-lower-cased). A file that cannot be read or is too large is a STARTUP problem
        /// (the service refuses to be made), never silently ignored. Empty = only the embedded list.
        /// </summary>
        public string PasswordListFile = "";

        /// <summary>The problems of this policy and the operator's notes, as self-check results (Fail = the server must not start with it). <paramref name="checkFile"/>: also read the operator's password list file.</summary>
        public List<CheckResult> Validate(bool checkFile = true)
        {
            var r = new List<CheckResult>();
            const string rt = "Accounts resume tokens";
            if (ResumeTokens)
            {
                if (ResumeTokenTtlMs < 60_000 || ResumeTokenTtlMs > 366L * 24 * 60 * 60 * 1000)
                    r.Add(CheckResult.Fail(rt, "the token lifetime is " + ResumeTokenTtlMs.ToString(System.Globalization.CultureInfo.InvariantCulture) + " ms", "Set ResumeTokenTtlMs between one minute and a year (30 days is the default)."));
                else if (ResumeReplayGraceMs < 0 || ResumeReplayGraceMs >= ResumeTokenTtlMs)
                    r.Add(CheckResult.Fail(rt, "the replay grace (" + ResumeReplayGraceMs.ToString(System.Globalization.CultureInfo.InvariantCulture) + " ms) must be at least 0 and shorter than the token lifetime", "Set ResumeReplayGraceMs to about two minutes."));
                else if (ResumeReplayGraceMs > 10 * 60_000)
                    r.Add(CheckResult.Warn(rt, "the replay grace is longer than ten minutes: a thief who copied a token keeps using the old one for that long", "Set ResumeReplayGraceMs to about two minutes."));
                else if (TokenBinding == TokenBinding.None)
                    r.Add(CheckResult.Warn(rt, "tokens are not bound to a network: a stolen token works from anywhere until its owner uses it again", "Keep TokenBinding = Prefix unless your players' addresses change constantly."));
                else
                    r.Add(CheckResult.Ok(rt, "lifetime " + (ResumeTokenTtlMs / 86_400_000L).ToString(System.Globalization.CultureInfo.InvariantCulture) + " days, replay grace " + (ResumeReplayGraceMs / 1000).ToString(System.Globalization.CultureInfo.InvariantCulture) + " s, bound to the " + TokenBinding));
                if (ResumeAttemptsBurst < 0 || ResumeAttemptsPerSecond < 0 || double.IsNaN(ResumeAttemptsPerSecond) || ResumeGlobalPerSecond < 0 || double.IsNaN(ResumeGlobalPerSecond)
                    || ResumeGlobalTrustedShare < 0 || ResumeGlobalTrustedShare > 1 || double.IsNaN(ResumeGlobalTrustedShare))
                    r.Add(CheckResult.Fail("Accounts resume budget", "a resume budget is negative or out of range", "Use 0 for unlimited or a positive burst and rate, and a trusted share between 0 and 1."));
            }
            else
                r.Add(CheckResult.Ok(rt, "off: no token is issued or accepted"));
            const string sp = "Accounts guessing controls";
            if (SprayDistinctAccounts < 1 || SprayWindowMs < 1000 || SprayBaseLockMs < 1000 || LockedAccountAttemptIntervalMs < 0)
                r.Add(CheckResult.Fail(sp, "a spraying or locked-account setting is out of range", "Use at least 1 account, a window and a lock of at least one second, and a non-negative interval."));
            else if (SprayBaseLockMs > LoginThrottle.DefaultMaxLockMs)
                r.Add(CheckResult.Fail(sp, "the first spraying lock is " + SprayBaseLockMs.ToString(System.Globalization.CultureInfo.InvariantCulture) + " ms, longer than the longest lock any counter applies (" + (LoginThrottle.DefaultMaxLockMs / 60_000).ToString(System.Globalization.CultureInfo.InvariantCulture) + " minutes)", "Use at most " + (LoginThrottle.DefaultMaxLockMs / 1000).ToString(System.Globalization.CultureInfo.InvariantCulture) + " seconds (two minutes is the default)."));
            else if (SprayDistinctAccounts > LoginThrottle.SprayRing - 1)
                r.Add(CheckResult.Warn(sp, SprayDistinctAccounts + " distinct accounts is more than the " + (LoginThrottle.SprayRing - 1) + " one source slot can count exactly: the limit is capped there", "Use " + (LoginThrottle.SprayRing - 1) + " or fewer."));
            else
                r.Add(CheckResult.Ok(sp, "more than " + SprayDistinctAccounts + " distinct accounts in " + (SprayWindowMs / 60_000) + " min from one source = a source penalty (first lock " + (SprayBaseLockMs / 1000) + " s); a locked account lets strangers try once per " + (LockedAccountAttemptIntervalMs / 1000) + " s"));
            if (checkFile)
            {
                const string pl = "Accounts password list";
                if (!BreachedPasswords.TryLoadWithOperatorFile(PasswordListFile, out PasswordBlocklist list, out string problem))
                    r.Add(CheckResult.Fail(pl, problem, "Fix the file named by the password list option, or remove the option: the server will not start with a weaker password policy than you asked for."));
                else if (!string.IsNullOrWhiteSpace(PasswordListFile) && list.OperatorEntries == 0)
                    r.Add(CheckResult.Warn(pl, "the operator's password list file adds NO entries (empty, only blank lines, or nothing that is new): the policy in force is the embedded " + BreachedPasswordData.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) + " only", "Put one password per line in the file (UTF-8), or remove the option."));
                else if (list.OperatorLinesDropped > 0)
                    r.Add(CheckResult.Warn(pl, list.OperatorLinesDropped.ToString(System.Globalization.CultureInfo.InvariantCulture) + " line(s) of the operator's password list file are longer than " + BreachedPasswords.MaxEntryChars.ToString(System.Globalization.CultureInfo.InvariantCulture) + " characters and were left out (" + list.OperatorEntries.ToString(System.Globalization.CultureInfo.InvariantCulture) + " entries were loaded)", "One password per line: split or remove the long lines."));
                else
                    r.Add(CheckResult.Ok(pl, BreachedPasswordData.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) + " embedded entries" + (string.IsNullOrWhiteSpace(PasswordListFile) ? "" : " + " + list.OperatorEntries.ToString(System.Globalization.CultureInfo.InvariantCulture) + " from the operator's file")));
            }
            return r;
        }

        /// <summary>The knobs and what they are for, one per line (what the doctor prints; no secret is ever in it).</summary>
        public string Describe()
        {
            var sb = new System.Text.StringBuilder();
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            void Line(string name, string value, string why) => sb.Append("  ").Append(name).Append(" = ").Append(value).Append("  (").Append(why).Append(")\n");
            sb.Append("Account policy (all numbers are PLACEHOLDERS to calibrate, not measurements)\n");
            Line("ResumeTokens", ResumeTokens ? "on" : "off", "a remembered device resumes without the password KDF");
            Line("ResumeTokenTtlMs", ResumeTokenTtlMs.ToString(inv), "sliding lifetime of a token; a stolen one dies by itself");
            Line("ResumeReplayGraceMs", ResumeReplayGraceMs.ToString(inv), "the old token still works this long after a rotation (a lost answer); later = theft evidence");
            Line("TokenBinding", TokenBinding.ToString(), "Prefix: bound to the IPv4 /24 or IPv6 /48 it was issued to");
            Line("ResumeAttemptsBurst / PerSecond", ResumeAttemptsBurst.ToString(inv) + " / " + ResumeAttemptsPerSecond.ToString("0.###", inv), "per-address budget of resume lookups (no hash)");
            Line("LockedAccountAttemptIntervalMs", LockedAccountAttemptIntervalMs.ToString(inv), "a stranger may try a locked account once per interval (a rate, not a lock); NOT a promise that the owner on a new device gets in against a determined poller: his token, his known addresses and the operator's reset do");
            Line("SprayDistinctAccounts", SprayDistinctAccounts.ToString(inv), "distinct accounts failing from one source in the window = spraying");
            Line("SprayWindowMs", SprayWindowMs.ToString(inv), "the window those accounts are counted in");
            Line("SprayBaseLockMs", SprayBaseLockMs.ToString(inv), "first source penalty; doubles per repeat");
            Line("PasswordListFile", string.IsNullOrWhiteSpace(PasswordListFile) ? "(none)" : PasswordListFile, "the operator's list on top of the embedded 10,000 (max 5 MB)");
            return sb.ToString();
        }

        /// <summary>Throws <see cref="InvalidOperationException"/> listing every Fail of <see cref="Validate"/> (what the service's constructor does; the operator's file is read there, once).</summary>
        public void ThrowIfInvalid(bool checkFile = false)
        {
            List<CheckResult> all = Validate(checkFile);
            var sb = new System.Text.StringBuilder();
            foreach (CheckResult c in all)
                if (c.Level == CheckLevel.Fail)
                    sb.Append("\n  - ").Append(c.Name).Append(": ").Append(c.Message).Append(" -> ").Append(c.Remedy);
            if (sb.Length > 0)
                throw new InvalidOperationException("The account policy is not valid:" + sb);
        }
    }

    /// <summary>What a resume token is bound to besides its account and the account's session generation.</summary>
    public enum TokenBinding
    {
        /// <summary>The source prefix (IPv4 /24, IPv6 /48) the token was issued to: from another network it is simply an unknown token.</summary>
        Prefix = 0,
        /// <summary>No network binding (the account and the session generation only).</summary>
        None = 1,
    }

    /// <summary>The ONLY failure code a client sees for a login or a resume besides a wait: the token (if any) is no use here, show the login form. Never says why.</summary>
    public enum LoginOutcome : byte
    {
        /// <summary>No code (a password login that failed carries its fixed text, as ever).</summary>
        None = 0,
        /// <summary>The resume token was refused (unknown, expired, revoked, replayed, bound elsewhere, another account's, the account banned: all look the same): ask for the password.</summary>
        NeedPassword = 1,
        /// <summary>Try again after <see cref="AccountResult.RetryAfterMs"/> (the address is throttled, the server is busy or the database is not reachable): says nothing about the token.</summary>
        Wait = 2,
    }

    public sealed class AccountResult
    {
        public bool Ok;
        public string Message = "";
        public AccountRecord Account;
        /// <summary>Wait this long before trying again (a locked account or address); 0 = no wait.</summary>
        public long RetryAfterMs;
        /// <summary>WHY it failed, as one of a few fixed words (a metric label, never text from a client): <c>busy</c>, <c>address</c>, <c>network</c>, <c>ceiling</c>, <c>invite</c>, <c>taken</c>, <c>closed</c>, <c>banned</c>, <c>throttle</c>, <c>invalid</c>, <c>unavailable</c>. Empty when not set.</summary>
        public string Reason = "";
        /// <summary>The account exists (a login failed on its PASSWORD, or the account is banned): the name the caller was given is a real account name, so a log line may show it. False when it is not known to exist.</summary>
        public bool AccountExists;
        /// <summary>What the SERVER'S LOG may say about a refusal but the client never sees (the ban reason an operator wrote, for instance). Never sent.</summary>
        public string Evidence = "";
        /// <summary>The client-visible failure CODE of a resume (and of a login that must wait); <see cref="LoginOutcome.None"/> for a success and for an ordinary wrong password.</summary>
        public LoginOutcome Outcome;
        /// <summary>The NEW resume token (16 bytes) to hand to the client INSIDE the secure channel (a login that asked to be remembered, or a resume that rotated it); null otherwise. A secret: never logged, never in an audit row or a metric; the caller zeroes it after sending.</summary>
        public byte[] ResumeToken;
        /// <summary>The stored lookup key of <see cref="ResumeToken"/> (the SHA-256 the database holds, not the token): what a logout revokes. Not a secret that opens anything, but still never logged.</summary>
        public string DeviceKey = "";
        /// <summary>A resume presented a token that had been replaced (rotated away beyond the grace, confirmed away, or replaced by a grace re-issue): somebody holds a copy. That device's tokens have been revoked.</summary>
        public bool Replayed;
        /// <summary>For a password change or "log out everywhere": the account's NEW session generation (the session that asked stays, and must adopt it). 0 = not set.</summary>
        public long SessionGen;

        public static AccountResult Fail(string message, long retryAfterMs = 0, string reason = "") => new AccountResult { Ok = false, Message = message, RetryAfterMs = retryAfterMs, Reason = reason ?? "" };
    }

    /// <summary>
    /// Registering and logging in. Wrong name and wrong password look the same (and cost the same time), failures are
    /// throttled per account+address, per address and per account, passwords are only ever stored hashed (with a pepper when one is configured).
    /// Thread-safe: password hashing is slow by design, so a server calls these off its main thread; the <see cref="AccountPolicy.Gate"/> bounds how many hash at once.
    /// </summary>
    public sealed partial class AccountService
    {
        private readonly ICharacterDatabase db;
        private readonly IClock clock;
        private readonly AccountPolicy policy;
        private readonly LoginThrottle throttle;
        private readonly KeyedRateLimiter<string> registrationsPerAddress;
        private readonly KeyedRateLimiter<string> registrationsPerNetwork;
        private readonly KeyedRateLimiter<string> quietNetworks;
        private readonly RegistrationCeiling registrationCeiling;
        private readonly KeyedRateLimiter<string> hashBudget;
        private readonly HashBudget globalHashes;
        private readonly KeyedRateLimiter<string> resumeBudget;
        private readonly TokenBucket resumeGlobalOpen;
        private readonly TokenBucket resumeGlobalTrusted;
        private readonly PasswordBlocklist blocklist;
        private readonly IRandomSource tokenRandom;
        private string decoy;
        private int minScheme;
        private int pepperStateReady; // 1 once the pepper check / minimum scheme / wrapping were settled (a database that was down at construction settles it at the first password operation)
        private string pepperFault;
        private readonly object pepperGate = new object();
        private int iterationsSeen;
        private int telemetryAttached;
        private ICounter resumesOk = NoCounter.Instance;
        private ICounter resumesNeedPassword = NoCounter.Instance;
        private ICounter resumesWait = NoCounter.Instance;
        private ICounter resumeReplays = NoCounter.Instance;
        private ICounter tokensIssued = NoCounter.Instance;
        private ICounter sprayPenalties = NoCounter.Instance;

        /// <summary>A counter that counts nothing (what the service holds until <see cref="AttachTelemetry"/> gives it real ones).</summary>
        private sealed class NoCounter : ICounter
        {
            public static readonly NoCounter Instance = new NoCounter();

            public void Inc(double by = 1.0)
            {
            }
        }

        public AccountPolicy Policy => policy;
        /// <summary>The password list in force (the embedded 10,000 plus the operator's file).</summary>
        public PasswordBlocklist PasswordList => blocklist;
        public LoginThrottle Throttle => throttle;
        /// <summary>The global budget that registrations, logins and password changes draw on (see <see cref="AccountPolicy.GlobalHashShare"/>).</summary>
        public HashBudget GlobalHashBudget => globalHashes;

        /// <param name="clock">The clock for what is WRITTEN to the database (a last-login time): the wall clock. Null = the system clock.</param>
        /// <param name="intervalClockMs">The clock for every limiter, throttle and budget here (they are intervals that live in memory). Null = the MONOTONIC clock, unless a test injected a <paramref name="clock"/> of its own
        /// (anything but the system clock): then that clock drives the limiters too, so one manual clock steps everything.</param>
        public AccountService(ICharacterDatabase db, IClock clock = null, AccountPolicy policy = null, LoginThrottle throttle = null, Func<long> intervalClockMs = null)
        {
            this.db = db ?? throw new ArgumentNullException(nameof(db));
            this.clock = clock ?? SystemClock.Instance;
            this.policy = policy ?? new AccountPolicy();
            if (this.policy.RequirePepper && (this.policy.Pepper == null || !this.policy.Pepper.HasPepper))
                throw new InvalidOperationException("This server requires a password pepper (set SM_PASSWORD_PEPPER) and none is configured.");
            if (this.policy.Gate == null)
                this.policy.Gate = HashingGate.CreateDefault(); // the gate is mandatory: hashing is never unbounded
            this.policy.ThrowIfInvalid(false);
            if (!BreachedPasswords.TryLoadWithOperatorFile(this.policy.PasswordListFile, out blocklist, out string listProblem))
                throw new InvalidOperationException("The password list file cannot be used: " + listProblem + " (the server does not start with a weaker password policy than the one configured).");
            tokenRandom = this.policy.TokenRandom ?? SystemRandom.Instance;
            Func<long> now = intervalClockMs ?? (this.clock is SystemClock ? MonotonicClock.Source : (Func<long>)(() => this.clock.NowMs));
            bool ownThrottle = throttle == null;
            this.throttle = throttle ?? new LoginThrottle(new FuncClock(now));
            if (ownThrottle)
            {
                this.throttle.LockedAccountAttemptIntervalMs = this.policy.LockedAccountAttemptIntervalMs;
                this.throttle.SprayDistinctAccounts = this.policy.SprayDistinctAccounts;
                this.throttle.SprayWindowMs = this.policy.SprayWindowMs;
                this.throttle.SprayBaseLockMs = this.policy.SprayBaseLockMs;
            }
            resumeBudget = new KeyedRateLimiter<string>(Math.Max(1, this.policy.ResumeAttemptsBurst), Math.Max(0.001, this.policy.ResumeAttemptsPerSecond), 100_000, now);
            if (this.policy.ResumeGlobalPerSecond > 0)
            {
                double trustedRate = this.policy.ResumeGlobalPerSecond * Math.Max(0.0, Math.Min(1.0, this.policy.ResumeGlobalTrustedShare));
                double openRate = this.policy.ResumeGlobalPerSecond - trustedRate;
                resumeGlobalOpen = openRate > 0 ? new TokenBucket(Math.Max(2.0, openRate * 5.0), openRate, now) : null;
                resumeGlobalTrusted = trustedRate > 0 ? new TokenBucket(Math.Max(2.0, trustedRate * 5.0), trustedRate, now) : null;
            }
            registrationsPerAddress = new KeyedRateLimiter<string>(Math.Max(1, this.policy.RegistrationsPerAddressPerHour), Math.Max(1, this.policy.RegistrationsPerAddressPerHour) / 3600.0, 50_000, now);
            registrationsPerNetwork = new KeyedRateLimiter<string>(Math.Max(1, this.policy.RegistrationsPerNetworkPerHour), Math.Max(1, this.policy.RegistrationsPerNetworkPerHour) / 3600.0, 50_000, now);
            quietNetworks = new KeyedRateLimiter<string>(Math.Max(1, this.policy.QuietNetworkAttempts), Math.Max(1, this.policy.QuietNetworkAttempts) / 600.0, 50_000, now);
            registrationCeiling = new RegistrationCeiling(Math.Max(1, this.policy.RegistrationsPerMinute), this.policy.RegistrationReservedShare, now);
            hashBudget = new KeyedRateLimiter<string>(Math.Max(1, this.policy.HashAttemptsBurst), Math.Max(0.001, this.policy.HashAttemptsPerSecond), 100_000, now);
            globalHashes = new HashBudget(this.policy.Gate, this.policy.GlobalHashShare, this.policy.GlobalHashBurstSeconds, this.policy.GlobalHashesPerSecond, now, this.policy.GlobalHashOwnerShare);
            try
            {
                EnforcePepperState();
                pepperStateReady = 1;
            }
            catch (DbUnavailableException)
            {
                // the database is down right now: nothing that hashes or checks a password runs until the pepper state is settled (PepperGate), so a weaker scheme is never used meanwhile
            }
        }

        /// <summary>Admission control BEFORE the expensive hash: one source may only start so many password attempts (each costs the server a slow hash whether or not the password is right).</summary>
        private bool Admit(string remoteKey) => policy.HashAttemptsBurst <= 0 || remoteKey == null || hashBudget.TryTake(remoteKey);

        /// <summary>
        /// Connects the counters this service owns to a metrics sink and tells <paramref name="onSprayPenalty"/> (with the source's address key) each time the spraying counter penalises a source; the first call wins, the
        /// others are ignored (every session handler calls it, whichever gateway made it: the local one or the hub's).
        /// </summary>
        public void AttachTelemetry(IMetrics metrics, Action<string> onSprayPenalty = null, Action<string> onAccountRateLimited = null)
        {
            if (metrics == null || Interlocked.CompareExchange(ref telemetryAttached, 1, 0) != 0)
                return;
            resumesOk = metrics.Counter("sm_account_resumes_total{result=\"ok\"}", "Resume-token logins, by result");
            resumesNeedPassword = metrics.Counter("sm_account_resumes_total{result=\"need_password\"}", "Resume-token logins, by result");
            resumesWait = metrics.Counter("sm_account_resumes_total{result=\"wait\"}", "Resume-token logins, by result");
            resumeReplays = metrics.Counter("sm_account_resume_replays_total", "Resume tokens presented again after they were replaced (a copy exists): that device's tokens were revoked and the account's live sessions ended");
            tokensIssued = metrics.Counter("sm_account_tokens_issued_total", "Resume tokens issued to remembered logins");
            sprayPenalties = metrics.Counter("sm_account_spray_penalties_total", "Source addresses penalised for failing with many distinct accounts");
            ICounter rateLimited = metrics.Counter("sm_account_rate_limited_total", "Accounts that entered the rate-limited state of a distributed guess");
            throttle.AccountRateLimited += accountKey =>
            {
                rateLimited.Inc();
                try
                {
                    onAccountRateLimited?.Invoke(accountKey);
                }
                catch (Exception)
                {
                }
            };
            throttle.SprayPenaltyApplied += address =>
            {
                sprayPenalties.Inc();
                try
                {
                    onSprayPenalty?.Invoke(address);
                }
                catch (Exception)
                {
                }
            };
        }

        private static AccountResult TooMany() => AccountResult.Fail("Too many attempts from here: wait a moment.", 10_000, "address");

        /// <summary>
        /// Runs a hash for a CLIENT-triggered request: false at once (the caller answers "busy") when every slot of the gate is taken. It never waits: a thread parked for a slot is a thread an attacker can hold.
        /// </summary>
        private bool Hashing<T>(Func<T> work, out T result) => policy.Gate.TryRun(work, out result);

        /// <summary>
        /// The database could not be reached. The CLIENT is told a fixed sentence (an exception's text can name a host, a table or a connection detail); the text stays in <see cref="AccountResult.Evidence"/> for the server's log.
        /// (The operator's own tools, which see the exception text, call the database through <see cref="SetPasswordByOperator"/> and keep it.)
        /// </summary>
        private static AccountResult Unavailable(Exception e) => new AccountResult { Ok = false, Message = "The account database is not available: try again in a moment.", Reason = "unavailable", Evidence = e == null ? "" : e.GetType().Name + ": " + e.Message };

        private static AccountResult Busy() => AccountResult.Fail("The server is busy: try again in a moment.", 2000, "busy");

        /// <summary>
        /// The short reference a banned player is shown (<c>ref 7F3A</c>): four hex digits of the SHA-256 of the account id. The operator finds the evidence (the reason, who banned and when) under the same reference
        /// in the server's log; the client learns nothing but the reference. Not a secret and not reversible in any useful way.
        /// </summary>
        public static string BanReference(string accountId)
        {
            using (SHA256 h = SHA256.Create())
            {
                byte[] d = h.ComputeHash(Encoding.UTF8.GetBytes(accountId ?? ""));
                return Hex.Encode(d, 0, 2).ToUpperInvariant();
            }
        }

        private static AccountResult Banned(AccountRecord a)
        {
            string reference = BanReference(a.Id);
            return new AccountResult
            {
                Ok = false,
                Message = "This account is banned (ref " + reference + ").",
                Reason = "banned",
                Evidence = "banned ref=" + reference + " reason=" + (string.IsNullOrEmpty(a.BanReason) ? "(none)" : a.BanReason),
            };
        }

        /// <summary>
        /// The same hash is made for a name that does not exist, so that a wrong name and a wrong password cost the same time. Made lazily INSIDE a hashing slot by whichever request needs it first (a few
        /// concurrent first requests may each make one: harmless, and nothing waits for a lock).
        /// </summary>
        private string DecoyHash()
        {
            string d = Volatile.Read(ref decoy);
            if (d != null)
                return d;
            d = PasswordHasher.Hash("decoy-password-that-nobody-knows", policy.EffectiveIterations, policy.Pepper);
            Interlocked.CompareExchange(ref decoy, d, null);
            return Volatile.Read(ref decoy);
        }




        /// <summary>
        /// A stranger makes an account. In this order, CHEAPEST FIRST, and nothing is hashed until every cheap check has passed: (1) the switch, the name and password rules (no budget is spent: they say nothing
        /// about who exists); (2) the address's wrong-password lock and its hash-attempt budget; (3) the registration budgets of the exact address AND of its network (/24 for IPv4, /48 for IPv6): EVERY attempt that
        /// gets here spends them, whatever becomes of it, so probing names or invitation codes is not free; (4) the invitation code when <paramref name="invites"/> is given (the server is in "invite code required" mode: a
        /// null book means open registration, a book without the code means refused); (5) the name is looked up (one indexed read) and a taken name is answered with the same text as ever, WITHOUT using the
        /// server-wide ceiling or the hash budget; (6) the server-wide ceiling (a reserved and a best-effort share: <see cref="RegistrationCeiling"/>); (7) the global hash budget; (8) the hashing gate: a slot or "busy",
        /// never a wait. A refusal for budget or busy reasons is "busy" or a "try later": it never starts a hash.
        /// <para>The name oracle is rate limited, not removed: a taken name answers faster than a free one (it skips the hash), and an address gets only <see cref="AccountPolicy.RegistrationsPerAddressPerHour"/> such
        /// answers an hour.</para>
        /// </summary>
        /// <param name="inviteCode">What the client typed (ignored when <paramref name="invites"/> is null).</param>
        /// <param name="invites">The operator's codes, or null for open registration.</param>
        /// <param name="sharedAddress">The connection guard has seen several accounts use this address (a household, a classroom, a carrier's NAT): it pays a fraction of a registration (<see cref="AccountPolicy.RegistrationSharedFactor"/>).</param>
        public AccountResult Register(string name, string password, string remoteKey, string inviteCode = null, InviteCodeBook invites = null, bool sharedAddress = false)
        {
            AccountResult notReady = PepperGate();
            if (notReady != null)
                return notReady;
            if (!policy.AllowRegistration)
                return AccountResult.Fail("New accounts are made by the server's operator.", 0, "closed");
            if (!NameRules.IsValidAccountName(name, out string reason))
                return AccountResult.Fail(reason, 0, "invalid");
            if (!PasswordRules.IsAcceptable(name, password, blocklist, out reason))
                return AccountResult.Fail(reason, 0, "invalid");
            long wait = throttle.RetryAfterMs(null, remoteKey);
            if (wait > 0)
                return AccountResult.Fail("Too many attempts from here: wait a moment.", wait, "throttle");
            if (!Admit(remoteKey))
                return TooMany();
            string network = remoteKey == null ? null : AddressKey.CoarseOfKey(remoteKey);
            double addressCost = sharedAddress ? 1.0 / Math.Max(1, policy.RegistrationSharedFactor) : 1.0;
            if (policy.RegistrationsPerAddressPerHour > 0 && remoteKey != null && !registrationsPerAddress.TryTake(remoteKey, addressCost))
                return AccountResult.Fail("Too many accounts were made from here recently: try again later.", RealWaitMs(registrationsPerAddress.RetryAfterMs(remoteKey, addressCost)), "address");
            if (policy.RegistrationsPerNetworkPerHour > 0 && network != null && !registrationsPerNetwork.TryTake(network))
                return AccountResult.Fail("Too many accounts were made from this network recently: try again later.", RealWaitMs(registrationsPerNetwork.RetryAfterMs(network)), "network");
            bool quiet = network == null || quietNetworks.TryTake(network); // counts this attempt: a network that keeps trying is not quiet
            long ticket = 0;
            bool vouched = false;
            if (invites != null)
            {
                ticket = invites.TryUse(inviteCode);
                if (ticket == 0)
                    return AccountResult.Fail("A valid invitation code is needed to make an account here.", 0, "invite");
                vouched = true;
            }
            AccountResult result = RegisterAfterBudgets(name, password, quiet || vouched);
            if (!result.Ok && invites != null)
                invites.Refund(ticket); // the code was not used up by a registration that did not happen
            if (result.Ok && remoteKey != null)
                throttle.Registered(NameRules.Key(name), remoteKey); // the person who chose the password is at the owner's address
            return result;
        }

        /// <summary>The wait a client is told: what the bucket really needs (at least a second, at most an hour: nobody is told to wait for ever).</summary>
        private static long RealWaitMs(long ms) => Math.Max(1_000, Math.Min(3_600_000, ms));

        private AccountResult RegisterAfterBudgets(string name, string password, bool goodStanding)
        {
            try
            {
                if (db.FindAccountByName(name) != null)
                    return AccountResult.Fail("That account name is taken.", 0, "taken"); // one indexed read: no hash, no share of the ceiling
            }
            catch (DbUnavailableException e)
            {
                return Unavailable(e);
            }
            if (policy.RegistrationsPerMinute > 0 && !registrationCeiling.TryTake(goodStanding))
                return AccountResult.Fail("Too many new accounts at this moment: try again in a minute.", 30_000, "ceiling");
            if (!globalHashes.TryTake())
                return Busy(); // the share of the gate that strangers may use is spent: the hash is not started
            return Create(name, password, false);
        }

        /// <summary>
        /// An account made by the operator (the editor's Create Account window, a tool): the registration switch of the policy does not
        /// apply (that is what lets a closed server have accounts at all), the rules for names and passwords do. Nothing a client can
        /// reach calls this.
        /// </summary>
        public AccountResult CreateByOperator(string name, string password)
        {
            AccountResult notReady = PepperGate();
            if (notReady != null)
                return notReady;
            if (!NameRules.IsValidAccountName(name, out string reason))
                return AccountResult.Fail(reason);
            if (!PasswordRules.IsAcceptable(name, password, blocklist, out reason))
                return AccountResult.Fail(reason);
            return Create(name, password, true);
        }

        /// <param name="operatorTool">The operator's tool is waiting for the answer and nobody can flood it: it WAITS for a hashing slot (<see cref="HashingGate.RunBlocking"/>) instead of being told "busy".</param>
        private AccountResult Create(string name, string password, bool operatorTool)
        {
            string hash;
            if (operatorTool)
                hash = policy.Gate.RunBlocking(() => PasswordHasher.Hash(password, policy.EffectiveIterations, policy.Pepper));
            else if (!Hashing(() => PasswordHasher.Hash(password, policy.EffectiveIterations, policy.Pepper), out hash))
                return Busy();
            DbResult<AccountRecord> r;
            try
            {
                r = db.CreateAccount(name, hash, clock.NowMs);
            }
            catch (DbUnavailableException e)
            {
                return Unavailable(e);
            }
            if (!r.IsOk)
                return AccountResult.Fail(r.Status == DbStatus.Exists ? "That account name is taken." : r.Message, 0, r.Status == DbStatus.Exists ? "taken" : "invalid");
            return new AccountResult { Ok = true, Account = r.Value, Message = "Account created." };
        }

        /// <param name="sharedAddress">The connection guard says this address is shared (a household, a classroom, a carrier's NAT): the spraying counter tolerates more distinct accounts from it.</param>
        /// <param name="remember">The player asked to be remembered on this device: on success a resume token is issued (<see cref="AccountResult.ResumeToken"/>) when <see cref="AccountPolicy.ResumeTokens"/> is on.</param>
        public AccountResult Login(string name, string password, string remoteKey, bool sharedAddress = false, bool remember = false)
        {
            AccountResult notReady = PepperGate();
            if (notReady != null)
                return notReady;
            string key = NameRules.Key(name);
            long wait = throttle.RetryAfterMs(key, remoteKey);
            if (wait > 0)
                return AccountResult.Fail("Too many wrong passwords: try again in " + Math.Max(1, (wait + 999) / 1000) + " s.", wait);
            if (!Admit(remoteKey))
                return TooMany();
            if (!globalHashes.TryTake(throttle.IsKnownAddress(key, remoteKey)))
                return Busy();
            AccountRecord a;
            try
            {
                a = string.IsNullOrEmpty(key) ? null : db.FindAccountByName(name);
            }
            catch (DbUnavailableException e)
            {
                return Unavailable(e);
            }
            // The same work whether or not the account exists.
            string stored = a != null ? a.PasswordHash : null;
            if (!Hashing(() => CheckPassword(password, stored), out int verdict))
                return Busy();
            bool ok = verdict != 0;
            if (a == null || !ok)
            {
                throttle.Failed(key, remoteKey, sharedAddress);
                AccountResult wrong = AccountResult.Fail("Wrong account name or password.");
                wrong.AccountExists = a != null; // (for the server's log only: the client's answer is the same for a name that does not exist)
                return wrong;
            }
            if (a.IsBannedAt(clock.NowMs))
            {
                AccountResult banned = Banned(a); // a short reference for the player; the evidence stays in the server's log
                banned.AccountExists = true;
                return banned;
            }
            throttle.Succeeded(key, remoteKey);
            try
            {
                string upgraded = null;
                if (verdict == 2 || PasswordHasher.NeedsUpgrade(a.PasswordHash, policy.EffectiveIterations, policy.Pepper)) // (2: a hash made before passwords were canonicalised: made again in the canonical form)
                    Hashing(() => PasswordHasher.Hash(password, policy.EffectiveIterations, policy.Pepper), out upgraded);
                db.UpdateAccount(a.Id, null, clock.NowMs, null, null);
                // The new hash is made from the password that was just checked against the hash read at the start of this login. It replaces that hash ONLY (compare and set): had the owner changed the password in the
                // meantime (this login may be an old password's holder racing the change) a plain write would put the OLD password back.
                if (upgraded != null)
                    db.ReplacePasswordHash(a.Id, a.PasswordHash, upgraded);
            }
            catch (DbUnavailableException)
            {
                // the login itself stands; the bookkeeping is tried again at the next one
            }
            var result = new AccountResult { Ok = true, Account = a, Message = "Welcome." };
            if (remember)
                IssueResumeToken(a, remoteKey, result);
            return result;
        }

        /// <summary>
        /// The owner changes the password: the current one must be right (and is throttled like a login), the new one must pass the rules and differ.
        /// </summary>
        public AccountResult ChangePassword(string accountId, string oldPassword, string newPassword, string remoteKey)
        {
            AccountResult notReady = PepperGate();
            if (notReady != null)
                return notReady;
            AccountRecord a;
            try
            {
                a = db.GetAccount(accountId);
            }
            catch (DbUnavailableException e)
            {
                return Unavailable(e);
            }
            if (a == null)
                return AccountResult.Fail("That account does not exist.");
            string key = NameRules.Key(a.Name);
            long wait = throttle.RetryAfterMs(key, remoteKey);
            if (wait > 0)
                return AccountResult.Fail("Too many wrong passwords: try again in " + Math.Max(1, (wait + 999) / 1000) + " s.", wait);
            if (!PasswordRules.IsAcceptable(a.Name, newPassword, blocklist, out string reason))
                return AccountResult.Fail(reason);
            if (!Admit(remoteKey))
                return TooMany();
            if (!globalHashes.TryTake())
                return Busy();
            if (!Hashing(() => CheckPassword(oldPassword, a.PasswordHash) != 0, out bool ok))
                return Busy();
            if (!ok)
            {
                throttle.Failed(key, remoteKey);
                return AccountResult.Fail("The current password is wrong.");
            }
            if (string.Equals(PasswordHasher.Canonical(oldPassword), PasswordHasher.Canonical(newPassword), StringComparison.Ordinal))
                return AccountResult.Fail("The new password must be different.");
            if (!Hashing(() => PasswordHasher.Hash(newPassword, policy.EffectiveIterations, policy.Pepper), out string hash))
                return Busy();
            long newGeneration = 0;
            try
            {
                // Every session and every resume token made under the old password dies FIRST (a new session generation): if the password write then fails the owner is logged out
                // everywhere without a changed password (safe), never the other way round (a changed password with tokens that still work).
                DbResult<long> bump = db.BumpSessionGen(a.Id, clock.NowMs, "password changed");
                if (!bump.IsOk)
                    return AccountResult.Fail("The password could not be changed.");
                newGeneration = bump.Value;
                if (db.UpdateAccount(a.Id, hash, null, null, null) != DbStatus.Ok)
                    return AccountResult.Fail("The password could not be changed.");
                // ... and once more AFTER the new hash is in: a login that read the account between the first bump and the write saw the NEW generation with the OLD hash, checked the old password against it and would be
                // let through with a token stamped with a generation nobody bumped again. This bump moves the generation past everything such a login saw (see IssueResumeToken).
                newGeneration = BumpAgain(a.Id, "password changed", newGeneration);
            }
            catch (DbUnavailableException e)
            {
                return Unavailable(e);
            }
            throttle.Succeeded(key, remoteKey);
            return new AccountResult { Ok = true, Account = a, Message = "Password changed.", SessionGen = newGeneration };
        }

        /// <summary>The second bump of a password change or reset (after the new hash is stored). Returns the generation now in force, or <paramref name="fallback"/> when the database refused (the first bump already voided every old token).</summary>
        private long BumpAgain(string accountId, string reason, long fallback)
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                try
                {
                    DbResult<long> again = db.BumpSessionGen(accountId, clock.NowMs, reason);
                    if (again.IsOk)
                        return again.Value;
                }
                catch (DbUnavailableException)
                {
                }
            }
            return fallback;
        }

        /// <summary>The operator sets a new password for an account (a forgotten password: there is no e-mail reset). Rules apply; nothing a client can reach calls this.</summary>
        public AccountResult SetPasswordByOperator(string name, string newPassword)
        {
            AccountResult notReady = PepperGate();
            if (notReady != null)
                return notReady;
            AccountRecord a;
            try
            {
                a = db.FindAccountByName(name);
            }
            catch (DbUnavailableException e)
            {
                return AccountResult.Fail("The account database is not available: " + e.Message);
            }
            if (a == null)
                return AccountResult.Fail("That account does not exist.");
            if (!PasswordRules.IsAcceptable(a.Name, newPassword, blocklist, out string reason))
                return AccountResult.Fail(reason);
            string hash = policy.Gate.RunBlocking(() => PasswordHasher.Hash(newPassword, policy.EffectiveIterations, policy.Pepper)); // an operator's tool waits for a slot
            try
            {
                // as in ChangePassword: the old sessions and resume tokens die first (an operator's reset is exactly when somebody else may hold them)
                if (!db.BumpSessionGen(a.Id, clock.NowMs, "operator password reset").IsOk)
                    return AccountResult.Fail("The password could not be set.");
                if (db.UpdateAccount(a.Id, hash, null, null, null) != DbStatus.Ok)
                    return AccountResult.Fail("The password could not be set.");
                BumpAgain(a.Id, "operator password reset", 0); // after the hash, for the reason given in ChangePassword
            }
            catch (DbUnavailableException e)
            {
                return AccountResult.Fail("The account database is not available: " + e.Message);
            }
            RaiseSessionsRevoked(a.Id, "operator_reset"); // the account may have been taken: whoever is logged in with the old password is out now, not at their next login
            return new AccountResult { Ok = true, Account = a, Message = "Password set." };
        }

        /// <summary>
        /// Raised (on the calling thread, outside every lock of the service) when EVERY live session of an account must end now: an operator's password reset, a ban, "end all sessions", the detection of a stolen token.
        /// The gateway that holds the sessions (<see cref="AccountSessions"/>) ends them; a hub that runs in another process from the operator's console is reached by the sessions' own revalidation instead (see the session handler).
        /// Arguments: the account id and a fixed word for why (<c>operator_reset</c>, <c>banned</c>, <c>sessions_revoked</c>, <c>token_theft</c>). A subscriber that throws is isolated.
        /// </summary>
        public event Action<string, string> SessionsRevoked;

        private void RaiseSessionsRevoked(string accountId, string reason)
        {
            try
            {
                SessionsRevoked?.Invoke(accountId, reason);
            }
            catch (Exception)
            {
                // a subscriber must never turn a revocation into a failure
            }
        }

        /// <summary>The operator bans an account (<paramref name="untilMs"/> 0 = for good): every session and resume token is void and every LIVE session ends now. The player is shown a reference only.</summary>
        public AccountResult BanByOperator(string name, long untilMs, string reason, string operatorId)
        {
            try
            {
                AccountRecord a = db.FindAccountByName(name);
                if (a == null)
                    return AccountResult.Fail("That account does not exist.");
                DbResult<BanInfo> ban = db.BanAccount(a.Id, untilMs, reason, clock.NowMs, operatorId);
                if (!ban.IsOk)
                    return AccountResult.Fail(ban.Message);
                RaiseSessionsRevoked(a.Id, "banned");
                return new AccountResult { Ok = true, Account = a, Message = "Banned (ref " + BanReference(a.Id) + ")." };
            }
            catch (DbUnavailableException e)
            {
                return AccountResult.Fail("The account database is not available: " + e.Message);
            }
        }

        /// <summary>The operator lifts a ban. The account logs in again with its password (the ban voided every resume token and session when it was made). Audited under the operator's name.</summary>
        public AccountResult UnbanByOperator(string name, string operatorId)
        {
            try
            {
                AccountRecord a = db.FindAccountByName(name);
                if (a == null)
                    return AccountResult.Fail("That account does not exist.");
                if (!a.Banned)
                    return AccountResult.Fail("That account is not banned.");
                DbStatus status = db.UnbanAccount(a.Id, clock.NowMs, operatorId);
                if (status != DbStatus.Ok)
                    return AccountResult.Fail("The ban could not be lifted (" + status + ").");
                return new AccountResult { Ok = true, Account = a, Message = "Ban lifted." };
            }
            catch (DbUnavailableException e)
            {
                return AccountResult.Fail("The account database is not available: " + e.Message);
            }
        }

        /// <summary>The operator ends every session and resume token of an account (an incident): live sessions end now.</summary>
        public AccountResult EndSessionsByOperator(string name, string reason)
        {
            try
            {
                AccountRecord a = db.FindAccountByName(name);
                if (a == null)
                    return AccountResult.Fail("That account does not exist.");
                if (!db.BumpSessionGen(a.Id, clock.NowMs, string.IsNullOrWhiteSpace(reason) ? "operator ended all sessions" : reason).IsOk)
                    return AccountResult.Fail("The sessions could not be ended.");
                RaiseSessionsRevoked(a.Id, "sessions_revoked");
                return new AccountResult { Ok = true, Account = a, Message = "All sessions ended." };
            }
            catch (DbUnavailableException e)
            {
                return AccountResult.Fail("The account database is not available: " + e.Message);
            }
        }

        /// <summary>
        /// A login without a password, for a developer's own machine (the quick local run): the account is made when it does not exist.
        /// The caller decides when this is allowed (settings, and only for connections from this machine).
        /// </summary>
        public AccountResult DevLogin(string name)
        {
            if (!NameRules.IsValidAccountName(name, out string reason))
                return AccountResult.Fail(reason);
            try
            {
                AccountRecord a = db.FindAccountByName(name);
                if (a == null)
                {
                    // an unguessable password: this account can only be entered through the dev login (or reset by the operator)
                    DbResult<AccountRecord> r = db.CreateAccount(name, PasswordHasher.Hash(Ids.New() + Ids.New(), PasswordHasher.MinIterations, policy.Pepper), clock.NowMs);
                    if (!r.IsOk && r.Status != DbStatus.Exists)
                        return AccountResult.Fail(r.Message);
                    a = r.IsOk ? r.Value : db.FindAccountByName(name);
                }
                if (a == null)
                    return AccountResult.Fail("The account could not be made.");
                if (a.IsBannedAt(clock.NowMs))
                    return Banned(a);
                db.UpdateAccount(a.Id, null, clock.NowMs, null, null);
                return new AccountResult { Ok = true, Account = a, Message = "Welcome." };
            }
            catch (DbUnavailableException e)
            {
                return Unavailable(e);
            }
        }
    }

    /// <summary>
    /// Signed, expiring tokens (HMAC-SHA-256): what one server gives a client to show another server, so a client moved between the city
    /// server and a dungeon host does not have to type its password again, and the second server can tell the first one issued it. A token
    /// names a purpose and a subject, expires, and cannot be altered or reused for another purpose.
    /// </summary>
    public sealed class TokenSigner
    {
        private readonly byte[] secret;

        public TokenSigner(byte[] secret)
        {
            if (secret == null || secret.Length < 16)
                throw new ArgumentException("A signing secret needs at least 16 bytes.", nameof(secret));
            this.secret = (byte[])secret.Clone();
        }

        public static byte[] NewSecret()
        {
            var b = new byte[32];
            using (RandomNumberGenerator rng = RandomNumberGenerator.Create())
                rng.GetBytes(b);
            return b;
        }

        public string Sign(string purpose, string subject, long expiresMs, string extra = "")
        {
            string payload = "v1|" + Clean(purpose) + "|" + Clean(subject) + "|" + expiresMs + "|" + Clean(extra);
            string body = Base64Url(Encoding.UTF8.GetBytes(payload));
            return body + "." + Base64Url(Mac(body));
        }

        public bool TryVerify(string token, string purpose, long nowMs, out string subject, out string extra)
        {
            subject = null;
            extra = null;
            if (string.IsNullOrEmpty(token) || token.Length > 2048)
                return false;
            int dot = token.IndexOf('.');
            if (dot <= 0 || dot == token.Length - 1)
                return false;
            string body = token.Substring(0, dot);
            byte[] given;
            try { given = FromBase64Url(token.Substring(dot + 1)); }
            catch (FormatException) { return false; }
            if (!ConstantTime.AreEqual(given, Mac(body)))
                return false;
            string payload;
            try { payload = Encoding.UTF8.GetString(FromBase64Url(body)); }
            catch (FormatException) { return false; }
            string[] parts = payload.Split('|');
            if (parts.Length != 5 || parts[0] != "v1" || parts[1] != Clean(purpose) || !long.TryParse(parts[3], out long expires) || expires < nowMs)
                return false;
            subject = parts[2];
            extra = parts[4];
            return true;
        }

        private byte[] Mac(string body)
        {
            using (var h = new HMACSHA256(secret))
                return h.ComputeHash(Encoding.UTF8.GetBytes(body));
        }

        private static string Clean(string s) => (s ?? "").Replace("|", "/");

        private static string Base64Url(byte[] data) => Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        private static byte[] FromBase64Url(string s)
        {
            s = s.Replace('-', '+').Replace('_', '/');
            switch (s.Length % 4)
            {
                case 2: s += "=="; break;
                case 3: s += "="; break;
                case 1: throw new FormatException("bad base 64");
            }
            return Convert.FromBase64String(s);
        }
    }
}
