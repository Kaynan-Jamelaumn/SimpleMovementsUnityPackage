#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// ADVERSARIAL VERIFICATION of the spraying counter, the locked-account rate and the address lock tables in <see cref="LoginThrottle"/> (accounts P3). Verify_* tests that FAIL are findings.
    /// </summary>
    public class AccountsP3VerifySprayTests
    {
        private static readonly byte[] Seed = Enumerable.Range(1, 16).Select(i => (byte)(i * 13 + 5)).ToArray();

        private ManualClock clock;

        [SetUp]
        public void SetUp() => clock = new ManualClock(1_000_000_000L);

        private LoginThrottle Make(int bits = 16) => new LoginThrottle(clock, bits, Seed);

        private static string V6Key(int i) => AddressKey.ForConnection("2001:db8:" + ((i >> 16) & 0xffff).ToString("x") + ":" + (i & 0xffff).ToString("x") + "::1", false).Key;

        // ================================================================== the NAT
        /// <summary>
        /// FINDING: the spraying penalty is the address lock (<c>remotes.LockedUntil</c>), which applies to EVERY login from the address, including logins of accounts that are KNOWN from it. One sprayer behind a shared
        /// address therefore locks all of its honest players for two minutes and more. (The spraying counter alone is isolated here by switching the older per-address failure lock off.)
        /// </summary>
        [Test]
        public void Verify_ASprayPenaltyDoesNotLockTheHonestPlayersKnownFromThatAddress()
        {
            LoginThrottle t = Make();
            t.FreeRemoteFailures = 1_000_000; // only the spraying counter speaks
            t.FreeAccountFailures = 1_000_000;
            t.FreeGlobalAccountFailures = 1_000_000;
            for (int i = 0; i < 50; i++)
                t.Succeeded("honest-" + i, "nat");
            int penaltiesBefore = (int)t.SprayPenalties;
            int sprayed = 0;
            while (t.SprayPenalties == penaltiesBefore && sprayed < 100)
                t.Failed("sprayed-" + sprayed++, "nat", sharedAddress: true);
            Assert.AreEqual(1, t.SprayPenalties, "the sprayer was penalised after " + sprayed + " distinct accounts");
            int locked = Enumerable.Range(0, 50).Count(i => t.RetryAfterMs("honest-" + i, "nat") > 0);
            TestContext.Out.WriteLine("sprayer penalised after " + sprayed + " distinct accounts; honest known players locked out: " + locked + " of 50 for " + t.RetryAfterMs("honest-0", "nat") + " ms");
            Assert.AreEqual(0, locked, "honest accounts that logged in from this address before are locked out together with the sprayer");
        }

        /// <summary>The same with every default as shipped (the older per-address failure lock included): the whole NAT stops, and the shared-address tolerance never gets a chance.</summary>
        [Test]
        public void Verify_AHonestSharedAddressWithTyposIsNotLockedBeforeTheSharedSprayLimit()
        {
            using (ICharacterDatabase db = LocalFileDatabase.OpenInMemory())
            {
                var svc = new AccountService(db, clock, new AccountPolicy { PasswordIterations = PasswordHasher.MinIterations, RegistrationsPerAddressPerHour = 0, RegistrationsPerNetworkPerHour = 0, RegistrationsPerMinute = 0, HashAttemptsBurst = 0 });
                const int players = 40;
                for (int i = 0; i < players; i++)
                {
                    AccountResult reg = svc.Register("pupil" + i, "a-long-enough-pass-" + i, "10.1.1." + (i % 200), null, null, true);
                    Assert.IsTrue(reg.Ok, reg.Message);
                }
                clock.Advance(3_600_000);
                int refusedHonest = 0, typos = 0;
                for (int i = 0; i < players; i++)
                {
                    // everybody in the class types the password wrong once (a typo), then right, all from ONE shared address (the guard says it is shared)
                    AccountResult wrong = svc.Login("pupil" + i, "a-long-enough-pasX-" + i, "9.9.9.9", true);
                    typos++;
                    clock.Advance(1_000);
                    AccountResult right = svc.Login("pupil" + i, "a-long-enough-pass-" + i, "9.9.9.9", true);
                    if (!right.Ok)
                        refusedHonest++;
                    clock.Advance(1_000);
                    if (!wrong.Ok && wrong.RetryAfterMs > 0)
                        refusedHonest++;
                }
                TestContext.Out.WriteLine(typos + " honest typos by " + players + " different players behind one shared address: " + refusedHonest + " honest attempts were told to wait");
                Assert.AreEqual(0, refusedHonest, "the shared-address spray tolerance is 30 distinct accounts (3 x 10): " + typos + " typos must not lock the address");
            }
        }

        /// <summary>A shared address with a slow steady trickle of honest typos (one every 12 minutes: 5 an hour for a school, a carrier's NAT would have thousands) is locked for good after the twentieth: the failure count only forgets after 30 minutes of SILENCE.</summary>
        [Test]
        public void Verify_ASlowTrickleOfHonestTyposNeverLocksTheAddressForEver()
        {
            LoginThrottle t = Make();
            int waits = 0, maxWait = 0;
            for (int i = 0; i < 60; i++)
            {
                string honest = "typist-" + (i % 30);
                long w = t.RetryAfterMs(honest, "nat");
                if (w > 0)
                {
                    waits++;
                    maxWait = (int)Math.Max(maxWait, w);
                }
                t.Failed(honest, "nat", sharedAddress: true); // the typo
                clock.Advance(5_000);
                long w2 = t.RetryAfterMs(honest, "nat"); // typed again, correctly
                if (w2 > 0)
                {
                    waits++;
                    maxWait = (int)Math.Max(maxWait, w2);
                }
                else
                    t.Succeeded(honest, "nat");
                clock.Advance(12 * 60_000);
            }
            TestContext.Out.WriteLine("60 honest typos spread over 12 hours: " + waits + " honest attempts had to wait, the longest " + maxWait + " ms");
            Assert.AreEqual(0, waits, "five typos an hour from a shared address must not lock honest players");
        }

        /// <summary>The headline requirement: an attacker spraying 1000 accounts from one address is penalised after about ten, and over an hour gets only a handful of hashes.</summary>
        [Test]
        public void Verify_ASprayerOfAThousandAccountsFromOneAddressIsPenalisedAfterAboutTen_AndGetsFewHashesPerHour()
        {
            using (ICharacterDatabase db = LocalFileDatabase.OpenInMemory())
            {
                var svc = new AccountService(db, clock, new AccountPolicy { PasswordIterations = PasswordHasher.MinIterations, RegistrationsPerAddressPerHour = 0, RegistrationsPerNetworkPerHour = 0, RegistrationsPerMinute = 0, HashAttemptsBurst = 0 });
                for (int i = 0; i < 300; i++)
                    Assert.IsTrue(svc.Register("target" + i, "a-long-enough-pass-" + i, "20.1." + (i / 200) + "." + (i % 200 + 1)).Ok);
                clock.Advance(3_600_000);
                int hashed = 0, firstPenaltyAt = -1;
                for (int i = 0; i < 3600; i++) // one attempt a second for an hour, a new account every time
                {
                    AccountResult r = svc.Login("target" + (i % 300), "123456789012", "66.66.66.66");
                    if (r.RetryAfterMs == 0)
                    {
                        hashed++;
                        if (firstPenaltyAt < 0 && svc.Throttle.SprayPenalties > 0)
                            firstPenaltyAt = i;
                    }
                    clock.Advance(1_000);
                }
                TestContext.Out.WriteLine("one address, one new account per second for an hour: " + hashed + " attempts reached the hash, " + svc.Throttle.SprayPenalties + " spray penalties, first penalty at attempt " + firstPenaltyAt);
                Assert.Greater(svc.Throttle.SprayPenalties, 0);
                Assert.LessOrEqual(hashed, 120, "attempts that reach the hash per hour from ONE address");
            }
        }

        // ================================================================== poisoning the address-lock table
        /// <summary>
        /// FINDING: a failed RESUME bumps the same 65,536-slot per-address failure table as a wrong password (<c>throttle.Failed(null, remoteKey)</c>), but costs the attacker and the server no hash: one unknown token is one
        /// indexed read. Every attacker address that fails twenty resumes locks its SLOT, and every honest address that hashes to it (known owners included: the address lock ignores the known-address list) is told to wait.
        /// IPv6 keys are /64, so a single /48 is 65,536 source keys.
        /// </summary>
        [Test]
        public void Verify_FailedResumesFromManyAttackerAddressesDoNotLockHonestAddresses()
        {
            using (ICharacterDatabase db = LocalFileDatabase.OpenInMemory())
            {
                var svc = new AccountService(db, clock, new AccountPolicy { PasswordIterations = PasswordHasher.MinIterations, RegistrationsPerAddressPerHour = 0, RegistrationsPerNetworkPerHour = 0, RegistrationsPerMinute = 0, HashAttemptsBurst = 0 });
                // honest players who logged in from their own addresses before the attack
                var honest = new List<string>();
                for (int i = 0; i < 300; i++)
                {
                    string key = AddressKey.ForConnection("198.51." + (i / 250) + "." + (i % 250 + 1), false).Key;
                    honest.Add(key);
                    svc.Throttle.Succeeded("owner-" + i, key);
                }
                const int attackers = 12_000;
                var sw = Stopwatch.StartNew();
                var token = new byte[16];
                var rng = new Random(99);
                for (int a = 0; a < attackers; a++)
                {
                    string key = V6Key(a);
                    for (int k = 0; k < 20; k++)
                    {
                        rng.NextBytes(token);
                        AccountResult r = svc.Resume((byte[])token.Clone(), key);
                        Assert.IsFalse(r.Ok);
                    }
                }
                sw.Stop();
                int lockedOwners = Enumerable.Range(0, honest.Count).Count(i => svc.Throttle.RetryAfterMs("owner-" + i, honest[i]) > 0);
                var fresh = new Random(5);
                int lockedFresh = 0;
                for (int i = 0; i < 5000; i++)
                {
                    string key = AddressKey.ForConnection("203.0." + fresh.Next(0, 255) + "." + fresh.Next(1, 255), false).Key;
                    if (svc.Throttle.RetryAfterMs(null, key) > 0)
                        lockedFresh++;
                }
                TestContext.Out.WriteLine(attackers + " attacker /64 keys x 20 failed resumes = " + (attackers * 20) + " indexed reads, no hash, " + sw.ElapsedMilliseconds + " ms: honest known owners locked " + lockedOwners + " of 300, fresh honest addresses locked " + lockedFresh + " of 5000 (" + (lockedFresh / 50.0).ToString("0.0", CultureInfo.InvariantCulture) + "%); theory for a 65,536-slot table: " + (100.0 * (1 - Math.Exp(-attackers / 65536.0))).ToString("0.0", CultureInfo.InvariantCulture) + "%");
                Assert.AreEqual(0, lockedOwners, "honest owners are locked by other people's failed resumes");
                Assert.AreEqual(0, lockedFresh, "honest addresses are locked by other people's failed resumes");
            }
        }

        // ================================================================== the "known address" table
        /// <summary>
        /// FINDING: a SUCCESSFUL resume marks (account, address) as "the owner's usual address" for 30 days (<c>throttle.Succeeded</c> in <c>AccountService.Resume</c>) in a 65,536-slot table, at no hash cost. A resume token is bound to a
        /// /48 (IPv6) or /24 prefix, so one token works from every /64 of a /48 (65,536 source keys), and each success flags one slot. After one /48 and one remembered account the table is two thirds full: for roughly 63% of ALL
        /// (account, address) pairs, strangers included, the account-level distributed-guess limit is skipped and the owner lane of the hash budget is open.
        /// </summary>
        [Test]
        public void Verify_ResumesFromManyAddressesOfOneNetworkDoNotMakeStrangersKnownToEveryAccount()
        {
            using (ICharacterDatabase db = LocalFileDatabase.OpenInMemory())
            {
                var svc = new AccountService(db, clock, new AccountPolicy { PasswordIterations = PasswordHasher.MinIterations, RegistrationsPerAddressPerHour = 0, RegistrationsPerNetworkPerHour = 0, RegistrationsPerMinute = 0, HashAttemptsBurst = 0, ResumeAttemptsBurst = 0, TokenRandom = new DeterministicRandom("known-poison") });
                string home = AddressKey.ForConnection("2001:db8:5:0::1", false).Key;
                Assert.IsTrue(svc.Register("mallory", "a-long-enough-pass-1", home).Ok);
                AccountResult first = svc.Login("mallory", "a-long-enough-pass-1", home, false, true);
                Assert.IsNotNull(first.ResumeToken);
                byte[] token = first.ResumeToken;
                var sw = Stopwatch.StartNew();
                int resumed = 0;
                for (int i = 1; i <= 65_536; i++)
                {
                    string key = AddressKey.ForConnection("2001:db8:5:" + i.ToString("x") + "::1", false).Key;
                    clock.Advance(5);
                    AccountResult r = svc.Resume(token, key);
                    if (!r.Ok)
                        break;
                    resumed++;
                    token = r.ResumeToken; // the rotated token, valid from every /64 of the same /48
                }
                sw.Stop();
                var rng = new Random(3);
                int known = 0;
                const int Probes = 4000;
                for (int i = 0; i < Probes; i++)
                {
                    string victim = "victim-" + rng.Next(1_000_000);
                    string stranger = AddressKey.ForConnection("198.51." + rng.Next(0, 256) + "." + rng.Next(1, 255), false).Key;
                    if (svc.Throttle.IsKnownAddress(victim, stranger))
                        known++;
                }
                // what it buys: a distributed guess against ONE account, from 1000 fresh addresses spread over ten seconds
                for (int i = 0; i < 40; i++)
                    svc.Throttle.Failed("victim-one", "50.1.0." + i);
                int allowed = 0;
                for (int i = 0; i < 1000; i++)
                {
                    string stranger = AddressKey.ForConnection("203.0." + rng.Next(0, 256) + "." + rng.Next(1, 255), false).Key;
                    if (svc.Throttle.RetryAfterMs("victim-one", stranger) == 0)
                        allowed++;
                    clock.Advance(10);
                }
                TestContext.Out.WriteLine(resumed + " resumes of ONE remembered account from " + resumed + " /64 keys of one /48 in " + sw.ElapsedMilliseconds + " ms (no password hash): " + known + " of " + Probes + " random (account, stranger address) pairs now count as KNOWN ("
                    + (100.0 * known / Probes).ToString("0.0", CultureInfo.InvariantCulture) + "%); of 1000 fresh addresses guessing at a rate-limited account in ten seconds " + allowed + " were let through (the account-level limit allows one per five seconds)");
                Assert.GreaterOrEqual(resumed, 65_000, "the whole /48 resumed");
                Assert.AreEqual(0, known, "pairs nobody ever logged in from must not be known");
                Assert.LessOrEqual(allowed, 5, "the account-level limit lets one stranger attempt through per interval");
            }
        }

        // ================================================================== honest resume failures count against the address
        /// <summary>
        /// FINDING: the tokens of a whole NAT go stale together (a rotated prefix binding, a restored database, an operator's log-out-everywhere). Every one of those honest refusals is a failure of the ADDRESS
        /// (<c>Failed(null, remoteKey)</c>): after twenty the address is locked and the same players' password logins are told to wait. The resume that was meant to avoid the password hash ends in a lock on the password path.
        /// </summary>
        [Test]
        public void Verify_HonestStaleTokensBehindOneAddressDoNotLockTheirPasswordLogins()
        {
            using (ICharacterDatabase db = LocalFileDatabase.OpenInMemory())
            {
                var policy = new AccountPolicy { PasswordIterations = PasswordHasher.MinIterations, RegistrationsPerAddressPerHour = 0, RegistrationsPerNetworkPerHour = 0, RegistrationsPerMinute = 0, HashAttemptsBurst = 0, ResumeAttemptsBurst = 0, TokenRandom = new DeterministicRandom("stale") };
                var svc = new AccountService(db, clock, policy);
                const int n = 30;
                var tokens = new byte[n][];
                for (int i = 0; i < n; i++)
                {
                    AccountResult reg = svc.Register("kid" + i, "a-long-enough-pass-" + i, "9.9.9." + i);
                    Assert.IsTrue(reg.Ok, reg.Message);
                    AccountResult r = svc.Login("kid" + i, "a-long-enough-pass-" + i, "9.9.9." + i, false, true);
                    Assert.IsNotNull(r.ResumeToken);
                    tokens[i] = r.ResumeToken;
                    clock.Advance(1_000);
                }
                // the operator ends every session of everybody (an incident): every remembered device is stale at once
                for (int i = 0; i < n; i++)
                    Assert.IsTrue(db.BumpSessionGen(db.FindAccountByName("kid" + i).Id, clock.NowMs, "incident").IsOk);
                clock.Advance(60_000);
                int waits = 0;
                for (int i = 0; i < n; i++)
                {
                    clock.Advance(1_000);
                    AccountResult r = svc.Resume(tokens[i], "5.5.5.5", true); // the whole class reconnects from one shared address
                    if (r.Outcome == LoginOutcome.Wait)
                        waits++;
                }
                clock.Advance(1_000);
                AccountResult password = svc.Login("kid3", "a-long-enough-pass-3", "5.5.5.5", true);
                TestContext.Out.WriteLine(n + " stale tokens from one shared address: " + waits + " resumes were answered Wait; the next honest PASSWORD login: " + (password.Ok ? "ok" : password.Message));
                Assert.IsTrue(password.Ok, "the honest password login that follows a mass of stale tokens is refused: " + password.Message);
            }
        }

        // ================================================================== an account under a distributed guess (the existing path)
        [Test]
        public void Verify_ManyAddressesAgainstOneAccountStillGetOneAttemptPerFiveSeconds_AndTheOwnerAtHomeIsUntouched()
        {
            using (ICharacterDatabase db = LocalFileDatabase.OpenInMemory())
            {
                var svc = new AccountService(db, clock, new AccountPolicy { PasswordIterations = PasswordHasher.MinIterations, RegistrationsPerAddressPerHour = 0, RegistrationsPerNetworkPerHour = 0, RegistrationsPerMinute = 0, HashAttemptsBurst = 0 });
                Assert.IsTrue(svc.Register("victim", "a-long-enough-pass-1", "10.0.0.1").Ok);
                Assert.IsTrue(svc.Login("victim", "a-long-enough-pass-1", "10.0.0.1").Ok);
                clock.Advance(60_000);
                int hashed = 0, waited = 0;
                var start = clock.NowMs;
                for (int tick = 0; tick < 12_000; tick++) // 10 minutes at 50 ms: a botnet of 1000 addresses polls as fast as it can
                {
                    string ip = "100." + (tick % 250) + "." + (tick / 250 % 250) + "." + (tick % 7 + 1);
                    AccountResult r = svc.Login("victim", "guess-number-" + tick, ip);
                    if (r.RetryAfterMs > 0)
                        waited++;
                    else
                        hashed++;
                    clock.Advance(50);
                }
                TestContext.Out.WriteLine("10 minutes of 20 guesses a second from rotating addresses: " + hashed + " reached the hash, " + waited + " were told to wait");
                Assert.Less(hashed, 30 + 10 * 60 / 5 + 60, "at most the free failures plus one per interval");
                clock.Advance(100);
                Assert.IsTrue(svc.Login("victim", "a-long-enough-pass-1", "10.0.0.1").Ok, "the owner at his usual address gets in during the attack");
            }
        }

        /// <summary>The honest owner on a NEW device while the account is under a distributed guess: seeded simulation of "a human presses Login once a second" against an attacker that reacts within 20 ms to the end of each wait.</summary>
        [Test]
        public void Verify_TheOwnerOnANewDeviceGetsInWithinTenMinutesOfAnActiveAttack()
        {
            int seed = 1357;
            TestContext.Out.WriteLine("seed " + seed);
            var rng = new Random(seed);
            LoginThrottle t = Make();
            for (int i = 0; i < 30; i++)
                t.Failed("victim", "50.0.0." + i);
            long start = clock.NowMs;
            long firstOwnerSuccess = -1;
            int ownerAttempts = 0;
            long nextOwner = start + 700;
            for (long ms = 0; ms < 600_000; ms += 5)
            {
                // the attacker polls every 20 ms from a rotating address
                if (ms % 20 == 0 && t.RetryAfterMs("victim", "atk-" + (ms / 20 % 1000)) == 0)
                    t.Failed("victim", "atk-" + (ms / 20 % 1000));
                if (clock.NowMs >= nextOwner)
                {
                    ownerAttempts++;
                    if (t.RetryAfterMs("victim", "owner-new-device") == 0 && firstOwnerSuccess < 0)
                        firstOwnerSuccess = clock.NowMs - start;
                    nextOwner = clock.NowMs + 1000 + rng.Next(0, 300);
                }
                clock.Advance(5);
            }
            TestContext.Out.WriteLine("owner attempts: " + ownerAttempts + ", first one let through after " + firstOwnerSuccess + " ms (-1 = never in 10 minutes)");
            Assert.GreaterOrEqual(firstOwnerSuccess, 0, "the owner was never let through in ten minutes of attack");
        }

        // ================================================================== bounded, thread safe, clock, maths
        [Test]
        public void Verify_MemoryIsConstantAndTimePerUpdateIsFlatUnderAMillionInventedNamesAndAddresses()
        {
            LoginThrottle t = Make();
            long before = GC.GetTotalMemory(true);
            var sw = Stopwatch.StartNew();
            for (int i = 0; i < 300_000; i++)
                t.Failed("invented-" + i, "10." + (i % 250) + "." + (i / 250 % 250) + "." + (i % 200));
            sw.Stop();
            long after = GC.GetTotalMemory(true);
            TestContext.Out.WriteLine("300000 failed attempts with invented names and addresses: " + (after - before) + " bytes of growth, " + (sw.Elapsed.TotalMilliseconds * 1000 / 300_000).ToString("0.0", CultureInfo.InvariantCulture) + " us each");
            Assert.Less(after - before, 2_000_000);
        }

        [Test]
        public void Verify_ConcurrentUpdatesNeitherThrowNorDeadlock_AndTheEventMayCallBackIntoTheThrottle()
        {
            LoginThrottle t = new LoginThrottle(null, 16, Seed); // the real monotonic clock
            int reentrant = 0;
            t.SprayPenaltyApplied += a =>
            {
                Interlocked.Increment(ref reentrant);
                t.RetryAfterMs(null, a); // called back into the throttle: must not deadlock
                t.Failed(null, a);
            };
            var errors = new System.Collections.Concurrent.ConcurrentBag<Exception>();
            var sw = Stopwatch.StartNew();
            Parallel.For(0, 8, new ParallelOptions { MaxDegreeOfParallelism = 8 }, th =>
            {
                try
                {
                    var rng = new Random(th);
                    for (int i = 0; i < 100_000; i++)
                    {
                        string acct = "acct-" + rng.Next(200);
                        string addr = "addr-" + rng.Next(50);
                        switch (rng.Next(4))
                        {
                            case 0: t.Failed(acct, addr, rng.Next(2) == 0); break;
                            case 1: t.Succeeded(acct, addr); break;
                            case 2: t.RetryAfterMs(acct, addr); break;
                            default: t.IsKnownAddress(acct, addr); break;
                        }
                    }
                }
                catch (Exception e) { errors.Add(e); }
            });
            sw.Stop();
            TestContext.Out.WriteLine("800000 mixed concurrent operations in " + sw.ElapsedMilliseconds + " ms, " + t.SprayPenalties + " spray penalties, " + reentrant + " re-entrant callbacks");
            CollectionAssert.IsEmpty(errors);
            Assert.AreEqual(t.SprayPenalties, reentrant);
        }

        [Test]
        public void Verify_AClockThatStepsBackDoesNotShortenALockOrBreakTheCounters()
        {
            LoginThrottle t = Make();
            for (int i = 0; i < 11; i++)
                t.Failed("a" + i, "9.9.9.9");
            long lockMs = t.RetryAfterMs(null, "9.9.9.9");
            Assert.Greater(lockMs, 0);
            clock.Advance(-3_600_000); // a clock that stepped back an hour (a throttle on the wall clock would now lock for an hour more)
            long after = t.RetryAfterMs(null, "9.9.9.9");
            TestContext.Out.WriteLine("lock " + lockMs + " ms; after the clock stepped back an hour: " + after + " ms");
            Assert.LessOrEqual(after, lockMs + 3_600_000, "no overflow");
            // the default throttle uses the monotonic clock (the wall clock never reaches it)
            var real = new LoginThrottle(null, 10, Seed);
            real.Failed("x", "1.1.1.1");
            Assert.AreEqual(0, real.RetryAfterMs("x", "1.1.1.1"));
        }

        [Test]
        public void Verify_ThePenaltyMathsNeverOverflowsEvenWithAbsurdSettings()
        {
            LoginThrottle t = Make();
            t.FreeRemoteFailures = 1_000_000;
            t.FreeAccountFailures = 1_000_000;
            t.FreeGlobalAccountFailures = 1_000_000;
            t.SprayBaseLockMs = long.MaxValue / 4; // the policy accepts anything >= 1000
            t.MaxLockMs = long.MaxValue / 2;
            for (int round = 0; round < 25; round++)
            {
                for (int i = 0; i < 12; i++)
                    t.Failed("r" + round + "-" + i, "9.9.9.9");
                long wait = t.RetryAfterMs(null, "9.9.9.9");
                Assert.Greater(wait, 0, "round " + round + ": the lock is never negative or lost to an overflow");
                clock.Advance(Math.Min(wait, 3_600_000) + 1);
            }
        }

        [Test]
        public void Verify_ThePolicyRefusesAnAbsurdSprayLock()
        {
            var policy = new AccountPolicy { SprayBaseLockMs = long.MaxValue / 2 };
            Assert.IsTrue(policy.Validate(false).Any(c => c.Level == CheckLevel.Fail), "a spray lock of " + policy.SprayBaseLockMs + " ms is accepted by the validation");
        }
    }
}
#endif
