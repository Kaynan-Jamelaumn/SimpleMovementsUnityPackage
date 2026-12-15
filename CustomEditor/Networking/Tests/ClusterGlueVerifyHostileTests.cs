#if (UNITY_INCLUDE_TESTS || UNITY_EDITOR) && SM_CLUSTER
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using GameNet.Accounts;
using GameNet.Cluster;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>A scripted session layer for the destination/enter flows: every operation completes at once or waits in <see cref="Pending"/>.</summary>
    internal sealed class VScriptSessions : IClusterSessions
    {
        public bool Manual;
        public readonly List<Action> Pending = new List<Action>();
        public int Opens, Accepts, Closes, CloseFinals;
        public readonly List<LiveCharacter> Closed = new List<LiveCharacter>();
        public DbStatus OpenStatus = DbStatus.Ok;
        public bool HeldHere;

        private void Run(Action a)
        {
            if (Manual)
                Pending.Add(a);
            else
                a();
        }

        public void CompleteAll()
        {
            int guard = 0;
            while (Pending.Count > 0 && guard++ < 1000)
            {
                Action a = Pending[0];
                Pending.RemoveAt(0);
                a();
            }
        }

        private OpenResult Result(string characterId, string pseudonym)
        {
            if (OpenStatus != DbStatus.Ok)
                return new OpenResult { Status = OpenStatus, HeldHere = HeldHere };
            var s = new LiveCharacter { CharacterId = characterId, AccountId = pseudonym, Name = "Aria", State = SessionState.Active };
            return new OpenResult { Status = DbStatus.Ok, Session = s, Record = new CharacterRecord { Id = characterId, AccountId = pseudonym, Name = "Aria" } };
        }

        public void Open(string pseudonym, string characterId, string realm, Action<OpenResult> done)
        {
            Opens++;
            Run(() => done(Result(characterId, pseudonym)));
        }

        public void Accept(string pseudonym, string characterId, string transferId, string realm, Action<OpenResult> done)
        {
            Accepts++;
            Run(() => done(Result(characterId, pseudonym)));
        }

        public void Settle(LiveCharacter s, Action<bool, string> done) => Run(() => done(true, ""));
        public void BeginTransfer(LiveCharacter s, TransferTarget target, IDictionary<string, string> sections, Action<BeginTransferResult> done) => Run(() => done(BeginTransferResult.Ok(Ids.New(), 20_000)));
        public void AbortTransfer(LiveCharacter s, Action<TransferOutcome> done) => Run(() => done(new TransferOutcome { Status = DbStatus.Ok }));
        public void Detach(LiveCharacter s) { }

        public void Close(LiveCharacter s, IDictionary<string, string> finalSections, Action<SaveOutcome> done)
        {
            Closes++;
            if (finalSections != null)
                CloseFinals++;
            Closed.Add(s);
            Run(() => done?.Invoke(new SaveOutcome { Status = DbStatus.Ok }));
        }
    }

    internal sealed class VRunHost : IRunHost
    {
        public readonly RunBook Book;
        public VRunHost(RunBook book) { Book = book; }
        public int MaxRuns => Book.MaxRuns;
        public bool BuildRun(RunSpec spec, out string whyNot) { whyNot = ""; return true; }
        public bool CanAdmit(string runId, string pseudonym, out string whyNot) => Book.CanAdmit(runId, pseudonym, out whyNot);
        public bool Admit(string runId, string pseudonym, string characterId, long connKey, int entrance, out string whyNot) => Book.Admit(runId, pseudonym, out whyNot);
        public bool TryFindRunByMember(string pseudonym, out string runId) => Book.FindByMember(pseudonym, out runId);
        public void CloseRun(string runId, RunCloseReason why) => Book.Close(runId, why);
        public IReadOnlyList<RunSummary> Snapshot() => Book.Snapshot();
        public event Action<string, RunEndKind> RunEnded { add { } remove { } }
    }

    internal sealed class VEndpoint : IClientEndpoint
    {
        public string Host { get; set; } = "city.example.org";
        public int Port { get; set; } = 7770;
        public ClientLinkState State { get; set; } = ClientLinkState.Connected;
        public readonly List<string> Calls = new List<string>();
        public bool ThrowOnConnect, ThrowOnDisconnect, ThrowOnReset;
        public event Action<ClientLinkState> StateChanged;

        public void Raise(ClientLinkState s)
        {
            State = s;
            StateChanged?.Invoke(s);
        }

        public void Disconnect()
        {
            Calls.Add("disconnect");
            if (ThrowOnDisconnect)
                throw new InvalidOperationException("scripted disconnect failure");
            Raise(ClientLinkState.Disconnected);
        }

        public void ResetWorld()
        {
            Calls.Add("reset");
            if (ThrowOnReset)
                throw new InvalidOperationException("scripted reset failure");
        }

        public void Connect(string host, int port)
        {
            Calls.Add("connect:" + host + ":" + port.ToString(CultureInfo.InvariantCulture));
            if (ThrowOnConnect)
                throw new InvalidOperationException("scripted connect failure");
            Raise(ClientLinkState.Connecting);
        }
    }

    internal sealed class VUi : IClientTravelUi
    {
        public readonly List<string> Texts = new List<string>();
        public readonly List<string> Failures = new List<string>();
        public Action OnReturn;
        public int Hides;
        public void Show(string text, TravelStage stage) => Texts.Add(text ?? "");
        public void ShowFailure(string reason, Action onReturn) { Failures.Add(reason ?? ""); OnReturn = onReturn; }
        public void Hide() => Hides++;
    }

    internal sealed class VChannel : IRedeemChannel
    {
        public ClientPhase Phase { get; set; } = ClientPhase.Secure;
        public string Message { get; set; } = "";
        public bool Busy { get; set; }
        public readonly List<byte[]> Presented = new List<byte[]>();
        public event Action Changed;
        public bool Redeem(string transferId, byte[] secret) { Presented.Add((byte[])secret.Clone()); Busy = true; return true; }   // like AccountClient: busy until the answer
        public void Raise() => Changed?.Invoke();
    }

    /// <summary>
    /// ADVERSARIAL VERIFICATION, lenses 3 (hostile inputs and hostile events), 4 (option parsing), 5 (timing), 7 (golden table). Tests named Verify_* that FAIL are findings (see the report); Positive_* document what holds.
    /// </summary>
    public class ClusterGlueVerifyHostileTests
    {
        private static string Nul => ((char)0).ToString();
        private static string Hex64 => new string('a', 64);
        private static string CredText(string lead = "") => lead + "smnode1:city-1:city:1:k1:" + Hex64;
        private static readonly Func<string, string> NoEnv = _ => "";

        // ================================================================== (4) option parsing
        [Test]
        public void Verify_Options_NodeCredentialsText_WithLeadingWhitespace_IsRefused_NotKeptAsAPath()
        {
            foreach (string lead in new[] { " ", "\t", "  ", char.ConvertFromUtf32(0xA0) })
            {
                ClusterLaunchOptions o = ClusterLaunchOptions.Parse(new[] { "-role", "city", "-nodecred", CredText(lead) }, NoEnv);
                bool refused = o.ParseProblems.Count > 0;
                bool kept = o.NodeCredPath.IndexOf("smnode1:", StringComparison.Ordinal) >= 0;
                Assert.IsTrue(refused && !kept, "the credentials TEXT (it holds the node secret) was accepted as a file name after a leading whitespace (U+" + ((int)lead[0]).ToString("X4", CultureInfo.InvariantCulture) + "): kept in NodeCredPath=" + kept + ", problems=" + o.ParseProblems.Count + ": it would be logged or echoed by whoever prints the credentials path");
                foreach (string p in o.Validate())
                    StringAssert.DoesNotContain(Hex64, p);
            }
        }

        [Test]
        public void Verify_Options_NodeCredEnv_GivenASecretText_IsRefused()
        {
            ClusterLaunchOptions o = ClusterLaunchOptions.Parse(new[] { "-role", "city", "-nodecredenv", CredText() }, NoEnv);
            Assert.IsTrue(o.ParseProblems.Count > 0 && o.NodeCredEnv.IndexOf("smnode1:", StringComparison.Ordinal) < 0,
                "-nodecredenv names an environment variable: a value with ':' is the secret text itself, yet it was accepted and stored in NodeCredEnv (" + o.NodeCredEnv.Length + " chars)");
        }

        [Test]
        public void Verify_Options_EmptyRoleValue_IsNotSilentlyASingleProcess()
        {
            // "-role=$ROLE" with an unset variable: the operator asked for a role and must not silently get today's single-process game with its own local database
            ClusterLaunchOptions o = ClusterLaunchOptions.Parse(new[] { "-role=" }, NoEnv);
            Assert.AreEqual(NodeRole.None, o.Role);
            Assert.IsNotEmpty(o.Validate(), "-role= (empty value) was accepted without a Problem and the process would run as a single-process game");
        }

        [Test]
        public void Verify_Options_HostileInputs_NeverThrow_NeverEchoAValue()
        {
            int seed = 20261127;
            var rnd = new Random(seed);
            string[] names = { "role", "hub", "hubkey", "nodeid", "serverid", "nodecred", "nodecredenv", "maxruns", "db", "dbconn", "host", "offline", "nodesecret", "dbpassword", "token", "unknown", "", "-", "ROLE", "Hub" };
            string[] prefixes = { "-", "--", "+", "" };
            string canary = "CANARY" + seed.ToString(CultureInfo.InvariantCulture);
            string Value()
            {
                switch (rnd.Next(14))
                {
                    case 0: return canary;
                    case 1: return canary + Nul + canary;
                    case 2: return new string('x', 100_000);
                    case 3: return "[::1]:7000";
                    case 4: return "city";
                    case 5: return "dungeon";
                    case 6: return "zone";
                    case 7: return "0";
                    case 8: return "-1";
                    case 9: return "99999999999999999999";
                    case 10: return "smpub1:" + canary;
                    case 11: return "h" + ((char)0xE9) + "llo:70";
                    case 12: return "";
                    default: return " " + canary + " ";
                }
            }
            for (int iter = 0; iter < 3000; iter++)
            {
                var args = new List<string>();
                int n = rnd.Next(0, 12);
                for (int i = 0; i < n; i++)
                {
                    string name = names[rnd.Next(names.Length)];
                    string tok = prefixes[rnd.Next(prefixes.Length)] + name;
                    switch (rnd.Next(3))
                    {
                        case 0: args.Add(tok + "=" + Value()); break;
                        case 1: args.Add(tok); args.Add(Value()); break;
                        default: args.Add(tok); break;
                    }
                }
                ClusterLaunchOptions o = null;
                List<string> problems = null;
                try
                {
                    o = ClusterLaunchOptions.Parse(args, name => name == "SM_ROLE" ? canary : (rnd.Next(4) == 0 ? canary : ""));
                    problems = o.Validate();
                    string endpoint = o.HubEndpointText;
                    int runs = o.EffectiveMaxRuns;
                    GC.KeepAlive(endpoint);
                    GC.KeepAlive(runs);
                }
                catch (Exception e)
                {
                    Assert.Fail("seed " + seed + " iteration " + iter + ": Parse/Validate threw " + e.GetType().Name + " for " + args.Count + " args");
                }
                foreach (string p in problems)
                    Assert.IsFalse(p.Contains("CANARY"), "seed " + seed + " iteration " + iter + ": a Problem echoes a value typed by the caller");
            }
        }

        [Test]
        public void Positive_Options_Endpoints_IPv6_Ports_AndLengths()
        {
            string[] good = { "hub.example.org:7000", "10.0.0.5:1", "[::1]:7000", "[2001:db8::1]:65535", "a:1", "HUB-1.local:7000" };
            foreach (string g in good)
                Assert.IsTrue(ClusterLaunchOptions.TryParseEndpoint(g, out string h, out int p, out string why), g + " " + why);
            string[] bad = { "", " ", "hub", "hub:", ":7000", "hub:0", "hub:65536", "hub:-1", "hub:70000", "::1:7000", "[::1]", "[::1]7000", "[::1]:", "[::1%eth0]:7000", "[1.2.3.4]:80", "[not-ip]:80", "hub:80:80", "hub name:80", "http://hub:80", "user@hub:80", "hub/path:80", ".hub:80", "hub.:80", "-hub:80", "a..b:80", "hub:" + Nul, Nul + ":80", "hub\n:80", new string('a', 300) + ":80", "[" + new string('1', 400) + "]:80", "hub:00000000080" };
            foreach (string b in bad)
                Assert.IsFalse(ClusterLaunchOptions.TryParseEndpoint(b, out _, out _, out string why), "accepted: " + b.Replace(Nul, "<NUL>").Replace("\n", "<LF>"));
        }

        [Test]
        public void Positive_Options_RoleConfusion_ForbiddenAndSecretOptions()
        {
            // a cluster node never takes a database option or a secret from argv, and its message never echoes the value
            string[] bad = { "-host", "-offline", "-client", "-nodb", "-db", "-dbconn", "-dbtype", "-dbpath" };
            foreach (string b in bad)
            {
                ClusterLaunchOptions o = ClusterLaunchOptions.Parse(new[] { "-role", "city", b, "CANARY-VALUE" }, NoEnv);
                Assert.IsNotEmpty(o.ParseProblems, b);
                foreach (string p in o.Validate())
                    StringAssert.DoesNotContain("CANARY-VALUE", p);
            }
            foreach (string s in new[] { "-nodesecret", "-dbpassword", "-hubtoken", "-clustersecret", "-pepper" })
            {
                ClusterLaunchOptions o = ClusterLaunchOptions.Parse(new[] { "-role", "dungeon", s, "CANARY-VALUE" }, NoEnv);
                Assert.IsNotEmpty(o.ParseProblems, s);
                foreach (string p in o.Validate())
                    StringAssert.DoesNotContain("CANARY-VALUE", p);
            }
            Assert.IsNotEmpty(ClusterLaunchOptions.Parse(new[] { "-role", "zone" }, NoEnv).ParseProblems);
            Assert.IsNotEmpty(ClusterLaunchOptions.Parse(new[] { "-role", "city", "-role", "dungeon" }, NoEnv).ParseProblems);
            Assert.IsNotEmpty(ClusterLaunchOptions.Parse(new[] { "-role", "-hub" }, NoEnv).ParseProblems, "a role with no value");
            Assert.AreEqual(NodeRole.City, ClusterLaunchOptions.Parse(new[] { "-ROLE=City" }, NoEnv).Role);
        }

        // ================================================================== ClusterRuntime and InertRegistry
        [Test]
        public void Verify_ClusterRuntime_AFencedNodeIsNeverUnfenced_ByAReconfigure()
        {
            try
            {
                ClusterRuntime.ResetForTests();
                ClusterRuntime.Configure(ClusterLaunchOptions.Parse(new[] { "-role", "city" }, NoEnv));
                ClusterRuntime.MarkFenced();
                Assert.IsTrue(ClusterRuntime.Fenced);
                ClusterRuntime.Configure(ClusterLaunchOptions.Parse(new[] { "-role", "city" }, NoEnv));   // a second boot step, a scene reload, a ModeChanged raised twice
                Assert.IsTrue(ClusterRuntime.Fenced, "MarkFenced is documented as 'never undone', yet Configure resets Fenced to false: stores would resume on a node the hub fenced");
            }
            finally
            {
                ClusterRuntime.ResetForTests();
            }
        }

        [Test]
        public void Verify_InertRegistry_TwoCharactersOnOneConnection_ExitOfOneKeepsTheOtherGated()
        {
            var r = new InertRegistry();
            Assert.IsTrue(r.Enter("A", 5));
            Assert.IsTrue(r.Enter("B", 5));
            Assert.IsTrue(r.Exit("B"));
            Assert.IsTrue(r.IsInert("A"));
            Assert.IsTrue(r.IsInertConn(5), "A is still inert but its connection is no longer gated: the RPC guard would let A's client act");
        }

        [Test]
        public void Positive_InertRegistry_ConcurrentUse_IsConsistent()
        {
            var r = new InertRegistry();
            var errors = new List<string>();
            var threads = new List<Thread>();
            for (int t = 0; t < 6; t++)
            {
                int id = t;
                var th = new Thread(() =>
                {
                    try
                    {
                        for (int i = 0; i < 20_000; i++)
                        {
                            string c = "c" + id + "_" + (i % 50);
                            long k = id * 1000 + (i % 50);
                            r.Enter(c, k);
                            if (!r.IsInertConn(k) && r.IsInert(c))
                                lock (errors) errors.Add("a character is inert but its connection is not");
                            r.IsInertConn(k + 1);
                            r.Exit(c);
                        }
                    }
                    catch (Exception e)
                    {
                        lock (errors) errors.Add(e.GetType().Name);
                    }
                });
                threads.Add(th);
                th.Start();
            }
            foreach (Thread th in threads)
                th.Join();
            Assert.IsEmpty(errors);
            Assert.AreEqual(0, r.Count);
        }

        // ================================================================== RunBook
        private static DictionaryRunPresetCatalog Catalog() => new DictionaryRunPresetCatalog().Add(new RunPreset { Key = "easy", ProfileName = "P", MaxPlayers = 4, Size = 1, FloorCount = 1, Depth = 0, Difficulty = 1f });

        private static RunSpec Spec(string runId, uint expires = 60_000, params string[] members) =>
            new RunSpec(runId, "easy", members.Length == 0 ? new[] { "psA", "psB" } : members, 4, expires);

        [Test]
        public void Verify_RunBook_PrepareIsNotRefusedForCapacity_ByARunThatAlreadyExpiredUnopened()
        {
            long now = 1_000;
            var book = new RunBook(1, () => now, Catalog());
            Assert.IsTrue(book.Prepare(Spec("run:a", 1_000)).Ok);
            now += 5_000;     // run A expired unopened; nobody swept yet
            RunPrepare p = book.Prepare(Spec("run:b"));
            Assert.IsTrue(p.Ok, "the hub's allocation for run:b was refused with " + p.Refusal + " because run:a, which expired 4 s ago and can never be entered, still holds the only slot until the next Sweep (which the host calls about once a second)");
        }

        [Test]
        public void Verify_RunBook_DoesNotAliasTheCallersMemberList()
        {
            var members = new List<string> { "psA" };
            var book = new RunBook(2, () => 1_000, Catalog());
            Assert.IsTrue(book.Prepare(new RunSpec("run:a", "easy", members, 4, 60_000)).Ok);
            members.Add("psEvil");
            Assert.IsFalse(book.CanAdmit("run:a", "psEvil", out _), "a list changed after Prepare changed who may enter the run");
        }

        [Test]
        public void Positive_RunBook_AdmitRules()
        {
            long now = 1_000;
            var book = new RunBook(2, () => now, Catalog());
            Assert.IsTrue(book.Prepare(Spec("run:a")).Ok);
            Assert.IsFalse(book.Admit("run:a", "psX", out _), "not a member");
            Assert.IsFalse(book.Admit("run:zzz", "psA", out _), "not booked");
            Assert.IsFalse(book.Admit("run:a", null, out _));
            Assert.IsFalse(book.Admit(null, "psA", out _));
            Assert.IsTrue(book.Admit("run:a", "psA", out _));
            Assert.IsTrue(book.Admit("run:a", "psA", out _), "idempotent");
            Assert.IsFalse(book.Prepare(new RunSpec("run:a", "easy", new[] { "psA", "psC" }, 4, 60_000)).Ok, "same id, other members: conflict");
            Assert.IsTrue(book.Close("run:a", RunCloseReason.Completed));
            Assert.IsFalse(book.Prepare(Spec("run:a")).Ok, "an id is never reused");
            Assert.IsFalse(book.Admit("run:a", "psA", out _));
            Assert.IsFalse(book.Prepare(new RunSpec("run:b", "nope", new[] { "psA" }, 4, 60_000)).Ok, "unknown preset");
            Assert.IsFalse(book.Prepare(new RunSpec("run:c", "easy", new[] { "psA" }, 5, 60_000)).Ok, "more players than the preset holds");
        }

        private sealed class RunModel
        {
            public HashSet<string> Members;
            public int Max;
            public long Deadline;
            public bool Entered;
            public readonly HashSet<string> Present = new HashSet<string>();
        }

        /// <summary>An independent model of the run table (intended semantics, with the host's discipline of sweeping before it prepares): 30000 random operations must give the same answers.</summary>
        [Test]
        public void Positive_RunBook_ModelBased_ThirtyThousandOperations()
        {
            int seed = 424242;
            var rnd = new Random(seed);
            long now = 10_000;
            const int maxRuns = 3;
            var book = new RunBook(maxRuns, () => now, Catalog());
            var live = new Dictionary<string, RunModel>();
            var closed = new HashSet<string>();
            string[] runIds = Enumerable.Range(0, 30).Select(i => "run:m" + i).ToArray();
            string[] pseuds = Enumerable.Range(0, 8).Select(i => "ps" + i).ToArray();
            void ModelSweep()
            {
                foreach (string id in live.Keys.ToArray())
                    if (!live[id].Entered && now >= live[id].Deadline)
                    {
                        live.Remove(id);
                        closed.Add(id);
                    }
            }
            for (int op = 0; op < 30_000; op++)
            {
                string ctx = "seed " + seed + " op " + op + ": ";
                string id = runIds[rnd.Next(runIds.Length)];
                string ps = pseuds[rnd.Next(pseuds.Length)];
                switch (rnd.Next(9))
                {
                    case 0:
                    case 1:
                    {
                        book.Sweep();
                        ModelSweep();
                        var members = pseuds.OrderBy(_ => rnd.Next()).Take(1 + rnd.Next(4)).ToArray();
                        int max = Math.Min(members.Length + rnd.Next(3), 4);
                        bool unknownPreset = rnd.Next(10) == 0;
                        uint expires = rnd.Next(2) == 0 ? 1_000u : 60_000u;
                        var spec = new RunSpec(id, unknownPreset ? "nope" : "easy", members, max, expires);
                        RunPrepare got = book.Prepare(spec);
                        bool expectOk;
                        if (unknownPreset && !live.ContainsKey(id) && !closed.Contains(id))
                            expectOk = false;
                        else if (live.TryGetValue(id, out RunModel m))
                            expectOk = !unknownPreset && m.Members.SetEquals(members) && m.Max == max;
                        else if (closed.Contains(id))
                            expectOk = false;
                        else if (live.Count >= maxRuns)
                            expectOk = false;
                        else
                        {
                            expectOk = true;
                            live[id] = new RunModel { Members = new HashSet<string>(members), Max = max, Deadline = now + expires };
                        }
                        Assert.AreEqual(expectOk, got.Ok, ctx + "Prepare " + id + " -> " + got.Refusal);
                        break;
                    }
                    case 2:
                    case 3:
                    {
                        bool expected = false;
                        if (live.TryGetValue(id, out RunModel m) && !(!m.Entered && now >= m.Deadline) && m.Members.Contains(ps) && (m.Present.Contains(ps) || m.Present.Count < m.Max))
                        {
                            expected = true;
                        }
                        bool canAdmit = book.CanAdmit(id, ps, out _);
                        Assert.AreEqual(expected, canAdmit, ctx + "CanAdmit");
                        bool admitted = book.Admit(id, ps, out _);
                        Assert.AreEqual(expected, admitted, ctx + "Admit");
                        if (expected)
                        {
                            live[id].Present.Add(ps);
                            live[id].Entered = true;
                        }
                        else if (live.TryGetValue(id, out RunModel dead) && !dead.Entered && now >= dead.Deadline)
                        {
                            live.Remove(id);
                            closed.Add(id);
                        }
                        break;
                    }
                    case 4:
                    {
                        int left = book.Leave(id, ps);
                        if (live.TryGetValue(id, out RunModel m))
                        {
                            m.Present.Remove(ps);
                            Assert.AreEqual(m.Present.Count, left, ctx + "Leave");
                        }
                        else
                            Assert.AreEqual(-1, left, ctx + "Leave unknown");
                        break;
                    }
                    case 5:
                    {
                        bool wasLive = live.Remove(id);
                        if (wasLive)
                            closed.Add(id);
                        Assert.AreEqual(wasLive, book.Close(id, RunCloseReason.Completed), ctx + "Close");
                        break;
                    }
                    case 6:
                        now += new[] { 100L, 500L, 1_000L, 5_000L, 70_000L }[rnd.Next(5)];
                        break;
                    case 7:
                    {
                        ModelSweep();
                        IReadOnlyList<RunSummary> snap = book.Snapshot();
                        Assert.AreEqual(live.Count, snap.Count, ctx + "Snapshot count");
                        foreach (RunSummary r in snap)
                        {
                            Assert.IsTrue(live.TryGetValue(r.RunId, out RunModel m), ctx + "snapshot lists a run the model does not have: " + r.RunId);
                            Assert.AreEqual(m.Present.Count, r.Players, ctx + "players of " + r.RunId);
                            Assert.AreEqual(m.Entered ? RunState.Active : RunState.Open, r.State, ctx + "state of " + r.RunId);
                        }
                        break;
                    }
                    default:
                    {
                        ModelSweep();
                        var holders = live.Where(kv => kv.Value.Members.Contains(ps)).Select(kv => kv.Key).ToList();
                        bool found = book.FindByMember(ps, out string runId);
                        Assert.AreEqual(holders.Count == 1, found, ctx + "FindByMember " + ps + " holders " + holders.Count);
                        if (found)
                            Assert.AreEqual(holders[0], runId, ctx + "FindByMember");
                        break;
                    }
                }
                Assert.LessOrEqual(book.Count, maxRuns, ctx + "capacity");
            }
        }

        // ================================================================== router
        [Test]
        public void Positive_Router_HostileRealmStrings_NeverThrow_AndNeverSendALocalTravelToARoleThatCannotHostIt()
        {
            int seed = 7777;
            var rnd = new Random(seed);
            var hosted = new HashSet<string> { "run:a", "run:b" };
            string[] pool =
            {
                "city", "world", "dungeon", "dungeon:", "dungeon:run:a", "dungeon:run:b", "dungeon:run:zzz", "dungeon:run:", "DUNGEON:run:a", " city", "city ", "", null, "dungeon:" + Nul, "dungeon:run:a" + Nul,
                new string('d', 200), "dungeon:" + new string('r', 100), "dungeon:run:a:b", "dungeon:-x", "dungeon:run:" + ((char)0xE9), "world:city", "zone", "dungeon:dungeon:run:a",
            };
            NodeRole[] roles = { NodeRole.None, NodeRole.City, NodeRole.Dungeon, NodeRole.Zone, (NodeRole)0xFF };
            foreach (NodeRole role in roles)
            {
                var router = new ClusterRealmRouter(role, id => hosted.Contains(id));
                for (int i = 0; i < 20_000; i++)
                {
                    string from = rnd.Next(3) == 0 ? Rand(rnd) : pool[rnd.Next(pool.Length)];
                    string to = rnd.Next(3) == 0 ? Rand(rnd) : pool[rnd.Next(pool.Length)];
                    string run = rnd.Next(3) == 0 ? "" : (rnd.Next(2) == 0 ? "run:a" : pool[rnd.Next(pool.Length)] ?? "");
                    TravelDecision d = null;
                    try { d = router.Decide(new TravelIntent(from, to, run, rnd.Next(5) == 0)); }
                    catch (Exception e) { Assert.Fail("seed " + seed + ": Decide threw " + e.GetType().Name); }
                    string ctx = "seed " + seed + " role " + role + " from=" + (from ?? "null").Replace(Nul, "<NUL>") + " to=" + (to ?? "null").Replace(Nul, "<NUL>") + " run=" + run.Replace(Nul, "<NUL>") + " => " + d;
                    // the run id may come apart from the realm ("dungeon" + RunId): the realm that is served is then dungeon:RUN
                    string effectiveTo = to == "dungeon" && RealmRoute.IsRunId(run) ? "dungeon:" + run : to;
                    if (d.Kind == TravelKind.Local && role != NodeRole.None)
                    {
                        Assert.IsTrue(router.IsLocalRealm(effectiveTo), "Local for a realm this role cannot host: " + ctx);
                        if (role == NodeRole.Dungeon)
                            Assert.IsTrue(RealmRoute.TryParseRunId(effectiveTo, out string rid) && hosted.Contains(rid), ctx);
                    }
                    if (role == NodeRole.Zone || role == (NodeRole)0xFF)
                        Assert.AreEqual(TravelKind.Refuse, d.Kind, ctx);
                    if (d.Kind == TravelKind.Remote)
                    {
                        Assert.IsTrue(role == NodeRole.City || role == NodeRole.Dungeon, ctx);
                        Assert.AreEqual(role == NodeRole.City ? NodeRole.Dungeon : NodeRole.City, d.DestRole, ctx);
                        Assert.IsTrue(d.RunId.Length == 0 || RealmRoute.IsRunId(d.RunId), ctx);
                    }
                }
            }
        }

        private static string Rand(Random rnd)
        {
            var sb = new StringBuilder();
            int n = rnd.Next(0, 24);
            string alphabet = "abcdefgh:-_.0129 " + ((char)0) + ((char)0xE9);
            for (int i = 0; i < n; i++)
                sb.Append(alphabet[rnd.Next(alphabet.Length)]);
            return sb.ToString();
        }

        [Test]
        public void Verify_Router_SingleProcess_BareDungeonWord_IsLocalForDecideButNotForIsLocalRealm()
        {
            var router = new ClusterRealmRouter(NodeRole.None);
            TravelDecision d = router.Decide(new TravelIntent("city", "dungeon"));
            Assert.AreEqual(TravelKind.Local, d.Kind);
            Assert.IsTrue(router.IsLocalRealm("dungeon"), "the documented property ('Decide never answers Local for a realm IsLocalRealm says this role cannot host') is violated for the bare word in a single process");
        }

        // ================================================================== hint
        [Test]
        public void Positive_TravelHint_Fuzz_NeverThrows_AndRoundTrips_UnderOtherCultures()
        {
            CultureInfo saved = CultureInfo.CurrentCulture;
            try
            {
                foreach (string cult in new[] { "de-DE", "ar-SA", "th-TH", "fa-IR", "tr-TR" })
                {
                    CultureInfo.CurrentCulture = new CultureInfo(cult);
                    var rnd = new Random(cult.GetHashCode());
                    string[] pieces = { "h1", "0", "-0", "1.5", "1,5", "1e5", "1E-5", "+3", "--3", "NaN", "Infinity", "-Infinity", "1000001", "999999.9", "-1", "1000000000", "1000000001", "left", "completed", "failed", "empty", "other", "", " ", "|", ((char)0x661).ToString(), "1e39", "0.0000000001", "123456789012345678", "0x10" };
                    for (int i = 0; i < 20_000; i++)
                    {
                        var sb = new StringBuilder();
                        int n = rnd.Next(1, 9);
                        for (int j = 0; j < n; j++)
                        {
                            if (j > 0) sb.Append('|');
                            sb.Append(pieces[rnd.Next(pieces.Length)]);
                        }
                        string text = sb.ToString();
                        bool ok;
                        TravelHint h;
                        try { ok = TravelHint.TryParse(text, out h); }
                        catch (Exception e) { Assert.Fail(cult + ": TryParse threw " + e.GetType().Name + " for '" + text + "'"); return; }
                        if (!ok)
                            continue;
                        Assert.IsTrue(h.IsValid(), text);
                        TravelHint back;
                        Assert.IsTrue(TravelHint.TryParse(h.ToText(), out back), h.ToText());
                        Assert.AreEqual(BitConverter.SingleToInt32Bits(h.X), BitConverter.SingleToInt32Bits(back.X), text);
                        Assert.AreEqual(h.Cycle, back.Cycle, text);
                        Assert.AreEqual(h.How, back.How, text);
                    }
                }
            }
            finally
            {
                CultureInfo.CurrentCulture = saved;
            }
        }

        // ================================================================== lifecycle: the glue's table and the node's table are two sources of truth
        [Test]
        public void Verify_NodeLifecycle_AgreesWithNodeExitPolicy_ForEveryShutdownReason()
        {
            var diffs = new List<string>();
            foreach (ShutdownReason reason in Enum.GetValues(typeof(ShutdownReason)))
            {
                ShutdownPlan a = NodeLifecycle.For(reason, linkUp: true);
                NodeExitPlan b = NodeExitPolicy.For(NodeExitPolicy.TriggerFor(reason));
                void Cmp(string field, object x, object y)
                {
                    if (!Equals(x, y))
                        diffs.Add(reason + "." + field + ": NodeLifecycle=" + x + " NodeExitPolicy=" + y);
                }
                Cmp("Exit", a.Exit, b.Exit);
                if (a.Exit && b.Exit)
                    Cmp("ExitCode", a.ExitCode, b.ExitCode);
                Cmp("Kick", a.Kick, b.KickPlayers);
                Cmp("Store", a.Store, b.StoreAndRelease);
                Cmp("AcceptNew", a.AcceptNew, b.AcceptNewPlayers);
                Cmp("Watchdog", a.Watchdog, b.Watchdog);
                Cmp("Reconnect", a.Reconnect, b.Reconnect);
            }
            Assert.IsEmpty(diffs, "two tables decide what the node does on a hub Shutdown and they disagree: " + string.Join("; ", diffs));
        }

        [Test]
        public void Positive_NodeLifecycle_SafetyProperties_ForEveryReasonAndLinkState()
        {
            for (int r = 0; r < 256; r++)
                foreach (bool up in new[] { true, false })
                    foreach (bool drains in new[] { true, false })
                    {
                        var reason = (ShutdownReason)r;
                        ShutdownPlan p = NodeLifecycle.For(reason, up, drains);
                        string ctx = reason + " up=" + up + " drains=" + drains + " " + p;
                        if (!up)
                            Assert.IsFalse(p.Store, "nothing can be stored over a dead link: " + ctx);
                        if (p.Store)
                            Assert.IsTrue(reason == ShutdownReason.Drain || (reason == ShutdownReason.Maintenance && drains), ctx);
                        if (reason == ShutdownReason.Fenced || reason == ShutdownReason.Revoked)
                        {
                            Assert.IsFalse(p.Store, ctx);
                            Assert.IsTrue(p.Kick && p.Exit && p.Watchdog && !p.Reconnect && p.ExitCode == ClusterExitCodes.Fenced, ctx);
                        }
                        if (reason == ShutdownReason.HubStopping)
                            Assert.IsFalse(p.Exit, ctx);
                        Assert.AreEqual(p.Exit, p.ExitCode >= 0, ctx);
                        if (!Enum.IsDefined(typeof(ShutdownReason), reason))
                            Assert.IsFalse(p.Store || p.Exit || p.Kick, "an unknown reason from a newer hub only stops taking players: " + ctx);
                    }
        }

        [Test]
        public void Positive_ExitCodes_AgreeWithTheNodeExitPolicy_ForEveryConnectOutcome()
        {
            foreach (ConnectOutcome o in Enum.GetValues(typeof(ConnectOutcome)))
                foreach (HandshakeShutdownReason s in Enum.GetValues(typeof(HandshakeShutdownReason)))
                {
                    int viaGlue = ClusterExitCodes.ForConnectOutcome(o, s);
                    NodeExitPlan plan = NodeExitPolicy.For(NodeExitPolicy.TriggerFor(o, s, consecutiveRefusals: 1, refusalLimit: 1));
                    int viaPolicy = plan.Exit ? plan.ExitCode : -1;
                    Assert.AreEqual(viaPolicy, viaGlue, o + "/" + s);
                }
        }

        // ================================================================== (7) golden table vs the real NetLogin source, line for line
        private static string FindNetLogin([CallerFilePath] string here = "")
        {
            string dir = Path.GetDirectoryName(here);
            for (int i = 0; i < 6 && dir != null; i++)
            {
                string candidate = Path.Combine(dir, "Networking", "Runtime", "Persistence", "NetLogin.cs");
                if (File.Exists(candidate))
                    return candidate;
                dir = Path.GetDirectoryName(dir);
            }
            return null;
        }

        [Test]
        public void Verify_EnterTexts_MatchNetLoginHandleEnter_StatusByStatus()
        {
            string path = FindNetLogin();
            if (path == null)
                Assert.Inconclusive("NetLogin.cs is not next to the tests");
            string[] lines = File.ReadAllLines(path);
            int start = Array.FindIndex(lines, l => l.Contains("string why = r.Status == DbStatus.Held"));
            Assert.GreaterOrEqual(start, 0, "the status table of NetLogin.HandleEnter was not found: the source changed shape and this test must be updated");
            var map = new Dictionary<DbStatus, string>();
            string fallback = null;
            for (int i = start; i < lines.Length && i < start + 8; i++)
            {
                string line = lines[i];
                Match text = Regex.Match(line, "\"((?:[^\"\\\\]|\\\\.)*)\"");
                if (!text.Success)
                    continue;
                MatchCollection statuses = Regex.Matches(line, @"DbStatus\.(\w+)");
                if (statuses.Count == 0)
                    fallback = text.Groups[1].Value;
                else
                    foreach (Match st in statuses)
                        map[(DbStatus)Enum.Parse(typeof(DbStatus), st.Groups[1].Value)] = text.Groups[1].Value;
                if (line.TrimEnd().EndsWith(";", StringComparison.Ordinal))
                    break;
            }
            Assert.IsNotNull(fallback, "the default text of the table");
            Assert.AreEqual(6, map.Count, "NetLogin maps exactly Held, InTransit, NotFound, Banned, Throttled and Unavailable: " + string.Join(",", map.Keys));
            foreach (DbStatus s in Enum.GetValues(typeof(DbStatus)))
            {
                string expected = map.TryGetValue(s, out string t) ? t : fallback;
                Assert.AreEqual(expected, EnterFlow.TextFor(s, false), "DbStatus." + s + " differs from NetLogin.HandleEnter");
                Assert.AreEqual(expected, EnterFlow.TextFor(s, true), "DbStatus." + s + " (held here) differs from NetLogin.HandleEnter");
            }
            // the other refusals of HandleEnter
            string src = File.ReadAllText(path);
            foreach (string literal in new[] { EnterTexts.NotNow, EnterTexts.NoSuchCharacter, EnterTexts.Full })
                StringAssert.Contains("gateway.ReportEnter(st.Key, false, \"" + literal + "\")", src);
        }

        [Test]
        public void Verify_ReportEnterText_IsMappedToAWireReason_SomewhereOutsideTheGlue()
        {
            // EnterTexts.ReasonFor documents that "the remote gateway turns the node's ReportEnter(false, text) into a reason code". RemoteAccountGateway.ReportEnter(connKey, ok, message) drops the message and always sends Failed.
            string glue = FindGlueFolder();
            if (glue == null)
                Assert.Inconclusive("the Glue folder is not next to the tests");
            string cluster = Path.GetDirectoryName(glue);
            var users = new List<string>();
            foreach (string f in Directory.GetFiles(cluster, "*.cs", SearchOption.AllDirectories))
            {
                if (f.StartsWith(glue, StringComparison.Ordinal))
                    continue;
                if (File.ReadAllText(f).Contains("ReasonFor("))
                    users.Add(Path.GetFileName(f));
            }
            Assert.IsNotEmpty(users, "nobody outside the glue calls EnterTexts.ReasonFor: every refusal text the glue chooses (full, held, banned, moving...) reaches the player as the generic 'could not enter' (RemoteAccountGateway.cs ReportEnter(bool,string))");
        }

        private static string FindGlueFolder([CallerFilePath] string here = "")
        {
            string dir = Path.GetDirectoryName(here);
            for (int i = 0; i < 6 && dir != null; i++)
            {
                string candidate = Path.Combine(dir, "Networking", "Core", "Cluster", "Glue");
                if (Directory.Exists(candidate))
                    return candidate;
                dir = Path.GetDirectoryName(dir);
            }
            return null;
        }

        // ================================================================== RedeemFlow and EnterFlow: hostile events
        private sealed class DestRig
        {
            public readonly VScriptSessions Sessions = new VScriptSessions();
            public readonly VHost Host = new VHost { Role = NodeRole.City };
            public readonly VGateway Gateway = new VGateway();
            public readonly RedeemFlow Flow;
            public readonly VRunHost Runs;

            public DestRig(NodeRole role = NodeRole.City, RunBook book = null)
            {
                Host.Role = role;
                Runs = book != null ? new VRunHost(book) : null;
                Flow = new RedeemFlow(Sessions, Host, Gateway, Runs);
            }
        }

        private static RedeemArrival Arrive(long conn, string pseudonym = "ps-1", string characterId = null, string transferId = null, string runId = "") =>
            new RedeemArrival { ConnKey = conn, Pseudonym = pseudonym, CharacterId = characterId ?? Ids.New(), TransferId = transferId ?? Ids.New(), RunId = runId };

        [Test]
        public void Verify_Redeem_ReplayedForAnotherConnectionKey_DoesNotBindASecondPlayer()
        {
            var rig = new DestRig();
            string ch = Ids.New(), tid = Ids.New();
            rig.Host.Connected.Add(9);
            rig.Host.Connected.Add(10);
            rig.Flow.OnRedeemed(Arrive(9, characterId: ch, transferId: tid));
            rig.Flow.OnRedeemed(Arrive(10, characterId: ch, transferId: tid));      // the same ticket again, another connection
            Assert.AreEqual(1, rig.Host.Spawns.Count, "the same character and the same transfer id were accepted and spawned twice (" + rig.Sessions.Accepts + " accepts): two players for one session, two writers");
        }

        [Test]
        public void Verify_Redeem_ForAConnectionThatIsAlreadyGone_IsNotAcceptedNorSpawned()
        {
            var rig = new DestRig();                      // the host does not know connection 9 any more (the client left while the hub's event was in flight)
            rig.Flow.OnRedeemed(Arrive(9));
            Assert.AreEqual(0, rig.Sessions.Accepts, "the flow took the character from the hub (AcceptTransfer) for a connection nobody can play on");
            Assert.AreEqual(0, rig.Host.Spawns.Count);
        }

        [Test]
        public void Verify_Redeem_ConnectionGoneWhileTheSpawnIsPending_ReleasesTheSessionAtOnce()
        {
            var rig = new DestRig();
            rig.Host.AutoSpawn = false;
            rig.Host.Connected.Add(9);
            rig.Flow.OnRedeemed(Arrive(9));
            Assert.AreEqual(1, rig.Host.Spawns.Count, "precondition: the spawn is pending (a client that has not loaded its scene)");
            rig.Host.Connected.Remove(9);
            rig.Flow.OnConnectionGone(9);
            Assert.AreEqual(1, rig.Sessions.Closes, "the accepted session stays leased and renewed until a spawn callback that may never come answers (the host's ISpawnSink is not guaranteed to fire for a vanished client)");
        }

        [Test]
        public void Verify_Enter_ConnectionGoneWhileTheSpawnIsPending_ReleasesTheSessionAtOnce()
        {
            var sessions = new VScriptSessions();
            var host = new VHost { AutoSpawn = false };
            var flow = new EnterFlow(sessions, host, new VGateway());
            host.Connected.Add(9);
            flow.OnEnterWorld(9, "ps-1", Ids.New());
            Assert.AreEqual(1, host.Spawns.Count);
            host.Connected.Remove(9);
            flow.OnConnectionGone(9);
            Assert.AreEqual(1, sessions.Closes, "the opened session stays leased until the spawn sink answers; the flow's own doc says 'a connection that vanishes mid-flow releases whatever was opened'");
        }

        [Test]
        public void Verify_Enter_EnterLeaveEnter_OnOneConnection_ServesTheSecondEnter()
        {
            // NetLogin.HandleLeave returns the account session to the character list; the SAME connection then enters again (HandleEnter needs Stage.LoggedIn only). The hub's events are EnterWorld, LeaveWorld, EnterWorld.
            var sessions = new VScriptSessions();
            var host = new VHost();
            var gateway = new VGateway();
            var flow = new EnterFlow(sessions, host, gateway);
            host.Connected.Add(9);
            string ch = Ids.New();
            GatewayEvent Enter() => new GatewayEvent { Kind = GatewayEventKind.EnterWorld, ConnKey = 9, AccountId = "ps-1", CharacterId = ch };
            flow.OnGatewayEvent(Enter());
            Assert.AreEqual(1, gateway.Reports.Count(r => r.Ok), "the first enter works");
            host.Despawn(ch, DespawnReason.Left);                                                               // the player left the world; the connection stays
            flow.OnGatewayEvent(new GatewayEvent { Kind = GatewayEventKind.LeaveWorld, ConnKey = 9, AccountId = "ps-1", CharacterId = ch });
            flow.OnGatewayEvent(Enter());
            Assert.AreEqual(2, sessions.Opens, "the second enter on a live connection was dropped as a duplicate (Duplicates=" + flow.Duplicates + ") although a LeaveWorld came between: the client waits for an EnterResult that never comes");
            Assert.AreEqual(2, gateway.Reports.Count(r => r.Ok));
        }

        [Test]
        public void Verify_Redeem_EventAfterTheConnectionWasReportedGone_LeavesNoEntryBehind()
        {
            var rig = new DestRig();
            rig.Flow.OnConnectionGone(9);
            rig.Flow.OnRedeemed(Arrive(9));
            Assert.AreEqual(0, rig.Flow.Count, "the flow keeps an entry for a connection that has already ended: nothing will ever call OnConnectionGone(9) again, so it is never removed");
        }

        [Test]
        public void Verify_Enter_ConcurrentEnters_DoNotExceedMaxPlayers()
        {
            var sessions = new VScriptSessions { Manual = true };
            var host = new VHost { MaxPlayers = 2 };
            var flow = new EnterFlow(sessions, host, new VGateway());
            for (int i = 0; i < 6; i++)
            {
                host.Connected.Add(100 + i);
                flow.OnEnterWorld(100 + i, "ps-" + i, Ids.New());
            }
            sessions.CompleteAll();
            Assert.LessOrEqual(host.Players.Count, host.MaxPlayers, "six simultaneous enters on a node with room for two all passed the capacity check (it is made before the asynchronous open, against players that exist only after the spawn)");
        }

        [Test]
        public void Positive_Redeem_RunMembership_AndMalformedIds_NeverReachTheSessionLayer()
        {
            long now = 1_000;
            var book = new RunBook(2, () => now, Catalog());
            Assert.IsTrue(book.Prepare(Spec("run:r1", 60_000, "psA")).Ok);
            Assert.IsTrue(book.Prepare(Spec("run:r2", 60_000, "psB")).Ok);
            var rig = new DestRig(NodeRole.Dungeon, book);
            rig.Host.Connected.Add(1);
            rig.Host.Connected.Add(2);
            rig.Host.Connected.Add(3);
            rig.Host.Connected.Add(4);
            rig.Flow.OnRedeemed(Arrive(1, "psA", runId: "run:r2"));     // a member of r1 asking for r2
            rig.Flow.OnRedeemed(Arrive(2, "psA", runId: "run:nope"));    // a run that was never booked
            rig.Flow.OnRedeemed(Arrive(3, "psX", runId: "run:r1"));      // a stranger
            rig.Flow.OnRedeemed(Arrive(4, "psC", runId: ""));            // no run id and no run lists it
            Assert.AreEqual(0, rig.Sessions.Accepts, "every one of these must be refused before the character is taken");
            Assert.AreEqual(4, rig.Gateway.Reports.Count(r => !r.Ok));
            var city = new DestRig(NodeRole.City);
            city.Host.Connected.Add(5);
            city.Flow.OnRedeemed(Arrive(5, runId: "run:r1"));
            Assert.AreEqual(0, city.Sessions.Accepts, "a run id sent to a city node");
            foreach (string bad in new[] { "", Nul, new string('p', 65), "ps\n1", "p s" })
            {
                var r = new DestRig();
                r.Host.Connected.Add(6);
                r.Flow.OnRedeemed(Arrive(6, bad));
                Assert.AreEqual(0, r.Sessions.Accepts, "pseudonym '" + bad.Replace(Nul, "<NUL>") + "'");
            }
            foreach (string badId in new[] { "", "xyz", Nul, new string('a', 33), "../../etc/passwd" })
            {
                var r = new DestRig();
                r.Host.Connected.Add(7);
                r.Flow.OnRedeemed(Arrive(7, characterId: badId));
                r.Flow.OnRedeemed(Arrive(8, transferId: badId));
                Assert.AreEqual(0, r.Sessions.Accepts, "id '" + badId.Replace(Nul, "<NUL>") + "'");
            }
        }

        // ================================================================== client flow
        private static RedirectMessage Msg(string host = "dungeon.example.org", int port = 7771, byte fill = 0xA5, string text = "")
        {
            var m = new RedirectMessage { Host = host, Port = (ushort)port, TransferId = Ids.New(), Message = text };
            for (int i = 0; i < m.Secret.Length; i++)
                m.Secret[i] = fill;
            return m;
        }

        [Test]
        public void Verify_Client_EndpointThatThrows_DoesNotLeaveTheSecretAlive()
        {
            foreach (string which in new[] { "disconnect", "connect", "reset" })
            {
                var ep = new VEndpoint { ThrowOnDisconnect = which == "disconnect", ThrowOnConnect = which == "connect", ThrowOnReset = which == "reset" };
                var ui = new VUi();
                long now = 1_000;
                var flow = new ClientRedirectFlow(ep, ui, () => now);
                bool threw = false;
                try { flow.OnRedirect(Msg(), true); }
                catch (Exception) { threw = true; /* the exception escapes to whoever raised the event */ }
                bool stuck = flow.IsActive && flow.HasSecret && ui.Failures.Count == 0;
                Assert.IsFalse(stuck,
                    "an endpoint that throws in " + which + " (escaped OnRedirect: " + threw + ") left the flow active, holding the redirect secret and showing no failure until the connect timeout (" + flow + ")");
            }
        }

        [Test]
        public void Positive_Client_ConfiguredPolicy_RefusesAttackerHostsAndPorts()
        {
            var policy = new RedirectPolicy { AllowedHosts = { "dungeon.example.org" }, AllowedHostSuffixes = { ".example.org" } };
            string[] attackers = { "evil.example.com", "dungeon.example.org.evil.com", "evil.com/.example.org", "a@dungeon.example.org", "127.0.0.1", "::1", "[::ffff:127.0.0.1]", "10.0.0.1", "169.254.169.254", "localhost", "8.8.8.8", "dungeon.example.org:80", "" };
            foreach (string h in attackers)
                Assert.IsFalse(policy.IsAllowed(h, 7771, "city.example.org"), h);
            Assert.IsFalse(policy.IsAllowed("dungeon.example.org", 80, "city.example.org"), "a privileged port");
            Assert.IsTrue(policy.IsAllowed("dungeon.example.org", 7771, "city.example.org"));
            var ep = new VEndpoint();
            var ui = new VUi();
            var flow = new ClientRedirectFlow(ep, ui, () => 1_000, new ClientRedirectOptions { Policy = policy });
            Assert.IsTrue(flow.OnRedirect(Msg("evil.example.com", 7771), true));
            Assert.IsTrue(flow.IsFailed);
            Assert.IsFalse(flow.HasSecret);
            CollectionAssert.DoesNotContain(ep.Calls, "connect:evil.example.com:7771");
        }

        [Test]
        public void Positive_Client_TheSecret_IsInNoStringAndZeroedAfterUse_OnTheHappyAndTheFailurePath()
        {
            byte fill = 0xA5;
            string hex = new string('a', 0) + string.Concat(Enumerable.Repeat("a5", 16));
            string b64 = Convert.ToBase64String(Enumerable.Repeat(fill, 16).ToArray());
            foreach (bool succeed in new[] { true, false })
            {
                var ep = new VEndpoint();
                var ui = new VUi();
                var logs = new List<string>();
                long now = 1_000;
                var flow = new ClientRedirectFlow(ep, ui, () => now) { Log = logs.Add };
                var msg = Msg(fill: fill, text: "Heading to the dungeon");
                byte[] original = msg.Secret;
                Assert.IsTrue(flow.OnRedirect(msg, true));
                Assert.IsTrue(original.All(b => b == 0), "the message's own array is cleared once copied");
                Assert.IsTrue(flow.HasSecret);
                var ch = new VChannel();
                ep.Raise(ClientLinkState.Connected);
                flow.OnChannelReady(ch);
                Assert.AreEqual(1, ch.Presented.Count, "redeemed once the channel is secure");
                Assert.IsFalse(flow.HasSecret, "zeroed as soon as it was presented");
                ch.Busy = false;                                    // the answer came
                ch.Phase = succeed ? ClientPhase.InWorld : ClientPhase.LoggedIn;
                ch.Message = "The next server could not take your character.";
                ch.Raise();
                var all = new List<string>(ui.Texts);
                all.AddRange(ui.Failures);
                all.AddRange(logs);
                all.Add(flow.ToString());
                all.Add(flow.FailureReason);
                foreach (string s in all)
                {
                    StringAssert.DoesNotContain(hex, s.ToLowerInvariant());
                    StringAssert.DoesNotContain(b64, s);
                }
                Assert.AreEqual(succeed, !flow.IsFailed);
            }
        }

        [Test]
        public void Positive_Client_Timeouts_RunOnTheInjectedMonotonicClock_AndABackwardsJumpNeverFiresEarly()
        {
            var ep = new VEndpoint();
            var ui = new VUi();
            long now = 1_000_000;
            var flow = new ClientRedirectFlow(ep, ui, () => now);
            Assert.IsTrue(flow.OnRedirect(Msg(), true));
            now -= 500_000;          // a clock that went BACKWARDS (it must not, but a faulty source must not make the flow fail early or throw)
            Assert.DoesNotThrow(() => flow.Tick());
            Assert.IsTrue(flow.IsActive);
            now += 500_000 + 24_999;
            flow.Tick();
            Assert.IsTrue(flow.IsActive, "just before the connect timeout");
            now += 2;
            flow.Tick();
            Assert.IsFalse(flow.IsActive);
            Assert.IsTrue(flow.IsFailed);
            Assert.IsFalse(flow.HasSecret, "zeroed on failure");
        }
    }
}
#endif
