using System;

namespace GameNet.Persistence
{
    /// <summary>The bounds of <see cref="BoundedJson.Check"/>. Every one is a hard stop: a section that exceeds any of them is refused before anything is allocated for it.</summary>
    public sealed class JsonLimits
    {
        /// <summary>Characters of the whole text.</summary>
        public int MaxChars = 256 * 1024;
        /// <summary>Nesting of objects and arrays (the checker recurses this deep and no deeper; capped at <see cref="HardMaxDepth"/>).</summary>
        public int MaxDepth = 24;
        /// <summary>Items of ONE array.</summary>
        public int MaxArrayItems = 16_384;
        /// <summary>Keys of ONE object.</summary>
        public int MaxObjectKeys = 1_024;
        /// <summary>Characters of ONE string (a section may hold another section's JSON as a string: the journals do).</summary>
        public int MaxStringChars = 256 * 1024;
        /// <summary>Values in the whole text (an object, an array, a string, a number each count one).</summary>
        public int MaxTokens = 400_000;
        /// <summary>Characters of one number.</summary>
        public int MaxNumberChars = 40;

        /// <summary>The checker is recursive: whatever a caller asks, it never goes deeper than this.</summary>
        public const int HardMaxDepth = 64;

        public JsonLimits Clone() => (JsonLimits)MemberwiseClone();
    }

    /// <summary>
    /// A strict, allocation-free JSON checker for text that comes out of a database a compromised node may have written: it decides, BEFORE a parser (Unity's <c>JsonUtility</c>) is asked to build objects from it, whether the text is well-formed
    /// JSON (RFC 8259) within <see cref="JsonLimits"/>. It never throws, never recurses deeper than <see cref="JsonLimits.HardMaxDepth"/>, and reads each character at most once. It also refuses what a game never writes and a parser may mishandle: the
    /// non-finite number words (<c>NaN</c>, <c>Infinity</c>), a raw control character or an unpaired surrogate inside a string.
    /// </summary>
    public static class BoundedJson
    {
        public static bool Check(string json, JsonLimits limits, out string problem)
        {
            problem = "";
            if (limits == null)
                limits = new JsonLimits();
            if (json == null)
            {
                problem = "no text";
                return false;
            }
            if (json.Length > limits.MaxChars)
            {
                problem = "the text is " + json.Length + " characters, more than " + limits.MaxChars;
                return false;
            }
            var p = new Scanner(json, limits);
            bool ok;
            try
            {
                ok = p.Document();
            }
            catch (Exception e)
            {
                // cannot happen (every read is bounds-checked); if it ever does the text is refused, not trusted
                problem = "the checker failed: " + e.GetType().Name;
                return false;
            }
            if (!ok)
                problem = p.Problem;
            return ok;
        }

        private sealed class Scanner
        {
            private readonly string s;
            private readonly JsonLimits limits;
            private readonly int maxDepth;
            private int i;
            private int tokens;
            public string Problem = "";

            public Scanner(string s, JsonLimits limits)
            {
                this.s = s;
                this.limits = limits;
                maxDepth = Math.Max(1, Math.Min(limits.MaxDepth, JsonLimits.HardMaxDepth));
            }

            private bool Fail(string what)
            {
                Problem = what + " (at character " + i + ")";
                return false;
            }

            private void Space()
            {
                while (i < s.Length)
                {
                    char c = s[i];
                    if (c == ' ' || c == '\t' || c == '\n' || c == '\r')
                        i++;
                    else
                        break;
                }
            }

            public bool Document()
            {
                Space();
                if (!Value(1))
                    return false;
                Space();
                if (i != s.Length)
                    return Fail("text after the end of the value");
                return true;
            }

            private bool Value(int depth)
            {
                if (++tokens > limits.MaxTokens)
                    return Fail("too many values");
                if (i >= s.Length)
                    return Fail("the text ends early");
                char c = s[i];
                switch (c)
                {
                    case '{':
                        return Object(depth);
                    case '[':
                        return Array(depth);
                    case '"':
                        return String();
                    case 't':
                        return Word("true");
                    case 'f':
                        return Word("false");
                    case 'n':
                        return Word("null");
                    default:
                        if (c == '-' || (c >= '0' && c <= '9'))
                            return Number();
                        return Fail("unexpected character");
                }
            }

            private bool Word(string word)
            {
                if (i + word.Length > s.Length || string.CompareOrdinal(s, i, word, 0, word.Length) != 0)
                    return Fail("unexpected word");
                i += word.Length;
                return true;
            }

            private bool Object(int depth)
            {
                if (depth > maxDepth)
                    return Fail("nested too deep");
                i++; // {
                Space();
                if (i < s.Length && s[i] == '}')
                {
                    i++;
                    return true;
                }
                int keys = 0;
                while (true)
                {
                    Space();
                    if (i >= s.Length || s[i] != '"')
                        return Fail("an object key must be a string");
                    if (++keys > limits.MaxObjectKeys)
                        return Fail("too many keys in one object");
                    if (!String())
                        return false;
                    Space();
                    if (i >= s.Length || s[i] != ':')
                        return Fail("missing ':'");
                    i++;
                    Space();
                    if (!Value(depth + 1))
                        return false;
                    Space();
                    if (i >= s.Length)
                        return Fail("the object is not closed");
                    if (s[i] == ',')
                    {
                        i++;
                        continue;
                    }
                    if (s[i] == '}')
                    {
                        i++;
                        return true;
                    }
                    return Fail("expected ',' or '}'");
                }
            }

            private bool Array(int depth)
            {
                if (depth > maxDepth)
                    return Fail("nested too deep");
                i++; // [
                Space();
                if (i < s.Length && s[i] == ']')
                {
                    i++;
                    return true;
                }
                int items = 0;
                while (true)
                {
                    Space();
                    if (++items > limits.MaxArrayItems)
                        return Fail("too many items in one array");
                    if (!Value(depth + 1))
                        return false;
                    Space();
                    if (i >= s.Length)
                        return Fail("the array is not closed");
                    if (s[i] == ',')
                    {
                        i++;
                        continue;
                    }
                    if (s[i] == ']')
                    {
                        i++;
                        return true;
                    }
                    return Fail("expected ',' or ']'");
                }
            }

            private bool String()
            {
                i++; // opening quote
                int start = i;
                while (true)
                {
                    if (i >= s.Length)
                        return Fail("a string is not closed");
                    if (i - start > limits.MaxStringChars)
                        return Fail("a string is longer than " + limits.MaxStringChars + " characters");
                    char c = s[i];
                    if (c == '"')
                    {
                        i++;
                        return true;
                    }
                    if (c < 0x20)
                        return Fail("a control character inside a string");
                    if (c == '\\')
                    {
                        i++;
                        if (i >= s.Length)
                            return Fail("a string is not closed");
                        char e = s[i];
                        if (e == '"' || e == '\\' || e == '/' || e == 'b' || e == 'f' || e == 'n' || e == 'r' || e == 't')
                        {
                            i++;
                            continue;
                        }
                        if (e == 'u')
                        {
                            if (i + 4 >= s.Length)
                                return Fail("a \\u escape is cut short");
                            for (int k = 1; k <= 4; k++)
                                if (!IsHex(s[i + k]))
                                    return Fail("a \\u escape has a non-hex digit");
                            i += 5;
                            continue;
                        }
                        return Fail("an unknown escape");
                    }
                    if (char.IsHighSurrogate(c))
                    {
                        if (i + 1 >= s.Length || !char.IsLowSurrogate(s[i + 1]))
                            return Fail("an unpaired surrogate");
                        i += 2;
                        continue;
                    }
                    if (char.IsLowSurrogate(c))
                        return Fail("an unpaired surrogate");
                    i++;
                }
            }

            private static bool IsHex(char c) => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');

            private bool Number()
            {
                int start = i;
                if (s[i] == '-')
                    i++;
                if (i >= s.Length)
                    return Fail("a number ends early");
                if (s[i] == '0')
                    i++;
                else if (s[i] >= '1' && s[i] <= '9')
                {
                    while (i < s.Length && s[i] >= '0' && s[i] <= '9')
                        i++;
                }
                else
                    return Fail("a number needs a digit (NaN and Infinity are not numbers)");
                if (i < s.Length && s[i] == '.')
                {
                    i++;
                    int digits = 0;
                    while (i < s.Length && s[i] >= '0' && s[i] <= '9')
                    {
                        i++;
                        digits++;
                    }
                    if (digits == 0)
                        return Fail("a fraction needs a digit");
                }
                if (i < s.Length && (s[i] == 'e' || s[i] == 'E'))
                {
                    i++;
                    if (i < s.Length && (s[i] == '+' || s[i] == '-'))
                        i++;
                    int digits = 0;
                    while (i < s.Length && s[i] >= '0' && s[i] <= '9')
                    {
                        i++;
                        digits++;
                    }
                    if (digits == 0)
                        return Fail("an exponent needs a digit");
                }
                if (i - start > limits.MaxNumberChars)
                    return Fail("a number is longer than " + limits.MaxNumberChars + " characters");
                return true;
            }
        }
    }
}
