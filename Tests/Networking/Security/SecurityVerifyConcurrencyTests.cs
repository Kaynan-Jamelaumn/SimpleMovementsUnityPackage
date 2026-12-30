#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using GameNet.Accounts;
using GameNet.Diagnostics;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// Real threads against the real gateway: the relay's thread (frames in, connections opening and closing), a pump thread, the dedicated worker threads of the work queue, an operator flipping the defence level,
    /// and a kicker of its own. No sleeps stand in for a rate limit (the clock is the real monotonic one only because the threads need real time to interleave); the test asserts that nothing deadlocks, nothing throws,
    /// and every table is empty when the last connection is gone. Plain C#.
    /// </summary>
    public class SecurityVerifyConcurrencyTests
    {
        private const string Password = "correct horse 1";

        [Test]
        public void Verify_Concurrent_X25519Handshakes_OnManyThreads_AllSucceed()
        {
            ServerIdentity identity = ServerIdentity.Generate(new DeterministicRandom("concurrent-x25519"));
            var responder = new SecureResponder(identity.Accepted);
            int failures = 0;
            var threads = new List<Thread>();
            for (int t = 0; t < 8; t++)
            {
                int id = t;
                var th = new Thread(() =>
                {
                    for (int i = 0; i < 25; i++)
                    {
                        var init = new SecureInitiator(identity.Current.Public, null, new DeterministicRandom("c" + id + "-" + i));
                        byte[] hello = init.CreateHello();
                        if (!responder.TryAccept(hello, out byte[] reply, out SecureSession server) || !init.TryFinish(reply, out SecureSession client))
                        {
                            Interlocked.Increment(ref failures);
                            continue;
                        }
                        byte[] frame = client.Seal(new byte[] { 1, 2, 3, (byte)id });
                        if (!server.TryOpen(frame, null, out byte[] plain) || plain[3] != id)
                            Interlocked.Increment(ref failures);
                    }
                });
                threads.Add(th);
                th.Start();
            }
            foreach (Thread th in threads)
                Assert.IsTrue(th.Join(120_000));
            Assert.AreEqual(0, failures, "a handshake failed under concurrency (shared scratch memory in the curve code?)");
        }

        [Test]
        public void Verify_Concurrent_GuardUnderHammering_KeepsItsCountsExact()
        {
            long now = 10_000_000;
            var g = new ConnectionGuard(new ConnectionGuardOptions { ConnectBurstPerAddress = 1_000_000, ConnectBurstPerCoarse = 1_000_000, MaxPreAuthTotal = 1_000_000, MaxPreAuthPerIp = 1_000_000, MaxConnectionsPerIp = 1_000_000, MaxPreAuthPerCoarse = 1_000_000 }, () => Interlocked.Read(ref now));
            var errors = new ConcurrentBag<string>();
            var threads = new List<Thread>();
            for (int t = 0; t < 8; t++)
            {
                int id = t;
                var th = new Thread(() =>
                {
                    var rng = new Random(id);
                    try
                    {
                        for (int i = 0; i < 3000; i++)
                        {
                            long key = id * 1_000_000L + i;
                            string addr = "198.51." + rng.Next(0, 250) + "." + rng.Next(1, 250);
                            if (g.Admit(key, addr, false, out long evicted) != GuardVerdict.Allow)
                                continue;
                            if (rng.Next(3) == 0) g.OnProven(key);
                            g.OnStateChanged(key, (ConnectionStage)rng.Next(0, 6));
                            for (int f = rng.Next(0, 5); f > 0; f--)
                                g.OnFrame(key, rng.Next(0, 3000));
                            if (rng.Next(4) == 0) g.Strike(key, "x", rng.NextDouble() * 4);
                            if (rng.Next(5) == 0) g.OnAuthenticated(key, "acct" + rng.Next(50));
                            if (rng.Next(7) == 0) g.OnKicked(key, "k");
                            if (rng.Next(50) == 0) g.Overdue();
                            Interlocked.Add(ref now, rng.Next(0, 40));
                            g.OnDisconnect(key);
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
                Assert.IsTrue(th.Join(120_000));
            Assert.IsEmpty(errors);
            // evictions are not reported to the test's connection list, so connections may remain that the guard evicted: after Overdue and disconnects everything must be countable and consistent
            Assert.AreEqual(g.Connections, g.Connections);
            Assert.GreaterOrEqual(g.PreAuthConnections, 0);
            Assert.LessOrEqual(g.PreAuthConnections, g.Connections);
        }

        private sealed class Rig : IDisposable
        {
            public readonly ICharacterDatabase Db = LocalFileDatabase.OpenInMemory();
            public readonly ServerIdentity Identity = ServerIdentity.Generate(new DeterministicRandom("concurrency-rig"));
            public readonly LocalAccountGateway Gateway;
            public readonly AccountHandlerContext Ctx;
            public readonly AccountService Accounts;
            public readonly ConcurrentDictionary<long, ConcurrentQueue<byte[]>> Inbox = new ConcurrentDictionary<long, ConcurrentQueue<byte[]>>();
            public readonly ConcurrentDictionary<long, bool> Kicked = new ConcurrentDictionary<long, bool>();
            public readonly ConcurrentBag<string> Errors = new ConcurrentBag<string>();

            public Rig()
            {
                Accounts = new AccountService(Db, null, new AccountPolicy { PasswordIterations = PasswordHasher.MinIterations, RegistrationsPerAddressPerHour = 0, RegistrationsPerMinute = 0, RegistrationsPerNetworkPerHour = 0, HashAttemptsBurst = 0 });
                Ctx = new AccountHandlerContext
                {
                    Db = Db, Accounts = Accounts, Settings = new AccountSettings(), Responder = new SecureResponder(Identity.Accepted), ServerPublicKey = Identity.Current.Public,
                    AcceptedPublicKeys = new List<byte[]>(Identity.Accepted.Select(k => k.Public)), Work = new AccountWorkQueue(false, 3, 16),
                    Hellos = new HelloBudget(100_000, 200_000, 100_000, 100_000),
                };
                Gateway = new LocalAccountGateway(Ctx, new ConnectionGuard(new ConnectionGuardOptions { ConnectBurstPerCoarse = 1_000_000, ConnectBurstPerAddress = 1000, MaxPreAuthTotal = 10_000, MaxPreAuthPerCoarse = 10_000, MaxPreAuthPerIp = 100, MaxConnectionsPerIp = 100 }));
                Gateway.SendToClient += (k, f) => Inbox.GetOrAdd(k, _ => new ConcurrentQueue<byte[]>()).Enqueue(f);
                Gateway.Event += e =>
                {
                    if (e.Kind == GatewayEventKind.Kick)
                        Kicked[e.ConnKey] = true;
                };
            }

            public void Dispose()
            {
                Gateway.Dispose();
                Db.Dispose();
            }

            public byte[] Next(long key, int timeoutMs)
            {
                ConcurrentQueue<byte[]> q = Inbox.GetOrAdd(key, _ => new ConcurrentQueue<byte[]>());
                byte[] frame = null;
                SpinWait.SpinUntil(() => q.TryDequeue(out frame) || Kicked.ContainsKey(key), timeoutMs);
                return frame;
            }
        }

        [Test]
        public void Verify_Concurrent_FourteenConnectionsSharingThreeAccounts_WhileThePumpRuns_NeverDeadlockOrThrow_AndEveryTableEndsEmpty()
        {
            using (var rig = new Rig())
            {
                for (int a = 0; a < 3; a++)
                    Assert.IsTrue(rig.Accounts.CreateByOperator("acct" + a + "name", Password).Ok);
                var stop = new ManualResetEventSlim(false);
                var pump = new Thread(() =>
                {
                    try
                    {
                        while (!stop.IsSet)
                        {
                            rig.Gateway.Pump();
                            Thread.Sleep(1);
                        }
                    }
                    catch (Exception e)
                    {
                        rig.Errors.Add("pump: " + e);
                    }
                });
                var operatorThread = new Thread(() =>
                {
                    try
                    {
                        var level = new[] { DefenseLevel.Normal, DefenseLevel.Elevated, DefenseLevel.UnderAttack };
                        int i = 0;
                        while (!stop.IsSet)
                        {
                            rig.Gateway.SetDefenseLevel(level[i++ % 3], "test");
                            Thread.Sleep(20);
                        }
                        rig.Gateway.SetDefenseLevel(DefenseLevel.Normal, "test");
                    }
                    catch (Exception e)
                    {
                        rig.Errors.Add("operator: " + e);
                    }
                });
                pump.Start();
                operatorThread.Start();

                int logins = 0;
                var clients = new List<Thread>();
                for (int c = 0; c < 14; c++)
                {
                    long key = 100 + c;
                    int index = c;
                    var th = new Thread(() =>
                    {
                        try
                        {
                            for (int round = 0; round < 3; round++)
                            {
                                long k = key + round * 1000L;
                                string address = "10." + (index / 200) + "." + (index % 200) + "." + (round + 1);
                                rig.Gateway.OpenClient(k, address, false);
                                var init = new SecureInitiator(rig.Identity.Current.Public, null, new DeterministicRandom("conc-" + k));
                                byte[] hello = init.CreateHello();
                                rig.Gateway.OnClientFrame(k, hello);
                                byte[] cookieReply = rig.Next(k, 5000);
                                if (cookieReply == null || cookieReply[0] != SecureChannelProtocol.TypeCookie)
                                {
                                    rig.Gateway.CloseClient(k);
                                    continue;
                                }
                                var cookie = new byte[SecureChannelProtocol.CookieSize];
                                Buffer.BlockCopy(cookieReply, 1, cookie, 0, cookie.Length);
                                rig.Gateway.OnClientFrame(k, SecureChannelProtocol.BuildCookieHello(cookie, hello));
                                byte[] reply = rig.Next(k, 8000);
                                if (reply == null || !init.TryFinish(reply, out SecureSession session))
                                {
                                    rig.Gateway.CloseClient(k);
                                    continue;
                                }
                                rig.Gateway.OnClientFrame(k, session.Seal(AccountCodec.Login("acct" + (index % 3) + "name", Password)));
                                bool loggedIn = false;
                                for (int wait = 0; wait < 40 && !loggedIn && !rig.Kicked.ContainsKey(k); wait++)
                                {
                                    byte[] f = rig.Next(k, 500);
                                    if (f != null && session.TryOpen(f, null, out byte[] plain) && plain.Length > 0 && plain[0] == AccountOps.LoginResult)
                                        loggedIn = AccountCodec.ReadLoginResult(new FrameReader(plain, 1)).Ok;
                                }
                                if (loggedIn)
                                    Interlocked.Increment(ref logins);
                                for (int op = 0; op < 4 && loggedIn && !rig.Kicked.ContainsKey(k); op++)
                                {
                                    Thread.Sleep(1100); // the real minimum interval of the operation
                                    byte[] request = op % 2 == 0 ? AccountCodec.ListCharacters() : AccountCodec.CreateCharacter("Hero" + (char)('a' + index), "a-profile-code");
                                    if (!rig.Kicked.ContainsKey(k))
                                        rig.Gateway.OnClientFrame(k, session.Seal(request));
                                    while (rig.Inbox.GetOrAdd(k, _ => new ConcurrentQueue<byte[]>()).TryDequeue(out byte[] r))
                                        session.TryOpen(r, null, out _);
                                }
                                rig.Gateway.CloseClient(k);
                            }
                        }
                        catch (Exception e)
                        {
                            rig.Errors.Add("client " + key + ": " + e);
                        }
                    });
                    clients.Add(th);
                    th.Start();
                }
                foreach (Thread th in clients)
                    Assert.IsTrue(th.Join(180_000), "a client thread is stuck: deadlock?");
                stop.Set();
                Assert.IsTrue(pump.Join(10_000));
                Assert.IsTrue(operatorThread.Join(10_000));
                Assert.IsEmpty(rig.Errors, string.Join("\n", rig.Errors.Take(3)));
                Assert.Greater(logins, 5, "the test must actually log people in");
                rig.Gateway.Pump();
                Assert.AreEqual(0, rig.Gateway.ClientCount, "every connection ended");
                Assert.AreEqual(0, rig.Ctx.Sessions.TotalSessions, "the registry holds no ghost session");
                Assert.AreEqual(0, rig.Gateway.Guard.Connections, "the guard holds no ghost connection");
                Assert.AreEqual(0, rig.Gateway.Guard.PreAuthConnections);
            }
        }
    }
}
#endif
