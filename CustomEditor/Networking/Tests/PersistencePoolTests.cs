#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// The pooled database's machinery: routing, deadlines, the circuit breaker, bounded fair queues, priority classes, a slow lane that stalls nobody else. Every lane in most of these tests is an
    /// independent local-file database (so what each lane executed can be read back) whose commit can be held ("slow") or made to fail ("broken") through its fail point. The pool's own clock is a
    /// number the test moves, the order lanes ran calls in is read from the pool's observer, and nothing waits on a fixed sleep for correctness: state is polled with a deadline.
    /// A few tests use real SQLite connections to one file (the way a hub runs K lanes against one database).
    /// </summary>
    public class PooledDatabaseTests
    {
        private const long Ttl = 30_000;

        private sealed class Harness : IDisposable
        {
            public readonly List<LocalFileDatabase> Lanes = new List<LocalFileDatabase>();
            public readonly PooledCharacterDatabase Pool;
            public readonly ConcurrentQueue<PoolCallInfo> Calls = new ConcurrentQueue<PoolCallInfo>();
            public readonly string Root;
            private readonly List<ManualResetEventSlim> gates = new List<ManualResetEventSlim>();
            private long now = 1_000_000;

            public Harness(Action<PoolOptions> configure = null, int lanes = 4)
            {
                Root = Path.Combine(Path.GetTempPath(), "sm-pool-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(Root);
                var o = new PoolOptions { Lanes = lanes, OpDeadlineMs = 10_000, BreakerJitterMs = 0, AgingStepMs = 3_600_000, Clock = () => Interlocked.Read(ref now), Observe = Calls.Enqueue };
                configure?.Invoke(o);
                Pool = new PooledCharacterDatabase(i =>
                {
                    // the audit budget is its own subject: these tests use Audit as "a write that goes to the character's lane"
                    var policy = new StoragePolicy { AuditLinesPerSecond = int.MaxValue };
                    LocalFileDatabase db = LocalFileDatabase.Open(Path.Combine(Root, "lane" + i), new LocalFileOptions { FlushToDisk = false, Policy = policy });
                    lock (Lanes)
                        Lanes.Add(db);
                    return db;
                }, o);
            }

            /// <summary>A character id that is routed to <paramref name="lane"/> (the n-th such id).</summary>
            public string IdOn(int lane, int n = 0)
            {
                int found = 0;
                for (int i = 0; i < 100_000; i++)
                {
                    string id = "char-" + i;
                    if (Pool.LaneOf(id) == lane && found++ == n)
                        return id;
                }
                throw new InvalidOperationException("no id for lane " + lane);
            }

            public void AdvanceClock(long ms) => Interlocked.Add(ref now, ms);

            /// <summary>Makes the NEXT commit of a lane block until released (it holds the lane's database lock, as a slow statement would); the harness releases it when it is disposed.</summary>
            public (ManualResetEventSlim release, ManualResetEventSlim running) BlockNextCommit(int lane)
            {
                var release = new ManualResetEventSlim(false);
                var running = new ManualResetEventSlim(false);
                lock (gates)
                    gates.Add(release);
                int armed = 1;
                Lanes[lane].FailPoint = where =>
                {
                    if (where == "wal.begin" && Interlocked.Exchange(ref armed, 0) == 1)
                    {
                        running.Set();
                        release.Wait(30_000);
                    }
                };
                return (release, running);
            }

            /// <summary>The operations a lane ran, in the order it ran them.</summary>
            public string[] Ran(int lane) => Calls.Where(c => c.Lane == lane).Select(c => c.Operation).ToArray();

            public void Dispose()
            {
                lock (gates)
                    foreach (ManualResetEventSlim g in gates)
                        g.Set();
                try { Pool.Dispose(); } catch (Exception) { }
                try { Directory.Delete(Root, true); } catch (Exception) { }
            }
        }

        private static void Eventually(Func<bool> condition, string what, int timeoutMs = 10_000)
        {
            DateTime end = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (!condition())
            {
                if (DateTime.UtcNow > end)
                    Assert.Fail("timed out waiting for: " + what);
                Thread.Sleep(2);
            }
        }

        private static LeaseToken Token(string id) => new LeaseToken(id, new HostRef("srv", 1, "city"), 1);

        // ------------------------------------------------------------------ routing
        [Test]
        public void ACharacter_IsAlwaysOnTheSameLane_AcrossPools_AndTheSpreadIsEven()
        {
            using (var a = new Harness(null, 8))
            using (var b = new Harness(null, 8))
            {
                var counts = new int[8];
                for (int i = 0; i < 16_000; i++)
                {
                    string id = Guid.NewGuid().ToString("N");
                    int lane = a.Pool.LaneOf(id);
                    Assert.AreEqual(lane, a.Pool.LaneOf(id), "stable");
                    Assert.AreEqual(lane, b.Pool.LaneOf(id), "the same in another pool (and process): not string.GetHashCode");
                    counts[lane]++;
                }
                foreach (int n in counts)
                    Assert.That(n, Is.InRange(1700, 2300), "the lanes' shares: " + string.Join(",", counts));
                Assert.AreEqual(a.Pool.LaneOf(""), a.Pool.LaneOf(null), "a missing key is routed like the empty one");
            }
        }

        [Test]
        public void TheRoutingHash_IsFnv1a64_OverUtf8()
        {
            using (var h = new Harness(null, 7))
            {
                foreach (string key in new[] { "", "a", "abc", "character-1", "Zoë", new string('x', 500) })
                {
                    ulong x = 14695981039346656037UL;
                    foreach (byte by in System.Text.Encoding.UTF8.GetBytes(key))
                    {
                        x ^= by;
                        x *= 1099511628211UL;
                    }
                    Assert.AreEqual((int)(x % 7UL), h.Pool.LaneOf(key), "'" + key + "'");
                }
            }
        }

        [Test]
        public void ACallRunsOnItsLanesOwnThread_NotTheThreadPool_AndLandsInTheRightDatabase()
        {
            using (var h = new Harness())
            {
                var names = new ConcurrentBag<string>();
                var onThreadPool = new ConcurrentBag<bool>();
                foreach (LocalFileDatabase lane in h.Lanes)
                    lane.FailPoint = where =>
                    {
                        if (where == "wal.begin")
                        {
                            names.Add(Thread.CurrentThread.Name);
                            onThreadPool.Add(Thread.CurrentThread.IsThreadPoolThread);
                        }
                    };
                for (int lane = 0; lane < h.Lanes.Count; lane++)
                {
                    string id = h.IdOn(lane);
                    h.Pool.Audit("route.test", id, "", "srv", "for " + id, 1);
                    Assert.IsTrue(h.Lanes[lane].ReadAudit(10, id).Any(e => e.Kind == "route.test"), "lane " + lane + " holds its character's line");
                    for (int other = 0; other < h.Lanes.Count; other++)
                        if (other != lane)
                            Assert.IsFalse(h.Lanes[other].ReadAudit(10, id).Any(), "and no other lane does");
                }
                CollectionAssert.AreEquivalent(new[] { "sm-db-lane-0", "sm-db-lane-1", "sm-db-lane-2", "sm-db-lane-3" }, names);
                Assert.IsFalse(onThreadPool.Any(p => p), "dedicated threads, never the ThreadPool");
            }
        }

        [Test]
        public void ViewsPerCaller_ShareTheLanes_AndOnlyTheRootClosesThem()
        {
            using (var h = new Harness())
            {
                PooledCharacterDatabase a = h.Pool.ForCaller("node-a");
                string id = h.IdOn(1);
                a.Audit("view.test", id, "", "srv", "x", 1);
                Assert.IsTrue(h.Lanes[1].ReadAudit(5, id).Any(), "the same lanes");
                a.Dispose();   // a view's Dispose does nothing
                h.Pool.Audit("view.test2", id, "", "srv", "y", 2);
                Assert.AreEqual(2, h.Lanes[1].ReadAudit(5, id).Count);
                Assert.AreEqual(h.Pool.LaneCount, a.LaneCount);
                Assert.AreEqual("pooled(4xlocal-file)", a.ProviderName);
            }
        }

        [Test]
        public void ProviderExceptions_PassThroughWithTheirType_AndDoNotOpenABreaker()
        {
            using (var h = new Harness(o => o.BreakerFailures = 2))
            {
                for (int i = 0; i < 10; i++)
                    Assert.Throws<ArgumentException>(() => h.Pool.RegisterHost("", 1));
                Assert.AreEqual(BreakerState.Closed, h.Pool.GetBreakerState(h.Pool.LaneOf("")), "an argument error is not an outage");
                Assert.AreEqual(1, h.Pool.RegisterHost("srv-ok", 1));
            }
        }

        [Test]
        public void TheOptions_AreValidated_TheDeadlineMustBeShorterThanTheRenewInterval()
        {
            new PoolOptions { OpDeadlineMs = 5_000 }.Validate(15_000);
            Assert.Throws<ArgumentException>(() => new PoolOptions { OpDeadlineMs = 15_000 }.Validate(15_000));
            Assert.Throws<ArgumentException>(() => new PoolOptions { OpDeadlineMs = 20_000 }.Validate(15_000));
            Assert.Throws<ArgumentException>(() => new PoolOptions { Lanes = 0 }.Validate());
            Assert.Throws<ArgumentException>(() => new PoolOptions { Lanes = 65 }.Validate());
            Assert.Throws<ArgumentException>(() => new PoolOptions { MaxQueuedPerCaller = 0 }.Validate());
            Assert.Throws<ArgumentException>(() => new PooledCharacterDatabase(i => LocalFileDatabase.OpenInMemory(), new PoolOptions { Lanes = 0 }));
            Assert.Throws<ArgumentNullException>(() => new PooledCharacterDatabase(null));
            // the constructor enforces the rule when it is told the renew interval (what a hub's wiring does)
            var made = new List<LocalFileDatabase>();
            Func<int, IHubDatabase> factory = i =>
            {
                LocalFileDatabase db = LocalFileDatabase.OpenInMemory();
                made.Add(db);
                return db;
            };
            Assert.Throws<ArgumentException>(() => new PooledCharacterDatabase(factory, new PoolOptions { OpDeadlineMs = 15_000 }, new PersistenceOptions().RenewIntervalMs));
            Assert.AreEqual(0, made.Count, "refused before any connection was made");
            using (new PooledCharacterDatabase(factory, new PoolOptions { Lanes = 2, OpDeadlineMs = 5_000 }, new PersistenceOptions().RenewIntervalMs))
                Assert.AreEqual(2, made.Count);
        }

        [Test]
        public void IfALaneCannotBeCreated_TheOnesAlreadyMadeAreClosed()
        {
            var made = new List<LocalFileDatabase>();
            Assert.Throws<InvalidOperationException>(() => new PooledCharacterDatabase(i =>
            {
                if (i == 2)
                    throw new InvalidOperationException("no connection for lane 2");
                LocalFileDatabase db = LocalFileDatabase.OpenInMemory();
                made.Add(db);
                return db;
            }, new PoolOptions { Lanes = 4 }));
            Assert.AreEqual(2, made.Count);
            foreach (LocalFileDatabase db in made)
                Assert.Throws<ObjectDisposedException>(() => db.GetAccount("x"), "disposed");
        }

        [Test]
        public void EveryCallIsReported_WithItsOperationLanePriorityAndCaller_AndABrokenObserverChangesNothing()
        {
            var seen = new ConcurrentQueue<PoolCallInfo>();
            using (var h = new Harness(o => o.Observe = info =>
            {
                seen.Enqueue(info);
                throw new InvalidOperationException("a broken metrics hook");
            }))
            {
                PooledCharacterDatabase node = h.Pool.ForCaller("node-a");
                string id = h.IdOn(1);
                Assert.AreEqual(DbStatus.NotFound, node.RenewLease(Token(id), 1, 1000));
                node.Audit("kind", id, "", "srv", "d", 1);
                Assert.Throws<ArgumentException>(() => node.RegisterHost("", 1));
                PoolCallInfo[] calls = seen.ToArray();
                CollectionAssert.AreEqual(new[] { "RenewLease", "Audit", "RegisterHost" }, calls.Select(c => c.Operation).ToArray());
                Assert.IsTrue(calls.All(c => c.Caller == "node-a"));
                CollectionAssert.AreEqual(new[] { PoolPriority.Control, PoolPriority.Admin, PoolPriority.Control }, calls.Select(c => c.Priority).ToArray());
                Assert.AreEqual(1, calls[0].Lane);
                Assert.AreEqual(1, calls[1].Lane);
                Assert.IsFalse(calls[0].Failed);
                Assert.IsFalse(calls[1].Failed);
                Assert.IsTrue(calls[2].Failed, "the provider threw");
                Assert.IsTrue(calls.All(c => c.WaitedMs >= 0 && c.RanMs >= 0));
                // the broken hook took no lane down
                Assert.AreEqual(DbStatus.NotFound, node.RenewLease(Token(id), 1, 1000));
            }
        }

        // ------------------------------------------------------------------ a slow lane stalls only itself
        [Test]
        public void ASlowLane_StallsOnlyItself_TheOthersAnswerAtOnce()
        {
            using (var h = new Harness())
            {
                string slow = h.IdOn(0), fast = h.IdOn(2);
                (ManualResetEventSlim release, ManualResetEventSlim running) = h.BlockNextCommit(0);
                Task stuck = Task.Run(() => h.Pool.Audit("slow", slow, "", "srv", "d", 1));
                Assert.IsTrue(running.Wait(10_000), "the slow commit is running");
                var sw = System.Diagnostics.Stopwatch.StartNew();
                for (int i = 0; i < 50; i++)
                    h.Pool.Audit("fast", fast, "", "srv", "d" + i, 1 + i);
                Assert.Less(sw.ElapsedMilliseconds, 5_000, "fifty calls on another lane while lane 0 is stuck");
                Assert.IsFalse(stuck.IsCompleted);
                release.Set();
                Assert.IsTrue(stuck.Wait(10_000));
            }
        }

        // ------------------------------------------------------------------ deadlines
        [Test]
        public void ACallThatNeverStarted_IsCancelled_KnownNotExecuted_AndNeverRunsLater()
        {
            using (var h = new Harness(o => { o.OpDeadlineMs = 300; o.BreakerFailures = 100; }))
            {
                string id = h.IdOn(1), blocker = h.IdOn(1, 1);
                (ManualResetEventSlim release, ManualResetEventSlim running) = h.BlockNextCommit(1);
                Task stuck = Task.Run(() => { try { h.Pool.Audit("blocker", blocker, "", "srv", "d", 1); } catch (DbUnavailableException) { } });
                Assert.IsTrue(running.Wait(10_000));
                // a write queued behind it runs out of time before it starts
                DbUnavailableException e = Assert.Throws<DbUnavailableException>(() => h.Pool.Audit("queued", id, "", "srv", "never", 1));
                Assert.IsFalse(e.OutcomeUnknown, "it never started: its outcome is KNOWN");
                StringAssert.Contains("not executed", e.Message);
                // a status-returning call gets Unavailable as its answer, not an exception
                Assert.AreEqual(DbStatus.Unavailable, h.Pool.RenewLease(Token(id), 1, 1000));
                release.Set();
                Assert.IsTrue(stuck.Wait(10_000));
                Eventually(() => h.Pool.Stats().Queued[1] == 0, "the queue drained");
                Assert.IsFalse(h.Lanes[1].ReadAudit(50, id).Any(), "the cancelled write never ran");
                Assert.IsFalse(h.Calls.Any(c => c.Operation == "RenewLease"), "and neither did the cancelled renewal");
                Assert.AreEqual(3, h.Pool.Stats().TimedOut[1], "the running blocker and the two queued calls ran out of time");
            }
        }

        [Test]
        public void ACallThatWasRunning_WhenItsDeadlinePassed_HasAnUnknownOutcome_AndMayStillLand()
        {
            using (var h = new Harness(o => { o.OpDeadlineMs = 300; o.BreakerFailures = 100; }))
            {
                string id = h.IdOn(3);
                (ManualResetEventSlim release, ManualResetEventSlim running) = h.BlockNextCommit(3);
                DbUnavailableException e = Assert.Throws<DbUnavailableException>(() => h.Pool.Audit("slow-write", id, "", "srv", "d", 1));
                Assert.IsTrue(running.IsSet, "it was running");
                Assert.IsTrue(e.OutcomeUnknown, "a running statement cannot be recalled: the caller must look before it repeats anything");
                release.Set();
                Eventually(() => h.Lanes[3].ReadAudit(5, id).Any(), "the abandoned write lands later (which is why callers reconcile by nonce)");
            }
        }

        [Test]
        public void AReadThatTimesOut_IsNotCalledUnknown()
        {
            using (var h = new Harness(o => { o.OpDeadlineMs = 200; o.BreakerFailures = 100; }))
            {
                string blocker = h.IdOn(0);
                (ManualResetEventSlim release, ManualResetEventSlim running) = h.BlockNextCommit(0);
                Task stuck = Task.Run(() => { try { h.Pool.Audit("blocker", blocker, "", "srv", "d", 1); } catch (DbUnavailableException) { } });
                Assert.IsTrue(running.Wait(10_000));
                DbUnavailableException e = Assert.Throws<DbUnavailableException>(() => h.Pool.GetCharacter(h.IdOn(0, 2)));
                Assert.IsFalse(e.OutcomeUnknown);
                release.Set();
                Assert.IsTrue(stuck.Wait(10_000));
            }
        }

        [Test]
        public void ACallThatTimesOutInTheQueue_GivesItsSlotBack()
        {
            using (var h = new Harness(o => { o.OpDeadlineMs = 200; o.MaxQueuedPerCaller = 1; o.BreakerFailures = 100; }))
            {
                int lane = 2;
                (ManualResetEventSlim release, ManualResetEventSlim running) = h.BlockNextCommit(lane);
                Task stuck = Task.Run(() => { try { h.Pool.Audit("blocker", h.IdOn(lane), "", "srv", "d", 1); } catch (DbUnavailableException) { } });
                Assert.IsTrue(running.Wait(10_000));
                PooledCharacterDatabase node = h.Pool.ForCaller("node-a");
                for (int i = 0; i < 3; i++)
                {
                    // each call waits its 200 ms and is cancelled: this caller's single slot comes back every time, so the next call is QUEUED (and times out), never refused as throttled
                    DbUnavailableException e = Assert.Throws<DbUnavailableException>(() => node.Audit("q", h.IdOn(lane, 1), "", "srv", "d", 1));
                    Assert.IsNotInstanceOf<DbThrottledException>(e, "round " + i);
                    StringAssert.Contains("not executed", e.Message);
                }
                Assert.AreEqual(0, h.Pool.Stats().Queued[lane]);
                release.Set();
                Assert.IsTrue(stuck.Wait(10_000));
            }
        }

        // ------------------------------------------------------------------ the circuit breaker
        [Test]
        public void TheBreaker_OpensAfterRepeatedFailures_FailsFast_ThenHalfOpensAndProbesOnce()
        {
            using (var h = new Harness(o => { o.BreakerFailures = 3; o.BreakerOpenMs = 5_000; }))
            {
                int lane = 2;
                string id = h.IdOn(lane);
                int reached = 0;
                bool broken = true;
                h.Lanes[lane].FailPoint = where =>
                {
                    if (where != "wal.begin")
                        return;
                    Interlocked.Increment(ref reached);
                    if (broken)
                        throw new DbUnavailableException("injected: the connection is gone");
                };
                for (int i = 0; i < 3; i++)
                    Assert.Throws<DbUnavailableException>(() => h.Pool.Audit("x", id, "", "srv", "d", 1));
                Assert.AreEqual(3, reached);
                Assert.AreEqual(BreakerState.Open, h.Pool.GetBreakerState(lane));
                // open: calls fail AT ONCE, without reaching the lane; a status call answers Unavailable
                Assert.AreEqual(DbStatus.Unavailable, h.Pool.RenewLease(Token(id), 1, 1000));
                DbResult<long> save = h.Pool.Save(Token(id), 1, new SaveSet(), 1, 1000);
                Assert.AreEqual(DbStatus.Unavailable, save.Status);
                DbUnavailableException fast = Assert.Throws<DbUnavailableException>(() => h.Pool.Audit("x", id, "", "srv", "d", 1));
                Assert.IsFalse(fast.OutcomeUnknown);
                StringAssert.Contains("circuit", fast.Message);
                Assert.AreEqual(3, reached, "nothing reached the broken connection while the breaker was open");
                Assert.AreEqual(3, h.Pool.Stats().RejectedByBreaker[lane]);
                // other lanes are not affected
                h.Pool.Audit("ok", h.IdOn(0), "", "srv", "d", 1);
                Assert.AreEqual(BreakerState.Closed, h.Pool.GetBreakerState(0));
                // the cool-down ends: half open; the probe fails: open again
                h.AdvanceClock(5_001);
                Assert.Throws<DbUnavailableException>(() => h.Pool.Audit("probe-1", id, "", "srv", "d", 1));
                Assert.AreEqual(4, reached, "exactly one probe went through");
                Assert.AreEqual(BreakerState.Open, h.Pool.GetBreakerState(lane));
                Assert.AreEqual(2, h.Pool.Stats().BreakerOpens[lane]);
                // the connection comes back: the next probe succeeds and closes it
                broken = false;
                Assert.Throws<DbUnavailableException>(() => h.Pool.Audit("still-open", id, "", "srv", "d", 1), "still inside the new cool-down");
                h.AdvanceClock(5_001);
                h.Pool.Audit("probe-2", id, "", "srv", "d", 1);
                Assert.AreEqual(BreakerState.Closed, h.Pool.GetBreakerState(lane));
                h.Pool.Audit("normal", id, "", "srv", "d", 1);
                Assert.AreEqual(DbStatus.NotFound, h.Pool.RenewLease(Token(id), 1, 1000), "a normal answer again");
            }
        }

        [Test]
        public void WhileAProbeIsInFlight_OtherCallsOfThatLaneFailFast()
        {
            using (var h = new Harness(o => { o.BreakerFailures = 1; o.BreakerOpenMs = 1_000; }))
            {
                int lane = 1;
                string id = h.IdOn(lane), id2 = h.IdOn(lane, 1);
                bool broken = true;
                h.Lanes[lane].FailPoint = where => { if (where == "wal.begin" && broken) throw new DbUnavailableException("injected"); };
                Assert.Throws<DbUnavailableException>(() => h.Pool.Audit("x", id, "", "srv", "d", 1));
                Assert.AreEqual(BreakerState.Open, h.Pool.GetBreakerState(lane));
                broken = false;
                h.AdvanceClock(1_001);
                (ManualResetEventSlim release, ManualResetEventSlim running) = h.BlockNextCommit(lane);
                Task probe = Task.Run(() => h.Pool.Audit("probe", id, "", "srv", "d", 1));
                Assert.IsTrue(running.Wait(10_000), "the probe is running");
                Assert.AreEqual(BreakerState.HalfOpen, h.Pool.GetBreakerState(lane));
                DbUnavailableException e = Assert.Throws<DbUnavailableException>(() => h.Pool.Audit("second", id2, "", "srv", "d", 1));
                StringAssert.Contains("probed", e.Message);
                Assert.AreEqual(DbStatus.Unavailable, h.Pool.RenewLease(Token(id2), 1, 1));
                release.Set();
                Assert.IsTrue(probe.Wait(10_000));
                Assert.AreEqual(BreakerState.Closed, h.Pool.GetBreakerState(lane));
            }
        }

        [Test]
        public void ADeadlineThatPasses_CountsAsAFailure_SoAStuckLaneOpensItsBreaker()
        {
            using (var h = new Harness(o => { o.OpDeadlineMs = 150; o.BreakerFailures = 2; o.BreakerOpenMs = 60_000; }))
            {
                int lane = 0;
                (ManualResetEventSlim release, ManualResetEventSlim running) = h.BlockNextCommit(lane);
                Assert.Throws<DbUnavailableException>(() => h.Pool.Audit("stuck", h.IdOn(lane), "", "srv", "d", 1));   // running, then out of time
                Assert.Throws<DbUnavailableException>(() => h.Pool.Audit("behind", h.IdOn(lane, 1), "", "srv", "d", 1));   // queued behind it, out of time
                Assert.AreEqual(BreakerState.Open, h.Pool.GetBreakerState(lane), "callers now fail at once instead of queueing behind a stuck connection");
                var sw = System.Diagnostics.Stopwatch.StartNew();
                Assert.AreEqual(DbStatus.Unavailable, h.Pool.RenewLease(Token(h.IdOn(lane, 2)), 1, 1));
                Assert.Less(sw.ElapsedMilliseconds, 100);
                release.Set();
            }
        }

        // ------------------------------------------------------------------ bounded queues
        [Test]
        public void ACallerThatHasTooManyCallsWaiting_IsThrottled_AtOnce_OthersAreNot()
        {
            using (var h = new Harness(o => o.MaxQueuedPerCaller = 2))
            {
                int lane = 3;
                string blocker = h.IdOn(lane);
                (ManualResetEventSlim release, ManualResetEventSlim running) = h.BlockNextCommit(lane);
                PooledCharacterDatabase a = h.Pool.ForCaller("node-a"), b = h.Pool.ForCaller("node-b");
                Task stuck = Task.Run(() => b.Audit("blocker", blocker, "", "srv", "d", 1));
                Assert.IsTrue(running.Wait(10_000));
                var waiting = new List<Task>();
                for (int i = 0; i < 2; i++)
                {
                    string id = h.IdOn(lane, 1 + i);
                    waiting.Add(Task.Run(() => a.RenewLease(Token(id), 1, 1000)));
                }
                Eventually(() => h.Pool.Stats().Queued[lane] == 2, "node-a has two calls waiting");
                var sw = System.Diagnostics.Stopwatch.StartNew();
                string extra = h.IdOn(lane, 5);
                Assert.AreEqual(DbStatus.Throttled, a.RenewLease(Token(extra), 1, 1000), "a status call is answered Throttled, not queued");
                Assert.AreEqual(DbStatus.Throttled, a.Release(Token(extra), 1, null, 1));
                Assert.AreEqual(DbStatus.Throttled, a.Save(Token(extra), 1, new SaveSet(), 1, 1).Status);
                Assert.Throws<DbThrottledException>(() => a.GetCharacter(extra), "a read has no status to carry it: an exception that says it was never executed");
                DbThrottledException t = Assert.Throws<DbThrottledException>(() => a.Audit("x", extra, "", "srv", "d", 1));
                Assert.IsFalse(t.OutcomeUnknown);
                Assert.IsInstanceOf<DbUnavailableException>(t);
                Assert.Less(sw.ElapsedMilliseconds, 1_000, "refused without waiting");
                Assert.AreEqual(5, h.Pool.Stats().RejectedByQueue[lane]);
                // node-b is under its own bound
                Task other = Task.Run(() => b.RenewLease(Token(h.IdOn(lane, 6)), 1, 1000));
                Eventually(() => h.Pool.Stats().Queued[lane] == 3, "node-b's call is queued");
                release.Set();
                Assert.IsTrue(stuck.Wait(10_000));
                Assert.IsTrue(Task.WaitAll(waiting.Concat(new[] { other }).ToArray(), 10_000));
                Eventually(() => h.Pool.Stats().Queued[lane] == 0, "drained");
                Assert.AreEqual(DbStatus.NotFound, a.RenewLease(Token(h.IdOn(lane, 7)), 1, 1000), "node-a is served again");
            }
        }

        [Test]
        public void ALaneWhoseQueueIsFull_ThrottlesEveryone()
        {
            using (var h = new Harness(o => { o.MaxQueuedPerLane = 3; o.MaxQueuedPerCaller = 100; }))
            {
                int lane = 1;
                (ManualResetEventSlim release, ManualResetEventSlim running) = h.BlockNextCommit(lane);
                Task stuck = Task.Run(() => h.Pool.Audit("blocker", h.IdOn(lane), "", "srv", "d", 1));
                Assert.IsTrue(running.Wait(10_000));
                var queued = new List<Task>();
                for (int i = 0; i < 3; i++)
                {
                    string id = h.IdOn(lane, 1 + i);
                    PooledCharacterDatabase caller = h.Pool.ForCaller("c" + i);
                    queued.Add(Task.Run(() => caller.RenewLease(Token(id), 1, 1)));
                }
                Eventually(() => h.Pool.Stats().Queued[lane] == 3, "the lane's queue is full");
                Assert.AreEqual(DbStatus.Throttled, h.Pool.ForCaller("late").RenewLease(Token(h.IdOn(lane, 9)), 1, 1));
                release.Set();
                Assert.IsTrue(Task.WaitAll(queued.ToArray(), 10_000));
                Assert.IsTrue(stuck.Wait(10_000));
            }
        }

        // ------------------------------------------------------------------ priorities and fairness
        [Test]
        public void WhenALaneIsBusy_RenewalsRunFirst_ThenSaves_ThenLogins_ThenOperatorWork()
        {
            using (var h = new Harness())
            {
                int lane = 2;
                (ManualResetEventSlim release, ManualResetEventSlim running) = h.BlockNextCommit(lane);
                Task stuck = Task.Run(() => h.Pool.Audit("blocker", h.IdOn(lane), "", "srv", "d", 1));
                Assert.IsTrue(running.Wait(10_000));
                var tasks = new List<Task> { stuck };
                int queued = 0;
                Action<Action> enqueue = call =>
                {
                    int target = ++queued;
                    tasks.Add(Task.Run(call));
                    Eventually(() => h.Pool.Stats().Queued[lane] == target, "call " + target + " is queued");
                };
                // enqueued in the WORST order: operator work first, renewals last
                enqueue(() => h.Pool.ReadAudit(5, h.IdOn(lane, 1)));
                enqueue(() => h.Pool.GetCharacter(h.IdOn(lane, 2)));
                enqueue(() => h.Pool.Save(Token(h.IdOn(lane, 3)), 1, new SaveSet(), 1, 1));
                enqueue(() => h.Pool.RenewLease(Token(h.IdOn(lane, 4)), 1, 1));
                release.Set();
                Assert.IsTrue(Task.WaitAll(tasks.ToArray(), 10_000));
                CollectionAssert.AreEqual(new[] { "Audit", "RenewLease", "Save", "GetCharacter", "ReadAudit" }, h.Ran(lane), "the order the lane RAN them in");
            }
        }

        [Test]
        public void AWaitingCall_AgesUpward_SoOperatorWorkIsNotStarvedForEver()
        {
            using (var h = new Harness(o => o.AgingStepMs = 2_000))
            {
                int lane = 0;
                (ManualResetEventSlim release, ManualResetEventSlim running) = h.BlockNextCommit(lane);
                Task stuck = Task.Run(() => h.Pool.Audit("blocker", h.IdOn(lane), "", "srv", "d", 1));
                Assert.IsTrue(running.Wait(10_000));
                var tasks = new List<Task> { stuck };
                tasks.Add(Task.Run(() => h.Pool.ReadAudit(5, h.IdOn(lane, 1))));
                Eventually(() => h.Pool.Stats().Queued[lane] == 1, "the operator call waits");
                h.AdvanceClock(10_000);   // five aging steps: an operator call is worth a renewal now
                tasks.Add(Task.Run(() => h.Pool.RenewLease(Token(h.IdOn(lane, 2)), 1, 1)));
                Eventually(() => h.Pool.Stats().Queued[lane] == 2, "the renewal waits");
                release.Set();
                Assert.IsTrue(Task.WaitAll(tasks.ToArray(), 10_000));
                CollectionAssert.AreEqual(new[] { "Audit", "ReadAudit", "RenewLease" }, h.Ran(lane), "they rank alike now, so the older call goes first");
            }
        }

        [Test]
        public void WithinAClass_CallersAreServedRoundRobin_AChattyCallerDoesNotStarveAQuietOne()
        {
            using (var h = new Harness(o => o.MaxQueuedPerCaller = 50))
            {
                int lane = 1;
                (ManualResetEventSlim release, ManualResetEventSlim running) = h.BlockNextCommit(lane);
                Task stuck = Task.Run(() => h.Pool.Audit("blocker", h.IdOn(lane), "", "srv", "d", 1));
                Assert.IsTrue(running.Wait(10_000));
                PooledCharacterDatabase chatty = h.Pool.ForCaller("chatty"), quiet = h.Pool.ForCaller("quiet");
                var tasks = new List<Task> { stuck };
                int queued = 0;
                for (int i = 0; i < 6; i++)
                {
                    int n = i;
                    int target = ++queued;
                    tasks.Add(Task.Run(() => chatty.RenewLease(Token(h.IdOn(lane, 10 + n)), 1, 1)));
                    Eventually(() => h.Pool.Stats().Queued[lane] == target, "chatty " + n);
                }
                for (int i = 0; i < 2; i++)
                {
                    int n = i;
                    int target = ++queued;
                    tasks.Add(Task.Run(() => quiet.RenewLease(Token(h.IdOn(lane, 30 + n)), 1, 1)));
                    Eventually(() => h.Pool.Stats().Queued[lane] == target, "quiet " + n);
                }
                release.Set();
                Assert.IsTrue(Task.WaitAll(tasks.ToArray(), 10_000));
                string[] done = h.Calls.Where(c => c.Lane == lane && c.Operation == "RenewLease").Select(c => c.Caller).ToArray();
                Assert.AreEqual(8, done.Length);
                int lastQuiet = Array.LastIndexOf(done, "quiet");
                Assert.LessOrEqual(lastQuiet, 3, "the quiet caller's two calls were served among the first four, not after all six of the chatty one: " + string.Join(",", done));
            }
        }

        // ------------------------------------------------------------------ contention
        [Test]
        public void ManyThreadsHammeringTheLanes_NothingIsLost_NothingRunsTwice_NobodyDeadlocks()
        {
            using (var h = new Harness(o => { o.OpDeadlineMs = 60_000; o.MaxQueuedPerCaller = 1000; o.MaxQueuedPerLane = 10_000; }, 4))
            {
                const int threads = 12, perThread = 150;
                var ids = Enumerable.Range(0, 60).Select(i => "hot-" + i).ToArray();
                var expected = new ConcurrentDictionary<string, int>();
                var failures = new ConcurrentQueue<string>();
                Task[] tasks = Enumerable.Range(0, threads).Select(t => Task.Run(() =>
                {
                    PooledCharacterDatabase view = h.Pool.ForCaller("node-" + (t % 4));
                    var rng = new Random(t);
                    for (int i = 0; i < perThread; i++)
                    {
                        string id = ids[rng.Next(ids.Length)];
                        try
                        {
                            view.Audit("hammer", id, "", "t" + t, "n" + i, 1000 + i);
                            expected.AddOrUpdate(id, 1, (k, v) => v + 1);
                            if (i % 7 == 0)
                                view.RenewLease(Token(id), 1, 1);
                            if (i % 11 == 0)
                                view.GetCharacter(id);
                        }
                        catch (Exception e)
                        {
                            failures.Enqueue(e.GetType().Name + ": " + e.Message);
                        }
                    }
                })).ToArray();
                Assert.IsTrue(Task.WaitAll(tasks, 120_000), "all threads finished");
                CollectionAssert.IsEmpty(failures.Take(5));
                // every line landed once, on the lane of its character, and only there
                int total = 0;
                foreach (string id in ids)
                {
                    int lane = h.Pool.LaneOf(id);
                    int count = h.Lanes[lane].ReadAudit(100_000, id).Count(e => e.Kind == "hammer");
                    Assert.AreEqual(expected.TryGetValue(id, out int want) ? want : 0, count, id + " on lane " + lane);
                    total += count;
                    for (int other = 0; other < h.Lanes.Count; other++)
                        if (other != lane)
                            Assert.AreEqual(0, h.Lanes[other].ReadAudit(10, id).Count, id + " must not be on lane " + other);
                }
                Assert.AreEqual(threads * perThread, total);
                PoolStats stats = h.Pool.Stats();
                Assert.GreaterOrEqual(stats.TotalExecuted(), total);
                foreach (BreakerState s in stats.Breakers)
                    Assert.AreEqual(BreakerState.Closed, s);
            }
        }

        // ------------------------------------------------------------------ closing
        [Test]
        public void ClosingThePool_FailsWhatIsWaiting_AndRefusesNewCalls()
        {
            var h = new Harness();
            try
            {
                int lane = 1;
                (ManualResetEventSlim release, ManualResetEventSlim running) = h.BlockNextCommit(lane);
                Task stuck = Task.Run(() => { try { h.Pool.Audit("blocker", h.IdOn(lane), "", "srv", "d", 1); } catch (Exception) { } });
                Assert.IsTrue(running.Wait(10_000));
                Task waiting = Task.Run(() => Assert.Throws<DbUnavailableException>(() => h.Pool.Audit("w", h.IdOn(lane, 1), "", "srv", "d", 1)));
                Eventually(() => h.Pool.Stats().Queued[lane] == 1, "a call is waiting");
                Task closing = Task.Run(() => h.Pool.Dispose());
                Assert.IsTrue(waiting.Wait(10_000), "the waiting call was failed, not left hanging");
                release.Set();
                Assert.IsTrue(closing.Wait(15_000), "the pool closed once the running call finished");
                Assert.IsTrue(stuck.Wait(10_000));
                Assert.Throws<ObjectDisposedException>(() => h.Pool.Audit("late", h.IdOn(0), "", "srv", "d", 1));
                h.Pool.Dispose();   // twice is fine
            }
            finally
            {
                h.Dispose();
            }
        }

        // ------------------------------------------------------------------ the pool under a real SessionManager
        private static Dictionary<string, string> Sections(params string[] pairs)
        {
            var d = new Dictionary<string, string>();
            for (int i = 0; i + 1 < pairs.Length; i += 2)
                d[pairs[i]] = pairs[i + 1];
            return d;
        }

        /// <summary>A game server (the real SessionManager) whose database is a view of the pool.</summary>
        private sealed class SessionRig
        {
            public readonly ManualClock Clock = new ManualClock();
            public readonly PersistenceOptions Options = new PersistenceOptions();
            public readonly PooledCharacterDatabase View;
            public readonly SessionManager Server;
            public readonly AccountRecord Account;

            public SessionRig(PooledCharacterDatabase pool, string serverId = "srv-1")
            {
                View = pool.ForCaller(serverId);
                Server = new SessionManager(View, serverId, Clock, Options);
                DbResult<AccountRecord> a = View.CreateAccount("alice", "hash", Clock.NowMs);
                Assert.AreEqual(DbStatus.Ok, a.Status, a.ToString());
                Account = a.Value;
            }

            public CharacterRecord NewChar(string name)
            {
                DbResult<CharacterRecord> r = View.CreateCharacter(Account.Id, name, Sections("inventory", "{}"), 0, Clock.NowMs);
                Assert.AreEqual(DbStatus.Ok, r.Status, r.ToString());
                return r.Value;
            }

            public LiveCharacter Open(CharacterRecord c)
            {
                OpenResult o = Server.Open(Account.Id, c.Id, RealmIds.City);
                Assert.AreEqual(DbStatus.Ok, o.Status, o.Message);
                return o.Session;
            }
        }

        [Test]
        public void ShedLoad_NeverEndsASession_AndEverythingComesBackByItself()
        {
            using (var h = new Harness(o => { o.MaxQueuedPerCaller = 1; o.OpDeadlineMs = 8_000; o.BreakerFailures = 1000; }, 1))
            {
                var rig = new SessionRig(h.Pool);
                new PoolOptions { OpDeadlineMs = 8_000 }.Validate(rig.Options.RenewIntervalMs);   // the rule the numbers must keep: the deadline is shorter than the renew interval
                CharacterRecord c = rig.NewChar("Aria"), other = rig.NewChar("Bryn");
                LiveCharacter s = rig.Open(c);
                long v0 = s.Version;

                // the lane is held by somebody else's slow commit, and this server already has one call waiting: its next calls are SHED
                (ManualResetEventSlim release, ManualResetEventSlim running) = h.BlockNextCommit(0);
                Task slow = Task.Run(() => h.Pool.ForCaller("other-node").Audit("slow", "x", "", "other", "d", 1));
                Assert.IsTrue(running.Wait(10_000));
                Task waiting = Task.Run(() => rig.View.GetCharacterHeader(c.Id));
                Eventually(() => h.Pool.Stats().Queued[0] == 1, "this server's one slot is taken");

                SaveOutcome shed = rig.Server.Save(s, Sections("inventory", "{\"n\":2}"));
                Assert.AreEqual(DbStatus.Throttled, shed.Status, shed.Message);
                Assert.AreEqual(SessionState.Active, s.State, "shed load says nothing about the lease");
                rig.Clock.Advance(rig.Options.RenewIntervalMs + 1);
                rig.Server.Pump();   // the renewal is shed too
                Assert.AreEqual(SessionState.Active, s.State);
                OpenResult shedOpen = rig.Server.Open(rig.Account.Id, other.Id, RealmIds.City);
                Assert.AreEqual(DbStatus.Throttled, shedOpen.Status, shedOpen.Message);
                Assert.IsNull(shedOpen.Session);
                Assert.AreEqual(1, rig.Server.Sessions().Count);
                SaveOutcome closeShed = rig.Server.Close(s, Sections("inventory", "{\"n\":3}"));
                Assert.AreEqual(DbStatus.Throttled, closeShed.Status, closeShed.Message);
                Assert.AreEqual(SessionState.Closing, s.State, "a logout is never dropped: it stays, and is retried");
                Assert.AreEqual(4, h.Pool.Stats().RejectedByQueue[0], "a save, a renewal, an open and a release were shed");

                release.Set();
                Assert.IsTrue(slow.Wait(10_000));
                Assert.IsTrue(waiting.Wait(10_000));
                Eventually(() => h.Pool.Stats().Queued[0] == 0, "drained");
                // nothing was lost on the way: the next pump (after the back-off every refusal now gets: a refused logout is no longer retried at the very same instant) stores the logout
                rig.Clock.Advance(rig.Options.BackoffMaxMs + 1);   // (the renewal and the logout were both refused: the back-off has grown, but never beyond its maximum)
                rig.Server.Pump();
                Assert.AreEqual(SessionState.Closed, s.State);
                CharacterRecord stored = rig.View.GetCharacter(c.Id);
                Assert.AreEqual("{\"n\":3}", stored.Section("inventory"));
                Assert.AreEqual(v0 + 1, stored.Version, "stored once");
                Assert.IsNull(stored.Lease, "and released");
                // and the shed open works now
                Assert.AreEqual(DbStatus.Ok, rig.Server.Open(rig.Account.Id, other.Id, RealmIds.City).Status);
            }
        }

        [Test]
        public void AWriteThatRanPastItsDeadline_IsFoundStoredByItsNonce_AndNotWrittenTwice()
        {
            using (var h = new Harness(o => { o.OpDeadlineMs = 300; o.BreakerFailures = 1000; }, 1))
            {
                var rig = new SessionRig(h.Pool);
                CharacterRecord c = rig.NewChar("Aria");
                LiveCharacter s = rig.Open(c);
                long v0 = s.Version;
                (ManualResetEventSlim release, ManualResetEventSlim running) = h.BlockNextCommit(0);
                SaveOutcome unknown = rig.Server.Save(s, Sections("inventory", "{\"n\":1}"));   // the commit is running when the deadline passes
                Assert.IsTrue(running.IsSet);
                Assert.AreEqual(DbStatus.Unavailable, unknown.Status, unknown.Message);
                Assert.AreEqual(SessionState.Active, s.State, "an unanswered write does not end a session");
                release.Set();
                Eventually(() => h.Lanes[0].GetCharacterHeader(c.Id).Version == v0 + 1, "the abandoned write lands");

                // the session does not know that: before it writes anything it looks the previous write up by its nonce
                SaveOutcome next = rig.Server.Save(s, Sections("inventory", "{\"n\":2}"));
                Assert.AreEqual(DbStatus.Ok, next.Status, next.Message);
                CharacterRecord stored = h.Lanes[0].GetCharacter(c.Id);
                Assert.AreEqual(v0 + 2, stored.Version, "the first write once, the second once");
                Assert.AreEqual("{\"n\":2}", stored.Section("inventory"));
                Assert.AreEqual(v0 + 2, s.Version);
            }
        }

        [Test]
        public void ABrokenLane_FailsFast_AndTheSessionKeepsItsState_ThenRecoversWhenTheLaneDoes()
        {
            using (var h = new Harness(o => { o.BreakerFailures = 2; o.BreakerOpenMs = 5_000; }, 1))
            {
                var rig = new SessionRig(h.Pool);
                CharacterRecord c = rig.NewChar("Aria");
                LiveCharacter s = rig.Open(c);
                long v0 = s.Version;
                bool broken = true;
                h.Lanes[0].FailPoint = where => { if (where == "wal.begin" && broken) throw new DbUnavailableException("injected: the connection is gone"); };
                for (int i = 0; i < 2; i++)
                    Assert.AreEqual(DbStatus.Unavailable, rig.Server.Save(s, Sections("inventory", "{\"n\":" + i + "}")).Status);
                Assert.AreEqual(BreakerState.Open, h.Pool.GetBreakerState(0));
                int reached = h.Calls.Count;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                Assert.AreEqual(DbStatus.Unavailable, rig.Server.Save(s, Sections("inventory", "{\"n\":9}")).Status, "answered at once, the connection is not touched");
                Assert.Less(sw.ElapsedMilliseconds, 1_000);
                Assert.AreEqual(reached, h.Calls.Count, "nothing reached the lane while the breaker was open");
                Assert.AreEqual(SessionState.Active, s.State);

                broken = false;
                h.AdvanceClock(5_001);   // the cool-down ends: the next call is the probe
                SaveOutcome ok = rig.Server.Save(s, Sections("inventory", "{\"n\":10}"));
                Assert.AreEqual(DbStatus.Ok, ok.Status, ok.Message);
                Assert.AreEqual(BreakerState.Closed, h.Pool.GetBreakerState(0));
                Assert.AreEqual(v0 + 1, rig.View.GetCharacter(c.Id).Version, "the failed saves left nothing behind");
            }
        }

        // ------------------------------------------------------------------ real connections to one database
        private static string TempSqlite() => Path.Combine(Path.GetTempPath(), "sm-pool-sqlite-" + Guid.NewGuid().ToString("N") + ".db");

        private static SqlOptions SqliteOptions(string file) => new SqlOptions { Dialect = SqlDialectKind.Sqlite, ConnectionString = "Data Source=" + file };

        private static void DeleteSqlite(string file)
        {
            foreach (string f in new[] { file, file + "-wal", file + "-shm" })
                try { if (File.Exists(f)) File.Delete(f); } catch (Exception) { }
        }

        // distinct names under the skeleton too: no i, l, o, s (look-alikes of each other or of digits) in the alphabet
        private const string NameLetters = "abcdefghjkmnpqrtuvwxyz";
        private static string LetterName(int i) => "Hero" + NameLetters[i % NameLetters.Length] + NameLetters[i / NameLetters.Length % NameLetters.Length];

        private static void RequireSqlite()
        {
            if (!SqlCharacterDatabase.IsDriverAvailable(SqlDialectKind.Sqlite))
                Assert.Ignore("No SQLite driver (Microsoft.Data.Sqlite or Mono.Data.Sqlite) is installed.");
        }

        [Test]
        public void AStaleHub_IsDeniedOnEveryLane_AndTheNewestHubGrantsOnEveryLane()
        {
            RequireSqlite();
            string file = TempSqlite();
            SqlOptions opts = SqliteOptions(file);
            try
            {
                using (new SqlCharacterDatabase(opts)) { }   // the schema is made once, before the lanes open
                using (var pool = new PooledCharacterDatabase(i => new SqlCharacterDatabase(opts), new PoolOptions { Lanes = 4, OpDeadlineMs = 20_000, BreakerJitterMs = 0 }))
                using (var other = new SqlCharacterDatabase(opts))
                {
                    Assert.AreEqual(1, pool.ClaimHubEpoch(1000), "claimed through lane 0, bound on every lane");
                    DbResult<AccountRecord> account = pool.CreateAccount("alice", "hash", 1000);
                    Assert.AreEqual(DbStatus.Ok, account.Status, account.ToString());
                    long generation = pool.RegisterHost("city-1", 1000);
                    var host = new HostRef("city-1", generation, "city");
                    var byLane = new Dictionary<int, CharacterRecord>();
                    for (int i = 0; i < 400 && byLane.Count < 4; i++)
                    {
                        DbResult<CharacterRecord> r = pool.CreateCharacter(account.Value.Id, LetterName(i), null, 0, 1000);
                        Assert.AreEqual(DbStatus.Ok, r.Status, r.ToString());
                        int lane = pool.LaneOf(r.Value.Id);
                        if (!byLane.ContainsKey(lane))
                            byLane[lane] = r.Value;
                    }
                    Assert.AreEqual(4, byLane.Count, "a character on every lane");

                    Assert.AreEqual(2, other.ClaimHubEpoch(2000), "another hub claims the database");
                    foreach (KeyValuePair<int, CharacterRecord> kv in byLane)
                        Assert.AreEqual(DbStatus.Denied, pool.AcquireLease(kv.Value.Id, account.Value.Id, host, 3000, Ttl).Status, "lane " + kv.Key + ": a stale hub grants nothing");
                    Assert.Throws<DbUnavailableException>(() => pool.RegisterHost("city-2", 3000));

                    Assert.AreEqual(3, pool.ClaimHubEpoch(4000), "the pool claims it back");
                    foreach (KeyValuePair<int, CharacterRecord> kv in byLane)
                    {
                        DbResult<LeaseGrant> g = pool.AcquireLease(kv.Value.Id, account.Value.Id, host, 5000, Ttl);
                        Assert.AreEqual(DbStatus.Ok, g.Status, "lane " + kv.Key + ": " + g);
                    }
                    Assert.AreEqual(DbStatus.Denied, other.AcquireLease(byLane[0].Id, account.Value.Id, host, 6000, Ttl).Status, "and the other hub is the stale one now");
                }
            }
            finally
            {
                DeleteSqlite(file);
            }
        }

        [Test]
        public void ADeniedGrant_FromAStaleHub_IsNotASessionLoss_AndTheLeasesItHoldsGoOn()
        {
            RequireSqlite();
            string file = TempSqlite();
            SqlOptions opts = SqliteOptions(file);
            try
            {
                using (new SqlCharacterDatabase(opts)) { }
                using (var pool = new PooledCharacterDatabase(i => new SqlCharacterDatabase(opts), new PoolOptions { Lanes = 3, OpDeadlineMs = 20_000, BreakerJitterMs = 0 }))
                using (var other = new SqlCharacterDatabase(opts))
                {
                    Assert.AreEqual(1, pool.ClaimHubEpoch(1000));
                    var rig = new SessionRig(pool);
                    CharacterRecord c1 = rig.NewChar("Aria"), c2 = rig.NewChar("Bryn");
                    LiveCharacter s1 = rig.Open(c1);
                    long v0 = s1.Version;

                    Assert.AreEqual(2, other.ClaimHubEpoch(2000), "another hub claims the database");
                    OpenResult denied = rig.Server.Open(rig.Account.Id, c2.Id, RealmIds.City);
                    Assert.AreEqual(DbStatus.Denied, denied.Status, denied.Message);
                    Assert.IsNull(denied.Session);
                    Assert.AreEqual(1, rig.Server.Sessions().Count);
                    // a refusal to GRANT says nothing about the session this server already has: saves and renewals are not grants
                    SaveOutcome saved = rig.Server.Save(s1, Sections("inventory", "{\"n\":1}"));
                    Assert.AreEqual(DbStatus.Ok, saved.Status, saved.Message);
                    rig.Clock.Advance(rig.Options.RenewIntervalMs + 1);
                    rig.Server.Pump();
                    Assert.AreEqual(SessionState.Active, s1.State);
                    Assert.AreEqual(v0 + 1, pool.GetCharacter(c1.Id).Version);
                }
            }
            finally
            {
                DeleteSqlite(file);
            }
        }

        [Test]
        public void ASaveManyOfCharactersOnTwoLanes_IsOneTransaction_AllOrNothing()
        {
            RequireSqlite();
            string file = TempSqlite();
            SqlOptions opts = SqliteOptions(file);
            try
            {
                using (new SqlCharacterDatabase(opts)) { }
                using (var pool = new PooledCharacterDatabase(i => new SqlCharacterDatabase(opts), new PoolOptions { Lanes = 4, OpDeadlineMs = 20_000, BreakerJitterMs = 0 }))
                {
                    DbResult<AccountRecord> account = pool.CreateAccount("alice", "hash", 1000);
                    Assert.AreEqual(DbStatus.Ok, account.Status, account.ToString());
                    long generation = pool.RegisterHost("city-1", 1000);
                    var host = new HostRef("city-1", generation, "city");
                    var made = new List<CharacterRecord>();
                    CharacterRecord a = null, b = null;
                    for (int i = 0; i < 400 && b == null; i++)
                    {
                        DbResult<CharacterRecord> r = pool.CreateCharacter(account.Value.Id, LetterName(i), null, 0, 1000);
                        Assert.AreEqual(DbStatus.Ok, r.Status, r.ToString());
                        CharacterRecord other = made.FirstOrDefault(m => pool.LaneOf(m.Id) != pool.LaneOf(r.Value.Id));
                        made.Add(r.Value);
                        if (other != null)
                        {
                            a = other;
                            b = r.Value;
                        }
                    }
                    Assert.IsNotNull(b, "two characters on different lanes");
                    Assert.AreNotEqual(pool.LaneOf(a.Id), pool.LaneOf(b.Id));
                    DbResult<LeaseGrant> ga = pool.AcquireLease(a.Id, account.Value.Id, host, 1000, Ttl);
                    DbResult<LeaseGrant> gb = pool.AcquireLease(b.Id, account.Value.Id, host, 1000, Ttl);
                    Assert.AreEqual(DbStatus.Ok, ga.Status, ga.ToString());
                    Assert.AreEqual(DbStatus.Ok, gb.Status, gb.ToString());

                    Func<string, string, SaveSet> set = (nonce, text) => SaveSet.Of(nonce, new Dictionary<string, string> { { "inventory", text } });
                    var items = new List<SaveItem>
                    {
                        new SaveItem { Token = ga.Value.Token, ExpectedVersion = ga.Value.Record.Version, Set = set("n1", "{\"a\":1}") },
                        new SaveItem { Token = gb.Value.Token, ExpectedVersion = gb.Value.Record.Version, Set = set("n2", "{\"b\":1}") },
                    };
                    DbResult<List<long>> ok = pool.SaveMany(items, 2000, Ttl);
                    Assert.AreEqual(DbStatus.Ok, ok.Status, ok.ToString());
                    Assert.AreEqual(2, ok.Value.Count);

                    // one half is stale: NOTHING is written, not even the good half (one transaction, whatever the lanes)
                    items[0].ExpectedVersion = ok.Value[0];
                    items[0].Set = set("n3", "{\"a\":2}");
                    items[1].ExpectedVersion = ok.Value[1] - 1;
                    items[1].Set = set("n4", "{\"b\":2}");
                    DbResult<List<long>> refused = pool.SaveMany(items, 3000, Ttl);
                    Assert.AreEqual(DbStatus.Conflict, refused.Status, refused.ToString());
                    CharacterRecord ra = pool.GetCharacter(a.Id), rb = pool.GetCharacter(b.Id);
                    Assert.AreEqual(ok.Value[0], ra.Version, "the good half was not written");
                    Assert.AreEqual("{\"a\":1}", ra.Section("inventory"));
                    Assert.AreEqual(ok.Value[1], rb.Version);
                    Assert.AreEqual("{\"b\":1}", rb.Section("inventory"));
                }
            }
            finally
            {
                DeleteSqlite(file);
            }
        }

        [Test]
        public void ManyThreadsThroughThePool_OnOneSqliteFile_EachCharactersVersionCountsExactlyItsOwnSaves()
        {
            RequireSqlite();
            string file = TempSqlite();
            SqlOptions opts = SqliteOptions(file);
            try
            {
                using (new SqlCharacterDatabase(opts)) { }
                using (var pool = new PooledCharacterDatabase(i => new SqlCharacterDatabase(opts), new PoolOptions { Lanes = 3, OpDeadlineMs = 60_000, MaxQueuedPerCaller = 1000, BreakerJitterMs = 0 }))
                {
                    DbResult<AccountRecord> account = pool.CreateAccount("alice", "hash", 1000);
                    Assert.AreEqual(DbStatus.Ok, account.Status, account.ToString());
                    long generation = pool.RegisterHost("city-1", 1000);
                    var host = new HostRef("city-1", generation, "city");
                    const int characters = 9, saves = 25;
                    var grants = new List<LeaseGrant>();
                    for (int i = 0; i < characters; i++)
                    {
                        DbResult<CharacterRecord> c = pool.CreateCharacter(account.Value.Id, LetterName(i), null, 0, 1000);
                        Assert.AreEqual(DbStatus.Ok, c.Status, c.ToString());
                        DbResult<LeaseGrant> g = pool.AcquireLease(c.Value.Id, account.Value.Id, host, 1000, Ttl);
                        Assert.AreEqual(DbStatus.Ok, g.Status, g.ToString());
                        grants.Add(g.Value);
                    }
                    var errors = new ConcurrentQueue<string>();
                    Task[] tasks = grants.Select((grant, index) => Task.Run(() =>
                    {
                        PooledCharacterDatabase view = pool.ForCaller("node-" + (index % 3));
                        long version = grant.Record.Version;
                        for (int s = 0; s < saves; s++)
                        {
                            DbResult<long> r = view.Save(grant.Token, version, SaveSet.Of("c" + index + "-" + s, new Dictionary<string, string> { { "inventory", "{\"n\":" + s + "}" } }), 2000 + s, Ttl);
                            if (r.Status != DbStatus.Ok)
                            {
                                errors.Enqueue(grant.Token.CharacterId + " save " + s + ": " + r);
                                return;
                            }
                            version = r.Value;
                            if (s % 5 == 0)
                                view.RenewLease(grant.Token, 2000 + s, Ttl);
                        }
                    })).ToArray();
                    Assert.IsTrue(Task.WaitAll(tasks, 120_000), "all writers finished");
                    CollectionAssert.IsEmpty(errors.ToArray());
                    foreach (LeaseGrant grant in grants)
                    {
                        CharacterRecord r = pool.GetCharacter(grant.Token.CharacterId);
                        Assert.AreEqual(grant.Record.Version + saves, r.Version, "no lost and no repeated write");
                        Assert.AreEqual("{\"n\":" + (saves - 1) + "}", r.Section("inventory"));
                    }
                }
            }
            finally
            {
                DeleteSqlite(file);
            }
        }
    }

    /// <summary>The table that remembers when each caller was last served: its keys come from callers, so it is bounded and forgets the LEAST recently used key, never everything.</summary>
    public class RecencyTableTests
    {
        [Test]
        public void AFloodOfNewKeys_NeverGrowsTheTable_AndEvictsTheOldestFirst()
        {
            var t = new RecencyTable(8);
            for (int i = 0; i < 1000; i++)
            {
                t.Set("k" + i, i);
                Assert.LessOrEqual(t.Count, 8, "bounded (at " + i + ")");
            }
            Assert.AreEqual(8, t.Count);
            for (int i = 992; i < 1000; i++)
                Assert.IsTrue(t.TryGetValue("k" + i, out long v) && v == i, "the newest eight are there: " + i);
            Assert.IsFalse(t.TryGetValue("k991", out _), "the ninth newest is gone");
        }

        [Test]
        public void AKeyThatKeepsBeingUsed_SurvivesTheFlood_NotEverythingIsForgottenAtOnce()
        {
            var t = new RecencyTable(16);
            t.Set("hot", 1);
            for (int i = 0; i < 500; i++)
            {
                t.Set("cold" + i, i);
                if (i % 5 == 0)
                    t.Set("hot", 1000 + i);
            }
            Assert.IsTrue(t.TryGetValue("hot", out long v), "the hot key is still known");
            Assert.AreEqual(1000 + 495, v);
            Assert.AreEqual(16, t.Count, "the table did not clear itself when it filled");
        }

        [Test]
        public void ANullKey_IsIgnored_AndAMissingKeyIsNotFound()
        {
            var t = new RecencyTable(2);
            t.Set(null, 5);
            Assert.AreEqual(0, t.Count);
            Assert.IsFalse(t.TryGetValue(null, out _));
            Assert.IsFalse(t.TryGetValue("x", out long v));
            Assert.AreEqual(0, v);
        }

        [Test]
        public void AnUpdateOfAKnownKey_DoesNotEvictAnother()
        {
            var t = new RecencyTable(2);
            t.Set("a", 1);
            t.Set("b", 2);
            t.Set("a", 3);
            Assert.AreEqual(2, t.Count);
            Assert.IsTrue(t.TryGetValue("b", out _));
            Assert.IsTrue(t.TryGetValue("a", out long a) && a == 3);
        }
    }
}
#endif
