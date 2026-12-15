#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using GameNet.Accounts;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// FINAL VERIFY, LENS 1: the password change versus a login that was already checking the OLD password. Needs <c>DelegatingDatabase</c> (PersistenceExperimentTests.cs) and <c>TestLogSink</c>/<c>TestMetricsRegistry</c> (AccountsHardeningTests.cs).
    /// The interleaving is forced with a database that holds the owner's password write for a moment, exactly what a database round trip (or a frame hitch of the thread that pumps completions) does in production.
    /// </summary>
    public class FinalVerifyL1Race
    {
        private const string OldPw = "violet-keyboard-orange-27";
        private const string NewPw = "plum-cactus-harbor-balcony-9";

        /// <summary>Holds the write of a NEW password hash (the owner's change) until the test lets it go.</summary>
        private sealed class HoldPasswordWriteDb : DelegatingDatabase
        {
            public readonly ManualResetEventSlim Reached = new ManualResetEventSlim(false);
            public readonly ManualResetEventSlim GoAhead = new ManualResetEventSlim(true);
            public volatile bool Hold;

            public HoldPasswordWriteDb(ICharacterDatabase inner) : base(inner)
            {
            }

            public override DbStatus UpdateAccount(string accountId, string passwordHash, long? lastLoginMs, bool? banned, string banReason)
            {
                if (Hold && passwordHash != null)
                {
                    Reached.Set();
                    GoAhead.Wait(10_000);
                }
                return base.UpdateAccount(accountId, passwordHash, lastLoginMs, banned, banReason);
            }
        }

        private sealed class Rig : IDisposable
        {
            public readonly ManualClock Clock = new ManualClock();
            public readonly HoldPasswordWriteDb Db = new HoldPasswordWriteDb(LocalFileDatabase.OpenInMemory());
            public readonly AccountService Accounts;
            public readonly ServerIdentity Identity = ServerIdentity.Generate(new DeterministicRandom("l1-race-identity"));
            public readonly AccountHandlerContext Ctx;
            public readonly LocalAccountGateway Gateway;
            public readonly AccountWorkQueue Work = new AccountWorkQueue(false, 3, 8);
            public readonly Dictionary<long, AccountClient> Clients = new Dictionary<long, AccountClient>();
            public readonly TestLogSink Sink = new TestLogSink();
            public readonly TestMetricsRegistry Metrics = new TestMetricsRegistry();

            public Rig()
            {
                Accounts = new AccountService(Db, Clock, new AccountPolicy
                {
                    PasswordIterations = PasswordHasher.MinIterations,
                    RegistrationsPerAddressPerHour = 0,
                    RegistrationsPerMinute = 0,
                    RegistrationsPerNetworkPerHour = 0,
                    HashAttemptsBurst = 0,
                    ResumeAttemptsBurst = 0,
                    ResumeGlobalPerSecond = 0,
                    TokenRandom = new DeterministicRandom("l1-race-tokens"),
                });
                Ctx = new AccountHandlerContext
                {
                    Db = Db,
                    Accounts = Accounts,
                    Settings = new AccountSettings { ServerName = "Race", MaxCharactersPerAccount = 3 },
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

            public AccountClient Connect(long key, string ip, IResumeTokenStore store = null)
            {
                var c = new AccountClient("race", new ServerTrust(new[] { KeyText.Public(Identity.Current.Public) }, false, new MemoryKeyStore()), new DeterministicRandom("race-client-" + key), "", () => Clock.NowMs);
                c.Send = f => Gateway.OnClientFrame(key, f);
                c.TokenStore = store;
                Clients[key] = c;
                Gateway.OpenClient(key, ip, false);
                c.Start();
                return c;
            }

            public bool PumpUntil(Func<bool> done, int timeoutMs = 10_000)
            {
                var end = Environment.TickCount64 + timeoutMs;
                while (Environment.TickCount64 < end)
                {
                    Gateway.Pump();
                    if (done())
                        return true;
                    Thread.Sleep(1);
                }
                Gateway.Pump();
                return done();
            }

            public bool WaitReady(int count, int timeoutMs = 10_000)
            {
                var end = Environment.TickCount64 + timeoutMs;
                while (Environment.TickCount64 < end)
                {
                    if (Work.Ready >= count)
                        return true;
                    Thread.Sleep(1);
                }
                return Work.Ready >= count;
            }

            public void Dispose()
            {
                Db.GoAhead.Set();
                Gateway.Dispose();
                Db.Dispose();
            }
        }

        /// <summary>The control: with no overlap (the thief's token was made before the change) the change DOES void it. If this fails the rig is wrong, not the system.</summary>
        [Test]
        public void Verify_L1F4_Control_ATokenMadeBeforeTheChangeIsVoidAfterIt()
        {
            using (var rig = new Rig())
            {
                AccountClient owner = rig.Connect(1, "10.0.1.1");
                Assert.IsTrue(rig.PumpUntil(() => owner.Phase == ClientPhase.Secure && owner.Info != null));
                Assert.IsTrue(owner.Register("alice", OldPw));
                Assert.IsTrue(rig.PumpUntil(() => owner.Phase == ClientPhase.LoggedIn));
                var thiefStore = new MemoryResumeTokenStore();
                AccountClient thief = rig.Connect(2, "10.0.9.9", thiefStore);
                Assert.IsTrue(rig.PumpUntil(() => thief.Phase == ClientPhase.Secure && thief.ResumeSupported));
                Assert.IsTrue(thief.Login("alice", OldPw, true));
                Assert.IsTrue(rig.PumpUntil(() => thief.Phase == ClientPhase.LoggedIn));
                byte[] token = thiefStore.Load(thief.ServerFingerprint);
                Assert.IsNotNull(token, "the thief holds a token");
                rig.Clock.Advance(5_000);
                Assert.IsTrue(owner.ChangePassword(OldPw, NewPw));
                Assert.IsTrue(rig.PumpUntil(() => owner.Message.Contains("Password changed")), "the change went through");
                AccountClient later = rig.Connect(3, "10.0.9.9");
                Assert.IsTrue(rig.PumpUntil(() => later.Phase == ClientPhase.Secure && later.ResumeSupported));
                Assert.IsTrue(later.Resume(token));
                Assert.IsTrue(rig.PumpUntil(() => later.NeedsPassword || later.Phase == ClientPhase.LoggedIn));
                Assert.IsTrue(later.NeedsPassword, "an ordinary change voids the old token");
            }
        }

        [Test]
        public void Verify_L1F4_ALoginThatCheckedTheOldPasswordBeforeAChange_CannotMintAResumeTokenThatSurvivesIt()
        {
            using (var rig = new Rig())
            {
                // alice registers (her password is OldPw) and stays logged in on her own client
                AccountClient owner = rig.Connect(1, "10.0.1.1");
                Assert.IsTrue(rig.PumpUntil(() => owner.Phase == ClientPhase.Secure && owner.Info != null), "owner handshake");
                Assert.IsTrue(owner.Register("alice", OldPw));
                Assert.IsTrue(rig.PumpUntil(() => owner.Phase == ClientPhase.LoggedIn), "owner registered");

                // the thief knows OldPw (that is why alice is changing it): a second connection, from a network of its own, waits at the login form with a store for the token it is going to ask for
                var thiefStore = new MemoryResumeTokenStore();
                AccountClient thief = rig.Connect(2, "10.0.9.9", thiefStore);
                Assert.IsTrue(rig.PumpUntil(() => thief.Phase == ClientPhase.Secure && thief.ResumeSupported), "thief handshake and the server's feature announcement");

                // alice changes her password: her change has bumped the account's session generation (every token and session of OldPw is void) and is writing the new hash...
                rig.Db.GoAhead.Reset();
                rig.Db.Reached.Reset();
                rig.Db.Hold = true;
                Assert.IsTrue(owner.ChangePassword(OldPw, NewPw));
                Assert.IsTrue(rig.Db.Reached.Wait(10_000), "the change reached its password write");
                int readyBefore = rig.Work.Ready;

                // ... and while it is doing that the thief's login, which still sees the old hash, goes through and asks to be remembered. Its work ends BEFORE the owner's work does.
                Assert.IsTrue(thief.Login("alice", OldPw, true));
                Assert.IsTrue(rig.WaitReady(readyBefore + 1), "the thief's login work finished");
                rig.Db.Hold = false;
                rig.Db.GoAhead.Set();
                Assert.IsTrue(rig.WaitReady(readyBefore + 2), "the owner's change work finished");

                // the pump applies the completions in the order the work finished: the thief's login first, the owner's change second
                rig.PumpUntil(() => thief.Phase != ClientPhase.Secure && owner.Phase != ClientPhase.LoggedIn || rig.Work.Pending == 0);
                rig.PumpUntil(() => false, 300);

                // whatever happened to the thief's live session (it is ended by the change), it must hold NO token that works after the change
                byte[] token = thiefStore.Load(thief.ServerFingerprint);
                if (token == null)
                    return; // fail closed: the login was refused, or the token was never delivered
                AccountClient later = rig.Connect(3, "10.0.9.9"); // the thief comes back from the same network, with no password at all
                Assert.IsTrue(rig.PumpUntil(() => later.Phase == ClientPhase.Secure && later.ResumeSupported));
                Assert.IsTrue(later.Resume(token));
                rig.PumpUntil(() => later.Phase != ClientPhase.Secure || later.NeedsPassword);
                Assert.AreNotEqual(ClientPhase.LoggedIn, later.Phase,
                    "ACCOUNT TAKEOVER SURVIVES THE PASSWORD CHANGE: the login's resume token was issued AFTER the change bumped the session generation (AccountService.Login verifies, then IssueDeviceToken takes the CURRENT generation), " +
                    "and the handler's epoch guard (AccountSessionHandler.Login, ChangedSince) only trips when the owner's completion is PUMPED, which is after the owner's work ended. The thief now resumes as alice without ever knowing the new password.");
                Assert.IsTrue(later.NeedsPassword);
            }
        }
    }
}
#endif
