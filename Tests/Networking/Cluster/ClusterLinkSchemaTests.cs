#if (UNITY_INCLUDE_TESTS || UNITY_EDITOR) && SM_CLUSTER
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using GameNet.Cluster;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// Walks the TEXT layout of every message (the source of CLUSTER_WIRE.md) over the real encoder's bytes, written independently of the production reader: a field of another width, a missing field, a changed cap or a changed nesting
    /// makes the walk fail, so the wire document cannot drift from the code.
    /// </summary>
    internal sealed class LayoutWalker
    {
        private static readonly Dictionary<string, Type> EnumTypes = BuildEnumTypes();
        private readonly byte[] data;
        private readonly Dictionary<string, object> vars = new Dictionary<string, object>();
        public int Position;

        public LayoutWalker(byte[] data, int position)
        {
            this.data = data;
            Position = position;
        }

        private static Dictionary<string, Type> BuildEnumTypes()
        {
            var d = new Dictionary<string, Type>(StringComparer.Ordinal);
            foreach (Type t in typeof(LinkOpcode).Assembly.GetTypes())
                if (t.IsEnum)
                    d[t.Name] = t;
            return d;
        }

        public static List<string> Split(string text)
        {
            var parts = new List<string>();
            int depth = 0;
            var sb = new StringBuilder();
            foreach (char c in text)
            {
                if (c == '{')
                    depth++;
                if (c == '}')
                    depth--;
                if (c == ' ' && depth == 0)
                {
                    if (sb.Length > 0)
                        parts.Add(sb.ToString());
                    sb.Length = 0;
                }
                else
                    sb.Append(c);
            }
            if (sb.Length > 0)
                parts.Add(sb.ToString());
            return parts;
        }

        private byte U8()
        {
            if (Position >= data.Length)
                throw new AssertionException("the layout reads past the end of the message at " + Position);
            return data[Position++];
        }

        private ulong Fixed(int n)
        {
            ulong v = 0;
            for (int i = 0; i < n; i++)
                v = (v << 8) | U8();
            return v;
        }

        private ulong Var()
        {
            ulong v = 0;
            for (int shift = 0; ; shift += 7)
            {
                byte b = U8();
                v |= (ulong)(b & 0x7f) << shift;
                if ((b & 0x80) == 0)
                    return v;
                Assert.Less(shift, 63, "varint too long");
            }
        }

        public void WalkGroup(string layout)
        {
            foreach (string field in Split(layout))
                WalkField(field);
        }

        private void WalkField(string field)
        {
            // "name:type" (the first colon outside braces); a field without a name is a bare type (a list item)
            int depth = 0;
            int colon = -1;
            for (int i = 0; i < field.Length; i++)
            {
                if (field[i] == '{')
                    depth++;
                else if (field[i] == '}')
                    depth--;
                else if (field[i] == ':' && depth == 0)
                {
                    colon = i;
                    break;
                }
            }
            string name = null;
            string type = field;
            if (colon > 0)
            {
                string candidate = field.Substring(0, colon);
                if (Regex.IsMatch(candidate, "^[A-Za-z][A-Za-z0-9]*$"))
                {
                    name = candidate;
                    type = field.Substring(colon + 1);
                }
            }
            WalkType(name, type, field);
        }

        private void Set(string name, object v)
        {
            if (name != null)
                vars[name] = v;
        }

        private static int Cap(string type, string prefix)
        {
            Match m = Regex.Match(type, "^" + Regex.Escape(prefix) + "<([0-9]+)>");
            if (!m.Success)
                throw new AssertionException("no cap in '" + type + "'");
            return int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        }

        private string ReadText(int maxChars, bool allowEmpty, string what)
        {
            ulong n = Var();
            Assert.LessOrEqual(n, (ulong)maxChars * 3, what + ": a length beyond the cap in bytes");
            var b = new byte[(int)n];
            for (int i = 0; i < b.Length; i++)
                b[i] = U8();
            string s = new UTF8Encoding(false, true).GetString(b);
            Assert.LessOrEqual(s.Length, maxChars, what + ": text longer than its cap");
            if (!allowEmpty)
                Assert.Greater(s.Length, 0, what + ": empty where text is required");
            return s;
        }

        private void WalkType(string name, string type, string whole)
        {
            string what = (name ?? "(item)") + ":" + type;
            switch (type)
            {
                case "u8": Set(name, Fixed(1)); return;
                case "u16": Set(name, Fixed(2)); return;
                case "u32": Set(name, Fixed(4)); return;
                case "u64": Set(name, Fixed(8)); return;
                case "i32": Set(name, Fixed(4)); return;
                case "i64": Set(name, Fixed(8)); return;
                case "bool":
                {
                    byte b = U8();
                    Assert.LessOrEqual(b, 1, what + ": a boolean is 0 or 1");
                    Set(name, b == 1);
                    return;
                }
                case "status":
                {
                    byte b = U8();
                    Assert.IsTrue(WireEnums.TryDecode(b, out DbStatus s), what + ": " + b + " is not a status");
                    Set(name, s);
                    return;
                }
                case "hex32":
                case "hex?32":
                {
                    string s = ReadText(32, type == "hex?32", what);
                    if (s.Length > 0)
                        Assert.IsTrue(Regex.IsMatch(s, "^[0-9a-f]{32}$"), what + ": not 32 lower-case hex digits");
                    Set(name, s);
                    return;
                }
                case "secname":
                {
                    string s = ReadText(ClusterLimits.MaxSectionNameChars, false, what);
                    Assert.IsTrue(CharacterRules.IsValidSectionName(s), what + ": a section name that is not well formed");
                    Assert.IsTrue(new HashSet<string>(SectionPolicy.GameSections).Contains(s), what + ": a section the game does not write");
                    Set(name, s);
                    return;
                }
            }
            if (type.StartsWith("enum(", StringComparison.Ordinal))
            {
                string en = type.Substring(5, type.Length - 6);
                Assert.IsTrue(EnumTypes.TryGetValue(en, out Type et), "no enumeration called " + en);
                byte b = U8();
                if (et == typeof(LinkRole))
                    Assert.IsTrue(b == 0 || b == 1, what + ": a destination role is none or city");
                else if (et == typeof(TransferResolution))
                    Assert.IsTrue(WireEnums.TryDecode(b, out TransferResolution _), what + ": " + b + " is not a transfer resolution");
                else if (et == typeof(LeaseState) || et == typeof(TransferState) || et == typeof(RunState))
                    Assert.IsTrue(et == typeof(LeaseState) ? WireEnums.TryDecode(b, out LeaseState _) : et == typeof(TransferState) ? WireEnums.TryDecode(b, out TransferState _) : WireEnums.TryDecode(b, out RunState _), what + ": " + b + " is not a " + en);
                else
                    Assert.IsTrue(Enum.IsDefined(et, b), what + ": " + b + " is not a member of " + en);
                Set(name, Enum.ToObject(et, b));
                return;
            }
            if (type.StartsWith("id?<", StringComparison.Ordinal))
            {
                string s = ReadText(Cap(type, "id?"), true, what);
                if (s.Length > 0)
                    Assert.IsTrue(Validate.Id(s, Cap(type, "id?")), what + ": not identifier text");
                Set(name, s);
                return;
            }
            if (type.StartsWith("id<", StringComparison.Ordinal))
            {
                string s = ReadText(Cap(type, "id"), false, what);
                Assert.IsTrue(Validate.Id(s, Cap(type, "id")), what + ": not identifier text");
                Set(name, s);
                return;
            }
            if (type.StartsWith("text+<", StringComparison.Ordinal))
            {
                string s = ReadText(Cap(type, "text+"), false, what);
                Assert.IsTrue(Validate.Text(s, 1, Cap(type, "text+")), what);
                Set(name, s);
                return;
            }
            if (type.StartsWith("text<", StringComparison.Ordinal))
            {
                string s = ReadText(Cap(type, "text"), true, what);
                Assert.IsTrue(Validate.Text(s, 0, Cap(type, "text")), what);
                Set(name, s);
                return;
            }
            if (type.StartsWith("bytes+<", StringComparison.Ordinal) || type.StartsWith("bytes<", StringComparison.Ordinal))
            {
                bool plus = type.StartsWith("bytes+<", StringComparison.Ordinal);
                int cap = Cap(type, plus ? "bytes+" : "bytes");
                ulong n = Var();
                Assert.LessOrEqual(n, (ulong)cap, what + ": more bytes than its cap");
                if (plus)
                    Assert.Greater(n, 0UL, what + ": empty where bytes are required");
                for (ulong i = 0; i < n; i++)
                    U8();
                return;
            }
            if (type.StartsWith("list<", StringComparison.Ordinal))
            {
                int cap = Cap(type, "list");
                int open = type.IndexOf('{');
                Assert.IsTrue(open > 0 && type.EndsWith("}", StringComparison.Ordinal), what + ": a list needs a group");
                string group = type.Substring(open + 1, type.Length - open - 2);
                ulong n = Var();
                Assert.LessOrEqual(n, (ulong)cap, what + ": more items than its cap");
                for (ulong i = 0; i < n; i++)
                    WalkItem(group);
                return;
            }
            if (type.StartsWith("opt{", StringComparison.Ordinal))
            {
                byte b = U8();
                Assert.LessOrEqual(b, 1, what + ": the presence flag is a boolean");
                if (b == 1)
                    WalkItem(type.Substring(4, type.Length - 5));
                return;
            }
            if (type.StartsWith("ref(", StringComparison.Ordinal))
            {
                string r = type.Substring(4, type.Length - 5);
                Assert.IsTrue(LinkSchema.Records.TryGetValue(r, out string layout), "no record called " + r);
                new Nested(this).Walk(layout);
                return;
            }
            if (type.StartsWith("when(", StringComparison.Ordinal))
            {
                int close = type.IndexOf(')');
                string cond = type.Substring(5, close - 5);
                string[] kv = cond.Split('=');
                string group = type.Substring(close + 2, type.Length - close - 3);
                if (vars.TryGetValue(kv[0], out object v) && string.Equals(v.ToString(), kv[1], StringComparison.Ordinal))
                    WalkGroup(group);
                return;
            }
            if (type == "rest(request)")
            {
                var op = (RpcOp)vars["op"];
                string layout = LinkSchema.RequestBody(op);
                Assert.IsNotNull(layout, "no request body layout for " + op);
                WalkGroup(layout);
                return;
            }
            if (type == "rest(result)")
            {
                var op = (RpcOp)vars["op"];
                if (vars.TryGetValue("outcome", out object outcome) && (RpcOutcome)outcome != RpcOutcome.Executed)
                    return;
                bool ok = (DbStatus)vars["dbStatus"] == DbStatus.Ok;
                string layout = LinkSchema.Result(op, ok);
                if (layout != null)
                    WalkGroup(layout);
                return;
            }
            throw new AssertionException("the layout grammar has no type '" + type + "' (in '" + whole + "')");
        }

        /// <summary>One item of a list or an optional group: either a bare type or a group of fields.</summary>
        private void WalkItem(string group)
        {
            List<string> parts = Split(group);
            if (parts.Count == 1 && !parts[0].Contains(":") || (parts.Count == 1 && parts[0].StartsWith("ref(", StringComparison.Ordinal)))
                WalkField(parts[0]);
            else
                foreach (string p in parts)
                    WalkField(p);
        }

        private sealed class Nested
        {
            private readonly LayoutWalker owner;

            public Nested(LayoutWalker owner)
            {
                this.owner = owner;
            }

            public void Walk(string layout)
            {
                // a record has its own field names: walk it with a fresh variable scope, sharing the position
                var inner = new LayoutWalker(owner.data, owner.Position);
                inner.WalkGroup(layout);
                owner.Position = inner.Position;
            }
        }
    }

    /// <summary>The shape of the wire types: no forbidden field, immutable, every message laid out, the layout text equal to the bytes.</summary>
    public class ClusterLinkSchemaTests
    {
        // ------------------------------------------------------------------ the list of wire types is complete
        [Test]
        public void EveryTypeMarkedAsWireIsListedAndEveryListedTypeIsMarked()
        {
            var listed = new HashSet<Type>(LinkWireTypes.All);
            Assert.AreEqual(new List<Type>(LinkWireTypes.All).Count, listed.Count, "a type listed twice");
            foreach (Type t in typeof(ILinkWire).Assembly.GetTypes())
                if (typeof(ILinkWire).IsAssignableFrom(t) && !t.IsInterface && !t.IsAbstract)
                    Assert.IsTrue(listed.Contains(t), t.Name + " implements ILinkWire but is not in LinkWireTypes: the schema checks would skip it");
            foreach (Type t in listed)
            {
                Assert.IsTrue(typeof(ILinkWire).IsAssignableFrom(t), t.Name);
                Assert.IsTrue(t.IsSealed, t.Name + " must be sealed");
            }
            // abstract bases exist for the three families
            Assert.IsTrue(typeof(ClusterMessage).IsAbstract);
            Assert.IsTrue(typeof(RpcBody).IsAbstract);
            Assert.IsTrue(typeof(RpcResult).IsAbstract);
        }

        [Test]
        public void EveryDecodedOpcodeHasExactlyOneMessageClassAndEveryOperationOneBodyAndOneResult()
        {
            var byOpcode = new Dictionary<LinkOpcode, Type>();
            foreach (Type t in LinkWireTypes.Messages)
            {
                Assert.IsTrue(typeof(ClusterMessage).IsAssignableFrom(t), t.Name);
                // build one through the generator and read its opcode
                LinkOpcode found = LinkOpcode.NodeHello;
                bool any = false;
                foreach (LinkOpcode op in LinkGen.Established)
                {
                    ClusterMessage m = new LinkGen(1).Message(op);
                    if (m.GetType() == t)
                    {
                        found = op;
                        any = true;
                        break;
                    }
                }
                Assert.IsTrue(any, t.Name + " is never produced for an opcode");
                Assert.IsFalse(byOpcode.ContainsKey(found), "two classes for " + found);
                byOpcode[found] = t;
            }
            Assert.AreEqual(LinkGen.Established.Length, byOpcode.Count, "an established opcode without a message class");
            foreach (LinkOpcode op in LinkGen.Established)
                Assert.IsTrue(byOpcode.ContainsKey(op), op + " has no class");
            var bodies = new HashSet<RpcOp>();
            foreach (Type t in LinkWireTypes.Bodies)
            {
                Assert.IsTrue(typeof(RpcBody).IsAssignableFrom(t), t.Name);
                foreach (RpcOpInfo row in RpcOps.Rows)
                    if (new LinkGen(2).Body(row.Op).GetType() == t)
                        Assert.IsTrue(bodies.Add(row.Op), "two bodies for " + row.Op);
            }
            Assert.AreEqual(RpcOps.Rows.Count, bodies.Count, "an operation without a body class");
            // the results the table names are all listed
            var results = new HashSet<Type>(LinkWireTypes.Results);
            foreach (RpcOpInfo row in RpcOps.Rows)
                foreach (bool ok in new[] { true, false })
                {
                    Type t = RpcResults.Expected(row.Op, ok);
                    if (t != null)
                        Assert.IsTrue(results.Contains(t), t.Name + " is not listed");
                }
            foreach (Type t in LinkWireTypes.Results)
                Assert.IsTrue(typeof(RpcResult).IsAssignableFrom(t), t.Name);
        }

        // ------------------------------------------------------------------ no forbidden fields
        /// <summary>
        /// Words a member name may NOT contain (the name is split into camel-case words, so "Outcome" is not "utc" and "Items" is not "ms"). Whole-name patterns catch the compounds.
        /// </summary>
        private static readonly HashSet<string> ForbiddenWords = new HashSet<string>(StringComparer.Ordinal)
        {
            "now", "timestamp", "utc", "datetime", "ticks", "wallclock", "password", "passwd", "secret", "secrets", "localhost", "address", "endpoint", "redirect", "hash", "signature", "proof", "credential", "credentials", "apikey", "username", "epochms",
        };

        private static readonly Regex ForbiddenCompound = new Regex("accountname|accountid|islocalhost|wallclock|redirecthost|redirectport|passwordhash|clustersecret|nodesecret|bearer", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static List<string> Words(string name)
        {
            var words = new List<string>();
            var sb = new StringBuilder();
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                bool boundary = i > 0 && char.IsUpper(c) && (char.IsLower(name[i - 1]) || (i + 1 < name.Length && char.IsLower(name[i + 1]) && char.IsUpper(name[i - 1])));
                if (boundary && sb.Length > 0)
                {
                    words.Add(sb.ToString().ToLowerInvariant());
                    sb.Length = 0;
                }
                if (char.IsLetterOrDigit(c))
                    sb.Append(c);
            }
            if (sb.Length > 0)
                words.Add(sb.ToString().ToLowerInvariant());
            return words;
        }

        /// <summary>
        /// THE ALLOW-LIST: wire members whose names match the pattern for a reason that is not what the pattern is afraid of. Each entry has its reason.
        /// <list type="bullet">
        /// <item>ClaimedIp: the address TEXT of a client as the node saw it, a HINT the hub weighs (spec F: "ClientOpen{connKey, claimedIp}"). It is not a redirect address and nothing in the protocol is sent TO it.</item>
        /// <item>Token / token (LinkToken, RpcRenewLease.Token...): a LEASE token (character, realm, epoch), the node's proof of authority over a character it was granted; it holds no server id, no generation and no secret (a test checks the bytes).</item>
        /// <item>ExpiresInMs / LeaseRemainingMs / RemainingMs / DeadlineMs: RELATIVE durations; the pattern 'now' does not match them, they are listed in the duration test below.</item>
        /// </list>
        /// </summary>
        private static readonly HashSet<string> ForbiddenExceptions = new HashSet<string>(StringComparer.Ordinal)
        {
            "LinkClientOpen.ClaimedIp",
            "LinkClientOpen..ctor.claimedIp",
        };

        private static IEnumerable<string> MemberNames(Type t)
        {
            foreach (PropertyInfo p in t.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                yield return t.Name + "." + p.Name;
            foreach (FieldInfo f in t.GetFields(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                yield return t.Name + "." + f.Name;
            foreach (ConstructorInfo c in t.GetConstructors(BindingFlags.Public | BindingFlags.Instance))
                foreach (ParameterInfo p in c.GetParameters())
                    yield return t.Name + "..ctor." + p.Name;
        }

        /// <summary>The bare member name of "Type.Member" or "Type..ctor.param".</summary>
        private static string Bare(string full) => full.Substring(full.LastIndexOf('.') + 1);

        private static List<string> ForbiddenIn(IEnumerable<Type> types)
        {
            var found = new List<string>();
            foreach (Type t in types)
                foreach (string n in MemberNames(t))
                {
                    if (ForbiddenExceptions.Contains(n))
                        continue;
                    string bare = Bare(n);
                    List<string> words = Words(bare);
                    foreach (string w in words)
                        if (ForbiddenWords.Contains(w))
                            found.Add(n);
                    if (ForbiddenCompound.IsMatch(bare))
                        found.Add(n);
                    if (words.Count > 0 && words[words.Count - 1] == "ms" && !IsRelativeDuration(bare))
                        found.Add(n + " (a millisecond value that is not a known RELATIVE duration)");
                }
            return found;
        }

        /// <summary>Millisecond fields allowed on the wire: every one is a duration relative to the sender's own clock, or a count of milliseconds measured by the sender.</summary>
        private static readonly HashSet<string> RelativeDurations = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "DeadlineMs", "ExpiresInMs", "LeaseRemainingMs", "RemainingMs", "TickMsP99", "WeightMilli", "expiresInMs", "deadlineMs", "leaseRemainingMs", "remainingMs",
        };

        private static bool IsRelativeDuration(string bare) => RelativeDurations.Contains(bare);

        [Test]
        public void NoMessageCarriesAWallClockMomentAnAccountAPasswordASecretAHashARedirectAddressOrAnIsLocalHostFlag()
        {
            List<string> found = ForbiddenIn(LinkWireTypes.All);
            CollectionAssert.IsEmpty(found, "forbidden members on the wire: " + string.Join(", ", found));
        }

        [Test]
        public void TheForbiddenNameCheckerCatchesWhatItIsForAndItsExceptionsAreNarrow()
        {
            // the checker run over types that DO carry such fields must find them (otherwise a green result above would mean nothing)
            var found = ForbiddenIn(new[] { typeof(BadMessage) });
            foreach (string needle in new[] { "NowMs", "AccountName", "Password", "RedirectAddress", "IsLocalHost", "SecretHash", "TimestampUtc", "WallClockMs", "ExpiresMs" })
                Assert.IsTrue(found.Exists(f => f.Contains(needle)), needle + " must be reported; found: " + string.Join(", ", found));
            // allow-listed members are exactly the documented ones
            foreach (string e in ForbiddenExceptions)
                Assert.IsTrue(e.StartsWith("LinkClientOpen.", StringComparison.Ordinal) || e.StartsWith("LinkClientOpen..ctor.", StringComparison.Ordinal), e);
            Assert.AreEqual(2, ForbiddenExceptions.Count, "a new exception needs a comment that says why");
        }

        /// <summary>A type with the fields no message may have (the checker's own test case; it is NOT a wire type).</summary>
        private sealed class BadMessage
        {
            public long NowMs { get; set; }
            public string AccountName { get; set; }
            public string Password { get; set; }
            public string RedirectAddress { get; set; }
            public bool IsLocalHost { get; set; }
            public string SecretHash { get; set; }
            public DateTime TimestampUtc { get; set; }
            public long WallClockMs;
            public long ExpiresMs { get; set; }
        }

        [Test]
        public void NoWireTypeUsesADateTimeADoubleOrAFloat()
        {
            foreach (Type t in LinkWireTypes.All)
                foreach (PropertyInfo p in t.GetProperties(BindingFlags.Public | BindingFlags.Instance))
                {
                    Type pt = p.PropertyType;
                    Assert.AreNotEqual(typeof(DateTime), pt, t.Name + "." + p.Name);
                    Assert.AreNotEqual(typeof(DateTimeOffset), pt, t.Name + "." + p.Name);
                    Assert.AreNotEqual(typeof(TimeSpan), pt, t.Name + "." + p.Name);
                    Assert.AreNotEqual(typeof(double), pt, t.Name + "." + p.Name + ": floating point has no business on the wire");
                    Assert.AreNotEqual(typeof(float), pt, t.Name + "." + p.Name);
                    Assert.AreNotEqual(typeof(decimal), pt, t.Name + "." + p.Name);
                }
        }

        [Test]
        public void TheOnlyMillisecondFieldsAreRelativeDurationsAndTheyAreBounded()
        {
            var seen = new HashSet<string>();
            foreach (Type t in LinkWireTypes.All)
                foreach (PropertyInfo p in t.GetProperties(BindingFlags.Public | BindingFlags.Instance))
                    if (p.Name.EndsWith("Ms", StringComparison.Ordinal))
                        seen.Add(p.Name);
            CollectionAssert.AreEquivalent(new[] { "DeadlineMs", "ExpiresInMs", "LeaseRemainingMs", "RemainingMs" }, seen, "a new millisecond field must be added to the duration allow-list and bounded by ClusterLimits");
            // bounds: a request deadline is relative and at most MaxRequestDeadlineMs; durations at most a day
            Assert.Throws<ProtocolException>(() => new RpcRenewResult((uint)ClusterLimits.MaxDurationMs + 1));
            Assert.Throws<ProtocolException>(() => new RpcBeginTransferResult(new string('a', 32), (uint)ClusterLimits.MaxDurationMs + 1, 1));
            Assert.Throws<ProtocolException>(() => new RpcSaveResult(1, (uint)ClusterLimits.MaxDurationMs + 1));
            Assert.Throws<ProtocolException>(() => new LinkLease(new HostRef("n", 1, "city"), 1, LeaseState.Active, ClusterLimits.MaxDurationMs + 1));
            Assert.Throws<ProtocolException>(() => new LinkLease(new HostRef("n", 1, "city"), 1, LeaseState.Active, -ClusterLimits.MaxDurationMs - 1));
            Assert.Throws<ProtocolException>(() => new LinkTransfer(new string('a', 32), new HostRef("n", 1, "city"), "x", "y", ClusterLimits.MaxDurationMs + 1, 1, 0, TransferState.Begun));
        }

        // ------------------------------------------------------------------ immutability
        [Test]
        public void EveryWireTypeIsImmutable()
        {
            foreach (Type t in LinkWireTypes.All)
            {
                foreach (PropertyInfo p in t.GetProperties(BindingFlags.Public | BindingFlags.Instance))
                {
                    MethodInfo set = p.GetSetMethod(false);
                    Assert.IsNull(set, t.Name + "." + p.Name + " has a public setter");
                    // a collection is exposed read-only
                    Type pt = p.PropertyType;
                    if (pt.IsGenericType)
                    {
                        Type def = pt.GetGenericTypeDefinition();
                        Assert.IsTrue(def == typeof(IReadOnlyList<>) || def == typeof(IReadOnlyCollection<>), t.Name + "." + p.Name + " exposes a mutable collection");
                    }
                }
                foreach (FieldInfo f in t.GetFields(BindingFlags.Public | BindingFlags.Instance))
                    Assert.IsTrue(f.IsInitOnly, t.Name + "." + f.Name + " is a public mutable field");
            }
        }

        [Test]
        public void TheCopiesTheWireTypesHandOutCannotChangeTheMessage()
        {
            var g = new LinkGen(5);
            // frames are copied in; a caller that keeps the array cannot change a queued message
            var bytes = new byte[] { 1, 2, 3, 4 };
            var frame = new LinkClientFrame(1, bytes);
            bytes[0] = 99;
            Assert.AreEqual(1, frame.Frame[0]);
            var toClient = new LinkToClient(1, bytes);
            bytes[1] = 99;
            Assert.AreEqual(2, toClient.Frame[1]);
            // member lists are copies
            var members = new List<string> { "a", "b" };
            var run = new LinkPrepareRun("run:1", "m", members, 4, 100);
            members.Add("c");
            Assert.AreEqual(2, run.Members.Count);
            var banned = new List<string> { "x" };
            var policy = new LinkPolicy(1, false, false, banned);
            banned.Clear();
            Assert.AreEqual(1, policy.Banned.Count);
            var alloc = new RpcAllocateRun("k", "p", members);
            members.Clear();
            Assert.AreEqual(3, alloc.Members.Count);
            // a save set is copied: changing the original after building the body does not change the body
            SaveSet set = g.SaveSet();
            set.Sections["wallet"] = "before";
            var save = new RpcSave(g.Token(), 1, set);
            set.Sections["wallet"] = "after";
            Assert.AreEqual("before", save.Set.Sections["wallet"]);
            // a character's sections are copies too
            var sections = new List<SectionData> { new SectionData { Name = "wallet", Data = "d", Version = 1 } };
            var c = new LinkCharacter(g.CharacterId(), "p", "N", 5, 1, "", "", null, null, null, sections);
            sections[0].Data = "changed";
            Assert.AreEqual("d", c.Sections[0].Data);
            c.Sections[0].Data = "changed too";
            Assert.AreEqual("d", c.Sections[0].Data);
            // a host handed out is a copy
            var lease = new LinkLease(new HostRef("n", 1, "city"), 1, LeaseState.Active, 100);
            lease.Host.ServerId = "evil";
            Assert.AreEqual("n", lease.Host.ServerId);
        }

        [Test]
        public void MessagesNeverPrintTheirContent()
        {
            var g = new LinkGen(8);
            foreach (LinkOpcode op in LinkGen.Established)
            {
                ClusterMessage m = g.Message(op);
                Assert.AreEqual(op.ToString(), m.ToString(), "ToString shows the opcode only: a message can carry a client's frame or a node's text");
            }
        }

        // ------------------------------------------------------------------ the layout text equals the bytes
        [Test]
        public void EveryOpcodeAndOperationHasALayoutAndTheReservedOnesHaveNone()
        {
            foreach (LinkOpcodeInfo r in LinkOpcodes.Rows)
            {
                bool decoded = (r.Phase & LinkPhase.Established) != 0;
                if (decoded)
                    Assert.IsNotNull(LinkSchema.Message(r.Opcode), r.Name + " has no layout");
                else
                    Assert.IsNull(LinkSchema.Message(r.Opcode), r.Name + " is reserved and has none");
            }
            foreach (RpcOpInfo r in RpcOps.Rows)
            {
                Assert.IsNotNull(LinkSchema.RequestBody(r.Op), r.Name);
                Assert.AreEqual(RpcResults.Expected(r.Op, true) != null, LinkSchema.Result(r.Op, true) != null, r.Name + " result (Ok)");
                Assert.AreEqual(RpcResults.Expected(r.Op, false) != null, LinkSchema.Result(r.Op, false) != null, r.Name + " result (failed)");
            }
        }

        [Test]
        public void EveryReferenceInALayoutResolvesToARecordOrAnEnumeration()
        {
            var texts = new List<string>(LinkSchema.Records.Values);
            foreach (LinkOpcodeInfo r in LinkOpcodes.Rows)
                if (LinkSchema.Message(r.Opcode) != null)
                    texts.Add(LinkSchema.Message(r.Opcode));
            foreach (RpcOpInfo r in RpcOps.Rows)
            {
                texts.Add(LinkSchema.RequestBody(r.Op));
                if (LinkSchema.Result(r.Op, true) != null)
                    texts.Add(LinkSchema.Result(r.Op, true));
                if (LinkSchema.Result(r.Op, false) != null)
                    texts.Add(LinkSchema.Result(r.Op, false));
            }
            var enums = new HashSet<string>();
            foreach (Type t in typeof(LinkOpcode).Assembly.GetTypes())
                if (t.IsEnum)
                    enums.Add(t.Name);
            foreach (string text in texts)
            {
                foreach (Match m in Regex.Matches(text, @"ref\(([a-z]+)\)"))
                    Assert.IsTrue(LinkSchema.Records.ContainsKey(m.Groups[1].Value), "no record '" + m.Groups[1].Value + "' in: " + text);
                foreach (Match m in Regex.Matches(text, @"enum\(([A-Za-z]+)\)"))
                    Assert.IsTrue(enums.Contains(m.Groups[1].Value), "no enumeration '" + m.Groups[1].Value + "' in: " + text);
            }
        }

        [Test]
        public void TheLayoutTextMatchesTheRealEncoderForEveryMessageAndOperation()
        {
            int walked = 0;
            for (int seed = 1; seed <= 250; seed++)
                foreach (LinkOpcode op in LinkGen.Established)
                {
                    ClusterMessage m = new LinkGen(seed * 131 + (int)op).Message(op);
                    byte[] bytes = LinkCodec.Encode(m);
                    string layout = LinkSchema.Message(op);
                    var walker = new LayoutWalker(bytes, 1);
                    try
                    {
                        walker.WalkGroup(layout);
                    }
                    catch (AssertionException e)
                    {
                        Assert.Fail(op + " seed " + seed + ": the layout '" + layout + "' does not describe the bytes: " + e.Message);
                    }
                    Assert.AreEqual(bytes.Length, walker.Position, op + " seed " + seed + ": the layout leaves bytes over or stops early. Layout: " + layout);
                    walked++;
                }
            Assert.AreEqual(250 * LinkGen.Established.Length, walked);
        }

        [Test]
        public void TheLayoutTextMatchesEveryOperationBodyAndResultAndDatabaseStatus()
        {
            foreach (object so in Enum.GetValues(typeof(DbStatus)))
            {
                var status = (DbStatus)so;
                for (int seed = 1; seed <= 40; seed++)
                    foreach (RpcOpInfo row in RpcOps.Rows)
                    {
                        var g = new LinkGen(seed * 17 + row.Value);
                        ulong id = g.RequestId();
                        var request = new LinkRequest(id, 10, 0, g.Body(row.Op));
                        byte[] rb = LinkCodec.Encode(request);
                        var w1 = new LayoutWalker(rb, 1);
                        w1.WalkGroup(LinkSchema.Message(LinkOpcode.Request));
                        Assert.AreEqual(rb.Length, w1.Position, "request " + row.Name + " seed " + seed);

                        LinkResponse response = LinkResponse.Executed(id, row.Op, status, g.Result(row.Op, status == DbStatus.Ok));
                        byte[] pb = LinkCodec.Encode(response);
                        var w2 = new LayoutWalker(pb, 1);
                        w2.WalkGroup(LinkSchema.Message(LinkOpcode.Response));
                        Assert.AreEqual(pb.Length, w2.Position, "response " + row.Name + " " + status + " seed " + seed);

                        var resolved = new LinkResolved(id, ResolveState.Executed, response);
                        byte[] vb = LinkCodec.Encode(resolved);
                        var w3 = new LayoutWalker(vb, 1);
                        w3.WalkGroup(LinkSchema.Message(LinkOpcode.Resolved));
                        Assert.AreEqual(vb.Length, w3.Position, "resolved " + row.Name + " " + status + " seed " + seed);
                    }
            }
            // a response that did not run has no body, and the layout says so
            foreach (RpcOutcome o in new[] { RpcOutcome.NotExecuted, RpcOutcome.InFlight, RpcOutcome.Expired, RpcOutcome.Busy })
            {
                byte[] b = LinkCodec.Encode(LinkResponse.NotRun(4, RpcOp.Save, o));
                var w = new LayoutWalker(b, 1);
                w.WalkGroup(LinkSchema.Message(LinkOpcode.Response));
                Assert.AreEqual(b.Length, w.Position, o.ToString());
            }
            foreach (ResolveState s in new[] { ResolveState.NotExecuted, ResolveState.InFlight, ResolveState.Unknown })
            {
                byte[] b = LinkCodec.Encode(new LinkResolved(4, s, null));
                var w = new LayoutWalker(b, 1);
                w.WalkGroup(LinkSchema.Message(LinkOpcode.Resolved));
                Assert.AreEqual(b.Length, w.Position, s.ToString());
            }
        }

        [Test]
        public void TheLayoutWalkerItselfDetectsAWrongLayout()
        {
            byte[] hb = LinkCodec.Encode(new LinkHeartbeat(1, 0, new LinkLoad(1, 2, 3, 4)));
            // too short a layout leaves bytes over
            var w = new LayoutWalker(hb, 1);
            w.WalkGroup("seq:u64 ackedUpTo:u64");
            Assert.AreNotEqual(hb.Length, w.Position);
            // too long a layout reads past the end
            var w2 = new LayoutWalker(hb, 1);
            Assert.Throws<AssertionException>(() => w2.WalkGroup(LinkSchema.Message(LinkOpcode.Heartbeat) + " extra:u32"));
            // a wrong width is seen by the position
            var w3 = new LayoutWalker(hb, 1);
            w3.WalkGroup("seq:u32 ackedUpTo:u64 load:ref(load)");
            Assert.AreNotEqual(hb.Length, w3.Position);
            // a cap that the bytes exceed is an error
            byte[] frame = LinkCodec.Encode(new LinkClientFrame(1, new byte[100]));
            var w4 = new LayoutWalker(frame, 1);
            Assert.Throws<AssertionException>(() => w4.WalkGroup("connKey:u64 frame:bytes+<50>"));
            // an unknown type is an error
            var w5 = new LayoutWalker(hb, 1);
            Assert.Throws<AssertionException>(() => w5.WalkGroup("seq:u128"));
        }

        [Test]
        public void TheCapsInTheLayoutAreTheLimitsOfTheCode()
        {
            // every number that appears as a cap in a layout is one of ClusterLimits' (or a policy value derived from it): no hand-typed number
            var allowed = new HashSet<string>();
            foreach (FieldInfo f in typeof(ClusterLimits).GetFields(BindingFlags.Public | BindingFlags.Static))
                allowed.Add(Convert.ToInt64(f.GetRawConstantValue(), CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture));
            var texts = new List<string>(LinkSchema.Records.Values);
            foreach (LinkOpcodeInfo r in LinkOpcodes.Rows)
                if (LinkSchema.Message(r.Opcode) != null)
                    texts.Add(LinkSchema.Message(r.Opcode));
            foreach (RpcOpInfo r in RpcOps.Rows)
            {
                texts.Add(LinkSchema.RequestBody(r.Op));
                texts.Add(LinkSchema.Result(r.Op, true) ?? "");
                texts.Add(LinkSchema.Result(r.Op, false) ?? "");
            }
            foreach (string text in texts)
                foreach (Match m in Regex.Matches(text, @"<([0-9]+)>"))
                    Assert.IsTrue(allowed.Contains(m.Groups[1].Value), "the cap " + m.Groups[1].Value + " in '" + text + "' is not a ClusterLimits constant");
        }
    }
}
#endif
