#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using GameNet.Accounts;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// The game-build check at the login (<see cref="ClientBuildGate"/>): the rules, the bytes on the wire, and real logins through the gateway rig. An older game is told, in words, to update; a game of an accepted build
    /// logs in as ever; a server with the check off behaves byte for byte as before. Plain C#.
    /// </summary>
    public class AccountsBuildGateTests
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
                TokenRandom = new DeterministicRandom("build-gate-tokens"),
            };
            tweak?.Invoke(p);
            return p;
        }

        /// <summary>A real client of <paramref name="build"/>, connected and started (the build is set BEFORE the handshake, as the game does).</summary>
        private static AccountClient Connect(GatewayRig rig, long key, string build, string ip = "10.0.0.5", bool local = false, IResumeTokenStore store = null)
        {
            var client = new AccountClient("rig", rig.Pinned(), new DeterministicRandom("build-client-" + key), "", () => rig.Clock.NowMs) { Build = build, TokenStore = store };
            client.Send = f =>
            {
                rig.ToServer.Add(f);
                rig.Gateway.OnClientFrame(key, f);
            };
            rig.Clients[key] = client;
            rig.Gateway.OpenClient(key, ip, local);
            client.Start();
            return client;
        }

        private static GatewayRig Rig(string accepted, Action<AccountPolicy> tweak = null)
        {
            var rig = new GatewayRig(policy: Policy(tweak));
            rig.Settings.AcceptedClientBuilds = ClientBuildGate.ParseAccepted(accepted);
            return rig;
        }

        // ================================================================== the rules
        [Test]
        public void ABuildIsComparedAsPrintableAsciiWithoutOuterSpaces_AndIsCutToItsLimit()
        {
            Assert.AreEqual("1.4.0", ClientBuildGate.Clean("  1.4.0 \n"));
            Assert.AreEqual("1.4.0-beta", ClientBuildGate.Clean("1.4.0\u0000-betaé"), "control characters and non-ASCII letters are dropped, the same on both sides");
            Assert.AreEqual("", ClientBuildGate.Clean(null));
            Assert.AreEqual("", ClientBuildGate.Clean("\t\r\n"));
            Assert.AreEqual(ClientBuildGate.MaxBuildChars, ClientBuildGate.Clean(new string('9', 500)).Length);
        }

        [Test]
        public void TheOperatorsListIsSplitCleanedAndDeduplicated_AndAnEmptyListMeansTheCheckIsOff()
        {
            CollectionAssert.AreEqual(new[] { "1.4.0", "1.4.1", "1.5.0-rc1" }, ClientBuildGate.ParseAccepted(" 1.4.0, 1.4.1;1.4.0\n1.5.0-rc1 ,, "));
            Assert.AreEqual(0, ClientBuildGate.ParseAccepted("").Count);
            Assert.AreEqual(0, ClientBuildGate.ParseAccepted(" , ; ").Count);
            Assert.IsFalse(ClientBuildGate.IsOn(ClientBuildGate.ParseAccepted(null)));
            string many = string.Join(",", Enumerable.Range(0, 40).Select(i => "1.0." + i));
            Assert.AreEqual(ClientBuildGate.MaxAccepted, ClientBuildGate.ParseAccepted(many).Count, "a pasted wall of builds is capped");
        }

        [Test]
        public void OnlyAnExactBuildIsAdmitted_AnOlderGameThatSaysNothingIsNot_AndAnythingPassesWhenTheCheckIsOff()
        {
            List<string> accepted = ClientBuildGate.ParseAccepted("1.4.0, 1.4.1");
            Assert.IsTrue(ClientBuildGate.Admits(accepted, "1.4.0"));
            Assert.IsTrue(ClientBuildGate.Admits(accepted, " 1.4.1 "), "cleaned like the server's list");
            Assert.IsFalse(ClientBuildGate.Admits(accepted, "1.4"), "1.4 is not 1.4.0: the comparison is exact");
            Assert.IsFalse(ClientBuildGate.Admits(accepted, "1.4.0b"));
            Assert.IsFalse(ClientBuildGate.Admits(accepted, "1.4.0".ToUpperInvariant() + "X"));
            Assert.IsFalse(ClientBuildGate.Admits(accepted, ""), "an older game sends no build at all");
            Assert.IsFalse(ClientBuildGate.Admits(accepted, null));
            Assert.IsTrue(ClientBuildGate.Admits(new List<string>(), ""), "the check is off: every client, old or new");
            Assert.IsTrue(ClientBuildGate.Admits(null, "whatever"));
        }

        [Test]
        public void TheRefusalNamesBothVersionsAndBothRemedies_AndFitsTheMessageLimit()
        {
            List<string> one = ClientBuildGate.ParseAccepted("1.4.0");
            string text = ClientBuildGate.RefusalText(one, "1.3.2");
            StringAssert.Contains("1.3.2", text);
            StringAssert.Contains("1.4.0", text);
            StringAssert.Contains("Update the game", text);
            StringAssert.Contains("server is updated", text, "it never claims to know which side is newer");
            string old = ClientBuildGate.RefusalText(one, "");
            StringAssert.Contains("older than the server", old);
            StringAssert.Contains("1.4.0", old);
            Assert.AreEqual("This game is version 1.3.2 and the server accepts 1.4.0 or 1.4.1. Update the game (or, if yours is the newer one, wait until the server is updated).",
                ClientBuildGate.RefusalText(ClientBuildGate.ParseAccepted("1.4.0,1.4.1"), "1.3.2"));
            StringAssert.Contains("1.4.0, 1.4.1 or 1.4.2", ClientBuildGate.RefusalText(ClientBuildGate.ParseAccepted("1.4.0,1.4.1,1.4.2"), "x"));
            string five = ClientBuildGate.RefusalText(ClientBuildGate.ParseAccepted("a,b,c,d,e"), "z");
            StringAssert.Contains("a, b, c or another listed build", five);
            string longest = ClientBuildGate.RefusalText(ClientBuildGate.ParseAccepted(string.Join(",", Enumerable.Range(0, 16).Select(i => new string((char)('a' + i), 40)))), new string('z', 40));
            Assert.LessOrEqual(longest.Length, AccountLimits.Message);
        }

        // ================================================================== the wire
        [Test]
        public void TheBuildRidesOnAPingWithTheReservedNonce_FrozenBytes_WhichAnOlderServerWouldNeverAccept()
        {
            byte[] frame = AccountCodec.ClientBuild(" 1.4.0 ");
            Assert.AreEqual("0b534d42310531" + "2e342e30", Hex.Encode(frame), "Ping, nonce 'SMB1', the length, the cleaned text");
            // an older server reads a ping as a nonce and the END of the message: the build is sent only to a server that announced the check
            var older = new FrameReader(frame);
            Assert.AreEqual(AccountOps.Ping, older.U8());
            older.U32();
            Assert.Throws<ProtocolException>(() => older.ExpectEnd());
            Assert.AreEqual(0x534D4231u, AccountCodec.ClientBuildNonce);
            Assert.AreEqual(0x02, AccountCodec.ServerFeatureBuildCheck);
            Assert.AreEqual(0, AccountCodec.ServerFeatureBuildCheck & AccountCodec.ServerFeatureResume, "a bit of its own: an older client reads only bit 0");
        }

        [Test]
        public void ANewServerWithBothFeaturesAnnouncesThemInOneByte_AndAServerWithTheCheckOffAnnouncesExactlyWhatItDidBefore()
        {
            using (var rig = Rig("1.4.0"))
            {
                Raw(rig, 1, out List<byte[]> extras);
                byte[] announcement = extras.Single(p => p[0] == AccountOps.Pong);
                Assert.AreEqual("88534d463103", Hex.Encode(announcement), "resume (bit 0) and the build check (bit 1)");
            }
            using (var rig = Rig(""))
            {
                Raw(rig, 1, out List<byte[]> extras);
                Assert.AreEqual("88534d463101", Hex.Encode(extras.Single(p => p[0] == AccountOps.Pong)), "the check off: the announcement is byte for byte what it was");
            }
            using (var rig = Rig("", p => p.ResumeTokens = false))
            {
                Raw(rig, 1, out List<byte[]> extras);
                Assert.IsFalse(extras.Any(p => p[0] == AccountOps.Pong), "nothing to announce: no announcement at all, as before");
            }
            using (var rig = Rig("1.4.0", p => p.ResumeTokens = false))
            {
                Raw(rig, 1, out List<byte[]> extras);
                Assert.AreEqual("88534d463102", Hex.Encode(extras.Single(p => p[0] == AccountOps.Pong)), "the check alone");
            }
        }

        /// <summary>A hand-driven connection through the handshake; <paramref name="extras"/> are the frames the server sent behind its reply (the server info, the announcement), opened.</summary>
        private static GatewayRig.Raw Raw(GatewayRig rig, long key, out List<byte[]> extras)
        {
            GatewayRig.Raw raw = rig.Open(key, "10.0.0.9");
            var init = new SecureInitiator(rig.Identity.Current.Public, null, new DeterministicRandom("build-raw-" + key));
            byte[] hello = init.CreateHello();
            raw.FirstHello(hello);
            raw.Send(SecureChannelProtocol.BuildCookieHello(raw.Cookie, hello));
            List<byte[]> answers = raw.Drain();
            Assert.IsTrue(init.TryFinish(answers[0], out raw.Session));
            extras = new List<byte[]>();
            foreach (byte[] f in answers.Skip(1))
                if (raw.Session.TryOpen(f, null, out byte[] plain))
                    extras.Add(plain);
            return raw;
        }

        private static LoginResultMessage LastLoginResult(List<byte[]> plains)
        {
            byte[] p = plains.Last(x => x[0] == AccountOps.LoginResult);
            var r = new FrameReader(p);
            r.U8();
            return AccountCodec.ReadLoginResult(r);
        }

        // ================================================================== real logins
        [Test]
        public void AGameOfAnAcceptedBuild_SendsItAtTheAnnouncement_AndLogsInAsEver()
        {
            using (var rig = Rig("1.4.0, 1.4.1"))
            {
                AccountClient c = Connect(rig, 1, "1.4.1");
                Assert.IsTrue(c.BuildSent, "the announcement asked for it");
                Assert.IsTrue(c.Register("alice", Pw));
                Assert.AreEqual(ClientPhase.LoggedIn, c.Phase, c.Message);
                AccountClient d = Connect(rig, 2, "1.4.0", "10.0.0.6");
                Assert.IsTrue(d.Login("alice", Pw));
                Assert.AreEqual(ClientPhase.LoggedIn, d.Phase, d.Message);
                Assert.AreEqual(0, rig.Metrics.Value("sm_account_build_refused_total"));
            }
        }

        [Test]
        public void AGameOfAnotherBuild_IsToldBothVersions_StaysConnected_AndNoPasswordIsChecked()
        {
            using (var rig = Rig("1.4.0"))
            {
                Assert.IsTrue(rig.Accounts.CreateByOperator("alice", Pw).Ok);
                AccountClient c = Connect(rig, 1, "1.3.2");
                Assert.IsTrue(c.BuildSent);
                Assert.IsTrue(c.Login("alice", "a-wrong-password-99"));
                Assert.AreNotEqual(ClientPhase.LoggedIn, c.Phase);
                StringAssert.Contains("1.3.2", c.Message);
                StringAssert.Contains("1.4.0", c.Message);
                Assert.IsFalse(rig.Kicked(1), "an honest player with an old game is not an abuser");
                Assert.AreEqual(ClientPhase.Secure, c.Phase, "the connection stays: the player can read the text");
                Assert.AreEqual(1, rig.Metrics.Value("sm_account_build_refused_total"));
                // the refusal came before the password was looked at: no failed attempt was counted for the account
                rig.Clock.Advance(1_000);
                Assert.IsTrue(c.Login("alice", Pw));
                Assert.AreNotEqual(ClientPhase.LoggedIn, c.Phase, "the right password does not open the door for the wrong build either");
                AccountClient d = Connect(rig, 2, "1.4.0", "10.0.0.6");
                Assert.IsTrue(d.Login("alice", Pw));
                Assert.AreEqual(ClientPhase.LoggedIn, d.Phase, "the account itself is untouched: " + d.Message);
            }
        }

        [Test]
        public void AnOlderGameThatSendsNoBuild_IsToldToUpdate_InTheTextOfAFailedLogin()
        {
            using (var rig = Rig("1.4.0"))
            {
                AccountClient c = Connect(rig, 1, ""); // a game built before the check: it never sends a build
                Assert.IsFalse(c.BuildSent);
                Assert.IsTrue(c.Register("alice", Pw));
                Assert.AreNotEqual(ClientPhase.LoggedIn, c.Phase);
                StringAssert.Contains("older than the server", c.Message);
                StringAssert.Contains("1.4.0", c.Message);
                Assert.IsNull(rig.Db.FindAccountByName("alice"), "the registration was refused before anything was made");
                Assert.IsFalse(rig.Kicked(1));
            }
        }

        [Test]
        public void AResumeOfTheWrongBuild_IsRefusedWithTheText_ButTheTokenIsKept_AndWorksOnceTheGameIsUpdated()
        {
            using (var rig = Rig("1.4.0"))
            {
                var store = new MemoryResumeTokenStore();
                AccountClient c = Connect(rig, 1, "1.4.0", store: store);
                Assert.IsTrue(c.Register("alice", Pw, "", true));
                Assert.AreEqual(ClientPhase.LoggedIn, c.Phase, c.Message);
                byte[] token = store.Load(c.ServerFingerprint);
                Assert.IsNotNull(token);

                var oldStore = new MemoryResumeTokenStore();
                oldStore.Save(c.ServerFingerprint, (byte[])token.Clone());
                AccountClient old = Connect(rig, 2, "1.3.0", "10.0.0.5", store: oldStore);
                Assert.IsTrue(old.TryAutoResume());
                Assert.AreNotEqual(ClientPhase.LoggedIn, old.Phase);
                StringAssert.Contains("1.3.0", old.Message);
                Assert.IsFalse(old.NeedsPassword, "not the 'unknown device' answer: the token is not thrown away");
                Assert.IsNotNull(oldStore.Load(c.ServerFingerprint), "the token is still stored");

                rig.Clock.Advance(2_000);
                AccountClient updated = Connect(rig, 3, "1.4.0", "10.0.0.5", store: oldStore);
                Assert.IsTrue(updated.TryAutoResume());
                Assert.AreEqual(ClientPhase.LoggedIn, updated.Phase, "the same token, the updated game: " + updated.Message);
            }
        }

        [Test]
        public void TheDevLoginOfTheHostsOwnClient_IsNotChecked()
        {
            using (var rig = Rig("1.4.0"))
            {
                rig.Settings.AllowDevLoginForHost = true;
                AccountClient c = Connect(rig, 1, "", "127.0.0.1", local: true);
                Assert.IsTrue(c.DevLogin());
                Assert.AreEqual(ClientPhase.LoggedIn, c.Phase, c.Message);
            }
        }

        [Test]
        public void WithTheCheckOff_NoBuildIsAskedFor_AndAnyGameLogsIn()
        {
            using (var rig = Rig(""))
            {
                AccountClient c = Connect(rig, 1, "0.0.1-ancient");
                Assert.IsFalse(c.BuildSent, "the server did not announce the check: nothing new goes on the wire");
                Assert.IsTrue(c.Register("alice", Pw));
                Assert.AreEqual(ClientPhase.LoggedIn, c.Phase, c.Message);
                Assert.IsFalse(rig.ToServer.Count == 0);
            }
        }

        [Test]
        public void OnlyTheFirstBuildBeforeTheLoginCounts_ALaterOneChangesNothing_AndNoneIsAnswered()
        {
            using (var rig = Rig("1.4.0"))
            {
                Assert.IsTrue(rig.Accounts.CreateByOperator("alice", Pw).Ok);
                GatewayRig.Raw raw = Raw(rig, 1, out _);
                raw.SendSecure(AccountCodec.ClientBuild("1.3.0"));
                rig.Clock.Advance(300);
                raw.SendSecure(AccountCodec.ClientBuild("1.4.0")); // a second claim on the same connection is not taken
                Assert.AreEqual(0, raw.ReceiveSecure().Count, "a build is not answered (no pong)");
                rig.Clock.Advance(300);
                raw.SendSecure(AccountCodec.Login("alice", Pw));
                LoginResultMessage m = LastLoginResult(raw.ReceiveSecure());
                Assert.IsFalse(m.Ok);
                StringAssert.Contains("1.3.0", m.Message);
                Assert.IsFalse(rig.Kicked(1));
            }
            using (var rig = Rig("1.4.0"))
            {
                Assert.IsTrue(rig.Accounts.CreateByOperator("alice", Pw).Ok);
                GatewayRig.Raw raw = Raw(rig, 1, out _);
                raw.SendSecure(AccountCodec.ClientBuild("1.4.0"));
                rig.Clock.Advance(300);
                raw.SendSecure(AccountCodec.Login("alice", Pw));
                Assert.IsTrue(LastLoginResult(raw.ReceiveSecure()).Ok);
                rig.Clock.Advance(300);
                raw.SendSecure(AccountCodec.ClientBuild("9.9.9")); // after the login: ignored, the session goes on
                rig.Clock.Advance(300);
                raw.SendSecure(AccountCodec.Ping(7));
                List<byte[]> after = raw.ReceiveSecure();
                Assert.IsTrue(after.Any(p => p[0] == AccountOps.Pong), "an ordinary ping is still answered");
                Assert.IsFalse(rig.Kicked(1));
            }
        }

        [Test]
        public void AnOrdinaryPingIsAnsweredAsBefore_EvenWithTheReservedNonceAndNothingBehindIt()
        {
            using (var rig = Rig("1.4.0"))
            {
                GatewayRig.Raw raw = Raw(rig, 1, out _);
                raw.SendSecure(AccountCodec.Ping(AccountCodec.ClientBuildNonce)); // the nonce alone is a ping like any other
                List<byte[]> got = raw.ReceiveSecure();
                Assert.AreEqual(1, got.Count);
                Assert.AreEqual("88534d4231", Hex.Encode(got[0]));
            }
        }

        [Test]
        public void TheServiceListsTheServersOwnBuild_TheOperatorsAndTheEnvironments_Once()
        {
            CollectionAssert.AreEqual(new[] { "1.4.0", "1.4.1", "1.5.0" }, AcceptedBuildsLikeTheService("1.4.0", "1.4.1, 1.4.0", "1.5.0"));
            CollectionAssert.AreEqual(new string[0], AcceptedBuildsLikeTheService("", "", null), "nothing anywhere: the check is off");
            CollectionAssert.AreEqual(new[] { "2.0" }, AcceptedBuildsLikeTheService("", "", "2.0"), "the environment alone turns it on");
        }

        /// <summary>What PersistenceService.AcceptedBuilds does (that file is Unity glue; the joining rule is this one line, kept identical).</summary>
        private static List<string> AcceptedBuildsLikeTheService(string own, string listed, string environment)
        {
            string o = ClientBuildGate.Clean(own);
            return ClientBuildGate.ParseAccepted((o.Length > 0 ? o + "," : "") + (listed ?? "") + "," + (environment ?? ""));
        }
    }
}
#endif
