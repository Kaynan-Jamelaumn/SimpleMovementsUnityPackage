using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace GameNet.Telemetry
{
    public enum JsonKind
    {
        Null,
        Bool,
        Number,
        String,
        Array,
        Object,
    }

    /// <summary>One member of a JSON object, with the place (1-based line and column) where its name starts.</summary>
    public sealed class JsonMember
    {
        public string Name { get; }
        public JsonValue Value { get; }
        public int Line { get; }
        public int Column { get; }

        internal JsonMember(string name, JsonValue value, int line, int column)
        {
            Name = name;
            Value = value;
            Line = line;
            Column = column;
        }
    }

    /// <summary>A parsed JSON value. Immutable. <see cref="Line"/> and <see cref="Column"/> say where it starts in the text (1-based), so a config error can point at it.</summary>
    public sealed class JsonValue
    {
        private static readonly IReadOnlyList<JsonValue> NoItems = new JsonValue[0];
        private static readonly IReadOnlyList<JsonMember> NoMembers = new JsonMember[0];

        public JsonKind Kind { get; }
        public bool Bool { get; }
        public double Number { get; }
        public string String { get; }
        public IReadOnlyList<JsonValue> Items { get; }
        public IReadOnlyList<JsonMember> Members { get; }
        public int Line { get; }
        public int Column { get; }

        private JsonValue(JsonKind kind, bool b, double n, string s, IReadOnlyList<JsonValue> items, IReadOnlyList<JsonMember> members, int line, int column)
        {
            Kind = kind;
            Bool = b;
            Number = n;
            String = s;
            Items = items ?? NoItems;
            Members = members ?? NoMembers;
            Line = line;
            Column = column;
        }

        internal static JsonValue MakeNull(int l, int c) => new JsonValue(JsonKind.Null, false, 0, null, null, null, l, c);
        internal static JsonValue MakeBool(bool v, int l, int c) => new JsonValue(JsonKind.Bool, v, 0, null, null, null, l, c);
        internal static JsonValue MakeNumber(double v, int l, int c) => new JsonValue(JsonKind.Number, false, v, null, null, null, l, c);
        internal static JsonValue MakeString(string v, int l, int c) => new JsonValue(JsonKind.String, false, 0, v, null, null, l, c);
        internal static JsonValue MakeArray(List<JsonValue> items, int l, int c) => new JsonValue(JsonKind.Array, false, 0, null, items, null, l, c);
        internal static JsonValue MakeObject(List<JsonMember> members, int l, int c) => new JsonValue(JsonKind.Object, false, 0, null, null, members, l, c);

        /// <summary>The member of an object with this name, or null.</summary>
        public JsonValue Get(string name)
        {
            for (int i = 0; i < Members.Count; i++)
                if (string.Equals(Members[i].Name, name, StringComparison.Ordinal))
                    return Members[i].Value;
            return null;
        }
    }

    public sealed class JsonParseException : Exception
    {
        public int Line { get; }
        public int Column { get; }

        public JsonParseException(string message, int line, int column) : base(message + " (line " + line.ToString(CultureInfo.InvariantCulture) + ", column " + column.ToString(CultureInfo.InvariantCulture) + ")")
        {
            Line = line;
            Column = column;
        }
    }

    /// <summary>
    /// A strict, bounded, hand-written JSON parser (RFC 8259: no comments, no trailing commas, no duplicate keys, no control characters inside strings) for configuration files such as <c>slo.json</c>.
    /// Hostile input is bounded: at most <see cref="MaxChars"/> characters, <see cref="MaxDepth"/> levels of nesting and <see cref="MaxNodes"/> values; numbers must be finite. A leading byte-order mark is skipped.
    /// Errors carry the line and column. Pure and thread-safe.
    /// </summary>
    public static class MiniJson
    {
        public const int MaxChars = 262_144;
        public const int MaxDepth = 16;
        public const int MaxNodes = 20_000;

        /// <summary>Parses <paramref name="text"/>; throws <see cref="JsonParseException"/> (and nothing else) when it is not valid JSON or passes a limit.</summary>
        public static JsonValue Parse(string text)
        {
            if (text == null)
                throw new JsonParseException("No text.", 1, 1);
            if (text.Length > MaxChars)
                throw new JsonParseException("The text is longer than " + MaxChars.ToString(CultureInfo.InvariantCulture) + " characters.", 1, 1);
            var p = new Parser(text);
            return p.ParseDocument();
        }

        public static bool TryParse(string text, out JsonValue value, out string error)
        {
            try
            {
                value = Parse(text);
                error = null;
                return true;
            }
            catch (JsonParseException e)
            {
                value = null;
                error = e.Message;
                return false;
            }
        }

        private sealed class Parser
        {
            private readonly string s;
            private int i;
            private int line = 1;
            private int lineStart;
            private int nodes;

            public Parser(string text)
            {
                s = text;
            }

            private int Column => i - lineStart + 1;

            private JsonParseException Error(string message) => new JsonParseException(message, line, Column);

            public JsonValue ParseDocument()
            {
                if (s.Length > 0 && s[0] == (char)0xFEFF)
                {
                    i = 1;
                    lineStart = 1;
                }
                SkipWhitespace();
                JsonValue v = ParseValue(0);
                SkipWhitespace();
                if (i < s.Length)
                    throw Error("Unexpected text after the value");
                return v;
            }

            private void SkipWhitespace()
            {
                while (i < s.Length)
                {
                    char c = s[i];
                    if (c == '\n')
                    {
                        i++;
                        line++;
                        lineStart = i;
                    }
                    else if (c == ' ' || c == '\t' || c == '\r')
                        i++;
                    else
                        break;
                }
            }

            private JsonValue ParseValue(int depth)
            {
                if (++nodes > MaxNodes)
                    throw Error("Too many values");
                if (i >= s.Length)
                    throw Error("Unexpected end of text");
                int startLine = line;
                int startColumn = Column;
                char c = s[i];
                switch (c)
                {
                    case '{':
                        return ParseObject(depth, startLine, startColumn);
                    case '[':
                        return ParseArray(depth, startLine, startColumn);
                    case '"':
                        return JsonValue.MakeString(ParseString(), startLine, startColumn);
                    case 't':
                        Expect("true");
                        return JsonValue.MakeBool(true, startLine, startColumn);
                    case 'f':
                        Expect("false");
                        return JsonValue.MakeBool(false, startLine, startColumn);
                    case 'n':
                        Expect("null");
                        return JsonValue.MakeNull(startLine, startColumn);
                    default:
                        if (c == '-' || (c >= '0' && c <= '9'))
                            return JsonValue.MakeNumber(ParseNumber(), startLine, startColumn);
                        throw Error("Unexpected character '" + Printable(c) + "'");
                }
            }

            private static string Printable(char c) => c < 0x20 || c > 0x7e ? "U+" + ((int)c).ToString("X4", CultureInfo.InvariantCulture) : c.ToString();

            private void Expect(string word)
            {
                if (string.CompareOrdinal(s, i, word, 0, word.Length) != 0)
                    throw Error("Expected '" + word + "'");
                i += word.Length;
                if (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] == '_'))
                    throw Error("Unexpected character after '" + word + "'");
            }

            private JsonValue ParseObject(int depth, int startLine, int startColumn)
            {
                if (depth >= MaxDepth)
                    throw Error("Nested more than " + MaxDepth.ToString(CultureInfo.InvariantCulture) + " levels");
                i++; // {
                var members = new List<JsonMember>();
                var seen = new HashSet<string>(StringComparer.Ordinal);
                SkipWhitespace();
                if (i < s.Length && s[i] == '}')
                {
                    i++;
                    return JsonValue.MakeObject(members, startLine, startColumn);
                }
                while (true)
                {
                    SkipWhitespace();
                    if (i >= s.Length)
                        throw Error("Unexpected end of text inside an object");
                    if (s[i] != '"')
                        throw Error("Expected a member name in double quotes");
                    int nameLine = line;
                    int nameColumn = Column;
                    string name = ParseString();
                    if (!seen.Add(name))
                        throw new JsonParseException("Duplicate member '" + name + "'", nameLine, nameColumn);
                    SkipWhitespace();
                    if (i >= s.Length || s[i] != ':')
                        throw Error("Expected ':' after the member name");
                    i++;
                    SkipWhitespace();
                    JsonValue v = ParseValue(depth + 1);
                    members.Add(new JsonMember(name, v, nameLine, nameColumn));
                    SkipWhitespace();
                    if (i >= s.Length)
                        throw Error("Unexpected end of text inside an object");
                    if (s[i] == ',')
                    {
                        i++;
                        continue;
                    }
                    if (s[i] == '}')
                    {
                        i++;
                        return JsonValue.MakeObject(members, startLine, startColumn);
                    }
                    throw Error("Expected ',' or '}'");
                }
            }

            private JsonValue ParseArray(int depth, int startLine, int startColumn)
            {
                if (depth >= MaxDepth)
                    throw Error("Nested more than " + MaxDepth.ToString(CultureInfo.InvariantCulture) + " levels");
                i++; // [
                var items = new List<JsonValue>();
                SkipWhitespace();
                if (i < s.Length && s[i] == ']')
                {
                    i++;
                    return JsonValue.MakeArray(items, startLine, startColumn);
                }
                while (true)
                {
                    SkipWhitespace();
                    items.Add(ParseValue(depth + 1));
                    SkipWhitespace();
                    if (i >= s.Length)
                        throw Error("Unexpected end of text inside an array");
                    if (s[i] == ',')
                    {
                        i++;
                        continue;
                    }
                    if (s[i] == ']')
                    {
                        i++;
                        return JsonValue.MakeArray(items, startLine, startColumn);
                    }
                    throw Error("Expected ',' or ']'");
                }
            }

            private string ParseString()
            {
                i++; // opening quote
                var sb = new StringBuilder();
                while (true)
                {
                    if (i >= s.Length)
                        throw Error("Unterminated string");
                    char c = s[i];
                    if (c == '"')
                    {
                        i++;
                        return sb.ToString();
                    }
                    if (c < 0x20)
                        throw Error("A control character inside a string must be escaped");
                    if (c != '\\')
                    {
                        sb.Append(c);
                        i++;
                        continue;
                    }
                    i++;
                    if (i >= s.Length)
                        throw Error("Unterminated escape");
                    char e = s[i++];
                    switch (e)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            AppendUnicodeEscape(sb);
                            break;
                        default:
                            i--;
                            throw Error("Unknown escape '\\" + Printable(e) + "'");
                    }
                    if (sb.Length > MaxChars)
                        throw Error("String too long");
                }
            }

            // after an escape letter u: four hex digits; a surrogate pair written as two escapes stays a pair, a lone surrogate becomes U+FFFD
            private void AppendUnicodeEscape(StringBuilder sb)
            {
                char c = (char)ReadFourHex();
                if (char.IsHighSurrogate(c))
                {
                    if (i + 6 <= s.Length && s[i] == '\\' && s[i + 1] == 'u')
                    {
                        int save = i;
                        i += 2;
                        char low = (char)ReadFourHex();
                        if (char.IsLowSurrogate(low))
                        {
                            sb.Append(c).Append(low);
                            return;
                        }
                        i = save; // the next escape is something else: read it on its own
                    }
                    sb.Append((char)0xFFFD);
                    return;
                }
                if (char.IsLowSurrogate(c))
                {
                    sb.Append((char)0xFFFD);
                    return;
                }
                sb.Append(c);
            }

            private int ReadFourHex()
            {
                if (i + 4 > s.Length)
                    throw Error("Incomplete unicode escape");
                int v = 0;
                for (int k = 0; k < 4; k++)
                {
                    char h = s[i + k];
                    int d;
                    if (h >= '0' && h <= '9')
                        d = h - '0';
                    else if (h >= 'a' && h <= 'f')
                        d = h - 'a' + 10;
                    else if (h >= 'A' && h <= 'F')
                        d = h - 'A' + 10;
                    else
                        throw Error("Bad unicode escape");
                    v = v * 16 + d;
                }
                i += 4;
                return v;
            }

            private double ParseNumber()
            {
                int start = i;
                if (s[i] == '-')
                    i++;
                if (i >= s.Length)
                    throw Error("Incomplete number");
                if (s[i] == '0')
                    i++;
                else if (s[i] >= '1' && s[i] <= '9')
                {
                    while (i < s.Length && s[i] >= '0' && s[i] <= '9')
                        i++;
                }
                else
                    throw Error("Bad number");
                if (i < s.Length && s[i] == '.')
                {
                    i++;
                    int digits = i;
                    while (i < s.Length && s[i] >= '0' && s[i] <= '9')
                        i++;
                    if (i == digits)
                        throw Error("Digits expected after the decimal point");
                }
                if (i < s.Length && (s[i] == 'e' || s[i] == 'E'))
                {
                    i++;
                    if (i < s.Length && (s[i] == '+' || s[i] == '-'))
                        i++;
                    int digits = i;
                    while (i < s.Length && s[i] >= '0' && s[i] <= '9')
                        i++;
                    if (i == digits)
                        throw Error("Digits expected in the exponent");
                }
                if (i - start > 64)
                    throw Error("Number too long");
                double v;
                if (!double.TryParse(s.Substring(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture, out v) || double.IsInfinity(v) || double.IsNaN(v))
                    throw Error("Number out of range");
                return v;
            }
        }
    }
}
