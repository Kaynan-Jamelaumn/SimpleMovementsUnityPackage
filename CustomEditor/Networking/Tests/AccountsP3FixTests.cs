#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using GameNet.Accounts;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// The fixes of the adversarial verification of the account work (accounts P3): the feature announcement that keeps an older client connecting, the exact known-address table and the separate resume lock of the throttle,
    /// the two lanes of the work queue, the tombstone and the confirmation of a resume token, the ban that ends live sessions and stops leases from being renewed for ever, and the canonical password. Each test names the
    /// property; the adversarial tests of the verification (AccountsP3Verify*Tests) stay as they were.
    /// </summary>
    public class AccountsP3FixTests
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
                TokenRandom = new DeterministicRandom("p3fix-tokens"),
            };
            tweak?.Invoke(p);
            return p;
        }

        private static string H(byte[] b) => Hex.Encode(b);

        // ================================================================== the wire: an older client keeps connecting
        [Test]
        public void TheFeatureAnnouncementIsAPongWithTheReservedNonce_FrozenBytes_AndAnOlderClientIgnoresIt()
        {
            byte[] frame = AccountCodec.ServerFeatures(AccountCodec.ServerFeatureResume);
            Assert.AreEqual("88534d463101", H(frame), "pong, the nonce SMF1, the feature byte");
            // what a client built before tokens does with a pong: read the nonce, stop (it never demands the end of the message)
            var old = new FrameReader(frame, 1);
            Assert.AreEqual(AccountCodec.ServerFeaturesNonce, old.U32());
            // what a newer client does
            Assert.IsTrue(AccountCodec.TryReadPong(new FrameReader(frame, 1), out byte features));
            Assert.AreEqual(AccountCodec.ServerFeatureResume, features);
            // an ordinary pong is not an announcement
            Assert.IsFalse(AccountCodec.TryReadPong(new FrameReader(AccountCodec.Pong(7), 1), out _));
            // trailing garbage behind the feature byte is a malformed message, not a feature
            byte[] longer = frame.Concat(new byte[] { 0 }).ToArray();
            Assert.Throws<ProtocolException>(() => AccountCodec.TryReadPong(new FrameReader(longer, 1), out _));
        }

        [Test]
        public void TheServerInfoOfAServerWithTokensOnIsTheBytesItAlwaysWas_AndTheAnnouncementFollowsIt()
        {
            using (var rig = new GatewayRig(policy: Policy()))
            {
                GatewayRig.Raw raw = rig.Open(2, "10.0.0.6");
                var init = new SecureInitiator(rig.Identity.Current.Public, null, new DeterministicRandom("old-client-2"));
                byte[] hello = init.CreateHello();
                raw.FirstHello(hello);
                raw.Send(SecureChannelProtocol.BuildCookieHello(raw.Cookie, hello));
                List<byte[]> frames = raw.Drain();
                Assert.IsTrue(init.TryFinish(frames[0], out SecureSession session));
                Assert.IsTrue(session.TryOpen(frames[1], null, out byte[] info));
                Assert.AreEqual(AccountOps.ServerInfo, info[0]);
                var r = new FrameReader(info, 1);
                r.U16(); r.String(AccountLimits.ServerName); r.Bool(); r.Bool(); r.Bool(); r.U8();
                if (!r.AtEnd)
                    r.Bool();
                r.ExpectEnd(); // exactly what the pre-token reader demands
                Assert.IsTrue(session.TryOpen(frames[2], null, out byte[] announcement));
                Assert.AreEqual("88534d463101", H(announcement));
            }
        }

        [Test]
        public void ANewClientAgainstAServerThatNeverAnnouncesAnything_LearnsThatAfterTheWait_AndRaisesChanged()
        {
            using (var rig = new GatewayRig(policy: Policy(p => p.ResumeTokens = false)))
            {
                AccountClient c = rig.Connect(1, "10.0.0.5");
                Assert.IsFalse(c.ResumeSupported);
                Assert.IsFalse(c.FeaturesKnown, "an announcement could still be on its way: a stored token is not thrown away yet");
                int changed = 0;
                c.Changed += () => changed++;
                rig.Clock.Advance(AccountClient.FeaturesWaitMs + 1);
                c.Tick();
                Assert.IsTrue(c.FeaturesKnown);
                Assert.AreEqual(1, changed, "whoever waited for the answer decides now");
            }
        }

        [Test]
        public void ANewClientTakesTheFeaturesFromTheAnnouncementAtOnce()
        {
            using (var rig = new GatewayRig(policy: Policy()))
            {
                AccountClient c = rig.Connect(1, "10.0.0.5");
                Assert.IsTrue(c.ResumeSupported);
                Assert.IsTrue(c.FeaturesKnown);
            }
        }

        // ================================================================== the throttle
        private static LoginThrottle Throttle(ManualClock clock, Action<LoginThrottle> tweak = null)
        {
            var t = new LoginThrottle(clock, 12, Enumerable.Range(1, 16).Select(i => (byte)i).ToArray());
            tweak?.Invoke(t);
            return t;
        }

        [Test]
        public void KnownPairsAreExactAndBounded_NoStrangerIsEverKnown_AndTheOldestPairGoesFirst()
        {
            var clock = new ManualClock(1_000_000L);
            LoginThrottle t = Throttle(clock, x => x.KnownPairCapacity = 16);
            for (int i = 0; i < 100; i++)
                t.Succeeded("acct-" + i, "addr-" + i);
            Assert.IsTrue(t.IsKnownAddress("acct-99", "addr-99"));
            Assert.IsFalse(t.IsKnownAddress("acct-0", "addr-0"), "the table holds sixteen pairs: the oldest were forgotten");
            int strangers = 0;
            for (int i = 0; i < 10_000; i++)
                if (t.IsKnownAddress("victim-" + i, "addr-" + (i % 100)) || t.IsKnownAddress("acct-" + (i % 100), "stranger-" + i))
                    strangers++;
            Assert.AreEqual(0, strangers, "a pair nobody logged in from is never known, whatever else was set");
        }

        [Test]
        public void ARegistrationMakesTheAddressKnown_ButEarnsNoSprayCredit_AndClearsNoFailure()
        {
            var clock = new ManualClock(1_000_000L);
            LoginThrottle t = Throttle(clock);
            t.Failed("alice", "home");
            t.Registered("alice", "home");
            Assert.IsTrue(t.IsKnownAddress("alice", "home"));
            Assert.IsFalse(t.IsKnownAddress("alice", "elsewhere"));
            // a source that "registered" many accounts is still a sprayer when it fails with many others
            for (int i = 0; i < 12; i++)
                t.Registered("mine-" + i, "spray");
            long penalties = t.SprayPenalties;
            for (int i = 0; i < 12; i++)
                t.Failed("theirs-" + i, "spray");
            Assert.Greater(t.SprayPenalties, penalties, "registrations give no spraying tolerance");
        }

        [Test]
        public void JunkResumesLockOnlyResumes_ForTheAllowanceOfAnAddress_AndTheLockLeaksAway()
        {
            var clock = new ManualClock(1_000_000L);
            LoginThrottle t = Throttle(clock);
            for (int i = 0; i < t.FreeRemoteFailures; i++)
            {
                Assert.AreEqual(0, t.ResumeJunkRetryAfterMs("x"));
                t.NoteResumeJunk("x");
            }
            Assert.Greater(t.ResumeJunkRetryAfterMs("x"), 0, "the resumes of the address wait");
            Assert.AreEqual(0, t.RetryAfterMs(null, "x"), "the password path never sees it");
            Assert.AreEqual(0, t.RetryAfterMs("alice", "x"));
            Assert.AreEqual(0, t.ResumeJunkRetryAfterMs("y"), "another address is untouched");
            clock.Advance(t.MaxLockMs + 1);
            Assert.AreEqual(0, t.ResumeJunkRetryAfterMs("x"));
        }

        [Test]
        public void TheJunkTableIsBounded()
        {
            var clock = new ManualClock(1_000_000L);
            LoginThrottle t = Throttle(clock, x => x.ResumeJunkCapacity = 16);
            long before = GC.GetTotalMemory(true);
            for (int i = 0; i < 200_000; i++)
                t.NoteResumeJunk("invented-" + i);
            long grown = GC.GetTotalMemory(true) - before;
            Assert.Less(grown, 1_000_000, "memory does not grow with invented addresses");
        }

        [Test]
        public void AnAccountThatEntersTheDistributedGuessStateRaisesTheOperatorAlertOnce()
        {
            var clock = new ManualClock(1_000_000L);
            LoginThrottle t = Throttle(clock);
            var alerts = new List<string>();
            t.AccountRateLimited += k => alerts.Add(k);
            for (int i = 0; i < 100; i++)
            {
                clock.Advance(10);
                t.Failed("alice", "bot-" + i);
            }
            Assert.AreEqual(1, alerts.Count, "once, when the account enters the state: not once per failure");
            Assert.AreEqual("alice", alerts[0]);
        }

        [Test]
        public void ALeakyCounter_ForgetsOneFailureForEveryShareOfTheForgetTime_AndSaturatesItsLock()
        {
            var clock = new ManualClock(1_000_000L);
            LoginThrottle t = Throttle(clock);
            t.SprayBaseLockMs = long.MaxValue / 4;
            t.MaxLockMs = long.MaxValue / 2;
            for (int i = 0; i < 5; i++)
                t.Failed("alice", "home"); // the fifth wrong password locks the pair
            Assert.Greater(t.RetryAfterMs("alice", "home"), 0);
            clock.Advance(t.MaxLockMs > 3_600_000 ? 3_600_000 : t.MaxLockMs);
            Assert.AreEqual(0, t.RetryAfterMs("alice", "home"));
            clock.Advance(t.ForgetAfterMs + 1);
            for (int i = 0; i < 4; i++)
                t.Failed("alice", "home");
            Assert.AreEqual(0, t.RetryAfterMs("alice", "home"), "after the forget time the count started again");
        }

        // ================================================================== the work queue
        [Test]
        public void ThePriorityLaneMayUseTheReserve_TheBulkLaneIsBoundedAsEver_AndTheReserveIsBounded()
        {
            using (var queue = new AccountWorkQueue(false, 2, 2))
            {
                Assert.AreEqual(1, queue.PriorityReserve);
                var release = new ManualResetEventSlim(false);
                var started = new CountdownEvent(2);
                Action<int> done = r => { };
                for (int i = 0; i < 2; i++)
                    queue.Run(() => { started.Signal(); release.Wait(10_000); return 1; }, done);
                Assert.IsTrue(started.Wait(5000));
                queue.Run(() => 1, done);
                queue.Run(() => 1, done);
                Assert.Throws<BusyException>(() => queue.Run(() => 1, done), "the bulk lane is full at workers + capacity");
                queue.RunPriority(() => 1, done); // the reserve
                Assert.Throws<BusyException>(() => queue.RunPriority(() => 1, done), "and the reserve is bounded too");
                Assert.AreEqual(5, queue.Pending);
                release.Set();
                SpinWait.SpinUntil(() => queue.Ready >= 5, 5000);
                queue.Pump(int.MaxValue, 0);
                Assert.AreEqual(0, queue.Pending);
                queue.Run(() => 1, done); // room again
            }
        }

        [Test]
        public void APriorityItemRunsBeforeTheBulkItemsThatWaitedLonger()
        {
            using (var queue = new AccountWorkQueue(false, 1, 3))
            {
                var release = new ManualResetEventSlim(false);
                var started = new ManualResetEventSlim(false);
                var order = new List<string>();
                queue.Run(() => { started.Set(); release.Wait(10_000); return 0; }, r => { });
                Assert.IsTrue(started.Wait(5000));
                queue.Run(() => { lock (order) order.Add("bulk-1"); return 0; }, r => { });
                queue.Run(() => { lock (order) order.Add("bulk-2"); return 0; }, r => { });
                queue.RunPriority(() => { lock (order) order.Add("priority"); return 0; }, r => { });
                release.Set();
                Assert.IsTrue(SpinWait.SpinUntil(() => { lock (order) return order.Count == 3; }, 5000));
                CollectionAssert.AreEqual(new[] { "priority", "bulk-1", "bulk-2" }, order);
                queue.Pump(int.MaxValue, 0);
            }
        }

        // ================================================================== the tombstone and the confirmation
        [Test]
        public void AConfirmationRetiresThePreviousTokenAtOnce_AndItsPresentationIsAReplay()
        {
            using (ResumeKit k = new ResumeKit(LocalFileDatabase.OpenInMemory()))
            {
                k.Register("alice");
                byte[] a = k.Remember("alice", "10.0.0.5");
                k.Clock.Advance(1_000);
                AccountResult resumed = k.Resume(a);
                Assert.IsTrue(resumed.Ok);
                Assert.IsTrue(k.Svc.ConfirmResume(resumed.DeviceKey), "the client showed it holds the new token");
                k.Clock.Advance(5_000); // well inside the grace
                AccountResult copy = k.Resume(a, "10.0.0.9");
                Assert.IsFalse(copy.Ok);
                Assert.IsTrue(copy.Replayed, "a lost answer is over: the old token is a copy");
                Assert.AreEqual(0, k.Db.ListDeviceTokens(k.Db.FindAccountByName("alice").Id, k.Clock.NowMs).Count, "that device's chain is revoked");
            }
        }

        [Test]
        public void WithoutAConfirmationTheGraceStillServesAClientWhoseAnswerWasLost()
        {
            using (ResumeKit k = new ResumeKit(LocalFileDatabase.OpenInMemory()))
            {
                k.Register("alice");
                byte[] a = k.Remember("alice", "10.0.0.5");
                k.Clock.Advance(1_000);
                Assert.IsTrue(k.Resume((byte[])a.Clone()).Ok); // the answer is lost
                k.Clock.Advance(30_000);
                Assert.IsTrue(k.Resume(a).Ok, "inside the grace the old token is honoured");
            }
        }

        [Test]
        public void AConfirmationOfAnUnknownOrMalformedKeyChangesNothingAndNeverThrows()
        {
            using (ResumeKit k = new ResumeKit(LocalFileDatabase.OpenInMemory()))
            {
                Assert.IsFalse(k.Svc.ConfirmResume(null));
                Assert.IsFalse(k.Svc.ConfirmResume(""));
                Assert.IsFalse(k.Svc.ConfirmResume("not-a-hash"));
                Assert.IsFalse(k.Svc.ConfirmResume(new string('a', 64)));
            }
        }

        // ================================================================== a ban ends what it must end
        [Test]
        public void ABanByTheOperatorEndsTheLiveSessionAtOnce_AndAPasswordLoginIsRefused()
        {
            using (var rig = new GatewayRig(policy: Policy()))
            {
                AccountClient c = rig.Connect(1, "10.0.0.5");
                Assert.IsTrue(c.Register("alice", Pw, "", true));
                Assert.AreEqual(1, rig.Ctx.Sessions.SessionCount(rig.Db.FindAccountByName("alice").Id));
                AccountResult ban = rig.Accounts.BanByOperator("alice", 0, "cheating", "operator-eve");
                Assert.IsTrue(ban.Ok, ban.Message);
                StringAssert.Contains("ref ", ban.Message);
                Assert.IsTrue(rig.Kicked(1) || c.Phase == ClientPhase.Closed, "the session ended now, not at its next login");
                StringAssert.Contains("banned", c.Message.ToLowerInvariant());
                AccountClient again = rig.Connect(2, "10.0.0.5");
                Assert.IsTrue(again.Login("alice", Pw, false));
                Assert.AreNotEqual(ClientPhase.LoggedIn, again.Phase);
            }
        }

        [Test]
        public void EndingAllSessionsByTheOperatorEndsTheLiveOnesAndKillsTheTokens()
        {
            using (var rig = new GatewayRig(policy: Policy()))
            {
                var store = new MemoryResumeTokenStore();
                AccountClient c = rig.Connect(1, "10.0.0.5");
                c.TokenStore = store;
                Assert.IsTrue(c.Register("alice", Pw, "", true));
                byte[] token = store.Load(c.ServerFingerprint);
                Assert.IsTrue(rig.Accounts.EndSessionsByOperator("alice", "incident").Ok);
                Assert.IsTrue(rig.Kicked(1) || c.Phase == ClientPhase.Closed);
                var store2 = new MemoryResumeTokenStore();
                store2.Save(c.ServerFingerprint, token);
                AccountClient later = rig.Connect(2, "10.0.0.5");
                later.TokenStore = store2;
                later.TryAutoResume();
                Assert.IsTrue(later.NeedsPassword, "the token died with the generation");
            }
        }

        [Test]
        public void ASessionThatSurvivesABanMadeByAnotherProcessEndsAtItsNextRevalidation()
        {
            using (var rig = new GatewayRig(policy: Policy()))
            {
                AccountClient c = rig.Connect(1, "10.0.0.5");
                Assert.IsTrue(c.Register("alice", Pw, "", true));
                rig.Db.BanAccount(rig.Db.FindAccountByName("alice").Id, 0, "x", rig.Clock.NowMs, "op"); // another process: the service raised nothing
                rig.Clock.Advance(AccountSessionHandler.RevalidateMs + 1_000);
                c.RefreshCharacters();
                Assert.IsTrue(rig.Kicked(1) || c.Phase == ClientPhase.Closed);
            }
        }

        [Test]
        public void AnHonestSessionIsNotEndedByItsOwnPasswordChange()
        {
            using (var rig = new GatewayRig(policy: Policy()))
            {
                AccountClient c = rig.Connect(1, "10.0.0.5");
                Assert.IsTrue(c.Register("alice", Pw, "", true));
                rig.Clock.Advance(3_000);
                Assert.IsTrue(c.ChangePassword(Pw, "another-long-enough-pass-2"));
                rig.Clock.Advance(AccountSessionHandler.RevalidateMs + 1_000);
                c.RefreshCharacters();
                rig.Clock.Advance(AccountSessionHandler.RevalidateMs + 1_000);
                c.RefreshCharacters();
                Assert.AreEqual(ClientPhase.LoggedIn, c.Phase, "the asking session adopted the new generation");
            }
        }

        [Test]
        public void ALeaseOfABannedAccountIsRenewedAndSavedDuringTheGrace_ThenRefused_ButTheFinalReleaseIsStillTaken()
        {
            using (ICharacterDatabase db = LocalFileDatabase.OpenInMemory())
            {
                var clock = new ManualClock();
                AccountRecord a = db.CreateAccount("alice", "not-a-real-hash", clock.NowMs).Value;
                CharacterRecord c = db.CreateCharacter(a.Id, "Alicia", null, 0, clock.NowMs).Value;
                var host = new HostRef("srv", db.RegisterHost("srv", clock.NowMs), "city");
                DbResult<LeaseGrant> g = db.AcquireLease(c.Id, a.Id, host, clock.NowMs, 30_000);
                Assert.IsTrue(g.IsOk, g.ToString());
                Assert.IsTrue(db.BanAccount(a.Id, 0, "cheating", clock.NowMs, "operator-eve").IsOk);
                Assert.AreEqual(DbStatus.Ok, db.RenewLease(g.Value.Token, clock.NowMs, 30_000), "the grace starts at the first sighting");
                clock.Advance(20_000);
                Assert.AreEqual(DbStatus.Ok, db.RenewLease(g.Value.Token, clock.NowMs, 30_000));
                clock.Advance(50_000);
                Assert.AreEqual(DbStatus.Banned, db.RenewLease(g.Value.Token, clock.NowMs, 30_000), "after the grace");
                DbResult<long> save = db.Save(g.Value.Token, g.Value.Record.Version, SaveSet.Of("t", new Dictionary<string, string> { { SectionNames.Profile, "{}" } }), clock.NowMs, 30_000);
                Assert.AreEqual(DbStatus.Banned, save.Status);
                // the player is removed and the game server writes the final save: that must not be lost
                Assert.AreEqual(DbStatus.Ok, db.Release(g.Value.Token, g.Value.Record.Version, null, clock.NowMs), "the release is never refused for a ban");
            }
        }

        [Test]
        public void ALiftedBanForgetsTheGrace()
        {
            using (ICharacterDatabase db = LocalFileDatabase.OpenInMemory())
            {
                var clock = new ManualClock();
                AccountRecord a = db.CreateAccount("alice", "not-a-real-hash", clock.NowMs).Value;
                CharacterRecord c = db.CreateCharacter(a.Id, "Alicia", null, 0, clock.NowMs).Value;
                var host = new HostRef("srv", db.RegisterHost("srv", clock.NowMs), "city");
                DbResult<LeaseGrant> g = db.AcquireLease(c.Id, a.Id, host, clock.NowMs, 30_000);
                db.BanAccount(a.Id, 0, "x", clock.NowMs, "op");
                db.RenewLease(g.Value.Token, clock.NowMs, 30_000);
                clock.Advance(120_000);
                Assert.AreEqual(DbStatus.Banned, db.RenewLease(g.Value.Token, clock.NowMs, 30_000));
                Assert.AreEqual(DbStatus.Ok, db.UnbanAccount(a.Id, clock.NowMs, "op"));
                DbResult<LeaseGrant> again = db.AcquireLease(c.Id, a.Id, host, clock.NowMs, 30_000);
                Assert.IsTrue(again.IsOk, again.ToString());
                Assert.AreEqual(DbStatus.Ok, db.RenewLease(again.Value.Token, clock.NowMs, 30_000));
            }
        }

        // ================================================================== the password is canonical
        [Test]
        public void NfcNfdAndFullWidthSpellingsOfOnePasswordAreOnePassword()
        {
            string nfc = "café-lantern-pass-42";
            string nfd = nfc.Normalize(NormalizationForm.FormD);
            Assert.AreNotEqual(nfc, nfd);
            Assert.AreEqual(PasswordHasher.Canonical(nfc), PasswordHasher.Canonical(nfd));
            string stored = PasswordHasher.Hash(nfc, PasswordHasher.MinIterations);
            Assert.IsTrue(PasswordHasher.Verify(nfd, stored, null, out bool legacy));
            Assert.IsFalse(legacy, "both spellings are the canonical one: no fallback was needed");
            string fullWidth = new string("password123".Select(ch => (char)(ch + 0xFEE0)).ToArray());
            Assert.AreEqual("password123", PasswordHasher.Canonical(fullWidth));
            Assert.AreEqual("plain-ascii-stays", PasswordHasher.Canonical("plain-ascii-stays"));
            Assert.AreEqual("", PasswordHasher.Canonical(null));
        }

        [Test]
        public void AHashMadeBeforePasswordsWereCanonicalisedStillVerifiesOnce_ThenIsMadeAgain()
        {
            // a legacy hash of a NON-canonical password (what an older build stored: the password as it was typed)
            string typed = ("café-lantern-pass-42").Normalize(NormalizationForm.FormD);
            var salt = new byte[16];
            new Random(5).NextBytes(salt);
            byte[] dk;
#pragma warning disable SYSLIB0060 // the constructor an older build used (obsolete from .NET 10; the same bytes as Rfc2898DeriveBytes.Pbkdf2)
            using (var kdf = new Rfc2898DeriveBytes(Encoding.UTF8.GetBytes(typed), salt, PasswordHasher.MinIterations, HashAlgorithmName.SHA256))
                dk = kdf.GetBytes(32);
#pragma warning restore SYSLIB0060
            string legacyHash = "pbkdf2-sha256$" + PasswordHasher.MinIterations + "$" + Convert.ToBase64String(salt) + "$" + Convert.ToBase64String(dk);
            Assert.IsTrue(PasswordHasher.Verify(typed, legacyHash, null, out bool legacy));
            Assert.IsTrue(legacy, "it matched only as typed");
            Assert.IsFalse(PasswordHasher.Verify("another-password-entirely", legacyHash, null, out _));
            using (ICharacterDatabase db = LocalFileDatabase.OpenInMemory())
            {
                var svc = new AccountService(db, new ManualClock(1_000_000_000L), Policy());
                AccountRecord made = db.CreateAccount("jose", legacyHash, 1).Value;
                Assert.IsTrue(svc.Login("jose", typed, "10.0.0.1").Ok);
                Assert.AreNotEqual(legacyHash, db.GetAccount(made.Id).PasswordHash, "the hash was made again in the canonical form");
                Assert.IsTrue(svc.Login("jose", typed.Normalize(NormalizationForm.FormC), "10.0.0.2").Ok, "and the other spelling works now");
            }
        }

        [Test]
        public void TheOperatorsListIsReadWithItsFirstEntry_LoneCarriageReturnsAndFoldedNonAsciiEntries()
        {
            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "p3fix-list-" + Guid.NewGuid().ToString("N") + ".txt");
            try
            {
                System.IO.File.WriteAllBytes(path, new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes("firstentryword\rsecondentryword\r\nÉTÉ-lantern-list\n")).ToArray());
                Assert.IsTrue(BreachedPasswords.TryLoadWithOperatorFile(path, out PasswordBlocklist list, out string problem), problem);
                Assert.IsTrue(list.IsListed("firstentryword"), "the first line of a file with a byte order mark");
                Assert.IsTrue(list.IsListed("secondentryword"), "a lone carriage return ends a line");
                Assert.IsTrue(list.IsListed("été-lantern-list"), "a non-ASCII entry is compared without case");
                Assert.AreEqual(3, list.OperatorEntries);
                System.IO.File.WriteAllText(path, "ok\nsome\u0001thing\n");
                Assert.IsFalse(BreachedPasswords.TryLoadWithOperatorFile(path, out _, out string binary));
                StringAssert.Contains("control", binary);
            }
            finally { System.IO.File.Delete(path); }
        }

        // ================================================================== address forms
        [Test]
        public void AnEmbeddedLoopbackOrZeroAddressBehindAGatewayIsUnknown_NeverLoopback()
        {
            Assert.AreEqual(AddressKind.Unknown, AddressKey.Parse("64:ff9b::127.0.0.1").Kind);
            Assert.AreEqual(AddressKind.Unknown, AddressKey.Parse("2002:7f00:1::1").Kind);
            Assert.AreEqual(AddressKind.Unknown, AddressKey.Parse("64:ff9b::0.0.0.0").Kind);
            Assert.AreEqual(AddressKey.Parse("203.0.113.9").Key, AddressKey.Parse("64:ff9b::203.0.113.9").Key, "the NAT64 client is its IPv4 address");
            Assert.AreEqual(AddressKey.Parse("203.0.113.9").Key, AddressKey.Parse("2002:cb00:7109::1").Key, "and so is the 6to4 one");
            Assert.AreEqual(AddressKind.V6, AddressKey.Parse("2001:db8:1:2::1").Kind, "an ordinary IPv6 address is unchanged");
        }

        // ================================================================== a busy database is a wait, not a refusal: every status
        [TestCase("Throttled")]
        [TestCase("Unavailable")]
        [TestCase("Denied")]
        [TestCase("Exists")]
        [TestCase("TooLarge")]
        public void EveryDatabaseStatusThatSaysNothingAboutTheTokenIsAWait_NobodyIsCounted(string status)
        {
            var db = new P3vSlowDb(LocalFileDatabase.OpenInMemory());
            using (var kit = new ResumeKit(db))
            {
                kit.Register("alice");
                byte[] token = kit.Remember("alice", "10.0.0.5");
                db.RefuseUseWith = status;
                for (int i = 0; i < 60; i++)
                {
                    AccountResult r = kit.Svc.Resume((byte[])token.Clone(), ResumeKit.Key("10.0.0.5"));
                    Assert.AreEqual(LoginOutcome.Wait, r.Outcome, status);
                }
                Assert.AreEqual(0, kit.Svc.Throttle.ResumeJunkRetryAfterMs(ResumeKit.Key("10.0.0.5")), "a shed lookup is nobody's failure");
                db.RefuseUseWith = null;
                Assert.IsTrue(kit.Svc.Resume(token, ResumeKit.Key("10.0.0.5")).Ok, "the token was never touched");
            }
        }

        // ================================================================== a restore from a backup
        /// <summary>
        /// A database restored from an older backup brings back every token that was revoked after it. The operator's documented step after a restore, <see cref="IHubDatabase.ChangeDbInstanceId"/>, deletes every resume token
        /// and raises every account's session generation, so no remembered token and no session made before opens the account again.
        /// </summary>
        [Test]
        public void TheInstanceIdChangeAfterARestoreKillsEveryResumeTokenAndRaisesEverySessionGeneration()
        {
            var clock = new ManualClock(1_700_000_000_000L);
            using (LocalFileDatabase db = LocalFileDatabase.OpenInMemory())
            {
                var svc = new AccountService(db, clock, Policy());
                string ip = AddressKey.ForConnection("10.0.0.5", false).Key;
                AccountResult a = svc.Register("alice", Pw, ip);
                AccountResult b = svc.Register("bobby", Pw, ip);
                Assert.IsTrue(a.Ok && b.Ok);
                byte[] tokenA = svc.Login("alice", Pw, ip, false, true).ResumeToken;
                byte[] tokenB = svc.Login("bobby", Pw, ip, false, true).ResumeToken;
                Assert.IsNotNull(tokenA);
                Assert.IsNotNull(tokenB);
                long genA = db.GetAccount(a.Account.Id).SessionGen;
                clock.Advance(1_000);
                db.ChangeDbInstanceId("operator-eve", clock.NowMs);
                Assert.AreEqual(genA + 1, db.GetAccount(a.Account.Id).SessionGen, "every account's session generation goes up");
                Assert.AreEqual(0, db.ListDeviceTokens(a.Account.Id, clock.NowMs).Count + db.ListDeviceTokens(b.Account.Id, clock.NowMs).Count, "every resume token is gone");
                Assert.AreEqual(LoginOutcome.NeedPassword, svc.Resume((byte[])tokenA.Clone(), ip).Outcome);
                Assert.AreEqual(LoginOutcome.NeedPassword, svc.Resume((byte[])tokenB.Clone(), ip).Outcome);
                Assert.IsTrue(svc.Login("alice", Pw, ip).Ok, "the password still opens the account (a restore does not touch passwords)");
            }
        }

        // ================================================================== no secret in the new paths
        [Test]
        public void NoTokenNoKeyNoPasswordInLogsMetricsAuditOrTextsThroughTheNewPaths()
        {
            using (var rig = new GatewayRig(policy: Policy()))
            {
                var store = new MemoryResumeTokenStore();
                AccountClient c = rig.Connect(1, "10.0.0.5");
                c.TokenStore = store;
                Assert.IsTrue(c.Register("alice", Pw, "", true));
                byte[] token = store.Load(c.ServerFingerprint);
                c.Logout(false);
                var thiefStore = new MemoryResumeTokenStore();
                thiefStore.Save(c.ServerFingerprint, (byte[])token.Clone());
                AccountClient thief = rig.Connect(2, "10.0.0.9");
                thief.TokenStore = thiefStore;
                Assert.IsTrue(thief.TryAutoResume());
                var secrets = new List<byte[]> { token, thiefStore.Load(c.ServerFingerprint) };
                rig.Clock.Advance(3_000);
                thief.RefreshCharacters(); // the confirmation
                rig.Accounts.BanByOperator("alice", 0, "cheating", "op");
                rig.Clock.Advance(AccountSessionHandler.RevalidateMs);
                var texts = new List<string>(rig.Sink.Snapshot());
                texts.AddRange(rig.Metrics.Names());
                texts.AddRange(rig.Db.ReadAudit(10_000, null).Select(e => e.ToString()));
                texts.Add(thief.Message ?? "");
                texts.Add(c.Message ?? "");
                string all = string.Join("\n", texts);
                foreach (byte[] s in secrets.Where(x => x != null))
                {
                    StringAssert.DoesNotContain(H(s), all);
                    StringAssert.DoesNotContain(Convert.ToBase64String(s), all);
                    StringAssert.DoesNotContain(AccountsP3VerifyResumeTestsBase.KeyOf(s, "10.0.0.5"), all);
                }
                StringAssert.DoesNotContain(Pw, all);
            }
        }
    }
}
#endif
