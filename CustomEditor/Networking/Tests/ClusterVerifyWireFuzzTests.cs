#if (UNITY_INCLUDE_TESTS || UNITY_EDITOR) && SM_CLUSTER
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using GameNet.Cluster;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// An independent fuzzer for the node link's decoders (written without the producers' generator). Two families:
    /// (1) a SCHEMA-DRIVEN generator: it parses the layout text of <see cref="LinkSchema"/> and emits bytes for it, drawing every field from an adversarial pool (boundary numbers, inflated and overlong lengths, inflated counts,
    /// zero-length text where content is required, bad UTF-8, wrong enum members, duplicated items, trailing bytes, truncation);
    /// (2) BYTE MUTATION of independently built valid messages (bit flips, window replacement, insertion, deletion, duplication of a range, splice of two messages, truncation, length-field inflation).
    /// Oracles: only <see cref="ProtocolException"/>/refusal (LinkCodec.UnexpectedDecodeFaults stays 0), no decode takes more than a second, the bytes allocated by a decode are bounded by the INPUT length (an attacker
    /// cannot allocate by claiming), every accepted message satisfies the invariants written independently here and re-encodes to a canonical form that decodes to itself, the ACL holds for what was accepted.
    /// A failure prints the seed, the iteration and the input in hex.
    /// </summary>
    public class ClusterVerifyWireFuzzTests
    {
        private static int BaseSeed => int.TryParse(Environment.GetEnvironmentVariable("SM_VFUZZ_SEED"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int s) ? s : 20260611;

        private static int Iterations(int dflt) => int.TryParse(Environment.GetEnvironmentVariable("SM_VFUZZ_ITERATIONS"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : dflt;

        // ============================================================================================ the schema parser and the generator
        private abstract class Node
        {
            public string Name = "";
        }

        private sealed class Prim : Node { public string Type; }
        private sealed class EnumField : Node { public string EnumName; }
        private sealed class Str : Node { public int Max; public bool Required; public string Kind; } // Kind: id, hex, text
        private sealed class Blob : Node { public int Max; public bool Required; }
        private sealed class SecName : Node { }
        private sealed class ListOf : Node { public int Max; public List<Node> Items; }
        private sealed class Opt : Node { public List<Node> Items; }
        private sealed class Ref : Node { public string Record; }
        private sealed class When : Node { public string Field; public string Member; public List<Node> Items; }
        private sealed class Rest : Node { public string Kind; }

        private static List<string> SplitTop(string s)
        {
            var parts = new List<string>();
            int depth = 0;
            int start = -1;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == ' ' && depth == 0)
                {
                    if (start >= 0)
                        parts.Add(s.Substring(start, i - start));
                    start = -1;
                    continue;
                }
                if (start < 0)
                    start = i;
                if (c == '{' || c == '(')
                    depth++;
                else if (c == '}' || c == ')')
                    depth--;
            }
            if (start >= 0)
                parts.Add(s.Substring(start));
            return parts;
        }

        private static List<Node> ParseFields(string layout)
        {
            var nodes = new List<Node>();
            foreach (string token in SplitTop(layout))
            {
                int depth = 0;
                int colon = -1;
                for (int i = 0; i < token.Length; i++)
                {
                    char c = token[i];
                    if (c == '{' || c == '(')
                        depth++;
                    else if (c == '}' || c == ')')
                        depth--;
                    else if (c == ':' && depth == 0)
                    {
                        colon = i;
                        break;
                    }
                }
                // "name:type" or a bare type (an unnamed list item such as ref(session)); a colon inside the type of an unnamed item is at depth > 0
                string name = colon > 0 && !token.StartsWith("ref(", StringComparison.Ordinal) ? token.Substring(0, colon) : "";
                string type = colon > 0 && name.Length > 0 ? token.Substring(colon + 1) : token;
                Node n = ParseType(type);
                n.Name = name;
                nodes.Add(n);
            }
            return nodes;
        }

        private static int Num(string s) => int.Parse(s, CultureInfo.InvariantCulture);

        private static Node ParseType(string t)
        {
            switch (t)
            {
                case "u8": case "u16": case "u32": case "u64": case "i32": case "i64": case "bool": case "status":
                    return new Prim { Type = t };
                case "hex32": return new Str { Max = 32, Required = true, Kind = "hex" };
                case "hex?32": return new Str { Max = 32, Required = false, Kind = "hex" };
                case "secname": return new SecName();
            }
            if (t.StartsWith("enum(", StringComparison.Ordinal))
                return new EnumField { EnumName = t.Substring(5, t.Length - 6) };
            if (t.StartsWith("id<", StringComparison.Ordinal))
                return new Str { Max = Num(t.Substring(3, t.Length - 4)), Required = true, Kind = "id" };
            if (t.StartsWith("id?<", StringComparison.Ordinal))
                return new Str { Max = Num(t.Substring(4, t.Length - 5)), Required = false, Kind = "id" };
            if (t.StartsWith("text+<", StringComparison.Ordinal))
                return new Str { Max = Num(t.Substring(6, t.Length - 7)), Required = true, Kind = "text" };
            if (t.StartsWith("text<", StringComparison.Ordinal))
                return new Str { Max = Num(t.Substring(5, t.Length - 6)), Required = false, Kind = "text" };
            if (t.StartsWith("bytes+<", StringComparison.Ordinal))
                return new Blob { Max = Num(t.Substring(7, t.Length - 8)), Required = true };
            if (t.StartsWith("bytes<", StringComparison.Ordinal))
                return new Blob { Max = Num(t.Substring(6, t.Length - 7)), Required = false };
            if (t.StartsWith("ref(", StringComparison.Ordinal))
                return new Ref { Record = t.Substring(4, t.Length - 5) };
            if (t.StartsWith("rest(", StringComparison.Ordinal))
                return new Rest { Kind = t.Substring(5, t.Length - 6) };
            if (t.StartsWith("list<", StringComparison.Ordinal))
            {
                int gt = t.IndexOf('>');
                string body = t.Substring(t.IndexOf('{') + 1);
                body = body.Substring(0, body.Length - 1);
                return new ListOf { Max = Num(t.Substring(5, gt - 5)), Items = ParseFields(body) };
            }
            if (t.StartsWith("opt{", StringComparison.Ordinal))
                return new Opt { Items = ParseFields(t.Substring(4, t.Length - 5)) };
            if (t.StartsWith("when(", StringComparison.Ordinal))
            {
                int close = t.IndexOf(')');
                string cond = t.Substring(5, close - 5);
                string body = t.Substring(t.IndexOf('{') + 1);
                body = body.Substring(0, body.Length - 1);
                string[] kv = cond.Split('=');
                return new When { Field = kv[0], Member = kv[1], Items = ParseFields(body) };
            }
            throw new InvalidOperationException("unparsed layout type: " + t);
        }

        private static readonly Dictionary<string, List<Node>> ParsedRecords = BuildRecordTable();

        private static Dictionary<string, List<Node>> BuildRecordTable()
        {
            var d = new Dictionary<string, List<Node>>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, string> kv in LinkSchema.Records)
                d[kv.Key] = ParseFields(kv.Value);
            return d;
        }

        private static Type FindEnum(string name)
        {
            foreach (Type t in typeof(LinkOpcode).Assembly.GetTypes())
                if (t.IsEnum && t.Name == name)
                    return t;
            throw new InvalidOperationException("no enum " + name);
        }

        private sealed class Gen
        {
            public readonly Random R;
            public readonly List<byte> Out = new List<byte>();
            private readonly Dictionary<string, string> chosen = new Dictionary<string, string>(StringComparer.Ordinal);
            private readonly Dictionary<string, byte> chosenValue = new Dictionary<string, byte>(StringComparer.Ordinal);
            private int depth;

            /// <summary>Probability (0..1) that a given field is replaced by an adversarial value instead of a legal one.</summary>
            public double Evil;

            public Gen(int seed, double evil)
            {
                R = new Random(seed);
                Evil = evil;
            }

            private bool Bad() => R.NextDouble() < Evil;

            private static readonly string[] SectionNames = { "card", "profile", "progression", "vitals", "inventory", "wallet", "location", "knowledge", "injuries", "runes" };
            private const string IdChars = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-_:.";

            public void U(ulong v, int bytes)
            {
                for (int i = bytes - 1; i >= 0; i--)
                    Out.Add((byte)(v >> (8 * i)));
            }

            public void Var(ulong v)
            {
                while (v >= 0x80)
                {
                    Out.Add((byte)(v | 0x80));
                    v >>= 7;
                }
                Out.Add((byte)v);
            }

            private void VarOverlong(ulong v, int extra)
            {
                // a non-canonical spelling: continuation bytes that carry zero
                while (v >= 0x80)
                {
                    Out.Add((byte)(v | 0x80));
                    v >>= 7;
                }
                Out.Add((byte)(v | (extra > 0 ? 0x80UL : 0UL)));
                for (int i = 0; i < extra; i++)
                    Out.Add((byte)(i == extra - 1 ? 0 : 0x80));
            }

            private static readonly ulong[] BigNumbers = { 0, 1, 2, 7, 8, 63, 64, 65, 127, 128, 255, 256, 4095, 4096, 4097, 65535, 65536, 1u << 20, (1u << 22), (1u << 22) + 1, uint.MaxValue, 1UL << 32, (1UL << 63) - 1, 1UL << 63, ulong.MaxValue };

            private ulong Number(int bytes)
            {
                ulong max = bytes >= 8 ? ulong.MaxValue : (1UL << (8 * bytes)) - 1;
                if (Bad())
                    return BigNumbers[R.Next(BigNumbers.Length)] & max;
                switch (R.Next(4))
                {
                    case 0: return (ulong)R.Next(1, 5);
                    case 1: return (ulong)R.Next(1, 100000) & max;
                    case 2: return 0;
                    default: return ((ulong)R.Next() << 16 ^ (ulong)R.Next()) & max & 0x7fffffffffffUL;
                }
            }

            private void Length(ulong n)
            {
                if (!Bad())
                {
                    Var(n);
                    return;
                }
                switch (R.Next(7))
                {
                    case 0: Var(n + 1); break;
                    case 1: Var(n == 0 ? 1 : n - 1); break;
                    case 2: Var(n * 2 + 7); break;
                    case 3: Var(1UL << 32); break;
                    case 4: Var(ulong.MaxValue); break;
                    case 5: VarOverlong(n, 1 + R.Next(3)); break;
                    default: Var(0); break;
                }
            }

            private string RandomId(int min, int max)
            {
                int n = min + R.Next(Math.Max(1, max - min + 1));
                var sb = new StringBuilder(n);
                for (int i = 0; i < n; i++)
                    sb.Append(IdChars[R.Next(IdChars.Length)]);
                return sb.ToString();
            }

            private string RandomHex(int n)
            {
                var sb = new StringBuilder(n);
                for (int i = 0; i < n; i++)
                    sb.Append("0123456789abcdef"[R.Next(16)]);
                return sb.ToString();
            }

            private string EvilText(int max)
            {
                switch (R.Next(10))
                {
                    case 0: return new string('a', max + 1);
                    case 1: return "line1\nline2";
                    case 2: return "x‮y";
                    case 3: return "zero​width";
                    case 4: return "tab\there";
                    case 5: return " ";
                    case 6: return new string('é', Math.Max(1, max));
                    case 7: return char.ConvertFromUtf32(0x1f600) + "ok";
                    case 8: return "nul\0byte";
                    default: return "UPPER hex ABCDEF";
                }
            }

            private void EmitString(string s, int max)
            {
                byte[] b = Encoding.UTF8.GetBytes(s);
                Length((ulong)b.Length);
                Out.AddRange(b);
            }

            private void EmitBadUtf8()
            {
                byte[][] samples = { new byte[] { 0xff }, new byte[] { 0xc0, 0x80 }, new byte[] { 0xed, 0xa0, 0x80 }, new byte[] { 0xf4, 0x90, 0x80, 0x80 }, new byte[] { 0xe2, 0x82 } };
                byte[] b = samples[R.Next(samples.Length)];
                Var((ulong)b.Length);
                Out.AddRange(b);
            }

            private void EmitStr(Str f)
            {
                if (Bad())
                {
                    switch (R.Next(5))
                    {
                        case 0: EmitString("", f.Max); return;
                        case 1: EmitBadUtf8(); return;
                        case 2: EmitString(EvilText(f.Max), f.Max); return;
                        case 3: EmitString(f.Kind == "hex" ? RandomHex(R.Next(2) == 0 ? 31 : 33) : RandomId(f.Max + 1, f.Max + 2), f.Max); return;
                        default: EmitString("ABCDEFabcdef0123456789ABCDEFabcdef01", f.Max); return;
                    }
                }
                string s;
                switch (f.Kind)
                {
                    case "hex": s = f.Required || R.Next(3) > 0 ? RandomHex(32) : ""; break;
                    case "id": s = f.Required || R.Next(3) > 0 ? RandomId(1, Math.Min(f.Max, 1 + R.Next(20))) : ""; break;
                    default: s = f.Required || R.Next(3) > 0 ? RandomId(1, Math.Min(f.Max, 30)).Replace(':', ' ') : ""; break;
                }
                if (f.Kind == "hex" && !f.Required && R.Next(2) == 0)
                    s = "";
                EmitString(s, f.Max);
            }

            private void EmitBlob(Blob f)
            {
                int n = f.Required ? 1 + R.Next(40) : R.Next(40);
                if (Bad())
                    n = R.Next(3) == 0 ? 0 : (R.Next(2) == 0 ? f.Max + 1 : R.Next(40));
                // the claimed length may exceed the cap; the bytes that follow are always few (the attacker does not need to send what he claims)
                int real = Math.Min(n, 200);
                if (n <= 200 && !Bad())
                    Var((ulong)n);
                else
                    Length((ulong)n);
                for (int i = 0; i < real; i++)
                    Out.Add((byte)R.Next(256));
            }

            private byte EnumByte(string enumName, string fieldName)
            {
                Type t = FindEnum(enumName);
                if (enumName == "LeaseState" || enumName == "TransferState" || enumName == "RunState" || enumName == "TransferResolution")
                {
                    // numbers pinned by WireEnums
                    byte[] valid = enumName == "LeaseState" ? new byte[] { 1, 2 } : enumName == "TransferState" ? new byte[] { 1, 2, 3, 4, 5 } : enumName == "RunState" ? new byte[] { 0, 1, 2, 3 } : new byte[] { 1, 2, 3 };
                    byte v = Bad() ? (byte)R.Next(0, 9) : valid[R.Next(valid.Length)];
                    chosenValue[fieldName] = v;
                    chosen[fieldName] = v.ToString(CultureInfo.InvariantCulture);
                    return v;
                }
                var members = Enum.GetValues(t).Cast<object>().Select(o => Convert.ToByte(o, CultureInfo.InvariantCulture)).Distinct().ToArray();
                byte b = Bad() ? (byte)(R.Next(3) == 0 ? R.Next(256) : members.Max() + 1) : members[R.Next(members.Length)];
                chosenValue[fieldName] = b;
                chosen[fieldName] = Enum.IsDefined(t, Enum.ToObject(t, b)) ? Enum.ToObject(t, b).ToString() : "?" + b;
                return b;
            }

            public void Emit(List<Node> nodes)
            {
                if (++depth > 12)
                {
                    depth--;
                    return;
                }
                foreach (Node n in nodes)
                    EmitNode(n);
                depth--;
            }

            private void EmitNode(Node n)
            {
                switch (n)
                {
                    case Prim p:
                        switch (p.Type)
                        {
                            case "u8": U(Number(1), 1); break;
                            case "u16": U(Number(2), 2); break;
                            case "u32": U(Number(4), 4); break;
                            case "u64": U(Number(8), 8); break;
                            case "i32": U(Number(4), 4); break;
                            case "i64": U(Number(8), 8); break;
                            case "bool": Out.Add(Bad() ? (byte)(2 + R.Next(254)) : (byte)R.Next(2)); break;
                            case "status":
                                {
                                    byte v = Bad() ? (byte)R.Next(17, 40) : (byte)R.Next(0, 17);
                                    Out.Add(v);
                                    chosenValue[n.Name] = v;
                                    chosen[n.Name] = v == 0 ? "Ok" : "NotOk";
                                    break;
                                }
                        }
                        break;
                    case EnumField e:
                        Out.Add(EnumByte(e.EnumName, n.Name));
                        break;
                    case Str s: EmitStr(s); break;
                    case Blob b: EmitBlob(b); break;
                    case SecName _:
                        if (Bad())
                            EmitString(R.Next(3) == 0 ? "Inventory" : R.Next(2) == 0 ? "legacy_unknown" : "", 64);
                        else
                            EmitString(SectionNames[R.Next(SectionNames.Length)], 64);
                        break;
                    case ListOf l:
                        {
                            int real = R.Next(0, 4);
                            ulong claimed = (ulong)real;
                            if (Bad())
                            {
                                ulong[] claims = { 0, 1, (ulong)l.Max, (ulong)l.Max + 1, (ulong)real + 1, 1UL << 32, ulong.MaxValue, (ulong)Math.Max(0, real - 1) };
                                claimed = claims[R.Next(claims.Length)];
                            }
                            if (R.Next(10) == 0)
                                VarOverlong(claimed, 1);
                            else
                                Var(claimed);
                            for (int i = 0; i < real; i++)
                                Emit(l.Items);
                            if (Bad() && real > 0 && R.Next(3) == 0)
                            {
                                // a duplicated item: the same bytes again
                                int at = Math.Max(0, Out.Count - 12);
                                Out.AddRange(Out.GetRange(at, Out.Count - at));
                            }
                            break;
                        }
                    case Opt o:
                        {
                            bool present = R.Next(2) == 0;
                            Out.Add(Bad() ? (byte)(2 + R.Next(5)) : (byte)(present ? 1 : 0));
                            if (present)
                                Emit(o.Items);
                            break;
                        }
                    case Ref r:
                        Emit(ParsedRecords[r.Record]);
                        break;
                    case When w:
                        if (chosen.TryGetValue(w.Field, out string member) && member == w.Member)
                            Emit(w.Items);
                        else if (Bad() && R.Next(2) == 0)
                            Emit(w.Items);
                        break;
                    case Rest rest:
                        {
                            if (rest.Kind == "request")
                            {
                                byte op = chosenValue.TryGetValue("op", out byte v) ? v : (byte)1;
                                string layout = RpcOps.TryGet(op, out RpcOpInfo info) ? LinkSchema.RequestBody(info.Op) : null;
                                if (layout != null)
                                    Emit(ParseFields(layout));
                            }
                            else
                            {
                                byte op = chosenValue.TryGetValue("op", out byte v) ? v : (byte)1;
                                bool ok = !chosenValue.TryGetValue("dbStatus", out byte st) || st == 0;
                                string layout = RpcOps.TryGet(op, out RpcOpInfo info) ? LinkSchema.Result(info.Op, ok) : null;
                                if (layout != null)
                                    Emit(ParseFields(layout));
                            }
                            break;
                        }
                }
            }
        }

        // ============================================================================================ independent corpus (own constructors, own values)
        private static string H(int seed)
        {
            var r = new Random(seed);
            var sb = new StringBuilder();
            for (int i = 0; i < 32; i++)
                sb.Append("0123456789abcdef"[r.Next(16)]);
            return sb.ToString();
        }

        private static SaveSet Set(string nonce, params string[] kv)
        {
            var s = new SaveSet { Nonce = nonce };
            for (int i = 0; i + 1 < kv.Length; i += 2)
                s.Sections[kv[i]] = kv[i + 1];
            return s;
        }

        private static LinkToken Tok(int seed) => new LinkToken(H(seed), "city", 3);

        private static LinkCharacter Chr(int seed, bool lease, bool transfer, params string[] sections)
        {
            var host = new HostRef("city-1", 4, "city");
            var secs = new List<SectionData>();
            for (int i = 0; i + 1 < sections.Length; i += 2)
                secs.Add(new SectionData { Name = sections[i], Data = sections[i + 1], Version = 1 });
            LinkLease l = lease ? new LinkLease(host, 3, transfer ? LeaseState.InTransit : LeaseState.Active, 30_000) : null;
            LinkTransfer t = transfer ? new LinkTransfer(H(seed + 50), host, "dungeon-2", "dungeon:run:ab", 15_000, 9, 2, TransferState.Begun) : null;
            return new LinkCharacter(H(seed), "ps-" + seed, "Name " + seed, 9, 3, H(seed + 70), "", l, t, null, secs);
        }

        private static List<byte[]> Corpus()
        {
            var list = new List<ClusterMessage>
            {
                new LinkHeartbeat(1, 0, new LinkLoad(3, 1, 12, 0)),
                new LinkHeartbeat(ulong.MaxValue, ulong.MaxValue, new LinkLoad(1_000_000, 100_000, 600_000, 100_000_000)),
                new LinkNodeReport(H(1), 2, new[] { new LinkSessionInfo(1, H(2), LinkSessionState.Active, 3), new LinkSessionInfo(2, H(3), LinkSessionState.Parked, 4) },
                    new[] { new LinkRunInfo("run:a", RunState.Open, new[] { "p1", "p2" }), new LinkRunInfo("run:b", RunState.Closed, new string[0]) }, new LinkCapacity(50, 4)),
                new LinkNodeReport(H(4), 1, new LinkSessionInfo[0], new LinkRunInfo[0], new LinkCapacity(0, 0)),
                new LinkResolveRequest(5),
                new LinkRunReady("run:abc"),
                new LinkRunEnded("run:abc", RunEndKind.Failed),
                new LinkClientOpen(1, "203.0.113.9"),
                new LinkClientOpen(2, ""),
                new LinkClientFrame(3, new byte[] { 1, 2, 3, 4 }),
                new LinkClientClosed(4),
                new LinkClientViolation(5, "oversized", 1500),
                new LinkEnterResult(6, LinkEnterReason.Ok),
                new LinkEnterResult(6, LinkEnterReason.CharacterUnavailable),
                new LinkWorldLeft(7),
                new LinkShutdown(ShutdownReason.Drain),
                new LinkHeartbeatAck(1, 1),
                new LinkReleaseCharacter(H(5), 4),
                new LinkTransferResolved(H(6), H(7), TransferResolution.Accepted),
                new LinkPrepareRun("run:x", "crypt", new[] { "a", "b" }, 4, 60_000),
                new LinkCloseRun("run:x"),
                new LinkPolicy(1, true, false, new[] { "ban-1", "ban-2" }),
                new LinkToClient(8, new byte[] { 9, 9, 9 }),
                new LinkGatewayEvent(9, LinkGatewayKind.EnterWorld, "ps-1", H(8), "", "", 5, "", false),
                new LinkGatewayEvent(9, LinkGatewayKind.Redeemed, "ps-1", H(8), H(9), "run:x", 0, "", false),
                new LinkGatewayEvent(9, LinkGatewayKind.Closed, "", "", "", "", 0, "bye", true),
                new LinkResolved(3, ResolveState.Unknown, null),
                new LinkResolved(3, ResolveState.InFlight, null),
                new LinkResolved(3, ResolveState.Executed, LinkResponse.Executed(3, RpcOp.RenewLease, DbStatus.Ok, new RpcRenewResult(45_000))),
                new LinkResolved(3, ResolveState.Executed, LinkResponse.Executed(3, RpcOp.SaveMany, DbStatus.Conflict, new RpcSaveManyFailure(1))),
            };
            ulong id = 10;
            Func<RpcBody, ClusterMessage> req = b => new LinkRequest(id++, 5000, 3, b);
            list.Add(req(new RpcAcquireLease(H(10), "city")));
            list.Add(req(new RpcRenewLease(Tok(11))));
            list.Add(req(new RpcSave(Tok(12), 4, Set(H(13), "inventory", "{\"a\":1}", "wallet", null))));
            list.Add(req(new RpcRelease(Tok(14), 5, Set(H(15), "vitals", "{}"))));
            list.Add(req(new RpcRelease(Tok(16), 5, null)));
            list.Add(req(new RpcSaveMany(new[] { new LinkSaveItem(Tok(17), 1, Set(H(18), "wallet", "{}")), new LinkSaveItem(Tok(19), 2, Set(H(20), "wallet", "é日")) })));
            list.Add(req(new RpcBeginTransfer(Tok(21), 6, Set(H(22), "location", "{}"), "dungeon-1", "run:x")));
            list.Add(req(new RpcBeginTransfer(Tok(23), 6, Set(H(24)), "", "", LinkRole.City)));
            list.Add(req(new RpcAcceptTransfer(H(25), H(26))));
            list.Add(req(new RpcAbortTransfer(Tok(27), H(28))));
            list.Add(req(new RpcGetCharacterHeader(H(29))));
            list.Add(req(new RpcReport(ReportKind.Evidence, H(30), "speed 12.5 over 2 s")));
            list.Add(req(new RpcReport(ReportKind.Info, "", "")));
            list.Add(req(new RpcAllocateRun("party-1", "crypt", new[] { "p1", "p2" })));
            Func<RpcOp, DbStatus, RpcResult, ClusterMessage> resp = (op, st, body) => LinkResponse.Executed(id++, op, st, body);
            list.Add(resp(RpcOp.AcquireLease, DbStatus.Ok, new RpcGrantResult(new LinkGrant(Chr(40, true, false, "inventory", "{\"x\":1}", "wallet", "{}"), "old lease"))));
            list.Add(resp(RpcOp.AcquireLease, DbStatus.Held, null));
            list.Add(resp(RpcOp.RenewLease, DbStatus.Ok, new RpcRenewResult(44_000)));
            list.Add(resp(RpcOp.Save, DbStatus.Ok, new RpcSaveResult(10, 40_000)));
            list.Add(resp(RpcOp.SaveMany, DbStatus.Ok, new RpcSaveManyResult(new long[] { 3, 4 })));
            list.Add(resp(RpcOp.BeginTransfer, DbStatus.Ok, new RpcBeginTransferResult(H(41), 20_000, 5, "run:x")));
            list.Add(resp(RpcOp.GetCharacterHeader, DbStatus.Ok, new RpcHeaderResult(Chr(42, true, true))));
            list.Add(resp(RpcOp.AllocateRun, DbStatus.Ok, RpcAllocateRunResult.Ok("run:q", "dungeon-1")));
            list.Add(resp(RpcOp.AllocateRun, DbStatus.Ok, RpcAllocateRunResult.Refused(AllocateRefusal.MemberInRun)));
            list.Add(LinkResponse.NotRun(77, RpcOp.Save, RpcOutcome.Refused, RefuseReason.Frozen));
            list.Add(LinkResponse.NotRun(78, RpcOp.Save, RpcOutcome.Busy));
            return list.Select(LinkCodec.Encode).ToList();
        }

        // ============================================================================================ mutation
        private static byte[] Mutate(Random r, List<byte[]> corpus, byte[] src)
        {
            var b = new List<byte>(src);
            int rounds = 1 + r.Next(3);
            for (int k = 0; k < rounds; k++)
            {
                if (b.Count == 0)
                    b.Add((byte)r.Next(256));
                int at = r.Next(b.Count);
                switch (r.Next(12))
                {
                    case 0: b[at] ^= (byte)(1 << r.Next(8)); break;
                    case 1: b[at] = new byte[] { 0, 1, 0x7f, 0x80, 0xff, 0x20, 0xc0 }[r.Next(7)]; break;
                    case 2: b.Insert(at, (byte)r.Next(256)); break;
                    case 3: b.RemoveAt(at); break;
                    case 4: // truncate
                        b.RemoveRange(at, b.Count - at);
                        break;
                    case 5: // trailing garbage
                        for (int i = r.Next(1, 20); i > 0; i--)
                            b.Add((byte)r.Next(256));
                        break;
                    case 6: // duplicate a range
                        {
                            int len = Math.Min(b.Count - at, 1 + r.Next(40));
                            b.InsertRange(at, b.GetRange(at, len));
                            break;
                        }
                    case 7: // splice: prefix of this + suffix of another message
                        {
                            byte[] other = corpus[r.Next(corpus.Count)];
                            int cut = r.Next(1, Math.Max(2, other.Length));
                            b.RemoveRange(at, b.Count - at);
                            for (int i = cut; i < other.Length; i++)
                                b.Add(other[i]);
                            break;
                        }
                    case 8: // length-field inflation: a LEB128 of a big value over a window
                        {
                            ulong v = new ulong[] { 0x1000, 1UL << 22, 1UL << 31, 1UL << 40, ulong.MaxValue }[r.Next(5)];
                            var enc = new List<byte>();
                            while (v >= 0x80)
                            {
                                enc.Add((byte)(v | 0x80));
                                v >>= 7;
                            }
                            enc.Add((byte)v);
                            int len = Math.Min(b.Count - at, 1 + r.Next(2));
                            b.RemoveRange(at, len);
                            b.InsertRange(at, enc);
                            break;
                        }
                    case 9: // zero a window (a zero-length string where content is required)
                        {
                            int len = Math.Min(b.Count - at, 1 + r.Next(4));
                            for (int i = 0; i < len; i++)
                                b[at + i] = 0;
                            break;
                        }
                    case 10: // swap two bytes
                        {
                            int o = r.Next(b.Count);
                            byte t = b[at];
                            b[at] = b[o];
                            b[o] = t;
                            break;
                        }
                    default: // change the opcode to another real one
                        b[0] = corpus[r.Next(corpus.Count)][0];
                        break;
                }
            }
            return b.ToArray();
        }

        // ============================================================================================ the oracle
        private static readonly LinkRole[] Roles = { LinkRole.City, LinkRole.Dungeon, LinkRole.Zone };
        private static readonly string[] SectionAllow = SectionPolicy.GameSections;

        private sealed class Stats
        {
            public long Cases, Accepted, Refused;
            public long MaxTicks;
            public double MaxAllocRatio;
            public string WorstInput = "";
        }

        private static string HexOf(byte[] b)
        {
            var sb = new StringBuilder(b.Length * 2);
            foreach (byte x in b)
                sb.Append(x.ToString("x2", CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        private static string Where(string family, int seed, int iteration, byte[] input) => " [family " + family + ", seed " + seed + ", iteration " + iteration + ", input (" + input.Length + " bytes) " + (input.Length > 600 ? HexOf(input.Take(600).ToArray()) + "..." : HexOf(input)) + "]";

        /// <summary>One decode attempt through every entry point; returns the accepted message (or null).</summary>
        private static void Attempt(string family, int seed, int iteration, byte[] input, Stats stats)
        {
            string where = null;
            LinkOpcodeInfo info = null;
            bool known = input.Length > 0 && LinkOpcodes.TryGet(input[0], out info);
            LinkDirection dir = known ? info.Direction : LinkDirection.NodeToHub;
            long faultsBefore = LinkCodec.UnexpectedDecodeFaults;
            long allocBefore = HostileKit.AllocatedBytesOfThread();
            long t0 = Stopwatch.GetTimestamp();
            bool ok = LinkCodec.TryDecodeDirectionOnly(input, 0, input.Length, dir, null, out ClusterMessage m, out LinkDecodeError err);
            long ticks = Stopwatch.GetTimestamp() - t0;
            long alloc = HostileKit.AllocatedBytesOfThread() - allocBefore;
            stats.Cases++;
            if (ticks > stats.MaxTicks)
            {
                stats.MaxTicks = ticks;
                stats.WorstInput = HexOf(input.Take(80).ToArray());
            }
            if (ticks * 1000 / Stopwatch.Frequency > 1000)
                Assert.Fail("a decode took more than a second" + Where(family, seed, iteration, input));
            if (LinkCodec.UnexpectedDecodeFaults != faultsBefore)
                Assert.Fail("a decoder faulted with something other than ProtocolException (hidden by the catch-all)" + Where(family, seed, iteration, input));

            // allocation is bounded by the INPUT (an attacker's claims allocate nothing): 16 x input + 128 KiB covers the legal decode of a 2 MiB character
            double ratio = (double)Math.Max(0, alloc - 131072) / Math.Max(1, input.Length);
            if (ratio > stats.MaxAllocRatio)
                stats.MaxAllocRatio = ratio;
            if (alloc > 16L * input.Length + 131072)
                Assert.Fail("a decode of " + input.Length + " bytes allocated " + alloc + " bytes" + Where(family, seed, iteration, input));

            if (!ok)
            {
                stats.Refused++;
                if (err == LinkDecodeError.None)
                    Assert.Fail("refused without a reason" + Where(family, seed, iteration, input));
                // the public throwing entry point must agree: a refusal is exactly a ProtocolException
                try
                {
                    LinkCodec.Decode(input, dir);
                    Assert.Fail("Decode accepted what TryDecode refused" + Where(family, seed, iteration, input));
                }
                catch (ProtocolException)
                {
                }
                return;
            }

            stats.Accepted++;
            where = Where(family, seed, iteration, input);
            Invariants.Check(m, where);
            Invariants.WireEcho(m, input, where);
            Invariants.Walk(m, 0, where);

            // canonical form: encode, decode, encode again: identical; never longer than what was accepted
            byte[] canonical;
            try
            {
                canonical = LinkCodec.Encode(m);
            }
            catch (Exception e)
            {
                Assert.Fail("an ACCEPTED message cannot be re-encoded (" + e.GetType().Name + ")" + where);
                return;
            }
            if (canonical.Length > input.Length)
                Assert.Fail("the canonical form (" + canonical.Length + ") is longer than the accepted input (" + input.Length + "): bytes were invented" + where);
            // strictness probes on EVERY accepted input: one more byte, and one byte fewer, must both be refused (the grammar is prefix-free and demands the exact end)
            byte[] longer = input.Concat(new[] { (byte)(input.Length * 31 + iteration) }).ToArray();
            if (LinkCodec.TryDecodeDirectionOnly(longer, 0, longer.Length, dir, null, out _, out _))
                Assert.Fail("an accepted message plus one trailing byte is accepted" + where);
            if (input.Length > 1 && LinkCodec.TryDecodeDirectionOnly(input, 0, input.Length - 1, dir, null, out _, out _))
                Assert.Fail("an accepted message minus its last byte is accepted (not prefix-free)" + where);
            ClusterMessage back = LinkCodec.Decode(canonical, dir);
            byte[] again = LinkCodec.Encode(back);
            if (!canonical.SequenceEqual(again))
                Assert.Fail("decode(encode(m)) is not stable" + where);

            // the ACL holds for what was accepted, for each role
            if (dir == LinkDirection.NodeToHub)
                foreach (LinkRole role in Roles)
                {
                    bool roleOk = LinkCodec.TryDecode(input, 0, input.Length, dir, role, null, out ClusterMessage mr, out LinkDecodeError er);
                    bool allowed = LinkAcl.Accepts(role, m.Opcode) && !(m is LinkRequest rq && !LinkAcl.Accepts(role, rq.Op));
                    if (roleOk != allowed)
                        Assert.Fail("ACL disagreement for " + role + ": decode " + roleOk + ", table " + allowed + " (" + er + ")" + where);
                }
        }

        /// <summary>Invariants written from the spec, independent of the constructors.</summary>
        private static class Invariants
        {
            private static bool Printable(string s) => s != null && Validate.Text(s, 0, int.MaxValue);

            private static bool IdOk(string s, bool empty) => s != null && (s.Length == 0 ? empty : Validate.Id(s, 64));

            private static bool HexOk(string s, bool empty) => s != null && (s.Length == 0 ? empty : s.Length == 32 && s.All(c => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f')));

            private static void T(bool cond, string what, string where)
            {
                if (!cond)
                    Assert.Fail("a decoded message violates an invariant: " + what + where);
            }


            /// <summary>Fields the constructors validate but the object does not keep must still agree with the wire: the lane key of a request, the operation and the outcome bytes of a response.</summary>
            public static void WireEcho(ClusterMessage m, byte[] input, string where)
            {
                if (m is LinkRequest q)
                {
                    var r = new FrameReader(input, 14, input.Length - 14);
                    string lane = r.String(64);
                    T(lane == q.LaneKey && input[13] == (byte)q.Op, "the lane key or the operation on the wire differs from the decoded request (wire lane '" + lane + "')", where);
                }
                else if (m is LinkResponse p)
                    T(input[9] == (byte)p.Op && input[10] == (byte)p.Outcome && input[12] == (byte)p.Refuse, "a response's operation, outcome or refusal byte differs from the decoded message", where);
                else if (m is LinkResolved d)
                    T(input[9] == (byte)d.State, "the resolve state differs from the wire", where);
            }

            private static readonly HashSet<Type> Seen = new HashSet<Type>();

            /// <summary>Every enumeration value reachable from the message is a defined member and every text is printable (section text excepted).</summary>
            public static void Walk(object o, int depth, string where)
            {
                if (o == null || depth > 9)
                    return;
                Type t = o.GetType();
                if (t.IsEnum)
                {
                    T(Enum.IsDefined(t, o) || (t == typeof(LinkRole)), "an undefined " + t.Name + " value " + o, where);
                    return;
                }
                if (o is string str)
                {
                    T(Validate.Text(str, 0, int.MaxValue), "a text that is not printable", where);
                    return;
                }
                if (t.IsPrimitive || o is byte[])
                    return;
                if (o is System.Collections.IEnumerable list)
                {
                    foreach (object x in list)
                        if (!(x is KeyValuePair<string, string>))
                            Walk(x, depth + 1, where);
                    return;
                }
                if (!(o is ILinkWire) && !(o is ClusterMessage) && !(o is HostRef))
                    return;
                foreach (PropertyInfo prop in t.GetProperties(BindingFlags.Public | BindingFlags.Instance))
                {
                    if (prop.GetIndexParameters().Length > 0)
                        continue;
                    if (prop.Name == "Set" || prop.Name == "FinalSet" || prop.Name == "Sections" && o is LinkCharacter)
                        continue; // section texts are arbitrary text; their names are checked by CheckSet
                    Walk(prop.GetValue(o), depth + 1, where);
                }
                foreach (FieldInfo f in t.GetFields(BindingFlags.Public | BindingFlags.Instance))
                    Walk(f.GetValue(o), depth + 1, where);
            }

            public static void Check(ClusterMessage m, string where)
            {
                switch (m)
                {
                    case LinkHeartbeat h:
                        T(h.Seq != 0 && h.Load.Players <= ClusterLimits.MaxLoadPlayers && h.Load.QueueDepth <= ClusterLimits.MaxQueueDepth, "heartbeat", where);
                        break;
                    case LinkNodeReport r:
                        T(HexOk(r.IncarnationId, false) && r.Generation > 0, "report identity", where);
                        T(r.Sessions.Count <= ClusterLimits.MaxReportSessions && r.Runs.Count <= ClusterLimits.MaxReportRuns, "report counts", where);
                        T(r.Sessions.Select(s => s.ConnKey).Distinct().Count() == r.Sessions.Count, "duplicate connKey in a report", where);
                        T(r.Sessions.Select(s => s.CharacterId).Distinct().Count() == r.Sessions.Count, "duplicate character in a report", where);
                        T(r.Sessions.All(s => s.ConnKey > 0 && HexOk(s.CharacterId, false) && s.Version > 0), "session", where);
                        T(r.Runs.All(x => IdOk(x.RunId, false) && x.Members.Count <= 16 && x.Members.Distinct().Count() == x.Members.Count && x.Members.All(p => IdOk(p, false))), "run", where);
                        break;
                    case LinkRequest q:
                        T(q.RequestId != 0 && q.AckedUpTo < q.RequestId && q.DeadlineMs <= 60_000, "request envelope", where);
                        T(q.LaneKey == q.Body.LaneKey && (q.Body.LaneKey.Length == 0 || HexOk(q.Body.LaneKey, false)), "lane key", where);
                        CheckBody(q.Body, where);
                        break;
                    case LinkResponse p:
                        if (p.Outcome != RpcOutcome.Executed)
                            T(p.Status == DbStatus.Ok && p.Body == null, "a response that did not run carries a result", where);
                        T((p.Outcome == RpcOutcome.Refused) == (p.Refuse != RefuseReason.None), "refusal reason", where);
                        CheckResult(p.Body, where);
                        break;
                    case LinkResolved d:
                        T((d.State == ResolveState.Executed) == (d.Result != null), "resolved result", where);
                        if (d.Result != null)
                        {
                            T(d.Result.RequestId == d.RequestId && d.Result.Outcome == RpcOutcome.Executed, "stored response identity", where);
                            CheckResult(d.Result.Body, where);
                        }
                        break;
                    case LinkClientOpen o:
                        T(o.ConnKey > 0 && Printable(o.ClaimedIp) && o.ClaimedIp.Length <= 64, "client open", where);
                        break;
                    case LinkClientFrame f:
                        T(f.ConnKey > 0 && f.Frame.Length >= 1 && f.Frame.Length <= ClusterLimits.MaxClientFrameBytes, "client frame", where);
                        break;
                    case LinkToClient tc:
                        T(tc.ConnKey > 0 && tc.Frame.Length >= 1 && tc.Frame.Length <= ClusterLimits.MaxToClientFrameBytes, "to client", where);
                        break;
                    case LinkClientViolation v:
                        T(v.ConnKey > 0 && v.Reason.Length >= 1 && Printable(v.Reason) && v.WeightMilli <= ClusterLimits.MaxViolationWeightMilli, "violation", where);
                        break;
                    case LinkEnterResult e:
                        T(e.ConnKey > 0 && Enum.IsDefined(typeof(LinkEnterReason), e.Reason) && e.Ok == (e.Reason == LinkEnterReason.Ok), "enter result", where);
                        break;
                    case LinkGatewayEvent g:
                        T(g.ConnKey > 0 && IdOk(g.Pseudonym, true) && HexOk(g.CharacterId, true) && HexOk(g.TransferId, true) && IdOk(g.RunId, true) && Printable(g.Reason) && g.Reason.Length <= 240, "gateway event fields", where);
                        T(g.RunId.Length == 0 || g.Kind == LinkGatewayKind.Redeemed, "runId on a kind that has none", where);
                        if (g.Kind == LinkGatewayKind.EnterWorld)
                            T(g.Pseudonym.Length > 0 && g.CharacterId.Length > 0 && g.GrantId != 0, "enter event", where);
                        if (g.Kind == LinkGatewayKind.Redeemed)
                            T(g.Pseudonym.Length > 0 && g.CharacterId.Length > 0 && g.TransferId.Length > 0, "redeem event", where);
                        break;
                    case LinkPrepareRun pr:
                        T(IdOk(pr.RunId, false) && IdOk(pr.Mode, false) && pr.Members.Count >= 1 && pr.Members.Count <= 16 && pr.MaxPlayers >= pr.Members.Count && pr.MaxPlayers <= ClusterLimits.MaxRunPlayers && pr.Members.Distinct().Count() == pr.Members.Count, "prepare run", where);
                        break;
                    case LinkPolicy pol:
                        T(pol.Seq != 0 && pol.Banned.Count <= 1024 && pol.Banned.Distinct().Count() == pol.Banned.Count && pol.Banned.All(b => IdOk(b, false)), "policy", where);
                        break;
                    case LinkReleaseCharacter rc:
                        T(HexOk(rc.CharacterId, false) && rc.Epoch > 0, "release character", where);
                        break;
                    case LinkTransferResolved tr:
                        T(HexOk(tr.TransferId, false) && HexOk(tr.CharacterId, false), "transfer resolved", where);
                        break;
                    case LinkRunReady rr:
                        T(IdOk(rr.RunId, false), "run ready", where);
                        break;
                    case LinkRunEnded re:
                        T(IdOk(re.RunId, false) && Enum.IsDefined(typeof(RunEndKind), re.How), "run ended", where);
                        break;
                    case LinkCloseRun cr:
                        T(IdOk(cr.RunId, false), "close run", where);
                        break;
                    case LinkResolveRequest rq2:
                        T(rq2.RequestId != 0, "resolve request", where);
                        break;
                    case LinkHeartbeatAck ack:
                        T(ack.EchoSeq != 0 && ack.HubSeq != 0, "ack", where);
                        break;
                }
            }

            private static void CheckSet(SaveSet s, string where)
            {
                T(IdOk(s.Nonce, false), "nonce", where);
                T(s.Sections.Count <= 16, "sections per save", where);
                long total = 0;
                foreach (KeyValuePair<string, string> kv in s.Sections)
                {
                    T(SectionAllow.Contains(kv.Key), "section name outside the allow-list: " + kv.Key, where);
                    if (kv.Value != null)
                    {
                        int bytes = Encoding.UTF8.GetByteCount(kv.Value);
                        T(bytes <= 262_144, "section too large", where);
                        total += bytes;
                    }
                }
                T(total <= 524_288, "save too large", where);
            }

            private static void CheckBody(RpcBody b, string where)
            {
                switch (b)
                {
                    case RpcAcquireLease a: T(HexOk(a.CharacterId, false) && IdOk(a.Realm, false), "acquire", where); break;
                    case RpcRenewLease r: T(HexOk(r.Token.CharacterId, false) && r.Token.Epoch > 0, "renew token", where); break;
                    case RpcSave s: T(s.Token.Epoch > 0 && s.ExpectedVersion >= 0, "save", where); CheckSet(s.Set, where); break;
                    case RpcRelease rel:
                        T(rel.ExpectedVersion >= 0, "release version", where);
                        if (rel.FinalSet != null)
                            CheckSet(rel.FinalSet, where);
                        break;
                    case RpcSaveMany sm:
                        T(sm.Items.Count >= 1 && sm.Items.Count <= 8 && sm.Items.Select(i => i.Token.CharacterId).Distinct().Count() == sm.Items.Count, "save many items", where);
                        T(sm.Items.Sum(i => (long)i.Set.Sections.Values.Where(v => v != null).Sum(v => Encoding.UTF8.GetByteCount(v))) <= ClusterLimits.MaxSaveManyBytes, "save many bytes", where);
                        foreach (LinkSaveItem i in sm.Items)
                            CheckSet(i.Set, where);
                        break;
                    case RpcBeginTransfer bt:
                        CheckSet(bt.FinalSet, where);
                        T(bt.DestRole == LinkRole.None || bt.DestRole == LinkRole.City, "dest role", where);
                        T((bt.DestRole == LinkRole.None) == (bt.DestNodeId.Length != 0), "destination: exactly one of node id and role", where);
                        T(bt.DestRole == LinkRole.None || bt.RunId.Length == 0, "run with a role destination", where);
                        break;
                    case RpcAcceptTransfer at: T(HexOk(at.CharacterId, false) && HexOk(at.TransferId, false), "accept", where); break;
                    case RpcAbortTransfer ab: T(HexOk(ab.TransferId, false), "abort", where); break;
                    case RpcGetCharacterHeader g: T(HexOk(g.CharacterId, false), "header", where); break;
                    case RpcReport rp: T(HexOk(rp.CharacterId, true) && Printable(rp.Detail) && rp.Detail.Length <= 256, "report", where); break;
                    case RpcAllocateRun al:
                        T(IdOk(al.ShareKey, false) && IdOk(al.PresetKey, false) && al.Members.Count >= 1 && al.Members.Count <= 16, "allocate run", where);
                        T(al.Members.Distinct().Count() == al.Members.Count, "duplicate members", where);
                        break;
                }
            }

            private static void CheckCharacter(LinkCharacter c, string where)
            {
                T(HexOk(c.Id, false) && IdOk(c.Pseudonym, false) && c.Name.Length >= 1 && Printable(c.Name) && c.Version > 0, "character identity", where);
                if (c.Lease != null)
                    T(c.Lease.Epoch == c.Epoch, "lease epoch differs from the character's", where);
                T((c.Transfer != null) == (c.Lease != null && c.Lease.State == LeaseState.InTransit), "transfer exists exactly when the lease is InTransit", where);
                if (c.Transfer != null)
                    T(c.Transfer.Version == c.Version && c.Transfer.State >= TransferState.Begun && c.Transfer.State <= TransferState.Redeemed, "pending transfer", where);
                if (c.LastTransfer != null)
                    T(c.LastTransfer.State == TransferState.Accepted || c.LastTransfer.State == TransferState.Aborted, "last transfer state", where);
                IReadOnlyList<SectionData> secs = c.Sections;
                T(secs.Count <= 64 && secs.Select(s => s.Name).Distinct().Count() == secs.Count, "sections", where);
                long total = 0;
                foreach (SectionData s in secs)
                {
                    T(SectionAllow.Contains(s.Name), "section name outside the allow-list", where);
                    T(s.Version >= 0 && s.Version <= c.Version, "section newer than the character", where);
                    int bytes = Encoding.UTF8.GetByteCount(s.Data);
                    T(bytes <= 262_144, "section too large", where);
                    total += bytes;
                }
                T(total <= 2_097_152, "record too large", where);
            }

            private static void CheckResult(RpcResult r, string where)
            {
                switch (r)
                {
                    case RpcGrantResult g:
                        T(g.Grant.Character.Lease != null && g.Grant.Character.Lease.State == LeaseState.Active && g.Grant.Character.Transfer == null, "grant is not an active lease (its remaining time may be zero or negative: a repeated accept after the lease ran out)", where);
                        CheckCharacter(g.Grant.Character, where);
                        break;
                    case RpcHeaderResult h:
                        T(h.Header.SectionCount == 0, "header with sections", where);
                        CheckCharacter(h.Header, where);
                        break;
                    case RpcSaveResult s: T(s.Version > 0 && s.LeaseRemainingMs <= ClusterLimits.MaxDurationMs, "save result", where); break;
                    case RpcSaveManyResult sm: T(sm.Versions.Count >= 1 && sm.Versions.Count <= 8 && sm.Versions.All(v => v > 0), "save many result", where); break;
                    case RpcSaveManyFailure f: T(f.FailedIndex >= -1 && f.FailedIndex <= 7, "failed index", where); break;
                    case RpcBeginTransferResult bt: T(HexOk(bt.TransferId, false) && bt.Epoch > 0 && IdOk(bt.RunId, true), "begin transfer result", where); break;
                    case RpcAllocateRunResult ar:
                        T((ar.Outcome == AllocateOutcome.Ok) == (ar.RunId.Length > 0 && ar.DestNodeId.Length > 0), "allocate ok carries ids", where);
                        T((ar.Outcome == AllocateOutcome.Refused) == (ar.Refusal != AllocateRefusal.None), "allocate refusal", where);
                        break;
                    case RpcRenewResult rn: T(rn.LeaseRemainingMs <= ClusterLimits.MaxDurationMs, "renew result", where); break;
                }
            }
        }

        private static void Report(string family, Stats s, Stopwatch sw)
        {
            TestContext.Progress.WriteLine("VFUZZ " + family + ": " + s.Cases.ToString(CultureInfo.InvariantCulture) + " cases, " + s.Accepted.ToString(CultureInfo.InvariantCulture) + " accepted, " + s.Refused.ToString(CultureInfo.InvariantCulture)
                + " refused; slowest decode " + (s.MaxTicks * 1000.0 / Stopwatch.Frequency).ToString("F3", CultureInfo.InvariantCulture) + " ms; worst allocation beyond the 128 KiB allowance " + s.MaxAllocRatio.ToString("F1", CultureInfo.InvariantCulture)
                + " bytes per input byte; " + sw.ElapsedMilliseconds.ToString(CultureInfo.InvariantCulture) + " ms wall (4-core shared container, .NET 8 JIT)");
        }

        /// <summary>Runs <paramref name="body"/> on a worker so that a hang is reported (with the case that hangs) instead of freezing the test run.</summary>
        private static void WithWatchdog(string family, int minutes, Action<Action<string>> body)
        {
            string current = "";
            Exception failure = null;
            var thread = new Thread(() =>
            {
                try
                {
                    body(c => current = c);
                }
                catch (Exception e)
                {
                    failure = e;
                }
            }) { IsBackground = true };
            thread.Start();
            if (!thread.Join(TimeSpan.FromMinutes(minutes)))
                Assert.Fail("HANG: the fuzz loop " + family + " did not finish within " + minutes + " minutes; last case " + current);
            if (failure != null)
            {
                if (failure is AssertionException || failure is SuccessException)
                    throw new AssertionException(failure.Message);
                throw new InvalidOperationException("the fuzz loop " + family + " threw " + failure.GetType().Name + ": " + failure.Message + "\n" + failure.StackTrace);
            }
        }

        // ============================================================================================ the tests
        [Test]
        public void Verify_TheSchemaParserCoversEveryLayout()
        {
            // the generator must understand every layout, or the fuzz family would silently skip it
            foreach (LinkOpcodeInfo row in LinkOpcodes.Rows)
            {
                string layout = LinkSchema.Message(row.Opcode);
                if (layout == null)
                    continue;
                Assert.IsNotNull(ParseFields(layout), row.Name);
            }
            foreach (RpcOpInfo op in RpcOps.Rows)
                Assert.IsNotNull(ParseFields(LinkSchema.RequestBody(op.Op)), op.Name);
            Assert.GreaterOrEqual(ParsedRecords.Count, 11);
        }

        [Test]
        public void Verify_TheSchemaGeneratorProducesBothAcceptedAndRefusedInputs()
        {
            // a generator that never produces an accepted message would test nothing deep: with Evil=0 most inputs must decode
            int accepted = 0, total = 0;
            var msgs = LinkOpcodes.Rows.Where(r => (r.Phase & LinkPhase.Established) != 0 && LinkSchema.Message(r.Opcode) != null).ToList();
            for (int i = 0; i < 3000; i++)
            {
                LinkOpcodeInfo row = msgs[i % msgs.Count];
                var g = new Gen(BaseSeed + i, 0.0);
                g.Out.Add(row.Value);
                g.Emit(ParseFields(LinkSchema.Message(row.Opcode)));
                total++;
                if (LinkCodec.TryDecodeDirectionOnly(g.Out.ToArray(), 0, g.Out.Count, row.Direction, null, out _, out _))
                    accepted++;
            }
            TestContext.Progress.WriteLine("VFUZZ generator sanity: " + accepted + " of " + total + " legal-by-construction inputs decode");
            Assert.Greater(accepted, total / 5, "the generator is too far from the grammar to reach the deep checks");
        }

        [Test]
        public void Verify_Fuzz_SchemaDrivenAdversarialFields()
        {
            int n = Iterations(120_000);
            int seed = BaseSeed;
            var msgs = LinkOpcodes.Rows.Where(r => (r.Phase & LinkPhase.Established) != 0 && LinkSchema.Message(r.Opcode) != null).ToList();
            var layouts = msgs.ToDictionary(r => r.Opcode, r => ParseFields(LinkSchema.Message(r.Opcode)));
            var stats = new Stats();
            var sw = Stopwatch.StartNew();
            WithWatchdog("schema", 12, current =>
            {
                for (int i = 0; i < n; i++)
                {
                    LinkOpcodeInfo row = msgs[i % msgs.Count];
                    double evil = new[] { 0.0, 0.02, 0.05, 0.15, 0.4 }[(i / msgs.Count) % 5];
                    int caseSeed = unchecked(seed * 31 + i);
                    var g = new Gen(caseSeed, evil);
                    g.Out.Add(row.Value);
                    g.Emit(layouts[row.Opcode]);
                    // truncation and trailing bytes on top of the generated shape
                    byte[] input = g.Out.ToArray();
                    if (g.R.Next(10) == 0 && input.Length > 1)
                        input = input.Take(1 + g.R.Next(input.Length - 1)).ToArray();
                    else if (g.R.Next(12) == 0)
                        input = input.Concat(new byte[] { (byte)g.R.Next(256) }).ToArray();
                    current("schema seed " + caseSeed + " it " + i);
                    Attempt("schema", caseSeed, i, input, stats);
                }
            });
            Report("schema-driven", stats, sw);
            Assert.Greater(stats.Accepted, 1000, "the schema generator should reach accepted messages");
        }

        [Test]
        public void Verify_Fuzz_ByteMutationOfValidMessages()
        {
            int n = Iterations(150_000);
            int seed = BaseSeed + 1;
            List<byte[]> corpus = Corpus();
            var stats = new Stats();
            var sw = Stopwatch.StartNew();
            // the corpus itself must decode (otherwise the mutation tests nothing)
            foreach (byte[] c in corpus)
                Assert.IsTrue(LinkCodec.TryDecodeDirectionOnly(c, 0, c.Length, LinkOpcodes.Get((LinkOpcode)c[0]).Direction, null, out _, out LinkDecodeError e), "corpus message " + HexOf(c.Take(12).ToArray()) + " refused: " + e);
            WithWatchdog("mutation", 12, current =>
            {
                for (int i = 0; i < n; i++)
                {
                    int caseSeed = unchecked(seed * 17 + i);
                    var r = new Random(caseSeed);
                    byte[] src = corpus[r.Next(corpus.Count)];
                    byte[] input = Mutate(r, corpus, src);
                    current("mutation seed " + caseSeed + " it " + i);
                    Attempt("mutation", caseSeed, i, input, stats);
                }
            });
            Report("byte mutation", stats, sw);
            Assert.Greater(stats.Accepted, 1000);
        }

        [Test]
        public void Verify_Fuzz_PureNoiseAndEveryTwoByteHeader()
        {
            var stats = new Stats();
            var sw = Stopwatch.StartNew();
            WithWatchdog("noise", 6, current =>
            {
                int i = 0;
                // every opcode x every second byte x a few third bytes, short bodies
                for (int op = 0; op < 256; op++)
                    for (int b1 = 0; b1 < 256; b1++)
                        foreach (int b2 in new[] { 0, 1, 0x80, 0xff })
                        {
                            byte[] input = op == 0 ? new byte[] { 0 } : new[] { (byte)op, (byte)b1, (byte)b2 };
                            Attempt("header", 0, i++, input, stats);
                        }
                var r = new Random(BaseSeed + 2);
                for (int k = 0; k < Iterations(60_000); k++)
                {
                    var buf = new byte[r.Next(1, 300)];
                    r.NextBytes(buf);
                    if (r.Next(2) == 0)
                        buf[0] = new byte[] { 0x10, 0x11, 0x12, 0x13, 0x14, 0x15, 0x20, 0x21, 0x22, 0x23, 0x24, 0x25, 0x83, 0x90, 0x91, 0x92, 0xa0, 0xa1, 0xa2, 0xa3, 0xa4, 0xb0, 0xb1 }[r.Next(23)];
                    current("noise it " + k);
                    Attempt("noise", BaseSeed + 2, k, buf, stats);
                }
            });
            Report("noise and headers", stats, sw);
        }

        /// <summary>Truncating every accepted message at EVERY byte offset must be refused (no message is a prefix of another), including the maximal ones; and every single byte appended must be refused.</summary>
        [Test]
        public void Verify_NoPrefixOfAnyMessageIsAMessage_AndNoExtensionIsEither()
        {
            List<byte[]> corpus = Corpus();
            int checkedCount = 0;
            foreach (byte[] m in corpus)
            {
                LinkDirection dir = LinkOpcodes.Get((LinkOpcode)m[0]).Direction;
                for (int cut = 1; cut < m.Length; cut++)
                {
                    bool ok = LinkCodec.TryDecodeDirectionOnly(m, 0, cut, dir, null, out _, out _);
                    Assert.IsFalse(ok, "a prefix of " + cut + " of " + m.Length + " bytes of " + (LinkOpcode)m[0] + " decoded");
                    checkedCount++;
                }
                for (int extra = 0; extra < 256; extra += 5)
                {
                    byte[] longer = m.Concat(new[] { (byte)extra }).ToArray();
                    Assert.IsFalse(LinkCodec.TryDecodeDirectionOnly(longer, 0, longer.Length, dir, null, out _, out _), "trailing byte " + extra + " accepted after " + (LinkOpcode)m[0]);
                }
            }
            Assert.Greater(checkedCount, 500);
        }

        /// <summary>The biggest legal messages of each family, then mutated: a decode must stay fast and its allocation bounded by the input even at 4 MiB.</summary>
        [Test]
        public void Verify_Fuzz_MaximalMessagesStayFastAndBounded()
        {
            string[] names = SectionPolicy.GameSections;
            Func<string, int, string> text = (unit, chars) => { var sb = new StringBuilder(chars); while (sb.Length < chars) sb.Append(unit); return sb.ToString(0, chars); };
            var host = new HostRef("city-1", 4, "city");
            Func<string, int, LinkCharacter> biggest = (unit, charsPerSection) =>
            {
                var secs = new List<SectionData>();
                for (int i = 0; i < 8; i++)
                    secs.Add(new SectionData { Name = names[i], Data = text(unit, charsPerSection), Version = 1 });
                return new LinkCharacter(H(1), "ps-1", "Big", 9, 3, "", "", new LinkLease(host, 3, LeaseState.Active, 30_000), null, null, secs);
            };
            var big = new List<byte[]>
            {
                LinkCodec.Encode(LinkResponse.Executed(1, RpcOp.AcquireLease, DbStatus.Ok, new RpcGrantResult(new LinkGrant(biggest("a", 262_144), "")))),
                LinkCodec.Encode(LinkResponse.Executed(2, RpcOp.AcquireLease, DbStatus.Ok, new RpcGrantResult(new LinkGrant(biggest("\u00e9", 131_072), "")))),
                LinkCodec.Encode(LinkResponse.Executed(3, RpcOp.AcquireLease, DbStatus.Ok, new RpcGrantResult(new LinkGrant(biggest(char.ConvertFromUtf32(0x1f600), 131_072), "")))),
            };
            var items = new List<LinkSaveItem>();
            for (int i = 0; i < 8; i++)
                items.Add(new LinkSaveItem(new LinkToken(H(100 + i), "city", 3), 1, Set(H(200 + i), names[0], text("b", 258_000), names[1], text("c", 258_000))));
            big.Add(LinkCodec.Encode(new LinkRequest(5, 5000, 0, new RpcSaveMany(items))));
            var sessions = new List<LinkSessionInfo>();
            for (int i = 1; i <= 4096; i++)
                sessions.Add(new LinkSessionInfo(i, H(1000 + i), LinkSessionState.Active, 3));
            var runs = new List<LinkRunInfo>();
            for (int i = 0; i < 256; i++)
            {
                var members = new List<string>();
                for (int k = 0; k < 16; k++)
                    members.Add("member-" + i + "-" + k + "-" + new string('m', 40));
                runs.Add(new LinkRunInfo("run:" + i, RunState.Active, members));
            }
            big.Add(LinkCodec.Encode(new LinkNodeReport(H(9), 1, sessions, runs, new LinkCapacity(4096, 256))));
            var bans = new List<string>();
            for (int i = 0; i < 1024; i++)
                bans.Add("ban-" + i.ToString("D6", CultureInfo.InvariantCulture) + "-" + new string('x', 50));
            big.Add(LinkCodec.Encode(new LinkPolicy(1, true, true, bans)));

            var stats = new Stats();
            var sw = Stopwatch.StartNew();
            foreach (byte[] m in big)
                Assert.Less(m.Length, ClusterLimits.MaxMessageBytes + 1, "the maximal message must be legal");
            WithWatchdog("maximal", 8, current =>
            {
                int i = 0;
                foreach (byte[] m in big)
                {
                    current("maximal pristine " + i);
                    Attempt("maximal", 0, i++, m, stats);
                    var r = new Random(BaseSeed + 6 + i);
                    for (int k = 0; k < Iterations(120) ; k++)
                    {
                        byte[] input = Mutate(r, new List<byte[]> { m }, m);
                        current("maximal " + i + " mutant " + k);
                        Attempt("maximal", BaseSeed + 6 + i, k, input, stats);
                    }
                }
            });
            Assert.Greater(stats.Accepted, big.Count - 1, "the pristine maximal messages must decode");
            Report("maximal messages (up to " + big.Max(b => b.Length) + " bytes)", stats, sw);
        }

        // ============================================================================================ the transport's own decoders: handshake records, chunk records, frames
        [Test]
        public void Verify_Fuzz_HandshakeCodecsOnlyThrowProtocolException()
        {
            int n = Iterations(120_000);
            var good = new List<byte[]>
            {
                HandshakeCodec.Encode(new NodeHello { ProtocolVersion = 2, BuildId = "p2", NodeId = "city-1", Role = "city", Serial = 7, Kid = "k1", IncarnationId = H(1), ClaimedGeneration = 3, Proof = new byte[32] }),
                HandshakeCodec.Encode(new Welcome { NodeSessionId = 5, Generation = 3, Resumed = true, TLeaseMs = 45_000, TRenewMs = 15_000, THbMs = 2_000, TRpcMs = 5_000, MaxMessageBytes = 4 * 1024 * 1024, AclVersion = 2, HubInstanceId = H(2), AckedUpTo = 9 }),
                HandshakeCodec.Encode(new Reject(RejectReason.Auth)),
                HandshakeCodec.Encode(new HandshakeShutdown { Reason = HandshakeShutdownReason.Drain }),
            };
            var sw = Stopwatch.StartNew();
            long accepted = 0;
            var rnd = new Random(BaseSeed + 3);
            for (int i = 0; i < n; i++)
            {
                byte[] input = Mutate(rnd, good, good[rnd.Next(good.Count)]);
                string where = " [handshake, seed " + (BaseSeed + 3) + ", iteration " + i + ", input " + HexOf(input) + "]";
                long allocBefore = HostileKit.AllocatedBytesOfThread();
                foreach (Func<byte[], object> decode in new Func<byte[], object>[] { HandshakeCodec.DecodeNodeHello, HandshakeCodec.DecodeWelcome, HandshakeCodec.DecodeReject, HandshakeCodec.DecodeShutdown })
                {
                    try
                    {
                        object o = decode(input);
                        accepted++;
                        byte[] longer = input.Concat(new byte[] { 0x55 }).ToArray();
                        try
                        {
                            decode(longer);
                            Assert.Fail("a handshake record with one trailing byte is accepted" + where);
                        }
                        catch (ProtocolException)
                        {
                        }
                        if (o is NodeHello h)
                        {
                            Assert.AreEqual(32, h.Proof.Length, "proof size" + where);
                            Assert.IsTrue(NodeIds.IsNodeId(h.NodeId) && NodeIds.IsBuildId(h.BuildId) && NodeIds.IsKid(h.Kid) && NodeIds.IsIncarnation(h.IncarnationId) && NodeIds.IsRoleText(h.Role), "a NodeHello field passed that the alphabet refuses" + where);
                            Assert.IsFalse(h.ToString().Contains(HexOf(h.Proof)), "the proof is printed" + where);
                        }
                    }
                    catch (ProtocolException)
                    {
                    }
                    catch (Exception e)
                    {
                        Assert.Fail("handshake decoder threw " + e.GetType().Name + where);
                    }
                }
                long alloc = HostileKit.AllocatedBytesOfThread() - allocBefore;
                if (alloc > 32L * input.Length + 65536)
                    Assert.Fail("handshake decoders allocated " + alloc + " bytes for " + input.Length + " input bytes" + where);
            }
            TestContext.Progress.WriteLine("VFUZZ handshake: " + n + " inputs x 4 decoders, " + accepted + " accepted, " + sw.ElapsedMilliseconds + " ms");
        }

        [Test]
        public void Verify_Fuzz_TheReceiverNeverThrowsAndNeverBuffersMoreThanItAllows()
        {
            int sequences = Iterations(6_000);
            int max = LinkLimits.MinMaxMessageBytes; // 64 KiB: small so that the limits are reached often
            var rnd = new Random(BaseSeed + 4);
            long completed = 0, violations = 0;
            for (int s = 0; s < sequences; s++)
            {
                var recv = new LinkMessageReceiver(max, () => 0);
                bool faulted = false;
                uint nextId = 1;
                for (int k = 0; k < 40; k++)
                {
                    byte[] record;
                    switch (rnd.Next(6))
                    {
                        case 0:
                            record = new byte[rnd.Next(0, 20)];
                            rnd.NextBytes(record);
                            break;
                        case 1: // a legal single
                            record = new byte[1 + rnd.Next(1, 100)];
                            rnd.NextBytes(record);
                            record[0] = LinkRecordFormat.Single;
                            break;
                        case 2: // a first chunk with a lying total
                            record = LinkRecordFormat.ChunkRecord(LinkRecordFormat.First, nextId++, 0, (ushort)rnd.Next(0, 70000 > ushort.MaxValue ? ushort.MaxValue : 70000), new byte[LinkLimits.ChunkPayload], 0, LinkLimits.ChunkPayload);
                            break;
                        case 3: // an arbitrary chunk
                            {
                                int payload = rnd.Next(1, 9000);
                                byte kind = (byte)rnd.Next(1, 6);
                                record = LinkRecordFormat.ChunkRecord(kind, (uint)rnd.Next(0, 6), (ushort)rnd.Next(0, 6), (ushort)rnd.Next(0, 6), new byte[payload], 0, Math.Min(payload, LinkLimits.ChunkPayload));
                                break;
                            }
                        case 4:
                            record = new byte[LinkLimits.RecordMax + rnd.Next(0, 3)];
                            record[0] = (byte)rnd.Next(1, 5);
                            break;
                        default:
                            record = null;
                            break;
                    }
                    try
                    {
                        ReceiveStatus st = recv.Accept(record, out byte[] msg, out ChunkViolation v);
                        if (faulted)
                            Assert.AreEqual(ReceiveStatus.Violation, st, "a faulted receiver accepted a record (seed " + (BaseSeed + 4) + ", sequence " + s + ")");
                        if (st == ReceiveStatus.Violation)
                        {
                            faulted = true;
                            violations++;
                            Assert.AreEqual(0, recv.BufferedBytes, "a faulted receiver still holds memory");
                        }
                        if (st == ReceiveStatus.Message)
                        {
                            completed++;
                            Assert.IsTrue(msg != null && msg.Length >= 1 && msg.Length <= max, "a completed message of an impossible size");
                        }
                    }
                    catch (Exception e) when (!(e is AssertionException))
                    {
                        Assert.Fail("the receiver threw " + e.GetType().Name + " (seed " + (BaseSeed + 4) + ", sequence " + s + ", step " + k + ")");
                    }
                    Assert.LessOrEqual(recv.BufferedBytes, 2L * max, "buffered above 2 x MaxMessageBytes");
                    Assert.LessOrEqual(recv.InFlight, LinkLimits.MaxConcurrentReassemblies, "more than 4 reassemblies");
                }
            }
            TestContext.Progress.WriteLine("VFUZZ receiver: " + sequences + " sequences, " + completed + " messages, " + violations + " violations");
        }

        [Test]
        public void Verify_Fuzz_TheFrameAssemblerAllocatesOnlyWhatTheHeaderLegitimised()
        {
            var rnd = new Random(BaseSeed + 5);
            for (int s = 0; s < Iterations(20_000); s++)
            {
                int cap = new[] { 1, 86, 256, 1024, 8249 }[rnd.Next(5)];
                var fa = new FrameAssembler(cap);
                var data = new byte[rnd.Next(0, 3000)];
                rnd.NextBytes(data);
                if (data.Length >= 4 && rnd.Next(2) == 0)
                {
                    int claimed = rnd.Next(0, cap + 3);
                    Framing.WriteLength(data, 0, claimed);
                }
                int pos = 0;
                long allocBefore = fa.BytesAllocated;
                var frames = new List<byte[]>();
                try
                {
                    while (pos < data.Length)
                    {
                        int slice = Math.Min(data.Length - pos, 1 + rnd.Next(64));
                        int used = fa.Feed(data, pos, slice, out byte[] frame);
                        pos += used;
                        if (frame != null)
                        {
                            Assert.LessOrEqual(frame.Length, cap, "a frame above the cap");
                            frames.Add(frame);
                        }
                        if (fa.Error != FrameError.None || (used == 0 && frame == null))
                            break;
                    }
                }
                catch (Exception e) when (!(e is AssertionException))
                {
                    Assert.Fail("FrameAssembler threw " + e.GetType().Name + " (seed " + (BaseSeed + 5) + ", case " + s + ")");
                }
                // never more allocated than the frames the stream legitimately announced under the cap
                Assert.LessOrEqual(fa.BytesAllocated - allocBefore, (long)(data.Length / 4 + 1) * cap, "allocation above what the headers allowed");
                foreach (byte[] f in frames)
                    Assert.LessOrEqual(f.Length, cap);
            }
        }
    }
}
#endif
