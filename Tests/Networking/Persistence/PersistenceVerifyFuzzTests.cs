#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>A failed invariant of the verification simulation: carries the seed and the trace so the run can be replayed.</summary>
    public sealed class VerifyFailure : Exception
    {
        public VerifyFailure(string message) : base(message) { }
    }

    /// <summary>
    /// A deterministic differential simulation of the storage contract: the SAME random script (accounts, characters, leases, saves, trades, hand-offs with secrets, bans, device tokens, history,
    /// purges, restarts and crashes) runs against every provider at once; every answer and every stored state must be identical everywhere (the providers must not drift apart), and a set of
    /// independent safety invariants is checked against the reference (INV-1..INV-6 of DESIGN2 section 8, conservation across trades, refusals change nothing, durability across kill/reopen).
    /// </summary>
    public sealed class FuzzSim
    {
        public const int NA = 3;
        public const int NC = 7;
        private static readonly string[] Servers = { "s0", "s1", "s2" };
        private static readonly string[] Realms = { "city", "dungeon:1" };
        private static readonly string[] CharNames = { "Aria", "Borin", "Caela", "Dorn", "Eryn", "Fenn", "Garu", "Hale", "Ilsa", "Jory" };
        private static readonly string[] Allowed = { "card", "inventory", "wallet", "profile", "vitals" };
        public const long Ttl = 30_000;

        private sealed class World
        {
            public string Name;
            public VRig Rig;
            public string[] Acct = new string[NA];
            public string[] Char = new string[NC];
            public readonly Dictionary<string, int> CharIndex = new Dictionary<string, int>();
            public readonly List<string> EverIds = new List<string>();
            public IHubDatabase Db => Rig.Db;
        }

        private sealed class Xfer
        {
            public string Id = "";
            public string SecretText = "";
            public string Hash = "";
            public bool Protected;
            public string DestServer = "";
            public string DestRealm = "";
            public long DestGen;
        }

        private readonly int seed;
        private readonly Random rng;
        private readonly List<World> worlds = new List<World>();
        private readonly List<string> trace = new List<string>();
        private long now = 1_700_000_000_000L;
        private readonly long[] gens = new long[Servers.Length];
        private readonly Xfer[] xfers = new Xfer[NC];
        private readonly List<Xfer> allXfers = new List<Xfer>();
        private int step;
        private bool crashHappened;
        private long expectedInventory;
        private readonly long[] lastVersion = new long[NC];
        private readonly long[] lastEpoch = new long[NC];
        private readonly Dictionary<string, string> redeemChannel = new Dictionary<string, string>();
        private readonly HashSet<string> acceptedOnce = new HashSet<string>();
        private readonly StoragePolicy policy;
        public int OpsRun;
        private static int CompareEvery => int.TryParse(Environment.GetEnvironmentVariable("SM_VERIFY_COMPARE_EVERY"), out int n) && n > 0 ? n : 25;
        public readonly Dictionary<string, int> Coverage = new Dictionary<string, int>();

        public static StoragePolicy SmallPolicy()
        {
            var p = new StoragePolicy { HistoryEveryKthSave = 3, MaxHistoryPerCharacter = 5, MaxDevicesPerAccount = 3 };
            p.Sections.MaxSectionBytes = 120;
            p.Sections.MaxSaveBytes = 200;
            p.Sections.MaxCharacterBytes = 300;
            p.Sections.MaxSectionsPerSave = 4;
            p.Sections.MaxSectionsPerCharacter = 5;
            p.Sections.MaxSaveManyCharacters = 3;
            p.Sections.AllowedNames = new HashSet<string>(Allowed, StringComparer.Ordinal);
            return p;
        }

        public FuzzSim(int seed, params string[] kinds)
        {
            this.seed = seed;
            rng = new Random(seed);
            policy = SmallPolicy();
            foreach (string kind in kinds)
                worlds.Add(new World { Name = kind, Rig = VRig.Open(kind, policy, kind == VRig.File ? 2500 : 0) });   // the local-file database compacts constantly: every snapshot must carry everything
        }

        public void Dispose()
        {
            foreach (World w in worlds)
                w.Rig.Dispose();
        }

        private World Ref => worlds[0];

        private void Cover(string what)
        {
            Coverage.TryGetValue(what, out int n);
            Coverage[what] = n + 1;
        }

        // ------------------------------------------------------------------ small helpers
        private string HexId()
        {
            var b = new byte[16];
            rng.NextBytes(b);
            return string.Concat(b.Select(x => x.ToString("x2")));
        }

        private string Hash64()
        {
            var b = new byte[32];
            rng.NextBytes(b);
            return string.Concat(b.Select(x => x.ToString("x2")));
        }

        private static string St<T>(DbResult<T> r) => r.Status.ToString();

        private Fail Failure(string what) => new Fail(this, what);

        private sealed class Fail
        {
            private readonly FuzzSim sim;
            private readonly string what;
            public Fail(FuzzSim sim, string what) { this.sim = sim; this.what = what; }
            public VerifyFailure Ex() => new VerifyFailure(sim.Describe(what));
        }

        public string Describe(string what)
        {
            var sb = new StringBuilder();
            sb.Append("seed ").Append(seed).Append(" step ").Append(step).Append(" providers ").Append(string.Join(",", worlds.Select(w => w.Name))).Append(": ").AppendLine(what);
            sb.AppendLine("last operations:");
            int last = int.TryParse(Environment.GetEnvironmentVariable("SM_VERIFY_TRACE_LAST"), out int keep) && keep > 0 ? keep : 14;   // SM_VERIFY_TRACE_LAST=100000 prints the whole script of a failing seed
            foreach (string t in trace.Skip(Math.Max(0, trace.Count - last)))
                sb.Append("  ").AppendLine(t);
            return sb.ToString();
        }

        private static string Safe(Func<string> f)
        {
            try { return f(); }
            catch (DbUnavailableException e) { return "EXC:Unavailable(" + (e.OutcomeUnknown ? "unknown" : "") + ")"; }
            catch (LocalFileDatabase.SimulatedCrash) { throw; }
            catch (Exception e) { return "EXC:" + e.GetType().Name + ":" + e.Message; }
        }

        // ------------------------------------------------------------------ setup
        public void Setup()
        {
            foreach (World w in worlds)
            {
                for (int a = 0; a < NA; a++)
                {
                    DbResult<AccountRecord> r = w.Db.CreateAccount("acct" + a, "hash-" + a, now);
                    Assert.AreEqual(DbStatus.Ok, r.Status, w.Name + " " + r);
                    w.Acct[a] = r.Value.Id;
                }
                for (int s = 0; s < Servers.Length; s++)
                    gens[s] = w.Db.RegisterHost(Servers[s], now);
            }
            for (int c = 0; c < 4; c++)
                CreateCharacter(c % NA, c);
        }

        // ------------------------------------------------------------------ dumps
        private string DumpChar(World w, int c)
        {
            string id = w.Char[c];
            if (id == null)
                return "c" + c + ":none";
            CharacterRecord r = w.Db.GetCharacter(id);
            if (r == null)
                return "c" + c + ":deleted";
            var sb = new StringBuilder();
            sb.Append('c').Append(c).Append(" v").Append(r.Version).Append(" e").Append(r.Epoch).Append(" n=").Append(r.LastNonce).Append(" lt=").Append(r.LastTransferId)
              .Append(" lp=").Append(r.LastPlayedMs).Append(" key=").Append(r.NameKey).Append(" acct=").Append(Array.IndexOf(w.Acct, r.AccountId));
            sb.Append(" lease=").Append(LeaseText(r.Lease));
            sb.Append(" xfer=").Append(XferText(r.Transfer));
            if (r.Transfer == null)
                sb.Append(" last=").Append(XferText(r.LastTransfer));
            sb.Append(" sec=[");
            foreach (KeyValuePair<string, SectionData> kv in r.Sections.OrderBy(k => k.Key, StringComparer.Ordinal))
                sb.Append(kv.Key).Append('=').Append(kv.Value.Data).Append('@').Append(kv.Value.Version).Append(';');
            sb.Append(']');
            sb.Append(" hist=[");
            foreach (HistoryEntry h in w.Db.ListHistory(id, 100))
                sb.Append('v').Append(h.Version).Append('/').Append(h.Reason).Append("/e").Append(h.Epoch).Append("/n").Append(h.SectionCount).Append('/').Append(h.ServerId).Append('/').Append(h.AtMs).Append(';');
            sb.Append(']');
            return sb.ToString();
        }

        private static string LeaseText(LeaseInfo l) => l == null ? "-" : l.Host.ServerId + "#" + l.Host.Generation + "/" + l.Host.Realm + " e" + l.Epoch + " " + l.State + " x" + l.ExpiresMs;

        private static string XferText(TransferInfo t) => t == null ? "-"
            : t.Id + ":" + t.From.ServerId + "#" + t.From.Generation + "/" + t.From.Realm + "->" + t.ToServer + "#" + t.ToGeneration + "/" + t.ToRealm + " c" + t.CreatedMs + " x" + t.ExpiresMs +
              " v" + t.Version + " h=" + t.SecretHash + " " + t.State + " rb=" + t.RedeemedBinding + " rn=" + t.RedeemedNode + " rc=" + t.RedeemedConn + " rm=" + t.RedeemedMs;

        private string DumpAccount(World w, int a)
        {
            AccountRecord r = w.Db.GetAccount(w.Acct[a]);
            if (r == null)
                return "a" + a + ":gone";
            var sb = new StringBuilder();
            sb.Append('a').Append(a).Append(" banned=").Append(r.Banned).Append(" until=").Append(r.BannedUntilMs).Append(" banid=").Append(r.BanId.Length > 0).Append(" reason=").Append(r.BanReason)
              .Append(" gen=").Append(r.SessionGen).Append(" login=").Append(r.LastLoginMs).Append(" pw=").Append(r.PasswordHash);
            sb.Append(" devices=[");
            foreach (DeviceTokenInfo d in w.Db.ListDeviceTokens(w.Acct[a], now))
                sb.Append(d.Id).Append('/').Append(d.CreatedMs).Append('/').Append(d.ExpiresMs).Append('/').Append(d.LastUsedMs).Append("/g").Append(d.SessionGen).Append('/').Append(d.Source).Append(';');
            sb.Append("] chars=[");
            foreach (CharacterSummary s in w.Db.ListCharacters(w.Acct[a], now))
                sb.Append(w.CharIndex.TryGetValue(s.Id, out int ci) ? "c" + ci : "?").Append('/').Append(s.Version).Append('/').Append(s.Online).Append('/').Append(s.Card).Append('/').Append(s.LastPlayedMs).Append(';');
            sb.Append(']');
            return sb.ToString();
        }

        /// <summary>The history rows of EVERY character that ever existed (deleted and purged ones too) and the audit lines by kind: a provider that keeps what another drops shows here at once.</summary>
        private string Census(World w)
        {
            var sb = new StringBuilder("census hist=[");
            foreach (string id in w.EverIds)
            {
                List<HistoryEntry> h = w.Db.ListHistory(id, 1000);
                sb.Append(w.CharIndex.TryGetValue(id, out int ci) ? "c" + ci : "?").Append(':').Append(string.Join(",", h.Select(e => e.Version))).Append(';');
            }
            sb.Append("] audit=[");
            // write.fenced / write.refused / note are written within a per-second budget that lives in memory only (a reopened provider starts a new one; the pool's lanes each have one), so their COUNT legitimately differs; every other kind is durable
            foreach (IGrouping<string, AuditEntry> g in w.Db.ReadAudit(100000, null).Where(e => e.Kind != AuditKinds.FencedWrite && e.Kind != AuditKinds.TooLargeRefused && e.Kind != "note").GroupBy(e => e.Kind).OrderBy(g => g.Key, StringComparer.Ordinal))
                sb.Append(g.Key).Append('=').Append(g.Count()).Append(';');
            sb.Append(']');
            return sb.ToString();
        }

        private string DumpAll(World w)
        {
            var sb = new StringBuilder();
            for (int a = 0; a < NA; a++)
                sb.AppendLine(DumpAccount(w, a));
            for (int c = 0; c < NC; c++)
                sb.AppendLine(DumpChar(w, c));
            for (int n = 0; n < CharNames.Length; n++)
            {
                CharacterRecord f = w.Db.FindCharacterByName(CharNames[n]);
                sb.Append("name ").Append(CharNames[n]).Append('=').AppendLine(f == null ? "-" : (w.CharIndex.TryGetValue(f.Id, out int ci) ? "c" + ci : "?"));
            }
            for (int s = 0; s < Servers.Length; s++)
                sb.Append("host ").Append(Servers[s]).Append('=').AppendLine(w.Db.GetHost(Servers[s]).Generation.ToString());
            sb.AppendLine(Census(w));
            return sb.ToString();
        }

        private void CompareDumps(string phase, bool all, params int[] chars)
        {
            string reference = all ? DumpAll(Ref) : string.Join("\n", chars.Select(c => DumpChar(Ref, c)));
            for (int i = 1; i < worlds.Count; i++)
            {
                string other = all ? DumpAll(worlds[i]) : string.Join("\n", chars.Select(c => DumpChar(worlds[i], c)));
                if (other != reference)
                    throw Failure(phase + ": the state of " + worlds[i].Name + " differs from " + Ref.Name + "\n--- " + Ref.Name + "\n" + reference + "\n--- " + worlds[i].Name + "\n" + other).Ex();
            }
        }

        // ------------------------------------------------------------------ the run
        public void Run(int steps)
        {
            Setup();
            CompareDumps("after setup", true);
            for (step = 1; step <= steps; step++)
            {
                OneStep();
                if (step % CompareEvery == 0)
                {
                    CompareDumps("periodic full compare", true);
                    foreach (World w in worlds)
                    {
                        IntegrityReport rep = w.Db.CheckIntegrity();
                        if (!rep.Ok)
                            throw Failure("integrity check of " + w.Name + " after legal operations: " + rep).Ex();
                    }
                }
            }
            CompareDumps("final full compare", true);
            foreach (World w in worlds)
            {
                IntegrityReport rep = w.Db.CheckIntegrity();
                if (!rep.Ok)
                    throw Failure("final integrity check of " + w.Name + ": " + rep).Ex();
            }
        }

        private void OneStep()
        {
            int pick = rng.Next(100);
            if (pick < 8) { AdvanceClock(); return; }
            if (pick < 12) { CreateCharacter(rng.Next(NA), rng.Next(NC)); return; }
            if (pick < 22) { Acquire(); return; }
            if (pick < 25) { Renew(); return; }
            if (pick < 38) { Save(); return; }
            if (pick < 43) { SaveManyRandom(); return; }
            if (pick < 50) { Trade(); return; }
            if (pick < 53) { Release(); return; }
            if (pick < 61) { Begin(); return; }
            if (pick < 67) { Redeem(); return; }
            if (pick < 69) { Deliver(); return; }
            if (pick < 76) { Accept(); return; }
            if (pick < 79) { Abort(); return; }
            if (pick < 81) { Delete(); return; }
            if (pick < 84) { BanLike(); return; }
            if (pick < 88) { Devices(); return; }
            if (pick < 91) { Restore(); return; }
            if (pick < 93) { Maintenance(); return; }
            if (pick < 94) { Cluster(); return; }
            if (pick < 95) { Restart(); return; }
            if (pick < 97) { Reopen(); return; }
            Crash();
        }

        // ------------------------------------------------------------------ executing one op on every world
        /// <summary>Runs <paramref name="op"/> on every world, compares the answers, checks that a refusal changed nothing, compares the touched characters and returns the reference's answer.</summary>
        private string Exec(string desc, int[] touched, bool mutating, Func<World, string> op, Action<string, string[], string[]> check = null)
        {
            OpsRun++;
            trace.Add("#" + step + " " + desc);
            Cover(desc.Split(' ')[0]);
            string[] pre = touched.Select(c => DumpChar(Ref, c)).ToArray();
            var answers = new string[worlds.Count];
            // 4% of the mutating operations are hit by a crash of the local-file provider at a named point of the commit
            World file = mutating && rng.Next(100) < 4 ? worlds.FirstOrDefault(x => x.Name == VRig.File) : null;
            string crashPoint = file != null ? new[] { "wal.begin", "wal.written", "wal.flushed" }[rng.Next(3)] : null;
            string preFile = file != null ? DumpAll(file) : null;
            bool crashed = false;
            for (int i = 0; i < worlds.Count; i++)
            {
                if (worlds[i] == file)
                {
                    var fdb = (LocalFileDatabase)file.Db;
                    fdb.FailPoint = pt => { if (pt == crashPoint) throw new LocalFileDatabase.SimulatedCrash(pt); };
                    try { answers[i] = Safe(() => op(file)); }
                    catch (LocalFileDatabase.SimulatedCrash) { answers[i] = "CRASH"; crashed = true; }
                    finally { fdb.FailPoint = null; }
                }
                else
                    answers[i] = Safe(() => op(worlds[i]));
            }
            if (crashed)
            {
                int fi = worlds.IndexOf(file);
                Cover("Crash:" + crashPoint);
                crashHappened = true;
                file.Rig.Kill();
                RestartTheOthers(file);
                string fileAfter = DumpAll(file), refAfter = DumpAll(Ref);
                if (fileAfter == refAfter)
                {
                    if (crashPoint == "wal.begin" && fileAfter != preFile)
                        throw Failure("a crash BEFORE the log was written still left the change of [" + desc + "]").Ex();
                    answers[fi] = answers[0];   // the commit made it to the log: the caller never heard, the state is the whole change
                }
                else if (crashPoint == "wal.begin" && fileAfter == preFile)
                {
                    answers[fi] = Safe(() => op(file));   // nothing was written: the caller retries
                }
                else
                    throw Failure("after a crash at " + crashPoint + " during [" + desc + "] the state of the local-file database is neither the one before nor the one after the operation:\n--- before\n" + preFile + "\n--- after\n" + fileAfter + "\n--- reference after\n" + refAfter).Ex();
            }
            for (int i = 1; i < worlds.Count; i++)
                if (answers[i] != answers[0])
                    throw Failure("answers differ for [" + desc + "]: " + Ref.Name + " said '" + answers[0] + "', " + worlds[i].Name + " said '" + answers[i] + "'").Ex();
            string[] post = touched.Select(c => DumpChar(Ref, c)).ToArray();
            Cover(desc.Split(' ')[0] + ":" + answers[0].Split(' ')[0]);
            if (mutating && !answers[0].StartsWith("Ok", StringComparison.Ordinal) && !answers[0].StartsWith("Replay", StringComparison.Ordinal))
                for (int k = 0; k < pre.Length; k++)
                    if (pre[k] != post[k])
                        throw Failure("a REFUSED operation [" + desc + "] -> '" + answers[0] + "' changed the stored state:\n--- before\n" + pre[k] + "\n--- after\n" + post[k]).Ex();
            if (check != null)
                check(answers[0], pre, post);
            CompareDumps("after [" + desc + "]", false, touched);
            TrackMonotone();
            return answers[0];
        }

        private void TrackMonotone()
        {
            for (int c = 0; c < NC; c++)
            {
                if (Ref.Char[c] == null)
                    continue;
                CharacterRecord r = Ref.Db.GetCharacterHeader(Ref.Char[c]);
                if (r == null)
                    continue;
                if (r.Version < lastVersion[c])
                    throw Failure("INV-4: the version of c" + c + " went DOWN from " + lastVersion[c] + " to " + r.Version).Ex();
                if (r.Epoch < lastEpoch[c])
                    throw Failure("INV-4: the epoch of c" + c + " went DOWN from " + lastEpoch[c] + " to " + r.Epoch).Ex();
                lastVersion[c] = r.Version;
                lastEpoch[c] = r.Epoch;
            }
        }

        private void CheckConservation()
        {
            long sum = 0;
            for (int c = 0; c < NC; c++)
            {
                if (Ref.Char[c] == null)
                    continue;
                CharacterRecord r = Ref.Db.GetCharacter(Ref.Char[c]);
                if (r == null)
                    continue;
                sum += Inventory(r);
            }
            if (sum != expectedInventory)
                throw Failure("INV-3 conservation: the inventory of all characters adds up to " + sum + ", expected " + expectedInventory + " (a trade or a refusal applied only a part)").Ex();
        }

        private static long Inventory(CharacterRecord r)
        {
            string s = r.Section("inventory");
            return s != null && long.TryParse(s, out long n) ? n : 0;
        }

        private CharacterRecord RefHeader(int c) => Ref.Char[c] == null ? null : Ref.Db.GetCharacter(Ref.Char[c]);

        // ------------------------------------------------------------------ the operations
        private void AdvanceClock()
        {
            long[] jumps = { 0, 5, 1_000, 10_000, 25_000, 31_000, 61_000, 3_600_000 };
            long d = jumps[rng.Next(jumps.Length)];
            now += d;
            trace.Add("#" + step + " clock +" + d);
        }

        private void CreateCharacter(int a, int slot)
        {
            // create into the first free slot at or after `slot` (a slot holds a character until it is deleted)
            int c = -1;
            for (int k = 0; k < NC; k++)
            {
                int cand = (slot + k) % NC;
                if (Ref.Char[cand] == null) { c = cand; break; }
            }
            if (c < 0)
                return;
            string name = CharNames[rng.Next(CharNames.Length)];
            int inv = rng.Next(0, 6);
            int max = rng.Next(3) == 0 ? 2 : 0;
            long nowMs = now;
            var ids = new string[worlds.Count];
            string answer = Exec("Create a" + a + " " + name + " inv" + inv + " max" + max, new int[0], false, w =>
            {
                DbResult<CharacterRecord> r = w.Db.CreateCharacter(w.Acct[a], name, VWorld.Sections("card", name, "inventory", inv.ToString()), max, nowMs);
                if (r.IsOk)
                    ids[worlds.IndexOf(w)] = r.Value.Id;
                return St(r) + (r.IsOk ? " v" + r.Value.Version : "");
            });
            if (answer.StartsWith("Ok", StringComparison.Ordinal))
            {
                for (int i = 0; i < worlds.Count; i++)
                {
                    worlds[i].Char[c] = ids[i];
                    worlds[i].CharIndex[ids[i]] = c;
                    worlds[i].EverIds.Add(ids[i]);
                }
                expectedInventory += inv;
                lastVersion[c] = 1;
                lastEpoch[c] = 0;
                CompareDumps("after create", false, c);
                CheckConservation();
            }
        }

        private int PickChar(Func<CharacterRecord, bool> prefer = null)
        {
            if (prefer != null && rng.Next(100) < 80)
            {
                var candidates = new List<int>();
                for (int c = 0; c < NC; c++)
                {
                    if (Ref.Char[c] == null) continue;
                    CharacterRecord r = RefHeader(c);
                    if (r != null && prefer(r)) candidates.Add(c);
                }
                if (candidates.Count > 0)
                    return candidates[rng.Next(candidates.Count)];
            }
            return rng.Next(NC);
        }

        private static bool Holding(CharacterRecord r) => r.Lease != null && r.Lease.State == LeaseState.Active;
        private static bool Pending(CharacterRecord r) => r.Transfer != null;

        private HostRef HostOf(int server, string realm, int genMode)
        {
            long g = gens[server];
            if (genMode == 1) g = Math.Max(1, g - 1);
            else if (genMode == 2) g = g + 1;
            return new HostRef(Servers[server], g, realm);
        }

        private void Acquire()
        {
            int c = PickChar();
            if (Ref.Char[c] == null) return;
            int server = rng.Next(Servers.Length);
            string realm = Realms[rng.Next(Realms.Length)];
            int genMode = rng.Next(10) == 0 ? 1 : 0;
            CharacterRecord preRec = RefHeader(c);
            int a = preRec != null ? Array.IndexOf(Ref.Acct, preRec.AccountId) : 0;
            if (rng.Next(12) == 0) a = (a + 1) % NA;
            long nowMs = now;
            HostRef host = HostOf(server, realm, genMode);
            Exec("Acquire c" + c + " by a" + a + " " + host, new[] { c }, true, w =>
            {
                DbResult<LeaseGrant> g = w.Db.AcquireLease(w.Char[c], w.Acct[a], host, nowMs, Ttl);
                return St(g) + (g.IsOk ? " e" + g.Value.Token.Epoch + " v" + g.Value.Record.Version + (g.Value.VoidedLease != null ? " voided" : "") : "");
            }, (ans, pre, post) =>
            {
                if (!ans.StartsWith("Ok", StringComparison.Ordinal))
                    return;
                LeaseInfo l = preRec.Lease;
                int si = l != null ? Array.IndexOf(Servers, l.Host.ServerId) : -1;
                bool live = l != null && l.State != LeaseState.None && l.ExpiresMs > nowMs && (si < 0 || l.Host.Generation >= gens[si]);
                if (live)
                    throw Failure("INV-1: a lease was granted over a LIVE one (" + LeaseText(l) + " at " + nowMs + ")").Ex();
                if (Ref.Db.GetAccount(Ref.Acct[a]).IsBannedAt(nowMs))
                    throw Failure("a lease was granted to a banned account").Ex();
                if (preRec.AccountId != Ref.Acct[a])
                    throw Failure("a lease was granted to an account that does not own the character").Ex();
                CharacterRecord after = RefHeader(c);
                if (after.Epoch != preRec.Epoch + 1)
                    throw Failure("INV-4: a grant did not raise the epoch by one (" + preRec.Epoch + " -> " + after.Epoch + ")").Ex();
                if (preRec.Transfer != null && after.Transfer != null)
                    throw Failure("a grant left the old hand-off ticket pending").Ex();
            });
        }

        private LeaseToken TokenSpec(int c, out HostRef host, out long epoch, out string describe)
        {
            CharacterRecord r = RefHeader(c);
            LeaseInfo l = r != null ? r.Lease : null;
            int mode = rng.Next(40);
            if (l != null) { host = l.Host.Clone(); epoch = l.Epoch; }
            else { host = HostOf(rng.Next(Servers.Length), Realms[rng.Next(Realms.Length)], 0); epoch = r != null ? r.Epoch : 0; }
            if (mode == 0) epoch = Math.Max(0, epoch - 1);
            else if (mode == 1) epoch = epoch + 1;
            else if (mode == 2) host = new HostRef(host.ServerId, host.Generation, host.Realm == "city" ? "dungeon:1" : "city");
            else if (mode == 3) host = new HostRef(Servers[(Array.IndexOf(Servers, host.ServerId) + 1) % Servers.Length], host.Generation, host.Realm);
            else if (mode == 4) host = new HostRef(host.ServerId, Math.Max(1, host.Generation - 1), host.Realm);
            describe = host + " e" + epoch + (mode < 5 ? " (mutated " + mode + ")" : "");
            return null;
        }

        private long ExpectedVersion(int c)
        {
            CharacterRecord r = RefHeader(c);
            long v = r != null ? r.Version : 1;
            int m = rng.Next(14);
            if (m == 0) return v + 1;
            if (m == 1) return Math.Max(0, v - 1);
            return v;
        }

        private SaveSet RandomSet(int c, string nonce, bool keepInventory)
        {
            var s = new SaveSet { Nonce = nonce };
            CharacterRecord r = RefHeader(c);
            int n = 1 + rng.Next(3);
            for (int i = 0; i < n; i++)
            {
                int kind = rng.Next(30);
                string name = Allowed[rng.Next(Allowed.Length)];
                if (name == "inventory" && keepInventory)
                    name = "wallet";
                if (kind == 0) { s.Sections["Bad Name!"] = "x"; continue; }
                if (kind == 1) { s.Sections["evil"] = "x"; continue; }
                if (kind == 2) { s.Sections[name] = new string('z', 121 + rng.Next(5)); continue; }
                if (kind == 3 && name != "inventory") { s.Sections[name] = null; continue; }
                if (kind == 4) { s.Sections[name] = new string('q', 100); s.Sections["profile"] = new string('r', 100); s.Sections["vitals"] = new string('s', 100); continue; }
                s.Sections[name] = name == "inventory" ? (r != null ? Inventory(r) : 0).ToString() : "v" + rng.Next(1000) + (rng.Next(4) == 0 ? "-" + new string('u', rng.Next(60)) : "");
            }
            if (keepInventory && r != null && rng.Next(4) == 0)
                s.Sections["inventory"] = Inventory(r).ToString();
            return s;
        }

        private static string Describe(SaveSet s) => s.Nonce + "{" + string.Join(",", s.Sections.OrderBy(k => k.Key, StringComparer.Ordinal).Select(kv => kv.Key + "=" + (kv.Value == null ? "null" : kv.Value.Length > 12 ? kv.Value.Length + "ch" : kv.Value))) + "}";

        private void Renew()
        {
            int c = PickChar(Holding);
            if (Ref.Char[c] == null) return;
            TokenSpec(c, out HostRef host, out long epoch, out string desc);
            long nowMs = now;
            Exec("Renew c" + c + " " + desc, new[] { c }, true, w => w.Db.RenewLease(new LeaseToken(w.Char[c], host, epoch), nowMs, Ttl).ToString(),
                (ans, pre, post) => StaleCannotCommit("Renew", ans, host, epoch, c));
        }

        private void StaleCannotCommit(string op, string answer, HostRef host, long epoch, int c)
        {
            if (!answer.StartsWith("Ok", StringComparison.Ordinal))
                return;
            int s = Array.IndexOf(Servers, host.ServerId);
            if (s >= 0 && host.Generation < gens[s])
                throw Failure("INV-6: " + op + " from a STALE generation (" + host + " while " + Servers[s] + " is at generation " + gens[s] + ") was acknowledged").Ex();
        }

        private void Save()
        {
            int c = PickChar(Holding);
            if (Ref.Char[c] == null) return;
            TokenSpec(c, out HostRef host, out long epoch, out string desc);
            long expected = ExpectedVersion(c);
            SaveSet set = RandomSet(c, "s" + step, true);
            long nowMs = now;
            CharacterRecord preRec = RefHeader(c);
            Exec("Save c" + c + " " + desc + " exp" + expected + " " + Describe(set), new[] { c }, true,
                w => { DbResult<long> r = w.Db.Save(new LeaseToken(w.Char[c], host, epoch), expected, set, nowMs, Ttl); return St(r) + (r.IsOk ? " v" + r.Value : ""); },
                (ans, pre, post) =>
                {
                    if (ans.StartsWith("Ok", StringComparison.Ordinal))
                    {
                        CommitSafety("Save", preRec, host, epoch, expected, c);
                        CharacterRecord after = RefHeader(c);
                        if (after.Version != preRec.Version + 1)
                            throw Failure("Save acknowledged v" + (preRec.Version + 1) + " but the character is at v" + after.Version).Ex();
                        foreach (KeyValuePair<string, string> kv in set.Sections)
                            if (kv.Value != null && after.Section(kv.Key) != kv.Value)
                                throw Failure("INV-2: an acknowledged save of section '" + kv.Key + "' is not what is stored").Ex();
                        HistoryRule(c, after, "Save");
                    }
                    StaleCannotCommit("Save", ans, host, epoch, c);
                });
            CheckConservation();
        }

        private void CommitSafety(string op, CharacterRecord pre, HostRef host, long epoch, long expected, int c)
        {
            if (pre == null)
                throw Failure(op + " acknowledged on a character that does not exist").Ex();
            if (pre.Lease == null || pre.Lease.State != LeaseState.Active)
                throw Failure(op + " acknowledged while the character was not actively held (" + LeaseText(pre.Lease) + ")").Ex();
            if (pre.Lease.Epoch != epoch || !pre.Lease.Host.Same(host))
                throw Failure("INV-1/INV-4: " + op + " acknowledged with a token (" + host + " e" + epoch + ") that is not the lease (" + LeaseText(pre.Lease) + ")").Ex();
            if (pre.Version != expected)
                throw Failure(op + " acknowledged with expected version " + expected + " while the stored version was " + pre.Version).Ex();
        }

        /// <summary>History rule: every Kth version has a row; rows never exceed the character's version.</summary>
        private void HistoryRule(int c, CharacterRecord after, string op)
        {
            List<HistoryEntry> h = Ref.Db.ListHistory(Ref.Char[c], 100);
            foreach (HistoryEntry e in h)
                if (e.Version > after.Version)
                    throw Failure("history row v" + e.Version + " is newer than the character (v" + after.Version + ") after " + op).Ex();
            if (policy.HistoryEveryKthSave > 0 && after.Version % policy.HistoryEveryKthSave == 0 && !h.Any(e => e.Version == after.Version))
                throw Failure("no history row at v" + after.Version + " (every " + policy.HistoryEveryKthSave + "th commit) after " + op).Ex();
        }

        private void SaveManyRandom()
        {
            int n = 1 + rng.Next(4);
            var cs = new List<int>();
            for (int i = 0; i < n; i++)
            {
                int c = PickChar();
                if (Ref.Char[c] != null && (rng.Next(12) == 0 || !cs.Contains(c)))
                    cs.Add(c);
            }
            if (cs.Count == 0) return;
            var specs = new List<(int c, HostRef host, long epoch, long expected, SaveSet set)>();
            foreach (int c in cs)
            {
                TokenSpec(c, out HostRef host, out long epoch, out string _);
                specs.Add((c, host, epoch, ExpectedVersion(c), RandomSet(c, "m" + step + "." + c, true)));
            }
            long nowMs = now;
            Exec("SaveMany " + string.Join(" | ", specs.Select(s => "c" + s.c + " " + s.host + " e" + s.epoch + " exp" + s.expected + " " + Describe(s.set))), cs.Distinct().ToArray(), true,
                w =>
                {
                    var items = specs.Select(s => new SaveItem { Token = new LeaseToken(w.Char[s.c], s.host, s.epoch), ExpectedVersion = s.expected, Set = s.set }).ToList();
                    DbResult<List<long>> r = w.Db.SaveMany(items, nowMs, Ttl);
                    return St(r) + (r.IsOk ? " [" + string.Join(",", r.Value) + "]" : " idx" + r.Index);
                });
            CheckConservation();
        }

        private void Trade()
        {
            int c1 = PickChar(Holding), c2 = PickChar(Holding);
            if (c1 == c2 || Ref.Char[c1] == null || Ref.Char[c2] == null) return;
            CharacterRecord r1 = RefHeader(c1), r2 = RefHeader(c2);
            if (r1 == null || r2 == null) return;
            long inv1 = Inventory(r1), inv2 = Inventory(r2);
            long k = inv1 > 0 ? rng.Next(0, (int)Math.Min(inv1, 4) + 1) : 0;
            if (rng.Next(6) == 0) k = inv1 + 1 + rng.Next(3);   // more than the giver has: the ledger would go negative, the exchange still moves what it is told
            if (inv1 - k < 0)
                k = inv1;
            TokenSpec(c1, out HostRef h1, out long e1, out string d1);
            TokenSpec(c2, out HostRef h2, out long e2, out string d2);
            // honest trades mostly use the real tokens
            if (rng.Next(3) != 0)
            {
                if (r1.Lease != null) { h1 = r1.Lease.Host.Clone(); e1 = r1.Lease.Epoch; }
                if (r2.Lease != null) { h2 = r2.Lease.Host.Clone(); e2 = r2.Lease.Epoch; }
            }
            long x1 = rng.Next(10) == 0 ? r1.Version + 1 : r1.Version, x2 = rng.Next(10) == 0 ? r2.Version + 1 : r2.Version;
            SaveSet s1 = VWorldSet("t" + step + "a", "inventory", (inv1 - k).ToString(), "wallet", "w" + rng.Next(100));
            SaveSet s2 = VWorldSet("t" + step + "b", "inventory", (inv2 + k).ToString());
            int extra = rng.Next(8);
            SaveSet s3 = null;
            if (extra == 0) s3 = VWorldSet("t" + step + "c", "evil", "x");                      // policy violation mid-batch
            else if (extra == 1) s3 = VWorldSet("t" + step + "c", "profile", new string('p', 130)); // too large mid-batch
            long nowMs = now;
            string name = "Trade c" + c1 + "->c" + c2 + " k" + k + (s3 != null ? " +bad" + extra : "") + " " + h1 + "e" + e1 + " " + h2 + "e" + e2;
            Exec(name, new[] { c1, c2 }, true, w =>
            {
                var items = new List<SaveItem>
                {
                    new SaveItem { Token = new LeaseToken(w.Char[c1], h1, e1), ExpectedVersion = x1, Set = s1 },
                    new SaveItem { Token = new LeaseToken(w.Char[c2], h2, e2), ExpectedVersion = x2, Set = s2 },
                };
                if (s3 != null)
                {
                    int c3 = (c2 + 1) % NC == c1 ? (c2 + 2) % NC : (c2 + 1) % NC;
                    if (w.Char[c3] != null)
                        items.Add(new SaveItem { Token = new LeaseToken(w.Char[c3], h2, e2), ExpectedVersion = 1, Set = s3 });
                }
                DbResult<List<long>> r = w.Db.SaveMany(items, nowMs, Ttl);
                return St(r) + (r.IsOk ? " [" + string.Join(",", r.Value) + "]" : " idx" + r.Index);
            }, (ans, pre, post) =>
            {
                if (ans.StartsWith("Ok", StringComparison.Ordinal))
                {
                    CommitSafety("Trade(1)", r1, h1, e1, x1, c1);
                    CommitSafety("Trade(2)", r2, h2, e2, x2, c2);
                    StaleCannotCommit("Trade(1)", ans, h1, e1, c1);
                    StaleCannotCommit("Trade(2)", ans, h2, e2, c2);
                    CharacterRecord a1 = RefHeader(c1), a2 = RefHeader(c2);
                    if (Inventory(a1) != inv1 - k || Inventory(a2) != inv2 + k)
                        throw Failure("INV-2: an acknowledged trade is not what is stored").Ex();
                    foreach (int c in new[] { c1, c2 })
                    {
                        HistoryEntry he = Ref.Db.ListHistory(Ref.Char[c], 100).FirstOrDefault(e => e.Version == RefHeader(c).Version);
                        if (he == null || he.Reason != HistoryReasons.Trade)
                            throw Failure("a committed trade left no 'trade' history row for c" + c + " (found " + (he == null ? "none" : he.Reason) + ")").Ex();
                    }
                }
            });
            CheckConservation();
        }

        private static SaveSet VWorldSet(string nonce, params string[] pairs) => VWorld.Set(nonce, pairs);

        private void Release()
        {
            int c = PickChar(Holding);
            if (Ref.Char[c] == null) return;
            TokenSpec(c, out HostRef host, out long epoch, out string desc);
            long expected = ExpectedVersion(c);
            SaveSet set = rng.Next(3) == 0 ? null : RandomSet(c, "r" + step, true);
            long nowMs = now;
            CharacterRecord preRec = RefHeader(c);
            Exec("Release c" + c + " " + desc + " exp" + expected + " " + (set == null ? "null" : Describe(set)), new[] { c }, true,
                w => w.Db.Release(new LeaseToken(w.Char[c], host, epoch), expected, set, nowMs).ToString(),
                (ans, pre, post) =>
                {
                    if (ans.StartsWith("Ok", StringComparison.Ordinal))
                    {
                        CommitSafety("Release", preRec, host, epoch, expected, c);
                        CharacterRecord after = RefHeader(c);
                        if (after.Lease != null)
                            throw Failure("a released character still has a lease: " + LeaseText(after.Lease)).Ex();
                        List<HistoryEntry> h = Ref.Db.ListHistory(Ref.Char[c], 100);
                        if (!h.Any(e => e.Version == after.Version))
                            throw Failure("a release left no history row at v" + after.Version).Ex();
                    }
                    StaleCannotCommit("Release", ans, host, epoch, c);
                });
            CheckConservation();
        }

        private void Begin()
        {
            int c = PickChar(Holding);
            if (Ref.Char[c] == null) return;
            TokenSpec(c, out HostRef host, out long epoch, out string desc);
            long expected = ExpectedVersion(c);
            SaveSet set = rng.Next(3) == 0 ? new SaveSet { Nonce = "b" + step } : RandomSet(c, "b" + step, true);
            int ds = rng.Next(Servers.Length);
            string realm = Realms[rng.Next(Realms.Length)];
            int genMode = rng.Next(10) == 0 ? 1 : (rng.Next(3) == 0 ? 3 : 0);
            HostRef dest = genMode == 3 ? new HostRef(Servers[ds], 0, realm) : HostOf(ds, realm, genMode);
            long ttl = rng.Next(5) == 0 ? 0 : (rng.Next(2) == 0 ? 20_000 : 30_000);
            bool prot = rng.Next(5) != 0;
            var x = new Xfer { Id = HexId(), SecretText = "secret-" + rng.Next(1000), Protected = prot, DestServer = dest.ServerId, DestRealm = realm, DestGen = dest.Generation };
            x.Hash = prot ? RedirectSecret.Hash(x.Id, Encoding.UTF8.GetBytes(x.SecretText)) : "";
            if (prot && rng.Next(15) == 0) x.Hash = "NOT-A-HASH";
            long nowMs = now;
            CharacterRecord preRec = RefHeader(c);
            string answer = Exec("Begin c" + c + " " + desc + " exp" + expected + " -> " + dest + " ttl" + ttl + (prot ? " prot" : " plain") + " " + Describe(set), new[] { c }, true,
                w => { DbResult<TransferTicket> r = w.Db.BeginTransfer(new LeaseToken(w.Char[c], host, epoch), expected, set, dest, nowMs, ttl, new TransferProtection(x.Id, x.Hash)); return St(r) + (r.IsOk ? " v" + r.Value.Version + " g" + r.Value.ToGeneration : ""); },
                (ans, pre, post) =>
                {
                    if (ans.StartsWith("Ok", StringComparison.Ordinal))
                    {
                        CommitSafety("Begin", preRec, host, epoch, expected, c);
                        CharacterRecord after = RefHeader(c);
                        if (after.Lease == null || after.Lease.State != LeaseState.InTransit || after.Transfer == null || after.Transfer.Id != x.Id)
                            throw Failure("a begun hand-off left the character as " + LeaseText(after.Lease) + " / " + XferText(after.Transfer)).Ex();
                        HistoryEntry he = Ref.Db.ListHistory(Ref.Char[c], 100).FirstOrDefault(e => e.Version == after.Version);
                        if (he == null || he.Reason != HistoryReasons.Begin)
                            throw Failure("a begun hand-off left no 'begin' history row (found " + (he == null ? "none" : he.Reason) + ")").Ex();
                    }
                    StaleCannotCommit("Begin", ans, host, epoch, c);
                });
            if (answer.StartsWith("Ok", StringComparison.Ordinal))
            {
                xfers[c] = x;
                allXfers.Add(x);
            }
            CheckConservation();
        }

        private Xfer PickXfer(int c)
        {
            if (rng.Next(10) == 0 && allXfers.Count > 0)
                return allXfers[rng.Next(allXfers.Count)];
            return xfers[c];
        }

        private void Redeem()
        {
            int c = PickChar(Pending);
            Xfer x = xfers[c];
            if (x == null) return;
            string id = rng.Next(25) == 0 ? HexId() : x.Id;
            int hm = rng.Next(12);
            string hash = x.Protected ? x.Hash : RedirectSecret.Hash(x.Id, Encoding.UTF8.GetBytes(x.SecretText));
            if (hm == 0) hash = Hash64();
            else if (hm == 1) hash = "";
            else if (hm == 2) hash = null;
            else if (hm == 3) hash = hash.ToUpperInvariant();
            string server = rng.Next(8) == 0 ? Servers[rng.Next(Servers.Length)] : x.DestServer;
            long gen = rng.Next(8) == 0 ? gens[Math.Max(0, Array.IndexOf(Servers, server))] + rng.Next(2) : (x.DestGen != 0 ? x.DestGen : gens[Math.Max(0, Array.IndexOf(Servers, x.DestServer))]);
            string realm = rng.Next(8) == 0 ? "" : (rng.Next(10) == 0 ? "other" : x.DestRealm);
            string channel = rng.Next(3) == 0 ? "chB" : "chA";
            long nowMs = now;
            int owner = c;
            // which character holds the transfer?
            for (int k = 0; k < NC; k++)
                if (xfers[k] == x) { owner = k; break; }
            string answer = Exec("Redeem " + id.Substring(0, 6) + " by " + (hash == null ? "null" : hash.Length > 8 ? hash.Substring(0, 8) : hash) + " node " + server + "#" + gen + "/" + realm + " " + channel, new[] { owner }, true,
                w => { DbResult<RedeemGrant> r = w.Db.RedeemTransfer(id, hash, new HostRef(server, gen, realm), channel, nowMs, "inc", 7); return St(r) + (r.IsOk ? " " + r.Value.State + (r.Value.Replay ? " replay" : "") : ""); },
                (ans, pre, post) =>
                {
                    if (!ans.StartsWith("Ok", StringComparison.Ordinal))
                        return;
                    if (redeemChannel.TryGetValue(id, out string first) && first != channel)
                        throw Failure("INV-5: transfer " + id.Substring(0, 6) + " was redeemed on channel " + first + " and then ALSO on " + channel).Ex();
                    redeemChannel[id] = channel;
                    if (x.Protected && id == x.Id && hash != x.Hash)
                        throw Failure("INV-5: a redemption with a wrong hash was acknowledged").Ex();
                });
        }

        private void Deliver()
        {
            int c = PickChar(Pending);
            Xfer x = xfers[c];
            if (x == null) return;
            long nowMs = now;
            int owner = Array.FindIndex(xfers, e => e == x);
            Exec("Deliver " + x.Id.Substring(0, 6), owner >= 0 ? new[] { owner } : new int[0], true, w => w.Db.MarkTransferDelivered(x.Id, nowMs).ToString());
        }

        private void Accept()
        {
            int c = PickChar(Pending);
            Xfer x = PickXfer(c);
            if (x == null) return;
            int owner = Array.FindIndex(xfers, e => e == x);
            if (owner < 0) return;
            int sm = rng.Next(12);
            string server = sm == 0 ? Servers[(Array.IndexOf(Servers, x.DestServer) + 1) % Servers.Length] : x.DestServer;
            int si = Math.Max(0, Array.IndexOf(Servers, server));
            long gen = gens[si];
            if (rng.Next(10) == 0) gen = Math.Max(1, gen - 1);
            // (a generation AHEAD of the registry is accepted by every provider: that defect has its own tests, VerifyHostGenerationTests, and would hide everything else here)
            else if (rng.Next(25) == 0) { /* the registry's own generation: the draw stays so recorded seeds replay the same */ }
            string realm = rng.Next(14) == 0 ? "other" : x.DestRealm;
            int hm = rng.Next(12);
            string hash = x.Protected ? x.Hash : "";
            if (hm == 0) hash = Hash64();
            else if (hm == 1) hash = "";
            else if (hm == 2) hash = null;
            string transferId = rng.Next(20) == 0 ? HexId() : x.Id;
            HostRef dest = new HostRef(server, gen, realm);
            long nowMs = now;
            CharacterRecord preRec = RefHeader(owner);
            Exec("Accept c" + owner + " " + transferId.Substring(0, 6) + " by " + dest + " hash " + (hash == null ? "null" : hash.Length > 8 ? hash.Substring(0, 8) : hash), new[] { owner }, true,
                w => { DbResult<LeaseGrant> r = w.Db.AcceptTransfer(w.Char[owner], transferId, dest, nowMs, Ttl, hash); return St(r) + (r.IsOk ? " e" + r.Value.Token.Epoch + " v" + r.Value.Record.Version : ""); },
                (ans, pre, post) =>
                {
                    if (!ans.StartsWith("Ok", StringComparison.Ordinal))
                        return;
                    CharacterRecord after = RefHeader(owner);
                    bool changed = after.Epoch != preRec.Epoch;
                    if (changed)
                    {
                        // a real acceptance: the ticket was pending, matched, redeemed (when protected), for this destination, unexpired
                        TransferInfo t = preRec.Transfer;
                        if (t == null || t.Id != transferId)
                            throw Failure("INV-5: an acceptance changed authority without a pending ticket with that id").Ex();
                        if (!acceptedOnce.Add(transferId))
                            throw Failure("INV-5: the ticket " + transferId.Substring(0, 6) + " was accepted TWICE").Ex();
                        if (t.IsProtected && (hash != t.SecretHash || t.State != TransferState.Redeemed))
                            throw Failure("INV-5: a protected ticket was accepted with hash " + hash + " in state " + t.State).Ex();
                        if (t.ToServer != dest.ServerId || t.ToRealm != dest.Realm || (t.ToGeneration != 0 && t.ToGeneration != dest.Generation))
                            throw Failure("INV-6: the ticket for " + t.ToServer + "#" + t.ToGeneration + "/" + t.ToRealm + " was accepted by " + dest).Ex();
                        if (nowMs > t.ExpiresMs)
                            throw Failure("an expired ticket (" + t.ExpiresMs + " < " + nowMs + ") was accepted").Ex();
                        if (after.Epoch != preRec.Epoch + 1 || after.Lease == null || after.Lease.State != LeaseState.Active || !after.Lease.Host.Same(dest))
                            throw Failure("a real acceptance left " + LeaseText(after.Lease) + " at epoch " + after.Epoch).Ex();
                    }
                    else if (preRec.Lease == null || !preRec.Lease.Host.Same(dest) || preRec.Lease.State != LeaseState.Active)
                        throw Failure("a REPLAYED acceptance was acknowledged although the destination does not hold the character (" + LeaseText(preRec.Lease) + ")").Ex();
                });
        }

        private void Abort()
        {
            int c = PickChar(Pending);
            if (Ref.Char[c] == null) return;
            Xfer x = xfers[c] ?? PickXfer(c);
            TokenSpec(c, out HostRef host, out long epoch, out string desc);
            string id = x != null && rng.Next(12) != 0 ? x.Id : HexId();
            long nowMs = now;
            CharacterRecord preRec = RefHeader(c);
            Exec("Abort c" + c + " " + id.Substring(0, 6) + " " + desc, new[] { c }, true,
                w => { DbResult<LeaseGrant> r = w.Db.AbortTransfer(new LeaseToken(w.Char[c], host, epoch), id, nowMs, Ttl); return St(r) + (r.IsOk ? " e" + r.Value.Token.Epoch : ""); },
                (ans, pre, post) =>
                {
                    if (ans.StartsWith("Ok", StringComparison.Ordinal))
                    {
                        CharacterRecord after = RefHeader(c);
                        if (preRec.Transfer == null || preRec.Transfer.Id != id || after.Epoch != preRec.Epoch + 1 || after.Lease == null || after.Lease.State != LeaseState.Active || after.Transfer != null)
                            throw Failure("an acknowledged abort left " + LeaseText(after.Lease) + " / " + XferText(after.Transfer)).Ex();
                    }
                    StaleCannotCommit("Abort", ans, host, epoch, c);
                });
        }

        private void Delete()
        {
            int c = PickChar();
            if (Ref.Char[c] == null) return;
            CharacterRecord r = RefHeader(c);
            if (r == null) return;
            int a = Array.IndexOf(Ref.Acct, r.AccountId);
            if (rng.Next(10) == 0) a = (a + 1) % NA;
            long nowMs = now;
            long inv = Inventory(r);
            string ans = Exec("Delete c" + c + " by a" + a, new[] { c }, true, w => w.Db.DeleteCharacter(w.Acct[a], w.Char[c], nowMs).ToString());
            if (ans == "Ok")
                expectedInventory -= inv;
            CheckConservation();
        }

        private void BanLike()
        {
            int a = rng.Next(NA);
            int kind = rng.Next(6);
            long nowMs = now;
            string desc;
            Func<World, string> op;
            int[] touched = new int[0];
            switch (kind)
            {
                case 0: { long until = nowMs + (rng.Next(2) == 0 ? 60_000 : 3_600_000); desc = "Ban a" + a + " until " + until; op = w => { DbResult<BanInfo> r = w.Db.BanAccount(w.Acct[a], until, "evidence", nowMs, "op1", "BAN" + a + step); return St(r) + (r.IsOk ? " g" + r.Value.SessionGen + " " + r.Value.BanId : ""); }; break; }
                case 1: desc = "BanForever a" + a; op = w => { DbResult<BanInfo> r = w.Db.BanAccount(w.Acct[a], 0, "bad", nowMs, "op1", "FOR" + a + step); return St(r) + (r.IsOk ? " g" + r.Value.SessionGen : ""); }; break;
                case 2: desc = "BanPast a" + a; op = w => St(w.Db.BanAccount(w.Acct[a], nowMs - 5, "x", nowMs, "op1")); break;
                case 3: desc = "Unban a" + a; op = w => w.Db.UnbanAccount(w.Acct[a], nowMs, "op1").ToString(); break;
                case 4: desc = "Bump a" + a; op = w => { DbResult<long> r = w.Db.BumpSessionGen(w.Acct[a], nowMs, "test"); return St(r) + (r.IsOk ? " g" + r.Value : ""); }; break;
                default:
                {
                    bool? banFlag = rng.Next(4) == 0 ? (bool?)true : (rng.Next(3) == 0 ? (bool?)false : null);
                    desc = "UpdateAccount a" + a + " ban=" + (banFlag.HasValue ? banFlag.Value.ToString() : "-");
                    op = w => w.Db.UpdateAccount(w.Acct[a], null, nowMs, banFlag, banFlag == true ? "updated" : null).ToString();
                    break;
                }
            }
            Exec(desc, touched, false, op);
            CompareAccounts(desc);
        }

        private void CompareAccounts(string phase)
        {
            string reference = string.Join("\n", Enumerable.Range(0, NA).Select(a => DumpAccount(Ref, a)));
            for (int i = 1; i < worlds.Count; i++)
            {
                string other = string.Join("\n", Enumerable.Range(0, NA).Select(a => DumpAccount(worlds[i], a)));
                if (other != reference)
                    throw Failure("accounts differ after " + phase + " between " + Ref.Name + " and " + worlds[i].Name + "\n--- " + Ref.Name + "\n" + reference + "\n--- " + worlds[i].Name + "\n" + other).Ex();
            }
        }

        private readonly List<string> issued = new List<string>();

        private void Devices()
        {
            int a = rng.Next(NA);
            int kind = rng.Next(5);
            long nowMs = now;
            string desc;
            Func<World, string> op;
            string hash = Hash64();
            string newHash = Hash64();
            string known = issued.Count > 0 ? issued[rng.Next(issued.Count)] : Hash64();
            long ttl = rng.Next(3) == 0 ? 20_000 : 3_600_000;
            switch (kind)
            {
                case 0:
                    desc = "Issue a" + a + " " + hash.Substring(0, 6);
                    op = w => { DbResult<DeviceTokenInfo> r = w.Db.IssueDeviceToken(w.Acct[a], hash, nowMs, ttl, "src" + a); return St(r) + (r.IsOk ? " " + r.Value.Id : ""); };
                    issued.Add(hash);
                    break;
                case 1:
                    desc = "Use " + known.Substring(0, 6) + " rotate " + newHash.Substring(0, 6);
                    op = w => { DeviceTokenUse r = w.Db.UseDeviceToken(known, nowMs, ttl, newHash, 5_000); if (r.IsOk) { } return r.Status + (r.Replayed ? " replayed" : "") + (r.IsOk ? " " + r.Token.Id + "/" + r.Token.ExpiresMs : ""); };
                    issued.Add(newHash);
                    break;
                case 2:
                    desc = "Use " + known.Substring(0, 6) + " plain";
                    op = w => { DeviceTokenUse r = w.Db.UseDeviceToken(known, nowMs, ttl, null, 5_000); return r.Status + (r.Replayed ? " replayed" : "") + (r.IsOk ? " " + r.Token.Id + "/" + r.Token.ExpiresMs : ""); };
                    break;
                case 3:
                    desc = "Revoke " + known.Substring(0, 6);
                    op = w => w.Db.RevokeDeviceToken(known).ToString();
                    break;
                default:
                    desc = "RevokeAll a" + a;
                    op = w => w.Db.RevokeAllDeviceTokens(w.Acct[a]).ToString();
                    break;
            }
            Exec(desc, new int[0], false, op);
            CompareAccounts(desc);
            foreach (World w in worlds)
                if (w.Db.ListDeviceTokens(w.Acct[a], now).Count > policy.MaxDevicesPerAccount)
                    throw Failure("an account holds more than " + policy.MaxDevicesPerAccount + " device tokens on " + w.Name).Ex();
        }

        private void Restore()
        {
            int c = PickChar();
            if (Ref.Char[c] == null) return;
            CharacterRecord r = RefHeader(c);
            if (r == null) return;
            List<HistoryEntry> hist = Ref.Db.ListHistory(Ref.Char[c], 100);
            long version = hist.Count > 0 && rng.Next(10) != 0 ? hist[rng.Next(hist.Count)].Version : 999;
            long nowMs = now;
            long invBefore = Inventory(r);
            HistorySnapshot old = Ref.Db.GetHistory(Ref.Char[c], version);
            string ans = Exec("Restore c" + c + " to v" + version, new[] { c }, true, w => { DbResult<long> res = w.Db.RestoreFromHistory(w.Char[c], version, "op1", nowMs); return St(res) + (res.IsOk ? " v" + res.Value : ""); },
                (a, pre, post) =>
                {
                    if (a.StartsWith("Ok", StringComparison.Ordinal))
                    {
                        CharacterRecord after = RefHeader(c);
                        if (after.Version <= r.Version)
                            throw Failure("a restore did not create a NEW version (" + r.Version + " -> " + after.Version + ")").Ex();
                        if (after.Epoch <= r.Epoch || after.Lease != null)
                            throw Failure("a restore left the lease/epoch as " + LeaseText(after.Lease) + " e" + after.Epoch + " (a zombie holder could write over it)").Ex();
                        if (old == null)
                            throw Failure("a restore to v" + version + " succeeded although the history had no such row before").Ex();
                        foreach (KeyValuePair<string, string> kv in old.Sections)
                            if (after.Section(kv.Key) != kv.Value)
                                throw Failure("a restore to v" + version + " did not restore section '" + kv.Key + "'").Ex();
                        if (after.Sections.Count != old.Sections.Count)
                            throw Failure("a restore to v" + version + " left " + after.Sections.Count + " sections instead of " + old.Sections.Count).Ex();
                    }
                });
            if (ans.StartsWith("Ok", StringComparison.Ordinal))
            {
                // an operator action is an explicit source or sink of items: the books are re-based
                expectedInventory += Inventory(RefHeader(c)) - invBefore;
            }
            CheckConservation();
        }

        private void Maintenance()
        {
            int kind = rng.Next(6);
            long nowMs = now;
            string desc;
            Func<World, string> op;
            switch (kind)
            {
                case 0: desc = "SnapshotHistory"; op = w => w.Db.SnapshotHistory(nowMs, 10_000, 400).ToString(); break;
                case 1: desc = "PruneHistory"; op = w => w.Db.PruneHistory(30_000, nowMs, 1000, 2).ToString(); break;
                case 2: desc = "PurgeDeleted"; op = w => w.Db.PurgeDeletedCharacters(60_000, nowMs, 1000).ToString(); break;
                case 3: desc = "PurgeNeverEntered"; op = w => w.Db.PurgeNeverEnteredAccounts(3_600_000_000L, nowMs, 1000).ToString(); break;
                case 4:
                    desc = "PruneAudit";
                    // the refusal lines (write.fenced / write.refused) and the node's free-form lines are written within a per-second budget that is not durable and not shared by the pool's lanes, so the providers legitimately hold
                    // different NUMBERS of them: pruning a bounded batch of the oldest lines would then remove different durable lines, and the counts differ. The whole eligible range is pruned and only "done" is compared.
                    op = w => { w.Db.PruneAudit(3_000_000, nowMs, 100_000); return "done"; };
                    break;
                default: desc = "Audit"; op = w => { w.Db.Audit("note", w.Char[0], w.Acct[0], "s0", "detail", nowMs); return "done"; }; break;
            }
            Exec(desc, Enumerable.Range(0, NC).Where(c => Ref.Char[c] != null).ToArray(), false, op);
            CompareAccounts(desc);
            // the characters a purge removed can never come back to life: mark them so the generator stops using them
            for (int c = 0; c < NC; c++)
            {
                if (Ref.Char[c] != null && Ref.Db.GetCharacter(Ref.Char[c]) == null)
                { /* soft-deleted or purged: kept in the slot table so the dumps keep comparing "deleted" */ }
            }
        }

        private void Cluster()
        {
            int kind = rng.Next(9);
            long nowMs = now;
            int si = rng.Next(Servers.Length);
            string server = Servers[si];
            string desc;
            Func<World, string> op;
            switch (kind)
            {
                case 0:
                {
                    string inc = "inc-" + rng.Next(3);
                    long claimed = rng.Next(3) == 0 ? 0 : Math.Max(0, gens[si] + rng.Next(-1, 2));
                    desc = "RegisterIncarnation " + server + " " + inc + " claims " + claimed;
                    op = w => { DbResult<HostRegistration> r = w.Db.RegisterIncarnation(server, inc, claimed, nowMs); return St(r) + (r.IsOk ? " g" + r.Value.Generation + (r.Value.Resumed ? " resumed" : "") : ""); };
                    break;
                }
                case 1:
                    desc = "FenceHost " + server;
                    op = w => "g" + w.Db.FenceHost(server, nowMs, "op1");
                    break;
                case 2:
                {
                    long seen = nowMs - rng.Next(5000);
                    desc = "TouchLastSeen " + seen;
                    op = w => { long before = w.Db.TouchLastSeen(seen); return before + "/" + w.Db.GetLastSeenMs(); };
                    break;
                }
                case 3:
                {
                    string id = "node-" + rng.Next(3);
                    var rec = new NodeRecord { NodeId = id, Role = rng.Next(2) == 0 ? "city" : "dungeon", Serial = rng.Next(5), AdvertiseHost = "10.0.0." + rng.Next(5), AdvertisePort = rng.Next(3) == 0 ? 70000 : 7000 + rng.Next(5), SecretVersion = rng.Next(3) };
                    desc = "PutNode " + id + " port " + rec.AdvertisePort;
                    op = w => { DbStatus st = w.Db.PutNode(rec, nowMs); NodeRecord got = w.Db.GetNode(id); return st + "/" + (got == null ? "-" : got.Role + got.Serial + got.AdvertiseHost + got.AdvertisePort + got.SecretVersion + got.Revoked) + "/" + w.Db.ListNodes().Count; };
                    break;
                }
                case 4:
                {
                    string id = "node-" + rng.Next(4);
                    bool revoke = rng.Next(2) == 0;
                    desc = "SetNodeRevoked " + id + " " + revoke;
                    op = w => w.Db.SetNodeRevoked(id, revoke, nowMs) + "/" + string.Join(",", w.Db.ListNodes().Select(n => n.NodeId + n.Revoked));
                    break;
                }
                case 5:
                {
                    string id = "run:" + rng.Next(4);
                    var run = new RunRecord { RunId = id, HostId = server, HostGeneration = gens[si], State = (RunState)rng.Next(4), Members = "a,b", CreatedMs = nowMs - rng.Next(10_000), ExpiresMs = nowMs - rng.Next(100_000), Attempts = rng.Next(3) };
                    desc = "PutRun " + id + " " + run.State;
                    op = w => w.Db.PutRun(run, nowMs) + "/" + string.Join(",", w.Db.ListRuns(null).Select(r => r.RunId + r.State + r.Attempts)) + "/" + w.Db.ListRuns(RunState.Closed).Count;
                    break;
                }
                case 6:
                {
                    string id = "run:" + rng.Next(4);
                    bool prune = rng.Next(2) == 0;
                    desc = (prune ? "PruneRuns" : "DeleteRun ") + id;
                    op = w => (prune ? w.Db.PruneRuns(30_000, nowMs, 100).ToString() : w.Db.DeleteRun(id).ToString()) + "/" + string.Join(",", w.Db.ListRuns(null).Select(r => r.RunId));
                    break;
                }
                case 7:
                {
                    int c = PickChar();
                    CharacterRecord r = Ref.Char[c] == null ? null : RefHeader(c);
                    long ver = r != null ? Math.Max(1, r.Version - rng.Next(0, 4)) : 1;
                    desc = "GetHistory c" + c + " v" + ver;
                    op = w =>
                    {
                        if (w.Char[c] == null) return "none";
                        HistorySnapshot h = w.Db.GetHistory(w.Char[c], ver);
                        return h == null ? "null" : h.Entry.Reason + "/" + string.Join(";", h.Sections.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => k.Key + "=" + k.Value));
                    };
                    break;
                }
                default:
                    desc = "Integrity";
                    op = w => { IntegrityReport rep = w.Db.CheckIntegrity(); return rep.Ok ? "ok" : "BROKEN " + rep; };
                    break;
            }
            string ans = Exec(desc, new int[0], false, op);
            if (kind == 0 && ans.StartsWith("Ok g", StringComparison.Ordinal))
                gens[si] = long.Parse(ans.Substring(4).Split(' ')[0]);
            else if (kind == 1)
                gens[si] = long.Parse(ans.Substring(1));
            if (kind >= 0)
                CompareDumps("after " + desc, true);
            if (ans.StartsWith("BROKEN", StringComparison.Ordinal))
                throw Failure("integrity check failed during legal use: " + ans).Ex();
        }

        private void Restart()
        {
            int s = rng.Next(Servers.Length);
            long nowMs = now;
            long expected = gens[s] + 1;
            string ans = Exec("RegisterHost " + Servers[s], new int[0], false, w => w.Db.RegisterHost(Servers[s], nowMs).ToString());
            gens[s] = long.Parse(ans);
            if (gens[s] != expected)
                throw Failure("a host restart gave generation " + gens[s] + ", expected " + expected).Ex();
            CompareDumps("after restart", true);
        }

        /// <summary>
        /// The local-file provider was killed by a simulated crash: its process is gone, and with it what only lives in a process (the ban grace of a banned account's character: BanGrace, "a restart gives a fresh
        /// grace"). Every other provider is restarted the same way at the same moment, because the providers are compared on the SAME history; otherwise a save for a banned account is refused by the one that
        /// has seen the ban for a minute and accepted by the one that has just started, and that is not a disagreement about the contract.
        /// </summary>
        private void RestartTheOthers(World killed)
        {
            foreach (World w in worlds)
                if (w != killed)
                    w.Rig.RestartProcess();
        }

        private void Reopen()
        {
            // every provider is closed and opened again (a kill for the local-file one): the committed state is exactly what it was (INV-2)
            string[] before = worlds.Select(w => DumpAll(w)).ToArray();
            trace.Add("#" + step + " Reopen/Kill all");
            for (int i = 0; i < worlds.Count; i++)
            {
                if (rng.Next(2) == 0) worlds[i].Rig.Kill(); else worlds[i].Rig.Reopen();
                string after = DumpAll(worlds[i]);
                if (after != before[i])
                    throw Failure("INV-2: the committed state of " + worlds[i].Name + " is different after a kill/reopen:\n--- before\n" + before[i] + "\n--- after\n" + after).Ex();
            }
        }

        private void Crash()
        {
            // a crash at a named point of the NEXT commit of the local-file provider: the state afterwards is the state before (nothing was written) or the whole operation, never a part of it
            World file = worlds.FirstOrDefault(w => w.Name == VRig.File);
            if (file == null) { Save(); return; }
            string[] points = { "wal.begin", "wal.written", "wal.flushed" };
            string point = points[rng.Next(points.Length)];
            string beforeFile = DumpAll(file);
            OpsRun++;
            // choose an operation that commits for sure: a save with the real token
            int c = PickChar();
            if (Ref.Char[c] == null) return;
            CharacterRecord r = RefHeader(c);
            if (r == null || r.Lease == null || r.Lease.State != LeaseState.Active) return;
            int hs = Array.IndexOf(Servers, r.Lease.Host.ServerId);
            if (hs >= 0 && r.Lease.Host.Generation < gens[hs]) return;   // a void lease cannot save: nothing would commit
            AccountRecord owner = Ref.Db.GetAccount(r.AccountId);
            if (owner != null && owner.IsBannedAt(now)) return;          // the save of a banned account's character is refused once its grace has run out (BanGrace): the probe needs a commit that happens
            HostRef host = r.Lease.Host.Clone();
            long epoch = r.Lease.Epoch;
            SaveSet set = VWorld.Set("crash" + step, "wallet", "w-crash-" + step);
            long expected = r.Version;
            long nowMs = now;
            trace.Add("#" + step + " Crash(" + point + ") save c" + c);
            // the other providers carry the save out normally
            string[] answers = new string[worlds.Count];
            for (int i = 0; i < worlds.Count; i++)
            {
                World w = worlds[i];
                if (w == file)
                {
                    var db = (LocalFileDatabase)w.Db;
                    db.FailPoint = p => { if (p == point) throw new LocalFileDatabase.SimulatedCrash(p); };
                    try { answers[i] = St(w.Db.Save(new LeaseToken(w.Char[c], host, epoch), expected, set, nowMs, Ttl)); }
                    catch (LocalFileDatabase.SimulatedCrash) { answers[i] = "CRASH"; }
                    db.FailPoint = null;
                }
                else
                    answers[i] = Safe(() => St(w.Db.Save(new LeaseToken(w.Char[c], host, epoch), expected, set, nowMs, Ttl)));
            }
            if (answers[0] != "Ok")
                throw Failure("the crash probe save was refused by the reference: " + answers[0]).Ex();
            file.Rig.Kill();
            RestartTheOthers(file);
            string afterFile = DumpAll(file);
            string refAfter = DumpAll(Ref);
            if (afterFile == refAfter)
            {
                if (point == "wal.begin")
                    throw Failure("a crash BEFORE the log was written still left the commit in the log").Ex();
            }
            else if (afterFile == beforeFile && point == "wal.begin")
            {
                // never written: the caller never got an answer and retries; the retry must succeed and converge
                DbResult<long> again = file.Db.Save(new LeaseToken(file.Char[c], host, epoch), expected, set, nowMs, Ttl);
                if (!again.IsOk)
                    throw Failure("after a crash before the write the retry of the same save was refused: " + again).Ex();
            }
            else
                throw Failure("after a crash at " + point + " the state is neither the one before nor the one after the commit:\n--- before\n" + beforeFile + "\n--- after\n" + afterFile + "\n--- reference after\n" + refAfter).Ex();
            CompareDumps("after crash recovery", true);
            CheckConservation();
        }
    }

    [TestFixture]
    public class VerifyDifferentialTests
    {
        private static int FirstSeed => int.TryParse(Environment.GetEnvironmentVariable("SM_VERIFY_FIRST_SEED"), out int n) && n > 0 ? n : 1;
        private static int Seeds => int.TryParse(Environment.GetEnvironmentVariable("SM_VERIFY_SEEDS"), out int n) && n > 0 ? n : 12;
        private static int Steps => int.TryParse(Environment.GetEnvironmentVariable("SM_VERIFY_STEPS"), out int n) && n > 0 ? n : 250;

        private static string[] Kinds()
        {
            var kinds = new List<string> { VRig.Memory, VRig.File, VRig.Sqlite, VRig.PoolSqlite };
            if (VRig.PostgresAvailable)
                kinds.Add(VRig.Postgres);
            return kinds.ToArray();
        }

        private static void RunSeed(int seed, int steps, Dictionary<string, int> coverage)
        {
            var sim = new FuzzSim(seed, Kinds());
            try
            {
                sim.Run(steps);
            }
            finally
            {
                foreach (KeyValuePair<string, int> kv in sim.Coverage)
                {
                    coverage.TryGetValue(kv.Key, out int n);
                    coverage[kv.Key] = n + kv.Value;
                }
                sim.Dispose();
            }
        }

        [Test]
        public void Verify_AllProviders_AgreeOnEveryAnswerAndEveryStoredState_AndKeepTheSafetyInvariants_ManySeeds()
        {
            var failures = new List<string>();
            var coverage = new Dictionary<string, int>();
            for (int seed = FirstSeed; seed < FirstSeed + Seeds; seed++)
            {
                try { RunSeed(seed, Steps, coverage); }
                catch (VerifyFailure e) { failures.Add(e.Message); if (failures.Count >= 3) break; }
            }
            TestContext.Out.WriteLine("coverage: " + string.Join(", ", coverage.OrderBy(k => k.Key).Select(k => k.Key + "=" + k.Value)));
            if (failures.Count > 0)
                Assert.Fail(failures.Count + " seed(s) failed.\n" + string.Join("\n=====\n", failures));
        }

        /// <summary>
        /// The seeds that once made the providers "disagree" because of what lives only in a provider's process (ProcessMemory): about a save for a banned account (the ban grace): 2 and 6 (the in-memory provider had seen
        /// the ban for a minute, the local-file one had been killed by a simulated crash and had started afresh), 12 (the crash probe itself saved for a banned account), 14 and 50 (the pooled provider counted the grace
        /// per lane); and about the count of RevokeAll (472: the hourly sweep of expired device tokens had run in one provider and not in the other). They must stay green, on every provider.
        /// </summary>
        [TestCase(2)]
        [TestCase(6)]
        [TestCase(12)]
        [TestCase(14)]
        [TestCase(50)]
        [TestCase(472)]
        public void Verify_AllProviders_AgreeOnTheSeedsThatOnceDivergedOnTheBanGrace(int seed)
        {
            var coverage = new Dictionary<string, int>();
            try { RunSeed(seed, Steps, coverage); }
            catch (VerifyFailure e) { Assert.Fail(e.Message); }
        }

        /// <summary>
        /// The minimal sequence behind those seeds, with no randomness. The rule (BanGrace, CH39): a banned account's character keeps saving for 60 s after the provider FIRST SAW the ban (its first renewal or save), and is
        /// refused (Banned) after; the grace lives in the process, so a restart gives a fresh grace (never a longer ban). Every provider must follow the same script when it is restarted the same way:
        /// the in-memory one has no process to restart (<see cref="VRig.RestartProcess"/> forgets what a process would), the local-file one is killed, the SQL ones reopen.
        /// </summary>
        [Test]
        public void Verify_TheBanGrace_IsCountedFromTheFirstSighting_ARestartStartsItAfresh_OnEveryProvider()
        {
            foreach (string kind in Kinds())
            {
                var policy = FuzzSim.SmallPolicy();
                using (VRig rig = VRig.Open(kind, policy))
                {
                    var w = new VWorld(rig.Db);
                    AccountRecord a = w.Account("grace");
                    CharacterRecord c = w.Char(a, "Hero" + VWorld.Tag(1));
                    HostRef host = w.Host("s0", "city");
                    const long Lease = 300_000;
                    DbResult<LeaseGrant> g0 = rig.Db.AcquireLease(c.Id, a.Id, host, w.Clock.NowMs, Lease);
                    Assert.AreEqual(DbStatus.Ok, g0.Status, kind);
                    LeaseToken token = g0.Value.Token;
                    long version = g0.Value.Record.Version;
                    int n = 0;
                    Func<string> save = () =>
                    {
                        DbResult<long> r = rig.Db.Save(token, version, VWorld.Set("n" + (++n), "wallet", "v" + n), w.Clock.NowMs, Lease);
                        if (r.IsOk)
                            version = r.Value;
                        return r.Status.ToString();
                    };

                    Assert.AreEqual("Ok", save(), kind + ": not banned yet");
                    Assert.AreEqual(DbStatus.Ok, rig.Db.BanAccount(a.Id, 0, "evidence", w.Clock.NowMs, "op1").Status, kind);
                    Assert.AreEqual("Ok", save(), kind + ": the first save the provider answers for the banned account starts the grace");
                    w.Clock.Advance(50_000);
                    Assert.AreEqual("Ok", save(), kind + ": 50 s into the grace");
                    w.Clock.Advance(25_000);
                    Assert.AreEqual("Banned", save(), kind + ": 75 s after the first sighting the final save is over");

                    // the process restarts (kill, reopen, or the in-memory equivalent): what lives in the process is gone, the ban is not
                    rig.RestartProcess();
                    w.Db = rig.Db;
                    Assert.IsTrue(rig.Db.GetAccount(a.Id).IsBannedAt(w.Clock.NowMs), kind + ": the ban itself survives a restart");
                    Assert.AreEqual("Ok", save(), kind + ": a restart gives a fresh grace");
                    w.Clock.Advance(50_000);
                    Assert.AreEqual("Ok", save(), kind + ": 50 s into the new grace");
                    w.Clock.Advance(25_000);
                    Assert.AreEqual("Banned", save(), kind + ": and it ends 60 s after the first sighting after the restart, never later");
                }
            }
        }

        /// <summary>
        /// The lanes of the pooled provider are ONE provider: the grace of an account is counted once for the pool, not once per lane. Two characters of the SAME account on two different lanes: the second lane has not
        /// answered for the account before, yet the pool has seen the ban for 61 s, so the save is refused (an unpooled provider refuses it too; the per-lane count accepted it for another minute).
        /// </summary>
        [Test]
        public void Verify_ThePooledProvider_CountsTheBanGraceOncePerPool_NotOncePerLane()
        {
            using (VRig rig = VRig.Open(VRig.PoolSqlite, FuzzSim.SmallPolicy()))
            {
                var pool = (PooledCharacterDatabase)rig.Db;
                var w = new VWorld(rig.Db);
                AccountRecord a = w.Account("lanes");
                var chars = new List<CharacterRecord>();
                for (int i = 0; i < 64 && chars.Count < 2; i++)
                {
                    CharacterRecord c = w.Char(a, "Lane" + VWorld.Tag(i));
                    if (chars.Count == 0 || pool.LaneOf(c.Id) != pool.LaneOf(chars[0].Id))
                        chars.Add(c);
                }
                Assert.AreEqual(2, chars.Count, "two characters of one account on two lanes (3 lanes)");
                HostRef host = w.Host("s0", "city");
                const long Lease = 300_000;
                var tokens = new LeaseToken[2];
                var versions = new long[2];
                for (int i = 0; i < 2; i++)
                {
                    DbResult<LeaseGrant> g = rig.Db.AcquireLease(chars[i].Id, a.Id, host, w.Clock.NowMs, Lease);
                    Assert.AreEqual(DbStatus.Ok, g.Status);
                    tokens[i] = g.Value.Token;
                    versions[i] = g.Value.Record.Version;
                }
                Assert.AreEqual(DbStatus.Ok, rig.Db.BanAccount(a.Id, 0, "evidence", w.Clock.NowMs, "op1").Status);
                DbResult<long> first = rig.Db.Save(tokens[0], versions[0], VWorld.Set("l0", "wallet", "a"), w.Clock.NowMs, Lease);
                Assert.AreEqual(DbStatus.Ok, first.Status, "the first save on the first lane starts the pool's grace");
                w.Clock.Advance(61_000);
                DbResult<long> second = rig.Db.Save(tokens[1], versions[1], VWorld.Set("l1", "wallet", "b"), w.Clock.NowMs, Lease);
                Assert.AreEqual(DbStatus.Banned, second.Status, "another lane, the same account, the pool has seen the ban for 61 s: refused");
            }
        }

        /// <summary>
        /// The other piece of process memory behind the same family of seeds (472): the hourly sweep of EXPIRED device tokens runs when a token is issued, once an hour per provider process, so an expired token is still a row
        /// (RevokeDeviceToken says Ok for it) until the sweep runs, and a restart schedules a sweep at the next issue. Every provider must keep the same schedule when it is restarted the same way, and the lanes of the
        /// pooled one must keep ONE schedule, not one per lane.
        /// </summary>
        [Test]
        public void Verify_TheSweepOfExpiredDeviceTokens_IsOncePerProviderAnHour_ARestartSchedulesItAfresh_OnEveryProvider()
        {
            foreach (string kind in Kinds())
                using (VRig rig = VRig.Open(kind, FuzzSim.SmallPolicy()))
                {
                    var w = new VWorld(rig.Db);
                    var accounts = new List<AccountRecord>();
                    var pool = rig.Db as PooledCharacterDatabase;
                    for (int i = 0; i < 64 && accounts.Count < 2; i++)
                    {
                        AccountRecord a = w.Account("sweep" + VWorld.Tag(i));
                        if (accounts.Count == 0 || pool == null || pool.LaneOf(a.Id) != pool.LaneOf(accounts[0].Id))
                            accounts.Add(a);
                    }
                    Assert.AreEqual(2, accounts.Count, kind);
                    Func<int, string> token = n => n.ToString("x2") + new string('0', 62);
                    long hour = 3_600_000;
                    // the first token ever issued by the process runs the sweep (nothing is expired yet); this one lives 20 s
                    Assert.AreEqual(DbStatus.Ok, rig.Db.IssueDeviceToken(accounts[0].Id, token(1), w.Clock.NowMs, 20_000, "a").Status, kind);
                    w.Clock.Advance(61_000);
                    // another account, perhaps another lane, a minute later: the sweep is not due (once an hour per provider), so the expired token is still a row
                    Assert.AreEqual(DbStatus.Ok, rig.Db.IssueDeviceToken(accounts[1].Id, token(2), w.Clock.NowMs, 20_000, "b").Status, kind);
                    Assert.AreEqual(0, rig.Db.ListDeviceTokens(accounts[0].Id, w.Clock.NowMs).Count, kind + ": an expired token is not a live token");
                    Assert.AreEqual(DbStatus.Ok, rig.Db.RevokeDeviceToken(token(1)), kind + ": but it is still a row until the sweep runs: one schedule per provider, whichever lane");
                    w.Clock.Advance(61_000);
                    // a restart: what the process knew is gone, the next token that is issued runs the sweep and the expired one of the other account goes
                    rig.RestartProcess();
                    w.Db = rig.Db;
                    Assert.AreEqual(DbStatus.Ok, rig.Db.IssueDeviceToken(accounts[0].Id, token(3), w.Clock.NowMs, hour, "a").Status, kind);
                    Assert.AreEqual(DbStatus.NotFound, rig.Db.RevokeDeviceToken(token(2)), kind + ": a restart schedules a sweep at the next issue, and it removed the expired token");
                }
        }

        [TestCase(7001)]
        [TestCase(7002)]
        public void Verify_AllProviders_AgreeOnALongRun(int seed)
        {
            var coverage = new Dictionary<string, int>();
            try { RunSeed(seed, Steps * 3, coverage); }
            catch (VerifyFailure e) { Assert.Fail(e.Message); }
            TestContext.Out.WriteLine("coverage: " + string.Join(", ", coverage.OrderBy(k => k.Key).Select(k => k.Key + "=" + k.Value)));
        }
    }
}
#endif
