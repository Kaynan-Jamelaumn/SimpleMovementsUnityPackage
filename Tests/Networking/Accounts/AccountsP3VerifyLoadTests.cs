#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using GameNet.Accounts;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>A database whose lookup of a "hostile-" name blocks until released (a slow database, or a slow hash: the same thing for the queue), and whose character list can be told to fail once.</summary>
    internal sealed class P3vSlowDb : DelegatingDatabase
    {
        public new readonly ManualResetEventSlim Release = new ManualResetEventSlim(false); // 'new': the gate, not the database's Release
        public int Blocked;
        public volatile bool FailListOnce;
        public int Lists;
        /// <summary>The answer a PooledCharacterDatabase gives a refused token lookup (its refuse delegate: <c>new DeviceTokenUse { Status = s, Message = m }</c>); null = forward to the database.</summary>
        public volatile string RefuseUseWith;

        public P3vSlowDb(ICharacterDatabase inner) : base(inner)
        {
        }

        public override AccountRecord FindAccountByName(string name)
        {
            if (name != null && name.StartsWith("hostile-", StringComparison.Ordinal))
            {
                Interlocked.Increment(ref Blocked);
                Release.Wait(30_000);
            }
            return base.FindAccountByName(name);
        }

        public override DeviceTokenUse UseDeviceToken(string tokenHash, long nowMs, long ttlMs, string newTokenHash, long replayGraceMs)
        {
            string refuse = RefuseUseWith;
            if (refuse != null)
                return new DeviceTokenUse { Status = (DbStatus)Enum.Parse(typeof(DbStatus), refuse), Message = "refused before it ran" };
            return base.UseDeviceToken(tokenHash, nowMs, ttlMs, newTokenHash, replayGraceMs);
        }

        public override List<CharacterSummary> ListCharacters(string accountId, long nowMs)
        {
            Interlocked.Increment(ref Lists);
            if (FailListOnce)
            {
                FailListOnce = false;
                throw new DbUnavailableException("a transient failure between the rotation of a token and the list of characters");
            }
            return base.ListCharacters(accountId, nowMs);
        }
    }

    /// <summary>The gateway wiring of the hardening tests with a database of our own.</summary>
    internal sealed class P3vRig : IDisposable
    {
        public readonly ManualClock Clock = new ManualClock();
        public readonly ICharacterDatabase Db;
        public readonly AccountService Accounts;
        public readonly ServerIdentity Identity = ServerIdentity.Generate(new DeterministicRandom("p3v-rig-identity"));
        public readonly AccountSettings Settings = new AccountSettings { ServerName = "Rig" };
        public readonly LocalAccountGateway Gateway;
        public readonly AccountHandlerContext Ctx;
        public readonly AccountWorkQueue Work;
        public readonly TestMetricsRegistry Metrics = new TestMetricsRegistry();
        public readonly TestLogSink Sink = new TestLogSink();
        public readonly Dictionary<long, AccountClient> Clients = new Dictionary<long, AccountClient>();

        public P3vRig(ICharacterDatabase db, AccountPolicy policy, AccountWorkQueue work)
        {
            Db = db;
            Work = work;
            Accounts = new AccountService(Db, Clock, policy);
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
            Ctx.Hellos = new HelloBudget(10_000, 20_000, 1_000, 1_000, () => Clock.NowMs);
            Gateway = new LocalAccountGateway(Ctx, new ConnectionGuard(new ConnectionGuardOptions(), () => Clock.NowMs, null, Sink, Metrics));
            Gateway.SendToClient += (key, frame) =>
            {
                if (Clients.TryGetValue(key, out AccountClient c))
                    c.OnFrame(frame);
            };
        }

        public ServerTrust Pinned() => new ServerTrust(new[] { KeyText.Public(Identity.Current.Public) }, false, new MemoryKeyStore());

        public AccountClient Connect(long key, string ip, IResumeTokenStore store = null)
        {
            var client = new AccountClient("rig", Pinned(), new DeterministicRandom("p3v-client-" + key), "", () => Clock.NowMs);
            client.Send = f => Gateway.OnClientFrame(key, f);
            if (store != null)
                client.TokenStore = store;
            Clients[key] = client;
            Gateway.OpenClient(key, ip, false);
            client.Start();
            return client;
        }

        public AccountClient ConnectPumped(long key, string ip, IResumeTokenStore store = null)
        {
            AccountClient c = Connect(key, ip, store);
            PumpUntil(() => c.Phase >= ClientPhase.Secure);
            return c;
        }

        public void PumpUntil(Func<bool> done)
        {
            for (int i = 0; i < 600 && !done(); i++)
            {
                Gateway.Pump();
                Thread.Sleep(5);
            }
        }

        public void Dispose()
        {
            Gateway.Dispose();
            Db.Dispose();
        }
    }

    /// <summary>
    /// ADVERSARIAL VERIFICATION of the login path under load (accounts P3): admission, the bounded work queue, priority for honest players, shedding signals, exceptions, metrics, a hostile mix of 10^5 requests,
    /// wire compatibility with a client that never heard of tokens, and fuzzing of the new operations. Verify_* tests that FAIL are findings. Random tests print their seed.
    /// </summary>
    public class AccountsP3VerifyLoadTests
    {
        private const string Pw = "a-long-enough-pass-1";

        /// <summary>Bytes this thread has allocated so far (reached by reflection: not in .NET Standard 2.1); -1 when unknown.</summary>
        private static long Allocated()
        {
            System.Reflection.MethodInfo m = typeof(GC).GetMethod("GetAllocatedBytesForCurrentThread", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static, null, Type.EmptyTypes, null);
            return m == null ? -1 : (long)m.Invoke(null, null);
        }

        private static AccountPolicy Policy(Action<AccountPolicy> tweak = null)
        {
            var p = new AccountPolicy
            {
                PasswordIterations = PasswordHasher.MinIterations,
                RegistrationsPerAddressPerHour = 0,
                RegistrationsPerNetworkPerHour = 0,
                RegistrationsPerMinute = 0,
                HashAttemptsBurst = 0,
                ResumeAttemptsBurst = 0,
                TokenRandom = new DeterministicRandom("p3v-tokens"),
            };
            tweak?.Invoke(p);
            return p;
        }

        // ================================================================== priority: an honest resume or a known owner's login must not wait behind strangers
        private static void FillTheQueueWithStrangers(P3vRig rig, P3vSlowDb db, int strangers)
        {
            for (int k = 0; k < strangers; k++)
            {
                AccountClient hostile = rig.ConnectPumped(100 + k, "7.7.7." + (k + 1));
                Assert.AreEqual(ClientPhase.Secure, hostile.Phase);
                rig.Clock.Advance(2_000);
            }
            for (int k = 0; k < strangers; k++)
                rig.Clients[100 + k].Login("hostile-" + k, "wrong-password-" + k);
            Assert.IsTrue(SpinWait.SpinUntil(() => Volatile.Read(ref db.Blocked) >= 2, 5000), "two workers are held by the strangers' logins");
        }

        [Test]
        public void Verify_AnHonestResumeIsNotShedBehindLoginsOfUnknownAddresses()
        {
            var db = new P3vSlowDb(LocalFileDatabase.OpenInMemory());
            var queue = new AccountWorkQueue(false, 2, 2);
            using (var rig = new P3vRig(db, Policy(), queue))
            {
                var store = new MemoryResumeTokenStore();
                AccountClient maker = rig.ConnectPumped(1, "10.0.0.5", store);
                Assert.IsTrue(maker.Register("alice", Pw, "", true));
                rig.PumpUntil(() => maker.Phase == ClientPhase.LoggedIn);
                Assert.AreEqual(ClientPhase.LoggedIn, maker.Phase, maker.Message);
                maker.Logout(false);
                rig.Gateway.CloseClient(1);
                rig.Clock.Advance(3_000);
                AccountClient honest = rig.ConnectPumped(2, "10.0.0.5", store); // connected (secure) BEFORE the flood
                FillTheQueueWithStrangers(rig, db, 4);
                Assert.IsTrue(honest.TryAutoResume());
                LoginOutcome outcome = honest.Outcome;
                db.Release.Set();
                rig.PumpUntil(() => queue.Pending == 0);
                TestContext.Out.WriteLine("queue 2 workers + 2 waiting, all four held by logins of strangers; the owner's resume was answered: " + outcome + " " + honest.Message);
                Assert.AreNotEqual(LoginOutcome.Wait, outcome, "the resume of a remembered owner (one indexed read, no hash) was shed as 'busy' behind four logins of strangers: there is no priority lane");
            }
            queue.Dispose();
        }

        [Test]
        public void Verify_AKnownOwnersPasswordLoginIsNotShedBehindLoginsOfUnknownAddresses()
        {
            var db = new P3vSlowDb(LocalFileDatabase.OpenInMemory());
            var queue = new AccountWorkQueue(false, 2, 2);
            using (var rig = new P3vRig(db, Policy(), queue))
            {
                AccountClient maker = rig.ConnectPumped(1, "10.0.0.5");
                Assert.IsTrue(maker.Register("alice", Pw));
                rig.PumpUntil(() => maker.Phase == ClientPhase.LoggedIn);
                maker.Logout(false);
                rig.Gateway.CloseClient(1);
                rig.Clock.Advance(3_000);
                AccountClient owner = rig.ConnectPumped(2, "10.0.0.5"); // the address alice logged in from before
                FillTheQueueWithStrangers(rig, db, 4);
                owner.Login("alice", Pw);
                string answer = owner.Message;
                db.Release.Set();
                rig.PumpUntil(() => queue.Pending == 0);
                TestContext.Out.WriteLine("known owner's login while strangers hold the queue: '" + answer + "'");
                Assert.AreEqual(ClientPhase.LoggedIn, owner.Phase, "the owner at his usual address is told: " + answer);
            }
            queue.Dispose();
        }

        /// <summary>A player who is ALREADY in (list, enter, create) shares the queue with the flood too.</summary>
        [Test]
        public void Verify_ALoggedInPlayersRequestsAreNotShedBehindLoginsOfUnknownAddresses()
        {
            var db = new P3vSlowDb(LocalFileDatabase.OpenInMemory());
            var queue = new AccountWorkQueue(false, 2, 2);
            using (var rig = new P3vRig(db, Policy(), queue))
            {
                AccountClient player = rig.ConnectPumped(1, "10.0.0.5");
                Assert.IsTrue(player.Register("alice", Pw));
                rig.PumpUntil(() => player.Phase == ClientPhase.LoggedIn);
                rig.Clock.Advance(3_000);
                FillTheQueueWithStrangers(rig, db, 4);
                int busyBefore = (int)rig.Metrics.Value("sm_account_busy_total{op=\"list\"}");
                player.RefreshCharacters();
                int busyAfter = (int)rig.Metrics.Value("sm_account_busy_total{op=\"list\"}");
                db.Release.Set();
                rig.PumpUntil(() => queue.Pending == 0);
                Assert.AreEqual(busyBefore, busyAfter, "a logged-in player's character list was answered 'busy' because strangers' logins hold the shared queue");
            }
            queue.Dispose();
        }

        // ================================================================== bounded
        /// <summary>FINDING (low): the bound is on work IN FLIGHT (running + waiting). Work that has FINISHED but whose result nobody has applied yet is not counted, so a stalled Pump (a scene load, a hitch) lets completions pile up without limit.</summary>
        [Test]
        public void Verify_FinishedButUnpumpedWorkIsBounded()
        {
            using (var queue = new AccountWorkQueue(false, 2, 2))
            {
                int accepted = 0;
                var sw = Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < 1500)
                {
                    try
                    {
                        queue.Run(() => 1, r => { });
                        accepted++;
                    }
                    catch (BusyException)
                    {
                        Thread.Yield();
                    }
                }
                TestContext.Out.WriteLine("1.5 s without a single Pump: " + accepted + " requests accepted, " + queue.Ready + " finished results waiting (workers 2, capacity 2)");
                Assert.LessOrEqual(queue.Ready, 4 + 64, "unapplied results are unbounded: the memory of a stalled pump grows with the attack rate");
                queue.Pump(int.MaxValue, 0);
            }
        }

        // ================================================================== a flood through the REAL threaded queue
        [Test]
        public void Verify_AFloodThroughTheRealThreadedQueueIsShedWithBusyNeverThrowsAndNeverQueuesMoreThanTheBound()
        {
            var queue = new AccountWorkQueue(false, 2, 2);
            using (var rig = new P3vRig(LocalFileDatabase.OpenInMemory(), Policy(p => p.PasswordIterations = 50_000), queue))
            {
                for (int i = 0; i < 6; i++)
                    Assert.IsTrue(rig.Accounts.Register("victim" + i, "a-long-enough-pass-" + i, "20.0.0." + i).Ok);
                const int clients = 24;
                for (int k = 0; k < clients; k++)
                    rig.ConnectPumped(300 + k, "30.0." + (k / 200) + "." + (k % 200 + 1));
                var rng = new Random(2026);
                int maxInFlight = 0, maxReady = 0, sent = 0;
                var sw = Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < 4000)
                {
                    for (int k = 0; k < clients; k++)
                    {
                        AccountClient c = rig.Clients[300 + k];
                        if (!c.Busy && c.Phase == ClientPhase.Secure && !c.NeedsPassword)
                        {
                            rig.Clock.Advance(1_000);
                            if (rng.Next(3) == 0)
                                c.Resume(Enumerable.Range(0, 16).Select(i => (byte)rng.Next(256)).ToArray());
                            else
                                c.Login("victim" + rng.Next(6), "guess-" + rng.Next(100_000));
                            sent++;
                        }
                        else if (c.NeedsPassword)
                            c.GetType(); // a refused resume: the form is shown, the next loop sends a login
                    }
                    maxInFlight = Math.Max(maxInFlight, queue.Pending - queue.Ready);
                    maxReady = Math.Max(maxReady, queue.Ready);
                    rig.Gateway.Pump();
                    Thread.Sleep(1);
                }
                long busy = (long)(rig.Metrics.Value("sm_account_busy_total{op=\"login\"}") + rig.Metrics.Value("sm_account_busy_total{op=\"resume\"}"));
                TestContext.Out.WriteLine(sent + " requests in 4 s from " + clients + " clients into a queue of 2 workers + 2 places: " + busy + " answered busy, most in flight " + maxInFlight + ", most finished results waiting " + maxReady + ", metric names " + rig.Metrics.Names().Count);
                rig.PumpUntil(() => queue.Pending == 0);
                Assert.AreEqual(0, rig.Work.CompletionErrors);
                Assert.AreEqual(0, rig.Metrics.Value("sm_gateway_relay_errors_total"));
                Assert.LessOrEqual(maxInFlight, 2 + 2 + 2, "in flight beyond the bound (workers + capacity)");
                Assert.Greater(busy, 0, "the flood was shed");
                Assert.Less(rig.Metrics.Names().Count, 150);
            }
            queue.Dispose();
        }

        // ================================================================== a hostile mix of 10^5 requests through the real handler
        [Test]
        public void Verify_AHundredThousandHostileRequestsNeverEscapeAsExceptions_NorGrowTheMetricsNorStarveTheNextHonestPlayer()
        {
            int seed = 20261127;
            TestContext.Out.WriteLine("seed " + seed);
            var rng = new Random(seed);
            using (var rig = new GatewayRig(policy: Policy(), tweak: c => { }, inline: true))
            {
                // 150 real accounts, some remembered
                var honestTokens = new List<byte[]>();
                for (int i = 0; i < 150; i++)
                {
                    AccountResult r = rig.Accounts.Register("victim" + i, "a-long-enough-pass-" + i, "20." + (i / 200) + ".0." + (i % 200 + 1));
                    Assert.IsTrue(r.Ok, r.Message);
                    if (i % 3 == 0)
                    {
                        AccountResult l = rig.Accounts.Login("victim" + i, "a-long-enough-pass-" + i, "20." + (i / 200) + ".0." + (i % 200 + 1), false, true);
                        honestTokens.Add(l.ResumeToken);
                    }
                    rig.Clock.Advance(100);
                }
                rig.Clock.Advance(120_000);
                long memBefore = GC.GetTotalMemory(true);
                var exceptions = new List<string>();
                int frames = 0, connections = 0, ok = 0;
                var sw = Stopwatch.StartNew();
                var token = new byte[16];
                const int Connections = 1400, FramesEach = 72;
                for (int conn = 0; conn < Connections && exceptions.Count == 0; conn++)
                {
                    long key = 10_000 + conn;
                    string ip = "172.16." + (conn / 250) + "." + (conn % 250 + 1);
                    GatewayRig.Raw raw;
                    try
                    {
                        raw = rig.Open(key, ip);
                        raw.Handshake();
                    }
                    catch (Exception e)
                    {
                        exceptions.Add("handshake: " + e);
                        break;
                    }
                    connections++;
                    for (int f = 0; f < FramesEach; f++)
                    {
                        byte[] plain;
                        int kind = rng.Next(100);
                        if (kind < 40)
                            plain = AccountCodec.Login("victim" + rng.Next(160), rng.Next(60) == 0 ? "a-long-enough-pass-" + rng.Next(160) : "guess-" + rng.Next(1000), rng.Next(10) == 0);
                        else if (kind < 60)
                        {
                            rng.NextBytes(token);
                            plain = AccountCodec.Resume(token);
                        }
                        else if (kind < 70)
                            plain = AccountCodec.Register("new" + rng.Next(100_000), kind % 2 == 0 ? "a-long-enough-pass-9" : "short", null, rng.Next(2) == 0);
                        else if (kind < 76)
                            plain = AccountCodec.Resume(honestTokens[rng.Next(honestTokens.Count)]); // a stolen-and-replayed token, usually from the wrong network
                        else if (kind < 88)
                        {
                            plain = new byte[rng.Next(1, 60)];
                            rng.NextBytes(plain);
                            plain[0] = (byte)(rng.Next(2) == 0 ? rng.Next(0, 20) : rng.Next(0, 256));
                        }
                        else
                            plain = rng.Next(2) == 0 ? AccountCodec.LogOutEverywhere("x") : AccountCodec.Logout(rng.Next(2) == 0 ? token : null);
                        rig.Clock.Advance(1_600);
                        try
                        {
                            raw.SendSecure(plain);
                            frames++;
                        }
                        catch (InvalidOperationException)
                        {
                            break; // the session was closed (the server kicked it): the client cannot seal any more
                        }
                        catch (Exception e)
                        {
                            exceptions.Add("frame op 0x" + plain[0].ToString("x2") + ": " + e);
                            break;
                        }
                    }
                    if (raw.Session != null && !raw.Session.IsClosed)
                        raw.Session.Dispose();
                    rig.Gateway.CloseClient(key);
                    rig.Inbox.Remove(key);
                    if (rig.ToClient.Count > 50_000)
                        rig.ToClient.Clear();
                    if (rig.ToServer.Count > 50_000)
                        rig.ToServer.Clear();
                    if (rig.Events.Count > 50_000)
                        rig.Events.Clear();
                }
                sw.Stop();
                long memAfter = GC.GetTotalMemory(true);
                int names = rig.Metrics.Names().Count;
                TestContext.Out.WriteLine(connections + " connections, " + frames + " frames in " + sw.ElapsedMilliseconds + " ms (" + (frames * 1000L / Math.Max(1, sw.ElapsedMilliseconds)) + " frames/s); heap growth " + ((memAfter - memBefore) / 1024) + " KiB; distinct metric names " + names
                    + "; logins ok " + rig.Metrics.Value("sm_account_logins_total") + ", login failures " + rig.Metrics.Value("sm_account_login_failures_total") + ", resumes ok/need/wait " + rig.Metrics.Value("sm_account_resumes_total{result=\"ok\"}") + "/" + rig.Metrics.Value("sm_account_resumes_total{result=\"need_password\"}") + "/" + rig.Metrics.Value("sm_account_resumes_total{result=\"wait\"}") + ", spray penalties " + rig.Accounts.Throttle.SprayPenalties);
                CollectionAssert.IsEmpty(exceptions, "an exception escaped through the gateway");
                Assert.GreaterOrEqual(frames, 90_000, "the run is the size it claims");
                Assert.AreEqual(0, rig.Metrics.Value("sm_gateway_relay_errors_total"));
                Assert.AreEqual(0, rig.Work.CompletionErrors);
                Assert.Less(names, 150, "the metric names are bounded: " + string.Join(", ", rig.Metrics.Names().Where(n => n.Contains("{")).Take(60)));
                foreach (string n in rig.Metrics.Names())
                {
                    StringAssert.DoesNotContain("victim", n);
                    StringAssert.DoesNotContain("172.16", n);
                }
                Assert.Less(memAfter - memBefore, 40L * 1024 * 1024, "heap growth over the run");
                // the next honest player, from a clean address, with a good token, and with a password
                rig.Clock.Advance(10 * 60_000);
                AccountResult resumed = rig.Accounts.Resume(honestTokens[0], "20.0.0.1");
                AccountResult login = rig.Accounts.Login("victim1", "a-long-enough-pass-1", "203.0.113.77");
                ok = (resumed.Ok ? 1 : 0) + (login.Ok ? 1 : 0);
                Assert.IsTrue(login.Ok, "an honest login from a clean address after the storm: " + login.Message);
                TestContext.Out.WriteLine("after the storm: resume " + (resumed.Ok ? "ok" : resumed.Message) + ", password login " + (login.Ok ? "ok" : login.Message));
            }
        }

        // ================================================================== the answer to a resume must not be lost to a failure AFTER the token was rotated
        /// <summary>
        /// FINDING: the token is rotated in the database, and THEN the character list is read for the answer. A transient database error between the two means the new token is never delivered, the client keeps the old one, and
        /// after the two-minute grace that old token is a "replay": every token of the account is revoked and an alarm is raised. A hiccup of the database turns remembered owners into logged-out, alarmed ones on ALL their devices.
        /// </summary>
        [TestCase(false)] // the control: no hiccup, the same sequence of events (this one must pass)
        [TestCase(true)]
        public void Verify_ADatabaseHiccupAfterTheRotationDoesNotRevokeEveryDeviceOfTheOwner(bool hiccup)
        {
            var db = new P3vSlowDb(LocalFileDatabase.OpenInMemory());
            using (var rig = new P3vRig(db, Policy(), new AccountWorkQueue(true)))
            {
                var phone = new MemoryResumeTokenStore();
                var pc = new MemoryResumeTokenStore();
                AccountClient a = rig.Connect(1, "10.0.0.5", phone);
                Assert.IsTrue(a.Register("alice", Pw, "", true));
                Assert.AreEqual(ClientPhase.LoggedIn, a.Phase, a.Message);
                a.Logout(false);
                rig.Gateway.CloseClient(1);
                rig.Clock.Advance(3_000);
                AccountClient b = rig.Connect(2, "10.0.0.5", pc);
                Assert.IsTrue(b.Login("alice", Pw, true));
                Assert.AreEqual(ClientPhase.LoggedIn, b.Phase, b.Message);
                b.Logout(false);
                rig.Gateway.CloseClient(2);
                rig.Clock.Advance(3_000);

                // the phone reconnects while the database hiccups once, between the rotation and the list
                db.FailListOnce = hiccup;
                AccountClient c = rig.Connect(3, "10.0.0.5", phone);
                Assert.IsTrue(c.TryAutoResume());
                if (hiccup)
                    Assert.AreNotEqual(ClientPhase.LoggedIn, c.Phase, "the answer was lost");
                rig.Gateway.CloseClient(3);
                rig.Clock.Advance(5 * 60_000); // the player tries again after a few minutes (past the two-minute grace)
                AccountClient d = rig.Connect(4, "10.0.0.5", phone);
                Assert.IsTrue(d.TryAutoResume());
                TestContext.Out.WriteLine("hiccup=" + hiccup + ": the phone's second resume after the hiccup: phase " + d.Phase + ", needs password " + d.NeedsPassword);
                rig.Gateway.CloseClient(4);
                rig.Clock.Advance(3_000);
                // the PC, which never had any problem
                AccountClient e = rig.Connect(5, "10.0.0.5", pc);
                Assert.IsTrue(e.TryAutoResume());
                Assert.AreEqual(ClientPhase.LoggedIn, e.Phase, "the owner's other device lost its remembered login because of the phone's lost answer: " + e.Message + " (need password: " + e.NeedsPassword + ")");
            }
        }

        // ================================================================== what a busy answer does to the player
        /// <summary>
        /// FINDING: a busy answer to the ONE automatic resume is a <see cref="LoginOutcome.Wait"/> with a retry time, but the client allows only one resume per connection: it can never use that time. The player sees the login form
        /// (the token is kept) and types the password, which costs the server the hash the token was meant to save. After a hub restart (everybody reconnects at once, a queue of a few places) that is almost everybody.
        /// </summary>
        [Test]
        public void Verify_ABusyAnswerToTheAutomaticResumeIsRetriedAfterTheTimeTheServerNamed()
        {
            var queue = new AccountWorkQueue(false, 1, 1);
            var release = new ManualResetEventSlim(false);
            var started = new ManualResetEventSlim(false);
            using (var rig = new P3vRig(LocalFileDatabase.OpenInMemory(), Policy(), queue))
            {
                var store = new MemoryResumeTokenStore();
                AccountClient maker = rig.ConnectPumped(1, "10.0.0.5", store);
                Assert.IsTrue(maker.Register("alice", Pw, "", true));
                rig.PumpUntil(() => maker.Phase == ClientPhase.LoggedIn);
                maker.Logout(false);
                rig.Gateway.CloseClient(1);
                rig.Clock.Advance(3_000);
                AccountClient c = rig.ConnectPumped(2, "10.0.0.5", store);
                queue.Run(() => { started.Set(); release.Wait(20_000); return 1; }, r => { });
                Assert.IsTrue(started.Wait(5000));
                queue.Run(() => 1, r => { });
                Assert.IsTrue(c.TryAutoResume());
                Assert.AreEqual(LoginOutcome.Wait, c.Outcome);
                long retry = c.RetryAfterMs;
                release.Set();
                rig.PumpUntil(() => queue.Pending == 0);
                rig.Clock.Advance(retry + 1);
                bool retried = c.TryAutoResume();
                TestContext.Out.WriteLine("busy resume, retry time " + retry + " ms: the same connection may resume again after it: " + retried);
                Assert.IsTrue(retried, "the one resume of the connection is spent on a 'busy': the client cannot retry after the time the server named and the player is sent to the password form");
            }
            queue.Dispose();
        }

        // ================================================================== the cost of a mass of unknown tokens on PostgreSQL
        private static System.Data.Common.DbConnection OpenRaw(string connection)
        {
            Type t = Type.GetType("Npgsql.NpgsqlConnection, Npgsql");
            Assert.IsNotNull(t, "Npgsql is not available");
            var c = (System.Data.Common.DbConnection)Activator.CreateInstance(t, connection);
            c.Open();
            return c;
        }

        private static string Scalar(System.Data.Common.DbConnection c, string sql)
        {
            using (System.Data.Common.DbCommand cmd = c.CreateCommand())
            {
                cmd.CommandText = sql;
                object o = cmd.ExecuteScalar();
                return o == null ? "" : o.ToString();
            }
        }

        private static List<string> Plan(System.Data.Common.DbConnection c, string sql)
        {
            var lines = new List<string>();
            using (System.Data.Common.DbCommand cmd = c.CreateCommand())
            {
                cmd.CommandText = sql;
                using (System.Data.Common.DbDataReader r = cmd.ExecuteReader())
                    while (r.Read())
                        lines.Add(r.GetString(0));
            }
            return lines;
        }

        [Test]
        public void Verify_AnUnknownTokenCostsOneIndexedLookupOnAMillionRowsOfPostgreSQL()
        {
            string connection = Environment.GetEnvironmentVariable("SM_TEST_POSTGRES");
            if (string.IsNullOrEmpty(connection) || !SqlCharacterDatabase.IsDriverAvailable(SqlDialectKind.PostgreSql))
                Assert.Ignore("Set SM_TEST_POSTGRES.");
            var options = new SqlOptions { Dialect = SqlDialectKind.PostgreSql, ConnectionString = connection };
            SqlCharacterDatabase.DropAll(options);
            using (var db = new SqlCharacterDatabase(options))
            using (System.Data.Common.DbConnection raw = OpenRaw(connection))
            {
                var sw = Stopwatch.StartNew();
                using (System.Data.Common.DbCommand cmd = raw.CreateCommand())
                {
                    cmd.CommandTimeout = 300;
                    cmd.CommandText = "INSERT INTO sm_devices (token_hash, prev_hash, account_id, created_ms, expires_ms, last_used_ms, rotated_ms, session_gen, source) "
                        + "SELECT encode(sha256(convert_to('t' || i, 'UTF8')), 'hex'), CASE WHEN i % 2 = 0 THEN encode(sha256(convert_to('p' || i, 'UTF8')), 'hex') ELSE '' END, 'acct-' || (i / 5), 1, 99999999999999, 1, 0, 1, 'net4/24' FROM generate_series(1, 1000000) i";
                    cmd.ExecuteNonQuery();
                    cmd.CommandText = "ANALYZE sm_devices";
                    cmd.ExecuteNonQuery();
                }
                long rows = long.Parse(Scalar(raw, "SELECT count(*) FROM sm_devices"), CultureInfo.InvariantCulture);
                TestContext.Out.WriteLine("sm_devices filled with " + rows + " rows in " + sw.ElapsedMilliseconds + " ms");
                string probe = "ab" + new string('0', 62);
                List<string> byToken = Plan(raw, "EXPLAIN SELECT token_hash FROM sm_devices WHERE token_hash = '" + probe + "' FOR UPDATE");
                List<string> byPrev = Plan(raw, "EXPLAIN SELECT token_hash FROM sm_devices WHERE prev_hash = '" + probe + "' FOR UPDATE");
                TestContext.Out.WriteLine("plan by token_hash: " + string.Join(" | ", byToken.Select(l => l.Trim())));
                TestContext.Out.WriteLine("plan by prev_hash:  " + string.Join(" | ", byPrev.Select(l => l.Trim())));
                // a prepared statement with a GENERIC plan (what a pool with auto-prepare would use): the partial index needs the parameter to be provably non-empty
                using (System.Data.Common.DbCommand cmd = raw.CreateCommand())
                {
                    cmd.CommandText = "SET plan_cache_mode = force_generic_plan; PREPARE q(text) AS SELECT token_hash FROM sm_devices WHERE prev_hash = $1";
                    cmd.ExecuteNonQuery();
                }
                List<string> generic = Plan(raw, "EXPLAIN EXECUTE q('" + probe + "')");
                TestContext.Out.WriteLine("generic plan by prev_hash: " + string.Join(" | ", generic.Select(l => l.Trim())));
                Assert.IsFalse(byToken.Any(l => l.Contains("Seq Scan")), "a lookup by token hash scans the table");
                Assert.IsFalse(byPrev.Any(l => l.Contains("Seq Scan")), "a lookup by the previous hash scans the table");
                bool genericScan = generic.Any(l => l.Contains("Seq Scan"));

                var rng = new Random(77);
                var hash = new byte[32];
                const int N = 3000;
                var times = new double[N];
                for (int i = 0; i < N; i++)
                {
                    rng.NextBytes(hash);
                    string key = Hex.Encode(hash);
                    long t0 = Stopwatch.GetTimestamp();
                    DeviceTokenUse use = db.UseDeviceToken(key, 1_000, 1_000_000, Hex.Encode(new byte[32]), 120_000);
                    times[i] = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
                    Assert.AreEqual(DbStatus.NotFound, use.Status);
                }
                Array.Sort(times);
                TestContext.Out.WriteLine(N + " unknown-token lookups in a table of " + rows + " rows: median " + times[N / 2].ToString("0.000", CultureInfo.InvariantCulture) + " ms, p99 " + times[(int)(N * 0.99)].ToString("0.000", CultureInfo.InvariantCulture) + " ms, max " + times[N - 1].ToString("0.000", CultureInfo.InvariantCulture)
                    + " ms (one connection, localhost); a generic prepared plan on prev_hash " + (genericScan ? "FALLS BACK TO A SEQUENTIAL SCAN" : "still uses the index"));
                Assert.Less(times[N / 2], 20.0, "median milliseconds for an unknown token");
            }
        }

        // ================================================================== a database that SHEDS (status answer, not an exception)
        /// <summary>
        /// FINDING: <see cref="PooledCharacterDatabase"/> answers a refused call that returns a status (queue full, breaker open, deadline) with <see cref="DbStatus.Throttled"/> / <see cref="DbStatus.Unavailable"/> in a
        /// <see cref="DeviceTokenUse"/>, NOT with an exception (PooledCharacterDatabase.cs line 265-267). The account service only turns exceptions into "wait": a refused lookup is read as an unknown token, so every remembered player
        /// is told <see cref="LoginOutcome.NeedPassword"/> and the client DELETES its token, during exactly the incident that resume tokens exist for. (It also counts a failure against the address.)
        /// </summary>
        [TestCase("Throttled")]
        [TestCase("Unavailable")]
        [TestCase("Denied")]
        public void Verify_ADatabaseThatShedsTheTokenLookupIsAWaitAndTheTokenIsKept(string status)
        {
            var db = new P3vSlowDb(LocalFileDatabase.OpenInMemory());
            using (var rig = new P3vRig(db, Policy(), new AccountWorkQueue(true)))
            {
                var store = new MemoryResumeTokenStore();
                AccountClient maker = rig.Connect(1, "10.0.0.5", store);
                Assert.IsTrue(maker.Register("alice", Pw, "", true));
                Assert.AreEqual(ClientPhase.LoggedIn, maker.Phase, maker.Message);
                maker.Logout(false);
                rig.Gateway.CloseClient(1);
                rig.Clock.Advance(3_000);
                db.RefuseUseWith = status;
                AccountClient c = rig.Connect(2, "10.0.0.5", store);
                Assert.IsTrue(c.TryAutoResume());
                TestContext.Out.WriteLine("the pool refused the token lookup with " + status + ": the client was told " + c.Outcome + ", needs password " + c.NeedsPassword + ", token still stored: " + (store.Load(c.ServerFingerprint) != null));
                rig.Gateway.CloseClient(2);
                db.RefuseUseWith = null;
                rig.Clock.Advance(3_000);
                AccountClient later = rig.Connect(3, "10.0.0.5", store);
                Assert.IsTrue(later.TryAutoResume(), "the token was forgotten by the client after a database that was only busy");
                Assert.AreEqual(ClientPhase.LoggedIn, later.Phase, "a busy database cost the player the remembered login (outcome of the refused resume: " + c.Outcome + ")");
            }
        }

        // ================================================================== wire compatibility
        /// <summary>
        /// The server info reader of every client built before the resume work: the optional trailing invite byte, then ExpectEnd (exactly the bytes the old server wrote). A server with tokens ON (the default) appends one more byte.
        /// </summary>
        private static ServerInfoMessage ReadServerInfoAsBeforeTokens(FrameReader r)
        {
            var m = new ServerInfoMessage
            {
                Version = r.U16(),
                ServerName = r.String(AccountLimits.ServerName),
                AllowRegistration = r.Bool(),
                DevLogin = r.Bool(),
                AutoEnter = r.Bool(),
                MaxCharacters = r.U8(),
            };
            if (!r.AtEnd)
                m.InviteRequired = r.Bool();
            r.ExpectEnd();
            return m;
        }

        [Test]
        public void Verify_AClientThatNeverHeardOfTokensCanReadTheServerInfoOfAServerWithTokensOn()
        {
            using (var rig = new GatewayRig(policy: Policy()))
            {
                Assert.IsTrue(rig.Accounts.Policy.ResumeTokens, "tokens are on by default");
                GatewayRig.Raw raw = rig.Open(2, "10.0.0.6");
                var init = new SecureInitiator(rig.Identity.Current.Public, null, new DeterministicRandom("old-client"));
                byte[] hello = init.CreateHello();
                raw.FirstHello(hello);
                raw.Send(SecureChannelProtocol.BuildCookieHello(raw.Cookie, hello));
                List<byte[]> frames = raw.Drain();
                Assert.IsTrue(init.TryFinish(frames[0], out SecureSession session));
                Assert.IsTrue(session.TryOpen(frames[1], null, out byte[] info));
                ProtocolException thrown = null;
                try
                {
                    ReadServerInfoAsBeforeTokens(new FrameReader(info, 1));
                }
                catch (ProtocolException e)
                {
                    thrown = e;
                }
                Assert.IsNull(thrown, "an older client cannot parse the server info of a server with resume tokens on (default): " + (thrown != null ? thrown.Message : "") + " -- bytes " + Hex.Encode(info));
            }
        }

        // ================================================================== fuzzing the new operations
        [Test]
        public void Verify_FuzzedFramesOfTheNewOperationsOnlyEverCostAProtocolViolation_AndMemoryStaysBounded()
        {
            int seed = 987654321;
            TestContext.Out.WriteLine("seed " + seed);
            var rng = new Random(seed);
            var token = Enumerable.Range(0, 16).Select(i => (byte)(i * 7)).ToArray();
            var bases = new List<byte[]>
            {
                AccountCodec.Login("al", "pw"), AccountCodec.Login("al", "pw", true), AccountCodec.Register("al", "pw", null, true), AccountCodec.Register("al", "pw", "code", true),
                AccountCodec.Resume(token), AccountCodec.LogOutEverywhere("pw"), AccountCodec.Logout(token), AccountCodec.Logout(), AccountCodec.Ping(7), AccountCodec.ChangePassword("a", "b"),
                AccountCodec.Redeem("t", new byte[AccountLimits.SecretBytes]), AccountCodec.EnterWorld("x"), AccountCodec.DevLogin(),
            };
            var exceptions = new List<string>();
            long memBefore = GC.GetTotalMemory(true);
            int frames = 0;
            using (var rig = new GatewayRig(policy: Policy(), inline: true))
            {
                for (int conn = 0; conn < 120; conn++)
                {
                    long key = 5000 + conn;
                    GatewayRig.Raw raw = rig.Open(key, "10.7." + (conn / 250) + "." + (conn % 250 + 1));
                    raw.Handshake();
                    for (int f = 0; f < 250; f++)
                    {
                        byte[] frame = (byte[])bases[rng.Next(bases.Count)].Clone();
                        switch (rng.Next(6))
                        {
                            case 0: if (frame.Length > 1) frame[rng.Next(1, frame.Length)] ^= (byte)(1 << rng.Next(8)); break;
                            case 1: Array.Resize(ref frame, rng.Next(1, frame.Length + 1)); break;
                            case 2: { int old = frame.Length; Array.Resize(ref frame, old + rng.Next(1, 40)); for (int i = old; i < frame.Length; i++) frame[i] = (byte)rng.Next(256); break; }
                            case 3: frame[0] = (byte)rng.Next(256); break;
                            case 4: if (frame.Length > 2) { frame[1] = (byte)rng.Next(256); } break;
                            default: { var big = new byte[rng.Next(1, 1500)]; rng.NextBytes(big); big[0] = frame[0]; frame = big; break; }
                        }
                        rig.Clock.Advance(26_000); // a quarter-minute: the violation score decays between frames, so one connection can take many
                        try
                        {
                            raw.SendSecure(frame);
                            frames++;
                        }
                        catch (InvalidOperationException)
                        {
                            break;
                        }
                        catch (Exception e)
                        {
                            exceptions.Add("op 0x" + frame[0].ToString("x2") + " len " + frame.Length + " hex " + Hex.Encode(frame, 0, Math.Min(frame.Length, 48)) + ": " + e.GetType().Name + " " + e.Message);
                        }
                    }
                    rig.Gateway.CloseClient(key);
                    rig.Inbox.Remove(key);
                    rig.ToClient.Clear();
                    rig.ToServer.Clear();
                    rig.Events.Clear();
                }
                Assert.AreEqual(0, rig.Work.CompletionErrors);
                Assert.Less(rig.Metrics.Names().Count, 150, "bounded metric names");
            }
            long memAfter = GC.GetTotalMemory(true);
            TestContext.Out.WriteLine(frames + " fuzzed frames sent; exceptions " + exceptions.Count + "; heap growth " + ((memAfter - memBefore) / 1024) + " KiB");
            CollectionAssert.IsEmpty(exceptions.Take(5).ToList());
            Assert.Less(memAfter - memBefore, 30L * 1024 * 1024);
        }

        [Test]
        public void Verify_AMillionMutatedReplyFramesOnlyEverThrowProtocolException_WithBoundedAllocation()
        {
            int seed = 31337;
            TestContext.Out.WriteLine("seed " + seed);
            var rng = new Random(seed);
            byte[] token = Enumerable.Range(0, 16).Select(i => (byte)i).ToArray();
            var corpus = new List<byte[]>
            {
                AccountCodec.ServerInfo(new ServerInfoMessage { ServerName = "S", AllowRegistration = true, ResumeSupported = true, InviteRequired = true }),
                AccountCodec.LoginResult(new LoginResultMessage { Ok = true, AccountName = "al", ResumeToken = token }),
                AccountCodec.LoginResult(new LoginResultMessage { Ok = false, Message = "x", RetryAfterMs = 5, Outcome = LoginOutcome.Wait }),
                AccountCodec.LoggedOutEverywhere(new SimpleResultMessage { Ok = true, Message = "bye" }),
                AccountCodec.Characters(new CharactersMessage { Entries = { new CharacterListEntry { Id = "i", Name = "n", Card = "c", LastPlayedMs = 5, Online = true } }, Message = "m" }),
                AccountCodec.Redirect(new RedirectMessage { Host = "h", Port = 5, TransferId = "t", Secret = new byte[AccountLimits.SecretBytes] }),
            };
            long allocWorst = 0;
            int other = 0;
            for (int i = 0; i < 1_000_000; i++)
            {
                byte[] f = (byte[])corpus[rng.Next(corpus.Count)].Clone();
                int mutations = rng.Next(1, 4);
                for (int m = 0; m < mutations; m++)
                {
                    switch (rng.Next(4))
                    {
                        case 0: f[rng.Next(f.Length)] = (byte)rng.Next(256); break;
                        case 1: Array.Resize(ref f, Math.Max(1, rng.Next(0, f.Length + 1))); break;
                        case 2: Array.Resize(ref f, f.Length + rng.Next(1, 20)); break;
                        default: f[rng.Next(f.Length)] ^= (byte)(1 << rng.Next(8)); break;
                    }
                }
                long a0 = Allocated();
                try
                {
                    var r = new FrameReader(f, 1);
                    switch (f[0])
                    {
                        case AccountOps.ServerInfo: AccountCodec.ReadServerInfo(r); break;
                        case AccountOps.LoginResult: AccountCodec.ReadLoginResult(r); break;
                        case AccountOps.Characters: AccountCodec.ReadCharacters(r); break;
                        case AccountOps.Redirect: AccountCodec.ReadRedirect(r); break;
                        default: AccountCodec.ReadSimpleResult(r); break;
                    }
                }
                catch (ProtocolException)
                {
                }
                catch (Exception e)
                {
                    other++;
                    if (other < 5)
                        TestContext.Out.WriteLine("non-protocol exception: " + e.GetType().Name + " " + e.Message + " on " + Hex.Encode(f));
                }
                allocWorst = Math.Max(allocWorst, Allocated() - a0);
            }
            TestContext.Out.WriteLine("1,000,000 mutated frames: " + other + " exceptions other than ProtocolException; the worst single decode allocated " + allocWorst + " bytes");
            Assert.AreEqual(0, other);
            if (allocWorst >= 0)
                Assert.Less(allocWorst, 64 * 1024);
        }
    }
}
#endif
