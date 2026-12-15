using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace GameNet.Security
{
    public sealed class RpcScanFinding
    {
        public string File;
        public int Line;
        public string Message;

        public override string ToString() => File + ":" + Line + ": " + Message;
    }

    /// <summary>
    /// Finds client-callable server handlers (methods marked <c>[ServerRpc]</c>, in any spelling: <c>[FishNet.Object.ServerRpc(...)]</c>, <c>[Preserve, ServerRpc]</c>, <c>[ServerRpcAttribute]</c>) that do not pass the shared gate first.
    /// Every such method must START with <c>if (!NetRpcGuard.Enter(...)) return;</c> - the statement must really leave when the gate says no, and the call must name an <c>RpcId</c> that is defined with
    /// <c>NetRpcGuard.Define</c> (in this file or another file of the same folder: a partial class) - so a stranger, a flood or an oversized payload is refused before anything is parsed, allocated or done. A handler that
    /// answers to anybody (<c>RequireOwnership = false</c>) must identify the caller with its own <c>NetworkConnection conn = null</c> parameter, never <c>this</c> (that would charge, and log in, the object's OWNER).
    /// A handler that must stay open on purpose carries the comment <c>// rpc-guard-ok: reason</c> on one of the two lines above its attribute.
    /// <para>The two other ways a client can reach the server without an RPC - Fish-Net's prediction input <c>[Replicate]</c> and <c>RegisterBroadcast</c> - are not gated by <c>NetRpcGuard</c>; each one must carry the same
    /// <c>// rpc-guard-ok: what bounds it</c> comment, so that it stays a conscious decision.</para>
    /// <para>This is the mechanical half of the protection: it runs as a unit test, as a menu command and before every build in the editor, and as <c>Tools~/rpc_lint.py</c> in CI, so a handler added next year cannot ship unguarded.
    /// It reads text only (no compiler), ignores comments and string contents, and has no dependency on Unity or Fish-Net. <c>Tools~/rpc_lint.py</c> does the same on the same cases (<c>Tools~/rpc_lint_corpus.txt</c>).</para>
    /// </summary>
    public static class RpcSourceScanner
    {
        private static readonly Regex Attribute = new Regex(@"\[[^\]]*?\bServerRpc(?:Attribute)?\b[^\]]*\]", RegexOptions.Compiled);
        private static readonly Regex ReplicateAttribute = new Regex(@"\[[^\]]*?\bReplicate(?:Attribute)?\b[^\]]*\]", RegexOptions.Compiled);
        private static readonly Regex Broadcast = new Regex(@"\bRegisterBroadcast\b", RegexOptions.Compiled);
        private static readonly Regex FirstStatement = new Regex(@"\G\s*if\s*\(\s*!\s*NetRpcGuard\s*\.\s*Enter\s*\(", RegexOptions.Compiled);
        private static readonly Regex ReturnKeyword = new Regex(@"\breturn\b", RegexOptions.Compiled);
        private static readonly Regex Identifier = new Regex(@"[A-Za-z_]\w*", RegexOptions.Compiled);
        private static readonly Regex Definition = new Regex(@"\bRpcId\s+(\w+)\s*=\s*NetRpcGuard\s*\.\s*Define\s*\(", RegexOptions.Compiled);
        private static readonly Regex NoOwnership = new Regex(@"RequireOwnership\s*=\s*false", RegexOptions.Compiled);

        public static List<RpcScanFinding> Scan(string path, string text) => Scan(path, text, null);

        /// <param name="knownRpcIds">Names of <c>RpcId</c> fields defined in other files (the other halves of a partial class); the ones defined in <paramref name="text"/> are always known.</param>
        public static List<RpcScanFinding> Scan(string path, string text, ICollection<string> knownRpcIds)
        {
            var found = new List<RpcScanFinding>();
            if (string.IsNullOrEmpty(text) || (text.IndexOf("ServerRpc", StringComparison.Ordinal) < 0 && text.IndexOf("Replicate", StringComparison.Ordinal) < 0 && text.IndexOf("RegisterBroadcast", StringComparison.Ordinal) < 0))
                return found;
            string code = StripCommentsAndStrings(text);
            string[] rawLines = text.Split('\n');
            var defined = new HashSet<string>(StringComparer.Ordinal);
            if (knownRpcIds != null)
                foreach (string id in knownRpcIds)
                    defined.Add(id);
            foreach (string id in DefinedInCode(code))
                defined.Add(id);
            foreach (Match m in Attribute.Matches(code))
            {
                int attributeLine = LineOf(code, m.Index);
                if (Exempt(rawLines, attributeLine))
                    continue;
                int brace = code.IndexOf('{', m.Index + m.Length);
                int semicolon = code.IndexOf(';', m.Index + m.Length);
                if (brace < 0 || (semicolon >= 0 && semicolon < brace))
                {
                    found.Add(new RpcScanFinding { File = path, Line = attributeLine, Message = "[ServerRpc] without a method body" });
                    continue;
                }
                string signature = code.Substring(m.Index + m.Length, brace - (m.Index + m.Length));
                string problem = CheckGate(code, brace, NoOwnership.IsMatch(m.Value), signature, defined, out int line);
                if (problem != null)
                    found.Add(new RpcScanFinding { File = path, Line = line, Message = problem });
            }
            foreach (Match m in ReplicateAttribute.Matches(code))
            {
                int line = LineOf(code, m.Index);
                if (!Exempt(rawLines, line))
                    found.Add(new RpcScanFinding { File = path, Line = line, Message = "[Replicate] is a way for a client to reach the server that NetRpcGuard does not gate: say what bounds it with  // rpc-guard-ok: reason  above it" });
            }
            foreach (Match m in Broadcast.Matches(code))
            {
                int line = LineOf(code, m.Index);
                if (!Exempt(rawLines, line))
                    found.Add(new RpcScanFinding { File = path, Line = line, Message = "RegisterBroadcast is a way for a client to reach the server that NetRpcGuard does not gate: gate it by hand and say so with  // rpc-guard-ok: reason  above it" });
            }
            return found;
        }

        /// <summary>The comment that exempts an entry point: on its own line or one of the two above it (comments are read from the original text).</summary>
        private static bool Exempt(string[] rawLines, int line)
        {
            var above = new StringBuilder();
            for (int i = Math.Max(0, line - 3); i < line && i < rawLines.Length; i++)
                above.Append(rawLines[i]).Append(' ');
            return above.ToString().IndexOf("rpc-guard-ok", StringComparison.Ordinal) >= 0;
        }

        /// <summary>The names of the <c>RpcId</c> fields a source text defines with <c>NetRpcGuard.Define</c> (what a comment or a string says does not count).</summary>
        public static List<string> DefinedRpcIds(string source) => string.IsNullOrEmpty(source) ? new List<string>() : DefinedInCode(StripCommentsAndStrings(source));

        private static List<string> DefinedInCode(string code)
        {
            var names = new List<string>();
            foreach (Match m in Definition.Matches(code))
                names.Add(m.Groups[1].Value);
            return names;
        }

        /// <summary>Null when the handler body starting at <paramref name="brace"/> opens with a real gate; otherwise what is wrong with it.</summary>
        private static string CheckGate(string code, int brace, bool noOwnership, string signature, HashSet<string> defined, out int line)
        {
            int start = brace + 1;
            while (start < code.Length && char.IsWhiteSpace(code[start]))
                start++;
            line = LineOf(code, start);
            Match first = FirstStatement.Match(code, brace + 1);
            if (!first.Success)
            {
                int end = code.IndexOf('\n', start);
                string snippet = (end < 0 ? code.Substring(start) : code.Substring(start, end - start)).Trim();
                if (snippet.Length > 70)
                    snippet = snippet.Substring(0, 70);
                return "a [ServerRpc] handler does not start with \"if (!NetRpcGuard.Enter(...)) return;\" (it starts with: " + snippet + ")";
            }
            line = LineOf(code, first.Index + first.Length - 1);
            int open = first.Index + first.Length; // just after "Enter("
            int close = MatchingParenthesis(code, open);
            if (close < 0)
                return "the gate call \"NetRpcGuard.Enter(\" is never closed";
            List<string> args = SplitArguments(code.Substring(open, close - open));
            // the statement must leave the handler when the gate says no
            int p = close + 1;
            while (p < code.Length && char.IsWhiteSpace(code[p]))
                p++;
            if (p >= code.Length || code[p] != ')')
                return "the gate must be the whole condition:  if (!NetRpcGuard.Enter(...)) return;";
            p++;
            while (p < code.Length && char.IsWhiteSpace(code[p]))
                p++;
            if (!LeavesTheHandler(code, p))
                return "the handler goes on when the gate says no: the statement after if (!NetRpcGuard.Enter(...)) must be  return;";
            if (args.Count < 2)
                return "NetRpcGuard.Enter needs the caller's connection and the call's RpcId";
            if (noOwnership)
            {
                if (args[0].Trim() == "this" || args[0].Trim() == "null")
                    return "a [ServerRpc(RequireOwnership = false)] handler can be called by anybody: identify the caller with its own  NetworkConnection conn = null  parameter  (NetRpcGuard.Enter(conn, MyRpc)), not with " + args[0].Trim();
                if (signature.IndexOf("NetworkConnection", StringComparison.Ordinal) < 0)
                    return "a [ServerRpc(RequireOwnership = false)] handler needs a  NetworkConnection conn = null  parameter to know who called";
            }
            bool named = false;
            for (int i = 1; i < args.Count && !named; i++)
                foreach (Match id in Identifier.Matches(args[i]))
                    if (defined.Contains(id.Value))
                    {
                        named = true;
                        break;
                    }
            if (!named)
                return "NetRpcGuard.Enter must name an RpcId that is defined with NetRpcGuard.Define (a  static readonly RpcId  field of this class); none of the arguments is one";
            return null;
        }

        private static bool LeavesTheHandler(string code, int p)
        {
            if (p >= code.Length)
                return false;
            if (code[p] == '{')
            {
                int end = MatchingBrace(code, p + 1);
                if (end < 0)
                    return false;
                return ReturnKeyword.IsMatch(code.Substring(p + 1, end - p - 1));
            }
            return string.CompareOrdinal(code, p, "return", 0, 6) == 0 && (p + 6 >= code.Length || !(char.IsLetterOrDigit(code[p + 6]) || code[p + 6] == '_'));
        }

        // index of the ')' that closes the parenthesis opened just before <from>; strings and comments are already blanked
        private static int MatchingParenthesis(string code, int from)
        {
            int depth = 1;
            for (int i = from; i < code.Length; i++)
            {
                if (code[i] == '(')
                    depth++;
                else if (code[i] == ')' && --depth == 0)
                    return i;
            }
            return -1;
        }

        private static int MatchingBrace(string code, int from)
        {
            int depth = 1;
            for (int i = from; i < code.Length; i++)
            {
                if (code[i] == '{')
                    depth++;
                else if (code[i] == '}' && --depth == 0)
                    return i;
            }
            return -1;
        }

        private static List<string> SplitArguments(string text)
        {
            var args = new List<string>();
            int depth = 0, last = 0;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '(' || c == '[' || c == '{')
                    depth++;
                else if (c == ')' || c == ']' || c == '}')
                    depth--;
                else if (c == ',' && depth == 0)
                {
                    args.Add(text.Substring(last, i - last));
                    last = i + 1;
                }
            }
            args.Add(text.Substring(last));
            return args;
        }

        /// <summary>Scans every .cs file below <paramref name="folder"/> (not Library, Temp, obj, bin, .git or folders ending in ~).</summary>
        public static List<RpcScanFinding> ScanFolder(string folder)
        {
            var found = new List<RpcScanFinding>();
            if (!Directory.Exists(folder))
                return found;
            var pending = new Stack<string>();
            pending.Push(folder);
            while (pending.Count > 0)
            {
                string dir = pending.Pop();
                foreach (string sub in Directory.GetDirectories(dir))
                {
                    string name = Path.GetFileName(sub);
                    if (name == "Library" || name == "Temp" || name == "obj" || name == "bin" || name == ".git" || name.EndsWith("~", StringComparison.Ordinal))
                        continue;
                    pending.Push(sub);
                }
                // the RpcIds of a folder are known to all of its files (a partial class keeps them in one half and uses them in the other)
                var texts = new List<KeyValuePair<string, string>>();
                var known = new List<string>();
                foreach (string file in Directory.GetFiles(dir, "*.cs"))
                {
                    string text;
                    try
                    {
                        text = File.ReadAllText(file, Encoding.UTF8);
                    }
                    catch (IOException)
                    {
                        continue;
                    }
                    texts.Add(new KeyValuePair<string, string>(file, text));
                    if (text.IndexOf("NetRpcGuard", StringComparison.Ordinal) >= 0)
                        known.AddRange(DefinedRpcIds(text));
                }
                foreach (KeyValuePair<string, string> f in texts)
                    found.AddRange(Scan(f.Key, f.Value, known));
            }
            return found;
        }

        private static int LineOf(string text, int index)
        {
            int line = 1;
            int stop = Math.Min(index, text.Length);
            for (int i = 0; i < stop; i++)
                if (text[i] == '\n')
                    line++;
            return line;
        }

        /// <summary>The text with comments removed and string contents blanked (offsets and line numbers are kept).</summary>
        internal static string StripCommentsAndStrings(string text)
        {
            var sb = new StringBuilder(text.Length);
            int i = 0, n = text.Length;
            while (i < n)
            {
                char c = text[i];
                if (c == '/' && i + 1 < n && text[i + 1] == '/')
                {
                    while (i < n && text[i] != '\n')
                    {
                        sb.Append(' ');
                        i++;
                    }
                }
                else if (c == '/' && i + 1 < n && text[i + 1] == '*')
                {
                    sb.Append("  ");
                    i += 2;
                    while (i < n && !(text[i] == '*' && i + 1 < n && text[i + 1] == '/'))
                    {
                        sb.Append(text[i] == '\n' ? '\n' : ' ');
                        i++;
                    }
                    if (i < n)
                    {
                        sb.Append("  ");
                        i += 2;
                    }
                }
                else if (c == '@' && i + 1 < n && text[i + 1] == '"')
                {
                    sb.Append("@\"");
                    i += 2;
                    while (i < n)
                    {
                        if (text[i] == '"' && i + 1 < n && text[i + 1] == '"')
                        {
                            sb.Append("  ");
                            i += 2;
                        }
                        else if (text[i] == '"')
                            break;
                        else
                        {
                            sb.Append(text[i] == '\n' ? '\n' : ' ');
                            i++;
                        }
                    }
                    if (i < n)
                    {
                        sb.Append('"');
                        i++;
                    }
                }
                else if (c == '"')
                {
                    sb.Append('"');
                    i++;
                    while (i < n && text[i] != '"' && text[i] != '\n')
                    {
                        if (text[i] == '\\' && i + 1 < n)
                        {
                            sb.Append("  ");
                            i += 2;
                        }
                        else
                        {
                            sb.Append(' ');
                            i++;
                        }
                    }
                    if (i < n && text[i] == '"')
                    {
                        sb.Append('"');
                        i++;
                    }
                }
                else if (c == '\'')
                {
                    // a char literal: '"' must not open a string
                    sb.Append('\'');
                    i++;
                    while (i < n && text[i] != '\'' && text[i] != '\n')
                    {
                        if (text[i] == '\\' && i + 1 < n)
                        {
                            sb.Append("  ");
                            i += 2;
                        }
                        else
                        {
                            sb.Append(' ');
                            i++;
                        }
                    }
                    if (i < n && text[i] == '\'')
                    {
                        sb.Append('\'');
                        i++;
                    }
                }
                else
                {
                    sb.Append(c);
                    i++;
                }
            }
            return sb.ToString();
        }
    }
}
