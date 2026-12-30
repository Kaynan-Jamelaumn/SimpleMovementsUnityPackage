#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Threading;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>Password storage v2 (pepper, 600k iterations), upgrades, password changes, the login throttle that cannot lock the owner out, registration limits and the hashing gate. Plain C#.</summary>
    public class SecurityAccountTests
    {
        private ManualClock clock;
        private ICharacterDatabase db;

        [SetUp]
        public void SetUp()
        {
            clock = new ManualClock();
            db = LocalFileDatabase.OpenInMemory();
        }

        [TearDown]
        public void TearDown() => db.Dispose();

        private static IPepperProvider Pepper(params byte[] seeds)
        {
            var list = new List<byte[]>();
            foreach (byte s in seeds)
            {
                var p = new byte[32];
                for (int i = 0; i < 32; i++)
                    p[i] = (byte)(s + i);
                list.Add(p);
            }
            return new StaticPepper(list);
        }

        private AccountService Service(IPepperProvider pepper = null, Action<AccountPolicy> tweak = null)
        {
            var policy = new AccountPolicy { PasswordIterations = PasswordHasher.MinIterations, Pepper = pepper ?? NoPepper.Instance, RegistrationsPerAddressPerHour = 0, RegistrationsPerMinute = 0 };
            tweak?.Invoke(policy);
            return new AccountService(db, clock, policy);
        }

        // ------------------------------------------------------------------ hashing
        [Test]
        public void TheDefaultIterationCount_IsTheCurrentRecommendation()
        {
            Assert.GreaterOrEqual(PasswordHasher.DefaultIterations, 600_000);
            Assert.GreaterOrEqual(new AccountPolicy().PasswordIterations, 600_000);
        }

        [Test]
        public void PepperedHashes_NeedThePepper_AndStayVerifiableAfterRotation()
        {
            IPepperProvider p1 = Pepper(1);
            string h = PasswordHasher.Hash("correct horse battery", 1000, p1);
            StringAssert.StartsWith("pbkdf2-sha256-w$1000$", h);
            StringAssert.EndsWith("$" + p1.CurrentId, h);
            Assert.IsFalse(h.Contains("correct"));
            Assert.IsTrue(PasswordHasher.Verify("correct horse battery", h, p1));
            Assert.IsFalse(PasswordHasher.Verify("correct horse batterY", h, p1));
            Assert.IsFalse(PasswordHasher.Verify("correct horse battery", h, null), "no pepper: cannot verify (a stolen database alone is useless)");
            Assert.IsFalse(PasswordHasher.Verify("correct horse battery", h, NoPepper.Instance));
            Assert.IsFalse(PasswordHasher.Verify("correct horse battery", h, Pepper(9)), "another pepper");
            // rotation: the new pepper first, the old one kept for verifying
            IPepperProvider rotated = Pepper(2, 1);
            Assert.IsTrue(PasswordHasher.Verify("correct horse battery", h, rotated));
            Assert.IsTrue(PasswordHasher.NeedsUpgrade(h, 1000, rotated), "made with the retired pepper: upgrade at the next login");
            Assert.IsFalse(PasswordHasher.NeedsUpgrade(h, 1000, p1));
            Assert.AreNotEqual(PasswordHasher.Hash("x-password", 1000, p1), PasswordHasher.Hash("x-password", 1000, p1), "a salt per hash");
        }

        [Test]
        public void ApepperlessHash_StillVerifies_ButIsUpgradedOnceAPepperIsConfigured()
        {
            string v1 = PasswordHasher.Hash("legacy password 1", 1000);
            StringAssert.StartsWith("pbkdf2-sha256$1000$", v1);
            IPepperProvider pepper = Pepper(5);
            Assert.IsTrue(PasswordHasher.Verify("legacy password 1", v1, pepper), "old hashes keep working");
            Assert.IsTrue(PasswordHasher.NeedsUpgrade(v1, 1000, pepper));
            Assert.IsFalse(PasswordHasher.NeedsUpgrade(v1, 1000, NoPepper.Instance));
            Assert.IsTrue(PasswordHasher.NeedsUpgrade(v1, 2000, NoPepper.Instance), "fewer iterations than wanted");
            Assert.IsTrue(PasswordHasher.NeedsUpgrade("garbage", 1000, pepper));
        }

        [Test]
        public void MalformedHashes_AreNeverVerified_AndNeverThrow()
        {
            IPepperProvider pepper = Pepper(1);
            foreach (string bad in new[]
            {
                null, "", "x", "pbkdf2-sha256$1000$AAAA", "pbkdf2-sha256$notanumber$AAAAAAAAAAAAAAAAAAAAAA==$AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=",
                "pbkdf2-sha256$5$AAAAAAAAAAAAAAAAAAAAAA==$AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=", "pbkdf2-sha256-w$1000$AAAAAAAAAAAAAAAAAAAAAA==$AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=$",
                "pbkdf2-sha256$1000$!!!$???", new string('a', 600), "pbkdf2-sha256$999999999999$AAAAAAAAAAAAAAAAAAAAAA==$AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=",
            })
                Assert.IsFalse(PasswordHasher.Verify("anything-at-all", bad, pepper), bad);
        }

        [Test]
        public void PepperFromTheEnvironment()
        {
            var env = new Dictionary<string, string>();
            Func<string, string> get = k => env.TryGetValue(k, out string v) ? v : null;
            Assert.IsTrue(StaticPepper.TryFromEnvironment(get, out IPepperProvider none, out string problem));
            Assert.IsFalse(none.HasPepper);
            env["SM_PASSWORD_PEPPER"] = Convert.ToBase64String(new byte[32] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31, 32 });
            env["SM_PASSWORD_PEPPER_OLD"] = Convert.ToBase64String(new byte[32]);
            Assert.IsTrue(StaticPepper.TryFromEnvironment(get, out IPepperProvider two, out problem), problem);
            Assert.IsTrue(two.HasPepper);
            Assert.AreEqual(8, two.CurrentId.Length);
            Assert.IsNotNull(two.Get(two.CurrentId));
            env["SM_PASSWORD_PEPPER"] = "***not base64***";
            Assert.IsFalse(StaticPepper.TryFromEnvironment(get, out _, out problem), "a malformed pepper must stop the server, not be ignored");
            StringAssert.Contains("SM_PASSWORD_PEPPER", problem);
            env["SM_PASSWORD_PEPPER"] = Convert.ToBase64String(new byte[8]);
            Assert.IsFalse(StaticPepper.TryFromEnvironment(get, out _, out problem), "too short");
        }

        [Test]
        public void ARequiredPepper_IsEnforcedAtStart()
        {
            Assert.Throws<InvalidOperationException>(() => new AccountService(db, clock, new AccountPolicy { RequirePepper = true }));
            Assert.DoesNotThrow(() => new AccountService(db, clock, new AccountPolicy { RequirePepper = true, Pepper = Pepper(1) }));
        }

        // ------------------------------------------------------------------ the service
        [Test]
        public void NewAccounts_UseThePepper_AndAnOldHashIsUpgradedAtLogin()
        {
            IPepperProvider pepper = Pepper(3);
            AccountService old = Service(null);
            AccountRecord a = old.Register("alice", "long-enough-pass", "1.1.1.1").Account;
            StringAssert.StartsWith("pbkdf2-sha256$", db.GetAccount(a.Id).PasswordHash);
            AccountService upgraded = Service(pepper);
            Assert.IsTrue(upgraded.Login("alice", "long-enough-pass", "1.1.1.1").Ok);
            string now = db.GetAccount(a.Id).PasswordHash;
            StringAssert.StartsWith("pbkdf2-sha256-w$", now, "made again with the pepper");
            Assert.IsTrue(upgraded.Login("alice", "long-enough-pass", "1.1.1.1").Ok);
            Assert.IsFalse(old.Login("alice", "long-enough-pass", "1.1.1.1").Ok, "a server without the pepper cannot verify");
            AccountRecord b = upgraded.Register("bob", "another-long-pass", "1.1.1.2").Account;
            StringAssert.StartsWith("pbkdf2-sha256-w$", db.GetAccount(b.Id).PasswordHash);
        }

        [Test]
        public void ChangePassword_NeedsTheOldOne_AppliesTheRules_AndIsThrottled()
        {
            AccountService svc = Service(Pepper(1));
            AccountRecord a = svc.Register("alice", "first-password-1", "1.1.1.1").Account;
            Assert.IsFalse(svc.ChangePassword(a.Id, "wrong-password", "second-password-2", "1.1.1.1").Ok);
            Assert.IsFalse(svc.ChangePassword(a.Id, "first-password-1", "short", "1.1.1.1").Ok, "the rules apply to the new password");
            Assert.IsFalse(svc.ChangePassword(a.Id, "first-password-1", "alice", "1.1.1.1").Ok);
            Assert.IsFalse(svc.ChangePassword(a.Id, "first-password-1", "first-password-1", "1.1.1.1").Ok, "it must differ");
            Assert.IsFalse(svc.ChangePassword("no-such-account", "x", "second-password-2", "1.1.1.1").Ok);
            AccountResult ok = svc.ChangePassword(a.Id, "first-password-1", "second-password-2", "1.1.1.1");
            Assert.IsTrue(ok.Ok, ok.Message);
            Assert.IsFalse(svc.Login("alice", "first-password-1", "1.1.1.1").Ok, "the old password no longer works");
            Assert.IsTrue(svc.Login("alice", "second-password-2", "1.1.1.1").Ok);
            for (int i = 0; i < 5; i++)
                svc.ChangePassword(a.Id, "guess" + i + "-guess", "third-password-3", "6.6.6.6");
            AccountResult locked = svc.ChangePassword(a.Id, "second-password-2", "third-password-3", "6.6.6.6");
            Assert.IsFalse(locked.Ok, "guessing the current password through ChangePassword is throttled like a login");
            Assert.Greater(locked.RetryAfterMs, 0);
        }

        [Test]
        public void TheOperator_CanSetAPassword()
        {
            AccountService svc = Service(Pepper(1));
            AccountRecord a = svc.Register("alice", "first-password-1", "x").Account;
            Assert.IsFalse(svc.SetPasswordByOperator("nobody", "second-password-2").Ok);
            Assert.IsFalse(svc.SetPasswordByOperator("alice", "short").Ok);
            Assert.IsTrue(svc.SetPasswordByOperator("alice", "second-password-2").Ok);
            Assert.IsFalse(svc.Login("alice", "first-password-1", "x").Ok);
            Assert.IsTrue(svc.Login("alice", "second-password-2", "x").Ok);
        }

        [Test]
        public void PasswordRules_RefuseRepeatsAndTheCommonOnes()
        {
            Assert.IsFalse(PasswordRules.IsAcceptable("bob", "aaaaaaaaaaaa", out _));
            Assert.IsFalse(PasswordRules.IsAcceptable("bob", "qwertyuiop", out _));
            Assert.IsFalse(PasswordRules.IsAcceptable("bob", "PASSWORD", out _));
            Assert.IsTrue(PasswordRules.IsAcceptable("bob", "a perfectly fine passphrase", out _));
            Assert.IsFalse(PasswordRules.IsAcceptable("bob", new string('x', 129) + "y", out _));
        }

        // ------------------------------------------------------------------ the throttle
        [Test]
        public void Throttle_AGuessingBotnet_CannotLockTheOwnerOutFromTheirUsualAddress()
        {
            AccountService svc = Service();
            svc.Register("alice", "long-enough-pass", "10.0.0.1");
            Assert.IsTrue(svc.Login("alice", "long-enough-pass", "10.0.0.1").Ok, "the owner's usual address is remembered");
            // a botnet: 40 different addresses each try a wrong password
            for (int i = 0; i < 40; i++)
                Assert.IsFalse(svc.Login("alice", "wrong-" + i, "50.0.0." + i).Ok);
            AccountResult stranger = svc.Login("alice", "long-enough-pass", "99.9.9.9");
            Assert.IsFalse(stranger.Ok, "an address the owner never used waits while the account is under a distributed attack");
            Assert.Greater(stranger.RetryAfterMs, 0);
            Assert.IsTrue(svc.Login("alice", "long-enough-pass", "10.0.0.1").Ok, "the owner from the usual address is not locked out");
            clock.Advance(16 * 60_000);
            Assert.IsTrue(svc.Login("alice", "long-enough-pass", "99.9.9.9").Ok, "the lock runs out");
        }

        [Test]
        public void Throttle_OneAddress_CannotGuessManyAccounts()
        {
            AccountService svc = Service();
            for (int i = 0; i < 20; i++)
                svc.Login("name" + i, "guess-guess-guess", "9.9.9.9");
            Assert.Greater(svc.Login("another", "guess-guess-guess", "9.9.9.9").RetryAfterMs, 0);
            Assert.AreEqual(0, svc.Throttle.RetryAfterMs("someone", "8.8.8.8"));
        }

        [Test]
        public void Throttle_NothingIsEverEvicted_SoFloodingInventedKeysCannotResetAVictimsCount()
        {
            var t = new LoginThrottle(clock, 12); // 4,096 slots per table
            for (int i = 0; i < 5; i++)
                t.Failed("victim", "attacker-ip");
            Assert.Greater(t.RetryAfterMs("victim", "attacker-ip"), 0);
            for (int i = 0; i < 50_000; i++)
                t.Failed("junk-" + i, "addr-" + i);
            Assert.Greater(t.RetryAfterMs("victim", "attacker-ip"), 0, "the lock survives a flood of invented names and addresses");
        }

        [Test]
        public void Throttle_HasConstantMemory_AndWaitsGrowThenRunOut()
        {
            var t = new LoginThrottle(clock, 10);
            for (int i = 0; i < 5; i++)
                t.Failed("alice", "1.1.1.1");
            long first = t.RetryAfterMs("alice", "1.1.1.1");
            Assert.AreEqual(30_000, first, 100);
            t.Failed("alice", "1.1.1.1");
            Assert.Greater(t.RetryAfterMs("alice", "1.1.1.1"), first, "the next failure waits longer");
            clock.Advance(16 * 60_000);
            Assert.AreEqual(0, t.RetryAfterMs("alice", "1.1.1.1"), "and it runs out");
            clock.Advance(31 * 60_000);
            t.Failed("alice", "1.1.1.1");
            Assert.AreEqual(0, t.RetryAfterMs("alice", "1.1.1.1"), "failures are forgotten after a while: one failure is not a lock");
        }

        // ------------------------------------------------------------------ pepper after the slow function
        [Test]
        public void ThePepper_CanWrapEveryExistingHash_WithoutAnyPassword()
        {
            string v1 = PasswordHasher.Hash("dormant account password", 1000);
            IPepperProvider pepper = Pepper(7);
            string wrapped = PasswordHasher.WrapV1(v1, pepper);
            StringAssert.StartsWith("pbkdf2-sha256-w$1000$", wrapped);
            StringAssert.EndsWith("$" + pepper.CurrentId, wrapped);
            Assert.IsTrue(PasswordHasher.Verify("dormant account password", wrapped, pepper), "the owner's password still works after an offline wrap");
            Assert.IsFalse(PasswordHasher.Verify("dormant account passworD", wrapped, pepper));
            Assert.IsFalse(PasswordHasher.Verify("dormant account password", wrapped, Pepper(8)), "another pepper");
            Assert.IsFalse(PasswordHasher.Verify("dormant account password", wrapped, null), "a stolen database alone cannot even check a guess");
            Assert.IsFalse(wrapped.Contains(v1.Split('$')[3]), "the stored derived key is gone from the row");
            Assert.IsNull(PasswordHasher.WrapV1(wrapped, pepper), "an already wrapped hash is not wrapped twice");
            Assert.IsNull(PasswordHasher.WrapV1(v1, NoPepper.Instance));
            Assert.IsNull(PasswordHasher.WrapV1("garbage", pepper));
            Assert.AreEqual(wrapped.Split('$')[2], v1.Split('$')[2], "same salt");
        }

        [Test]
        public void TheIterationFloor_OverridesAStaleSetting()
        {
            var policy = new AccountPolicy { PasswordIterations = 1000, IterationFloor = 5000 };
            Assert.AreEqual(5000, policy.EffectiveIterations);
            var svc = new AccountService(db, clock, new AccountPolicy { PasswordIterations = 1000, IterationFloor = 2000, RegistrationsPerAddressPerHour = 0, RegistrationsPerMinute = 0, HashAttemptsBurst = 0 });
            AccountRecord a = svc.Register("alice", "long-enough-pass", "x").Account;
            StringAssert.StartsWith("pbkdf2-sha256$2000$", db.GetAccount(a.Id).PasswordHash, "an old asset's low number is not what a hash is made with");
            Assert.AreEqual(1000, new AccountPolicy { PasswordIterations = 1000 }.EffectiveIterations);
        }

        // ------------------------------------------------------------------ admission before hashing
        [Test]
        public void HashAttempts_AreAdmittedPerAddress_BeforeAnyHashRuns()
        {
            var gate = new HashingGate(2, 8);
            var svc = new AccountService(db, clock, new AccountPolicy
            {
                PasswordIterations = PasswordHasher.MinIterations, RegistrationsPerAddressPerHour = 0, RegistrationsPerMinute = 0,
                HashAttemptsBurst = 5, HashAttemptsPerSecond = 0.1, Gate = gate,
            });
            svc.Register("alice", "long-enough-pass", "1.2.3.4");
            int admitted = 0, refused = 0;
            for (int i = 0; i < 12; i++)
            {
                AccountResult r = svc.Login("alice", "long-enough-pass", "9.9.9.9");
                if (r.Ok)
                    admitted++;
                else if (r.Message.Contains("Too many attempts"))
                    refused++;
            }
            Assert.AreEqual(5, admitted, "five attempts in the burst");
            Assert.AreEqual(7, refused, "the rest are refused WITHOUT hashing");
            Assert.IsTrue(svc.Login("alice", "long-enough-pass", "8.8.8.8").Ok, "another address has its own budget");
            clock.Advance(11_000);
            Assert.IsTrue(svc.Login("alice", "long-enough-pass", "9.9.9.9").Ok, "the budget refills");
        }

        // ------------------------------------------------------------------ registration limits
        [Test]
        public void Registration_IsLimitedPerAddress_AndGlobally()
        {
            AccountService svc = Service(null, p => { p.RegistrationsPerAddressPerHour = 3; p.RegistrationsPerMinute = 0; });
            for (int i = 0; i < 3; i++)
                Assert.IsTrue(svc.Register("user" + i, "long-enough-pass", "7.7.7.7").Ok);
            AccountResult fourth = svc.Register("user3", "long-enough-pass", "7.7.7.7");
            Assert.IsFalse(fourth.Ok);
            Assert.Greater(fourth.RetryAfterMs, 0);
            Assert.IsTrue(svc.Register("user3", "long-enough-pass", "7.7.7.8").Ok, "another address");
            clock.Advance(3_600_000);
            Assert.IsTrue(svc.Register("user4", "long-enough-pass", "7.7.7.7").Ok, "an hour later");

            AccountService global = Service(null, p => { p.RegistrationsPerAddressPerHour = 0; p.RegistrationsPerMinute = 5; });
            int made = 0;
            for (int i = 0; i < 20; i++)
                if (global.Register("g" + i, "long-enough-pass", "5.5.5." + i).Ok)
                    made++;
            Assert.AreEqual(5, made, "the whole server makes at most five a minute");
        }

        // ------------------------------------------------------------------ the gate
        [Test]
        public void TheHashingGate_AnswersBusy_InsteadOfPilingUpHashes()
        {
            var gate = new HashingGate(1, 0);
            AccountService svc = Service(null, p => p.Gate = gate);
            svc.Register("alice", "long-enough-pass", "1.1.1.1");
            var inside = new ManualResetEventSlim(false);
            var release = new ManualResetEventSlim(false);
            var holder = new Thread(() => gate.TryRun(() => { inside.Set(); release.Wait(5000); return 1; }, out int _)) { IsBackground = true };
            holder.Start();
            Assert.IsTrue(inside.Wait(3000));
            AccountResult busy = svc.Login("alice", "long-enough-pass", "1.1.1.1");
            Assert.IsFalse(busy.Ok);
            StringAssert.Contains("busy", busy.Message);
            Assert.Greater(busy.RetryAfterMs, 0);
            Assert.IsFalse(svc.Register("bob", "long-enough-pass", "1.1.1.2").Ok);
            release.Set();
            holder.Join(5000);
            Assert.IsTrue(svc.Login("alice", "long-enough-pass", "1.1.1.1").Ok, "free again");
            Assert.AreEqual(0, svc.Throttle.RetryAfterMs("alice", "1.1.1.1"), "a refused (busy) attempt is not a wrong password");
        }

        // ------------------------------------------------------------------ tokens
        [Test]
        public void Tokens_StillWork_WithTheConstantTimeCompare()
        {
            var signer = new TokenSigner(TokenSigner.NewSecret());
            string t = signer.Sign("transfer", "char-1", clock.NowMs + 10_000, "x");
            Assert.IsTrue(signer.TryVerify(t, "transfer", clock.NowMs, out string subject, out string extra));
            Assert.AreEqual("char-1", subject);
            Assert.IsFalse(signer.TryVerify(t, "transfer", clock.NowMs + 10_001, out _, out _));
            Assert.IsFalse(signer.TryVerify(t.Substring(0, t.Length - 2) + "xx", "transfer", clock.NowMs, out _, out _));
        }
    }
}
#endif
