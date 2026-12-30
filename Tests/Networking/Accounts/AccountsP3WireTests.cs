#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using GameNet.Accounts;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// The resume-token work on the wire and through the session handler: golden vectors (the old frames are byte for byte what they were, the new ones are frozen), the ONE code path of password login and resume
    /// (state gate, intervals, admission, bounded queue), the session limits, log out everywhere, logout, backward compatibility with peers that never heard of tokens, and the canary tests: no password, token, hash or
    /// pepper in a log line, a metric name, an audit row or an exception.
    /// </summary>
    public class AccountsP3WireTests
    {
        private const string Pw = "a-long-enough-pass-1";

        private static AccountPolicy Policy(Action<AccountPolicy> tweak = null)
        {
            var p = new AccountPolicy
            {
                PasswordIterations = PasswordHasher.MinIterations,
                RegistrationsPerAddressPerHour = 0,
                RegistrationsPerMinute = 0,
                HashAttemptsBurst = 0,
                ResumeAttemptsBurst = 0,
                TokenRandom = new DeterministicRandom("wire-tokens"),
            };
            tweak?.Invoke(p);
            return p;
        }

        private static string H(byte[] b) => Hex.Encode(b);

        /// <summary>A request that carries a password is padded (L1-F18): the frame, then a two-byte length of zeros, then the zeros, up to a whole number of <see cref="AccountLimits.PadBlock"/> bytes.</summary>
        private static string Pad(string hex)
        {
            int len = hex.Length / 2;
            int target = (len + 2 + AccountLimits.PadBlock - 1) / AccountLimits.PadBlock * AccountLimits.PadBlock;
            int pad = target - len - 2;
            return hex + pad.ToString("x4") + new string('0', pad * 2);
        }

        private static readonly byte[] Token = Enumerable.Range(0, 16).Select(i => (byte)i).ToArray();

        // ================================================================== golden vectors
        [Test]
        public void GoldenVectors_TheOldFramesAreByteForByteWhatTheyWere()
        {
            // the requests that carry a password are padded to 256 bytes (L1-F18): the frame is the old one with the flag bytes written and the padding field appended (an older client's UNPADDED frame is still read: see FinalVerifySecretsFixTests.Verify_L1F18_APaddedAndAnUnpaddedRequest_ReadTheSame)
            Assert.AreEqual(Pad("0102616c02707700"), H(AccountCodec.Login("al", "pw")), "a login without the flag");
            Assert.AreEqual(Pad("0202616c0270770000"), H(AccountCodec.Register("al", "pw")), "a registration without a code");
            Assert.AreEqual(Pad("0202616c027077017800"), H(AccountCodec.Register("al", "pw", "x")), "a registration with a code");
            Assert.AreEqual(AccountLimits.PadBlock, AccountCodec.Login("al", "pw").Length);
            Assert.AreEqual("0a", H(AccountCodec.Logout()), "a logout");
            Assert.AreEqual("0b00000007", H(AccountCodec.Ping(7)));
            Assert.AreEqual(Pad("09027077026e77"), H(AccountCodec.ChangePassword("pw", "nw")));
            Assert.AreEqual("81000101530100010500", H(AccountCodec.ServerInfo(new ServerInfoMessage { ServerName = "S", AllowRegistration = true, DevLogin = false, AutoEnter = true, MaxCharacters = 5 })),
                "a server info of a server with tokens off");
            Assert.AreEqual("82010002616c0000000000000000", H(AccountCodec.LoginResult(new LoginResultMessage { Ok = true, Message = "", AccountName = "al" })), "a login result without a token");
            Assert.AreEqual("820001780000000000000007d0", H(AccountCodec.LoginResult(new LoginResultMessage { Ok = false, Message = "x", RetryAfterMs = 2000 })));
        }

        [Test]
        public void GoldenVectors_TheNewFramesAreFrozen()
        {
            Assert.AreEqual(Pad("0102616c02707701"), H(AccountCodec.Login("al", "pw", true)), "a login that asks to be remembered: one trailing byte");
            Assert.AreEqual(Pad("0202616c0270770001"), H(AccountCodec.Register("al", "pw", null, true)), "a registration that asks to be remembered, no code: an empty code, then the byte");
            Assert.AreEqual(Pad("0202616c027077017801"), H(AccountCodec.Register("al", "pw", "x", true)));
            Assert.AreEqual("0d10000102030405060708090a0b0c0d0e0f", H(AccountCodec.Resume(Token)), "a resume is the token and nothing else");
            Assert.AreEqual(Pad("0e027077"), H(AccountCodec.LogOutEverywhere("pw")));
            Assert.AreEqual("0a10000102030405060708090a0b0c0d0e0f", H(AccountCodec.Logout(Token)), "a logout that forgets this device");
            Assert.AreEqual("8100010153010001050001", H(AccountCodec.ServerInfo(new ServerInfoMessage { ServerName = "S", AllowRegistration = true, AutoEnter = true, MaxCharacters = 5, ResumeSupported = true })), "the optional trailing feature byte");
            Assert.AreEqual("82010002616c0000000000000000" + "00" + "10000102030405060708090a0b0c0d0e0f", H(AccountCodec.LoginResult(new LoginResultMessage { Ok = true, AccountName = "al", ResumeToken = Token })), "outcome 0, then the token");
            Assert.AreEqual("8200017800000000000000000001", H(AccountCodec.LoginResult(new LoginResultMessage { Ok = false, Message = "x", Outcome = LoginOutcome.NeedPassword })), "need password: the outcome byte");
            Assert.AreEqual("820001780000000000000007d002", H(AccountCodec.LoginResult(new LoginResultMessage { Ok = false, Message = "x", RetryAfterMs = 2000, Outcome = LoginOutcome.Wait })));
            Assert.AreEqual("8b0100", H(AccountCodec.LoggedOutEverywhere(new SimpleResultMessage { Ok = true })));
            Assert.AreEqual(0x0D, AccountOps.Resume);
            Assert.AreEqual(0x0E, AccountOps.LogOutEverywhere);
            Assert.AreEqual(0x8B, AccountOps.LoggedOutEverywhere);
            Assert.AreEqual(1, AccountLimits.ProtocolVersion, "additions only: the protocol version is unchanged");
        }

        [Test]
        public void TheReadersTakeBothTheOldAndTheNewForms_AndRefuseMalformedOnes()
        {
            LoginResultMessage old = AccountCodec.ReadLoginResult(new FrameReader(AccountCodec.LoginResult(new LoginResultMessage { Ok = true, AccountName = "al" }), 1));
            Assert.AreEqual(LoginOutcome.None, old.Outcome);
            Assert.IsNull(old.ResumeToken);
            LoginResultMessage with = AccountCodec.ReadLoginResult(new FrameReader(AccountCodec.LoginResult(new LoginResultMessage { Ok = true, AccountName = "al", ResumeToken = Token }), 1));
            CollectionAssert.AreEqual(Token, with.ResumeToken);
            Assert.AreEqual(LoginOutcome.NeedPassword, AccountCodec.ReadLoginResult(new FrameReader(AccountCodec.LoginResult(new LoginResultMessage { Message = "x", Outcome = LoginOutcome.NeedPassword }), 1)).Outcome);
            // an outcome this build does not know, a token of the wrong size, trailing bytes
            byte[] unknown = AccountCodec.LoginResult(new LoginResultMessage { Message = "x", Outcome = LoginOutcome.Wait });
            unknown[unknown.Length - 1] = 9;
            Assert.Throws<ProtocolException>(() => AccountCodec.ReadLoginResult(new FrameReader(unknown, 1)));
            byte[] shortToken = AccountCodec.LoginResult(new LoginResultMessage { Ok = true, AccountName = "al", ResumeToken = Token });
            shortToken[shortToken.Length - 17] = 4; // a token that claims four bytes (and then the rest is trailing)
            Assert.Throws<ProtocolException>(() => AccountCodec.ReadLoginResult(new FrameReader(shortToken, 1)));
            Assert.Throws<ProtocolException>(() => AccountCodec.LoginResult(new LoginResultMessage { Ok = true, ResumeToken = new byte[3] }));
            Assert.Throws<ProtocolException>(() => AccountCodec.Resume(new byte[15]));
            Assert.Throws<ProtocolException>(() => AccountCodec.Logout(new byte[17]));
            // a server info with the feature byte, with unknown feature bits (ignored), and an old one without
            Assert.IsTrue(AccountCodec.ReadServerInfo(new FrameReader(AccountCodec.ServerInfo(new ServerInfoMessage { ServerName = "S", ResumeSupported = true }), 1)).ResumeSupported);
            byte[] future = AccountCodec.ServerInfo(new ServerInfoMessage { ServerName = "S", ResumeSupported = true });
            future[future.Length - 1] = 0x81;
            Assert.IsTrue(AccountCodec.ReadServerInfo(new FrameReader(future, 1)).ResumeSupported, "unknown feature bits are ignored");
            future[future.Length - 1] = 0x80;
            Assert.IsFalse(AccountCodec.ReadServerInfo(new FrameReader(future, 1)).ResumeSupported);
            Assert.IsFalse(AccountCodec.ReadServerInfo(new FrameReader(AccountCodec.ServerInfo(new ServerInfoMessage { ServerName = "S" }), 1)).ResumeSupported);
        }

        // ================================================================== the flow through the gateway
        [Test]
        public void ARememberedLoginIsResumedOnTheNextConnection_WithoutAPassword_AndTheTokenRotatesEveryTime()
        {
            using (var rig = new GatewayRig(policy: Policy()))
            {
                var store = new MemoryResumeTokenStore();
                AccountClient first = rig.Connect(1, "10.0.0.5");
                first.TokenStore = store;
                Assert.IsTrue(first.ResumeSupported, "the server says it has tokens");
                Assert.IsTrue(first.Register("alice", Pw, "", true));
                Assert.AreEqual(ClientPhase.LoggedIn, first.Phase, first.Message);
                byte[] t1 = store.Load(first.ServerFingerprint);
                Assert.IsNotNull(t1, "the token was saved");
                first.Logout(false); // the player only switches away: the device stays remembered
                Assert.AreEqual(ClientPhase.Closed, first.Phase);
                rig.Gateway.CloseClient(1);

                rig.Clock.Advance(60_000);
                AccountClient second = rig.Connect(2, "10.0.0.9"); // another address of the same /24
                second.TokenStore = store;
                Assert.IsTrue(second.TryAutoResume());
                Assert.AreEqual(ClientPhase.LoggedIn, second.Phase, second.Message);
                Assert.AreEqual("alice", second.AccountName);
                byte[] t2 = store.Load(second.ServerFingerprint);
                CollectionAssert.AreNotEqual(t1, t2, "rotated on use");
                Assert.AreEqual(0, rig.Accounts.Policy.Gate.Running);
                Assert.AreEqual(1, rig.Metrics.Value("sm_account_resumes_total{result=\"ok\"}"));
                Assert.AreEqual(1, rig.Metrics.Value("sm_account_tokens_issued_total"));
            }
        }

        [Test]
        public void ADeviceTheServerDoesNotKnowIsToldNeedPassword_NotAnErrorNoDialogLoopAndTheDeadTokenIsForgotten()
        {
            using (var rig = new GatewayRig(policy: Policy()))
            {
                var store = new MemoryResumeTokenStore();
                AccountClient c = rig.Connect(1, "10.0.0.5");
                var junk = Enumerable.Range(100, 16).Select(i => (byte)i).ToArray();
                store.Save(c.ServerFingerprint, junk);
                c.TokenStore = store;
                int changed = 0;
                c.Changed += () => changed++;
                Assert.IsTrue(c.TryAutoResume());
                Assert.AreEqual(ClientPhase.Secure, c.Phase, "still at the login form's phase");
                Assert.IsTrue(c.NeedsPassword, "show the login form");
                Assert.AreEqual(LoginOutcome.NeedPassword, c.Outcome);
                Assert.AreEqual("", c.Message, "no error text for the player");
                Assert.AreEqual("", c.FailureReason);
                Assert.IsNull(store.Load(c.ServerFingerprint), "a refused token will never work again");
                // at most ONE resume per connection: the client never retries on its own
                Assert.IsFalse(c.TryAutoResume());
                Assert.IsFalse(c.Resume(junk));
                Assert.IsTrue(c.ResumeAttempted);
                Assert.AreEqual(1, rig.Metrics.Value("sm_account_resumes_total{result=\"need_password\"}"));
                // the player types the password (the account does not exist yet: this is a registration) and is in; NeedsPassword clears
                Assert.IsTrue(c.Register("alice", Pw, "", true));
                Assert.AreEqual(ClientPhase.LoggedIn, c.Phase, c.Message);
                Assert.IsFalse(c.NeedsPassword);
                Assert.Greater(changed, 0);
                Assert.IsNotNull(store.Load(c.ServerFingerprint), "and the new login is remembered");
            }
        }

        [Test]
        public void EveryRefusedResumeIsTheSameBytesOnTheWire_WhateverTheReason()
        {
            using (var rig = new GatewayRig(policy: Policy()))
            {
                AccountClient maker = rig.Connect(1, "10.0.0.5");
                var store = new MemoryResumeTokenStore();
                maker.TokenStore = store;
                Assert.IsTrue(maker.Register("alice", Pw, "", true));
                byte[] real = store.Load(maker.ServerFingerprint);
                maker.Logout(false);
                rig.Gateway.CloseClient(1);

                var answers = new Dictionary<string, byte[]>();
                long conn = 10;
                byte[] Ask(byte[] token, string ip)
                {
                    GatewayRig.Raw raw = rig.Open(conn++, ip);
                    raw.Handshake();
                    raw.SendSecure(new FrameWriter().U8(AccountOps.Resume).Bytes(token, 16).ToArray()); // a hostile client may send any length up to 16
                    List<byte[]> plains = raw.ReceiveSecure();
                    Assert.GreaterOrEqual(plains.Count, 1);
                    Assert.AreEqual(AccountOps.LoginResult, plains[0][0]);
                    return plains[0];
                }
                answers["unknown"] = Ask(Enumerable.Repeat((byte)7, 16).ToArray(), "10.0.0.5");
                answers["wrong network"] = Ask(real, "172.16.0.9");
                answers["too short"] = Ask(new byte[1], "10.0.0.5");
                answers["zeros"] = Ask(new byte[16], "10.0.0.5");
                foreach (KeyValuePair<string, byte[]> kv in answers)
                    CollectionAssert.AreEqual(answers["unknown"], kv.Value, kv.Key + " is told the same as an unknown token");
                LoginResultMessage m = AccountCodec.ReadLoginResult(new FrameReader(answers["unknown"], 1));
                Assert.IsFalse(m.Ok);
                Assert.AreEqual(LoginOutcome.NeedPassword, m.Outcome);
                Assert.AreEqual(AccountService.NeedPasswordText, m.Message);
                Assert.IsNull(m.ResumeToken);
                // the owner's token was not touched by the attempt from the wrong network
                GatewayRig.Raw ok = rig.Open(conn++, "10.0.0.8");
                ok.Handshake();
                ok.SendSecure(AccountCodec.Resume(real));
                Assert.IsTrue(AccountCodec.ReadLoginResult(new FrameReader(ok.ReceiveSecure()[0], 1)).Ok);
            }
        }

        [Test]
        public void ResumeIsOneCodePathWithTheLogin_SecureStateOnly_TheMinimumIntervalApplies_AndABusyQueueSaysWaitNotNeedPassword()
        {
            using (var rig = new GatewayRig(policy: Policy()))
            {
                AccountClient maker = rig.Connect(1, "10.0.0.5");
                var store = new MemoryResumeTokenStore();
                maker.TokenStore = store;
                Assert.IsTrue(maker.Register("alice", Pw, "", true));
                byte[] token = store.Load(maker.ServerFingerprint);
                // in a logged-in state a resume is a protocol violation (a wrong state), like a second login
                maker.Logout(false);
                rig.Gateway.CloseClient(1);

                GatewayRig.Raw raw = rig.Open(20, "10.0.0.5");
                raw.Handshake();
                raw.SendSecure(AccountCodec.Resume(token));
                Assert.IsTrue(AccountCodec.ReadLoginResult(new FrameReader(raw.ReceiveSecure()[0], 1)).Ok);
                double before = rig.Metrics.Value("sm_account_violations_total{reason=\"wrong_state\"}");
                raw.SendSecure(AccountCodec.Resume(token));
                Assert.AreEqual(before + 1, rig.Metrics.Value("sm_account_violations_total{reason=\"wrong_state\"}"), "a resume after logging in is a wrong-state violation");
            }
            // a full work queue: the answer is Wait (and the token is not touched), exactly like a login's "busy"
            var queue = new AccountWorkQueue(false, 1, 1);
            var release = new System.Threading.ManualResetEventSlim(false);
            var started = new System.Threading.ManualResetEventSlim(false);
            using (var rig = new GatewayRig(policy: Policy(), tweak: c => c.Work = queue, inline: false))
            {
                var store = new MemoryResumeTokenStore();
                AccountClient maker = ConnectPumped(rig, 1, "10.0.0.5");
                maker.TokenStore = store;
                Assert.IsTrue(maker.Register("alice", Pw, "", true));
                PumpUntil(rig, () => maker.Phase == ClientPhase.LoggedIn);
                Assert.AreEqual(ClientPhase.LoggedIn, maker.Phase, maker.Message);
                maker.Logout(false);
                rig.Gateway.CloseClient(1);
                rig.Clock.Advance(2_000);
                AccountClient c = ConnectPumped(rig, 2, "10.0.0.5");
                c.TokenStore = store;
                // every worker and every place in the queue is taken by somebody else's slow work
                queue.Run(() => { started.Set(); release.Wait(20_000); return 1; }, r => { });
                Assert.IsTrue(started.Wait(5000));
                queue.Run(() => 1, r => { });
                Assert.IsTrue(c.TryAutoResume());
                Assert.AreEqual(LoginOutcome.Wait, c.Outcome, "busy is not a verdict on the token");
                Assert.IsFalse(c.NeedsPassword);
                Assert.Greater(c.RetryAfterMs, 0);
                Assert.IsNotNull(store.Load(c.ServerFingerprint), "the token is kept");
                Assert.AreEqual(1, rig.Metrics.Value("sm_account_busy_total{op=\"resume\"}"), "counted like every other busy answer");
                Assert.AreEqual(1, rig.Metrics.Value("sm_account_resumes_total{result=\"wait\"}"));
                release.Set();
                PumpUntil(rig, () => queue.Pending == 0);
                rig.Gateway.CloseClient(2);
                rig.Clock.Advance(2_000);
                AccountClient later = ConnectPumped(rig, 3, "10.0.0.5");
                later.TokenStore = store;
                Assert.IsTrue(later.TryAutoResume());
                PumpUntil(rig, () => later.Phase == ClientPhase.LoggedIn);
                Assert.AreEqual(ClientPhase.LoggedIn, later.Phase, "the token was not touched by the busy answer: " + later.Message);
            }
            queue.Dispose();
        }

        private static void PumpUntil(GatewayRig rig, Func<bool> done)
        {
            for (int i = 0; i < 400 && !done(); i++)
            {
                rig.Gateway.Pump();
                System.Threading.Thread.Sleep(5);
            }
        }

        private static AccountClient ConnectPumped(GatewayRig rig, long key, string ip)
        {
            AccountClient c = rig.Connect(key, ip);
            PumpUntil(rig, () => c.Phase >= ClientPhase.Secure);
            return c;
        }

        [Test]
        public void TheSessionLimitStillHoldsForResumeLogins_TheOldestIsKicked()
        {
            using (var rig = new GatewayRig(policy: Policy()))
            {
                var store = new MemoryResumeTokenStore();
                AccountClient maker = rig.Connect(1, "10.0.0.5");
                maker.TokenStore = store;
                Assert.IsTrue(maker.Register("alice", Pw, "", true));
                // three more devices are remembered (each its own token)
                var tokens = new List<byte[]> { store.Load(maker.ServerFingerprint) };
                for (int i = 0; i < 2; i++)
                {
                    rig.Clock.Advance(1_000);
                    var other = new MemoryResumeTokenStore();
                    AccountClient c = rig.Connect(2 + i, "10.0.0.5");
                    c.TokenStore = other;
                    Assert.IsTrue(c.Login("alice", Pw, true));
                    tokens.Add(other.Load(c.ServerFingerprint));
                }
                // sessions: connection 1 and 2 and 3 all logged in: the registry already ended the oldest on the third login
                Assert.AreEqual(2, rig.Ctx.Sessions.SessionCount(rig.Db.FindAccountByName("alice").Id));
                long[] live = rig.Ctx.Sessions.SessionsOf(rig.Db.FindAccountByName("alice").Id);
                Assert.IsFalse(live.Contains(1), "the oldest was ended");
                // now two NEW connections resume: each resume login is a session like any other, so the oldest of the two live ones goes
                GatewayRig.Raw a = rig.Open(40, "10.0.0.5");
                a.Handshake();
                a.SendSecure(AccountCodec.Resume(tokens[1]));
                Assert.IsTrue(AccountCodec.ReadLoginResult(new FrameReader(a.ReceiveSecure()[0], 1)).Ok);
                Assert.AreEqual(2, rig.Ctx.Sessions.SessionCount(rig.Db.FindAccountByName("alice").Id), "a resume login does not exceed the limit");
                Assert.IsTrue(rig.Events.Any(e => e.Kind == GatewayEventKind.Kick && e.Reason == "another login"), "the oldest session was kicked");
                Assert.GreaterOrEqual(rig.Metrics.Value("sm_account_sessions_ended_total{reason=\"another_login\"}"), 1);
            }
        }

        [Test]
        public void LogOutEverywhere_EndsTheOtherSessionsAndEveryToken_ButNotTheOneThatAsked_AndNeedsThePassword()
        {
            using (var rig = new GatewayRig(policy: Policy()))
            {
                var storeA = new MemoryResumeTokenStore();
                AccountClient a = rig.Connect(1, "10.0.0.5");
                a.TokenStore = storeA;
                Assert.IsTrue(a.Register("alice", Pw, "", true));
                byte[] tokenA = storeA.Load(a.ServerFingerprint);
                var storeB = new MemoryResumeTokenStore();
                AccountClient b = rig.Connect(2, "10.0.0.6");
                b.TokenStore = storeB;
                Assert.IsTrue(b.Login("alice", Pw, true));
                byte[] tokenB = storeB.Load(b.ServerFingerprint);
                SimpleResultMessage heard = null;
                a.LoggedOutEverywhere += m => heard = m;
                // a wrong password ends nothing
                Assert.IsTrue(a.LogOutEverywhere("not-the-password"));
                Assert.IsNotNull(heard);
                Assert.IsFalse(heard.Ok);
                Assert.AreEqual(ClientPhase.LoggedIn, b.Phase, "nobody was kicked");
                Assert.IsNotNull(storeA.Load(a.ServerFingerprint), "and the device is still remembered");
                rig.Clock.Advance(3_000);
                heard = null;
                Assert.IsTrue(a.LogOutEverywhere(Pw));
                Assert.IsTrue(heard.Ok);
                Assert.AreEqual(ClientPhase.LoggedIn, a.Phase, "the session that asked stays");
                Assert.AreEqual(ClientPhase.Closed, b.Phase, "the other session was ended through the registry");
                StringAssert.Contains("logged out everywhere", b.Message);
                Assert.IsNull(storeA.Load(a.ServerFingerprint), "this device's token was forgotten");
                Assert.AreEqual(1, rig.Metrics.Value("sm_account_sessions_ended_total{reason=\"logout_everywhere\"}"));
                // both tokens are dead
                foreach (byte[] t in new[] { tokenA, tokenB })
                {
                    GatewayRig.Raw raw = rig.Open(50 + t[0], "10.0.0.5");
                    raw.Handshake();
                    raw.SendSecure(AccountCodec.Resume(t));
                    Assert.AreEqual(LoginOutcome.NeedPassword, AccountCodec.ReadLoginResult(new FrameReader(raw.ReceiveSecure()[0], 1)).Outcome);
                }
            }
        }

        [Test]
        public void ALoginThatStartedBeforeALogOutEverywhereCannotFinishAfterIt()
        {
            using (var rig = new GatewayRig(policy: Policy()))
            {
                var store = new MemoryResumeTokenStore();
                AccountClient a = rig.Connect(1, "10.0.0.5");
                a.TokenStore = store;
                Assert.IsTrue(a.Register("alice", Pw, "", true));
                string id = rig.Db.FindAccountByName("alice").Id;
                long epochAtStart = rig.Ctx.Sessions.Epoch; // read when a login starts...
                Assert.IsFalse(rig.Ctx.Sessions.ChangedSince(id, epochAtStart));
                Assert.AreEqual(1, rig.Ctx.Sessions.LoggedOutEverywhere(id, -1), "the one live session is ended");
                Assert.IsTrue(rig.Ctx.Sessions.ChangedSince(id, epochAtStart), "...and a log-out-everywhere in between discards it, as a password change does");
            }
        }

        [Test]
        public void ALogoutThatPresentsTheTokenForgetsTheDevice_AndAPlainLogoutLeavesItRemembered()
        {
            using (var rig = new GatewayRig(policy: Policy()))
            {
                var store = new MemoryResumeTokenStore();
                AccountClient a = rig.Connect(1, "10.0.0.5");
                a.TokenStore = store;
                Assert.IsTrue(a.Register("alice", Pw, "", true));
                byte[] copy = store.Load(a.ServerFingerprint);
                a.Logout(false); // a plain logout: the player only switches away
                rig.Gateway.CloseClient(1);
                rig.Clock.Advance(2_000);
                GatewayRig.Raw kept = rig.Open(60, "10.0.0.5");
                kept.Handshake();
                kept.SendSecure(AccountCodec.Resume(copy));
                LoginResultMessage resumed = AccountCodec.ReadLoginResult(new FrameReader(kept.ReceiveSecure()[0], 1));
                Assert.IsTrue(resumed.Ok, "a plain logout leaves the device remembered");
                // now the session made by that resume logs out presenting the (rotated) token the client holds: the device is forgotten
                kept.SendSecure(AccountCodec.Logout(resumed.ResumeToken));
                rig.Gateway.CloseClient(60);
                rig.Clock.Advance(2_000);
                GatewayRig.Raw gone = rig.Open(61, "10.0.0.5");
                gone.Handshake();
                gone.SendSecure(AccountCodec.Resume(resumed.ResumeToken));
                Assert.AreEqual(LoginOutcome.NeedPassword, AccountCodec.ReadLoginResult(new FrameReader(gone.ReceiveSecure()[0], 1)).Outcome, "revoked by the logout that presented it");

                // a client that LOST the answer of a rotation still holds the previous token: a logout with it also revokes the session's own (newest) token
                var store2 = new MemoryResumeTokenStore();
                AccountClient b = rig.Connect(2, "10.0.0.5");
                b.TokenStore = store2;
                rig.Clock.Advance(2_000);
                Assert.IsTrue(b.Login("alice", Pw, true));
                byte[] older = store2.Load(b.ServerFingerprint);
                b.Logout(false);
                rig.Gateway.CloseClient(2);
                rig.Clock.Advance(2_000);
                GatewayRig.Raw viaRaw = rig.Open(62, "10.0.0.5");
                viaRaw.Handshake();
                viaRaw.SendSecure(AccountCodec.Resume(older)); // rotates: the session holds the NEWEST token, the client (pretend) lost it
                Assert.IsTrue(AccountCodec.ReadLoginResult(new FrameReader(viaRaw.ReceiveSecure()[0], 1)).Ok);
                viaRaw.SendSecure(AccountCodec.Logout(older));
                rig.Gateway.CloseClient(62);
                GatewayRig.Raw again = rig.Open(63, "10.0.0.5");
                again.Handshake();
                again.SendSecure(AccountCodec.Resume(older));
                Assert.AreEqual(LoginOutcome.NeedPassword, AccountCodec.ReadLoginResult(new FrameReader(again.ReceiveSecure()[0], 1)).Outcome, "the session's own token went with it");
            }
        }

        // ================================================================== peers that never heard of tokens
        [Test]
        public void AServerWithTokensOffSendsTheOldServerInfoBytes_AndANewClientThenNeverAsksForOne()
        {
            using (var rig = new GatewayRig(policy: Policy(p => p.ResumeTokens = false)))
            {
                AccountClient c = rig.Connect(1, "10.0.0.5");
                Assert.IsFalse(c.ResumeSupported);
                Assert.IsFalse(c.Info.ResumeSupported);
                var store = new MemoryResumeTokenStore();
                c.TokenStore = store;
                store.Save(c.ServerFingerprint, new byte[16]);
                Assert.IsFalse(c.TryAutoResume(), "nothing is sent to a server that did not advertise tokens");
                Assert.IsTrue(c.Register("alice", Pw, "", true), "the remember flag is simply not sent");
                Assert.AreEqual(ClientPhase.LoggedIn, c.Phase, c.Message);
                Assert.AreEqual(0, rig.Metrics.Value("sm_account_violations_total{reason=\"malformed\"}"));
                Assert.AreEqual(0, rig.Metrics.Value("sm_account_violations_total{reason=\"unknown_operation\"}"));
                // the server info frame itself, as the old code would have written it
                GatewayRig.Raw raw = rig.Open(2, "10.0.0.6");
                var init = new SecureInitiator(rig.Identity.Current.Public, null, new DeterministicRandom("old-server-info"));
                byte[] hello = init.CreateHello();
                raw.FirstHello(hello);
                raw.Send(SecureChannelProtocol.BuildCookieHello(raw.Cookie, hello));
                List<byte[]> frames = raw.Drain();
                Assert.IsTrue(init.TryFinish(frames[0], out SecureSession session));
                Assert.IsTrue(session.TryOpen(frames[1], null, out byte[] info));
                Assert.AreEqual(H(AccountCodec.ServerInfo(new ServerInfoMessage { ServerName = "Rig", AllowRegistration = true, AutoEnter = true, MaxCharacters = 5 })), H(info), "byte for byte the server info of a server without tokens");
            }
        }

        [Test]
        public void AnOldStyleClientThatSendsTheOldFramesStillWorksOnAServerWithTokens()
        {
            using (var rig = new GatewayRig(policy: Policy()))
            {
                GatewayRig.Raw raw = rig.Open(1, "10.0.0.5");
                raw.Handshake();
                raw.SendSecure(AccountCodec.Register("alice", Pw)); // exactly the frame older clients send
                List<byte[]> answers = raw.ReceiveSecure();
                LoginResultMessage m = AccountCodec.ReadLoginResult(new FrameReader(answers[0], 1));
                Assert.IsTrue(m.Ok);
                Assert.IsNull(m.ResumeToken, "no flag, no token: the result is the old frame");
                Assert.AreEqual(AccountCodec.LoginResult(new LoginResultMessage { Ok = true, Message = "Account created.", AccountName = "alice" }).Length, answers[0].Length, "the old result frame: no trailing field");
                raw.SendSecure(AccountCodec.Logout()); // the old logout
                Assert.IsTrue(raw.Session != null);
                GatewayRig.Raw second = rig.Open(2, "10.0.0.5");
                second.Handshake();
                rig.Clock.Advance(2_000);
                second.SendSecure(AccountCodec.Login("alice", Pw));
                Assert.IsTrue(AccountCodec.ReadLoginResult(new FrameReader(second.ReceiveSecure()[0], 1)).Ok);
            }
        }

        // ================================================================== the canaries
        [Test]
        public void NoPasswordTokenHashOrPepperEverReachesALogLineAMetricNameAnAuditRowOrAnExceptionText()
        {
            byte[] pepperBytes = Enumerable.Range(0, 32).Select(i => (byte)(200 - i)).ToArray();
            IPepperProvider pepper = new StaticPepper(new[] { pepperBytes });
            const string canary = "CANARY-Pw-9f3a7c21-zq";
            using (var rig = new GatewayRig(policy: Policy(p => p.Pepper = pepper)))
            {
                var secrets = new List<string>();
                var store = new MemoryResumeTokenStore();
                AccountClient a = rig.Connect(1, "10.0.0.5");
                a.TokenStore = store;
                Assert.IsTrue(a.Register("alice", canary, "", true));
                byte[] t0 = store.Load(a.ServerFingerprint);
                string storedHash = rig.Db.FindAccountByName("alice").PasswordHash;
                a.Logout(false);
                rig.Gateway.CloseClient(1);
                // a success, a rotation, a replay (beyond the grace), a refusal from another network, a malformed frame, a wrong password for log-out-everywhere
                rig.Clock.Advance(1_000);
                GatewayRig.Raw r1 = rig.Open(10, "10.0.0.5");
                r1.Handshake();
                r1.SendSecure(AccountCodec.Resume(t0));
                LoginResultMessage got = AccountCodec.ReadLoginResult(new FrameReader(r1.ReceiveSecure()[0], 1));
                byte[] t1 = got.ResumeToken;
                rig.Gateway.CloseClient(10);
                rig.Clock.Advance(rig.Accounts.Policy.ResumeReplayGraceMs + 5_000);
                GatewayRig.Raw r2 = rig.Open(11, "10.0.0.5");
                r2.Handshake();
                r2.SendSecure(AccountCodec.Resume(t0)); // replay: the owner's tokens are revoked
                r2.ReceiveSecure();
                GatewayRig.Raw r3 = rig.Open(12, "172.16.5.5");
                r3.Handshake();
                r3.SendSecure(AccountCodec.Resume(t1));
                r3.ReceiveSecure();
                GatewayRig.Raw r4 = rig.Open(13, "10.0.0.7");
                r4.Handshake();
                r4.SendSecure(new FrameWriter().U8(AccountOps.Resume).Bytes(new byte[16], 16).U8(42).ToArray()); // trailing byte: malformed
                r4.ReceiveSecure();
                rig.Clock.Advance(5_000);
                AccountClient c = rig.Connect(14, "10.0.0.5");
                Assert.IsTrue(c.Login("alice", canary, true));
                Assert.IsTrue(c.LogOutEverywhere("wrong-" + canary));
                rig.Clock.Advance(5_000);
                Assert.IsTrue(c.ChangePassword(canary, "another-" + canary + "-2"));

                secrets.Add(canary);
                secrets.Add("another-" + canary + "-2");
                foreach (byte[] t in new[] { t0, t1 })
                {
                    secrets.Add(H(t));
                    secrets.Add(Convert.ToBase64String(t));
                    secrets.Add(Convert.ToBase64String(t).TrimEnd('='));
                    secrets.Add(BitConverter.ToString(t).Replace("-", ""));
                    secrets.Add(BitConverter.ToString(t));
                }
                secrets.Add(storedHash);
                secrets.Add(storedHash.Split('$')[3]);
                secrets.Add(Convert.ToBase64String(pepperBytes));
                secrets.Add(H(pepperBytes));
                var haystack = new List<string>();
                haystack.AddRange(rig.Sink.Snapshot());
                haystack.AddRange(rig.Metrics.Names());
                haystack.AddRange(rig.Db.ReadAudit(10_000, null).Select(e => e.ToString()));
                haystack.AddRange(rig.Db.ListDeviceTokens(rig.Db.FindAccountByName("alice").Id, rig.Clock.NowMs).Select(x => x.Id + x.Source + x.AccountId));
                haystack.Add(new ServerInfoMessage().ToString());
                haystack.Add(got.ToString());
                haystack.Add(rig.Events.Count > 0 ? string.Join("|", rig.Events.Select(e => e.Reason + e.AccountName + e.CharacterId + e.TransferId)) : "");
                string all = string.Join("\n", haystack);
                foreach (string secret in secrets)
                    StringAssert.DoesNotContain(secret, all, "a secret reached a log, a metric, an audit row or a ToString");
                Assert.IsTrue(rig.Sink.Snapshot().Any(l => l.Contains("resume_replayed") || l.Contains("a resume token that was already replaced")), "the theft evidence IS in the log (through the limiter)");
                Assert.IsTrue(rig.Db.ReadAudit(10_000, null).Any(e => e.Kind == "auth.resume.replayed"));
                Assert.GreaterOrEqual(rig.Metrics.Value("sm_account_resume_replays_total"), 1);
                // a protocol exception text never holds the bytes that caused it
                try
                {
                    AccountCodec.Resume(t0.Take(5).ToArray());
                    Assert.Fail("expected an exception");
                }
                catch (ProtocolException e)
                {
                    StringAssert.DoesNotContain(H(t0.Take(5).ToArray()), e.Message);
                }
            }
        }

        [Test]
        public void AResumeOnTheWireNeverCarriesAnAccountName_TheTokenIsTheOnlyField()
        {
            byte[] frame = AccountCodec.Resume(Token);
            Assert.AreEqual(1 + 1 + 16, frame.Length, "opcode, a length, sixteen bytes: nothing else");
            var r = new FrameReader(frame);
            Assert.AreEqual(AccountOps.Resume, r.U8());
            CollectionAssert.AreEqual(Token, r.Bytes(16));
            r.ExpectEnd();
        }
    }
}
#endif
