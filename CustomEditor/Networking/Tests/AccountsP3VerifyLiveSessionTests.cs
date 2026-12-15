#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using GameNet.Accounts;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// ADVERSARIAL verification of the resume token through the session handler (the blind relay carries the same frames): what a thief with a copied token can do, whether revocations end LIVE sessions, whether the client can
    /// tell refusals apart, and whether a secret reaches a log. A failing test is a finding. Nothing here edits production code.
    /// </summary>
    public class AccountsP3VerifyLiveSessionTests
    {
        private const string Pw = "a-long-enough-pass-1";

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
                TokenRandom = new DeterministicRandom("p3lens-live"),
            };
            tweak?.Invoke(p);
            return p;
        }

        private sealed class Owner
        {
            public AccountClient Client;
            public MemoryResumeTokenStore Store = new MemoryResumeTokenStore();
            public byte[] Token;
            public string AccountId;
        }

        /// <summary>Registers "alice" with "stay logged in", keeps the device remembered, ends that connection and returns the token the owner's device holds.</summary>
        private static Owner Remembered(GatewayRig rig, long conn, string ip = "10.0.0.5", string name = "alice")
        {
            var o = new Owner { Client = rig.Connect(conn, ip) };
            o.Client.TokenStore = o.Store;
            Assert.IsTrue(o.Client.Register(name, Pw, "", true));
            Assert.AreEqual(ClientPhase.LoggedIn, o.Client.Phase, o.Client.Message);
            o.AccountId = rig.Db.FindAccountByName(name).Id;
            o.Token = o.Store.Load(o.Client.ServerFingerprint);
            Assert.IsNotNull(o.Token, "a remembered registration stores a token");
            return o;
        }

        private static AccountClient WithToken(GatewayRig rig, long conn, string ip, byte[] token, out MemoryResumeTokenStore store)
        {
            AccountClient c = rig.Connect(conn, ip);
            store = new MemoryResumeTokenStore();
            store.Save(c.ServerFingerprint, (byte[])token.Clone());
            c.TokenStore = store;
            return c;
        }

        private static bool Ended(GatewayRig rig, long conn, AccountClient c) => rig.Kicked(conn) || c.Phase == ClientPhase.Closed || c.Phase == ClientPhase.Failed;

        // ================================================================== (6) REVOCATION KILLS LIVE SESSIONS
        [Test]
        public void Verify_ABanEndsTheAccountsLiveSession()
        {
            using (var rig = new GatewayRig(policy: Policy()))
            {
                Owner o = Remembered(rig, 1);
                Assert.AreEqual(1, rig.Ctx.Sessions.SessionCount(o.AccountId));
                Assert.IsTrue(rig.Db.BanAccount(o.AccountId, 0, "cheating", rig.Clock.NowMs, "op").IsOk);
                rig.Clock.Advance(5_000);
                o.Client.RefreshCharacters();
                rig.Clock.Advance(60_000);
                o.Client.RefreshCharacters();
                Assert.IsTrue(Ended(rig, 1, o.Client) || rig.Ctx.Sessions.SessionCount(o.AccountId) == 0,
                    "a banned player's connection is still logged in a minute after the ban (phase " + o.Client.Phase + ", sessions " + rig.Ctx.Sessions.SessionCount(o.AccountId) + "): nothing ends it");
            }
        }

        [Test]
        public void Verify_AnOperatorPasswordResetEndsTheLiveSessionsOfThatAccount()
        {
            using (var rig = new GatewayRig(policy: Policy()))
            {
                Owner o = Remembered(rig, 1);
                // the "thief" has the old password and is logged in; the operator resets the password because the account was taken
                AccountClient thief = rig.Connect(2, "198.51.100.7");
                Assert.IsTrue(thief.Login("alice", Pw, false));
                Assert.AreEqual(ClientPhase.LoggedIn, thief.Phase);
                AccountResult reset = rig.Accounts.SetPasswordByOperator("alice", "operator-chose-this-9");
                Assert.IsTrue(reset.Ok, reset.Message);
                rig.Clock.Advance(5_000);
                thief.RefreshCharacters();
                Assert.IsTrue(Ended(rig, 2, thief) || rig.Ctx.Sessions.SessionCount(o.AccountId) == 0,
                    "the tokens died with the generation bump but the thief's live session did not (phase " + thief.Phase + ", sessions " + rig.Ctx.Sessions.SessionCount(o.AccountId) + ")");
            }
        }

        [Test]
        public void Verify_ThePasswordChangeAndLogOutEverywhere_EndOtherSessions_AndKillTheTokens()
        {
            using (var rig = new GatewayRig(policy: Policy()))
            {
                Owner o = Remembered(rig, 1);
                byte[] A = o.Token;
                MemoryResumeTokenStore s2;
                AccountClient other = WithToken(rig, 2, "10.0.0.5", A, out s2);
                Assert.IsTrue(other.TryAutoResume());
                Assert.AreEqual(ClientPhase.LoggedIn, other.Phase, other.Message);
                rig.Clock.Advance(5_000);
                bool done = false;
                o.Client.LoggedOutEverywhere += r => done = r.Ok;
                Assert.IsTrue(o.Client.LogOutEverywhere(Pw));
                Assert.IsTrue(done);
                Assert.IsTrue(Ended(rig, 2, other), "the other session of the account is ended");
                Assert.AreEqual(ClientPhase.LoggedIn, o.Client.Phase, "the asking session stays");
                MemoryResumeTokenStore s3;
                AccountClient later = WithToken(rig, 3, "10.0.0.5", s2.Load(other.ServerFingerprint) ?? A, out s3);
                later.TryAutoResume();
                Assert.IsTrue(later.NeedsPassword, "every token died");
            }
        }

        // ================================================================== (1) THEFT: what the thief can do
        /// <summary>The theft is detected when the owner comes back after the grace (the replay): the thief's TOKENS die, so must the thief's LIVE SESSION (the account is under attack right now).</summary>
        [Test]
        public void Verify_ReplayDetectionEndsTheThiefsLiveSession()
        {
            using (var rig = new GatewayRig(policy: Policy()))
            {
                Owner o = Remembered(rig, 1);
                o.Client.Logout(false); // the device stays remembered
                MemoryResumeTokenStore thiefStore;
                AccountClient thief = WithToken(rig, 2, "10.0.0.9", o.Token, out thiefStore);
                Assert.IsTrue(thief.TryAutoResume());
                Assert.AreEqual(ClientPhase.LoggedIn, thief.Phase, thief.Message);
                rig.Clock.Advance(rig.Accounts.Policy.ResumeReplayGraceMs + 10_000);
                AccountClient owner = rig.Connect(3, "10.0.0.5");
                owner.TokenStore = o.Store;
                Assert.IsTrue(owner.TryAutoResume());
                Assert.IsTrue(owner.NeedsPassword, "the owner is refused: the thief used the copy first");
                rig.Clock.Advance(5_000);
                thief.RefreshCharacters();
                Assert.IsTrue(Ended(rig, 2, thief) || rig.Ctx.Sessions.SessionCount(o.AccountId) == 0,
                    "the theft was detected and every token revoked, but the thief is still logged in (phase " + thief.Phase + ")");
            }
        }

        /// <summary>The grace exists for a LOST answer. Once the owner has shown that the answer arrived (it kept using the session), a later presentation of the old token is a copy, not a retry.</summary>
        [Test]
        public void Verify_TheOldTokenIsRefusedOnceTheOwnerHasProvenItReceivedTheNewOne()
        {
            using (var rig = new GatewayRig(policy: Policy()))
            {
                Owner o = Remembered(rig, 1);
                o.Client.Logout(false);
                byte[] A = o.Token;
                MemoryResumeTokenStore s2;
                AccountClient ownerNow = WithToken(rig, 2, "10.0.0.5", A, out s2);
                Assert.IsTrue(ownerNow.TryAutoResume());
                Assert.AreEqual(ClientPhase.LoggedIn, ownerNow.Phase);
                rig.Clock.Advance(3_000);
                ownerNow.RefreshCharacters(); // the owner is using the session: it has the new token for sure
                rig.Clock.Advance(27_000);
                MemoryResumeTokenStore s3;
                AccountClient thief = WithToken(rig, 3, "10.0.0.9", A, out s3);
                thief.TryAutoResume();
                Assert.AreNotEqual(ClientPhase.LoggedIn, thief.Phase, "30 seconds after the owner resumed (and kept playing) a copy of the OLD token still opens the account");
            }
        }

        /// <summary>A thief logged in with a copied token must not be able to take the account over: changing the password and "log out everywhere" both need the CURRENT password, and guessing it through them is throttled like a login.</summary>
        [Test]
        public void Verify_AThiefWithAResumedSession_CannotChangeThePasswordOrLogOutEverywhere_AndCannotGuessItFast()
        {
            using (var rig = new GatewayRig(policy: Policy()))
            {
                Owner o = Remembered(rig, 1);
                o.Client.Logout(false);
                MemoryResumeTokenStore st;
                AccountClient thief = WithToken(rig, 2, "10.0.0.9", o.Token, out st);
                Assert.IsTrue(thief.TryAutoResume());
                Assert.AreEqual(ClientPhase.LoggedIn, thief.Phase);
                var messages = new List<string>();
                bool anyOk = false;
                thief.PasswordChanged += r => { messages.Add("pw:" + r.Message); anyOk |= r.Ok; };
                thief.LoggedOutEverywhere += r => { messages.Add("lo:" + r.Message); anyOk |= r.Ok; };
                for (int i = 0; i < 8; i++)
                {
                    rig.Clock.Advance(2_100);
                    if (i % 2 == 0)
                        thief.ChangePassword("wrong-guess-" + i, "attacker-chosen-pass-" + i);
                    else
                        thief.LogOutEverywhere("wrong-guess-" + i);
                }
                Assert.IsFalse(anyOk);
                Assert.AreEqual(8, messages.Count);
                Assert.IsTrue(messages.Skip(5).Any(m => m.Contains("Too many")), "the sixth wrong guess from one address is throttled: " + string.Join(" | ", messages));
                Assert.IsTrue(rig.Accounts.Login("alice", Pw, ResumeKitKey("203.0.113.5")).Ok, "the owner's password is unchanged");
            }
        }

        private static string ResumeKitKey(string ip) => AddressKey.ForConnection(ip, false).Key;

        /// <summary>The thief owns a session without knowing the password: what is destructive but needs no password? (A deleted character is recoverable until the purge; this documents it.)</summary>
        [Test]
        public void Verify_AResumedSessionCannotDeleteACharacter_WithoutTheCurrentPassword()
        {
            using (var rig = new GatewayRig(policy: Policy()))
            {
                Owner o = Remembered(rig, 1);
                Assert.IsTrue(o.Client.CreateCharacter("Alicia", "{}"));
                Assert.AreEqual(1, o.Client.Characters.Length);
                string characterId = o.Client.Characters[0].Id;
                o.Client.Logout(false);
                MemoryResumeTokenStore st;
                AccountClient thief = WithToken(rig, 2, "10.0.0.9", o.Token, out st);
                Assert.IsTrue(thief.TryAutoResume());
                rig.Clock.Advance(2_000);
                thief.DeleteCharacter(characterId);
                rig.Clock.Advance(2_000);
                thief.RefreshCharacters();
                Assert.AreEqual(1, thief.Characters.Length, "a session that was never given the password just deleted the owner's character");
            }
        }

        // ================================================================== (4) ORACLES
        private sealed class Answer
        {
            public bool NeedsPassword;
            public LoginOutcome Outcome;
            public string Message;
            public long RetryAfterMs;
            public ClientPhase Phase;
            public int LastFrameBytes;
            public override string ToString() => Phase + "/" + Outcome + "/needs=" + NeedsPassword + "/'" + Message + "'/" + RetryAfterMs + "ms/" + LastFrameBytes + "B";
        }

        private static Answer AskResume(GatewayRig rig, long conn, string ip, byte[] token)
        {
            MemoryResumeTokenStore st;
            AccountClient c = WithToken(rig, conn, ip, token, out st);
            int before = rig.ToClient.Count;
            Assert.IsTrue(c.TryAutoResume());
            int firstAnswer = before; // the first frame the server sent after the resume request
            return new Answer
            {
                NeedsPassword = c.NeedsPassword, Outcome = c.Outcome, Message = c.Message, RetryAfterMs = c.RetryAfterMs, Phase = c.Phase,
                LastFrameBytes = rig.ToClient.Count > firstAnswer ? rig.ToClient[firstAnswer].Length : -1,
            };
        }

        /// <summary>Unknown, wrong network, expired, replayed, revoked by a password change, banned: the CLIENT sees the same code, text, wait and encrypted frame size in every case.</summary>
        [Test]
        public void Verify_EveryClassOfRefusedResumeLooksIdenticalToTheClient_IncludingTheSizeOfTheFrame()
        {
            var answers = new Dictionary<string, Answer>();
            using (var rig = new GatewayRig(policy: Policy()))
            {
                byte[] junk = Enumerable.Range(1, 16).Select(i => (byte)(i * 7)).ToArray();
                answers["unknown"] = AskResume(rig, 10, "10.0.0.5", junk);
            }
            using (var rig = new GatewayRig(policy: Policy()))
            {
                Owner o = Remembered(rig, 1);
                o.Client.Logout(false);
                answers["wrong network"] = AskResume(rig, 10, "10.77.0.5", o.Token);
            }
            using (var rig = new GatewayRig(policy: Policy()))
            {
                Owner o = Remembered(rig, 1);
                o.Client.Logout(false);
                rig.Clock.Advance(rig.Accounts.Policy.ResumeTokenTtlMs + 1_000);
                answers["expired"] = AskResume(rig, 10, "10.0.0.5", o.Token);
            }
            using (var rig = new GatewayRig(policy: Policy()))
            {
                Owner o = Remembered(rig, 1);
                o.Client.Logout(false);
                Answer first = AskResume(rig, 10, "10.0.0.9", o.Token); // the thief rotates it
                Assert.AreEqual(ClientPhase.LoggedIn, first.Phase);
                rig.Clock.Advance(rig.Accounts.Policy.ResumeReplayGraceMs + 10_000);
                answers["replayed"] = AskResume(rig, 11, "10.0.0.5", o.Token);
            }
            using (var rig = new GatewayRig(policy: Policy()))
            {
                Owner o = Remembered(rig, 1);
                o.Client.Logout(false);
                rig.Db.BanAccount(o.AccountId, 0, "x", rig.Clock.NowMs, "op");
                answers["banned"] = AskResume(rig, 10, "10.0.0.5", o.Token);
            }
            using (var rig = new GatewayRig(policy: Policy()))
            {
                Owner o = Remembered(rig, 1);
                bool changed = false;
                o.Client.PasswordChanged += r => changed = r.Ok;
                rig.Clock.Advance(3_000);
                Assert.IsTrue(o.Client.ChangePassword(Pw, "a-second-long-password-3"));
                Assert.IsTrue(changed);
                answers["password changed"] = AskResume(rig, 10, "10.0.0.5", o.Token);
            }
            string baseline = answers["unknown"].ToString();
            foreach (KeyValuePair<string, Answer> kv in answers)
            {
                TestContext.Out.WriteLine(kv.Key.PadRight(18) + kv.Value);
                Assert.AreEqual(baseline, kv.Value.ToString(), "'" + kv.Key + "' is distinguishable from an unknown token");
            }
        }

        private sealed class FlakyStore : IResumeTokenStore
        {
            public readonly Dictionary<string, byte[]> Tokens = new Dictionary<string, byte[]>();
            public bool FailSaves;

            public byte[] Load(string fp) => Tokens.TryGetValue(fp, out byte[] t) ? (byte[])t.Clone() : null;

            public void Save(string fp, byte[] token)
            {
                if (FailSaves)
                    throw new System.IO.IOException("the file is in use by another process"); // what an antivirus scan, a full disk or a cloud-sync lock looks like
                Tokens[fp] = (byte[])token.Clone();
            }

            public void Clear(string fp) => Tokens.Remove(fp);
        }

        /// <summary>
        /// The server rotates the token and the client cannot write the new one to disk (a full disk, a file another program holds open, an antivirus scan: all common on a desktop). The store swallows the failure, as designed, and keeps the OLD token.
        /// At the next start the old token is presented after the grace: the server calls it theft and signs out every OTHER device of the account too. One failed file write must not do that.
        /// </summary>
        [Test]
        public void Verify_AClientThatCouldNotSaveTheRotatedToken_DoesNotSignTheAccountsOtherDevicesOutAtItsNextStart()
        {
            using (var rig = new GatewayRig(policy: Policy()))
            {
                Owner phone = Remembered(rig, 1, "10.0.0.5");
                phone.Client.Logout(false);
                var laptopStore = new MemoryResumeTokenStore();
                AccountClient laptop = rig.Connect(2, "10.0.0.6");
                laptop.TokenStore = laptopStore;
                Assert.IsTrue(laptop.Login("alice", Pw, true));
                Assert.AreEqual(ClientPhase.LoggedIn, laptop.Phase, laptop.Message);
                laptop.Logout(false);
                var flaky = new FlakyStore();
                flaky.Tokens[phone.Client.ServerFingerprint] = phone.Store.Load(phone.Client.ServerFingerprint);
                flaky.FailSaves = true;
                AccountClient start1 = rig.Connect(3, "10.0.0.5");
                start1.TokenStore = flaky;
                Assert.IsTrue(start1.TryAutoResume());
                Assert.AreEqual(ClientPhase.LoggedIn, start1.Phase, "the server accepted it (and rotated it)");
                rig.Clock.Advance(rig.Accounts.Policy.ResumeReplayGraceMs + 60_000);
                AccountClient start2 = rig.Connect(4, "10.0.0.5");
                start2.TokenStore = flaky;
                start2.TryAutoResume();
                Assert.IsTrue(start2.NeedsPassword, "(the old token is a replay now)");
                AccountClient laptopAgain = rig.Connect(5, "10.0.0.6");
                laptopAgain.TokenStore = laptopStore;
                laptopAgain.TryAutoResume();
                Assert.AreEqual(ClientPhase.LoggedIn, laptopAgain.Phase, "the laptop did nothing wrong and is signed out because the phone could not write a file");
            }
        }

        // ================================================================== (2) a restart: the herd
        /// <summary>
        /// After a hub restart every remembered player reconnects at once. The server answers some of them WAIT (the address's resume budget, the database coming back): the token is not touched. The client may send ONE resume per
        /// connection, so after a Wait the only way in is the login form (the password KDF the token was meant to spare the hub) or a new connection (another handshake). A wait must be retried by the client after the stated time.
        /// </summary>
        [Test]
        public void Verify_AWaitAnswerToTheAutomaticResume_LeavesTheClientAWayToRetryWithoutTypingThePassword()
        {
            using (var rig = new GatewayRig(policy: Policy(p => { p.ResumeAttemptsBurst = 1; p.ResumeAttemptsPerSecond = 0.5; })))
            {
                Owner o = Remembered(rig, 1);
                o.Client.Logout(false);
                MemoryResumeTokenStore burnerStore;
                AccountClient burner = WithToken(rig, 2, "10.0.0.5", new byte[16], out burnerStore);
                burner.TryAutoResume(); // somebody on the same address used the burst
                AccountClient owner = rig.Connect(3, "10.0.0.5");
                owner.TokenStore = o.Store;
                Assert.IsTrue(owner.TryAutoResume());
                Assert.AreEqual(LoginOutcome.Wait, owner.Outcome, "(the budget answer)");
                Assert.IsNotNull(o.Store.Load(owner.ServerFingerprint), "the token is kept");
                rig.Clock.Advance(owner.RetryAfterMs + 5_000);
                Assert.IsTrue(owner.TryAutoResume(), "after the wait the client could resume again; it cannot (one resume per connection): the player gets the password form");
                Assert.AreEqual(ClientPhase.LoggedIn, owner.Phase);
            }
        }

        // ================================================================== (7) SECRETS
        /// <summary>The canary: every token the owner and the thief ever held, their lookup keys, and the password, never appear in a log line (including the replay line), a metric name, an audit row or a client message.</summary>
        [Test]
        public void Verify_NoTokenNoLookupKeyNoPasswordInLogsMetricsAuditOrClientTexts_ThroughTheTheftPath()
        {
            using (var rig = new GatewayRig(policy: Policy()))
            {
                Owner o = Remembered(rig, 1);
                var secrets = new List<byte[]> { o.Token };
                o.Client.Logout(false);
                MemoryResumeTokenStore st;
                AccountClient thief = WithToken(rig, 2, "10.0.0.9", o.Token, out st);
                Assert.IsTrue(thief.TryAutoResume());
                secrets.Add(st.Load(thief.ServerFingerprint));
                rig.Clock.Advance(rig.Accounts.Policy.ResumeReplayGraceMs + 10_000);
                AccountClient owner = rig.Connect(3, "10.0.0.5");
                owner.TokenStore = o.Store;
                owner.TryAutoResume();
                var texts = new List<string>(rig.Sink.Snapshot());
                texts.AddRange(rig.Metrics.Names());
                texts.AddRange(rig.Db.ReadAudit(10_000, null).Select(e => e.ToString()));
                texts.Add(owner.Message ?? "");
                texts.Add(thief.Message ?? "");
                string all = string.Join("\n", texts);
                foreach (byte[] s in secrets.Where(x => x != null))
                {
                    StringAssert.DoesNotContain(Hex.Encode(s), all);
                    StringAssert.DoesNotContain(Convert.ToBase64String(s), all);
                    StringAssert.DoesNotContain(AccountsP3VerifyResumeTestsBase.KeyOf(s, "10.0.0.5"), all, "the lookup key (SHA-256 of the token) is not a secret that opens anything, but it must not be in the logs either");
                }
                StringAssert.DoesNotContain(Pw, all);
                Assert.IsTrue(texts.Any(t => t.Contains("already replaced")), "the replay line exists (the operator can alarm on it)");
            }
        }
    }
}
#endif
