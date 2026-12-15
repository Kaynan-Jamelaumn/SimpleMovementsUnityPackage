using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using GameNet.Security;

namespace GameNet.Persistence
{
    /// <summary>
    /// The operator's invitation codes: what a stranger must present to make an account while the server is in "invite code required" mode (<c>AccountSettings.InviteCodeRequired</c>), for a launch, a closed beta or a
    /// flood. The codes are chosen by the OPERATOR (<see cref="Add"/>; <see cref="NewCode"/> makes a strong one) and are kept only as keyed hashes (HMAC-SHA-256 under a key made when the book was created and
    /// never written anywhere), so a memory dump of the server shows no usable code. A presented code is checked against EVERY entry, with no early exit and a constant-time comparison for each: the time
    /// it takes does not say how many leading characters were right, nor which entry it nearly matched (only the NUMBER of entries, which is not a secret, shows).
    /// <para>A code may be unlimited or have a number of uses; a use is taken when the code is checked and given back (<see cref="Refund"/>) if the registration then fails for another reason.
    /// A code is case-insensitive and ignores spaces and hyphens, so <c>ab12-cd34</c> and <c>AB12CD34</c> are the same code. Thread-safe.</para>
    /// </summary>
    public sealed class InviteCodeBook
    {
        /// <summary>The longest code looked at (longer text cannot be a code and is refused without hashing it).</summary>
        public const int MaxCodeChars = 64;

        private sealed class Entry
        {
            public long Id;
            public byte[] Mac;
            public int UsesLeft; // -1 = unlimited
        }

        private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ"; // Crockford base32: no I, L, O, U

        private readonly object gate = new object();
        private readonly byte[] key = SystemRandom.Bytes(32);
        private readonly List<Entry> entries = new List<Entry>();
        private long nextId = 1;

        /// <summary>An empty book: with "invite code required" on and no code in it, nobody can register (fail closed).</summary>
        public InviteCodeBook()
        {
        }

        public int Count
        {
            get
            {
                lock (gate)
                    return entries.Count;
            }
        }

        /// <summary>A fresh random code: 20 characters of Crockford base32 (100 bits), written in four groups of five.</summary>
        public static string NewCode()
        {
            byte[] r = SystemRandom.Bytes(20);
            var sb = new StringBuilder(23);
            for (int i = 0; i < 20; i++)
            {
                if (i > 0 && i % 5 == 0)
                    sb.Append('-');
                sb.Append(Alphabet[r[i] & 31]);
            }
            return sb.ToString();
        }

        /// <summary>Adds a code (the operator's own choice or <see cref="NewCode"/>). <paramref name="maxUses"/> 0 = unlimited. False when the text is empty, too long, or already in the book.</summary>
        public bool Add(string code, int maxUses = 0)
        {
            string normal = Normalize(code);
            if (normal.Length == 0 || normal.Length > MaxCodeChars || maxUses < 0)
                return false;
            byte[] mac = Mac(normal);
            lock (gate)
            {
                foreach (Entry e in entries)
                    if (ConstantTime.AreEqual(e.Mac, mac))
                        return false;
                entries.Add(new Entry { Id = nextId++, Mac = mac, UsesLeft = maxUses == 0 ? -1 : maxUses });
                return true;
            }
        }

        /// <summary>Removes a code. False when it was not in the book.</summary>
        public bool Remove(string code)
        {
            string normal = Normalize(code);
            if (normal.Length == 0 || normal.Length > MaxCodeChars)
                return false;
            byte[] mac = Mac(normal);
            lock (gate)
            {
                for (int i = 0; i < entries.Count; i++)
                    if (ConstantTime.AreEqual(entries[i].Mac, mac))
                    {
                        entries.RemoveAt(i);
                        return true;
                    }
            }
            return false;
        }

        /// <summary>Is this a code in the book (with a use left)? Nothing is taken.</summary>
        public bool IsValid(string code) => Find(code, false) != 0;

        /// <summary>Checks a presented code and takes one use of it. Returns a ticket (non-zero) for <see cref="Refund"/>, or 0 when the code is wrong, used up or absent.</summary>
        public long TryUse(string code) => Find(code, true);

        /// <summary>Gives back the use that <see cref="TryUse"/> took (the registration it was for did not happen). A no-op for an unlimited code and for a code that was removed meanwhile.</summary>
        public void Refund(long ticket)
        {
            if (ticket == 0)
                return;
            lock (gate)
                foreach (Entry e in entries)
                    if (e.Id == ticket)
                    {
                        if (e.UsesLeft >= 0)
                            e.UsesLeft++;
                        return;
                    }
        }

        private long Find(string code, bool take)
        {
            string normal = Normalize(code);
            if (normal.Length == 0 || normal.Length > MaxCodeChars)
                return 0; // not a code; the length of what was typed is not a secret
            byte[] mac = Mac(normal);
            lock (gate)
            {
                Entry hit = null;
                foreach (Entry e in entries)
                {
                    bool same = ConstantTime.AreEqual(e.Mac, mac); // every entry is compared: no early exit
                    if (same && e.UsesLeft != 0)
                        hit = e;
                }
                if (hit == null)
                    return 0;
                if (take && hit.UsesLeft > 0)
                    hit.UsesLeft--;
                return hit.Id;
            }
        }

        private byte[] Mac(string normal)
        {
            using (var h = new HMACSHA256(key))
                return h.ComputeHash(Encoding.UTF8.GetBytes(normal));
        }

        /// <summary>Upper case, without spaces and hyphens. Anything that is not a letter or a digit makes the text not a code (it is returned empty).</summary>
        private static string Normalize(string code)
        {
            if (string.IsNullOrEmpty(code) || code.Length > 4 * MaxCodeChars)
                return "";
            var sb = new StringBuilder(code.Length);
            foreach (char c in code)
            {
                if (c == ' ' || c == '-')
                    continue;
                if ((c >= '0' && c <= '9') || (c >= 'A' && c <= 'Z'))
                    sb.Append(c);
                else if (c >= 'a' && c <= 'z')
                    sb.Append((char)(c - 32));
                else
                    return "";
            }
            return sb.ToString();
        }
    }

    /// <summary>
    /// The ceiling on how many accounts the WHOLE server makes per minute, split in two so that one flood cannot take all of it: a RESERVED share that only a request with a good standing may use (it presented a valid
    /// invitation code, or it comes from a network that has made few attempts lately), and a BEST-EFFORT share that anybody may use. A flood of strangers from busy networks empties the best-effort share and is then refused,
    /// while the people the reserved share is for still get through. Both buckets hold a minute's worth. The NUMBERS (60 a minute, 40 % reserved) are PLACEHOLDERS to calibrate with a load test, like every limit here.
    /// <para>What this does NOT stop: a botnet spread over thousands of networks, each making a few attempts, looks like a crowd of quiet strangers and can use the reserved share too. The proof of work bound to the
    /// secure session (the design's F2) is what closes that, and it plugs in as the "good standing" test. Thread-safe.</para>
    /// </summary>
    public sealed class RegistrationCeiling
    {
        private readonly TokenBucket reserved;
        private readonly TokenBucket bestEffort;

        public RegistrationCeiling(int perMinute, double reservedShare, Func<long> nowMs = null)
        {
            int total = Math.Max(1, perMinute);
            double share = Math.Max(0.0, Math.Min(1.0, reservedShare));
            int reservedCount = (int)Math.Round(total * share);
            int bestCount = total - reservedCount;
            // a bucket must hold at least one token to be usable; a share that rounds to nothing is simply absent
            reserved = reservedCount > 0 ? new TokenBucket(reservedCount, reservedCount / 60.0, nowMs) : null;
            bestEffort = bestCount > 0 ? new TokenBucket(bestCount, bestCount / 60.0, nowMs) : null;
            ReservedPerMinute = reservedCount;
            BestEffortPerMinute = bestCount;
        }

        public int ReservedPerMinute { get; }

        public int BestEffortPerMinute { get; }

        /// <summary>Takes one new-account slot. A request in good standing uses the reserved share first and the best-effort share after it; any other request may only use the best-effort share.</summary>
        public bool TryTake(bool goodStanding)
        {
            if (goodStanding && reserved != null && reserved.TryTake())
                return true;
            return bestEffort != null && bestEffort.TryTake();
        }
    }
}
