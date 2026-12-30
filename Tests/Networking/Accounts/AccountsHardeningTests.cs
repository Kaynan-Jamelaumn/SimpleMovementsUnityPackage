#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using GameNet.Accounts;
using GameNet.Diagnostics;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>A registry that remembers every metric name and its value (the real one lives in the telemetry module).</summary>
    internal sealed class TestMetricsRegistry : IMetrics
    {
        private sealed class Cell : ICounter, IGauge, IHistogram
        {
            public double Value;
            public void Inc(double by = 1.0) => Value += by;
            public void Set(double value) => Value = value;
            public void Add(double delta) => Value += delta;
            public void Observe(double value) => Value += value;
        }

        private readonly Dictionary<string, Cell> all = new Dictionary<string, Cell>();

        private Cell Get(string name)
        {
            lock (all)
            {
                if (!all.TryGetValue(name, out Cell c))
                    all[name] = c = new Cell();
                return c;
            }
        }

        public ICounter Counter(string name, string help = "") => Get(name);
        public IGauge Gauge(string name, string help = "") => Get(name);
        public IHistogram Histogram(string name, string help = "", double[] bounds = null) => Get(name);

        public double Value(string name)
        {
            lock (all)
                return all.TryGetValue(name, out Cell c) ? c.Value : 0;
        }

        public List<string> Names()
        {
            lock (all)
                return all.Keys.ToList();
        }
    }

    internal sealed class TestLogSink : ILogSink
    {
        public readonly List<string> Lines = new List<string>();

        public void Write(LogLevel level, string category, string message, IReadOnlyList<KeyValuePair<string, string>> fields)
        {
            lock (Lines)
                Lines.Add(level + "|" + category + "|" + message + "|" + string.Join(",", fields.Select(f => f.Key + "=" + f.Value)));
        }

        public List<string> Snapshot()
        {
            lock (Lines)
                return new List<string>(Lines);
        }
    }

    /// <summary>
    /// A gateway wired to in-memory frames and one manual clock that steps EVERYTHING (limits, deadlines, cookies, budgets). Clients are real <see cref="AccountClient"/>s or raw frame senders.
    /// </summary>
    internal sealed class GatewayRig : IDisposable
    {
        public readonly ManualClock Clock = new ManualClock();
        public readonly ICharacterDatabase Db = LocalFileDatabase.OpenInMemory();
        public readonly AccountService Accounts;
        public readonly ServerIdentity Identity = ServerIdentity.Generate(new DeterministicRandom("gateway-rig-identity"));
        public readonly AccountSettings Settings = new AccountSettings { ServerName = "Rig" };
        public readonly LocalAccountGateway Gateway;
        public readonly AccountHandlerContext Ctx;
        public readonly AccountWorkQueue Work;
        public readonly TestMetricsRegistry Metrics = new TestMetricsRegistry();
        public readonly TestLogSink Sink = new TestLogSink();
        public readonly List<byte[]> ToServer = new List<byte[]>();
        public readonly List<byte[]> ToClient = new List<byte[]>();
        public readonly List<GatewayEvent> Events = new List<GatewayEvent>();
        public readonly Dictionary<long, AccountClient> Clients = new Dictionary<long, AccountClient>();
        public readonly Dictionary<long, Queue<byte[]>> Inbox = new Dictionary<long, Queue<byte[]>>();
        /// <summary>A relay in the middle that may rewrite or drop a frame on its way to the server (null = drop).</summary>
        public Func<long, byte[], byte[]> TamperToServer;

        public GatewayRig(Action<ConnectionGuardOptions> guardTweak = null, Action<AccountHandlerContext> tweak = null, bool inline = true, bool generousHellos = true, AccountPolicy policy = null)
        {
            Accounts = new AccountService(Db, Clock, policy ?? new AccountPolicy { PasswordIterations = PasswordHasher.MinIterations, RegistrationsPerAddressPerHour = 0, RegistrationsPerMinute = 0, HashAttemptsBurst = 0 });
            Work = new AccountWorkQueue(inline);
            Ctx = new AccountHandlerContext
            {
                Db = Db,
                Accounts = Accounts,
                Settings = Settings,
                Responder = new SecureResponder(Identity.Accepted),
                ServerPublicKey = Identity.Current.Public,
                AcceptedPublicKeys = new List<byte[]>(Identity.Accepted.Select(k => k.Public)),
                Work = Work,
                NowMs = () => Clock.NowMs,
                Sink = Sink,
                Metrics = Metrics,
            };
            if (generousHellos)
                Ctx.Hellos = new HelloBudget(10_000, 20_000, 1_000, 1_000, () => Clock.NowMs);
            tweak?.Invoke(Ctx);
            var options = new ConnectionGuardOptions();
            guardTweak?.Invoke(options);
            Gateway = new LocalAccountGateway(Ctx, new ConnectionGuard(options, () => Clock.NowMs, null, Sink, Metrics));
            Gateway.SendToClient += (key, frame) =>
            {
                ToClient.Add(frame);
                if (Clients.TryGetValue(key, out AccountClient c))
                    c.OnFrame(frame);
                else
                {
                    if (!Inbox.TryGetValue(key, out Queue<byte[]> q))
                        Inbox[key] = q = new Queue<byte[]>();
                    q.Enqueue(frame);
                }
            };
            Gateway.Event += e => Events.Add(e);
        }

        public ServerTrust Pinned() => new ServerTrust(new[] { KeyText.Public(Identity.Current.Public) }, false, new MemoryKeyStore());

        /// <summary>A real client, connected and started (with <c>Func&lt;long&gt;</c> time from the manual clock, so its busy-retry can be stepped).</summary>
        public AccountClient Connect(long key, string ip = "10.0.0.1", bool local = false, ServerTrust trust = null)
        {
            var client = new AccountClient("rig", trust ?? Pinned(), new DeterministicRandom("rig-client-" + key), "", () => Clock.NowMs);
            client.Send = f =>
            {
                byte[] g = TamperToServer != null ? TamperToServer(key, f) : f;
                if (g == null)
                    return;
                ToServer.Add(g);
                Gateway.OnClientFrame(key, g);
            };
            Clients[key] = client;
            Gateway.OpenClient(key, ip, local);
            client.Start();
            return client;
        }

        /// <summary>A connection that is opened in the gateway and then driven by hand.</summary>
        public Raw Open(long key, string ip = "10.9.9.9", bool local = false)
        {
            Gateway.OpenClient(key, ip, local);
            return new Raw(this, key);
        }

        public bool Kicked(long key) => Events.Any(e => e.Kind == GatewayEventKind.Kick && e.ConnKey == key);

        public string KickReason(long key) => Events.Where(e => e.Kind == GatewayEventKind.Kick && e.ConnKey == key).Select(e => e.Reason).FirstOrDefault();

        public void Dispose()
        {
            Gateway.Dispose();
            Db.Dispose();
        }

        internal sealed class Raw
        {
            private readonly GatewayRig rig;
            public readonly long Key;
            public SecureSession Session;
            public byte[] Cookie;

            public Raw(GatewayRig rig, long key)
            {
                this.rig = rig;
                Key = key;
            }

            public void Send(byte[] frame) => rig.Gateway.OnClientFrame(Key, frame);

            public List<byte[]> Drain()
            {
                var list = new List<byte[]>();
                if (rig.Inbox.TryGetValue(Key, out Queue<byte[]> q))
                    while (q.Count > 0)
                        list.Add(q.Dequeue());
                return list;
            }

            /// <summary>Sends a first hello, takes the cookie from the answer (null when the answer is not a cookie) and returns that answer.</summary>
            public byte[] FirstHello(byte[] hello)
            {
                Send(hello);
                List<byte[]> answers = Drain();
                Assert.AreEqual(1, answers.Count);
                if (answers[0].Length == SecureChannelProtocol.CookieReplySize && answers[0][0] == SecureChannelProtocol.TypeCookie)
                {
                    Cookie = new byte[SecureChannelProtocol.CookieSize];
                    Buffer.BlockCopy(answers[0], 1, Cookie, 0, Cookie.Length);
                }
                return answers[0];
            }

            /// <summary>The whole handshake: hello, cookie, cookie hello, reply, server info. Leaves <see cref="Session"/> open.</summary>
            public void Handshake(byte[] serverPublic = null)
            {
                var init = new SecureInitiator(serverPublic ?? rig.Identity.Current.Public, null, new DeterministicRandom("raw-handshake-" + Key));
                byte[] hello = init.CreateHello();
                FirstHello(hello);
                Assert.IsNotNull(Cookie);
                Send(SecureChannelProtocol.BuildCookieHello(Cookie, hello));
                List<byte[]> answers = Drain();
                Assert.GreaterOrEqual(answers.Count, 1);
                Assert.IsTrue(init.TryFinish(answers[0], out Session));
                foreach (byte[] extra in answers.Skip(1))
                    Session.TryOpen(extra, null, out _); // the server info
            }

            public void SendSecure(byte[] plain) => Send(Session.Seal(plain));

            public List<byte[]> ReceiveSecure()
            {
                var plains = new List<byte[]>();
                foreach (byte[] f in Drain())
                    if (Session != null && Session.TryOpen(f, null, out byte[] plain))
                        plains.Add(plain);
                return plains;
            }
        }
    }

    /// <summary>
    /// The auth plane: the work queue (dedicated threads, a bounded queue, a budgeted pump), the hashing and handshake gates, the global hash budget, the frame caps by state, the defence levels, and the
    /// metrics and logs of everything that is refused. Plain C#; clocks are injected.
    /// </summary>
    public class AccountsHardeningTests
    {
        // ================================================================== A5: the work queue
        [Test]
        public void TheWorkQueue_RunsOnItsOwnBackgroundThreads_BelowNormalPriority_NeverOnThePool()
        {
            using (var queue = new AccountWorkQueue(false, 3))
            {
                var seen = new System.Collections.Concurrent.ConcurrentDictionary<int, Thread>();
                var gate = new ManualResetEventSlim(false);
                for (int i = 0; i < 6; i++)
                {
                    try
                    {
                        queue.Run(() =>
                        {
                            seen[Thread.CurrentThread.ManagedThreadId] = Thread.CurrentThread;
                            gate.Wait(3000);
                            return 1;
                        }, r => { }, e => Assert.Fail(e.ToString()));
                    }
                    catch (BusyException)
                    {
                        // the queue is as long as the workers are many: the sixth may be refused while the first three have not started yet
                    }
                }
                Assert.IsTrue(SpinWait.SpinUntil(() => seen.Count >= 3, 5000), "three workers started");
                gate.Set();
                Assert.AreEqual(3, seen.Count, "three workers (the number asked for), however much work came");
                foreach (Thread t in seen.Values)
                {
                    Assert.IsTrue(t.IsBackground, "a worker must not keep the process alive");
                    Assert.AreEqual(ThreadPriority.BelowNormal, t.Priority, "a login flood must not take the CPU the game's own threads need");
                    Assert.IsFalse(t.IsThreadPoolThread, "the auth plane owns its threads: the shared pool also serves heartbeats and saves");
                    StringAssert.StartsWith("SM-AccountWorker-", t.Name);
                }
                Assert.AreEqual(3, queue.Workers);
                Assert.AreEqual(3, queue.QueueCapacity, "the queue behind the workers is as long as the workers are many");
                Assert.IsTrue(SpinWait.SpinUntil(() => { queue.Pump(1000, 0); return queue.Pending == 0; }, 5000));
            }
        }

        [Test]
        public void TheWorkQueue_IsBounded_AndRunNeverBlocks_ItThrowsBusyAtOnce()
        {
            using (var queue = new AccountWorkQueue(false, 2, 2))
            {
                var release = new ManualResetEventSlim(false);
                var started = new CountdownEvent(2);
                int applied = 0;
                Action<int> done = r => Interlocked.Increment(ref applied);
                // two workers busy...
                for (int i = 0; i < 2; i++)
                    queue.Run(() =>
                    {
                        started.Signal();
                        release.Wait(10_000);
                        return 1;
                    }, done);
                Assert.IsTrue(started.Wait(5000));
                // ...two waiting (the queue is as long as the workers are many)
                queue.Run(() => 1, done);
                queue.Run(() => 1, done);
                Assert.AreEqual(2, queue.Queued);
                var watch = System.Diagnostics.Stopwatch.StartNew();
                int busy = 0;
                for (int i = 0; i < 1000; i++)
                    try
                    {
                        queue.Run(() => 1, done);
                    }
                    catch (BusyException)
                    {
                        busy++;
                    }
                watch.Stop();
                Assert.AreEqual(1000, busy, "everything beyond workers + queue is refused");
                Assert.Less(watch.ElapsedMilliseconds, 1000, "refusing never waits: a thousand refusals while every worker is busy took " + watch.ElapsedMilliseconds + " ms");
                Assert.AreEqual(4, queue.Pending, "nothing was queued for the refused");
                release.Set();
                Assert.IsTrue(SpinWait.SpinUntil(() => { queue.Pump(100, 0); return Volatile.Read(ref applied) == 4; }, 10_000), "the accepted four all finished");
                queue.Run(() => 1, done); // room again
                Assert.IsTrue(SpinWait.SpinUntil(() => { queue.Pump(100, 0); return Volatile.Read(ref applied) == 5; }, 10_000));
            }
        }

        [Test]
        public void ThePump_HasABudgetPerCall_SoABurstOfFinishedWorkCannotHitchAFrame()
        {
            long frozen = 5_000;
            using (var queue = new AccountWorkQueue(false, 4, 200, () => frozen))
            {
                int applied = 0, worked = 0;
                for (int i = 0; i < 100; i++)
                    queue.Run(() => Interlocked.Increment(ref worked), r => Interlocked.Increment(ref applied));
                Assert.IsTrue(SpinWait.SpinUntil(() => queue.Ready == 100, 10_000), "all hundred pieces of work finished and wait for the pump");
                Assert.AreEqual(0, Volatile.Read(ref applied), "nothing is applied off the pumping thread");
                Assert.AreEqual(10, queue.Pump(10, 0), "a count budget");
                Assert.AreEqual(10, Volatile.Read(ref applied));
                Assert.AreEqual(64, queue.Pump(), "the default budget is 64 completions");
                Assert.AreEqual(26, queue.Pump(int.MaxValue, 0), "the rest, when asked for everything");
                Assert.AreEqual(100, Volatile.Read(ref applied));
                Assert.AreEqual(0, queue.Pump(), "nothing left");
            }
            // a time budget: the clock moves one millisecond every time it is read
            long ticking = 0;
            using (var timed = new AccountWorkQueue(false, 2, 200, () => Interlocked.Increment(ref ticking)))
            {
                int worked = 0, applied = 0;
                for (int i = 0; i < 50; i++)
                    timed.Run(() => Interlocked.Increment(ref worked), r => Interlocked.Increment(ref applied));
                Assert.IsTrue(SpinWait.SpinUntil(() => timed.Ready == 50, 10_000));
                int ran = timed.Pump(1000, 5);
                Assert.That(ran, Is.InRange(3, 6), "about five milliseconds' worth: " + ran);
                Assert.Greater(timed.Pending, 0, "the rest waits for the next call");
                Assert.AreEqual(50 - ran, timed.Pump(int.MaxValue, 0), "0 = no time limit");
                Assert.AreEqual(50, Volatile.Read(ref applied));
            }
        }

        [Test]
        public void Dispose_StopsTheThreads_RefusesNewWork_AndDropsWhatWaited()
        {
            var queue = new AccountWorkQueue(false, 2, 8);
            var release = new ManualResetEventSlim(false);
            var started = new CountdownEvent(2);
            var workers = new System.Collections.Concurrent.ConcurrentBag<Thread>();
            int applied = 0, ranWaiting = 0;
            for (int i = 0; i < 2; i++)
                queue.Run(() =>
                {
                    workers.Add(Thread.CurrentThread);
                    started.Signal();
                    release.Wait(10_000);
                    return 1;
                }, r => Interlocked.Increment(ref applied));
            Assert.IsTrue(started.Wait(5000));
            for (int i = 0; i < 4; i++)
                queue.Run(() => Interlocked.Increment(ref ranWaiting), r => Interlocked.Increment(ref applied));
            var disposer = new Thread(() => queue.Dispose());
            disposer.Start();
            Thread.Sleep(100);
            Assert.IsTrue(disposer.IsAlive, "Dispose waits for the work that is running");
            release.Set(); // the two running pieces of work finish
            Assert.IsTrue(disposer.Join(10_000), "and then returns");
            foreach (Thread t in workers)
                Assert.IsFalse(t.IsAlive, "the worker threads are gone");
            Assert.Throws<BusyException>(() => queue.Run(() => 1, r => { }), "a stopped queue accepts nothing");
            queue.Dispose(); // twice is fine
            queue.Pump(100, 0);
            Assert.AreEqual(0, Volatile.Read(ref ranWaiting), "the work that was still waiting never ran");
            Assert.AreEqual(2, Volatile.Read(ref applied), "the two that were running were applied");
        }

        [Test]
        public void WorkThatThrows_IsDeliveredToFailed_AndNeverTakesAWorkerDown()
        {
            using (var queue = new AccountWorkQueue(false, 1, 8))
            {
                var errors = new List<Exception>();
                int ok = 0;
                for (int i = 0; i < 5; i++)
                {
                    int n = i;
                    queue.Run<int>(() =>
                    {
                        if (n % 2 == 0)
                            throw new InvalidOperationException("boom " + n);
                        return n;
                    }, r => Interlocked.Increment(ref ok), e => errors.Add(e));
                    Assert.IsTrue(SpinWait.SpinUntil(() => { queue.Pump(10, 0); return queue.Pending == 0; }, 5000));
                }
                Assert.AreEqual(3, errors.Count);
                Assert.AreEqual(2, ok, "the single worker survived three exceptions");
            }
            var inline = new AccountWorkQueue(true);
            Exception seen = null;
            inline.Run<int>(() => throw new InvalidOperationException("inline"), r => Assert.Fail(), e => seen = e);
            Assert.IsNotNull(seen, "inline mode reports failures at once, on the caller");
            int result = 0;
            inline.Run(() => 7, r => result = r);
            Assert.AreEqual(7, result);
        }

        [Test]
        public void ManyProducers_AgainstASmallQueue_EveryRequestIsEitherAppliedOrRefused_NeverLost_NeverStuck()
        {
            using (var queue = new AccountWorkQueue(false, 2, 2))
            {
                int applied = 0, refused = 0, submitted = 0;
                var producers = new List<Thread>();
                for (int t = 0; t < 8; t++)
                {
                    var th = new Thread(() =>
                    {
                        for (int i = 0; i < 1500; i++)
                        {
                            Interlocked.Increment(ref submitted);
                            try
                            {
                                queue.Run(() =>
                                {
                                    Thread.SpinWait(200);
                                    return 1;
                                }, r => Interlocked.Increment(ref applied));
                            }
                            catch (BusyException)
                            {
                                Interlocked.Increment(ref refused);
                            }
                        }
                    });
                    producers.Add(th);
                    th.Start();
                }
                var pump = new Thread(() =>
                {
                    while (producers.Any(p => p.IsAlive))
                        queue.Pump(100, 0);
                });
                pump.Start();
                foreach (Thread th in producers)
                    Assert.IsTrue(th.Join(60_000));
                pump.Join(5000);
                Assert.IsTrue(SpinWait.SpinUntil(() => { queue.Pump(100, 0); return queue.Pending == 0; }, 10_000));
                Assert.AreEqual(12_000, submitted);
                Assert.AreEqual(submitted, applied + refused, "no request was lost");
                Assert.Greater(refused, 0, "a small queue refuses under a flood");
                Assert.Greater(applied, 0);
            }
        }

        // ================================================================== A5: gates never park a thread on the server path
        [Test]
        public void TheDefaultHashingGate_HasNoWaitingQueue_AFullGateAnswersAtOnce_AndOnlyOperatorToolsMayWait()
        {
            HashingGate gate = HashingGate.CreateDefault();
            Assert.AreEqual(Math.Max(1, Environment.ProcessorCount / 2), gate.Capacity);
            Assert.AreEqual(HashingGate.DefaultSlots, gate.Capacity);
            var one = new HashingGate(1);
            var inside = new ManualResetEventSlim(false);
            var release = new ManualResetEventSlim(false);
            var holder = new Thread(() => one.TryRun(() =>
            {
                inside.Set();
                release.Wait(10_000);
                return 1;
            }, out int _)) { IsBackground = true };
            holder.Start();
            Assert.IsTrue(inside.Wait(5000));
            Assert.AreEqual(1, one.Running);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < 10_000; i++)
                Assert.IsFalse(one.TryRun(() => 1, out int _));
            watch.Stop();
            Assert.Less(watch.ElapsedMilliseconds, 1000, "ten thousand refusals, none of them waited");
            Assert.AreEqual(0, one.Waiting, "no thread is ever parked");
            Assert.AreEqual(10_000, one.Rejected);
            // an operator tool may wait
            int ran = 0;
            var operatorThread = new Thread(() => one.RunBlocking(() => Interlocked.Increment(ref ran))) { IsBackground = true };
            operatorThread.Start();
            Thread.Sleep(100);
            Assert.AreEqual(0, Volatile.Read(ref ran), "the operator's call is waiting for the slot");
            release.Set();
            Assert.IsTrue(operatorThread.Join(5000));
            Assert.AreEqual(1, Volatile.Read(ref ran));
            Assert.IsTrue(holder.Join(5000));
            Assert.GreaterOrEqual(one.Completed, 2);
            Assert.Greater(one.AverageWorkMs, 0, "the gate knows how long its work takes: that is what a global budget is derived from");
        }

        [Test]
        public void TheContextsGatesAndQueue_CanNoLongerBeNull_AndHaveSafeDefaults()
        {
            var ctx = new AccountHandlerContext();
            Assert.Throws<ArgumentNullException>(() => ctx.Work = null);
            Assert.Throws<ArgumentNullException>(() => ctx.HandshakeGate = null);
            Assert.Throws<ArgumentNullException>(() => ctx.Hellos = null);
            Assert.Throws<ArgumentNullException>(() => ctx.Cookies = null);
            Assert.Throws<ArgumentNullException>(() => ctx.Defense = null);
            Assert.IsNotNull(ctx.HandshakeGate);
            Assert.AreEqual(0, ctx.HandshakeGate.Waiting);
            // no waiting queue on the default handshake gate: occupy every slot and the next handshake is refused at once
            HashingGate gate = ctx.HandshakeGate;
            var inside = new CountdownEvent(gate.Capacity);
            var release = new ManualResetEventSlim(false);
            var holders = new List<Thread>();
            for (int i = 0; i < gate.Capacity; i++)
            {
                var t = new Thread(() => gate.TryRun(() =>
                {
                    inside.Signal();
                    release.Wait(10_000);
                    return 1;
                }, out int _)) { IsBackground = true };
                holders.Add(t);
                t.Start();
            }
            Assert.IsTrue(inside.Wait(5000));
            Assert.IsFalse(gate.TryRun(() => 1, out int _), "refused at once");
            release.Set();
            foreach (Thread t in holders)
                t.Join(5000);
            Assert.IsNotNull(ctx.Work);
            Assert.AreEqual(HashingGate.DefaultSlots, ctx.Work.Workers);
            ctx.Work.Dispose();
            Assert.IsNotNull(ctx.Hellos);
            Assert.Greater(ctx.Hellos.PerSecond, 1);
            Assert.IsNotNull(ctx.Cookies);
            Assert.AreEqual(DefenseLevel.Normal, ctx.Defense.Level);
            // the clocks: the wall clock for the database, the monotonic one for every interval
            Assert.Greater(ctx.NowMs(), 1_600_000_000_000L, "a wall-clock reading (Unix milliseconds)");
            Assert.Less(ctx.MonotonicMs(), 1_000_000_000_000L, "a monotonic reading (milliseconds since the process started)");
            var withManual = new AccountHandlerContext { NowMs = () => 42 };
            Assert.AreEqual(42, withManual.MonotonicMs(), "a test that replaces the one clock steps the whole system");
        }

        // ================================================================== A5: the account service
        [Test]
        public void TheAccountService_AlwaysHasAGate_ThatNeverParksAThread_AndTheOperatorsPathsWait()
        {
            using (IDisposable db = LocalFileDatabase.OpenInMemory())
            {
                var clock = new ManualClock();
                var svc = new AccountService((ICharacterDatabase)db, clock, new AccountPolicy { PasswordIterations = PasswordHasher.MinIterations, RegistrationsPerAddressPerHour = 0, RegistrationsPerMinute = 0, HashAttemptsBurst = 0 });
                Assert.IsNotNull(svc.Policy.Gate, "a policy without a gate gets the default one");
                Assert.AreEqual(HashingGate.DefaultSlots, svc.Policy.Gate.Capacity);
                // occupy every slot: a client's registration and login are told "busy" at once...
                HashingGate gate = svc.Policy.Gate;
                var inside = new CountdownEvent(gate.Capacity);
                var release = new ManualResetEventSlim(false);
                var holders = new List<Thread>();
                for (int i = 0; i < gate.Capacity; i++)
                {
                    var t = new Thread(() => gate.TryRun(() =>
                    {
                        inside.Signal();
                        release.Wait(10_000);
                        return 1;
                    }, out int _)) { IsBackground = true };
                    holders.Add(t);
                    t.Start();
                }
                Assert.IsTrue(inside.Wait(5000));
                var watch = System.Diagnostics.Stopwatch.StartNew();
                AccountResult busy = svc.Register("alice", "long-enough-pass", "1.1.1.1");
                AccountResult busyLogin = svc.Login("alice", "long-enough-pass", "1.1.1.1");
                watch.Stop();
                Assert.IsFalse(busy.Ok);
                StringAssert.Contains("busy", busy.Message);
                Assert.Greater(busy.RetryAfterMs, 0);
                StringAssert.Contains("busy", busyLogin.Message);
                Assert.Less(watch.ElapsedMilliseconds, 500, "a client is never kept waiting for a slot");
                // ...while the operator's tool WAITS for one
                AccountResult made = null;
                var op = new Thread(() => made = svc.CreateByOperator("operatormade", "long-enough-pass")) { IsBackground = true };
                op.Start();
                Thread.Sleep(150);
                Assert.IsNull(made, "the operator's call is waiting");
                release.Set();
                Assert.IsTrue(op.Join(10_000));
                Assert.IsTrue(made.Ok, made.Message);
                foreach (Thread t in holders)
                    t.Join(5000);
                Assert.IsTrue(svc.Login("operatormade", "long-enough-pass", "1.1.1.1").Ok, "free again");
            }
        }

        [Test]
        public void TheGlobalHashBudget_StrangersMayUseAtMostAShareOfTheGate_AndRefusedRequestsStartNoHash()
        {
            using (IDisposable db = LocalFileDatabase.OpenInMemory())
            {
                var clock = new ManualClock();
                var gate = new HashingGate(2);
                var policy = new AccountPolicy
                {
                    PasswordIterations = PasswordHasher.MinIterations, RegistrationsPerAddressPerHour = 0, RegistrationsPerMinute = 0, HashAttemptsBurst = 0,
                    Gate = gate, GlobalHashesPerSecond = 5, GlobalHashBurstSeconds = 2,
                };
                var svc = new AccountService((ICharacterDatabase)db, clock, policy);
                Assert.IsTrue(svc.CreateByOperator("alice", "long-enough-pass").Ok);
                long before = gate.Completed;
                int passed = 0, shed = 0;
                for (int i = 0; i < 60; i++) // sixty different addresses in the same instant: the per-address budget never binds
                {
                    AccountResult r = svc.Login("alice", "long-enough-pass", "10.0.0." + i);
                    if (r.Ok)
                        passed++;
                    else if (r.Message.Contains("busy"))
                    {
                        shed++;
                        Assert.Greater(r.RetryAfterMs, 0);
                    }
                }
                Assert.AreEqual(10, passed, "a burst of two seconds' worth at five a second");
                Assert.AreEqual(50, shed);
                Assert.AreEqual(10, gate.Completed - before, "the refused requests started no hash at all");
                clock.Advance(1000);
                passed = 0;
                for (int i = 0; i < 60; i++)
                    if (svc.Login("alice", "long-enough-pass", "10.1.0." + i).Ok)
                        passed++;
                Assert.AreEqual(5, passed, "five a second afterwards");
                // registrations and password changes draw on the same budget
                clock.Advance(1000);
                int registered = 0;
                for (int i = 0; i < 20; i++)
                    if (svc.Register("newuser" + i, "long-enough-pass", "10.2.0." + i).Ok)
                        registered++;
                Assert.AreEqual(5, registered, "the budget is shared: registrations were refused beyond it too");
            }
        }

        [Test]
        public void TheGlobalHashBudget_IsDerivedFromTheMeasuredCostOfAHash_AtMostEightyPercentOfTheGate()
        {
            var clock = new ManualClock();
            var gate = new HashingGate(2);
            Assert.AreEqual(0.8, new AccountPolicy().GlobalHashShare, 1e-9, "the default share is 80 %");
            var budget = new HashBudget(gate, 0.8, 2.0, 0, () => clock.NowMs);
            Assert.IsTrue(double.IsPositiveInfinity(budget.PerSecond), "nothing has been timed yet: the gate alone bounds it");
            for (int i = 0; i < 100; i++)
                Assert.IsTrue(budget.TryTake());
            // the gate has measured how long a hash takes on this machine: here a hash is said to take 100 ms
            for (int i = 0; i < 80; i++)
                gate.ObserveWorkMs(100);
            Assert.AreEqual(100, gate.AverageWorkMs, 0.5);
            Assert.AreEqual(16, budget.PerSecond, 0.1, "2 slots x 1000 ms / 100 ms = 20 a second at full load; 80 % of it is 16");
            var fresh = new HashBudget(gate, 0.8, 2.0, 0, () => clock.NowMs);
            int passed = 0;
            for (int i = 0; i < 100; i++)
                if (fresh.TryTake())
                    passed++;
            Assert.AreEqual(32, passed, "a burst of two seconds' worth");
            clock.Advance(500);
            passed = 0;
            for (int i = 0; i < 100; i++)
                if (fresh.TryTake())
                    passed++;
            Assert.AreEqual(8, passed, "half a second later: eight more");
            clock.Advance(3_600_000);
            passed = 0;
            for (int i = 0; i < 100; i++)
                if (fresh.TryTake())
                    passed++;
            Assert.AreEqual(32, passed, "never more than the burst, however long it was quiet");
            // a slower machine gets a smaller budget: the same gate, a hash that takes 400 ms
            for (int i = 0; i < 80; i++)
                gate.ObserveWorkMs(400);
            Assert.AreEqual(4, fresh.PerSecond, 0.05);
            // no budget at all when the share is 0, and a fixed budget when one is given
            Assert.IsTrue(double.IsPositiveInfinity(new HashBudget(gate, 0, 2.0, 0, null).PerSecond));
            Assert.AreEqual(7, new HashBudget(gate, 0.8, 2.0, 7, null).PerSecond, 1e-9);
            // the account service wires the policy's share to its own gate
            using (IDisposable db = LocalFileDatabase.OpenInMemory())
            {
                var svc = new AccountService((ICharacterDatabase)db, clock, new AccountPolicy { Gate = gate, PasswordIterations = PasswordHasher.MinIterations });
                Assert.AreEqual(4, svc.GlobalHashBudget.PerSecond, 0.05);
            }
        }

        [Test]
        public void TheAccountServicesLimiters_RunOnTheMonotonicClock_AndOnlyWhatIsPersistedUsesTheWallClock()
        {
            using (ICharacterDatabase db = LocalFileDatabase.OpenInMemory())
            {
                var wall = new ManualClock(1_700_000_000_000L);
                long interval = 1000;
                var svc = new AccountService(db, wall, new AccountPolicy { PasswordIterations = PasswordHasher.MinIterations, RegistrationsPerAddressPerHour = 2, RegistrationsPerMinute = 0, HashAttemptsBurst = 0 }, null, () => interval);
                Assert.IsTrue(svc.Register("one", "long-enough-pass", "1.2.3.4").Ok);
                Assert.IsTrue(svc.Register("two", "long-enough-pass", "1.2.3.4").Ok);
                Assert.IsFalse(svc.Register("three", "long-enough-pass", "1.2.3.4").Ok, "two registrations an hour from one address");
                wall.Advance(10 * 3_600_000L); // the WALL clock jumps ten hours (or somebody sets it): the limiters do not care
                Assert.IsFalse(svc.Register("three", "long-enough-pass", "1.2.3.4").Ok);
                interval += 3_600_000L; // an hour of monotonic time
                AccountResult third = svc.Register("three", "long-enough-pass", "1.2.3.4");
                Assert.IsTrue(third.Ok, third.Message);
                AccountRecord a = db.FindAccountByName("three");
                Assert.IsNotNull(a);
                Assert.AreEqual(wall.NowMs, a.CreatedMs, "what is written to the database is the wall clock");
            }
            // and with no clock at all the throttle is on the monotonic clock
            var throttle = new LoginThrottle();
            object clockField = typeof(LoginThrottle).GetField("clock", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(throttle);
            StringAssert.Contains("Monotonic", clockField.GetType().Name);
            // the system clock handed in explicitly (what the game does) does NOT make the limiters wall-clock based
            using (ICharacterDatabase db = LocalFileDatabase.OpenInMemory())
            {
                var svc = new AccountService(db, SystemClock.Instance, new AccountPolicy { PasswordIterations = PasswordHasher.MinIterations });
                object t = typeof(AccountService).GetField("throttle", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(svc);
                object c = typeof(LoginThrottle).GetField("clock", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(t);
                Assert.AreNotEqual("SystemClock", c.GetType().Name, "the login throttle of a real server must not run on the wall clock");
            }
        }

        [Test]
        public void TheDecoyHash_IsMadeInsideASlot_ByWhoeverNeedsItFirst_WithoutAnyThreadWaitingForALock()
        {
            using (IDisposable db = LocalFileDatabase.OpenInMemory())
            {
                var clock = new ManualClock();
                var gate = new HashingGate(8);
                var svc = new AccountService((ICharacterDatabase)db, clock, new AccountPolicy { PasswordIterations = 2000, RegistrationsPerAddressPerHour = 0, RegistrationsPerMinute = 0, HashAttemptsBurst = 0, Gate = gate });
                int wrong = 0, busy = 0;
                var threads = new List<Thread>();
                for (int t = 0; t < 8; t++)
                {
                    int id = t;
                    var th = new Thread(() =>
                    {
                        AccountResult r = svc.Login("nobody" + id, "long-enough-pass", "10.5.0." + id);
                        if (r.Message.StartsWith("Wrong"))
                            Interlocked.Increment(ref wrong);
                        else
                            Interlocked.Increment(ref busy);
                    });
                    threads.Add(th);
                    th.Start();
                }
                foreach (Thread th in threads)
                    Assert.IsTrue(th.Join(30_000));
                Assert.AreEqual(8, wrong + busy);
                Assert.Greater(wrong, 0);
                Assert.AreEqual(0, gate.Waiting);
            }
        }

        // ================================================================== A6: frame caps by state, on the raw array
        [Test]
        public void BeforeTheChannelIsUp_OnlyThreeFrameSizesAreAllowed_AnythingElseIsAStrikeOfFiveAndAKick_WithoutBeingRead()
        {
            using (var rig = new GatewayRig())
            {
                // CHANGED ON PURPOSE (verification finding V3): a frame of a size this state does not allow that starts like a hello or a key query (an older game's layout) is answered with the one-byte
                // "outdated" and not struck; frames of any other kind (here TypeData at every size, and every frame beyond the largest honest size) are still a strike of 5 and a kick, unanswered.
                int[] bad = { 1, 2, 17, 85, 87, 102, 104, 129, 131, 300, 2048, 5000, 70_000 };
                long key = 1;
                int kicked = 0;
                foreach (int length in bad)
                {
                    GatewayRig.Raw raw = rig.Open(key, "10.20." + key + ".1");
                    var frame = new byte[length];
                    frame[0] = SecureChannelProtocol.TypeData;
                    raw.Send(frame);
                    Assert.IsTrue(rig.Kicked(key), "length " + length);
                    kicked++;
                    Assert.AreEqual(0, raw.Drain().Count, "nothing is answered: the frame was not even looked at");
                    key++;
                }
                Assert.AreEqual(bad.Length, rig.Metrics.Value("sm_gateway_frames_dropped_total{reason=\"oversize\"}"));
                // hello-shaped frames of an unknown size: told to update, once or twice; beyond the largest honest size, or the fourth time, they are struck
                foreach (int length in new[] { 1, 85, 87, 129 })
                {
                    foreach (byte type in new[] { SecureChannelProtocol.TypeHello, SecureChannelProtocol.TypeKeyQuery })
                    {
                        GatewayRig.Raw raw = rig.Open(key, "10.22." + key + ".1");
                        var frame = new byte[length];
                        frame[0] = type;
                        raw.Send(frame);
                        Assert.IsFalse(rig.Kicked(key), "length " + length + " type " + type + ": an old client is not an attacker");
                        CollectionAssert.AreEqual(new[] { SecureChannelProtocol.TypeOutdated }, raw.Drain().Single());
                        key++;
                    }
                }
                GatewayRig.Raw spam = rig.Open(key, "10.23.0.1");
                var oldHello = new byte[85];
                oldHello[0] = SecureChannelProtocol.TypeHello;
                for (int i = 0; i < 3; i++)
                    spam.Send(oldHello);
                Assert.IsFalse(rig.Kicked(key), "three answers");
                rig.Clock.Advance(2000);
                spam.Send(oldHello);
                Assert.IsTrue(rig.Kicked(key), "the fourth: a client is told once; this is a loop");
                key++;
                var huge = new byte[300];
                huge[0] = SecureChannelProtocol.TypeHello;
                GatewayRig.Raw big = rig.Open(key, "10.24.0.1");
                big.Send(huge);
                Assert.IsTrue(rig.Kicked(key), "a hello-shaped frame beyond the largest honest size is not an old client");
                Assert.AreEqual(0, big.Drain().Count);
                // the three sizes that are allowed are answered (a padded key query, a hello, a cookie hello)
                GatewayRig.Raw ok = rig.Open(500, "10.21.0.1");
                ok.Send(SecureChannelProtocol.BuildKeyQuery());
                Assert.AreEqual(1, ok.Drain().Count);
                ok.Send(new byte[SecureChannelProtocol.HelloSize]);
                Assert.IsFalse(rig.Kicked(500), "right size, wrong content: a violation, not an oversize strike");
            }
        }

        [Test]
        public void AfterTheChannelIsUp_ASecureFrameMayBeTwoKiBBeforeLoggingIn_EightKiBAfter_AndMoreIsRefusedBeforeAnyMac()
        {
            using (var rig = new GatewayRig())
            {
                // before logging in: at most 2 KiB (a login or a registration is a few hundred bytes)
                GatewayRig.Raw a = rig.Open(1, "10.30.0.1");
                a.Handshake();
                int channelFailures = (int)rig.Metrics.Value("sm_account_channel_failures_total");
                a.Send(new byte[2048]); // the largest allowed: it gets as far as the MAC, which fails (so the session ends THERE)
                Assert.AreEqual(channelFailures + 1, (int)rig.Metrics.Value("sm_account_channel_failures_total"), "2048 bytes reached the MAC check");
                GatewayRig.Raw b = rig.Open(2, "10.30.0.2");
                b.Handshake();
                channelFailures = (int)rig.Metrics.Value("sm_account_channel_failures_total");
                b.Send(new byte[2049]);
                Assert.IsTrue(rig.Kicked(2));
                Assert.AreEqual("oversized frame", rig.KickReason(2));
                Assert.AreEqual(channelFailures, (int)rig.Metrics.Value("sm_account_channel_failures_total"), "2049 bytes never reached the MAC: a frame this big before login is refused on its length alone");

                // after logging in: 8 KiB
                AccountClient c = rig.Connect(3, "10.30.0.3");
                Assert.IsTrue(c.Register("alice", "long-enough-pass"));
                Assert.AreEqual(ClientPhase.LoggedIn, c.Phase);
                int failures = (int)rig.Metrics.Value("sm_account_channel_failures_total");
                rig.Gateway.OnClientFrame(3, new byte[8193]);
                Assert.IsTrue(rig.Kicked(3));
                Assert.AreEqual(failures, (int)rig.Metrics.Value("sm_account_channel_failures_total"), "no MAC was computed over 8193 bytes");
                // a character of 4,000 characters is an honest frame of about 4 KiB and passes the logged-in cap
                AccountClient d = rig.Connect(4, "10.30.0.4");
                Assert.IsTrue(d.Register("bob", "long-enough-pass"));
                string profile = "{\"x\":\"" + new string('a', 3900) + "\"}";
                Assert.IsTrue(d.CreateCharacter("Bobby", profile));
                Assert.AreEqual("Character created.", d.Message);
            }
        }

        [Test]
        public void MaxPlaintextOfTheChannel_IsEightKiB_SoAFrameStaysUnderHalfOfTheNetworkLibrarysPacketLimit_AndTheStateCapsFitUnderIt()
        {
            // CHANGED DELIBERATELY: this test used to demand 16 KiB ("the channel itself still carries 16 KiB"). The network library (Fish-Net) accepts at most 20,480 bytes in a client packet and the
            // server's own self-check wants TWICE the largest secure frame to fit in it, which 16 KiB frames (32,882 bytes) never could.
            Assert.AreEqual(8 * 1024, SecureChannelProtocol.MaxPlaintext);
            Assert.LessOrEqual(2 * (SecureChannelProtocol.MaxPlaintext + SecureChannelProtocol.DataFrameOverhead), 20_480, "twice the largest frame fits in the library's client packet");
            Assert.AreEqual(2048, AccountSessionHandler.PreLoginFrameCap);
            Assert.AreEqual(8192, AccountSessionHandler.LoggedInFrameCap);
            Assert.Less(AccountSessionHandler.PreLoginFrameCap, AccountSessionHandler.LoggedInFrameCap);
            Assert.LessOrEqual(AccountSessionHandler.LoggedInFrameCap, SecureChannelProtocol.MaxPlaintext + SecureChannelProtocol.DataFrameOverhead, "the gateway never allows more than the channel can carry");
            Assert.AreEqual(AccountSessionHandler.LoggedInFrameCap, AccountLimits.MaxRequestPlaintext + SecureChannelProtocol.DataFrameOverhead, "what a client may seal is exactly what the gateway's cap leaves after the frame's own bytes");
        }

        [Test]
        public void OversizeFramesOfAProvenAddress_AreKicksThatAddUp_ButNoUnprovenSourceCanFrameAVictim()
        {
            using (var rig = new GatewayRig(o => { o.AddressKickWeight = 3; o.AddressBanScore = 9; o.AddressDecayPerSecond = 0; }))
            {
                // a spoofed source claims the victim's address and sends oversized frames from many connections: none completed a round trip
                for (int i = 0; i < 12; i++)
                {
                    long key = 100 + i;
                    GatewayRig.Raw spoofed = rig.Open(key, "203.0.113.50");
                    spoofed.Send(new byte[5000]);
                    Assert.IsTrue(rig.Kicked(key));
                    rig.Gateway.CloseClient(key);
                    rig.Clock.Advance(3000);
                }
                Assert.IsFalse(rig.Gateway.Guard.Bans.IsBanned("203.0.113.50", out _), "the victim is not banned by connections that never proved the address");
                AccountClient victim = rig.Connect(200, "203.0.113.50");
                Assert.AreEqual(ClientPhase.Secure, victim.Phase, "and can connect and log in");
                rig.Gateway.CloseClient(200);
                // the real owner of an address that misbehaves AFTER the handshake is banned after three kicks
                for (int i = 0; i < 3; i++)
                {
                    long key = 300 + i;
                    GatewayRig.Raw real = rig.Open(key, "198.51.100.77");
                    real.Handshake();
                    real.Send(new byte[3000]);
                    Assert.IsTrue(rig.Kicked(key));
                    rig.Gateway.CloseClient(key);
                    rig.Clock.Advance(3000);
                }
                Assert.IsTrue(rig.Gateway.Guard.Bans.IsBanned("198.51.100.77", out _), "proven, not logged in, three kicks");
            }
        }

        // ================================================================== A3 at the gateway: eviction and deadlines
        [Test]
        public void TheGateway_EvictsTheOldestUnprovenConnectionOfTheMostRepresentedAddress_AndTellsTheRelayToDisconnectIt()
        {
            using (var rig = new GatewayRig(o => { o.MaxPreAuthTotal = 4; o.MaxPreAuthPerIp = 3; }))
            {
                for (int i = 1; i <= 3; i++)
                    rig.Open(i, "10.40.0.1");
                rig.Open(4, "10.40.0.2");
                Assert.AreEqual(4, rig.Gateway.ClientCount);
                rig.Open(5, "10.40.0.3"); // an address with nothing here: it gets in, the most represented pays
                Assert.IsTrue(rig.Kicked(1), "the relay is told to disconnect the oldest unproven connection of the address that holds three");
                Assert.AreEqual("evicted", rig.KickReason(1));
                Assert.IsFalse(rig.Kicked(5));
                Assert.AreEqual(4, rig.Gateway.ClientCount);
                Assert.AreEqual(4, rig.Gateway.Guard.PreAuthConnections);
                Assert.AreEqual(1, rig.Metrics.Value("sm_gateway_evicted_total"));
                // an address that already holds connections cannot do that
                rig.Open(6, "10.40.0.1");
                Assert.IsTrue(rig.Kicked(6), "refused: its own address is over the limit of the pool");
            }
        }

        [Test]
        public void ALoggedInConnectionThatIsEntering_HasFortyFiveSeconds_AndOneInTheWorldHasNoDeadline()
        {
            using (var rig = new GatewayRig())
            {
                AccountClient c = rig.Connect(1, "10.50.0.1");
                Assert.IsTrue(c.Register("alice", "long-enough-pass"));
                Assert.IsTrue(c.CreateCharacter("Aria", "{}"));
                string id = c.Characters[0].Id;
                rig.Clock.Advance(2000);
                Assert.IsTrue(c.EnterWorld(id));
                Assert.AreEqual(ClientPhase.Entering, c.Phase);
                rig.Clock.Advance(44_000);
                rig.Gateway.Pump();
                Assert.IsFalse(rig.Kicked(1), "the game server has 45 seconds to open the character");
                rig.Clock.Advance(1500);
                rig.Gateway.Pump();
                Assert.IsTrue(rig.Kicked(1));
                Assert.AreEqual("timeout", rig.KickReason(1));

                AccountClient d = rig.Connect(2, "10.50.0.2");
                Assert.IsTrue(d.Login("alice", "long-enough-pass"));
                rig.Clock.Advance(2000);
                Assert.IsTrue(d.EnterWorld(d.Characters[0].Id));
                rig.Gateway.ReportEnter(2, true, "");
                Assert.AreEqual(ClientPhase.InWorld, d.Phase);
                rig.Clock.Advance(36_000_000);
                rig.Gateway.Pump();
                Assert.IsFalse(rig.Kicked(2), "in the world there is no deadline of the account gateway");
            }
        }

        // ================================================================== A7: defence levels at the gateway
        [Test]
        public void UnderAttack_RegistrationIsClosed_LoginsStillWork_AndTheLevelIsLoggedAndShownInAGauge()
        {
            using (var rig = new GatewayRig())
            {
                Assert.IsTrue(rig.Accounts.CreateByOperator("alice", "long-enough-pass").Ok);
                Assert.AreEqual(DefenseLevel.Normal, rig.Gateway.DefenseLevel);
                Assert.IsTrue(rig.Gateway.SetDefenseLevel(DefenseLevel.UnderAttack, "test: a flood of registrations"));
                Assert.IsFalse(rig.Gateway.SetDefenseLevel(DefenseLevel.UnderAttack), "no change: false");
                Assert.AreEqual(2, rig.Metrics.Value("sm_defense_level"));
                Assert.IsTrue(rig.Sink.Snapshot().Any(l => l.StartsWith("Security|gateway|defense level changed") && l.Contains("to=UnderAttack") && l.Contains("from=Normal") && l.Contains("a flood of registrations")), "logged as a Security event");
                long hashesBefore = rig.Accounts.Policy.Gate.Completed;
                AccountClient c = rig.Connect(1, "10.60.0.1");
                Assert.IsFalse(c.Info.AllowRegistration, "the server tells new clients that registration is closed");
                Assert.IsTrue(c.Register("mallory", "long-enough-pass"));
                Assert.AreEqual(ClientPhase.Secure, c.Phase);
                StringAssert.Contains("cannot be made", c.Message);
                Assert.Greater(c.RetryAfterMs, 0);
                Assert.AreEqual(hashesBefore, rig.Accounts.Policy.Gate.Completed, "no hash was started for the refused registration");
                Assert.IsNull(rig.Db.FindAccountByName("mallory"));
                rig.Clock.Advance(800);
                Assert.IsTrue(c.Login("alice", "long-enough-pass"));
                Assert.AreEqual(ClientPhase.LoggedIn, c.Phase, "people who already have an account keep logging in");
                rig.Gateway.SetDefenseLevel(DefenseLevel.Normal, "over");
                Assert.AreEqual(0, rig.Metrics.Value("sm_defense_level"));
                AccountClient d = rig.Connect(2, "10.60.0.2");
                Assert.IsTrue(d.Register("mallory", "long-enough-pass"));
                Assert.AreEqual(ClientPhase.LoggedIn, d.Phase, "and registration is back");
            }
        }

        [Test]
        public void SettingTheDefenceLevel_IsThreadSafe_AndNeverBreaksTrafficInFlight()
        {
            using (var rig = new GatewayRig())
            {
                int errors = 0;
                var stop = new ManualResetEventSlim(false);
                var setters = new List<Thread>();
                for (int t = 0; t < 4; t++)
                {
                    int seed = t;
                    var th = new Thread(() =>
                    {
                        var rng = new Random(seed);
                        try
                        {
                            while (!stop.IsSet)
                                rig.Gateway.SetDefenseLevel((DefenseLevel)rng.Next(3), "stress");
                        }
                        catch (Exception)
                        {
                            Interlocked.Increment(ref errors);
                        }
                    });
                    setters.Add(th);
                    th.Start();
                }
                for (int i = 0; i < 40; i++)
                {
                    rig.Open(1000 + i, "10.70." + (i / 250) + "." + (i % 250 + 1));
                    rig.Gateway.OnClientFrame(1000 + i, new byte[SecureChannelProtocol.HelloSize]);
                    rig.Gateway.Pump();
                }
                stop.Set();
                foreach (Thread th in setters)
                    Assert.IsTrue(th.Join(10_000));
                Assert.AreEqual(0, errors);
                rig.Gateway.SetDefenseLevel(DefenseLevel.Elevated, "last");
                Assert.AreEqual(DefenseLevel.Elevated, rig.Gateway.DefenseLevel, "the last call wins");
                Assert.AreEqual(1, rig.Metrics.Value("sm_defense_level"));
                Assert.Throws<ArgumentOutOfRangeException>(() => rig.Ctx.Defense.Set((DefenseLevel)7));
            }
        }

        // ================================================================== strikes of the session handler are fractions that decay
        [Test]
        public void TheHandlersStrikes_AreFractions_ElevenDoubleClicksAreFiveAndAHalfPoints_NotEleven()
        {
            using (var rig = new GatewayRig(o => { o.PreLoginFrameBurst = 1000; o.PreLoginFramesPerSecond = 1000; o.PreLoginBytesBurst = 1e9; o.PreLoginBytesPerSecond = 1e9; }))
            {
                GatewayRig.Raw raw = rig.Open(1, "198.51.100.90");
                raw.Handshake();
                raw.SendSecure(AccountCodec.Ping(0)); // the first is fine; the rest come inside the 200 ms minimum interval of a ping: "too fast", half a point each
                for (int i = 1; i <= 11; i++)
                    raw.SendSecure(AccountCodec.Ping((uint)i));
                Assert.IsFalse(rig.Kicked(1), "eleven half points are five and a half: a UI that double-clicks is not a flood (strikes used to be rounded UP: six of them disconnected a player)");
                raw.SendSecure(AccountCodec.Ping(12));
                Assert.IsTrue(rig.Kicked(1), "the twelfth makes six points");
            }
        }

        [Test]
        public void TheHandlersStrikes_Decay_SoALongHonestSessionIsNeverWornDown()
        {
            using (var rig = new GatewayRig(o => { o.LoggedInIdleMs = 100_000_000; o.LoginDeadlineMs = 100_000_000; o.PreLoginFrameBurst = 1000; o.PreLoginFramesPerSecond = 1000; o.PreLoginBytesBurst = 1e9; o.PreLoginBytesPerSecond = 1e9; }))
            {
                GatewayRig.Raw raw = rig.Open(1, "198.51.100.91");
                raw.Handshake();
                for (int i = 0; i < 300; i++)
                {
                    raw.SendSecure(AccountCodec.Ping((uint)i));
                    raw.SendSecure(AccountCodec.Ping((uint)i)); // a double click: half a point
                    rig.Clock.Advance(30_000);                   // half a minute later the half point has been forgiven (0.05 a second)
                    rig.Gateway.Pump();
                    Assert.IsFalse(rig.Kicked(1), "double click " + i);
                }
            }
        }

        // ================================================================== chaos
        [Test]
        public void Chaos_ManyConnectionsGarbageDefenceChangesAndTime_NeverThrows_NoUnprovenPeerGetsMoreThanItSent_AndTheCountsAgreeAtTheEnd()
        {
            using (var rig = new GatewayRig(o => { o.MaxPreAuthTotal = 12; o.MaxPreAuthPerIp = 2; o.MaxConnectionsPerIp = 4; o.MaxPreAuthPerCoarse = 6; o.AddressDecayPerSecond = 0.5; }))
            {
                var rng = new DeterministicRandom("gateway-chaos");
                string[] addresses =
                {
                    "198.51.100.1", "198.51.100.2", "198.51.100.3", "198.51.100.4", "198.51.100.5", "203.0.113.1", "203.0.113.2", "203.0.113.3", "192.0.2.1", "192.0.2.2",
                    "::ffff:198.51.100.1", "[2001:db8:1:1::1]:4000", "2001:db8:1:1::2", "2001:db8:1:2::1", "", "garbage", "127.0.0.1", "::1", "10.0.0.1:99", "10.0.0.2",
                };
                var open = new Dictionary<long, GatewayRig.Raw>();
                var proven = new HashSet<long>();
                long next = 1;
                var b = new byte[6];
                int sentUnproven = 0, checkedReplies = 0;
                for (int step = 0; step < 1500; step++)
                {
                    rng.GetBytes(b);
                    int op = b[0] % 12;
                    var live = open.Keys.Where(k => !rig.Kicked(k)).ToList();
                    long pick = live.Count == 0 ? -1 : live[b[1] % live.Count];
                    switch (op)
                    {
                        case 0:
                        case 1:
                        case 2:
                        {
                            long key = next++;
                            GatewayRig.Raw raw = rig.Open(key, addresses[b[2] % addresses.Length], b[3] % 23 == 0);
                            if (!rig.Kicked(key))
                                open[key] = raw;
                            break;
                        }
                        case 3:
                            if (pick >= 0 && open[pick].Session == null)
                            {
                                try
                                {
                                    open[pick].Handshake();
                                    proven.Add(pick);
                                }
                                catch (AssertionException)
                                {
                                    // the connection may have been evicted or timed out in between: the handshake is allowed to fail, never to throw anything else
                                }
                            }
                            break;
                        case 4:
                        case 5:
                        {
                            if (pick < 0)
                                break;
                            var frame = new byte[b[2] % 3 == 0 ? new[] { 1, 86, 103, 130, 131 }[b[3] % 5] : b[3] * 12];
                            rng.GetBytes(frame);
                            if (frame.Length > 0 && b[4] % 3 == 0)
                                frame[0] = (byte)(b[5] % 9);
                            rig.Inbox.Remove(pick);
                            open[pick].Send(frame);
                            if (!proven.Contains(pick) && open[pick].Session == null)
                            {
                                sentUnproven++;
                                foreach (byte[] reply in open[pick].Drain())
                                {
                                    checkedReplies++;
                                    Assert.LessOrEqual(reply.Length, frame.Length, "an unproven peer sent " + frame.Length + " bytes and got " + reply.Length + " back");
                                }
                            }
                            break;
                        }
                        case 6:
                            if (pick >= 0 && open[pick].Session != null && !open[pick].Session.IsClosed)
                                open[pick].SendSecure(b[2] % 2 == 0 ? AccountCodec.Ping((uint)b[3]) : AccountCodec.Login("name" + b[3] % 4, "pass-" + b[4]));
                            break;
                        case 7:
                            if (pick >= 0)
                            {
                                rig.Gateway.CloseClient(pick);
                                open.Remove(pick);
                            }
                            break;
                        case 8:
                            rig.Clock.Advance(b[2] * 300L);
                            rig.Gateway.Pump();
                            break;
                        case 9:
                            rig.Gateway.SetDefenseLevel((DefenseLevel)(b[2] % 3), "chaos");
                            break;
                        default:
                            rig.Clock.Advance(b[2]);
                            break;
                    }
                }
                Assert.Greater(sentUnproven, 100, "the run exercised unproven peers");
                Assert.Greater(checkedReplies, 0);
                foreach (long key in open.Keys.ToList())
                    rig.Gateway.CloseClient(key);
                rig.Gateway.Pump();
                Assert.AreEqual(0, rig.Gateway.ClientCount, "every handler is gone");
                Assert.AreEqual(0, rig.Gateway.Guard.Connections, "and so is every row of the guard: the two agree");
                Assert.AreEqual(0, rig.Gateway.Guard.PreAuthConnections);
            }
        }

        // ================================================================== A8: metrics and logs
        [Test]
        public void EveryGatewayMetricHasAFixedLabelSet_NeverAnAddressOrAnAccount()
        {
            using (var rig = new GatewayRig(o => { o.MaxPreAuthPerIp = 2; }))
            {
                var rng = new DeterministicRandom("gateway-labels");
                var b = new byte[6];
                for (int i = 0; i < 300; i++)
                {
                    rng.GetBytes(b);
                    string ip = i % 11 == 0 ? "" : b[0] + "." + b[1] + "." + b[2] + "." + b[3];
                    long key = 10_000 + i;
                    GatewayRig.Raw raw = rig.Open(key, ip);
                    if (rig.Kicked(key) && i % 6 >= 3)
                        continue; // refused at the door (an unreadable address's small pool): nothing to drive by hand
                    switch (i % 6)
                    {
                        case 0: raw.Send(new byte[b[4] + 1]); break;                                   // sizes the state does not allow
                        case 1: raw.Send(SecureChannelProtocol.BuildKeyQuery()); break;
                        case 2: raw.Send(new byte[SecureChannelProtocol.HelloSize]); break;           // right size, wrong content
                        case 3: raw.Handshake(); raw.SendSecure(AccountCodec.Login("name" + b[5], "wrong-password-" + b[4])); break;
                        case 4: raw.Handshake(); raw.SendSecure(new byte[] { (byte)(b[3] | 0x40) }); break;
                        default: raw.Handshake(); raw.SendSecure(AccountCodec.Register("acct" + i, "short")); break;
                    }
                    rig.Clock.Advance(b[0] * 10);
                    rig.Gateway.Pump();
                }
                var allowed = new Regex(@"^sm_(guard_(rejected_total\{reason=""[a-z_]+""\}|deadline_total\{reason=""[a-z_]+""\}|frames_dropped_total\{reason=""[a-z_]+""\}|kicks_total|bans_total|evicted_total|unknown_address_total|loopback_claim_total|connections|preauth_connections)"
                    + @"|gateway_(frames_dropped_total\{reason=""[a-z_]+""\}|evicted_total|relay_errors_total)|defense_level"
                    + @"|account_(budget_refused_total\{op=""[a-z_]+""\}|sessions_ended_total\{reason=""[a-z_]+""\}|sessions|registration_refused_total\{reason=""[a-z_]+""\}|violations_total\{reason=""[a-z_]+""\}|hello_total\{result=""[a-z_]+""\}|busy_total\{op=""[a-z_]+""\}|channel_failures_total|handshake_failures_total|handshake_busy_total|login_failures_total|logins_total|redeem_failures_total|amplification_blocked_total"
                    + @"|resumes_total\{result=""[a-z_]+""\}|resume_replays_total|tokens_issued_total|spray_penalties_total|rate_limited_total))$");
                foreach (string name in rig.Metrics.Names())
                    Assert.IsTrue(allowed.IsMatch(name), "a metric name outside the fixed sets: " + name);
                Assert.Greater(rig.Metrics.Names().Count, 8);
                foreach (string name in rig.Metrics.Names())
                    Assert.IsFalse(Regex.IsMatch(name, @"\d+\.\d+\.\d+\.\d+|name\d|acct\d"), "an address or an account leaked into a metric name: " + name);
            }
        }

        [Test]
        public void ALoginWithAGarbageName_IsNeverEchoedIntoTheLog_AValidNameIs_AndAFloodOfThemIsBounded()
        {
            using (var rig = new GatewayRig())
            {
                rig.Accounts.CreateByOperator("realname", "a-long-enough-real-password"); // (verification finding V11: only the name of an account that exists is written as it is)
                AccountClient c = rig.Connect(1, "10.80.0.1");
                string password = "my-real-password-typed-in-the-name-field";
                Assert.IsTrue(c.Login(password + "\n[Security] forged line", "x"));
                rig.Clock.Advance(800);
                Assert.IsTrue(c.Login("realname", "wrong-password"));
                List<string> lines = rig.Sink.Snapshot();
                Assert.IsFalse(lines.Any(l => l.Contains("my-real-password")), "a password typed into the name field must never reach the log");
                Assert.IsFalse(lines.Any(l => l.Contains("forged line")));
                Assert.IsTrue(lines.Any(l => l.Contains("login refused") && l.Contains("account=invalid-name:")), "the log says THAT the name was invalid, and a keyed hash prefix, nothing more");
                Assert.IsTrue(lines.Any(l => l.Contains("login refused") && l.Contains("account=realname")), "the name of an account that EXISTS (the login failed on its password) is logged as it is");
                Assert.IsFalse(lines.Any(l => l.Contains("\n") || l.Contains("\r")));
                // the same garbage twice gives the same tag (so an operator can see it is one thing), another text another tag
                string TagOf(string text) => Regex.Match(text, @"invalid-name:[0-9a-f]{8}").Value;
                rig.Clock.Advance(800);
                c.Login(password + "\n[Security] forged line", "x");
                IEnumerable<string> tags = rig.Sink.Snapshot().Where(l => l.Contains("invalid-name:")).Select(TagOf).Distinct();
                Assert.AreEqual(1, tags.Count());
                // a flood of refused logins from many connections writes at most five lines a second
                for (int i = 0; i < 150; i++)
                {
                    AccountClient f = rig.Connect(100 + i, "10.81." + i + ".1"); // a different /24 each: no connect-rate bucket is shared
                    Assert.AreEqual(ClientPhase.Secure, f.Phase);
                    f.Login("someone" + i, "wrong-" + i);
                }
                int refused = rig.Sink.Snapshot().Count(l => l.Contains("login refused"));
                Assert.LessOrEqual(refused, 3 + 5, "the limiter lets five lines a second through: " + refused);
                Assert.AreEqual(3 + 150, rig.Metrics.Value("sm_account_login_failures_total"), "but every refusal is counted");
            }
        }

        [Test]
        public void AFloodOfBadFrames_BecomesAFewLogLines_AndACounter()
        {
            using (var rig = new GatewayRig(o => { o.MaxPreAuthPerIp = 1000; o.MaxConnectionsPerIp = 1000; o.MaxPreAuthTotal = 100_000; o.ConnectBurstPerAddress = 1e9; o.ConnectPerSecondPerAddress = 1e9; o.ConnectBurstPerCoarse = 1e9; o.ConnectPerSecondPerCoarse = 1e9; o.MaxPreAuthPerCoarse = 100_000; }))
            {
                for (int i = 0; i < 3000; i++)
                {
                    rig.Open(i, "10.90.0.1");
                    rig.Gateway.OnClientFrame(i, new byte[9999]);
                }
                Assert.AreEqual(3000, rig.Metrics.Value("sm_gateway_frames_dropped_total{reason=\"oversize\"}"));
                int oversize = rig.Sink.Snapshot().Count(l => l.Contains("frame of a size the connection's state does not allow"));
                Assert.LessOrEqual(oversize, 5, "five lines in the second, whatever the flood");
            }
        }

        // ================================================================== the gateway's own wiring (found by mutation testing: these lines of the gateway were not pinned by any test)
        [Test]
        public void AtTheGateway_OnlyTheHostsOwnClientIsExemptFromTheAddressCaps_AClaimOfLoopbackIsAPooledClient()
        {
            // (Verification finding V2: a claim of loopback is held to the POOLED limits, which the options below set to two, not to an ordinary address's caps.)
            using (var rig = new GatewayRig(o => { o.MaxConnectionsPerIp = 2; o.MaxPreAuthPerIp = 2; o.MaxConnectionsUnknownAddress = 2; o.MaxPreAuthUnknownAddress = 2; }))
            {
                for (int i = 0; i < 12; i++)
                    rig.Open(100 + i, "127.0.0.1", true); // the host's own client (the flag comes from the network library)
                Assert.AreEqual(12, rig.Gateway.ClientCount);
                for (int i = 0; i < 12; i++)
                    Assert.IsFalse(rig.Kicked(100 + i), "the host's own client is never refused by a per-address cap: " + i);
                for (int i = 1; i <= 2; i++)
                    rig.Open(i, "127.0.0.1", false); // the same TEXT from a client that is not the host's own: not exempt, held to the pooled limits
                Assert.IsFalse(rig.Kicked(1));
                Assert.IsFalse(rig.Kicked(2));
                Assert.AreEqual(2, rig.Gateway.Guard.ConnectionsOf(AddressKey.LoopbackKey));
                rig.Open(3, "127.0.0.1", false);
                Assert.IsFalse(rig.Kicked(3), "the newcomer replaces the oldest connection of the pool that has not proven anything");
                Assert.IsTrue(rig.Kicked(1), "a remote client that merely claims to be 127.0.0.1 is held to the pooled limit of two: the oldest unproven one made room");
                Assert.AreEqual("evicted", rig.KickReason(1));
                Assert.AreEqual(2, rig.Gateway.Guard.ConnectionsOf(AddressKey.LoopbackKey));
                // a pool full of PROVEN connections refuses the newcomer
                rig.Gateway.Guard.OnProven(2);
                rig.Gateway.Guard.OnProven(3);
                rig.Open(4, "127.0.0.1", false);
                Assert.IsTrue(rig.Kicked(4));
                Assert.AreEqual(GuardVerdict.RejectTooManyFromAddress.ToString(), rig.KickReason(4));
            }
        }

        [Test]
        public void ThePump_DisconnectsAConnectionThatMissedItsDeadline_WithinTheFirstPumpAfterIt()
        {
            using (var rig = new GatewayRig())
            {
                rig.Gateway.Pump(); // a first check has run, so the next scan is a quarter of a second away
                rig.Clock.Advance(100);
                rig.Open(1, "10.70.0.1");
                rig.Clock.Advance(3_200); // 3.2 s of silence: past the 3 s first-frame deadline
                rig.Gateway.Pump();
                Assert.IsTrue(rig.Kicked(1), "the deadline was enforced by the first pump after it passed");
                Assert.AreEqual(0, rig.Gateway.ClientCount);
            }
        }

        [Test]
        public void ThePump_WritesTheSummaryOfLogLinesThatWereLeftOut_EvenWhenNothingElseIsLogged()
        {
            using (var rig = new GatewayRig())
            {
                Assert.Greater(rig.Gateway.Guard.BanAddress("203.0.113.9", 3_600_000, "test"), 0);
                for (int i = 0; i < 200; i++)
                    rig.Open(i, "203.0.113.9"); // every one is refused: a flood of refusals, all in one instant
                Assert.AreEqual(0, rig.Gateway.ClientCount);
                Assert.LessOrEqual(rig.Sink.Snapshot().Count(l => l.Contains("connection refused")), 5, "five lines a second, whatever the flood");
                Assert.IsFalse(rig.Sink.Snapshot().Any(l => l.Contains("repeated events left out")), "a minute has not passed yet");
                rig.Clock.Advance(61_000);
                rig.Gateway.Pump(); // nothing new is refused: only the pump can write the summary
                Assert.IsTrue(rig.Sink.Snapshot().Any(l => l.Contains("repeated events left out of the log") && l.Contains("count=")), "one summary line says how many were left out");
            }
        }
    }
}
#endif
