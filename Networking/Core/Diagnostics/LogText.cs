using System;
using System.Text;

namespace GameNet.Diagnostics
{
    /// <summary>
    /// Makes text that came from somebody else safe to put in a log line. A name field, an address, a "reason" echoed from a request: each can carry a newline (a forged second log
    /// line), an escape sequence (a terminal that repaints itself), a bidirectional override (a log viewer that reads backwards), or simply be a megabyte long. Control characters are
    /// written as visible escapes (<c>\n</c>, <c>\x1b</c>, a bidirectional override as U+202E) and the length is bounded.
    /// </summary>
    public static class LogText
    {
        /// <summary>The longest field NAME a log line keeps.</summary>
        public const int MaxKeyChars = 48;
        /// <summary>The longest field VALUE a log line keeps.</summary>
        public const int MaxValueChars = 256;
        /// <summary>Error-level fields may carry an exception's text.</summary>
        public const int MaxErrorValueChars = 1024;
        /// <summary>The longest message a log line keeps.</summary>
        public const int MaxMessageChars = 512;

        /// <summary>True for a character that must not appear raw in a log line.</summary>
        public static bool NeedsEscape(char c)
        {
            if (c < 0x20 || c == 0x7f || (c >= 0x80 && c < 0xa0))
                return true;
            if (c == 0x2028 || c == 0x2029 || c == 0xfeff || c == 0x00ad)
                return true;
            if ((c >= 0x200b && c <= 0x200f) || (c >= 0x202a && c <= 0x202e) || (c >= 0x2060 && c <= 0x2064) || (c >= 0x2066 && c <= 0x2069))
                return true; // zero-width characters, direction marks, embeddings, overrides and isolates
            return false;
        }

        /// <summary><paramref name="text"/> with control characters escaped and at most about <paramref name="maxChars"/> characters (longer text is cut and ends in "..."). Never null.</summary>
        public static string Clean(string text, int maxChars = MaxValueChars)
        {
            if (string.IsNullOrEmpty(text))
                return "";
            if (maxChars < 4)
                maxChars = 4;
            bool plain = text.Length <= maxChars;
            if (plain)
                for (int i = 0; i < text.Length; i++)
                    if (NeedsEscape(text[i]) || IsLoneSurrogate(text, i))
                    {
                        plain = false;
                        break;
                    }
            if (plain)
                return text;
            var sb = new StringBuilder(Math.Min(text.Length, maxChars) + 8);
            bool cut = false;
            for (int i = 0; i < text.Length; i++)
            {
                if (sb.Length >= maxChars)
                {
                    cut = true;
                    break;
                }
                char c = text[i];
                if (!NeedsEscape(c) && !IsLoneSurrogate(text, i))
                {
                    sb.Append(c);
                    continue;
                }
                if (c == '\n')
                    sb.Append('\\').Append('n');
                else if (c == '\r')
                    sb.Append('\\').Append('r');
                else if (c == '\t')
                    sb.Append('\\').Append('t');
                else if (c < 0x100)
                    sb.Append('\\').Append('x').Append(((int)c).ToString("x2"));
                else
                    sb.Append('\\').Append('u').Append(((int)c).ToString("x4"));
            }
            if (cut)
                sb.Append("...");
            return sb.ToString();
        }

        private static bool IsLoneSurrogate(string s, int i)
        {
            char c = s[i];
            if (char.IsHighSurrogate(c))
                return i + 1 >= s.Length || !char.IsLowSurrogate(s[i + 1]);
            if (char.IsLowSurrogate(c))
                return i == 0 || !char.IsHighSurrogate(s[i - 1]);
            return false;
        }
    }
}
