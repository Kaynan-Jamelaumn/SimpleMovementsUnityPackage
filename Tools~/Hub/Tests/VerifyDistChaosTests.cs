using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using GameNet.Cluster;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Hub.Tests
{
    /// <summary>The commits every instance of the chaos database saw (a hub restart makes a new instance over the same data: the log is shared).</summary>
    public sealed class VerifyDistChaosLog
    {
        public sealed class Commit
        {
            public string Op;
            public string Character;
            public long Expected;
            public long NewVersion;
            public string Nonce;
            public long Epoch;
            public string Server;
            public long Generation;
        }

        public readonly ConcurrentQueue<Commit> Commits = new ConcurrentQueue<Commit>();
        public long Faults;
        public long Delays;
        public long Unknowns;
    }

    /// <summary>
    /// The hub's database in the chaos tests: seeded delays and seeded failures BEFORE the call is executed (a database that is unreachable, never one that is unsure), and a log of every write that committed, with the identity the hub put in the token
    /// (what the oracles of the invariants read).
    /// </summary>
    public sealed class VerifyDistChaosDatabase : TestDatabase
    {
        private readonly VerifyDistChaosLog log;
        private readonly object gate = new object();
        private readonly Random rng;
        public volatile int FailPercent;
        public volatile int DelayMaxMs;
        /// <summary>Percent of mutating calls that LAND and then throw DbUnavailableException{OutcomeUnknown=true}: exactly what the pool does to a statement that was still running when its deadline passed.</summary>
        public volatile int UnknownPercent;

        public VerifyDistChaosDatabase(IHubDatabase inner, VerifyDistChaosLog log, int seed) : base(inner)
        {
            this.log = log;
            rng = new Random(seed);
        }

        private void Disturb(string method)
        {
            int fail, delay;
            lock (gate)
            {
                fail = rng.Next(100) < FailPercent ? 1 : 0;
                delay = DelayMaxMs > 0 ? rng.Next(DelayMaxMs + 1) : 0;
            }
            if (delay > 0)
            {
                Interlocked.Increment(ref log.Delays);
                Thread.Sleep(delay);
            }
            if (fail != 0)
            {
                Interlocked.Increment(ref log.Faults);
                throw new DbUnavailableException("chaos: the database is unreachable (" + method + ")", null, false);
            }
        }

        public override DbResult<LeaseGrant> AcquireLease(string characterId, string accountId, HostRef host, long nowMs, long ttlMs) { Disturb("AcquireLease"); return base.AcquireLease(characterId, accountId, host, nowMs, ttlMs); }
        public override DbStatus RenewLease(LeaseToken token, long nowMs, long ttlMs) { Disturb("RenewLease"); return base.RenewLease(token, nowMs, ttlMs); }
        public override CharacterRecord GetCharacterHeader(string characterId) { Disturb("GetCharacterHeader"); return base.GetCharacterHeader(characterId); }

        private void MaybeUnknown(string method)
        {
            int p = UnknownPercent;
            bool hit;
            lock (gate)
                hit = p > 0 && rng.Next(100) < p;
            if (hit)
            {
                Interlocked.Increment(ref log.Unknowns);
                throw new DbUnavailableException("chaos: the call was still running when its deadline passed (" + method + ")", null, true);
            }
        }

        public override DbResult<long> Save(LeaseToken token, long expectedVersion, SaveSet set, long nowMs, long ttlMs)
        {
            Disturb("Save");
            DbResult<long> r = base.Save(token, expectedVersion, set, nowMs, ttlMs);
            if (r.IsOk)
            {
                log.Commits.Enqueue(new VerifyDistChaosLog.Commit { Op = "Save", Character = token.CharacterId, Expected = expectedVersion, NewVersion = r.Value, Nonce = set.Nonce, Epoch = token.Epoch, Server = token.Host.ServerId, Generation = token.Host.Generation });
                MaybeUnknown("Save");
            }
            return r;
        }

        public override DbStatus Release(LeaseToken token, long expectedVersion, SaveSet finalSet, long nowMs)
        {
            Disturb("Release");
            DbStatus r = base.Release(token, expectedVersion, finalSet, nowMs);
            if (r == DbStatus.Ok && finalSet != null && !finalSet.IsEmpty)
                log.Commits.Enqueue(new VerifyDistChaosLog.Commit { Op = "Release", Character = token.CharacterId, Expected = expectedVersion, NewVersion = expectedVersion + 1, Nonce = finalSet.Nonce, Epoch = token.Epoch, Server = token.Host.ServerId, Generation = token.Host.Generation });
            if (r == DbStatus.Ok)
                MaybeUnknown("Release");
            return r;
        }
    }

    // ====================================================================================================================================================
    // THE RANDOMISED FAULT-INJECTION TEST: real NodeAgents, real SessionManagers, the real hub core, a real provider; seeded (and printed): link kills at any moment, hub restarts (with the database reopened from disk),
    // database delays and failures. The oracles are the invariants of DESIGN2 section 8.
    // ====================================================================================================================================================
    [TestFixture]
    public class VerifyDistChaosTests
    {
        private static int EnvInt(string name, int fallback)
        {
            string v = Environment.GetEnvironmentVariable(name);
            return int.TryParse(v, out int n) && n > 0 ? n : fallback;
        }

        private sealed class Player
        {
            public int Index;
            public NodeAgent Agent;
            public SessionManager Sm;
            public string AccountId;
            public string CharacterId;
            public long InitialVersion;
            public LiveCharacter Session;
            public string Last = "";
            public long Saved;
        }

        private static long callerKeys = 100;

        /// <summary>The account front's part of an enter, tolerant of a hub that is restarting: false when it did not work this time.</summary>
        private static bool TryGrant(HubRig rig, Player p)
        {
            try
            {
                long key = Interlocked.Increment(ref callerKeys);
                p.Agent.Gateway.OpenClient(key, "10.1.2.3", false);
                if (!p.Agent.Gateway.TryGetWireKey(key, out long wire))
                    return false;
                if (!Wait.Until(() =>
                {
                    NodeSession s = rig.Core.Registry.GetSession(p.Agent.NodeId);
                    return s != null && s.GateOpen && s.Clients.IsOpen(wire);
                }, 3000, 5))
                    return false;
                NodeSession session = rig.Core.Registry.GetSession(p.Agent.NodeId);
                if (session == null)
                    return false;
                return rig.Core.Grants.Issue(session, wire, p.AccountId, p.CharacterId, 30_000).Issued;
            }
            catch (Exception)
            {
                return false;
            }
        }

        [TestCase(RigDb.LocalFile, 4711)]
        [TestCase(RigDb.Sqlite, 4712)]
        [TestCase(RigDb.Postgres, 4713)]
        public void Verify_Chaos_RealNodesRealSessionsRealHub_NothingLost_NothingTwice_NoSessionLost_NoAlarm(RigDb kind, int defaultSeed)
        {
            int seed = EnvInt("SM_VERIFY_SEED", defaultSeed);
            int seconds = EnvInt("SM_VERIFY_SECONDS", 10);
            // SM_VERIFY_NOLOGOUT=1 takes the logouts (Release) out of the mix: it isolates the other invariants from the Release-reconcile defect (see Verify_AReleaseThatLandedBeforeTheHubDied_...)
            double logoutRate = Environment.GetEnvironmentVariable("SM_VERIFY_NOLOGOUT") == "1" ? 0.0 : 0.04;
            // SM_VERIFY_UNKNOWN=<percent>: that percent of Saves and Releases land and then fail with an UNKNOWN outcome (a slow database that the pool gave up on): the hub must not turn that into a definite failure
            // (default 2: a slow database is a normal event in production; SM_VERIFY_UNKNOWN=0 turns it off)
            int unknownPercent = int.TryParse(Environment.GetEnvironmentVariable("SM_VERIFY_UNKNOWN"), out int unk) && unk >= 0 ? unk : 2;
            string tag = "[chaos seed " + seed + ", " + kind + "]";
            Console.Error.WriteLine("VERIFY CHAOS seed=" + seed + " db=" + kind + " seconds=" + seconds);
            TestContext.Out.WriteLine("VERIFY CHAOS seed=" + seed + " db=" + kind + " seconds=" + seconds);
            var log = new VerifyDistChaosLog();
            VerifyDistChaosDatabase chaosDb = null;
            var chaosSeed = seed;
            using (HubRig rig = HubRig.Start(new HubRigOptions { Db = kind, WrapDb = raw => chaosDb = new VerifyDistChaosDatabase(raw, log, chaosSeed) { UnknownPercent = unknownPercent } }))
            {
                var nodeMetrics = new List<CapturingMetrics> { new CapturingMetrics(), new CapturingMetrics() };
                var agents = new List<NodeAgent> { VerifyDistNode.Start(rig, "city-1", NodeRole.City, 1, o => o.Metrics = nodeMetrics[0]), VerifyDistNode.Start(rig, "city-2", NodeRole.City, 2, o => o.Metrics = nodeMetrics[1]) };
                var managers = new List<SessionManager>();
                var pumpStop = new CancellationTokenSource();
                var pumps = new List<Thread>();
                var players = new List<Player>();
                var problems = new ConcurrentQueue<string>();
                try
                {
                    for (int a = 0; a < agents.Count; a++)
                    {
                        NodeAgent agent = agents[a];
                        SessionManager sm = SessionManager.Adopt(agent.Database, agent.Identity, null, agent.CreatePersistenceOptions());
                        managers.Add(sm);
                        for (int k = 0; k < 4; k++)
                        {
                            AccountRecord acct = rig.NewAccount();
                            CharacterRecord ch = rig.NewCharacter(acct);
                            players.Add(new Player { Index = players.Count, Agent = agent, Sm = sm, AccountId = acct.Id, CharacterId = ch.Id, InitialVersion = ch.Version });
                        }
                        var pump = new Thread(() =>
                        {
                            while (!pumpStop.IsCancellationRequested)
                            {
                                try
                                {
                                    agent.Pump();
                                    sm.Pump();
                                }
                                catch (Exception e)
                                {
                                    problems.Enqueue("pump: " + e);
                                }
                                Thread.Sleep(20);
                            }
                        }) { IsBackground = true, Name = "verify-pump-" + a };
                        pumps.Add(pump);
                        pump.Start();
                    }

                    // everybody opens his character (the account front's grant, then the real session layer)
                    foreach (Player p in players)
                    {
                        long end = Environment.TickCount64 + 20_000;
                        while (p.Session == null && Environment.TickCount64 < end)
                        {
                            if (TryGrant(rig, p))
                            {
                                OpenResult open = p.Sm.Open("pseudonym-" + p.Index, p.CharacterId, "city");
                                if (open.IsOk)
                                    p.Session = open.Session;
                            }
                        }
                        Assert.IsNotNull(p.Session, tag + " player " + p.Index + " could not open its character");
                    }

                    var stop = new CancellationTokenSource();
                    var chaos = new Thread(() =>
                    {
                        var rng = new Random(seed ^ 0x5a5a5a);
                        int restarts = 0;
                        while (!stop.IsCancellationRequested)
                        {
                            Thread.Sleep(40 + rng.Next(160));
                            try
                            {
                                double x = rng.NextDouble();
                                if (x < 0.50)
                                {
                                    foreach (ILink l in rig.Core.Server.SnapshotLinks())
                                        l.Close(LinkCloseReason.Application);
                                }
                                else if (x < 0.62)
                                {
                                    List<ILink> links = rig.Core.Server.SnapshotLinks().ToList();
                                    if (links.Count > 0)
                                        links[rng.Next(links.Count)].Close(LinkCloseReason.Application);
                                }
                                else if (x < 0.68)
                                {
                                    restarts++;
                                    rig.RestartHub(kind != RigDb.Postgres);
                                }
                                else if (x < 0.85)
                                {
                                    chaosDb.FailPercent = 25;
                                    Thread.Sleep(150);
                                    chaosDb.FailPercent = 0;
                                }
                                else
                                {
                                    chaosDb.DelayMaxMs = 100;
                                    Thread.Sleep(200);
                                    chaosDb.DelayMaxMs = 0;
                                }
                            }
                            catch (Exception e)
                            {
                                problems.Enqueue("chaos thread: " + e.GetType().Name + " " + e.Message);
                            }
                        }
                        TestContext.Out.WriteLine("VERIFY CHAOS " + tag + ": " + restarts + " hub restarts");
                    }) { IsBackground = true, Name = "verify-chaos" };

                    var workers = new List<Thread>();
                    foreach (Player p0 in players)
                    {
                        Player p = p0;
                        var t = new Thread(() =>
                        {
                            var rng = new Random(seed * 31 + p.Index);
                            try
                            {
                                while (!stop.IsCancellationRequested)
                                {
                                    if (p.Session == null)
                                    {
                                        if (TryGrant(rig, p))
                                        {
                                            OpenResult open = p.Sm.Open("pseudonym-" + p.Index, p.CharacterId, "city");
                                            if (open.IsOk)
                                                p.Session = open.Session;
                                            else if (open.Status != DbStatus.Unavailable && open.Status != DbStatus.Held && open.Status != DbStatus.Throttled && open.Status != DbStatus.NotFound && open.Status != DbStatus.Denied)
                                                problems.Enqueue("player " + p.Index + " open: " + open.Status + " " + open.Message);
                                        }
                                        else
                                            Thread.Sleep(10);
                                        continue;
                                    }
                                    if (p.Session.IsLost)
                                    {
                                        problems.Enqueue("player " + p.Index + " (" + p.Agent.NodeId + ") LOST its session: " + p.Session.LostReason);
                                        return;
                                    }
                                    if (rng.NextDouble() < logoutRate)
                                    {
                                        // a logout and a new login
                                        SaveOutcome close = null;
                                        long end = Environment.TickCount64 + 40_000;
                                        while (Environment.TickCount64 < end)
                                        {
                                            close = p.Sm.Close(p.Session, new Dictionary<string, string> { { "card", p.Last } });
                                            if (close.IsOk || p.Session.IsLost)
                                                break;
                                            Thread.Sleep(30);
                                        }
                                        if (p.Session.IsLost)
                                        {
                                            problems.Enqueue("player " + p.Index + " (" + p.Agent.NodeId + ") LOST its session while closing: " + p.Session.LostReason);
                                            return;
                                        }
                                        if (close == null || !close.IsOk)
                                        {
                                            problems.Enqueue("player " + p.Index + " could not log out in 40 s: " + (close == null ? "-" : close.Status + " " + close.Message));
                                            return;
                                        }
                                        p.Session = null;
                                        continue;
                                    }
                                    string text = "p" + p.Index + "-" + p.Saved;
                                    p.Last = text;
                                    SaveOutcome o = p.Sm.Save(p.Session, new Dictionary<string, string> { { "card", text } }, true);
                                    p.Saved++;
                                    Thread.Sleep(rng.Next(0, 12));
                                }
                            }
                            catch (Exception e)
                            {
                                problems.Enqueue("player " + p.Index + " worker: " + e);
                            }
                        }) { IsBackground = true, Name = "verify-player-" + p.Index };
                        workers.Add(t);
                    }

                    chaos.Start();
                    foreach (Thread t in workers)
                        t.Start();
                    Thread.Sleep(seconds * 1000);
                    stop.Cancel();
                    foreach (Thread t in workers)
                        Assert.IsTrue(t.Join(TimeSpan.FromMinutes(2)), tag + " a player worker is stuck");
                    chaos.Join(20_000);

                    // quiet world: everybody must be able to log out with the last capture
                    Assert.IsTrue(Wait.Until(() => agents.All(a => a.State == NodeState.Live), 40_000), tag + " the nodes did not come back");
                    chaosDb.FailPercent = 0;
                    chaosDb.DelayMaxMs = 0;
                    chaosDb.UnknownPercent = 0;
                    foreach (Player p in players)
                    {
                        if (p.Session == null)
                            continue;
                        SaveOutcome close = null;
                        long end = Environment.TickCount64 + 60_000;
                        while (Environment.TickCount64 < end)
                        {
                            close = p.Sm.Close(p.Session, new Dictionary<string, string> { { "card", p.Last } });
                            if (close.IsOk || p.Session.IsLost)
                                break;
                            Thread.Sleep(50);
                        }
                        if (p.Session.IsLost)
                            problems.Enqueue("player " + p.Index + " was LOST at the end: " + p.Session.LostReason);
                        else if (close == null || !close.IsOk)
                            problems.Enqueue("player " + p.Index + " could not be closed at the end: " + (close == null ? "-" : close.Status + " " + close.Message));
                    }

                    // ---- the oracles
                    string reconciles = string.Join("; ", nodeMetrics.Select((m, i) => agents[i].NodeId + ": " + string.Join(", ", m.Names().Where(n => n.StartsWith("sm_node_reconcile_total", StringComparison.Ordinal) || n.StartsWith("sm_node_resolve_total", StringComparison.Ordinal)).Select(n => n + "=" + m.Counter_(n)))));
                    TestContext.Out.WriteLine("VERIFY CHAOS " + tag + " node reconcile/resolve counters: " + reconciles);
                    Assert.IsEmpty(problems, tag + "\n" + string.Join("\n", problems.Take(12)) + "\nnode counters: " + reconciles);
                    foreach (SessionManager sm in managers)
                        Assert.AreEqual(0, sm.Stats.Alarms, tag + " a two-writer alarm was raised");
                    string hubLog = rig.Log.All();
                    foreach (string bad in new[] { "worker_fault", "op_fault", "system_fault", "seam_fault", "protocol_violation", "report_twice", "report_identity" })
                        Assert.IsFalse(hubLog.Contains(bad), tag + " the hub logged " + bad + ":\n" + string.Join("\n", rig.Log.Lines.Where(l => l.Contains(bad)).Take(5)));
                    foreach (NodeAgent agent in agents)
                    {
                        Assert.AreEqual(0, agent.Rpc.Violations, tag + " the hub broke the request protocol as seen by " + agent.NodeId);
                        Assert.AreEqual(0, agent.Hub.MalformedMessages, tag + " " + agent.NodeId + " read malformed messages");
                    }
                    var commits = log.Commits.ToList();
                    foreach (Player p in players)
                    {
                        CharacterRecord row = rig.RawDb.GetCharacter(p.CharacterId);
                        Assert.IsNull(row.Lease, tag + " lease of player " + p.Index + " (" + p.Agent.NodeId + ")");
                        Assert.AreEqual(p.Last, row.Section("card") ?? "", tag + " the last capture of player " + p.Index + " is what the database holds (INV-2)");
                        List<VerifyDistChaosLog.Commit> mine = commits.Where(c => c.Character == p.CharacterId).OrderBy(c => c.NewVersion).ToList();
                        long expected = p.InitialVersion;
                        foreach (VerifyDistChaosLog.Commit c in mine)
                        {
                            expected++;
                            Assert.AreEqual(expected, c.NewVersion, tag + " (INV-4) the committed versions of player " + p.Index + " are not " + p.InitialVersion + "+1, +2, ...: " + string.Join(",", mine.Select(m => m.NewVersion)));
                            Assert.AreEqual(c.Expected + 1, c.NewVersion, tag + " a commit that is not exactly one version");
                        }
                        Assert.AreEqual(expected, row.Version, tag + " (INV-2/INV-4) the database holds version " + row.Version + " but the commits explain " + expected);
                        Assert.AreEqual(mine.Count, mine.Select(m => m.Nonce).Distinct().Count(), tag + " a nonce was applied twice");
                    }
                    string summary = "VERIFY CHAOS " + tag + ": " + players.Sum(p => p.Saved) + " saves attempted, " + commits.Count + " commits, " + log.Faults + " injected failures, " + log.Delays + " delays, " + agents.Sum(a => a.Hub.LinksEstablished) + " links, " + log.Unknowns + " calls that landed and then reported an unknown outcome (4-core shared container, .NET 8 JIT)";
                    Console.Error.WriteLine(summary);
                    TestContext.Out.WriteLine(summary);
                }
                finally
                {
                    pumpStop.Cancel();
                    foreach (Thread t in pumps)
                        t.Join(3000);
                    foreach (NodeAgent a in agents)
                        a.Dispose();
                }
            }
        }
    }
}
