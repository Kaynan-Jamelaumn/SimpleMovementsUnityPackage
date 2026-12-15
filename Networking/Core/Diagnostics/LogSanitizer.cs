using System;
using System.Security.Cryptography;
using System.Text;

namespace GameNet.Diagnostics
{
    /// <summary>
    /// What the ACCOUNTS module does to every piece of text it writes to a log. Text that came from a client (an account name typed into the wrong field, a "reason", an address) can carry a newline (a
    /// forged log line), an escape sequence (a terminal that repaints itself), a bidirectional override (a viewer that reads backwards), a password (people type it into the name field), or a megabyte of
    /// garbage. <see cref="Field"/> escapes control characters (the ESC character and newlines included) and cuts the text to <see cref="MaxChars"/>; <see cref="Keyed"/> gives a stand-in for text that must
    /// not be written at all: eight hex digits of a keyed hash (HMAC-SHA-256 under a key made at process start and never written anywhere), enough to see that two lines are the SAME text and nothing more.
    /// <para>The logger (<see cref="SMLog"/>) sanitises again with a larger bound; this class is the stricter, module-level rule, applied BEFORE the text reaches it. Never log a password, a token, a transfer
    /// id, a redirect secret or a hash: not even through here.</para>
    /// </summary>
    public static class LogSanitizer
    {
        /// <summary>The longest field value the accounts module writes.</summary>
        public const int MaxChars = 96;

        /// <summary>Hex digits of the keyed hash that stands in for text that is not written.</summary>
        public const int KeyedDigits = 8;

        private static readonly byte[] ProcessKey = MakeKey();

        private static byte[] MakeKey()
        {
            var key = new byte[32];
            using (RandomNumberGenerator rng = RandomNumberGenerator.Create())
                rng.GetBytes(key);
            return key;
        }

        /// <summary><paramref name="text"/> made safe for a log line: control characters (including ESC, newlines and the bidirectional overrides) escaped visibly, at most <see cref="MaxChars"/> characters. Never null.</summary>
        public static string Field(string text) => LogText.Clean(ConsoleLine.Scrub(text), MaxChars); // scrubbed BEFORE the cut: a driver's "...Password=hunter2..." never reaches a sink as "Password=hun"


        /// <summary>A copy of key, value, key, value... with every VALUE made safe by <see cref="Field"/> (keys are the code's own words and are cut to the logger's key bound).</summary>
        public static string[] Fields(string[] fields)
        {
            if (fields == null || fields.Length == 0)
                return fields ?? new string[0];
            var copy = new string[fields.Length];
            for (int i = 0; i < fields.Length; i++)
                copy[i] = (i & 1) == 0 ? LogText.Clean(fields[i], LogText.MaxKeyChars) : Field(fields[i]);
            return copy;
        }

        /// <summary>Eight hex digits of the keyed hash of <paramref name="text"/> (the same text gives the same digits within one process, and nothing can be recovered from them).</summary>
        public static string Keyed(string text)
        {
            byte[] hash;
            using (var h = new HMACSHA256(ProcessKey))
                hash = h.ComputeHash(Encoding.UTF8.GetBytes(text ?? ""));
            var sb = new StringBuilder(KeyedDigits);
            const string digits = "0123456789abcdef";
            for (int i = 0; i < KeyedDigits / 2; i++)
            {
                sb.Append(digits[hash[i] >> 4]);
                sb.Append(digits[hash[i] & 15]);
            }
            return sb.ToString();
        }
    }
}
