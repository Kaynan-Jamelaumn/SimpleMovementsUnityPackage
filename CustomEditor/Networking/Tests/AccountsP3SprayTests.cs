#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// The guessing controls of CH24/CH26 in <see cref="LoginThrottle"/>: the per-SOURCE distinct-account counter (password spraying) and the RATE (not a lock) that strangers get against an account that is under a distributed
    /// guess. Plain C#; a manual clock and a FIXED hash seed (so slot collisions, which the real throttle makes unpredictable on purpose, are repeatable here).
    /// </summary>
    public class AccountsP3SprayTests
    {
        private static readonly byte[] Seed = Enumerable.Range(1, 16).Select(i => (byte)(i * 11)).ToArray();

        private ManualClock clock;

        [SetUp]
        public void SetUp() => clock = new ManualClock(1_000_000_000L);

        private LoginThrottle Make(int bits = 16) => new LoginThrottle(clock, bits, Seed);

        // ================================================================== spraying
        [Test]
        public void TenDistinctAccountsFromOneSourceAreFine_TheEleventhIsASourcePenalty()
        {
            LoginThrottle t = Make();
            int penalties = 0;
            t.SprayPenaltyApplied += a => penalties++;
            for (int i = 0; i < 10; i++)
                t.Failed("account-" + i, "9.9.9.9");
            Assert.AreEqual(0, penalties);
            Assert.AreEqual(0, t.RetryAfterMs(null, "9.9.9.9"), "ten distinct accounts is not spraying");
            t.Failed("account-10", "9.9.9.9");
            Assert.AreEqual(1, penalties);
            Assert.AreEqual(1, t.SprayPenalties);
            Assert.AreEqual(t.SprayBaseLockMs, t.RetryAfterMs(null, "9.9.9.9"), 50, "the existing per-address lock, for the first penalty's length");
            Assert.AreEqual(0, t.RetryAfterMs(null, "8.8.8.8"), "another source is untouched");
        }

        [Test]
        public void ANameCountsOncePerSourcePerWindow_SoRepeatingOneNameIsNeverSpraying()
        {
            LoginThrottle t = Make();
            t.FreeAccountFailures = 100_000;
            t.FreeRemoteFailures = 100_000;
            t.FreeGlobalAccountFailures = 100_000;
            for (int i = 0; i < 500; i++)
                t.Failed("the-same-account", "9.9.9.9");
            Assert.AreEqual(0, t.SprayPenalties);
            // ...and it still counts as ONE among others
            for (int i = 0; i < 9; i++)
                t.Failed("other-" + i, "9.9.9.9");
            Assert.AreEqual(0, t.SprayPenalties, "ten distinct in all");
            t.Failed("another-new-one", "9.9.9.9");
            Assert.AreEqual(1, t.SprayPenalties);
        }

        [Test]
        public void InventingManyNamesDoesNotFoolTheCount_EachInventedNameIsADistinctAccountAndTheSourceIsPenalisedAtTheEleventh()
        {
            LoginThrottle t = Make();
            for (int i = 0; i < 11; i++)
                t.Failed("invented-" + Guid.NewGuid().ToString("N"), "7.7.7.7");
            Assert.AreEqual(1, t.SprayPenalties);
            // the table is fixed: a million distinct names from one source never use more memory (the ring holds fingerprints, nothing grows)
            long before = GC.GetTotalMemory(true);
            for (int i = 0; i < 200_000; i++)
                t.Failed("flood-" + i, "7.7.7.7");
            long after = GC.GetTotalMemory(true);
            Assert.Less(after - before, 4_000_000, "constant memory");
            Assert.Greater(t.SprayPenalties, 1);
        }

        [Test]
        public void AccountsSpreadOverMoreThanTheWindowAreNotSpraying()
        {
            LoginThrottle t = Make();
            for (int i = 0; i < 40; i++)
            {
                t.Failed("slow-" + i, "9.9.9.9");
                clock.Advance(t.SprayWindowMs / 5 + 1); // five names fit one window; the window starts over after it
            }
            Assert.AreEqual(0, t.SprayPenalties, "a few mistyped names an hour is a person");
        }

        [Test]
        public void RepeatedSprayingGrowsThePenalty_AndItIsForgottenAfterAnHourWithoutAnother()
        {
            LoginThrottle t = Make();
            t.FreeRemoteFailures = 1_000_000; // (the ordinary per-address failure lock is its own test: here only the spraying penalty speaks)
            t.FreeAccountFailures = 1_000_000;
            t.FreeGlobalAccountFailures = 1_000_000;
            long[] waits = new long[4];
            for (int round = 0; round < 4; round++)
            {
                for (int i = 0; i < 11; i++)
                    t.Failed("r" + round + "-account-" + i, "9.9.9.9");
                waits[round] = t.RetryAfterMs(null, "9.9.9.9");
                clock.Advance(waits[round] + 1_000); // the lock runs out, the next round follows at once
            }
            Assert.AreEqual(t.SprayBaseLockMs, waits[0], 50);
            Assert.AreEqual(2 * t.SprayBaseLockMs, waits[1], 50, "doubles");
            Assert.AreEqual(4 * t.SprayBaseLockMs, waits[2], 50);
            Assert.Greater(waits[3], waits[2]);
            Assert.LessOrEqual(waits[3], t.MaxLockMs, "capped at the throttle's maximum");
            clock.Advance(t.SprayStrikeForgetMs + 1);
            for (int i = 0; i < 11; i++)
                t.Failed("late-account-" + i, "9.9.9.9");
            Assert.AreEqual(t.SprayBaseLockMs, t.RetryAfterMs(null, "9.9.9.9"), 50, "after an hour of good behaviour it starts again from the base");
        }

        [Test]
        public void ASharedAddressToleratesMore_AndDistinctSuccessesFromTheSameAddressAddTolerance()
        {
            LoginThrottle shared = Make();
            for (int i = 0; i < 30; i++)
                shared.Failed("a" + i, "5.5.5.5", sharedAddress: true);
            Assert.AreEqual(0, shared.SprayPenalties, "thirty distinct accounts from a known shared address (3 x 10)");
            shared.Failed("a30", "5.5.5.5", sharedAddress: true);
            Assert.AreEqual(1, shared.SprayPenalties);

            LoginThrottle nat = Make();
            // a classroom: four different players log in from this address (distinct accounts, each a success)
            for (int i = 0; i < 4; i++)
                nat.Succeeded("pupil-" + i, "6.6.6.6");
            for (int i = 0; i < 10 + 4 * nat.SprayCreditPerSuccess; i++)
                nat.Failed("typo-" + i, "6.6.6.6");
            Assert.AreEqual(0, nat.SprayPenalties, "each distinct honest login adds tolerance");
            nat.Failed("typo-over", "6.6.6.6");
            Assert.AreEqual(1, nat.SprayPenalties);

            // the credit is capped, and the same account logging in again does not add more
            LoginThrottle cheat = Make();
            for (int i = 0; i < 50; i++)
                cheat.Succeeded("one-account", "4.4.4.4");
            for (int i = 0; i < 10 + cheat.SprayCreditPerSuccess; i++)
                cheat.Failed("s-" + i, "4.4.4.4");
            Assert.AreEqual(0, cheat.SprayPenalties);
            cheat.Failed("s-over", "4.4.4.4");
            Assert.AreEqual(1, cheat.SprayPenalties, "one account's repeated successes count once");
        }

        [Test]
        public void ThereIsNoEviction_FloodingInventedSourcesAndNamesCannotResetAVictimsCount()
        {
            LoginThrottle t = Make();
            for (int i = 0; i < 9; i++)
                t.Failed("victim-account-" + i, "40.40.40.40");
            for (int i = 0; i < 3_000; i++)
                t.Failed("noise-" + i, "n" + i);
            long before = t.SprayPenalties;
            t.Failed("victim-account-9", "40.40.40.40");
            t.Failed("victim-account-10", "40.40.40.40");
            Assert.Greater(t.RetryAfterMs(null, "40.40.40.40"), 0, "the count survived the flood (in the worst case a slot collision made it earlier, never later)");
            Assert.GreaterOrEqual(t.SprayPenalties, before);
        }

        [Test]
        public void AResumeOrAnUnknownAccountFailureWithoutAnAccountNeverCountsAsSpraying()
        {
            LoginThrottle t = Make();
            t.FreeRemoteFailures = 1_000_000;
            for (int i = 0; i < 100; i++)
                t.Failed(null, "3.3.3.3"); // failed resumes count against the address only
            Assert.AreEqual(0, t.SprayPenalties);
        }

        [Test]
        public void TheLimitIsCappedByWhatTheRingCanCountExactly()
        {
            LoginThrottle t = Make();
            t.SprayDistinctAccounts = 500;
            for (int i = 0; i < LoginThrottle.SprayRing + 5; i++)
                t.Failed("big-" + i, "2.2.2.2");
            Assert.GreaterOrEqual(t.SprayPenalties, 1, "even a silly setting is bounded by the ring (it is also reported by the policy validation)");
            var policy = new AccountPolicy { SprayDistinctAccounts = 500 };
            Assert.IsTrue(policy.Validate(false).Any(c => c.Level == CheckLevel.Warn && c.Name.Contains("guessing")));
        }

        // ================================================================== the metric
        [Test]
        public void ThePenaltyIsCountedThroughTheMetricsSeamAndTheLog_WithTheAddressOnlyAndNothingElse()
        {
            using (ICharacterDatabase db = LocalFileDatabase.OpenInMemory())
            {
                var metrics = new TestMetricsRegistry();
                var svc = new AccountService(db, clock, new AccountPolicy { PasswordIterations = PasswordHasher.MinIterations, RegistrationsPerAddressPerHour = 0, RegistrationsPerMinute = 0, HashAttemptsBurst = 0 });
                var seen = new List<string>();
                svc.AttachTelemetry(metrics, a => seen.Add(a));
                svc.AttachTelemetry(new TestMetricsRegistry(), a => seen.Add("second sink must be ignored"));
                for (int i = 0; i < 12; i++)
                    svc.Login("spray-target-" + i, "a-wrong-password-" + i, "9.9.9.9");
                Assert.AreEqual(1, metrics.Value("sm_account_spray_penalties_total"));
                CollectionAssert.AreEqual(new[] { "9.9.9.9" }, seen);
                Assert.AreEqual(1, svc.Throttle.SprayPenalties);
                foreach (string name in metrics.Names())
                    StringAssert.DoesNotContain("9.9.9.9", name, "an address is never a metric label");
            }
        }

        // ================================================================== a locked account: a rate, not a lock
        [Test]
        public void AnAccountUnderADistributedGuessLetsStrangersTryOncePerFiveSeconds_InsteadOfAHardLock()
        {
            LoginThrottle t = Make();
            for (int i = 0; i < 30; i++)
                t.Failed("victim", "50.0.0." + i); // 30 different addresses: the account-level limit is reached
            // the first stranger attempt is let through (and takes the slot)...
            Assert.AreEqual(0, t.RetryAfterMs("victim", "99.9.9.9"));
            // ...the next ones wait for the rest of the interval, never longer
            long wait = t.RetryAfterMs("victim", "98.9.9.9");
            Assert.Greater(wait, 0);
            Assert.LessOrEqual(wait, t.LockedAccountAttemptIntervalMs);
            clock.Advance(2_000);
            long later = t.RetryAfterMs("victim", "97.9.9.9");
            Assert.Greater(later, 0);
            Assert.LessOrEqual(later, t.LockedAccountAttemptIntervalMs - 2_000 + 1);
            clock.Advance(3_001);
            Assert.AreEqual(0, t.RetryAfterMs("victim", "96.9.9.9"), "one more attempt per interval");
            Assert.Greater(t.RetryAfterMs("victim", "95.9.9.9"), 0);
        }

        [Test]
        public void TheOwnersKnownAddressIsNeverRateLimitedByTheAccountLevelLimit_AndAnotherAccountIsUntouched()
        {
            LoginThrottle t = Make();
            t.Succeeded("victim", "10.0.0.1"); // the owner's usual address
            for (int i = 0; i < 40; i++)
                t.Failed("victim", "50.0.0." + i);
            for (int i = 0; i < 5; i++)
                Assert.AreEqual(0, t.RetryAfterMs("victim", "10.0.0.1"), "the owner at home");
            Assert.AreEqual(0, t.RetryAfterMs("bystander", "99.9.9.9"));
            Assert.AreEqual(0, t.RetryAfterMs("bystander", "99.9.9.9"));
        }

        [Test]
        public void ThePerAddressAndPerPairLocksStayHardLocks_AndARefusalDoesNotBurnTheAccountsSlot()
        {
            LoginThrottle t = Make();
            for (int i = 0; i < 30; i++)
                t.Failed("victim", "50.0.0." + i);
            for (int i = 0; i < 5; i++)
                t.Failed("victim", "77.7.7.7"); // this pair is locked (5 wrong passwords from one address)
            Assert.Greater(t.RetryAfterMs("victim", "77.7.7.7"), 20_000, "the pair lock is a lock");
            Assert.AreEqual(0, t.RetryAfterMs("victim", "99.9.9.9"), "the refused attempt above did not take the account's slot");
        }

        [Test]
        public void ThroughTheServiceAStrangerIsToldToWaitAFewSeconds_AndTheOwnersTokenStillGetsIn()
        {
            using (ICharacterDatabase db = LocalFileDatabase.OpenInMemory())
            {
                var svc = new AccountService(db, clock, new AccountPolicy { PasswordIterations = PasswordHasher.MinIterations, RegistrationsPerAddressPerHour = 0, RegistrationsPerMinute = 0, HashAttemptsBurst = 0, TokenRandom = new DeterministicRandom("spray-svc") });
                Assert.IsTrue(svc.Register("victim", "a-long-enough-pass-1", "10.0.0.1").Ok);
                AccountResult remembered = svc.Login("victim", "a-long-enough-pass-1", "10.0.0.1", false, true);
                Assert.IsTrue(remembered.Ok);
                Assert.IsNotNull(remembered.ResumeToken);
                for (int i = 0; i < 40; i++)
                    svc.Login("victim", "wrong-guess-" + i, "50.0.0." + i);
                clock.Advance(6_000); // (the wrong guesses above used up the account's one slot of this interval)
                AccountResult first = svc.Login("victim", "a-long-enough-pass-1", "99.9.9.9");
                Assert.IsTrue(first.Ok, "the first attempt of a stranger (here the owner on a new device) is let through: " + first.Message);
                AccountResult second = svc.Login("victim", "a-long-enough-pass-1", "98.9.9.9");
                Assert.IsFalse(second.Ok);
                Assert.Greater(second.RetryAfterMs, 0);
                Assert.LessOrEqual(second.RetryAfterMs, 5_000);
                AccountResult resumed = svc.Resume(remembered.ResumeToken, "10.0.0.1");
                Assert.IsTrue(resumed.Ok, "a token bypasses the account-level limit entirely");
            }
        }
    }
}
#endif
