#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>A database whose calls take a little while (seeded), like a real one.</summary>
    public sealed class VerifySlowDatabase : DelegatingDatabase
    {
        private readonly object sync = new object();
        private readonly Random rnd;
        private readonly int maxMs;

        public VerifySlowDatabase(ICharacterDatabase inner, int seed, int maxMs) : base(inner)
        {
            rnd = new Random(seed);
            this.maxMs = maxMs;
        }

        private void Nap()
        {
            int ms;
            lock (sync)
                ms = rnd.Next(0, maxMs + 1);
            if (ms > 0)
                Thread.Sleep(ms);
        }

        public override DbResult<long> Save(LeaseToken token, long expectedVersion, SaveSet set, long nowMs, long ttlMs) { Nap(); return base.Save(token, expectedVersion, set, nowMs, ttlMs); }
        public override DbResult<List<long>> SaveMany(IReadOnlyList<SaveItem> items, long nowMs, long ttlMs) { Nap(); return base.SaveMany(items, nowMs, ttlMs); }
        public override DbStatus Release(LeaseToken token, long expectedVersion, SaveSet finalSet, long nowMs) { Nap(); return base.Release(token, expectedVersion, finalSet, nowMs); }
        public override DbResult<LeaseGrant> AcquireLease(string characterId, string accountId, HostRef host, long nowMs, long ttlMs) { Nap(); return base.AcquireLease(characterId, accountId, host, nowMs, ttlMs); }
    }

    /// <summary>
    /// Real threads against the session layer on a pool: trades, drops, pickups, saves, log-outs and log-ins at once over a slow, sometimes failing database. The game's memory is guarded the way a main thread
    /// guards it (per-character locks taken in a fixed order); everything else is the library's. Nothing may deadlock, and at the end the items in the records plus the ground are exactly the items there were.
    /// </summary>
    [TestFixture]
    public class VerifySessionStressTests
    {
        private const int Characters = 8;
        private const int Start = 50;

        private sealed class Game
        {
            public readonly int[] Mem = new int[Characters];
            public readonly object[] Lock = new object[Characters];
            public readonly LiveCharacter[] Live = new LiveCharacter[Characters];
            public readonly string[] Id = new string[Characters];
            public long Ground;
            public string Account;
            public Game() { for (int i = 0; i < Characters; i++) Lock[i] = new object(); }
        }

        private static IDictionary<string, string> Capture(Game g, int c) => new Dictionary<string, string> { { "inv", g.Mem[c].ToString(CultureInfo.InvariantCulture) } };

        private static void LockAll(Game g, int[] cs, Action body)
        {
            int[] order = cs.Distinct().OrderBy(x => x).ToArray();
            LockRec(g, order, 0, body);
        }

        private static void LockRec(Game g, int[] order, int i, Action body)
        {
            if (i == order.Length) { body(); return; }
            lock (g.Lock[order[i]])
                LockRec(g, order, i + 1, body);
        }

        [TestCase(VRig.Memory, 1, 0)]
        [TestCase(VRig.Memory, 2, 3)]
        [TestCase(VRig.Memory, 3, 6)]
        [TestCase(VRig.Sqlite, 4, 3)]
        [TestCase(VRig.File, 5, 3)]
        [TestCase(VRig.PoolSqlite, 6, 3)]
        [TestCase(VRig.Postgres, 7, 3)]
        [TestCase(VRig.PoolPostgres, 8, 6)]
        public void Verify_ManyThreadsTradingDroppingPickingUpSavingAndLoggingOut_NeverDeadlock_AndNeverDuplicateOrLoseAnItem(string kind, int seed, int faultPercent)
        {
            using (VRig rig = VRig.Open(kind))
            using (var pool = new PooledSessionExecutor(3, 3))
            {
                var rnd0 = new Random(seed);
                var slow = new VerifySlowDatabase(rig.Db, seed, 6);
                var flakyRnd = new Random(seed * 7919);
                var flaky = new FlakyDatabase(slow)
                {
                    Decide = op =>
                    {
                        if (faultPercent == 0 || op == "RegisterHost" || op == "GetCharacter" || op == "GetCharacterHeader")
                            return FlakyDatabase.Fault.None;
                        int r;
                        lock (flakyRnd) r = flakyRnd.Next(100);
                        return r < faultPercent ? FlakyDatabase.Fault.Before : (r < faultPercent * 2 ? FlakyDatabase.Fault.After : FlakyDatabase.Fault.None);
                    },
                };
                var options = new PersistenceOptions { LeaseTtlMs = 45_000, RenewIntervalMs = 15_000, RetryIntervalMs = 20, BackoffMaxMs = 200, MaxCloseConflicts = 100, ValueMoveDeadlineMs = 1_500, GroupAcquireMs = 1_500, BarrierWaitMs = 1_500 };
                var sm = new SessionManager(flaky, "stress", null, options, null, pool);
                var g = new Game();
                AccountRecord acct = rig.Db.CreateAccount("stress", "hash", UnixTime.NowMs()).Value;
                g.Account = acct.Id;
                for (int c = 0; c < Characters; c++)
                {
                    CharacterRecord rec = rig.Db.CreateCharacter(acct.Id, "Stress" + (char)('a' + c), new Dictionary<string, string> { { "inv", Start.ToString() }, { "card", "x" } }, 0, UnixTime.NowMs()).Value;
                    g.Id[c] = rec.Id;
                    OpenResult o = null;
                    for (int tries = 0; tries < 50 && (o == null || !o.IsOk); tries++)
                    {
                        o = sm.Open(acct.Id, rec.Id, "city");
                        if (!o.IsOk) Thread.Sleep(5);
                    }
                    Assert.IsTrue(o.IsOk, "the character opened: " + o.Status);
                    g.Live[c] = o.Session;
                    g.Mem[c] = Start;
                }

                var stop = new ManualResetEventSlim(false);
                var pumper = new Thread(() => { while (!stop.IsSet) { try { sm.Pump(); } catch (Exception) { } Thread.Sleep(2); } }) { IsBackground = true, Name = "stress-pump" };
                pumper.Start();
                long deadline = Environment.TickCount64 + 6_000;
                int workers = 6;
                var threads = new List<Thread>();
                var errors = new List<string>();
                long ops = 0;
                for (int t = 0; t < workers; t++)
                {
                    int tid = t;
                    var th = new Thread(() =>
                    {
                        var rnd = new Random(seed * 1000 + tid);
                        try
                        {
                            while (Environment.TickCount64 < deadline)
                            {
                                Interlocked.Increment(ref ops);
                                int pick = rnd.Next(100);
                                int a = rnd.Next(Characters), b = rnd.Next(Characters);
                                if (pick < 30) Trade(sm, g, a, b, rnd);
                                else if (pick < 45) Drop(sm, g, a);
                                else if (pick < 60) Pickup(sm, g, a);
                                else if (pick < 80) SaveIt(sm, g, a);
                                else Relog(sm, g, a);
                            }
                        }
                        catch (Exception e)
                        {
                            lock (errors) errors.Add("worker " + tid + ": " + e.GetType().Name + ": " + e.Message + "\n" + e.StackTrace);
                        }
                    }) { IsBackground = true, Name = "stress-worker-" + t };
                    threads.Add(th);
                    th.Start();
                }
                bool finished = true;
                foreach (Thread th in threads)
                    if (!th.Join(60_000))
                        finished = false;
                Assert.IsTrue(finished, "DEADLOCK (or a call that never returns): a worker thread did not finish within 60 s after the stress period (seed " + seed + ", provider " + kind + ", " + Interlocked.Read(ref ops) + " operations)");
                Assert.AreEqual(0, errors.Count, string.Join("\n", errors.Take(3)));

                // quiesce: the database works again, every unknown outcome is settled, every session is closed with what the game holds
                flaky.Decide = null;
                SpinWait.SpinUntil(() => { sm.Pump(); return false; }, 300);
                for (int round = 0; round < 40; round++)
                {
                    sm.Pump();
                    bool anyEscrow = false;
                    foreach (LiveCharacter s in sm.Sessions())
                        if (s.State == SessionState.Closing || s.HasUnsettledTrade || (s.State == SessionState.Active && ValueMoveGuard.Check(sm, s) != null))
                            anyEscrow = true;
                    if (!anyEscrow) break;
                    Thread.Sleep(25);
                }
                stop.Set();
                pumper.Join(5_000);
                for (int c = 0; c < Characters; c++)
                {
                    LiveCharacter s = g.Live[c];
                    if (s != null && s.State == SessionState.Lost)
                        Assert.Fail("a session was LOST during the stress (" + s.LostReason + "): nobody else touched the characters");
                }
                int failedToClose = sm.CloseAll(s => { int c = Array.IndexOf(g.Live, s); return c >= 0 ? Capture(g, c) : null; }, 20_000);
                Assert.AreEqual(0, failedToClose, "every session could be stored and released at the end");
                long inRecords = 0;
                for (int c = 0; c < Characters; c++)
                {
                    CharacterRecord r = rig.Db.GetCharacter(g.Id[c]);
                    inRecords += int.Parse(r.Section("inv"), CultureInfo.InvariantCulture);
                }
                long memory = g.Mem.Sum(x => (long)x);
                Assert.AreEqual((long)Characters * Start, inRecords + Interlocked.Read(ref g.Ground),
                    "CONSERVATION: the records hold " + inRecords + ", the ground holds " + g.Ground + ", the game's memory holds " + memory + " (started with " + Characters * Start + "); seed " + seed + " provider " + kind + " faults " + faultPercent + "%");
                Assert.AreEqual(inRecords, memory, "what is stored is what the game holds");
            }
        }

        private static void Trade(SessionManager sm, Game g, int a, int b, Random rnd)
        {
            if (a == b) return;
            LockAll(g, new[] { a, b }, () =>
            {
                LiveCharacter sa = g.Live[a], sb = g.Live[b];
                if (sa == null || sb == null) return;
                if (ValueMoveGuard.Check(sm, sa, sb) != null) return;
                int k = g.Mem[a] > 0 ? rnd.Next(1, Math.Min(5, g.Mem[a]) + 1) : 0;
                if (k == 0) return;
                g.Mem[a] -= k;
                g.Mem[b] += k;
                var parts = new List<SessionManager.Part>
                {
                    new SessionManager.Part { Session = sa, Sections = Capture(g, a) },
                    new SessionManager.Part { Session = sb, Sections = Capture(g, b) },
                };
                ValueMove.Run(sm, parts, k, release: () => { }, revert: () => LockAll(g, new[] { a, b }, () => { g.Mem[a] += k; g.Mem[b] -= k; }));
            });
        }

        private static void Drop(SessionManager sm, Game g, int a)
        {
            LockAll(g, new[] { a }, () =>
            {
                LiveCharacter s = g.Live[a];
                if (s == null || g.Mem[a] <= 0 || ValueMoveGuard.Check(sm, s) != null) return;
                g.Mem[a]--;
                ValueMove.Run(sm, new List<SessionManager.Part> { new SessionManager.Part { Session = s, Sections = Capture(g, a) } }, 1,
                    release: () => Interlocked.Increment(ref g.Ground),
                    revert: () => LockAll(g, new[] { a }, () => g.Mem[a]++));
            });
        }

        private static void Pickup(SessionManager sm, Game g, int a)
        {
            LockAll(g, new[] { a }, () =>
            {
                LiveCharacter s = g.Live[a];
                if (s == null || ValueMoveGuard.Check(sm, s) != null) return;
                // reserve the world item first, add it to the inventory, commit; the reservation is consumed on success and given back on failure
                long before;
                do { before = Interlocked.Read(ref g.Ground); if (before <= 0) return; } while (Interlocked.CompareExchange(ref g.Ground, before - 1, before) != before);
                g.Mem[a]++;
                ValueMove.Run(sm, new List<SessionManager.Part> { new SessionManager.Part { Session = s, Sections = Capture(g, a) } }, 1,
                    release: () => { },
                    revert: () => { LockAll(g, new[] { a }, () => g.Mem[a]--); Interlocked.Increment(ref g.Ground); });
            });
        }

        private static void SaveIt(SessionManager sm, Game g, int a)
        {
            LockAll(g, new[] { a }, () =>
            {
                LiveCharacter s = g.Live[a];
                if (s == null) return;
                sm.Save(s, Capture(g, a));
            });
        }

        private static void Relog(SessionManager sm, Game g, int a)
        {
            LockAll(g, new[] { a }, () =>
            {
                LiveCharacter s = g.Live[a];
                if (s == null) return;
                if (ValueMoveGuard.Check(sm, s) != null) return;   // not settled: the player cannot leave this very moment in a real game either
                sm.Close(s, Capture(g, a));
                long until = Environment.TickCount64 + 8_000;
                while (s.State != SessionState.Closed && s.State != SessionState.Lost && Environment.TickCount64 < until)
                    Thread.Sleep(2);
                if (s.State != SessionState.Closed)
                {
                    // not closed in time: the session stays as it is (still holds the character); the game keeps playing it
                    return;
                }
                g.Live[a] = null;
                OpenResult o = null;
                for (int tries = 0; tries < 200 && (o == null || !o.IsOk); tries++)
                {
                    o = sm.Open(g.Account, g.Id[a], "city");
                    if (!o.IsOk) Thread.Sleep(5);
                }
                if (o == null || !o.IsOk)
                    return;
                g.Live[a] = o.Session;
                g.Mem[a] = int.Parse(o.Record.Section("inv"), CultureInfo.InvariantCulture);
            });
        }
    }
}
#endif
