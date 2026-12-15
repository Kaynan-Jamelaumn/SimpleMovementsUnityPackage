#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Threading;
using GameNet.Accounts;
using GameNet.Diagnostics;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// ADVERSARIAL VERIFICATION of Tasks A and B through the lens of ENGINEERING QUALITY: thread safety, lifecycle (threads that must stop), Unity integration (what the shipped client and relay really do),
    /// the editor's zero-setup run, honest documentation and API traps. Tests in category <c>VerifyDefect</c> FAIL today (each one demonstrates a defect described in its comment); the others document properties
    /// that hold and guard them against regressions. Plain C#, injected clocks where a clock matters; real threads only where the thing under test IS the threads.
    /// </summary>
    public class SecurityVerifyEngineeringTests
    {
        private const string Defect = "VerifyDefect";
        private const string Password = "correct horse 1";

        // ------------------------------------------------------------------ helpers
        private static AccountClient LogIn(GatewayRig rig, long key, string ip, string name = "alice")
        {
            rig.Accounts.CreateByOperator(name, Password); // (a second call for a name that exists just says so)
            AccountClient c = rig.Connect(key, ip);
            Assert.AreEqual(ClientPhase.Secure, c.Phase, "the channel must be up: " + c.FailureReason);
            Assert.IsTrue(c.Login(name, Password));
            Assert.AreEqual(ClientPhase.LoggedIn, c.Phase, "login failed: " + c.Message + c.FailureReason);
            return c;
        }

        private static string Describe(byte[] plain)
        {
            try
            {
                var r = new FrameReader(plain);
                byte op = r.U8();
                switch (op)
                {
                    case AccountOps.LoginResult: { var m = AccountCodec.ReadLoginResult(r); return "login:" + (m.Ok ? "ok" : "fail") + ":" + m.Message; }
                    case AccountOps.Characters: { var m = AccountCodec.ReadCharacters(r); return "characters:" + m.Entries.Count + ":" + m.Message; }
                    case AccountOps.Notice: return "notice:" + r.String(AccountLimits.Message);
                    case AccountOps.Kick: return "kick:" + r.String(AccountLimits.Message);
                    default: return "op" + op;
                }
            }
            catch (ProtocolException e)
            {
                return "undecodable:" + e.Message;
            }
        }

        // ================================================================== the shipped client never sends a keepalive
        // DEFECT. The guard disconnects a LOGGED-IN connection that sends no frame at all for 300 s (ConnectionGuardOptions.LoggedInIdleMs: "a ping counts"), but nothing that ships ever sends one:
        // AccountClient.Ping has no caller in NetLogin, ServerLoginScreen or the client itself, and AccountClient.Tick only drives the busy retry. So a player who sits at the character list or the
        // character creator for five minutes (a creator with races, classes, traits and a look takes that long) is disconnected with "Disconnected: no activity." and has to log in again. The honest client
        // must keep its own connection alive (a ping a minute while logged in and idle) or the server must not enforce an idle deadline the client cannot meet.
        [Test, Category(Defect)]
        public void Verify_Defect_AnHonestClient_SittingFiveMinutesAtTheCharacterScreen_IsDisconnected_BecauseTheShippedClientNeverPings()
        {
            using (var rig = new GatewayRig())
            {
                AccountClient c = LogIn(rig, 1, "10.0.0.1");
                for (int second = 0; second < 320; second++)
                {
                    rig.Clock.Advance(1000);
                    c.Tick(); // what NetLogin.Update does every frame
                    rig.Gateway.Pump();
                }
                Assert.IsFalse(rig.Kicked(1), "an honest client that only looks at its character list for 5 minutes was kicked: " + rig.KickReason(1));
                Assert.AreEqual(ClientPhase.LoggedIn, c.Phase);
            }
        }

        // ================================================================== the work queue: a free worker, a free place, and still "busy"
        // DEFECT. AccountWorkQueue.Run refuses when waiting.Count >= capacity, counting only items that no worker has TAKEN yet. Two requests in one tick (two clients whose frames arrive in the same network
        // iteration: a handshake and a login, two logins) both land in the waiting list before the first worker has even woken up, so on the smallest default (one worker, a queue of one: any 2-core server)
        // the second honest request is answered "the server is busy" although the single worker is idle and nobody else is asking. The bound the doc promises is on work IN FLIGHT beyond the
        // workers (running + waiting <= workers + capacity); counting only the waiting items makes the effective limit the queue length alone.
        [Test, Category(Defect)]
        public void Verify_Defect_TheWorkQueue_AnswersBusyToASecondRequest_WhileItsOnlyWorkerIsIdle()
        {
            // A game server is CPU bound by definition: its own threads keep every core busy, so a worker that was just woken is not scheduled for a millisecond or more. The same is reproduced here
            // with a spinning thread per core and a half; the pair of requests arrives within microseconds, long before the worker runs.
            var stop = new ManualResetEventSlim(false);
            var spinners = new List<Thread>();
            for (int i = 0; i < Environment.ProcessorCount * 3 / 2 + 1; i++)
            {
                var th = new Thread(() => { while (!stop.IsSet) Thread.SpinWait(50); }) { IsBackground = true };
                spinners.Add(th);
                th.Start();
            }
            try
            {
                using (var q = new AccountWorkQueue(false, 1, 1))
                {
                    int busy = 0;
                    const int trials = 400;
                    for (int trial = 0; trial < trials; trial++)
                    {
                        for (int i = 0; i < 2; i++)
                        {
                            try
                            {
                                q.Run(() => 1, _ => { });
                            }
                            catch (BusyException)
                            {
                                busy++;
                            }
                        }
                        Assert.IsTrue(SpinWait.SpinUntil(() => { q.Pump(1000, 0); return q.Pending == 0; }, 20_000), "the queue must drain between trials");
                    }
                    Assert.AreEqual(0, busy, "of " + trials + " pairs of requests to an IDLE queue (1 worker + 1 waiting place) " + busy + " pairs were told 'busy'");
                }
            }
            finally
            {
                stop.Set();
                foreach (Thread th in spinners)
                    th.Join(2000);
            }
        }

        [Test]
        public void Verify_TheWorkQueue_NeverRunsMoreThanItsWorkers_AndNeverQueuesMoreThanItsCapacity_AndEveryAcceptedItemCompletesOnce()
        {
            const int workers = 3, capacity = 4;
            using (var q = new AccountWorkQueue(false, workers, capacity))
            {
                int running = 0, maxRunning = 0, accepted = 0, completed = 0, busy = 0;
                var threads = new List<Thread>();
                for (int t = 0; t < 8; t++)
                {
                    var th = new Thread(() =>
                    {
                        for (int i = 0; i < 300; i++)
                        {
                            try
                            {
                                q.Run(() =>
                                {
                                    int now = Interlocked.Increment(ref running);
                                    int seen;
                                    while (now > (seen = Volatile.Read(ref maxRunning)) && Interlocked.CompareExchange(ref maxRunning, now, seen) != seen) { }
                                    Thread.SpinWait(200);
                                    Interlocked.Decrement(ref running);
                                    return 1;
                                }, _ => Interlocked.Increment(ref completed));
                                Interlocked.Increment(ref accepted);
                            }
                            catch (BusyException)
                            {
                                Interlocked.Increment(ref busy);
                            }
                            Assert.LessOrEqual(q.Queued, capacity, "the waiting list is bounded");
                        }
                    });
                    threads.Add(th);
                    th.Start();
                }
                foreach (Thread th in threads)
                    Assert.IsTrue(th.Join(60_000));
                Assert.IsTrue(SpinWait.SpinUntil(() => { q.Pump(10_000, 0); return q.Pending == 0; }, 20_000));
                Assert.LessOrEqual(maxRunning, workers, "never more than the fixed number of worker threads at work");
                Assert.AreEqual(accepted, completed, "each accepted item completes exactly once");
                Assert.Greater(busy, 0, "a flood of 2400 requests must meet a full queue");
            }
        }

        // ================================================================== shutdown: Dispose may not freeze the main thread for N x 3 seconds
        // DEFECT (hygiene). AccountWorkQueue.Dispose joins its threads ONE AFTER THE OTHER, up to 3 s each. When a worker is stuck in a database call that will not return (an unreachable PostgreSQL: the
        // driver's own timeout is 15-30 s) every worker is stuck the same way, and PersistenceService.Stop (play mode exit, quit) freezes the main thread for 3 s times the number of workers. The threads are
        // background threads, so the process would exit anyway: the join needs ONE overall deadline, not one per thread.
        [Test, Category(Defect)]
        public void Verify_Defect_Dispose_OfAQueueWithStuckWorkers_WaitsThreeSecondsPerWorker()
        {
            var q = new AccountWorkQueue(false, 2, 2);
            var release = new ManualResetEventSlim(false);
            try
            {
                for (int i = 0; i < 2; i++)
                    q.Run(() => { release.Wait(30_000); return 0; }, _ => { });
                Assert.IsTrue(SpinWait.SpinUntil(() => q.Queued == 0, 5000), "both workers picked up their stuck item");
                var sw = Stopwatch.StartNew();
                q.Dispose();
                sw.Stop();
                Assert.Less(sw.ElapsedMilliseconds, 4000, "Dispose blocked the calling thread for " + sw.ElapsedMilliseconds + " ms because two stuck workers were joined one after the other");
            }
            finally
            {
                release.Set();
            }
        }

        [Test]
        public void Verify_TheWorkerThreads_AreBackgroundThreads_AndStopWhenTheQueueIsDisposed_AcrossManyStartsAndStops()
        {
            // an editor session starts and stops the host many times: no thread may be left behind (and none may keep the process from exiting: they are background threads)
            int before = Process.GetCurrentProcess().Threads.Count;
            for (int cycle = 0; cycle < 25; cycle++)
            {
                var q = new AccountWorkQueue(false, 3, 3);
                int done = 0;
                q.Run(() => 1, _ => Interlocked.Increment(ref done));
                Assert.IsTrue(SpinWait.SpinUntil(() => { q.Pump(100, 0); return Volatile.Read(ref done) == 1; }, 10_000));
                Assert.AreEqual(3, Process.GetCurrentProcess().Threads.Count - before, 2, "three workers run while the queue lives");
                q.Dispose();
                q.Dispose(); // twice is harmless
                Assert.Throws<BusyException>(() => q.Run(() => 1, _ => { }), "a stopped queue accepts nothing");
            }
            Assert.IsTrue(SpinWait.SpinUntil(() => Process.GetCurrentProcess().Threads.Count <= before + 3, 10_000),
                "worker threads leaked across 25 start/stop cycles: " + (Process.GetCurrentProcess().Threads.Count - before) + " extra threads");
        }

        // ================================================================== the defence level: operator, hub and anti-cheat may all set it from different threads
        private sealed class GatedMetrics : IMetrics
        {
            public readonly GatedGauge Level = new GatedGauge();

            private sealed class Nothing : ICounter, IHistogram
            {
                public void Inc(double by = 1.0) { }
                public void Observe(double value) { }
            }

            private static readonly Nothing Null = new Nothing();

            public ICounter Counter(string name, string help = "") => Null;
            public IGauge Gauge(string name, string help = "") => name == "sm_defense_level" ? Level : new GatedGauge();
            public IHistogram Histogram(string name, string help = "", double[] bounds = null) => Null;
        }

        private sealed class GatedGauge : IGauge
        {
            private readonly object gate = new object();
            public double Last;
            public double BlockOn = double.NaN;
            public readonly ManualResetEventSlim Entered = new ManualResetEventSlim(false);
            public readonly ManualResetEventSlim Release = new ManualResetEventSlim(false);
            private bool blocked;

            public void Set(double value)
            {
                bool block;
                lock (gate)
                {
                    block = !blocked && value == BlockOn;
                    if (block)
                        blocked = true;
                }
                if (block)
                {
                    Entered.Set();
                    Release.Wait(10_000);
                }
                lock (gate)
                    Last = value;
            }

            public void Add(double delta)
            {
                lock (gate)
                    Last += delta;
            }
        }

        // DEFECT. LocalAccountGateway.SetDefenseLevel changes the level (atomically) and THEN writes the gauge, with nothing joining the two steps. Two threads that set different levels can interleave so that
        // the gauge ends up showing the level that LOST: the server runs Normal, the operator's dashboard (and any alert on sm_defense_level) says UnderAttack. The task asked for a thread-safe level and a
        // gauge that tells the truth about it. (Deterministic here: the first writer is held inside the gauge until the second has finished.)
        [Test, Category(Defect)]
        public void Verify_Defect_TheDefenseGauge_CanShowTheLevelThatLost_WhenTwoThreadsSetDifferentLevels()
        {
            var db = LocalFileDatabase.OpenInMemory();
            var metrics = new GatedMetrics();
            metrics.Level.BlockOn = (int)DefenseLevel.Elevated;
            using (LocalAccountGateway gw = LocalAccountGateway.Create(db, new AccountService(db, null, new AccountPolicy { PasswordIterations = PasswordHasher.MinIterations }),
                       ServerIdentity.Generate(new DeterministicRandom("gauge-race")), new AccountSettings(), metrics: metrics, work: new AccountWorkQueue(true)))
            {
                var first = new Thread(() => gw.SetDefenseLevel(DefenseLevel.Elevated, "first"));
                first.Start();
                Assert.IsTrue(metrics.Level.Entered.Wait(5000), "the first writer reached the gauge (the level is already Elevated)");
                gw.SetDefenseLevel(DefenseLevel.Normal, "second"); // the later decision
                metrics.Level.Release.Set();
                Assert.IsTrue(first.Join(5000));
                Assert.AreEqual(DefenseLevel.Normal, gw.DefenseLevel, "the later call won");
                Assert.AreEqual((int)gw.DefenseLevel, (int)metrics.Level.Last, "sm_defense_level shows " + metrics.Level.Last + " while the server's level is " + gw.DefenseLevel);
            }
            db.Dispose();
        }

        // ================================================================== API traps: documentation that says "live" and a property that is not
        // DEFECT (minor). AccountHandlerContext.Abuse is documented as "Read live by Sessions", but Sessions captures the options object when it is first touched (the LocalAccountGateway constructor
        // touches it). Assigning a new AccountAbuseOptions afterwards (the natural thing for code that builds a context by hand, as the hub will) is silently ignored: the old limits stay in force.
        [Test, Category(Defect)]
        public void Verify_Defect_AbuseOptionsAssignedAfterTheRegistryExists_AreSilentlyIgnored()
        {
            var ctx = new AccountHandlerContext();
            AccountSessions registry = ctx.Sessions;
            var stricter = new AccountAbuseOptions { MaxSessionsPerAccount = 1 };
            ctx.Abuse = stricter;
            Assert.AreSame(stricter, ctx.Sessions.Options, "the registry went on using the options it captured first: ctx.Abuse was ignored");
            Assert.AreSame(registry, ctx.Sessions);
        }

        [Test]
        public void Verify_AbuseOptions_MutatedInPlace_AreReadLiveByTheRegistry()
        {
            var ctx = new AccountHandlerContext();
            ctx.Sessions.Kicker = (k, e, t) => { };
            ctx.Abuse.MaxSessionsPerAccount = 1;
            ctx.Sessions.Register("a", 1);
            Assert.AreEqual(1, ctx.Sessions.Register("a", 2), "the changed limit applies at once");
        }

        // ================================================================== a relay that throws
        // DEFECT. The gateway raises its Event under its own lock with no isolation. When a subscriber throws (the relay in Unity: HandleEnter talks to the database and the scene), the exception unwinds through the
        // handler's completion in the middle of the state machine: the client was told "login ok" but never gets its character list (the statement after the raise never runs), and on the Pump path the
        // exception is swallowed by "catch (Exception) { }" in AccountWorkQueue.Pump without a log line or a metric, so nobody ever learns that the relay is broken.
        [Test, Category(Defect)]
        public void Verify_Defect_ARelaySubscriberThatThrows_LeavesTheClientLoggedInWithoutItsCharacterList_AndLeavesNoTrace()
        {
            using (var rig = new GatewayRig())
            using (var real = new AccountWorkQueue(false, 2, 2))
            {
                rig.Accounts.CreateByOperator("alice", Password);
                GatewayRig.Raw raw = rig.Open(1, "10.1.1.1");
                raw.Handshake(); // (the handshake runs inline: the rig's queue)
                rig.Ctx.Work = real; // from here on the login runs on the real worker threads and is applied by Pump, as in the game
                rig.Gateway.Event += e =>
                {
                    if (e.Kind == GatewayEventKind.Authenticated)
                        throw new InvalidOperationException("relay bug");
                };
                var texts = new List<string>();
                raw.SendSecure(AccountCodec.Login("alice", Password));
                SpinWait.SpinUntil(() =>
                {
                    rig.Gateway.Pump();
                    texts.AddRange(raw.ReceiveSecure().Select(Describe));
                    return texts.Any(t => t.StartsWith("characters:"));
                }, 5000);
                Assert.IsTrue(texts.Any(t => t.StartsWith("login:ok")), "the login itself went through: " + string.Join(" | ", texts));
                Assert.IsTrue(texts.Any(t => t.StartsWith("characters:")), "the client is logged in but never received its character list: " + string.Join(" | ", texts));
                Assert.IsTrue(rig.Sink.Snapshot().Any(l => l.StartsWith("Error|") || l.Contains("relay bug")), "a throwing relay must leave a trace in the server's log");
            }
        }

        // ================================================================== documentation that is not true
        // WAS A DEFECT (minor, documentation), FIXED BY CORRECTING THE DOCUMENTATION (finding E7). IAccountGateway used to say "results arrive through SendToClient and Event on the thread that calls Pump". The answer to
        // a key query (and to a first hello, a refused hello, an oversized frame...) is raised SYNCHRONOUSLY, on whatever thread called OnClientFrame, under the gateway's lock, and making it otherwise would
        // delay every handshake reply until the next frame of the game. The test used to assert the old claim; it now pins the REAL contract (replies that are produced at once come on the caller's thread,
        // the results of slow work on the Pump thread, every callback under the gateway's lock) and checks that the documentation says so.
        [Test]
        public void Verify_SendToClient_IsRaisedOnTheCallersThreadForImmediateReplies_AndOnThePumpThreadForSlowWork_AsTheInterfaceDocumentationSays()
        {
            using (var rig = new GatewayRig())
            using (var real = new AccountWorkQueue(false, 1, 1))
            {
                int testThread = Environment.CurrentManagedThreadId;
                int answeredOn = -1;
                rig.Gateway.SendToClient += (k, f) => answeredOn = Environment.CurrentManagedThreadId;
                rig.Gateway.OpenClient(5, "10.5.5.5", false);
                int callerThread = -2;
                var caller = new Thread(() => { callerThread = Environment.CurrentManagedThreadId; rig.Gateway.OnClientFrame(5, SecureChannelProtocol.BuildKeyQuery()); });
                caller.Start();
                Assert.IsTrue(caller.Join(5000));
                Assert.AreNotEqual(-1, answeredOn, "the key query was answered");
                Assert.AreEqual(callerThread, answeredOn, "an immediate reply is raised on the thread that called OnClientFrame");
                Assert.AreNotEqual(testThread, answeredOn);
                // the result of slow work (a login) is raised on the thread that calls Pump
                rig.Accounts.CreateByOperator("alice", Password);
                GatewayRig.Raw raw = rig.Open(6, "10.5.5.6");
                raw.Handshake();
                rig.Ctx.Work = real;
                answeredOn = -1;
                var caller2 = new Thread(() => rig.Gateway.OnClientFrame(6, raw.Session.Seal(AccountCodec.Login("alice", Password))));
                caller2.Start();
                Assert.IsTrue(caller2.Join(5000));
                Assert.IsTrue(SpinWait.SpinUntil(() => { rig.Gateway.Pump(); return answeredOn != -1; }, 5000), "the login finished");
                Assert.AreEqual(testThread, answeredOn, "the result of slow work is raised on the thread that calls Pump");
                // and the documentation says exactly this
                string doc = Source("Networking/Core/Accounts/AccountGateway.cs");
                StringAssert.Contains("on the thread that called the gateway", doc, "IAccountGateway documents where immediate replies are raised");
                StringAssert.Contains("while the gateway's own lock is held", doc, "and that every callback runs under the gateway's lock");
                StringAssert.DoesNotContain("on the thread that calls <see cref=\"Pump\"/>\n    /// (a game calls it from its main thread every frame).</para>", doc);
            }
        }

        // ================================================================== the editor's zero-setup run (defaults, no tweaks)
        [Test]
        public void Verify_Editor_TheHostLogsInWithZeroSetup_AndThreeOtherWindowsOnLoopbackStillWork_WithEveryDefault()
        {
            using (var rig = new GatewayRig(generousHellos: false))
            {
                rig.Settings.AllowDevLoginForHost = true; // what the editor's DeploymentPolicy honours
                // the host's own client: dev login, no password, no setup
                AccountClient host = rig.Connect(1, "127.0.0.1", local: true);
                Assert.AreEqual(ClientPhase.Secure, host.Phase, host.FailureReason);
                Assert.IsTrue(host.Info.DevLogin, "the server offers the host its passwordless login");
                Assert.IsTrue(host.DevLogin());
                Assert.AreEqual(ClientPhase.LoggedIn, host.Phase, host.Message);
                // three more editor windows: ordinary clients that merely come from 127.0.0.1 (NOT exempt: only the host's own client is)
                var windows = new List<AccountClient>();
                for (int i = 0; i < 3; i++)
                {
                    AccountClient w = rig.Connect(10 + i, "127.0.0.1");
                    Assert.AreEqual(ClientPhase.Secure, w.Phase, "window " + i + " could not bring its channel up: " + w.FailureReason + w.Message);
                    windows.Add(w);
                }
                for (int i = 0; i < 3; i++)
                {
                    Assert.IsTrue(windows[i].Register("window" + i, Password));
                    Assert.AreEqual(ClientPhase.LoggedIn, windows[i].Phase, "window " + i + " could not register: " + windows[i].Message + windows[i].FailureReason);
                }
                Assert.IsFalse(Enumerable.Range(1, 3).Concat(new[] { 10, 11, 12 }).Any(k => rig.Kicked(k)), "nobody was kicked");
                // a quiet minute and an hour later (a long editing session): nobody is surprised
                for (int minute = 0; minute < 4; minute++)
                {
                    rig.Clock.Advance(60_000);
                    rig.Gateway.Pump();
                    foreach (AccountClient w in windows)
                        w.Ping(1);
                    host.Ping(1);
                }
                Assert.IsFalse(Enumerable.Range(1, 3).Concat(new[] { 10, 11, 12 }).Any(k => rig.Kicked(k)));
            }
        }

        // DOCUMENTED CONSEQUENCE (not a failure): every ordinary client that comes from 127.0.0.1 is ONE address ("loopback") for the registration budget (RegistrationsPerAddressPerHour, 8 by default since finding V12:
        // a household of six makes its accounts within minutes), so a developer who makes more throw-away accounts than that in an hour from other editor windows meets "Too many accounts were made from here recently".
        // The host's own client is not affected (dev login needs no registration).
        [Test]
        public void Verify_Editor_TheLoopbackWindowsShareOneRegistrationBudget_TheNinthTestAccountInAnHourIsRefused()
        {
            int budget = new AccountPolicy().RegistrationsPerAddressPerHour;
            Assert.AreEqual(8, budget);
            using (var rig = new GatewayRig(policy: new AccountPolicy { PasswordIterations = PasswordHasher.MinIterations, HashAttemptsBurst = 0 }))
            {
                var results = new List<string>();
                for (int i = 0; i < budget + 1; i++)
                {
                    rig.Clock.Advance(3000);
                    AccountClient w = rig.Connect(20 + i, "127.0.0.1");
                    Assert.AreEqual(ClientPhase.Secure, w.Phase, w.FailureReason + w.Message);
                    w.Register("tester" + i, Password);
                    results.Add(w.Phase == ClientPhase.LoggedIn ? "ok" : w.Message);
                }
                Assert.AreEqual(Enumerable.Repeat("ok", budget).ToArray(), results.Take(budget).ToArray());
                StringAssert.Contains("Too many accounts", results[budget]);
            }
        }

        [Test]
        public void Verify_Editor_TheHostsOwnClient_IsExemptOnlyThroughTheFlag_AClaimOfLoopbackNeverIs()
        {
            using (var rig = new GatewayRig())
            {
                // twenty-five connections from 127.0.0.1 that are NOT the host's client: the per-address caps apply to them
                for (int i = 0; i < 25; i++)
                {
                    rig.Clock.Advance(3000);
                    rig.Gateway.OpenClient(100 + i, "127.0.0.1", false);
                }
                // (a newcomer replaces the oldest UNPROVEN connection of a full pool: count who is still connected)
                int admitted = Enumerable.Range(0, 25).Count(i => !rig.Kicked(100 + i));
                // CHANGED ON PURPOSE (finding V2): a claim of loopback from a client that is not the host's own is held to the POOLED limits (the same as unreadable addresses), not to an ordinary address's caps.
                Assert.LessOrEqual(admitted, new ConnectionGuardOptions().MaxPreAuthUnknownAddress, "a claim of loopback is never exempt: it shares the pooled limits");
                Assert.Greater(admitted, new ConnectionGuardOptions().MaxPreAuthPerIp, "and it is not held to the cap of one ordinary address either (a local proxy hides every client)");
                // ...while the host's own client, however many connections the editor makes, is not limited by them
                for (int i = 0; i < 12; i++)
                {
                    rig.Gateway.OpenClient(500 + i, "127.0.0.1", true);
                    Assert.IsFalse(rig.Kicked(500 + i), "the host's own client is exempt");
                }
            }
        }

        // ================================================================== threads: the primitives under many writers
        [Test]
        public void Verify_Stress_TheLimiters_TheLedger_TheBanList_AndTheLogLimiter_StayBoundedAndExactUnderManyThreads()
        {
            long now = 0;
            Func<long> clock = () => Interlocked.Increment(ref now);
            var keyed = new KeyedRateLimiter<string>(2, 1, 500, clock);
            var strikes = new StrikeLedger<long>(0.05, 1000, clock);
            var bans = new IpBanList(clock, 200);
            var limiter = new LogLimiter(clock, 5, 1000, 64);
            var sink = new TestLogSink();
            var log = new SMLog(sink, "stress");
            long calls = 0;
            int maxKeyed = 0, maxBans = 0;
            var errors = new ConcurrentBag<string>();
            var threads = new List<Thread>();
            for (int t = 0; t < 8; t++)
            {
                int id = t;
                var th = new Thread(() =>
                {
                    try
                    {
                        var rnd = new Random(id);
                        for (int i = 0; i < 4000; i++)
                        {
                            string key = "k" + rnd.Next(100_000);
                            keyed.TryTake(key);
                            strikes.Add(rnd.Next(100_000), 0.5);
                            bans.BanFixed("10." + rnd.Next(255) + "." + rnd.Next(255) + "." + rnd.Next(255), 1000, "stress");
                            limiter.Security(log, "reason" + rnd.Next(500), "message");
                            Interlocked.Increment(ref calls);
                            int k = keyed.Count;
                            int seen;
                            while (k > (seen = Volatile.Read(ref maxKeyed)) && Interlocked.CompareExchange(ref maxKeyed, k, seen) != seen) { }
                            int b = bans.Count;
                            while (b > (seen = Volatile.Read(ref maxBans)) && Interlocked.CompareExchange(ref maxBans, b, seen) != seen) { }
                        }
                    }
                    catch (Exception e)
                    {
                        errors.Add(e.ToString());
                    }
                });
                threads.Add(th);
                th.Start();
            }
            foreach (Thread th in threads)
                Assert.IsTrue(th.Join(120_000), "a thread is stuck: deadlock?");
            Assert.IsEmpty(errors, string.Join("\n", errors.Take(2)));
            Assert.LessOrEqual(maxKeyed, 500, "the keyed limiter never holds more keys than its bound");
            Assert.LessOrEqual(maxBans, 200, "the ban list never holds more entries than its bound");
            Assert.AreEqual(calls, limiter.Written + limiter.Suppressed, "every log call is either written or counted as left out, exactly once");
            Assert.AreEqual(limiter.Written, sink.Snapshot().Count(l => l.Contains("|stress|message|")), "what the limiter says it wrote is what reached the sink");
        }

        [Test]
        public void Verify_Stress_RetryCookies_AreIssuedAndVerifiedUnderRotationFromManyThreads_WithoutAnyDisposedKey()
        {
            long now = 1_000_000;
            Func<long> clock = () => Interlocked.Read(ref now);
            var cookies = new RetryCookies(clock);
            var errors = new ConcurrentBag<string>();
            var stop = new ManualResetEventSlim(false);
            var rotator = new Thread(() =>
            {
                while (!stop.IsSet)
                {
                    Interlocked.Add(ref now, 7_000); // a rotation every ~9 steps
                    Thread.Sleep(1);
                }
            });
            rotator.Start();
            var threads = new List<Thread>();
            for (int t = 0; t < 8; t++)
            {
                int id = t;
                var th = new Thread(() =>
                {
                    try
                    {
                        for (int i = 0; i < 3000; i++)
                        {
                            long conn = id * 1_000_000L + i;
                            byte[] c = cookies.Issue(conn, "10.0.0." + id);
                            if (!cookies.Verify(c, 0, conn, "10.0.0." + id))
                                errors.Add("a cookie did not verify right after it was issued (thread " + id + ", " + i + ")");
                            if (cookies.Verify(c, 0, conn + 1, "10.0.0." + id) || cookies.Verify(c, 0, conn, "10.0.0.99"))
                                errors.Add("a cookie verified for another connection or address");
                            if (i % 500 == 0)
                                cookies.Reset();
                        }
                    }
                    catch (Exception e)
                    {
                        errors.Add(e.ToString());
                    }
                });
                threads.Add(th);
                th.Start();
            }
            foreach (Thread th in threads)
                Assert.IsTrue(th.Join(120_000), "a thread is stuck: deadlock?");
            stop.Set();
            rotator.Join(5000);
            // Reset() from another thread between Issue and Verify retires the secret on purpose, so only "never another connection's cookie" and "never an exception" are asserted strictly
            Assert.IsEmpty(errors.Where(e => !e.StartsWith("a cookie did not verify")), string.Join("\n", errors.Take(2)));
        }

        [Test]
        public void Verify_Stress_TheHashingGate_NeverExceedsItsSlots_ReleasesTheSlotWhenTheWorkThrows_AndNeverParksACaller()
        {
            var gate = new HashingGate(3, 0);
            // DETERMINISTIC part first (the threaded flood below may run its threads one after the other on a quiet or a starved machine, so it cannot be what proves
            // "a flood meets a full gate"): three callers hold every slot, the fourth is refused at once and never parked, then the slots are given back.
            var held = new ManualResetEventSlim(false);
            int started = 0;
            var holders = new List<Thread>();
            for (int h = 0; h < 3; h++)
            {
                var holder = new Thread(() => gate.TryRun(() => { Interlocked.Increment(ref started); held.Wait(30_000); return 1; }, out int _));
                holders.Add(holder);
                holder.Start();
            }
            Assert.IsTrue(SpinWait.SpinUntil(() => Volatile.Read(ref started) == 3, 30_000), "the three holders took the three slots");
            Assert.IsFalse(gate.TryRun(() => 1, out int _), "a flood must meet a full gate");
            Assert.AreEqual(3, gate.Running);
            held.Set();
            foreach (Thread holder in holders)
                Assert.IsTrue(holder.Join(30_000), "the holders finish");
            Assert.AreEqual(0, gate.Running, "every slot was given back");
            int inside = 0, maxInside = 0, refused = 0, ran = 0;
            var errors = new ConcurrentBag<string>();
            var threads = new List<Thread>();
            for (int t = 0; t < 12; t++)
            {
                int id = t;
                var th = new Thread(() =>
                {
                    for (int i = 0; i < 400; i++)
                    {
                        try
                        {
                            bool ok = gate.TryRun(() =>
                            {
                                int n = Interlocked.Increment(ref inside);
                                int seen;
                                while (n > (seen = Volatile.Read(ref maxInside)) && Interlocked.CompareExchange(ref maxInside, n, seen) != seen) { }
                                Thread.SpinWait(300);
                                Interlocked.Decrement(ref inside);
                                if ((i + id) % 7 == 0)
                                    throw new InvalidOperationException("the work failed");
                                return 1;
                            }, out int _);
                            if (ok)
                                Interlocked.Increment(ref ran);
                            else
                                Interlocked.Increment(ref refused);
                        }
                        catch (InvalidOperationException)
                        {
                            Interlocked.Increment(ref ran);
                        }
                        catch (Exception e)
                        {
                            errors.Add(e.ToString());
                        }
                    }
                });
                threads.Add(th);
                th.Start();
            }
            foreach (Thread th in threads)
                Assert.IsTrue(th.Join(60_000), "a caller was parked: the gate must never wait");
            Assert.IsEmpty(errors);
            Assert.LessOrEqual(maxInside, 3, "never more work than slots");
            Assert.AreEqual(0, gate.Running, "every slot was given back, also by the work that threw");
            Assert.AreEqual(0, gate.Waiting);
            Assert.AreEqual(12 * 400, ran + refused);
            Assert.IsTrue(gate.TryRun(() => 1, out int one) && one == 1, "and the gate still works");
        }

        [Test]
        public void Verify_Stress_TheSessionRegistry_EveryRegistrationEndsExactlyOnce_WhateverThreadsRegisterRemoveAndChangePasswords()
        {
            var registry = new AccountSessions(new AccountAbuseOptions { MaxSessionsPerAccount = 2 }, null, null);
            var kicked = new ConcurrentDictionary<long, int>();
            registry.Kicker = (key, evidence, text) => kicked.AddOrUpdate(key, 1, (k, n) => n + 1);
            var removedTrue = new ConcurrentDictionary<long, int>();
            var errors = new ConcurrentBag<string>();
            var threads = new List<Thread>();
            for (int t = 0; t < 8; t++)
            {
                int id = t;
                var th = new Thread(() =>
                {
                    try
                    {
                        var rnd = new Random(id);
                        for (int i = 0; i < 3000; i++)
                        {
                            long key = id * 1_000_000L + i;
                            string account = "acct" + rnd.Next(4);
                            registry.Register(account, key);
                            if (rnd.Next(10) == 0)
                                registry.PasswordChanged(account, key);
                            if (rnd.Next(3) > 0 && registry.Remove(key))
                                removedTrue[key] = 1;
                            if (registry.Remove(key))
                                removedTrue.AddOrUpdate(key, 1, (k, n) => n + 1); // the SECOND removal must find nothing
                        }
                    }
                    catch (Exception e)
                    {
                        errors.Add(e.ToString());
                    }
                });
                threads.Add(th);
                th.Start();
            }
            foreach (Thread th in threads)
                Assert.IsTrue(th.Join(60_000), "a thread is stuck: deadlock?");
            Assert.IsEmpty(errors, string.Join("\n", errors.Take(2)));
            int total = 0;
            foreach (string a in new[] { "acct0", "acct1", "acct2", "acct3" })
            {
                int n = registry.SessionCount(a);
                Assert.LessOrEqual(n, 2, a + " holds at most two sessions");
                total += n;
            }
            Assert.AreEqual(total, registry.TotalSessions, "the per-account lists and the connection index agree");
            foreach (KeyValuePair<long, int> kv in removedTrue)
                Assert.AreEqual(1, kv.Value, "connection " + kv.Key + " was removed more than once");
            foreach (KeyValuePair<long, int> kv in kicked)
                Assert.AreEqual(1, kv.Value, "connection " + kv.Key + " was kicked more than once");
            foreach (long k in kicked.Keys)
                Assert.IsFalse(removedTrue.ContainsKey(k), "connection " + k + " was both kicked and removed by its owner: the registry ended it twice");
            Assert.AreEqual(8 * 3000, removedTrue.Count + kicked.Count + total, "each registration ended exactly once (removed, kicked, or still registered)");
        }

        // ================================================================== threads: the whole gateway, with relay callbacks that re-enter it, while it is disposed
        private sealed class Hammered : IDisposable
        {
            public readonly ICharacterDatabase Db = LocalFileDatabase.OpenInMemory();
            public readonly ServerIdentity Identity = ServerIdentity.Generate(new DeterministicRandom("verify-eng-hammer"));
            public readonly AccountService Accounts;
            public readonly AccountHandlerContext Ctx;
            public readonly LocalAccountGateway Gateway;
            public readonly ConcurrentDictionary<long, ConcurrentQueue<byte[]>> Inbox = new ConcurrentDictionary<long, ConcurrentQueue<byte[]>>();
            public readonly ConcurrentBag<string> Errors = new ConcurrentBag<string>();
            public int Reentries;

            public Hammered()
            {
                Accounts = new AccountService(Db, null, new AccountPolicy { PasswordIterations = PasswordHasher.MinIterations, RegistrationsPerAddressPerHour = 0, RegistrationsPerMinute = 0, RegistrationsPerNetworkPerHour = 0, HashAttemptsBurst = 0 });
                Ctx = new AccountHandlerContext
                {
                    Db = Db, Accounts = Accounts, Settings = new AccountSettings(), Responder = new SecureResponder(Identity.Accepted), ServerPublicKey = Identity.Current.Public,
                    AcceptedPublicKeys = new List<byte[]>(Identity.Accepted.Select(k => k.Public)), Work = new AccountWorkQueue(false, 3, 8),
                    Hellos = new HelloBudget(100_000, 200_000, 100_000, 100_000),
                };
                Gateway = new LocalAccountGateway(Ctx, new ConnectionGuard(new ConnectionGuardOptions { ConnectBurstPerCoarse = 1_000_000, ConnectBurstPerAddress = 1000, MaxPreAuthTotal = 10_000, MaxPreAuthPerCoarse = 10_000, MaxPreAuthPerIp = 100, MaxConnectionsPerIp = 100 }));
                Gateway.SendToClient += (k, f) => Inbox.GetOrAdd(k, _ => new ConcurrentQueue<byte[]>()).Enqueue(f);
                // the relay RE-ENTERS the gateway from inside its callbacks, as a real relay does (it answers EnterWorld with ReportEnter, closes what was kicked, penalises what it dislikes)
                Gateway.Event += e =>
                {
                    try
                    {
                        Interlocked.Increment(ref Reentries);
                        switch (e.Kind)
                        {
                            case GatewayEventKind.Authenticated:
                                Gateway.Violation(e.ConnKey, "relay: nothing serious", 0.01);
                                Gateway.SendNotice(e.ConnKey, "welcome");
                                break;
                            case GatewayEventKind.Kick:
                                Gateway.CloseClient(e.ConnKey);
                                break;
                            case GatewayEventKind.Closed:
                                Gateway.CloseClient(e.ConnKey); // a double close from inside the Closed callback
                                Gateway.ReportWorldLeft(e.ConnKey);
                                break;
                            case GatewayEventKind.EnterWorld:
                                Gateway.ReportEnter(e.ConnKey, true, "");
                                break;
                        }
                    }
                    catch (Exception ex)
                    {
                        Errors.Add("relay callback: " + ex);
                    }
                };
            }

            public void Dispose() => Db.Dispose();
        }

        [Test]
        public void Verify_Stress_ReentrantRelayCallbacks_WhileTheGatewayIsHammeredAndThenDisposed_NeverDeadlockOrThrow_AndEveryTableDrains()
        {
            using (var rig = new Hammered())
            {
                for (int a = 0; a < 3; a++)
                    Assert.IsTrue(rig.Accounts.CreateByOperator("acct" + a + "name", Password).Ok);
                var stop = new ManualResetEventSlim(false);
                var threads = new List<Thread>();
                Thread Spawn(Action body)
                {
                    var th = new Thread(() =>
                    {
                        try
                        {
                            body();
                        }
                        catch (Exception e)
                        {
                            rig.Errors.Add(e.ToString());
                        }
                    });
                    threads.Add(th);
                    th.Start();
                    return th;
                }
                Spawn(() => { while (!stop.IsSet) { rig.Gateway.Pump(); Thread.Sleep(1); } });
                Spawn(() =>
                {
                    var level = new[] { DefenseLevel.Normal, DefenseLevel.Elevated, DefenseLevel.UnderAttack };
                    int i = 0;
                    while (!stop.IsSet) { rig.Gateway.SetDefenseLevel(level[i++ % 3], "stress"); Thread.Sleep(2); }
                });
                int logins = 0;
                for (int c = 0; c < 6; c++)
                {
                    int index = c;
                    Spawn(() =>
                    {
                        for (int round = 0; round < 1000 && !stop.IsSet; round++)
                        {
                            long k = 1_000L * (index + 1) + round;
                            string address = "10." + index + "." + (round % 200) + ".1";
                            rig.Gateway.OpenClient(k, address, false);
                            if (index % 2 == 0)
                            {
                                // garbage of every size
                                var rnd = new Random((int)k);
                                for (int f = 0; f < 5; f++)
                                {
                                    var junk = new byte[new[] { 1, 130, SecureChannelProtocol.HelloSize, SecureChannelProtocol.CookieHelloSize, 500, 3000 }[rnd.Next(6)]];
                                    rnd.NextBytes(junk);
                                    rig.Gateway.OnClientFrame(k, junk);
                                }
                                rig.Gateway.CloseClient(k);
                                continue;
                            }
                            var init = new SecureInitiator(rig.Identity.Current.Public, null, new DeterministicRandom("hammer-" + k));
                            byte[] hello = init.CreateHello();
                            rig.Gateway.OnClientFrame(k, hello);
                            byte[] cookieReply = Next(rig, k, 2000);
                            if (cookieReply == null || cookieReply[0] != SecureChannelProtocol.TypeCookie)
                            {
                                rig.Gateway.CloseClient(k);
                                continue;
                            }
                            var cookie = new byte[SecureChannelProtocol.CookieSize];
                            Buffer.BlockCopy(cookieReply, 1, cookie, 0, cookie.Length);
                            rig.Gateway.OnClientFrame(k, SecureChannelProtocol.BuildCookieHello(cookie, hello));
                            byte[] reply = Next(rig, k, 4000);
                            if (reply == null || !init.TryFinish(reply, out SecureSession session))
                            {
                                rig.Gateway.CloseClient(k);
                                continue;
                            }
                            rig.Gateway.OnClientFrame(k, session.Seal(AccountCodec.Login("acct" + (index % 3) + "name", Password)));
                            for (int wait = 0; wait < 20; wait++)
                            {
                                byte[] f = Next(rig, k, 200);
                                if (f != null && session.TryOpen(f, null, out byte[] plain) && plain.Length > 0 && plain[0] == AccountOps.LoginResult && AccountCodec.ReadLoginResult(new FrameReader(plain, 1)).Ok)
                                {
                                    Interlocked.Increment(ref logins);
                                    break;
                                }
                            }
                            if (round % 2 == 0)
                                rig.Gateway.CloseClient(k); // (the others are left open for Dispose to end)
                        }
                    });
                }
                SpinWait.SpinUntil(() => Volatile.Read(ref logins) >= 8, 20_000);
                // Dispose while every thread is still running
                rig.Gateway.Dispose();
                Assert.IsTrue(SpinWait.SpinUntil(() => rig.Gateway.ClientCount == 0, 5000));
                stop.Set();
                foreach (Thread th in threads)
                    Assert.IsTrue(th.Join(60_000), "a thread is stuck after Dispose: deadlock?");
                Assert.IsEmpty(rig.Errors, string.Join("\n", rig.Errors.Take(3)));
                Assert.Greater(logins, 0, "the test must actually log people in");
                Assert.Greater(rig.Reentries, 0, "the relay callbacks ran");
                Assert.AreEqual(0, rig.Gateway.ClientCount, "every connection ended");
                Assert.AreEqual(0, rig.Ctx.Sessions.TotalSessions, "the registry holds no ghost session");
                Assert.AreEqual(0, rig.Gateway.Guard.Connections, "the guard holds no ghost connection");
                Assert.AreEqual(0, rig.Gateway.Guard.PreAuthConnections);
                rig.Gateway.Dispose(); // twice is harmless
                rig.Gateway.Pump(); // and so is a pump after it
                rig.Gateway.OpenClient(99_999, "10.250.250.250", false);
                Assert.AreEqual(0, rig.Gateway.ClientCount, "a stopped gateway admits nobody");
            }
        }

        private static byte[] Next(Hammered rig, long key, int timeoutMs)
        {
            ConcurrentQueue<byte[]> q = rig.Inbox.GetOrAdd(key, _ => new ConcurrentQueue<byte[]>());
            byte[] frame = null;
            SpinWait.SpinUntil(() => q.TryDequeue(out frame), timeoutMs);
            return frame;
        }

        // MEASUREMENT (4-core container, .NET 8 JIT; Unity Mono / IL2CPP is unmeasured): what one table-full eviction costs while the guard's lock is held. An address flood from 100,000 distinct sources makes every
        // 10,000th new key pay for it, on the thread that calls the gateway (the game's main thread), so a hitch is the price of a big botnet. The test only fails when it exceeds a very generous bound; the figure goes to the output.
        [Test]
        public void Verify_Measure_TheCostOfMakingRoomInAFullKeyedLimiter_IsAFewDozenMilliseconds_NotSeconds()
        {
            long now = 1_000_000;
            var limiter = new KeyedRateLimiter<string>(4, 0.5, 100_000, () => now);
            for (int i = 0; i < 100_000; i++)
            {
                now += 1;
                limiter.TryTake("10." + (i >> 16) + "." + ((i >> 8) & 255) + "." + (i & 255));
            }
            Assert.AreEqual(100_000, limiter.Count);
            var worst = 0L;
            var sw = new Stopwatch();
            for (int i = 0; i < 20_000; i++)
            {
                now += 1;
                sw.Restart();
                limiter.TryTake("192.168." + (i >> 8) + "." + (i & 255));
                sw.Stop();
                worst = Math.Max(worst, sw.ElapsedTicks * 1000 / Stopwatch.Frequency);
            }
            TestContext.Out.WriteLine("worst single TryTake that had to make room in a full 100,000-key limiter: " + worst + " ms (4-core container, .NET 8 JIT)");
            Assert.Less(worst, 1000, "one eviction pass must not take seconds");
            Assert.LessOrEqual(limiter.Count, 100_000);
        }

        // ================================================================== integer overflow in a budget
        // DEFECT (minor, configuration). The guard multiplies the configured cap by the shared-address factor in 32-bit arithmetic: a cap written as "unlimited" (int.MaxValue) times 4 wraps to a negative number,
        // DefenseControl.Scale turns that into 1, and the address that was meant to get MORE room (a household, a cafe, a carrier's NAT: it just proved that several accounts use it) is allowed one connection.
        // The Unity settings are range limited (1-64), but the options class is public and an operator's "no limit" is spelled int.MaxValue.
        [Test, Category(Defect)]
        public void Verify_Defect_AnUnlimitedCap_WrapsToOne_OnceTheAddressIsDetectedAsShared()
        {
            long now = 1_000_000;
            var g = new ConnectionGuard(new ConnectionGuardOptions { MaxConnectionsPerIp = int.MaxValue, MaxPreAuthPerIp = int.MaxValue, ConnectBurstPerAddress = 1000, ConnectBurstPerCoarse = 1000 }, () => now);
            for (int i = 0; i < 3; i++)
            {
                Assert.AreEqual(GuardVerdict.Allow, g.Admit(i, "10.1.1.1", false, out _));
                g.OnProven(i); // (finding V5: only proven connections vouch for an address: a login always comes from one)
                g.OnAuthenticated(i, "account-" + i);
            }
            Assert.IsTrue(g.IsShared("10.1.1.1"), "three distinct accounts make the address shared");
            Assert.AreEqual(GuardVerdict.Allow, g.Admit(10, "10.1.1.1", false, out _), "a cap of int.MaxValue is not reached by a fourth connection, shared address or not");
        }

        // ================================================================== what the Unity glue does (source-level checks: the glue itself can only be type-checked here)
        private static string RepoRoot([CallerFilePath] string here = "")
        {
            var starts = new List<string> { Environment.GetEnvironmentVariable("SM_REPO_ROOT"), here, AppContext.BaseDirectory };
            foreach (string start in starts)
            {
                if (string.IsNullOrEmpty(start))
                    continue;
                string dir = Directory.Exists(start) ? start : Path.GetDirectoryName(start);
                while (!string.IsNullOrEmpty(dir))
                {
                    if (Directory.Exists(Path.Combine(dir, "Networking", "Core", "Accounts")))
                        return dir;
                    dir = Path.GetDirectoryName(dir);
                }
            }
            return null;
        }

        private static string Source(string relative)
        {
            string root = RepoRoot();
            if (root == null)
                Assert.Ignore("the repository root (the folder that holds Networking/Core) was not found");
            string path = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(path))
                Assert.Ignore(relative + " is not part of this checkout");
            return File.ReadAllText(path);
        }

        // DEFECT (minor, wiring). PersistenceService.Metrics is where the gateway, the guard, the handlers and the registry count everything the security work asked for (sm_defense_level, sm_guard_unknown_address_total,
        // sm_guard_rejected_total, sm_account_*...). It is created as NullMetrics and nothing that ships ever assigns it: in a running game every one of those metrics is thrown away, including the "loud metric" that is
        // supposed to tell an operator that per-address limits have silently stopped working.
        [Test, Category(Defect)]
        public void Verify_Defect_NothingThatShipsAssignsPersistenceServiceMetrics_SoEverySecurityMetricIsDiscarded()
        {
            string root = RepoRoot();
            if (root == null)
                Assert.Ignore("the repository root was not found");
            var assigners = new List<string>();
            foreach (string dir in new[] { "Networking", "CustomEditor" })
            {
                string full = Path.Combine(root, dir);
                if (!Directory.Exists(full))
                    continue;
                foreach (string file in Directory.EnumerateFiles(full, "*.cs", SearchOption.AllDirectories))
                {
                    if (file.Replace('\\', '/').Contains("/Tests/"))
                        continue;
                    if (Regex.IsMatch(File.ReadAllText(file), @"PersistenceService\s*\.\s*Metrics\s*="))
                        assigners.Add(file);
                }
            }
            Assert.IsNotEmpty(assigners, "no production code sets PersistenceService.Metrics: the gateway counts into NullMetrics for the whole life of the process");
        }

        // DEFECT (minor, lifecycle). PersistenceService.Stop closes the sessions, then DISPOSES THE DATABASE, and only then disposes the gateway, whose worker threads may still be inside a database call (a login, a
        // character list) and which keeps accepting work until that point. The gateway (and with it the work queue) must stop first: nothing may start a database call that the next line is about to pull away.
        [Test, Category(Defect)]
        public void Verify_Defect_PersistenceServiceStop_DisposesTheDatabaseBeforeTheGatewayWhoseWorkersUseIt()
        {
            string text = Source("Networking/Core/Persistence/Game/PersistenceService.cs");
            int stop = text.IndexOf("public static void Stop()", StringComparison.Ordinal);
            Assert.GreaterOrEqual(stop, 0);
            string body = text.Substring(stop);
            int db = body.IndexOf("database.Dispose();", StringComparison.Ordinal);
            int gateway = body.IndexOf("gateway.Dispose();", StringComparison.Ordinal);
            Assert.Greater(db, 0);
            Assert.Greater(gateway, 0);
            Assert.Less(gateway, db, "the gateway is disposed AFTER the database it works on");
        }

        // ================================================================== the clock: wall clock injected for the database must not become the clock of every limit by accident
        // DOCUMENTED TRAP (not a failure): AccountHandlerContext.MonotonicMs falls back to NowMs when only NowMs was set, so a caller that passes the WALL clock to LocalAccountGateway.Create(nowMs: ...) (the
        // natural reading of "the clock") silently runs every limiter and deadline on it. Documented on Create and on MonotonicMs; this test pins the fallback so a change is a decision.
        [Test]
        public void Verify_Clock_OnlyAnExplicitMonotonicMs_OrNoClockAtAll_KeepsTheLimitersOffTheWallClock()
        {
            var wall = new ManualClock();
            var ctx = new AccountHandlerContext { NowMs = () => wall.NowMs };
            long before = ctx.MonotonicMs();
            wall.Advance(-3_600_000); // an NTP step back by an hour
            Assert.Less(ctx.MonotonicMs(), before, "with only NowMs set the limiters follow the wall clock (documented fallback for tests)");
            var real = new AccountHandlerContext();
            long a = real.MonotonicMs();
            Assert.GreaterOrEqual(real.MonotonicMs(), a, "no clock set: monotonic");
            Assert.AreNotEqual(real.NowMs(), real.MonotonicMs(), "the database clock (Unix ms) and the interval clock are different clocks");
            var both = new AccountHandlerContext { NowMs = () => wall.NowMs, MonotonicMs = MonotonicClock.Source };
            long m = both.MonotonicMs();
            wall.Advance(-3_600_000);
            Assert.GreaterOrEqual(both.MonotonicMs(), m, "an explicit monotonic clock is not moved by the wall clock");
        }
    }
}
#endif
