#if (UNITY_INCLUDE_TESTS || UNITY_EDITOR) && SM_CLUSTER
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using GameNet.Cluster;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// Shared helpers of the link tests (the file name matches the test glob of the harness): a seeded generator of VALID random messages and records, a structural comparer, and a few readers of the wire that
    /// are written independently of the production codec (they are used to cross-check the layout text and the golden bytes).
    /// </summary>
    internal sealed class LinkGen
    {
        private const string HexDigits = "0123456789abcdef";
        private const string IdChars = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-_:.";
        private static readonly string[] TextPool = BuildTextPool();

        public int Seed { get; }
        public Random R { get; }

        public LinkGen(int seed)
        {
            Seed = seed;
            R = new Random(seed);
        }

        private static string[] BuildTextPool()
        {
            var pool = new List<string>();
            for (char c = 'a'; c <= 'z'; c++)
                pool.Add(c.ToString());
            for (char c = 'A'; c <= 'Z'; c++)
                pool.Add(c.ToString());
            for (char c = '0'; c <= '9'; c++)
                pool.Add(c.ToString());
            foreach (char c in " .,;!?-_'")
                pool.Add(c.ToString());
            foreach (int cp in new[] { 0xe9, 0xf1, 0xdf, 0x65e5, 0x672c, 0x8a9e, 0x416, 0x3b1 })
                pool.Add(char.ConvertFromUtf32(cp));
            return pool.ToArray();
        }

        public bool Coin(double p = 0.5) => R.NextDouble() < p;

        /// <summary>Inclusive.</summary>
        public int Int(int min, int max) => min + R.Next(max - min + 1);

        /// <summary>Inclusive.</summary>
        public long Long(long min, long max) => min + (long)(R.NextDouble() * (max - min));

        public T Pick<T>(IList<T> items) => items[R.Next(items.Count)];

        public string Hex(int n)
        {
            var sb = new StringBuilder(n);
            for (int i = 0; i < n; i++)
                sb.Append(HexDigits[R.Next(16)]);
            return sb.ToString();
        }

        public string CharacterId() => Hex(32);

        public string Id(int min, int max)
        {
            int n = Int(min, max);
            var sb = new StringBuilder(n);
            for (int i = 0; i < n; i++)
                sb.Append(IdChars[R.Next(IdChars.Length)]);
            return sb.ToString();
        }

        public string Realm()
        {
            switch (R.Next(4))
            {
                case 0: return "city";
                case 1: return "world";
                case 2: return "dungeon:" + R.Next(1, 99);
                default: return "run:" + Hex(32);
            }
        }

        /// <summary>Printable text (accepted by Validate.Text) of min..max characters (characters, not code points: no surrogate pairs here).</summary>
        public string Text(int min, int max)
        {
            int n = Int(min, max);
            var sb = new StringBuilder();
            while (sb.Length < n)
            {
                string piece = TextPool[R.Next(TextPool.Length)];
                if (piece.Length == 1 || sb.Length + piece.Length <= n)
                    sb.Append(piece);
                else
                    sb.Append('x');
            }
            string s = sb.ToString();
            if (s.Length > 0 && !Validate.Text(s, min, max))
                s = new string('a', n);
            return s;
        }

        /// <summary>Any valid UTF-16 text a section may hold: newlines, quotes, braces, letters of several scripts and an emoji (a surrogate pair).</summary>
        public string SectionText(int maxChars)
        {
            int n = Int(0, maxChars);
            var sb = new StringBuilder();
            string extra = "\n\t\"{}[]:,\\/ ";
            while (sb.Length < n)
            {
                int k = R.Next(10);
                if (k == 0 && sb.Length + 2 <= n)
                    sb.Append(char.ConvertFromUtf32(0x1F600 + R.Next(40)));
                else if (k <= 2)
                    sb.Append(extra[R.Next(extra.Length)]);
                else
                    sb.Append(TextPool[R.Next(TextPool.Length)][0]);
            }
            if (sb.Length > n)
                sb.Length = n;
            if (sb.Length > 0 && char.IsHighSurrogate(sb[sb.Length - 1]))
                sb.Length--;
            return sb.ToString();
        }

        // ------------------------------------------------------------------ records
        public HostRef Host() => new HostRef(Id(1, 12), Long(1, 1000), Realm());

        public LinkToken Token() => new LinkToken(CharacterId(), Realm(), Long(1, 1_000_000));

        public SaveSet SaveSet(int maxSections = 4, int maxChars = 200)
        {
            var set = new SaveSet { Nonce = Hex(32) };
            int n = Int(0, Math.Min(maxSections, SectionPolicy.GameSections.Length));
            var names = new List<string>(SectionPolicy.GameSections);
            for (int i = 0; i < n; i++)
            {
                string name = names[R.Next(names.Count)];
                names.Remove(name);
                set.Sections[name] = Coin(0.15) ? null : SectionText(maxChars);
            }
            return set;
        }

        public LinkSaveItem SaveItem() => new LinkSaveItem(Token(), Long(0, 1_000_000), SaveSet());

        public LinkTransfer Transfer(TransferState state, long version) =>
            new LinkTransfer(Hex(32), Host(), Id(1, 12), Realm(), Long(-100_000, 100_000), version, Long(0, 50), state);

        public LinkLease Lease(long epoch, LeaseState state, bool alive) =>
            new LinkLease(Host(), epoch, state, alive ? Long(1, 60_000) : Long(-60_000, 60_000));

        /// <summary>A valid character; <paramref name="lease"/> -1 = random, 0 = none, 1 = Active, 2 = InTransit.</summary>
        public LinkCharacter Character(bool withSections, int lease = -1, bool alive = false)
        {
            long version = Long(1, 100_000);
            if (lease < 0)
                lease = R.Next(3);
            long epoch = lease == 0 ? Long(0, 50) : Long(1, 50);
            LinkLease l = lease == 0 ? null : Lease(epoch, lease == 1 ? LeaseState.Active : LeaseState.InTransit, alive);
            LinkTransfer pending = lease == 2 ? Transfer(Pick(new[] { TransferState.Begun, TransferState.Delivered, TransferState.Redeemed }), version) : null;
            LinkTransfer last = Coin(0.3) ? Transfer(Pick(new[] { TransferState.Accepted, TransferState.Aborted }), Long(1, 100_000)) : null;
            var sections = new List<SectionData>();
            if (withSections)
            {
                int n = Int(0, 5);
                var names = new List<string>(SectionPolicy.GameSections);
                for (int i = 0; i < n; i++)
                {
                    string name = names[R.Next(names.Count)];
                    names.Remove(name);
                    sections.Add(new SectionData { Name = name, Data = SectionText(300), Version = Long(0, version) });
                }
            }
            return new LinkCharacter(CharacterId(), Id(1, 20), Text(2, 20), version, epoch, Coin() ? "" : Hex(32), Coin() ? "" : Hex(32), l, pending, last, sections);
        }

        public LinkGrant Grant() => new LinkGrant(Character(true, 1, true), Coin() ? "" : Text(1, 80));

        public CharacterRecord Record(bool withSections, int lease = -1)
        {
            LinkCharacter c = Character(withSections, lease, true);
            CharacterRecord r = c.ToRecord(Long(1_000, 2_000_000_000_000L));
            r.CreatedMs = Long(1, 1_000_000_000_000L);
            r.LastPlayedMs = r.CreatedMs + Long(0, 1_000_000);
            r.NameKey = r.Name.ToLowerInvariant();
            r.AccountId = Hex(32);
            return r;
        }

        // ------------------------------------------------------------------ messages
        public LinkLoad Load() => new LinkLoad((uint)Int(0, 5000), (uint)Int(0, 50), (uint)Int(0, 400), (uint)Int(0, 1000));

        public RpcBody Body(RpcOp op)
        {
            switch (op)
            {
                case RpcOp.AcquireLease: return new RpcAcquireLease(CharacterId(), Realm());
                case RpcOp.RenewLease: return new RpcRenewLease(Token());
                case RpcOp.Save: return new RpcSave(Token(), Long(0, 100_000), SaveSet());
                case RpcOp.Release: return new RpcRelease(Token(), Long(0, 100_000), Coin() ? null : SaveSet());
                case RpcOp.SaveMany:
                {
                    var items = new List<LinkSaveItem>();
                    for (int i = Int(1, 4); i > 0; i--)
                        items.Add(SaveItem());
                    return new RpcSaveMany(items);
                }
                case RpcOp.BeginTransfer:
                    if (Coin(0.2))
                        return new RpcBeginTransfer(Token(), Long(0, 100_000), SaveSet(), "", "", LinkRole.City);
                    return new RpcBeginTransfer(Token(), Long(0, 100_000), SaveSet(), Id(1, 12), Coin() ? "" : "run:" + Hex(32));
                case RpcOp.AcceptTransfer: return new RpcAcceptTransfer(CharacterId(), Hex(32));
                case RpcOp.AbortTransfer: return new RpcAbortTransfer(Token(), Hex(32));
                case RpcOp.GetCharacterHeader: return new RpcGetCharacterHeader(CharacterId());
                case RpcOp.AllocateRun:
                {
                    List<string> members = Members(Int(1, 8));
                    return new RpcAllocateRun(Id(1, 40), Id(1, 30), members);
                }
                case RpcOp.Report: return new RpcReport(Pick(new[] { ReportKind.Evidence, ReportKind.ConservationDelta, ReportKind.ClientAbuse, ReportKind.NodeAnomaly, ReportKind.Info }), Coin() ? "" : CharacterId(), Text(0, 200));
                default: throw new ArgumentOutOfRangeException(nameof(op));
            }
        }

        public RpcResult Result(RpcOp op, bool ok)
        {
            Type t = RpcResults.Expected(op, ok);
            if (t == null)
                return null;
            if (t == typeof(RpcGrantResult)) return new RpcGrantResult(Grant());
            if (t == typeof(RpcRenewResult)) return new RpcRenewResult((uint)Int(1, 60_000));
            if (t == typeof(RpcSaveResult)) return new RpcSaveResult(Long(1, 100_000), (uint)Int(1, 60_000));
            if (t == typeof(RpcSaveManyResult))
            {
                var v = new List<long>();
                for (int i = Int(1, 8); i > 0; i--)
                    v.Add(Long(1, 100_000));
                return new RpcSaveManyResult(v);
            }
            if (t == typeof(RpcSaveManyFailure)) return new RpcSaveManyFailure(Int(-1, 7));
            if (t == typeof(RpcBeginTransferResult)) return new RpcBeginTransferResult(Hex(32), (uint)Int(1, 60_000), Long(1, 50), Coin() ? "" : "run:" + Hex(32));
            if (t == typeof(RpcAllocateRunResult))
            {
                switch (R.Next(4))
                {
                    case 0: return RpcAllocateRunResult.Ok("run:" + Hex(32), Id(1, 12));
                    case 1: return RpcAllocateRunResult.NoCapacity();
                    case 2: return RpcAllocateRunResult.Refused(Pick(new[] { AllocateRefusal.MemberNotConnected, AllocateRefusal.MemberInRun, AllocateRefusal.BadPreset, AllocateRefusal.Draining, AllocateRefusal.Maintenance, AllocateRefusal.Budget }));
                    default: return RpcAllocateRunResult.Unknown();
                }
            }
            if (t == typeof(RpcHeaderResult)) return new RpcHeaderResult(Character(false, -1, true));
            throw new InvalidOperationException();
        }

        public RpcOp AnyOp() => Pick((IList<RpcOpInfo>)RpcOps.Rows).Op;

        public ulong RequestId() => (ulong)Long(1, 1_000_000_000);

        public long ConnKey() => Long(1, 1_000_000_000);

        public byte[] Bytes(int min, int max)
        {
            var b = new byte[Int(min, max)];
            R.NextBytes(b);
            return b;
        }

        /// <summary>The established-link opcodes (everything the codec decodes).</summary>
        public static readonly LinkOpcode[] Established = BuildEstablished();

        private static LinkOpcode[] BuildEstablished()
        {
            var l = new List<LinkOpcode>();
            foreach (LinkOpcodeInfo r in LinkOpcodes.Rows)
                if ((r.Phase & LinkPhase.Established) != 0)
                    l.Add(r.Opcode);
            return l.ToArray();
        }

        public ClusterMessage Message(LinkOpcode op)
        {
            switch (op)
            {
                case LinkOpcode.Heartbeat: return new LinkHeartbeat((ulong)Long(1, 1_000_000), (ulong)Long(0, 1_000_000), Load());
                case LinkOpcode.NodeReport:
                {
                    var sessions = new List<LinkSessionInfo>();
                    var keys = new HashSet<long>();
                    for (int i = Int(0, 6); i > 0; i--)
                    {
                        long k = ConnKey();
                        if (keys.Add(k))
                            sessions.Add(new LinkSessionInfo(k, CharacterId(), Pick(new[] { LinkSessionState.Active, LinkSessionState.InTransit, LinkSessionState.Closing, LinkSessionState.Closed, LinkSessionState.Lost, LinkSessionState.Parked }), Long(1, 100_000)));
                    }
                    var runs = new List<LinkRunInfo>();
                    for (int i = Int(0, 3); i > 0; i--)
                        runs.Add(new LinkRunInfo("run:" + Hex(32), Pick(new[] { RunState.Preparing, RunState.Open, RunState.Active, RunState.Closed }), Members(Int(0, 5))));
                    return new LinkNodeReport(Hex(32), Long(1, 100), sessions, runs, new LinkCapacity((uint)Int(0, 200), (uint)Int(0, 20)));
                }
                case LinkOpcode.Request:
                {
                    ulong id = RequestId();
                    return new LinkRequest(id, (uint)Int(0, ClusterLimits.MaxRequestDeadlineMs), (ulong)Long(0, (long)id - 1), Body(AnyOp()));
                }
                case LinkOpcode.ResolveRequest: return new LinkResolveRequest(RequestId());
                case LinkOpcode.RunReady: return new LinkRunReady("run:" + Hex(32));
                case LinkOpcode.RunEnded: return new LinkRunEnded("run:" + Hex(32), Pick(new[] { RunEndKind.Completed, RunEndKind.Failed, RunEndKind.Left, RunEndKind.Empty }));
                case LinkOpcode.ClientOpen: return new LinkClientOpen(ConnKey(), Coin() ? "" : Pick(new[] { "203.0.113.7", "2001:db8::1", "::ffff:198.51.100.2", "not an address" }));
                case LinkOpcode.ClientFrame: return new LinkClientFrame(ConnKey(), Bytes(1, Coin(0.1) ? ClusterLimits.MaxClientFrameBytes : 300));
                case LinkOpcode.ClientClosed: return new LinkClientClosed(ConnKey());
                case LinkOpcode.ClientViolation: return new LinkClientViolation(ConnKey(), Text(1, 40), (ushort)Int(0, ClusterLimits.MaxViolationWeightMilli));
                case LinkOpcode.EnterResult: return new LinkEnterResult(ConnKey(), Pick(new[] { LinkEnterReason.Ok, LinkEnterReason.CharacterUnavailable, LinkEnterReason.WorldFull, LinkEnterReason.Maintenance, LinkEnterReason.DestinationRefused, LinkEnterReason.Failed }));
                case LinkOpcode.WorldLeft: return new LinkWorldLeft(ConnKey());
                case LinkOpcode.Shutdown: return new LinkShutdown(Pick(new[] { ShutdownReason.Fenced, ShutdownReason.Drain, ShutdownReason.Maintenance, ShutdownReason.Revoked, ShutdownReason.HubStopping }));
                case LinkOpcode.HeartbeatAck: return new LinkHeartbeatAck((ulong)Long(1, 1_000_000), (ulong)Long(1, 1_000_000));
                case LinkOpcode.Response: return Response();
                case LinkOpcode.Resolved:
                {
                    ResolveState s = Pick(new[] { ResolveState.Executed, ResolveState.NotExecuted, ResolveState.InFlight, ResolveState.Unknown });
                    ulong id = RequestId();
                    if (s != ResolveState.Executed)
                        return new LinkResolved(id, s, null);
                    RpcOp resolvedOp = AnyOp();
                    DbStatus st = Coin(0.7) ? DbStatus.Ok : Pick(new[] { DbStatus.Fenced, DbStatus.Conflict, DbStatus.Held, DbStatus.Throttled, DbStatus.TooLarge });
                    return new LinkResolved(id, s, LinkResponse.Executed(id, resolvedOp, st, Result(resolvedOp, st == DbStatus.Ok)));
                }
                case LinkOpcode.ReleaseCharacter: return new LinkReleaseCharacter(CharacterId(), Long(1, 100));
                case LinkOpcode.TransferResolved: return new LinkTransferResolved(Hex(32), CharacterId(), Pick(new[] { TransferResolution.Accepted, TransferResolution.Aborted, TransferResolution.Expired }));
                case LinkOpcode.PrepareRun:
                {
                    List<string> members = Members(Int(1, 8));
                    return new LinkPrepareRun("run:" + Hex(32), Id(1, 20), members, Int(members.Count, ClusterLimits.MaxRunPlayers), (uint)Int(1, 600_000));
                }
                case LinkOpcode.CloseRun: return new LinkCloseRun("run:" + Hex(32));
                case LinkOpcode.Policy: return new LinkPolicy((ulong)Long(1, 1000), Coin(), Coin(), Members(Int(0, 8)));
                case LinkOpcode.ToClient: return new LinkToClient(ConnKey(), Bytes(1, Coin(0.1) ? ClusterLimits.MaxToClientFrameBytes : 300));
                case LinkOpcode.GatewayEvent:
                {
                    LinkGatewayKind k = Pick(new[] { LinkGatewayKind.Authenticated, LinkGatewayKind.EnterWorld, LinkGatewayKind.LeaveWorld, LinkGatewayKind.Redeemed, LinkGatewayKind.Kick, LinkGatewayKind.Closed });
                    bool ps = k == LinkGatewayKind.Authenticated || k == LinkGatewayKind.EnterWorld || k == LinkGatewayKind.Redeemed || Coin();
                    bool ch = k == LinkGatewayKind.EnterWorld || k == LinkGatewayKind.Redeemed || (k == LinkGatewayKind.LeaveWorld && Coin());
                    bool tr = k == LinkGatewayKind.Redeemed; // a field belongs to the kinds that use it (grantId: EnterWorld, transferId: Redeemed, characterId: enter, redeem, leave, abuse: Closed)
                    return new LinkGatewayEvent(ConnKey(), k, ps ? Id(1, 20) : "", ch ? CharacterId() : "", tr ? Hex(32) : "", k == LinkGatewayKind.Redeemed && Coin() ? "run:" + Hex(32) : "", k == LinkGatewayKind.EnterWorld ? (ulong)Long(1, 1000) : 0UL, Text(0, 60), k == LinkGatewayKind.Closed && Coin());
                }
                default: throw new ArgumentOutOfRangeException(nameof(op));
            }
        }

        public LinkResponse Response()
        {
            ulong id = RequestId();
            RpcOp op = AnyOp();
            switch (R.Next(4))
            {
                case 0:
                {
                    RpcOutcome o = Pick(new[] { RpcOutcome.NotExecuted, RpcOutcome.InFlight, RpcOutcome.Expired, RpcOutcome.Busy });
                    return LinkResponse.NotRun(id, op, o);
                }
                case 1:
                    return LinkResponse.NotRun(id, op, RpcOutcome.Refused, Pick(new[] { RefuseReason.Frozen, RefuseReason.NotHeld, RefuseReason.Role, RefuseReason.Draining, RefuseReason.Maintenance, RefuseReason.Invalid, RefuseReason.Budget }));
                case 2:
                {
                    DbStatus st = Pick(new[] { DbStatus.NotFound, DbStatus.Held, DbStatus.InTransit, DbStatus.Fenced, DbStatus.Conflict, DbStatus.Frozen, DbStatus.Expired, DbStatus.Banned, DbStatus.Unavailable, DbStatus.Throttled, DbStatus.Denied, DbStatus.TooLarge, DbStatus.PolicyViolation });
                    return LinkResponse.Executed(id, op, st, Result(op, false));
                }
                default:
                    return LinkResponse.Executed(id, op, DbStatus.Ok, Result(op, true));
            }
        }

        public List<string> Members(int n)
        {
            var l = new List<string>();
            var seen = new HashSet<string>();
            while (l.Count < n)
            {
                string m = Id(1, 20);
                if (seen.Add(m))
                    l.Add(m);
            }
            return l;
        }
    }

    /// <summary>A structural comparer: public fields and readable properties, lists, arrays and dictionaries, recursively. Reports the first path that differs.</summary>
    internal static class LinkDeep
    {
        public static bool Equal(object a, object b, out string path)
        {
            path = "";
            return Compare(a, b, "$", ref path, 0);
        }

        public static void AssertEqual(object expected, object actual, string context = "")
        {
            if (!Equal(expected, actual, out string path))
                Assert.Fail("Structures differ at " + path + (context.Length > 0 ? " (" + context + ")" : ""));
        }

        private static bool Compare(object a, object b, string at, ref string path, int depth)
        {
            if (depth > 12)
            {
                path = at + " (too deep)";
                return false;
            }
            if (a == null || b == null)
            {
                if (a == null && b == null)
                    return true;
                path = at + " (null vs value)";
                return false;
            }
            Type ta = a.GetType();
            if (ta != b.GetType())
            {
                path = at + " (" + ta.Name + " vs " + b.GetType().Name + ")";
                return false;
            }
            if (ta.IsPrimitive || ta.IsEnum || a is string || a is decimal)
            {
                if (a.Equals(b))
                    return true;
                path = at + " (" + a + " vs " + b + ")";
                return false;
            }
            if (a is byte[] ba)
            {
                var bb = (byte[])b;
                if (ba.Length == bb.Length && Hex.Encode(ba) == Hex.Encode(bb))
                    return true;
                path = at + " (bytes)";
                return false;
            }
            if (a is IDictionary da)
            {
                var db = (IDictionary)b;
                if (da.Count != db.Count)
                {
                    path = at + " (dictionary count)";
                    return false;
                }
                foreach (DictionaryEntry e in da)
                {
                    if (!db.Contains(e.Key))
                    {
                        path = at + "[" + e.Key + "] missing";
                        return false;
                    }
                    if (!Compare(e.Value, db[e.Key], at + "[" + e.Key + "]", ref path, depth + 1))
                        return false;
                }
                return true;
            }
            if (a is IEnumerable ea)
            {
                IEnumerator ia = ea.GetEnumerator();
                IEnumerator ib = ((IEnumerable)b).GetEnumerator();
                int i = 0;
                while (true)
                {
                    bool ma = ia.MoveNext();
                    bool mb = ib.MoveNext();
                    if (ma != mb)
                    {
                        path = at + " (length)";
                        return false;
                    }
                    if (!ma)
                        return true;
                    if (!Compare(ia.Current, ib.Current, at + "[" + i + "]", ref path, depth + 1))
                        return false;
                    i++;
                }
            }
            foreach (FieldInfo f in ta.GetFields(BindingFlags.Public | BindingFlags.Instance))
                if (!Compare(f.GetValue(a), f.GetValue(b), at + "." + f.Name, ref path, depth + 1))
                    return false;
            foreach (PropertyInfo p in ta.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (!p.CanRead || p.GetIndexParameters().Length != 0)
                    continue;
                if (!Compare(p.GetValue(a), p.GetValue(b), at + "." + p.Name, ref path, depth + 1))
                    return false;
            }
            return true;
        }
    }

    /// <summary>Helpers for the tests: allocation measurement without an API Unity's profile lacks, a minimal independent reader of the wire, and hex.</summary>
    internal static class LinkTestKit
    {
        /// <summary>Bytes allocated by the current thread so far, or -1 when the runtime cannot say (the call is looked up by name: older profiles do not have it).</summary>
        public static long AllocatedBytes()
        {
            MethodInfo m = typeof(GC).GetMethod("GetAllocatedBytesForCurrentThread", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
            return m == null ? -1 : (long)m.Invoke(null, null);
        }

        public static byte[] FromHex(string hex) => Hex.Decode(hex.Replace(" ", "").Replace("\n", ""));

        public static string ToHex(byte[] b) => Hex.Encode(b);

        /// <summary>Appends a LEB128 number (written here, independently of the production writer).</summary>
        public static void VarUInt(List<byte> o, ulong v)
        {
            while (v >= 0x80)
            {
                o.Add((byte)(v | 0x80));
                v >>= 7;
            }
            o.Add((byte)v);
        }

        public static byte[] Concat(params byte[][] parts)
        {
            var o = new List<byte>();
            foreach (byte[] p in parts)
                o.AddRange(p);
            return o.ToArray();
        }

        public static byte[] U64(ulong v)
        {
            var b = new byte[8];
            for (int i = 0; i < 8; i++)
                b[7 - i] = (byte)(v >> (8 * i));
            return b;
        }

        public static byte[] U32(uint v) => new[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v };

        public static byte[] Str(string s)
        {
            byte[] b = Encoding.UTF8.GetBytes(s);
            var o = new List<byte>();
            VarUInt(o, (ulong)b.Length);
            o.AddRange(b);
            return o.ToArray();
        }

        /// <summary>Message = opcode byte + parts.</summary>
        public static byte[] Msg(LinkOpcode op, params byte[][] parts)
        {
            var o = new List<byte> { (byte)op };
            foreach (byte[] p in parts)
                o.AddRange(p);
            return o.ToArray();
        }
    }

    public class ClusterLinkSupportTests
    {
        [Test]
        public void TheGeneratorMakesEveryMessageKindAndItIsDeterministic()
        {
            var kinds = new HashSet<LinkOpcode>();
            for (int seed = 1; seed <= 40; seed++)
                foreach (LinkOpcode op in LinkGen.Established)
                {
                    ClusterMessage m = new LinkGen(seed * 977 + (int)op).Message(op);
                    Assert.AreEqual(op, m.Opcode, "seed " + seed);
                    kinds.Add(m.Opcode);
                    ClusterMessage again = new LinkGen(seed * 977 + (int)op).Message(op);
                    Assert.AreEqual(LinkTestKit.ToHex(LinkCodec.Encode(m)), LinkTestKit.ToHex(LinkCodec.Encode(again)), "the same seed gives the same message");
                }
            Assert.AreEqual(LinkGen.Established.Length, kinds.Count);
        }

        [Test]
        public void TheComparerSeesADifference()
        {
            var g = new LinkGen(5);
            ClusterMessage a = g.Message(LinkOpcode.Heartbeat);
            ClusterMessage b = new LinkGen(5).Message(LinkOpcode.Heartbeat);
            Assert.IsTrue(LinkDeep.Equal(a, b, out _));
            var h = (LinkHeartbeat)b;
            ClusterMessage c = new LinkHeartbeat(h.Seq + 1, h.AckedUpTo, h.Load);
            Assert.IsFalse(LinkDeep.Equal(a, c, out string path));
            StringAssert.Contains("Seq", path);
        }
    }
}
#endif
