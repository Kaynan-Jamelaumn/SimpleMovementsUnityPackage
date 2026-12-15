using System;
using System.Collections.Generic;
using System.Text;

namespace GameNet.Telemetry
{
    /// <summary>Why a metric name was refused by <see cref="MetricNameParser"/>.</summary>
    public enum MetricNameError
    {
        None = 0,
        Empty,
        TooLong,
        /// <summary>The family part is not <c>[a-zA-Z_][a-zA-Z0-9_]*</c> (or is longer than <see cref="MetricNameParser.MaxFamilyChars"/>).</summary>
        BadFamily,
        /// <summary>Braces, quotes or separators are not in the shape <c>name{key="value",key="value"}</c>, or text follows the closing brace.</summary>
        BadLabelSyntax,
        BadLabelKey,
        /// <summary>The same label key appears twice.</summary>
        DuplicateLabel,
        TooManyLabels,
        /// <summary>A label key that Prometheus reserves (a leading double underscore).</summary>
        ReservedLabel,
    }

    /// <summary>
    /// A metric name that has been taken apart ONCE: the family, the labels sorted by key (values sanitised, high-cardinality keys already removed) and the canonical key that identifies the series.
    /// Instances are immutable.
    /// </summary>
    public sealed class ParsedMetricName
    {
        public string Family { get; }

        /// <summary>Sorted by key (ordinal). Never null.</summary>
        public KeyValuePair<string, string>[] Labels { get; }

        /// <summary>How many labels were dropped because their KEY names a high-cardinality identifier (account, ip, character, ...).</summary>
        public int RejectedLabelKeys { get; }

        /// <summary>The keys that were dropped (at most 16 are remembered; <see cref="RejectedLabelKeys"/> has the true count).</summary>
        public string[] RejectedKeys { get; }

        /// <summary>A canonical text for the label set (empty when there are none): two names that mean the same series have the same key whatever the order of their labels.</summary>
        public string SeriesKey { get; }

        internal ParsedMetricName(string family, KeyValuePair<string, string>[] labels, int rejected, string[] rejectedKeys, string seriesKey)
        {
            Family = family;
            Labels = labels;
            RejectedLabelKeys = rejected;
            RejectedKeys = rejectedKeys;
            SeriesKey = seriesKey;
        }

        public string LabelValue(string key)
        {
            for (int i = 0; i < Labels.Length; i++)
                if (string.Equals(Labels[i].Key, key, StringComparison.Ordinal))
                    return Labels[i].Value;
            return null;
        }
    }

    /// <summary>
    /// Takes a metric name that may carry Prometheus labels (<c>sm_db_requests_total{op="save",result="ok"}</c>) apart, strictly, once. A name that is not in that shape is REFUSED (the registry counts it and hands out a
    /// handle that does nothing), label values are sanitised, and label KEYS that name an identifier of a person or a connection (account, ip, character, name, user, email, token, id, addr, address, ...) are DROPPED:
    /// a label with such a key has one value per player, so it would grow a table without bound. All character handling is ASCII and ordinal, so no culture (Turkish dotless i included) can change the result.
    /// Pure and thread-safe.
    /// </summary>
    public static class MetricNameParser
    {
        public const int MaxNameChars = 512;
        public const int MaxFamilyChars = 128;
        public const int MaxLabelKeyChars = 48;
        /// <summary>Longer label values are cut (several long values may then share one series).</summary>
        public const int MaxLabelValueChars = 128;
        public const int MaxLabels = 8;

        /// <summary>Separators of the canonical series key. Both are control characters, which <see cref="SanitizeLabelValue"/> never lets through, so the key is unambiguous.</summary>
        private const char KeyValueSeparator = (char)1;
        private const char PairSeparator = (char)2;

        // whole words (after splitting a key at underscores, hyphens, dots and camelCase humps; a plural is the same word)
        private static readonly HashSet<string> ForbiddenWords = new HashSet<string>(StringComparer.Ordinal)
        {
            "account", "ip", "character", "name", "user", "email", "token", "id", "addr", "address",
            "player", "session", "uuid", "guid", "uid", "password", "passwd", "secret", "username", "userid",
            "endpoint", "hwid", "steam", "conn", "peer", "remote", "ipv", "apikey",
        };

        // longer words are refused even when they are glued to something else ("accountid", "clientaddress")
        private static readonly string[] ForbiddenFragments =
        {
            "account", "character", "email", "token", "address", "player", "session", "password", "secret", "username", "userid",
            "endpoint", "apikey", "steam",
        };

        // identifier words that people glue to a prefix in a lowercase key: "clientip", "deviceid", "charid", "connid", "hwid", "remoteguid", "srcaddr", "peername". A key that ENDS in one of them is an identifier,
        // unless it is one of the ordinary English words that merely end the same way ("skip", "valid", "grid").
        private static readonly string[] ForbiddenSuffixes = { "ip", "id", "uid", "guid", "uuid", "addr", "name" };

        private static readonly HashSet<string> OrdinaryWords = new HashSet<string>(StringComparer.Ordinal)
        {
            "skip", "ship", "trip", "grip", "clip", "slip", "flip", "chip", "strip", "equip", "tip", "zip", "lip", "hip", "rip", "dip", "sip", "whip", "drip", "snip", "blip", "quip",
            "valid", "invalid", "paid", "grid", "rapid", "solid", "fluid", "void", "avoid", "android", "acid", "rigid", "vivid", "candid", "stupid", "humid", "timid", "squid", "lipid", "bid", "kid", "lid", "mid", "did", "aid", "raid", "laid", "maid", "said", "hid", "grid",
        };

        /// <summary>True when a label with this key would carry one value per account, address, character, name, token...: the registry drops such labels.</summary>
        public static bool IsForbiddenLabelKey(string key)
        {
            if (string.IsNullOrEmpty(key))
                return false;
            var segment = new StringBuilder(16);
            var fused = new StringBuilder(key.Length);
            bool forbidden = false;
            for (int i = 0; i < key.Length && !forbidden; i++)
            {
                char c = key[i];
                bool upper = c >= 'A' && c <= 'Z';
                bool lower = c >= 'a' && c <= 'z';
                bool digit = c >= '0' && c <= '9';
                if (!upper && !lower && !digit)
                {
                    forbidden = SegmentForbidden(segment);
                    continue;
                }
                if (upper && i > 0 && segment.Length > 0)
                {
                    char prev = key[i - 1];
                    bool prevLowerOrDigit = (prev >= 'a' && prev <= 'z') || (prev >= '0' && prev <= '9');
                    bool prevUpper = prev >= 'A' && prev <= 'Z';
                    bool nextLower = i + 1 < key.Length && key[i + 1] >= 'a' && key[i + 1] <= 'z';
                    if (prevLowerOrDigit || (prevUpper && nextLower))
                        forbidden = SegmentForbidden(segment);
                }
                char lc = upper ? (char)(c + 32) : c;
                segment.Append(lc);
                if (!digit)
                    fused.Append(lc);
            }
            if (!forbidden)
                forbidden = SegmentForbidden(segment);
            if (forbidden)
                return true;
            string glued = fused.ToString();
            for (int i = 0; i < ForbiddenFragments.Length; i++)
                if (glued.IndexOf(ForbiddenFragments[i], StringComparison.Ordinal) >= 0)
                    return true;
            // "username", "hostname": a key that ENDS in an identifier word (or starts with user) is an identifier
            if (glued.StartsWith("user", StringComparison.Ordinal))
                return true;
            for (int i = 0; i < ForbiddenSuffixes.Length; i++)
                if (glued.Length > ForbiddenSuffixes[i].Length && glued.EndsWith(ForbiddenSuffixes[i], StringComparison.Ordinal) && !OrdinaryWords.Contains(glued))
                    return true;
            return false;
        }

        private static bool SegmentForbidden(StringBuilder segment)
        {
            if (segment.Length == 0)
                return false;
            // digits at the end do not change the word (ip4, id2)
            int end = segment.Length;
            while (end > 0 && segment[end - 1] >= '0' && segment[end - 1] <= '9')
                end--;
            string word = segment.ToString(0, end);
            segment.Length = 0;
            if (word.Length == 0)
                return false;
            if (ForbiddenWords.Contains(word))
                return true;
            return word.Length > 2 && word[word.Length - 1] == 's' && ForbiddenWords.Contains(word.Substring(0, word.Length - 1));
        }

        /// <summary>
        /// Makes a label value safe for any output: control characters (ANSI escapes, NUL, bidirectional overrides, lone surrogates...) become '?', the length is cut to <see cref="MaxLabelValueChars"/>.
        /// A backslash, a double quote and a newline are KEPT (the formatters escape them for their own syntax: Prometheus text and JSON both do).
        /// </summary>
        public static string SanitizeLabelValue(string value)
        {
            if (string.IsNullOrEmpty(value))
                return "";
            int n = Math.Min(value.Length, MaxLabelValueChars);
            char[] buffer = null;
            for (int i = 0; i < n; i++)
            {
                char c = value[i];
                bool bad = c != '\n' && IsUnsafe(c);
                if (!bad && char.IsHighSurrogate(c))
                    bad = i + 1 >= value.Length || !char.IsLowSurrogate(value[i + 1]);
                else if (!bad && char.IsLowSurrogate(c))
                    bad = i == 0 || !char.IsHighSurrogate(value[i - 1]);
                if (bad)
                {
                    if (buffer == null)
                    {
                        buffer = new char[n];
                        value.CopyTo(0, buffer, 0, n);
                    }
                    buffer[i] = '?';
                }
            }
            if (buffer != null)
            {
                // a surrogate pair cut in half by the length limit must not leave a lone surrogate behind
                if (n == MaxLabelValueChars && n > 0 && char.IsHighSurrogate(buffer[n - 1]))
                    buffer[n - 1] = '?';
                return new string(buffer, 0, n);
            }
            if (n < value.Length)
            {
                if (n > 0 && char.IsHighSurrogate(value[n - 1]))
                    return value.Substring(0, n - 1) + "?";
                return value.Substring(0, n);
            }
            return value;
        }

        internal static bool IsUnsafe(char c)
        {
            if (c < 0x20 || c == 0x7f || (c >= 0x80 && c < 0xa0))
                return true;
            if (c == 0x2028 || c == 0x2029 || c == 0xfeff || c == 0x00ad)
                return true;
            return (c >= 0x200b && c <= 0x200f) || (c >= 0x202a && c <= 0x202e) || (c >= 0x2060 && c <= 0x2064) || (c >= 0x2066 && c <= 0x2069);
        }

        /// <summary>True for <c>[a-zA-Z_][a-zA-Z0-9_]*</c> up to <see cref="MaxFamilyChars"/> characters.</summary>
        public static bool IsValidFamilyName(string name)
        {
            if (string.IsNullOrEmpty(name) || name.Length > MaxFamilyChars)
                return false;
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || c == '_' || (i > 0 && c >= '0' && c <= '9');
                if (!ok)
                    return false;
            }
            return true;
        }

        public static bool IsValidLabelKey(string key)
        {
            if (string.IsNullOrEmpty(key) || key.Length > MaxLabelKeyChars)
                return false;
            for (int i = 0; i < key.Length; i++)
            {
                char c = key[i];
                bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || c == '_' || (i > 0 && c >= '0' && c <= '9');
                if (!ok)
                    return false;
            }
            return true;
        }

        /// <summary>Escapes a label value for the Prometheus text format: backslash, double quote and newline.</summary>
        public static string EscapeLabelValue(string value)
        {
            if (string.IsNullOrEmpty(value))
                return "";
            int extra = 0;
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (c == '\\' || c == '"' || c == '\n')
                    extra++;
            }
            if (extra == 0)
                return value;
            var sb = new StringBuilder(value.Length + extra);
            AppendEscapedLabelValue(sb, value);
            return sb.ToString();
        }

        internal static void AppendEscapedLabelValue(StringBuilder sb, string value)
        {
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (c == '\\')
                    sb.Append('\\').Append('\\');
                else if (c == '"')
                    sb.Append('\\').Append('"');
                else if (c == '\n')
                    sb.Append('\\').Append('n');
                else
                    sb.Append(c);
            }
        }

        /// <summary>
        /// Parses <c>family</c> or <c>family{key="value",key2="value2"}</c>. Inside a quoted value a backslash escapes a backslash, a double quote or <c>n</c> (newline); any other backslash is kept as it is.
        /// Spaces around the separators are tolerated. Never throws.
        /// </summary>
        public static bool TryParse(string raw, out ParsedMetricName parsed, out MetricNameError error)
        {
            parsed = null;
            error = MetricNameError.None;
            if (string.IsNullOrEmpty(raw))
            {
                error = MetricNameError.Empty;
                return false;
            }
            if (raw.Length > MaxNameChars)
            {
                error = MetricNameError.TooLong;
                return false;
            }
            int n = raw.Length;
            int i = 0;
            while (i < n && raw[i] != '{')
                i++;
            string family = i == n ? raw : raw.Substring(0, i);
            if (!IsValidFamilyName(family))
            {
                error = MetricNameError.BadFamily;
                return false;
            }
            if (i == n)
            {
                parsed = new ParsedMetricName(family, new KeyValuePair<string, string>[0], 0, new string[0], "");
                return true;
            }

            i++; // the opening brace
            var labels = new List<KeyValuePair<string, string>>(4);
            var rejectedKeys = new List<string>();
            int rejected = 0;
            var value = new StringBuilder(16);
            i = SkipSpaces(raw, i);
            while (true)
            {
                if (i >= n)
                {
                    error = MetricNameError.BadLabelSyntax;
                    return false;
                }
                if (raw[i] == '}')
                {
                    i++;
                    break;
                }
                int keyStart = i;
                while (i < n && IsKeyChar(raw[i]))
                    i++;
                if (i == keyStart)
                {
                    error = MetricNameError.BadLabelKey;
                    return false;
                }
                string key = raw.Substring(keyStart, i - keyStart);
                if (!IsValidLabelKey(key))
                {
                    error = MetricNameError.BadLabelKey;
                    return false;
                }
                i = SkipSpaces(raw, i);
                if (i >= n || raw[i] != '=')
                {
                    error = MetricNameError.BadLabelSyntax;
                    return false;
                }
                i = SkipSpaces(raw, i + 1);
                if (i >= n || raw[i] != '"')
                {
                    error = MetricNameError.BadLabelSyntax;
                    return false;
                }
                i++;
                value.Length = 0;
                bool closed = false;
                while (i < n)
                {
                    char c = raw[i];
                    if (c == '"')
                    {
                        closed = true;
                        i++;
                        break;
                    }
                    if (c == '\\')
                    {
                        if (i + 1 >= n)
                        {
                            error = MetricNameError.BadLabelSyntax;
                            return false;
                        }
                        char d = raw[i + 1];
                        if (d == 'n')
                            value.Append('\n');
                        else if (d == '\\' || d == '"')
                            value.Append(d);
                        else
                            value.Append('\\').Append(d);
                        i += 2;
                        continue;
                    }
                    if (value.Length < MaxLabelValueChars * 4) // the raw text may be long; the stored value is cut later
                        value.Append(c);
                    i++;
                }
                if (!closed)
                {
                    error = MetricNameError.BadLabelSyntax;
                    return false;
                }
                if (key.Length >= 2 && key[0] == '_' && key[1] == '_')
                {
                    error = MetricNameError.ReservedLabel;
                    return false;
                }
                if (IsForbiddenLabelKey(key))
                {
                    rejected++;
                    if (rejectedKeys.Count < 16)
                        rejectedKeys.Add(key);
                }
                else
                {
                    if (labels.Count >= MaxLabels)
                    {
                        error = MetricNameError.TooManyLabels;
                        return false;
                    }
                    labels.Add(new KeyValuePair<string, string>(key, SanitizeLabelValue(value.ToString())));
                }
                i = SkipSpaces(raw, i);
                if (i < n && raw[i] == ',')
                {
                    i = SkipSpaces(raw, i + 1);
                    continue;
                }
                if (i < n && raw[i] == '}')
                    continue;
                error = MetricNameError.BadLabelSyntax;
                return false;
            }
            if (i != n)
            {
                error = MetricNameError.BadLabelSyntax;
                return false;
            }

            var array = labels.ToArray();
            if (array.Length > 1)
            {
                Array.Sort(array, CompareByKey);
                for (int k = 1; k < array.Length; k++)
                    if (string.Equals(array[k - 1].Key, array[k].Key, StringComparison.Ordinal))
                    {
                        error = MetricNameError.DuplicateLabel;
                        return false;
                    }
            }
            parsed = new ParsedMetricName(family, array, rejected, rejectedKeys.ToArray(), BuildSeriesKey(array));
            return true;
        }

        internal static string BuildSeriesKey(KeyValuePair<string, string>[] sortedLabels)
        {
            if (sortedLabels.Length == 0)
                return "";
            var sb = new StringBuilder(32);
            for (int i = 0; i < sortedLabels.Length; i++)
                sb.Append(sortedLabels[i].Key).Append(KeyValueSeparator).Append(sortedLabels[i].Value).Append(PairSeparator);
            return sb.ToString();
        }

        private static int CompareByKey(KeyValuePair<string, string> a, KeyValuePair<string, string> b) => string.CompareOrdinal(a.Key, b.Key);

        private static bool IsKeyChar(char c) => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || c == '_' || (c >= '0' && c <= '9');

        private static int SkipSpaces(string s, int i)
        {
            while (i < s.Length && (s[i] == ' ' || s[i] == '\t'))
                i++;
            return i;
        }
    }
}
