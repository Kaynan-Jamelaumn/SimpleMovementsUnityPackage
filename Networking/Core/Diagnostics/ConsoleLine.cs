using System;
using System.Collections.Generic;
using System.Text;

namespace GameNet.Diagnostics
{
    /// <summary>
    /// Builds the one line the Unity console (and with it the log file) receives for a log event, and does the last, defensive checks on it. The pure modules already clean their messages and fields (<see cref="LogText"/>, <see cref="SMLog"/>),
    /// but the console sink is the final gate and must not trust that every caller went through them: a field value that carries a password, a message with a newline, a line a megabyte long, or a hostile client's text that reached a
    /// <c>Debug.Log</c> through some other path must not reach the disk as written.
    /// <list type="bullet">
    /// <item><b>Redaction by key.</b> A field whose NAME says it is a secret (<c>password</c>, <c>secret</c>, <c>token</c>, <c>pepper</c>, <c>privatekey</c>, <c>proof</c>, <c>cookie</c>, <c>grant</c>, <c>apikey</c>, <c>authorization</c>, <c>credential</c>...)
    /// is written as <c>***</c>. Names are compared in lower case with <c>_ - . space</c> removed, so <c>Private_Key</c> and <c>session-token</c> match. <c>nonce</c> is NOT redacted (it is a public, single-use value that operators need to correlate lines).</item>
    /// <item><b>Scrubbing the free text.</b> In the message, and in every value, <c>word=value</c> and <c>word: value</c> where the word is one of those names have the value replaced by <c>***</c> (an exception text such as
    /// <c>failed with password=hunter2</c>), whatever the quoting.</item>
    /// <item><b>One physical line.</b> The finished line has no control character, no line separator, no bidirectional override and no lone surrogate (<see cref="LogText.Clean"/>), and is cut at <see cref="MaxLineChars"/> (<see cref="MaxErrorLineChars"/> for errors).</item>
    /// <item><b>Bounded work.</b> At most <see cref="MaxFields"/> fields are written; the rest are counted ("+N more fields").</item>
    /// </list>
    /// </summary>
    public static class ConsoleLine
    {
        /// <summary>The longest line a warning, a security event or a note may be.</summary>
        public const int MaxLineChars = 1024;
        /// <summary>Errors may carry an exception's text.</summary>
        public const int MaxErrorLineChars = 2048;
        public const int MaxFields = 24;
        public const int MaxCategoryChars = 48;
        public const string Redacted = "***";

        /// <summary>Words that make a field name (or a <c>word=value</c> in free text) a secret. Matched after lower-casing and removing <c>_ - . space</c>. NOT <c>nonce</c>.</summary>
        private static readonly string[] SecretWords =
        {
            "password", "passwd", "passphrase", "secret", "token", "pepper", "privatekey", "proof", "cookie", "grant", "apikey", "authorization", "credential", "sessionkey", "bearer", "signature",
            // the other spellings of a connection string's password (Npgsql and SQL Server accept Pwd and PSW)
            "pwd", "psw",
        };

        /// <summary>The typed secret formats this package writes itself (<c>smprv1:</c> a server's private key, <c>smnode1:</c> a node's credentials): such a value is a secret wherever it stands, with no <c>word=</c> in front of it.</summary>
        private static readonly string[] SecretPrefixes = { "smprv1:", "smnode1:" };

        /// <summary>HTTP authentication schemes: in <c>Authorization: Bearer abc</c> the value after the colon is the SCHEME and the secret is the word after it.</summary>
        private static readonly string[] AuthSchemes = { "bearer", "basic", "digest", "negotiate", "ntlm", "token", "apikey", "hoba", "mutual", "aws4-hmac-sha256" };

        private static bool IsAuthScheme(string text, int start, int end)
        {
            int len = end - start;
            foreach (string scheme in AuthSchemes)
                if (scheme.Length == len && string.Compare(text, start, scheme, 0, len, StringComparison.OrdinalIgnoreCase) == 0)
                    return true;
            return false;
        }

        /// <summary>True when a field called <paramref name="key"/> must not have its value written.</summary>
        public static bool IsSecretKey(string key)
        {
            if (string.IsNullOrEmpty(key))
                return false;
            string k = Normalize(key);
            foreach (string w in SecretWords)
                if (k.IndexOf(w, StringComparison.Ordinal) >= 0)
                    return true;
            return false;
        }

        private static string Normalize(string key)
        {
            var sb = new StringBuilder(key.Length);
            foreach (char c in key)
            {
                if (c == '_' || c == '-' || c == '.' || c == ' ')
                    continue;
                sb.Append(char.ToLowerInvariant(c));
            }
            return sb.ToString();
        }

        /// <summary>The value to write for a field: <c>***</c> for a secret key, else the value with any <c>secretword=value</c> scrubbed. Never null.</summary>
        public static string FieldValue(string key, string value)
        {
            if (IsSecretKey(key))
                return Redacted;
            return Scrub(value);
        }

        /// <summary>
        /// Replaces the value after every <c>secretword=</c> / <c>secretword:</c> in <paramref name="text"/> with <c>***</c>. The value runs to the closing quote when it starts with one, else to the next space, comma, semicolon or closing bracket.
        /// Linear time; no regular expression (no backtracking to be attacked).
        /// </summary>
        public static string Scrub(string text)
        {
            if (string.IsNullOrEmpty(text))
                return "";
            return ScrubTypedSecrets(ScrubWords(text));
        }

        /// <summary>A value that starts with one of the package's own secret prefixes (see <see cref="SecretPrefixes"/>) loses everything after the prefix, up to the next space, quote, comma, semicolon or bracket.</summary>
        private static string ScrubTypedSecrets(string text)
        {
            foreach (string prefix in SecretPrefixes)
            {
                int from = 0;
                while (true)
                {
                    int at = from <= text.Length ? text.IndexOf(prefix, from, StringComparison.OrdinalIgnoreCase) : -1;
                    if (at < 0)
                        break;
                    int valueStart = at + prefix.Length;
                    int valueEnd = valueStart;
                    while (valueEnd < text.Length && !IsValueEnd(text[valueEnd]))
                        valueEnd++;
                    if (valueEnd == valueStart)
                    {
                        from = valueStart;
                        continue;
                    }
                    text = text.Substring(0, valueStart) + Redacted + text.Substring(valueEnd);
                    from = valueStart + Redacted.Length;
                }
            }
            return text;
        }

        private static bool IsValueEnd(char c) => c == ' ' || c == ',' || c == ';' || c == ')' || c == ']' || c == '}' || c == '"' || c == '\'' || c == '\n' || c == '\r' || c == '\t';

        private static string ScrubWords(string text)
        {
            StringBuilder sb = null;
            int copied = 0;
            int i = 0;
            int n = text.Length;
            while (i < n)
            {
                int word = SecretWordAt(text, i, out int wordEnd);
                if (word < 0)
                {
                    i++;
                    continue;
                }
                // a word must start at a boundary: "mypassword=x" still counts (the word is inside), "x" before it does not matter for safety
                int j = wordEnd;
                while (j < n && (text[j] == ' ' || text[j] == '\t'))
                    j++;
                // the key may be quoted: "password":"x" or 'password'='x'
                if (j < n && (text[j] == '"' || text[j] == '\''))
                    j++;
                while (j < n && (text[j] == ' ' || text[j] == '\t'))
                    j++;
                if (j >= n || (text[j] != '=' && text[j] != ':'))
                {
                    i = wordEnd;
                    continue;
                }
                j++;
                while (j < n && (text[j] == ' ' || text[j] == '\t'))
                    j++;
                int valueStart = j;
                int valueEnd;
                if (j < n && (text[j] == '"' || text[j] == '\''))
                {
                    char quote = text[j];
                    int close = text.IndexOf(quote, j + 1);
                    valueEnd = close < 0 ? n : close + 1;
                }
                else
                {
                    valueEnd = j;
                    while (valueEnd < n && text[valueEnd] != ' ' && text[valueEnd] != ',' && text[valueEnd] != ';' && text[valueEnd] != ')' && text[valueEnd] != ']' && text[valueEnd] != '}'
                           && text[valueEnd] != '\n' && text[valueEnd] != '\r' && text[valueEnd] != '\t')
                        valueEnd++;
                }
                if (valueEnd == valueStart)
                {
                    i = wordEnd;
                    continue; // "password=" with nothing after it: nothing to hide
                }
                // "Authorization: Bearer <token>": the word after the colon names the scheme, the token behind it is the secret
                if (text[valueStart] != '"' && text[valueStart] != '\'' && IsAuthScheme(text, valueStart, valueEnd))
                {
                    int t = valueEnd;
                    while (t < n && (text[t] == ' ' || text[t] == '\t'))
                        t++;
                    if (t > valueEnd && t < n && text[t] != ')' && text[t] != ']' && text[t] != '}' && text[t] != ',' && text[t] != ';')
                    {
                        int tokenEnd = t;
                        while (tokenEnd < n && text[tokenEnd] != ' ' && text[tokenEnd] != ',' && text[tokenEnd] != ';' && text[tokenEnd] != ')' && text[tokenEnd] != ']' && text[tokenEnd] != '}'
                               && text[tokenEnd] != '\n' && text[tokenEnd] != '\r' && text[tokenEnd] != '\t')
                            tokenEnd++;
                        valueStart = t;
                        valueEnd = tokenEnd;
                    }
                }
                if (sb == null)
                    sb = new StringBuilder(n);
                sb.Append(text, copied, valueStart - copied).Append(Redacted);
                copied = valueEnd;
                i = valueEnd;
            }
            if (sb == null)
                return text;
            sb.Append(text, copied, n - copied);
            return sb.ToString();
        }

        /// <summary>
        /// The secret word that starts at <paramref name="i"/> (case-insensitive, also inside a longer name), its end in <paramref name="end"/>; -1 when none. As for field names (<see cref="IsSecretKey"/>) the separators <c>_ - .</c> are
        /// ignored inside the word, so <c>private_key=x</c> and <c>api-key: x</c> are the secrets that <c>privatekey</c> and <c>apikey</c> name.
        /// </summary>
        private static int SecretWordAt(string text, int i, out int end)
        {
            end = i;
            char c = char.ToLowerInvariant(text[i]);
            if (c < 'a' || c > 'z')
                return -1;
            for (int w = 0; w < SecretWords.Length; w++)
            {
                string word = SecretWords[w];
                if (word[0] != c)
                    continue;
                int t = i;
                int k = 0;
                while (k < word.Length && t < text.Length)
                {
                    char tc = text[t];
                    if (k > 0 && (tc == '_' || tc == '-' || tc == '.'))
                    {
                        t++;
                        continue;
                    }
                    if (char.ToLowerInvariant(tc) != word[k])
                        break;
                    k++;
                    t++;
                }
                if (k == word.Length)
                {
                    end = t;
                    // run on over the rest of an identifier ("passwordHash=...", "tokenId: ..."): the whole name is the key
                    while (end < text.Length && (char.IsLetterOrDigit(text[end]) || text[end] == '_' || text[end] == '-' || text[end] == '.'))
                        end++;
                    return w;
                }
            }
            return -1;
        }

        /// <summary>
        /// The whole line for an event: <c>[category] message (key=value, key=value)</c>, redacted, scrubbed, on one physical line and no longer than the limit for its level.
        /// </summary>
        public static string Format(LogLevel level, string category, string message, IReadOnlyList<KeyValuePair<string, string>> fields)
        {
            int limit = level == LogLevel.Error ? MaxErrorLineChars : MaxLineChars;
            var sb = new StringBuilder(160);
            sb.Append('[').Append(LogText.Clean(category ?? "", MaxCategoryChars)).Append("] ").Append(Scrub(message ?? ""));
            if (fields != null && fields.Count > 0)
            {
                int shown = Math.Min(fields.Count, MaxFields);
                for (int i = 0; i < shown; i++)
                {
                    KeyValuePair<string, string> f = fields[i];
                    sb.Append(i == 0 ? " (" : ", ").Append(LogText.Clean(f.Key ?? "", LogText.MaxKeyChars)).Append('=').Append(FieldValue(f.Key, f.Value));
                    if (sb.Length > limit * 2)
                        break; // far past the limit already: do not build megabytes only to cut them
                }
                if (fields.Count > shown)
                    sb.Append(", +").Append(fields.Count - shown).Append(" more fields");
                sb.Append(')');
            }
            return Seal(sb.ToString(), limit);
        }

        /// <summary>The last gate for any text about to be written as ONE log line (also for text that did not come through <see cref="Format"/>): scrubbed, control characters escaped, cut at <paramref name="limit"/>.</summary>
        public static string Seal(string line, int limit = MaxLineChars)
        {
            if (limit < 16)
                limit = 16;
            string scrubbed = Scrub(line ?? "");
            return LogText.Clean(scrubbed, limit);
        }
    }
}
