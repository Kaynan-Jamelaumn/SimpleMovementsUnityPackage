#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// The serial executor per LiveCharacter (DESIGN2 3.6, review finding DS-11): every mutation and every database call for a character runs in its cell, saves are a coalescing slot, barriers queue behind them,
    /// trades take cells in a canonical order with a deadline, events are raised only on the pumping thread.
    /// </summary>
    public class SessionExecutorTests
    {
        private SessionRig rig;

        [SetUp]
        public void SetUp() => rig = new SessionRig();

        [TearDown]
        public void TearDown() => rig.Dispose();

        private static Stopwatch Watch() => Stopwatch.StartNew();

        /// <summary>Waits (polling, with a deadline) for a condition; the message is printed when it never holds.</summary>
        private static void Eventually(Func<bool> condition, string message, int timeoutMs = 20_000)
        {
            Assert.IsTrue(SpinWait.SpinUntil(condition, timeoutMs), message);
        }

        // ---------------------------------------------------------------- the pool itself
        [Test]
        public void ThePool_UsesDedicatedNamedBackgroundThreads_NeverTheThreadPool()
        {
            using (var pool = new PooledSessionExecutor(3, 2))
            {
                var seen = new ConcurrentBag<(string name, bool background, bool pooled)>();
                int expected = 40;
                var done = new CountdownEvent(expected);
                for (int i = 0; i < expected; i++)
                {
                    Action work = () => { seen.Add((Thread.CurrentThread.Name, Thread.CurrentThread.IsBackground, Thread.CurrentThread.IsThreadPoolThread)); done.Signal(); };
                    if (i % 2 == 0) pool.Schedule(work); else pool.ScheduleBlocking(work);
                }
                Assert.IsTrue(done.Wait(10_000));
                Assert.AreEqual(expected, seen.Count);
                foreach (var t in seen)
                {
                    StringAssert.StartsWith("sm-session", t.name);
                    Assert.IsTrue(t.background, "a worker never keeps the process alive");
                    Assert.IsFalse(t.pooled, "and is not a .NET ThreadPool thread");
                }
                Assert.AreEqual(3, pool.ThreadCount);
            }
        }

        [Test]
        public void ThePool_StopsOnDispose_AndIgnoresWorkAfterwards()
        {
            var pool = new PooledSessionExecutor(2, 1);
            int ran = 0;
            pool.Schedule(() => Interlocked.Increment(ref ran));
            Eventually(() => Volatile.Read(ref ran) == 1, "the work ran");
            pool.Dispose();
            pool.Schedule(() => Interlocked.Increment(ref ran));
            Thread.Sleep(30);
            Assert.AreEqual(1, ran, "nothing runs after the pool was disposed");
            Assert.Throws<ArgumentOutOfRangeException>(() => new PooledSessionExecutor(0, 1));
        }

        [Test]
        public void AJobThatThrows_LosesItsSession_RaisesAnAlarm_AndTheWorkerSurvives()
        {
            using (var pool = new PooledSessionExecutor(1, 1))
            {
                var boom = new ThrowingDatabase(rig.Inner);
                var server = new SessionManager(boom, "srv", rig.Clock, rig.Options, null, pool);
                CharacterRecord a = rig.NewChar("Aria"), b = rig.NewChar("Bryn");
                LiveCharacter sa = server.Open(rig.Account.Id, a.Id, RealmIds.City).Session;
                LiveCharacter sb = server.Open(rig.Account.Id, b.Id, RealmIds.City).Session;
                var alarms = new List<string>();
                server.Alarm += (s, t) => alarms.Add(t);
                boom.Throw = true;
                server.Save(sa, SessionRig.Inv(11));
                Eventually(() => sa.State == SessionState.Lost, "a bug in a job makes the session unusable: it is lost (never half-updated)");
                boom.Throw = false;
                server.Pump();
                Assert.AreEqual(1, alarms.Count);
                Assert.AreEqual(1, server.Stats.Faults);
                server.Save(sb, SessionRig.Inv(12));
                Assert.IsTrue(server.Flush(sb, 10_000).IsOk, "the single worker thread survived and serves the others");
                Assert.AreEqual(12, rig.Stored(b));
            }
        }

        private sealed class ThrowingDatabase : DelegatingDatabase
        {
            public volatile bool Throw;

            public ThrowingDatabase(ICharacterDatabase inner) : base(inner) { }

            public override DbResult<long> Save(LeaseToken token, long expectedVersion, SaveSet set, long nowMs, long ttlMs)
            {
                if (Throw)
                    throw new InvalidOperationException("a bug");
                return base.Save(token, expectedVersion, set, nowMs, ttlMs);
            }
        }

        [Test]
        public void Inline_AnExceptionOfTheDatabase_PropagatesToTheCaller_AsInStage1()
        {
            var boom = new ThrowingDatabase(rig.Inner);
            var server = new SessionManager(boom, "srv", rig.Clock, rig.Options);
            LiveCharacter s = server.Open(rig.Account.Id, rig.NewChar("Aria").Id, RealmIds.City).Session;
            boom.Throw = true;
            var e = Assert.Throws<InvalidOperationException>(() => server.Save(s, SessionRig.Inv(11)));
            StringAssert.Contains("a bug", e.Message);
        }

        // ---------------------------------------------------------------- the coalescing save slot
        [Test]
        public void SavesQueuedBeforeTheyRun_Coalesce_TheLatestCaptureWins()
        {
            var exe = new ManualSessionExecutor();
            var spy = new SpyDatabase(rig.Inner);
            var server = new SessionManager(spy, "srv", rig.Clock, rig.Options, null, exe);
            CharacterRecord c = rig.NewChar("Aria");
            LiveCharacter s = server.Open(rig.Account.Id, c.Id, RealmIds.City).Session;
            int saves = spy.Count("Save");
            for (int i = 1; i <= 5; i++)
            {
                SaveOutcome q = server.Save(s, SessionRig.Inv(100 + i));
                Assert.IsTrue(q.Queued, "with a pool a save returns at once");
                Assert.IsTrue(q.IsOk);
            }
            Assert.AreEqual(1, exe.Pending, "one drain, not five");
            Assert.AreEqual(saves, spy.Count("Save"), "nothing ran yet");
            var completed = new List<SaveOutcome>();
            server.SaveCompleted += (ls, o) => completed.Add(o);
            exe.RunAll();
            Assert.AreEqual(saves + 1, spy.Count("Save"), "one write");
            Assert.AreEqual(105, rig.Stored(c), "of the latest capture");
            Assert.AreEqual(4, server.Stats.CoalescedSaves);
            Assert.AreEqual(1, server.Stats.QueuedSaves);
            server.Pump();
            Assert.AreEqual(1, completed.Count);
            Assert.IsTrue(completed[0].Wrote);
        }

        [Test]
        public void CoalescedCaptures_KeepTheSectionsOnlyTheOlderOneHad()
        {
            var exe = new ManualSessionExecutor();
            var server = new SessionManager(rig.Inner, "srv", rig.Clock, rig.Options, null, exe);
            CharacterRecord c = rig.NewChar("Aria");
            LiveCharacter s = server.Open(rig.Account.Id, c.Id, RealmIds.City).Session;
            server.Save(s, new Dictionary<string, string> { { "inv", "11" }, { "wallet", "5" } });
            server.Save(s, new Dictionary<string, string> { { "inv", "12" } });
            exe.RunAll();
            CharacterRecord row = rig.Inner.GetCharacter(c.Id);
            Assert.AreEqual("12", row.Section("inv"), "the newer capture wins per section");
            Assert.AreEqual("5", row.Section("wallet"), "and a section only the older capture had is not lost");
            Assert.AreEqual(2, row.Version, "in ONE write");
        }

        [Test]
        public void AQueuedSave_IsWrittenWithTheVersionReadWhenItRuns()
        {
            var exe = new ManualSessionExecutor();
            var server = new SessionManager(rig.Inner, "srv", rig.Clock, rig.Options, null, exe);
            CharacterRecord c = rig.NewChar("Aria");
            LiveCharacter s = server.Open(rig.Account.Id, c.Id, RealmIds.City).Session;
            server.Save(s, SessionRig.Inv(11));
            // before the queued save runs, the session itself moves on (a trade stores a newer version): the queued save must use the CURRENT version, not the one it was queued at
            LiveCharacter other = server.Open(rig.Account.Id, rig.NewChar("Bryn").Id, RealmIds.City).Session;
            SaveOutcome trade = server.SaveTogether(new[]
            {
                new SessionManager.Part { Session = s, Sections = SessionRig.Inv(20) },
                new SessionManager.Part { Session = other, Sections = SessionRig.Inv(0) },
            });
            Assert.IsTrue(trade.IsOk, trade.Message);
            exe.RunAll();
            Assert.AreEqual(SessionState.Active, s.State, "no conflict: the queued save did not use a stale version");
            Assert.AreEqual(20, rig.Stored(c), "and a capture older than the trade did not overwrite it");
        }

        [Test]
        public void ACaptureTakenBeforeATrade_NeverUndoesIt_EvenWhenTheTradeRunsFirst()
        {
            using (var pool = new PooledSessionExecutor(2, 2))
            {
                var spy = new SpyDatabase(rig.Inner);
                var server = new SessionManager(spy, "srv", rig.Clock, rig.Options, null, pool);
                CharacterRecord a = rig.NewChar("Aria", 12), b = rig.NewChar("Bryn", 10);
                LiveCharacter sa = server.Open(rig.Account.Id, a.Id, RealmIds.City).Session;
                LiveCharacter sb = server.Open(rig.Account.Id, b.Id, RealmIds.City).Session;
                // an autosave captured aria with 12 items is queued WHILE the trade holds her cell (the main thread captured it just before the exchange)
                spy.Before = op =>
                {
                    if (op != "SaveMany")
                        return;
                    var t = new Thread(() => server.Save(sa, SessionRig.Inv(12)));
                    t.Start();
                    t.Join();
                };
                SaveOutcome trade = server.SaveTogether(new[]
                {
                    new SessionManager.Part { Session = sa, Sections = SessionRig.Inv(9) },
                    new SessionManager.Part { Session = sb, Sections = SessionRig.Inv(13) },
                });
                spy.Before = null;
                Assert.IsTrue(trade.IsOk, trade.Message);
                Assert.IsTrue(server.Flush(sa, 10_000).IsOk);
                Assert.AreEqual(9, rig.Stored(a), "the pre-trade capture did not write 12 over the trade: the 3 items would exist twice");
                Assert.AreEqual(13, rig.Stored(b));
                Assert.AreEqual(1, spy.Count("SaveMany"));
                Assert.AreEqual(0, spy.Count("Save"), "no single write ran at all");
            }
        }

        // ---------------------------------------------------------------- everything in the cell
        [TestCase("inline")]
        [TestCase("pool")]
        [TestCase("manual")]
        public void EveryDatabaseCall_RunsInsideASessionCell(string mode)
        {
            ISessionExecutor exe = mode == "inline" ? (ISessionExecutor)InlineSessionExecutor.Instance : mode == "pool" ? new PooledSessionExecutor(2, 2) : new ManualSessionExecutor();
            try
            {
                var spy = new SpyDatabase(rig.Inner) { RequireCell = true };
                var server = new SessionManager(spy, "srv", rig.Clock, rig.Options, null, exe);
                var dest = new SessionManager(spy, "dest", rig.Clock, rig.Options, null, exe);
                CharacterRecord a = rig.NewChar("Aria"), b = rig.NewChar("Bryn"), c = rig.NewChar("Cleo");
                LiveCharacter sa = server.Open(rig.Account.Id, a.Id, RealmIds.City).Session;
                LiveCharacter sb = server.Open(rig.Account.Id, b.Id, RealmIds.City).Session;
                LiveCharacter sc = server.Open(rig.Account.Id, c.Id, RealmIds.City).Session;
                server.Save(sa, SessionRig.Inv(11));
                server.Flush(sa, 10_000);
                Assert.IsTrue(server.Settle(sa, out _));
                server.SaveTogether(new[] { new SessionManager.Part { Session = sa, Sections = SessionRig.Inv(8) }, new SessionManager.Part { Session = sb, Sections = SessionRig.Inv(12) } });
                ValueMoveOutcome vm = server.CommitValueMove(new[] { new SessionManager.Part { Session = sa, Sections = SessionRig.Inv(7) } });
                Assert.AreEqual(ValueMoveStatus.Committed, vm.Status, vm.Message);
                TransferOutcome begin = server.BeginTransfer(sc, RealmIds.World, SessionRig.Inv(9));
                Assert.IsTrue(begin.IsOk);
                Assert.IsTrue(server.CompleteTransfer(sc, RealmIds.World).IsOk);
                TransferOutcome redirect = server.BeginTransfer(sb, RealmIds.Dungeon("1"), SessionRig.Inv(5), "dest");
                Assert.IsTrue(redirect.IsOk);
                server.Close(sb, null);
                Assert.IsTrue(dest.Accept(rig.Account.Id, b.Id, redirect.Ticket.TransferId, RealmIds.Dungeon("1")).IsOk);
                server.TransferResolved(redirect.Ticket.TransferId, TransferResolution.Accepted);
                rig.Clock.Advance(rig.Options.RenewIntervalMs + 1);
                server.Pump();
                server.CloseAll(null);
                server.Pump();
                Assert.AreEqual(0, spy.OutsideCell, "no database call was made outside a session cell (" + mode + ")");
                Assert.Greater(spy.Calls.Values.Sum(), 10);
            }
            finally
            {
                exe.Dispose();
            }
        }

        // ---------------------------------------------------------------- serial per character
        [Test]
        public void OneCharacter_IsNeverInTwoDatabaseCallsAtOnce_WhateverThreadsAskForIt()
        {
            using (var pool = new PooledSessionExecutor(4, 2))
            {
                var concurrent = new ConcurrentDictionary<string, int>();
                int worst = 0;
                var spy = new SpyDatabase(rig.Inner);
                spy.Before = op => { };
                var slow = new ConcurrencyProbeDatabase(rig.Inner, concurrent, v => { int w; while ((w = Volatile.Read(ref worst)) < v && Interlocked.CompareExchange(ref worst, v, w) != w) { } });
                var server = new SessionManager(slow, "srv", rig.Clock, rig.Options, null, pool);
                var sessions = new List<LiveCharacter>();
                for (int i = 0; i < 4; i++)
                    sessions.Add(server.Open(rig.Account.Id, rig.NewChar("Hero" + i).Id, RealmIds.City).Session);
                var stop = new ManualResetEventSlim(false);
                var failures = new ConcurrentBag<string>();
                var threads = new List<Thread>();
                for (int t = 0; t < 6; t++)
                {
                    int me = t;
                    var th = new Thread(() =>
                    {
                        var r = new Random(me);
                        try
                        {
                            for (int n = 0; n < 150; n++)
                            {
                                LiveCharacter s = sessions[r.Next(sessions.Count)];
                                switch (r.Next(4))
                                {
                                    case 0: server.Save(s, SessionRig.Inv(r.Next(1000))); break;
                                    case 1: server.Flush(s, 20_000); break;
                                    case 2: server.Settle(s, out _); break;
                                    default: server.Pump(); break;
                                }
                            }
                        }
                        catch (Exception e) { failures.Add(e.ToString()); }
                    });
                    threads.Add(th);
                    th.Start();
                }
                foreach (Thread th in threads)
                    Assert.IsTrue(th.Join(120_000), "a call never returned (deadlock?)");
                Assert.IsEmpty(failures, string.Join("\n", failures));
                foreach (LiveCharacter s in sessions)
                    Assert.IsTrue(server.Flush(s, 20_000).IsOk);
                Assert.AreEqual(1, worst, "at most one database call per character at any moment");
                Assert.AreEqual(0, server.Stats.Faults);
                foreach (LiveCharacter s in sessions)
                    Assert.AreEqual(SessionState.Active, s.State);
            }
        }

        private sealed class ConcurrencyProbeDatabase : DelegatingDatabase
        {
            private readonly ConcurrentDictionary<string, int> inFlight;
            private readonly Action<int> report;

            public ConcurrencyProbeDatabase(ICharacterDatabase inner, ConcurrentDictionary<string, int> inFlight, Action<int> report) : base(inner)
            {
                this.inFlight = inFlight;
                this.report = report;
            }

            private T Probe<T>(string characterId, Func<T> call)
            {
                int now = inFlight.AddOrUpdate(characterId, 1, (_, n) => n + 1);
                report(now);
                try
                {
                    Thread.SpinWait(200);
                    Thread.Yield();
                    return call();
                }
                finally
                {
                    inFlight.AddOrUpdate(characterId, 0, (_, n) => n - 1);
                }
            }

            public override DbResult<long> Save(LeaseToken token, long expectedVersion, SaveSet set, long nowMs, long ttlMs) => Probe(token.CharacterId, () => base.Save(token, expectedVersion, set, nowMs, ttlMs));
            public override DbStatus RenewLease(LeaseToken token, long nowMs, long ttlMs) => Probe(token.CharacterId, () => base.RenewLease(token, nowMs, ttlMs));
            public override CharacterRecord GetCharacter(string characterId) => Probe(characterId, () => base.GetCharacter(characterId));
        }

        [Test]
        public void ABarrier_QueuesBehindTheSavesThatCameBefore()
        {
            using (var pool = new PooledSessionExecutor(2, 2))
            {
                var order = new ConcurrentQueue<string>();
                var spy = new SpyDatabase(rig.Inner) { };
                spy.After = op => { if (op == "Save" || op == "Release" || op == "BeginTransfer") order.Enqueue(op); if (op == "Save") Thread.Sleep(30); };
                var server = new SessionManager(spy, "srv", rig.Clock, rig.Options, null, pool);
                CharacterRecord c = rig.NewChar("Aria");
                LiveCharacter s = server.Open(rig.Account.Id, c.Id, RealmIds.City).Session;
                server.Save(s, SessionRig.Inv(11));
                SaveOutcome closed = server.Close(s, SessionRig.Inv(12));   // waits up to BarrierWaitMs: the save is behind it in the queue, not after
                Eventually(() => s.State == SessionState.Closed, "the logout was stored");
                Assert.IsTrue(closed.IsOk);
                CollectionAssert.AreEqual(new[] { "Save", "Release" }, order, "the queued save ran first, then the close");
                Assert.AreEqual(12, rig.Stored(c));
            }
        }

        [Test]
        public void Flush_WaitsUntilWhatWasQueuedIsStored()
        {
            using (var pool = new PooledSessionExecutor(2, 2))
            {
                var spy = new SpyDatabase(rig.Inner);
                spy.Before = op => { if (op == "Save") Thread.Sleep(80); };
                var server = new SessionManager(spy, "srv", rig.Clock, rig.Options, null, pool);
                CharacterRecord c = rig.NewChar("Aria");
                LiveCharacter s = server.Open(rig.Account.Id, c.Id, RealmIds.City).Session;
                server.Save(s, SessionRig.Inv(11));
                Assert.AreEqual(10, rig.Stored(c), "queued, not stored yet");
                SaveOutcome f = server.Flush(s, 10_000);
                Assert.IsTrue(f.IsOk, f.Message);
                Assert.AreEqual(11, rig.Stored(c), "after Flush it is");
                Assert.AreEqual(2, f.Version);
            }
        }

        [Test]
        public void Flush_GivesUpWithAThrottledStatus_WhenTheQueueDoesNotDrain_AndLosesNothing()
        {
            using (var pool = new PooledSessionExecutor(2, 2))
            {
                var gate = new ManualResetEventSlim(false);
                var spy = new SpyDatabase(rig.Inner);
                spy.Before = op => { if (op == "Save") gate.Wait(10_000); };
                var server = new SessionManager(spy, "srv", rig.Clock, rig.Options, null, pool);
                CharacterRecord c = rig.NewChar("Aria");
                LiveCharacter s = server.Open(rig.Account.Id, c.Id, RealmIds.City).Session;
                server.Save(s, SessionRig.Inv(11));
                Eventually(() => spy.Count("Save") == 1, "the save started and is stuck in the database");
                SaveOutcome f = server.Flush(s, 100);
                Assert.AreEqual(DbStatus.Throttled, f.Status, "timed out: nothing failed");
                Assert.IsFalse(server.Settle(s, out string reason));
                StringAssert.Contains("busy", reason);
                gate.Set();
                Assert.IsTrue(server.Flush(s, 10_000).IsOk);
                Assert.AreEqual(11, rig.Stored(c));
                Assert.AreEqual(SessionState.Active, s.State);
            }
        }

        [Test]
        public void ACloseThatDoesNotFinishInTime_IsQueuedAndNeverDropped()
        {
            using (var pool = new PooledSessionExecutor(2, 2))
            {
                var gate = new ManualResetEventSlim(false);
                var spy = new SpyDatabase(rig.Inner);
                spy.Before = op => { if (op == "Release") gate.Wait(10_000); };
                rig.Options.BarrierWaitMs = 100;
                var server = new SessionManager(spy, "srv", rig.Clock, rig.Options, null, pool);
                CharacterRecord c = rig.NewChar("Aria");
                LiveCharacter s = server.Open(rig.Account.Id, c.Id, RealmIds.City).Session;
                SaveOutcome r = server.Close(s, SessionRig.Inv(5));
                Assert.IsTrue(r.Queued, "the wait ended first: the logout is queued");
                Assert.IsTrue(r.IsOk);
                gate.Set();
                Eventually(() => s.State == SessionState.Closed, "and it was stored all the same");
                Assert.AreEqual(5, rig.Stored(c));
            }
        }

        // ---------------------------------------------------------------- trades take cells in a canonical order
        [Test]
        public void TradesInOppositeOrders_NeverDeadlock_AndStayConsistent()
        {
            using (var pool = new PooledSessionExecutor(3, 3))
            {
                var spy = new SpyDatabase(rig.Inner) { RequireCell = true };
                spy.Before = op => Thread.Yield();
                rig.Options.GroupAcquireMs = 20_000;
                var server = new SessionManager(spy, "srv", rig.Clock, rig.Options, null, pool);
                var sessions = new List<LiveCharacter>();
                for (int i = 0; i < 6; i++)
                    sessions.Add(server.Open(rig.Account.Id, rig.NewChar("Hero" + i, 100).Id, RealmIds.City).Session);
                var failures = new ConcurrentBag<string>();
                var statuses = new ConcurrentBag<DbStatus>();
                var threads = new List<Thread>();
                for (int t = 0; t < 4; t++)
                {
                    int me = t;
                    var th = new Thread(() =>
                    {
                        var r = new Random(1000 + me);
                        try
                        {
                            for (int n = 0; n < 120; n++)
                            {
                                int i = r.Next(sessions.Count), j = (i + 1 + r.Next(sessions.Count - 1)) % sessions.Count;
                                bool reverse = me % 2 == 1;
                                var parts = new[]
                                {
                                    new SessionManager.Part { Session = sessions[reverse ? j : i], Sections = SessionRig.Inv(n) },
                                    new SessionManager.Part { Session = sessions[reverse ? i : j], Sections = SessionRig.Inv(n + 1) },
                                };
                                statuses.Add(server.SaveTogether(parts).Status);
                                if (n % 7 == 0)
                                    server.Save(sessions[i], SessionRig.Inv(r.Next(50)));
                                if (n % 11 == 0)
                                    server.Settle(sessions[j], out _);
                            }
                        }
                        catch (Exception e) { failures.Add(e.ToString()); }
                    });
                    threads.Add(th);
                    th.Start();
                }
                foreach (Thread th in threads)
                    Assert.IsTrue(th.Join(120_000), "a trade never finished: deadlock between group jobs");
                Assert.IsEmpty(failures, string.Join("\n", failures));
                foreach (DbStatus st in statuses)
                    Assert.IsTrue(st == DbStatus.Ok || st == DbStatus.Throttled, "only Ok or busy: " + st);
                foreach (LiveCharacter s in sessions)
                {
                    Assert.IsTrue(server.Flush(s, 20_000).IsOk);
                    Assert.AreEqual(SessionState.Active, s.State);
                    CharacterRecord row = rig.Inner.GetCharacter(s.CharacterId);
                    Assert.AreEqual(row.Version, s.Version, "the session knows exactly what is stored");
                }
                Assert.AreEqual(0, spy.OutsideCell);
                Assert.AreEqual(0, server.Stats.Faults);
            }
        }

        [Test]
        public void ATradeWhoseCharactersAreBusy_IsRefusedAsBusy_NothingIsDone_NobodyIsLost()
        {
            using (var pool = new PooledSessionExecutor(2, 2))
            {
                var gate = new ManualResetEventSlim(false);
                var spy = new SpyDatabase(rig.Inner);
                spy.Before = op => { if (op == "Save") gate.Wait(10_000); };
                rig.Options.GroupAcquireMs = 80;
                var server = new SessionManager(spy, "srv", rig.Clock, rig.Options, null, pool);
                CharacterRecord a = rig.NewChar("Aria"), b = rig.NewChar("Bryn");
                LiveCharacter sa = server.Open(rig.Account.Id, a.Id, RealmIds.City).Session;
                LiveCharacter sb = server.Open(rig.Account.Id, b.Id, RealmIds.City).Session;
                server.Save(sa, SessionRig.Inv(11));
                Eventually(() => spy.Count("Save") == 1, "aria's cell is busy in a slow database call");
                var parts = new[] { new SessionManager.Part { Session = sa, Sections = SessionRig.Inv(7) }, new SessionManager.Part { Session = sb, Sections = SessionRig.Inv(13) } };
                SaveOutcome r = server.SaveTogether(parts);
                Assert.AreEqual(DbStatus.Throttled, r.Status);
                Assert.AreEqual(0, spy.Count("SaveMany"), "nothing was written");
                Assert.AreEqual(SessionState.Active, sa.State);
                Assert.AreEqual(SessionState.Active, sb.State, "nobody is lost because the cell was busy");
                ValueMoveOutcome vm = server.CommitValueMove(parts, 150);
                Assert.AreEqual(ValueMoveStatus.NotCommitted, vm.Status, "a value move that could not even start is definitely not committed");
                Assert.AreEqual(DbStatus.Throttled, vm.Db);
                gate.Set();
                Assert.IsTrue(server.Flush(sa, 10_000).IsOk);
                spy.Before = null;
                Assert.IsTrue(server.SaveTogether(parts).IsOk, "and it works when the cells are free");
                Assert.AreEqual(7, rig.Stored(a));
                Assert.AreEqual(13, rig.Stored(b));
            }
        }

        [Test]
        public void TwoSessionsOpeningTheSameCharacterAtOnce_ExactlyOneWins()
        {
            using (var pool = new PooledSessionExecutor(2, 2))
            {
                var spy = new SpyDatabase(rig.Inner);
                spy.Before = op => Thread.Yield();
                var server = new SessionManager(spy, "srv", rig.Clock, rig.Options, null, pool);
                CharacterRecord c = rig.NewChar("Aria");
                var results = new ConcurrentBag<OpenResult>();
                var go = new ManualResetEventSlim(false);
                var threads = new List<Thread>();
                for (int t = 0; t < 6; t++)
                {
                    var th = new Thread(() => { go.Wait(); results.Add(server.Open(rig.Account.Id, c.Id, RealmIds.City)); });
                    threads.Add(th);
                    th.Start();
                }
                go.Set();
                foreach (Thread th in threads)
                    Assert.IsTrue(th.Join(30_000));
                Assert.AreEqual(1, results.Count(r => r.IsOk));
                Assert.IsTrue(results.Where(r => !r.IsOk).All(r => r.Status == DbStatus.Held && r.HeldHere));
                Assert.AreEqual(1, spy.Count("AcquireLease") - results.Count(r => !r.IsOk && !r.HeldHere), "the database was asked once per real attempt");
            }
        }

        // ---------------------------------------------------------------- deterministic exploration of the interleavings
        [Test]
        public void ManySeededInterleavings_OfSaves_Trades_HandOffs_AndPumps_EndWithWhatTheGameIntended()
        {
            for (int seed = 1; seed <= 80; seed++)
                RunSchedule(seed);
        }

        [Test]
        public void ManySeededInterleavings_OnAFlakyDatabase_ConvergeToWhatTheGameIntended()
        {
            for (int seed = 1; seed <= 60; seed++)
                RunSchedule(seed, true);
        }

        private void RunSchedule(int seed, bool faulty = false)
        {
            var rnd = new Random(seed);
            var exe = new ManualSessionExecutor(n => rnd.Next(n));
            using (var local = new SessionRig())
            {
                var flakyDb = new FlakyDatabase(local.Inner);
                bool injecting = false;   // switched on once the sessions are open
                flakyDb.Decide = op =>
                {
                    if (!injecting || rnd.NextDouble() >= 0.15)
                        return FlakyDatabase.Fault.None;
                    return rnd.Next(2) == 0 ? FlakyDatabase.Fault.Before : FlakyDatabase.Fault.After;
                };
                var spy = new SpyDatabase(flakyDb) { RequireCell = true };
                var server = new SessionManager(spy, "srv", local.Clock, local.Options, null, exe);
                const int n = 3;
                var chars = new CharacterRecord[n];
                var sessions = new LiveCharacter[n];
                var model = new int[n];
                for (int i = 0; i < n; i++)
                {
                    chars[i] = local.NewChar("Hero" + i, 10);
                    sessions[i] = server.Open(local.Account.Id, chars[i].Id, RealmIds.City).Session;
                    model[i] = 10;
                }
                injecting = faulty;
                var trace = new List<string>();
                string Where(string what) => $"seed {seed}: {what}\n  trace: {string.Join(" | ", trace.Skip(Math.Max(0, trace.Count - 15)))}";
                for (int step = 0; step < 120; step++)
                {
                    int i = rnd.Next(n), j = (i + 1 + rnd.Next(n - 1)) % n;
                    switch (rnd.Next(8))
                    {
                        case 0:
                        case 1:
                            if (sessions[i].State == SessionState.Active)
                            {
                                trace.Add($"save{i}={model[i]}");
                                server.Save(sessions[i], SessionRig.Inv(model[i]));
                            }
                            break;
                        case 2:
                        case 3:
                            if (model[i] > 0 && sessions[i].State == SessionState.Active && sessions[j].State == SessionState.Active)
                            {
                                // the contract of a trade: settle both first and trade only when they are clean
                                if (!server.Settle(sessions[i], out _) || !server.Settle(sessions[j], out _))
                                {
                                    trace.Add($"trade{i}->{j} refused: not settled");
                                    break;
                                }
                                model[i]--;
                                model[j]++;
                                trace.Add($"trade{i}->{j}");
                                SaveOutcome r = server.SaveTogether(new[]
                                {
                                    new SessionManager.Part { Session = sessions[i], Sections = SessionRig.Inv(model[i]) },
                                    new SessionManager.Part { Session = sessions[j], Sections = SessionRig.Inv(model[j]) },
                                });
                                if (!r.IsOk && !faulty)
                                    Assert.Fail(Where("a trade on an idle database failed: " + r.Status + " " + r.Message));
                            }
                            break;
                        case 4:
                            if (!faulty && sessions[i].State == SessionState.Active)
                            {
                                trace.Add($"handoff{i}");
                                TransferOutcome b = server.BeginTransfer(sessions[i], RealmIds.World, SessionRig.Inv(model[i]));
                                if (b.IsOk)
                                {
                                    TransferOutcome c2 = server.CompleteTransfer(sessions[i], RealmIds.World);
                                    Assert.IsTrue(c2.IsOk, Where("complete: " + c2.Message));
                                }
                            }
                            break;
                        case 5:
                            local.Clock.Advance(rnd.Next(500, 9_000));
                            trace.Add("pump");
                            server.Pump();
                            break;
                        case 6:
                            trace.Add("run");
                            for (int k = rnd.Next(0, 3); k > 0; k--)
                                exe.RunNext();
                            break;
                        default:
                            trace.Add($"settle{i}");
                            if (server.Settle(sessions[i], out string why) == false && !faulty)
                                Assert.Fail(Where("settle: " + why));
                            break;
                    }
                }
                injecting = false;
                for (int calm = 0; calm < 40; calm++)
                {
                    local.Clock.Advance(3_000);
                    exe.RunAll();
                    server.Pump();
                }
                exe.RunAll();
                int total = 0;
                for (int i = 0; i < n; i++)
                {
                    Assert.AreEqual(SessionState.Active, sessions[i].State, Where("session " + i + " must still be active: " + sessions[i].LostReason));
                    SaveOutcome f = server.Flush(sessions[i], 10_000);
                    Assert.IsTrue(f.IsOk, Where("flush: " + f.Message));
                    Assert.AreEqual(model[i], local.Stored(chars[i]), Where("character " + i + ": the stored value is what the game last held"));
                    Assert.AreEqual(local.Inner.GetCharacter(chars[i].Id).Version, sessions[i].Version, Where("version of " + i));
                    total += local.Stored(chars[i]);
                }
                Assert.AreEqual(30, total, Where("items are conserved"));
                Assert.AreEqual(0, spy.OutsideCell, Where("every database call ran in a cell"));
                Assert.AreEqual(0, server.Stats.Faults, Where("no job threw"));
            }
        }

        // ---------------------------------------------------------------- the same operations, the same database, inline or pooled
        [Test]
        public void InlineAndPooled_LeaveTheSameStoredState_ForTheSameOperations()
        {
            string Run(ISessionExecutor exe)
            {
                using (var local = new SessionRig())
                {
                    var server = new SessionManager(local.Inner, "srv", local.Clock, local.Options, null, exe);
                    var chars = new[] { local.NewChar("Aria"), local.NewChar("Bryn") };
                    var s = chars.Select(c => server.Open(local.Account.Id, c.Id, RealmIds.City).Session).ToArray();
                    for (int i = 0; i < 20; i++)
                    {
                        server.Save(s[0], SessionRig.Inv(i));
                        if (i % 5 == 0)
                            server.SaveTogether(new[] { new SessionManager.Part { Session = s[0], Sections = SessionRig.Inv(i + 100) }, new SessionManager.Part { Session = s[1], Sections = SessionRig.Inv(200 - i) } });
                        server.Flush(s[0], 10_000);
                    }
                    server.BeginTransfer(s[1], RealmIds.World, SessionRig.Inv(77));
                    server.CompleteTransfer(s[1], RealmIds.World);
                    foreach (LiveCharacter l in s)
                        server.Close(l, SessionRig.Inv(5));
                    server.CloseAll(null);
                    return string.Join(",", chars.Select(c => local.Inner.GetCharacter(c.Id)).Select(r => r.Section("inv") + "@" + r.Version));
                }
            }
            string inline = Run(InlineSessionExecutor.Instance);
            using (var pool = new PooledSessionExecutor(2, 2))
                Assert.AreEqual(inline, Run(pool));
            Assert.AreEqual(inline, Run(new ManualSessionExecutor()));
        }

        [Test]
        public void CloseAll_WithAPool_StoresEverySession()
        {
            using (var pool = new PooledSessionExecutor(2, 2))
            {
                var server = new SessionManager(rig.Inner, "srv", rig.Clock, rig.Options, null, pool);
                var chars = new List<CharacterRecord>();
                for (int i = 0; i < 12; i++)
                {
                    CharacterRecord c = rig.NewChar("Hero" + i);
                    chars.Add(c);
                    LiveCharacter s = server.Open(rig.Account.Id, c.Id, RealmIds.City).Session;
                    server.Save(s, SessionRig.Inv(30 + i));
                }
                int failed = server.CloseAll(s => SessionRig.Inv(60 + int.Parse(s.Name.Substring(4), CultureInfo.InvariantCulture)));
                Assert.AreEqual(0, failed);
                for (int i = 0; i < 12; i++)
                {
                    Assert.AreEqual(60 + i, rig.Stored(chars[i]));
                    Assert.IsNull(rig.Inner.GetCharacter(chars[i].Id).Lease);
                }
                Assert.IsEmpty(server.Sessions());
            }
        }
    }
}
#endif
