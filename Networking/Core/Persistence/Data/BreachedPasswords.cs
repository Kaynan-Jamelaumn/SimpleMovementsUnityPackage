using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;

namespace GameNet.Persistence
{
    /// <summary>
    /// A set of passwords that may not be chosen (lower-case ASCII, compared after <see cref="BreachedPasswords.Candidates"/> normalisation). Immutable once built; thread-safe for reading.
    /// </summary>
    public sealed class PasswordBlocklist
    {
        private readonly HashSet<string> entries;

        internal PasswordBlocklist(HashSet<string> entries, int operatorEntries, int operatorLinesDropped = 0)
        {
            this.entries = entries;
            OperatorEntries = operatorEntries;
            OperatorLinesDropped = operatorLinesDropped;
        }

        /// <summary>Entries in all (the embedded list plus the operator's, without duplicates).</summary>
        public int Count => entries.Count;

        /// <summary>Entries that came from the operator's file (0 when there is none).</summary>
        public int OperatorEntries { get; }

        /// <summary>Lines of the operator's file that were left out because they are longer than any password the rules accept (<see cref="BreachedPasswords.MaxEntryChars"/>): the operator should hear about them.</summary>
        public int OperatorLinesDropped { get; }

        internal IEnumerable<string> AllEntries() => entries;

        /// <summary>Is this exact (already lower-case ASCII) text on the list?</summary>
        public bool Contains(string lowerAscii) => lowerAscii != null && entries.Contains(lowerAscii);

        /// <summary>Is this password, or one of its normalised forms (<see cref="BreachedPasswords.Candidates"/>), on the list? Case-insensitive.</summary>
        public bool IsListed(string password)
        {
            if (string.IsNullOrEmpty(password))
                return false;
            foreach (string c in BreachedPasswords.Candidates(password))
                if (entries.Contains(c))
                    return true;
            return false;
        }
    }

    /// <summary>
    /// The embedded list of the 10,000 most common passwords of length 8 or more (<see cref="BreachedPasswordData"/>; the source is named in that file's header), an operator's own list on top
    /// (<see cref="TryLoadWithOperatorFile"/>), and the NORMALISATION that makes the lookup catch the obvious variants of a listed password without refusing a passphrase that merely contains a common word.
    /// <para><b>The normalisation, exactly.</b> The password is lower-cased (ASCII letters only; other characters are left as they are). From it the lookup forms up to a dozen CANDIDATES, and the password is
    /// listed when any candidate EQUALS an entry (never when an entry is merely contained in it):</para>
    /// <list type="number">
    /// <item><b>base</b>: the lower-cased password;</item>
    /// <item><b>stripped</b>: the base without its TRAILING run of digits and punctuation (<c>0-9 ! @ # $ % ^ &amp; * ( ) _ + - = . ? , ; : ~</c>), when something is left: <c>password123!</c> gives <c>password</c>;</item>
    /// <item><b>folded</b>: each of the two above with the usual look-alikes written back as letters (<c>0 o, 3 e, 4 a, 5 s, 7 t, @ a, $ s, !</c> and <c>|</c> as <c>i</c> / <c>l</c>, and <c>1</c> as <c>i</c> in one variant and <c>l</c> in the other): <c>p@ssw0rd!</c> gives <c>password</c>
    /// (stripped, then folded);</item>
    /// <item><b>collapsed</b>: each of those that is one block repeated two or more times, as the block: <c>passwordpassword</c> gives <c>password</c>.</item>
    /// </list>
    /// A leading digit or a word in the middle is never removed, so <c>correct horse battery staple 12</c> is not <c>password</c>-like for any entry. The list is built once, lazily and thread-safely.
    /// </summary>
    public static class BreachedPasswords
    {
        /// <summary>The largest operator list file (bytes). A larger one is a startup problem, never read.</summary>
        public const int MaxOperatorFileBytes = 5 * 1024 * 1024;
        /// <summary>The longest line an operator list keeps (longer than any password the rules accept).</summary>
        public const int MaxEntryChars = PasswordRules.MaxLength;

        private static readonly Lazy<PasswordBlocklist> embedded = new Lazy<PasswordBlocklist>(BuildEmbedded, LazyThreadSafetyMode.ExecutionAndPublication);

        /// <summary>The embedded list on its own (built on first use).</summary>
        public static PasswordBlocklist Embedded => embedded.Value;

        /// <summary>The embedded entries in rank order (a copy: for tests and tools).</summary>
        public static List<string> EmbeddedEntries()
        {
            var list = new List<string>(BreachedPasswordData.Count);
            foreach (string chunk in BreachedPasswordData.Chunks())
                foreach (string w in chunk.Split(' '))
                    if (w.Length > 0)
                        list.Add(w);
            return list;
        }

        private static PasswordBlocklist BuildEmbedded()
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            foreach (string w in EmbeddedEntries())
                set.Add(w);
            return new PasswordBlocklist(set, 0);
        }

        /// <summary>
        /// The embedded list plus the operator's file (one password per line, compared ASCII-lower-cased; blank lines are skipped). False with a <paramref name="problem"/> when the file cannot be read, is larger than
        /// <see cref="MaxOperatorFileBytes"/> or is not text: the caller must treat that as a STARTUP problem and not run with a weaker policy than the operator asked for. An empty path is the embedded list alone.
        /// </summary>
        public static bool TryLoadWithOperatorFile(string path, out PasswordBlocklist list, out string problem)
        {
            problem = "";
            list = Embedded;
            if (string.IsNullOrWhiteSpace(path))
                return true;
            byte[] data;
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists)
                {
                    problem = "The password list file does not exist.";
                    return false;
                }
                if (info.Length > MaxOperatorFileBytes)
                {
                    problem = "The password list file is larger than " + (MaxOperatorFileBytes / (1024 * 1024)).ToString(System.Globalization.CultureInfo.InvariantCulture) + " MB.";
                    return false;
                }
                using (FileStream f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (f.Length > MaxOperatorFileBytes)
                    {
                        problem = "The password list file is larger than " + (MaxOperatorFileBytes / (1024 * 1024)).ToString(System.Globalization.CultureInfo.InvariantCulture) + " MB.";
                        return false;
                    }
                    data = new byte[(int)f.Length];
                    int read = 0;
                    while (read < data.Length)
                    {
                        int n = f.Read(data, read, data.Length - read);
                        if (n <= 0)
                            break;
                        read += n;
                    }
                    if (read != data.Length)
                    {
                        problem = "The password list file could not be read completely.";
                        return false;
                    }
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is NotSupportedException || e is System.Security.SecurityException)
            {
                problem = "The password list file could not be read (" + e.GetType().Name + ").";
                return false;
            }
            // one strict UTF-8 decoding: a binary file is a mistake the operator must hear about, not a list of garbage entries
            string text;
            try
            {
                text = new UTF8Encoding(false, true).GetString(data);
            }
            catch (ArgumentException)
            {
                problem = "The password list file is not text (UTF-8).";
                return false;
            }
            if (text.Length > 0 && text[0] == '\uFEFF')
                text = text.Substring(1); // a byte order mark (Windows Notepad, Excel's "CSV UTF-8") is not part of the first entry
            foreach (char c in text)
                if ((c < ' ' && c != '\t' && c != '\r' && c != '\n') || c == '\u007F')
                {
                    problem = "The password list file holds control characters: it is not a text list (one password per line).";
                    return false;
                }
            var set = new HashSet<string>(StringComparer.Ordinal);
            foreach (string w in Embedded.AllEntries())
                set.Add(w);
            int added = 0, dropped = 0;
            int start = 0;
            for (int i = 0; i <= text.Length; i++)
            {
                if (i < text.Length && text[i] != '\n' && text[i] != '\r')
                    continue; // a line ends at \n, \r\n or a lone \r (old Mac)
                int end = i;
                if (end > start)
                {
                    string line = text.Substring(start, end - start).Trim();
                    if (line.Length > MaxEntryChars)
                        dropped++;
                    else if (line.Length > 0 && set.Add(Fold(line)))
                        added++;
                }
                start = i + 1;
            }
            if (added == 0 && dropped > 0)
            {
                problem = "Every line of the password list file is longer than " + MaxEntryChars.ToString(System.Globalization.CultureInfo.InvariantCulture) + " characters (" + dropped.ToString(System.Globalization.CultureInfo.InvariantCulture) + " lines): this is not a list of passwords.";
                return false;
            }
            list = new PasswordBlocklist(set, added, dropped);
            return true;
        }

        /// <summary>
        /// The form a password is looked up in (and an operator's entry is stored in): the canonical form (<see cref="PasswordHasher.Canonical"/>, NFKC) with every letter lower-cased: the ASCII letters by the fixed rule, other letters by the invariant culture,
        /// so the answer does not depend on the machine's language.
        /// </summary>
        public static string Fold(string s)
        {
            s = PasswordHasher.Canonical(s);
            if (string.IsNullOrEmpty(s))
                return s ?? "";
            char[] c = null;
            for (int i = 0; i < s.Length; i++)
            {
                char ch = s[i];
                char lower = ch < 0x80 ? (ch >= 'A' && ch <= 'Z' ? (char)(ch + 32) : ch) : char.ToLowerInvariant(ch);
                if (lower != ch)
                {
                    if (c == null)
                        c = s.ToCharArray();
                    c[i] = lower;
                }
            }
            return c == null ? s : new string(c);
        }

        /// <summary>Lower-cases the ASCII letters and leaves every other character as it is (so the comparison is the same on every runtime and culture).</summary>
        public static string AsciiLower(string s)
        {
            if (string.IsNullOrEmpty(s))
                return s ?? "";
            char[] c = null;
            for (int i = 0; i < s.Length; i++)
                if (s[i] >= 'A' && s[i] <= 'Z')
                {
                    if (c == null)
                        c = s.ToCharArray();
                    c[i] = (char)(s[i] + 32);
                }
            return c == null ? s : new string(c);
        }

        private static bool IsTrailingFiller(char c) => (c >= '0' && c <= '9') || "!@#$%^&*()_+-=.?,;:~".IndexOf(c) >= 0;

        /// <summary>The candidate forms of a password the lookup compares with the list (see the class summary). Never empty strings; no duplicates.</summary>
        public static List<string> Candidates(string password)
        {
            var result = new List<string>(12);
            if (string.IsNullOrEmpty(password))
                return result;
            string lower = Fold(password);
            var bases = new List<string> { lower };
            int cut = lower.Length;
            while (cut > 0 && IsTrailingFiller(lower[cut - 1]))
                cut--;
            if (cut > 0 && cut < lower.Length)
                bases.Add(lower.Substring(0, cut));
            var forms = new List<string>(6);
            foreach (string b in bases)
            {
                AddUnique(forms, b);
                string foldI = Fold(b, 'i');
                string foldL = Fold(b, 'l');
                AddUnique(forms, foldI);
                AddUnique(forms, foldL);
            }
            foreach (string f in forms)
            {
                AddUnique(result, f);
                string block = RepeatedBlock(f);
                if (block != null)
                    AddUnique(result, block);
            }
            return result;
        }

        private static void AddUnique(List<string> list, string s)
        {
            if (!string.IsNullOrEmpty(s) && !list.Contains(s))
                list.Add(s);
        }

        /// <summary>The usual look-alikes written back as letters; <paramref name="one"/> says what a <c>1</c> (and <c>|</c> or <c>!</c>) stands for in this variant.</summary>
        private static string Fold(string s, char one)
        {
            char[] c = null;
            for (int i = 0; i < s.Length; i++)
            {
                char r;
                switch (s[i])
                {
                    case '0': r = 'o'; break;
                    case '1': r = one; break;
                    case '3': r = 'e'; break;
                    case '4': r = 'a'; break;
                    case '5': r = 's'; break;
                    case '7': r = 't'; break;
                    case '@': r = 'a'; break;
                    case '$': r = 's'; break;
                    case '!': r = one; break;
                    case '|': r = one; break;
                    default: continue;
                }
                if (c == null)
                    c = s.ToCharArray();
                c[i] = r;
            }
            return c == null ? s : new string(c);
        }

        /// <summary>The block when the text is exactly one block repeated two or more times (the smallest such block), else null.</summary>
        public static string RepeatedBlock(string s)
        {
            if (string.IsNullOrEmpty(s) || s.Length < 2)
                return null;
            for (int p = 1; p <= s.Length / 2; p++)
            {
                if (s.Length % p != 0)
                    continue;
                bool same = true;
                for (int i = p; i < s.Length && same; i++)
                    same = s[i] == s[i - p];
                if (same)
                    return s.Substring(0, p);
            }
            return null;
        }
    }
}
