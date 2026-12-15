using System;
using System.Globalization;
using System.Text;

namespace GameNet.Security
{
    /// <summary>
    /// Checks for the arguments of server RPCs and other input from clients: never trust a number or a text that came over the network.
    /// Every method is cheap and allocation-free; handlers call them FIRST and drop the request (and count a strike) when one fails.
    /// </summary>
    public static class Validate
    {
        public static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        public static bool Finite(float a, float b) => Finite(a) && Finite(b);

        public static bool Finite(float a, float b, float c) => Finite(a) && Finite(b) && Finite(c);

        public static bool Finite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);

        /// <summary>A finite number between <paramref name="min"/> and <paramref name="max"/> (inclusive).</summary>
        public static bool InRange(float v, float min, float max) => Finite(v) && v >= min && v <= max;

        public static bool InRange(int v, int min, int max) => v >= min && v <= max;

        public static bool InRange(long v, long min, long max) => v >= min && v <= max;

        /// <summary>A finite number whose size is at most <paramref name="limit"/>.</summary>
        public static bool Within(float v, float limit) => Finite(v) && v >= -limit && v <= limit;

        /// <summary>A finite vector whose coordinates are each at most <paramref name="limit"/> in size (a position or a direction from a client).</summary>
        public static bool Within(float x, float y, float z, float limit) => Within(x, limit) && Within(y, limit) && Within(z, limit);

        /// <summary>A count or a length that is not negative and not above the limit (use BEFORE allocating or looping).</summary>
        public static bool Count(int count, int max) => count >= 0 && count <= max;

        /// <summary>A value that is one of the enum's defined members (a number from a client may be anything).</summary>
        public static bool Defined<TEnum>(TEnum value) where TEnum : struct, Enum => Enum.IsDefined(typeof(TEnum), value);

        /// <summary>An identifier: 1 to <paramref name="maxLength"/> of letters, digits, '-', '_', ':' and '.' (ASCII). Item ids, character ids, realm ids.</summary>
        public static bool Id(string s, int maxLength = 64)
        {
            if (s == null || s.Length == 0 || s.Length > maxLength)
                return false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '-' || c == '_' || c == ':' || c == '.';
                if (!ok)
                    return false;
            }
            return true;
        }

        /// <summary>Exactly <paramref name="length"/> hexadecimal digits.</summary>
        public static bool HexString(string s, int length)
        {
            if (s == null || s.Length != length)
                return false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F')))
                    return false;
            }
            return true;
        }

        /// <summary>The single UTF-16 code units no text may hold, whatever comes around them: the delete and C1 controls, line and paragraph separators, the byte order mark, soft hyphen, zero-width and direction marks, embeddings, overrides, isolates, word joiners and invisible operators, and the characters that print as nothing (the combining grapheme joiner, the Braille blank, the Hangul and Khmer fillers, the variation selectors).</summary>
        private static bool RefusedUnit(char c)
        {
            if (c == 0x7f || (c >= 0x80 && c < 0xa0))
                return true;
            if (c == 0x2028 || c == 0x2029 || c == 0xfeff || c == 0x00ad)
                return true;
            if (c >= 0x200b && c <= 0x200f)
                return true; // zero-width and direction marks
            if (c >= 0x202a && c <= 0x202e)
                return true; // embeddings and overrides
            if (c >= 0x2060 && c <= 0x2064)
                return true; // word joiner, invisible operators
            if (c >= 0x2066 && c <= 0x2069)
                return true; // isolates
            return c == 0x034f || c == 0x2800 || c == 0x3164 || c == 0xffa0 || c == 0x115f || c == 0x1160 || c == 0x17b4 || c == 0x17b5 || (c >= 0xfe00 && c <= 0xfe0f);
        }

        /// <summary>One UTF-16 code unit as <see cref="Text"/> judges it when it is the whole text (a surrogate is never plain on its own).</summary>
        public static bool IsPlainChar(char c)
        {
            if (c < 0x20 || RefusedUnit(c) || char.IsSurrogate(c))
                return false;
            UnicodeCategory category = CharUnicodeInfo.GetUnicodeCategory(c);
            return category != UnicodeCategory.Format && category != UnicodeCategory.PrivateUse && category != UnicodeCategory.OtherNotAssigned;
        }

        /// <summary>
        /// Printable text of <paramref name="minChars"/> to <paramref name="maxChars"/> characters. Refuses control characters, line and paragraph separators
        /// (unless <paramref name="allowNewlines"/>), the byte order mark, zero-width characters and the bidirectional overrides that make text look like something else
        /// (chat spoofing, names that read backwards), format and private-use characters (the TAG block, which can carry a hidden message, among them), unassigned code points,
        /// the characters that print as nothing (variation selectors, fillers, the Braille blank) and unpaired surrogates.
        /// </summary>
        public static bool Text(string s, int minChars, int maxChars, bool allowNewlines = false)
        {
            if (s == null || s.Length < minChars || s.Length > maxChars)
                return false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c < 0x20)
                {
                    if (allowNewlines && (c == '\n' || c == '\r' || c == '\t'))
                        continue;
                    return false;
                }
                if (RefusedUnit(c))
                    return false;
                UnicodeCategory category = CharUnicodeInfo.GetUnicodeCategory(s, i); // a surrogate pair is judged as ONE code point
                if (category == UnicodeCategory.Format || category == UnicodeCategory.PrivateUse || category == UnicodeCategory.OtherNotAssigned)
                    return false; // format characters (the TAG block, which can carry a hidden message, among them), private use and unassigned code points: text that cannot be seen cannot be audited
                if (char.IsHighSurrogate(c))
                {
                    if (i + 1 >= s.Length || !char.IsLowSurrogate(s[i + 1]))
                        return false;
                    int codePoint = char.ConvertToUtf32(c, s[i + 1]);
                    if (codePoint >= 0xe0100 && codePoint <= 0xe01ef)
                        return false; // variation selectors supplement
                    i++;
                }
                else if (char.IsLowSurrogate(c))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// <paramref name="s"/> with every character that <see cref="Text"/> would refuse removed (control characters, line and paragraph separators, the byte order mark, soft hyphen, zero-width and invisible characters,
        /// bidirectional overrides, embeddings and isolates, unpaired surrogates), cut to at most <paramref name="maxChars"/> characters (a surrogate pair is kept whole or not at all). Looks at the first 256 characters only. Never throws; null is "".
        /// For text that is shown to other players but cannot be refused (a requested name in host or LAN mode).
        /// </summary>
        public static string Strip(string s, int maxChars)
        {
            if (string.IsNullOrEmpty(s) || maxChars <= 0)
                return "";
            var sb = new StringBuilder(Math.Min(s.Length, maxChars));
            int limit = Math.Min(s.Length, 256);
            for (int i = 0; i < limit && sb.Length < maxChars; i++)
            {
                char c = s[i];
                if (char.IsHighSurrogate(c))
                {
                    if (i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]))
                    {
                        string pair = s.Substring(i, 2);
                        i++;
                        if (Text(pair, 2, 2) && sb.Length + 2 <= maxChars)
                            sb.Append(pair);
                    }
                    continue;
                }
                if (Text(c.ToString(), 1, 1))
                    sb.Append(c);
            }
            return sb.ToString();
        }

        /// <summary>
        /// An ACCOUNT (login) name: 3 to 32 characters, ASCII letters and digits, '_', '-' and '.' only. The same rule as <c>NameRules.IsValidAccountName</c> in the persistence module (a test keeps them equal); it lives here too so that
        /// code that only holds the Security module (the log, which writes a name only when it passes this) does not need the persistence one. Cheap, allocation-free, never throws.
        /// </summary>
        public static bool AccountName(string s)
        {
            if (s == null || s.Length < 3 || s.Length > 32)
                return false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_' || c == '-' || c == '.';
                if (!ok)
                    return false;
            }
            return true;
        }

        /// <summary>A name: letters (any language), digits, single spaces, '-', '\'' and '_', not starting or ending with a space.</summary>
        public static bool DisplayName(string s, int minChars, int maxChars)
        {
            if (!Text(s, minChars, maxChars))
                return false;
            if (s.Length == 0)
                return minChars == 0;
            if (s[0] == ' ' || s[s.Length - 1] == ' ')
                return false;
            bool lastSpace = false;
            foreach (char c in s)
            {
                bool ok = char.IsLetterOrDigit(c) || c == '-' || c == '\'' || c == '_' || c == ' ';
                if (!ok)
                    return false;
                if (c == ' ' && lastSpace)
                    return false;
                lastSpace = c == ' ';
            }
            return true;
        }
    }
}
