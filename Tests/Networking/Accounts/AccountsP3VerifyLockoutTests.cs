#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// ADVERSARIAL verification of the lockout surface (CH24): can an attacker keep the OWNER out of an account through failed resumes, through a spray, or through the 1-attempt-per-5-seconds rate of a locked account?
    /// And the oracle surface: can a stranger learn anything from the answers or the timing? A failing test is a finding; the numbers printed by the simulations are MODEL outputs of a seeded simulation, not measurements of a server.
    /// </summary>
    public class AccountsP3VerifyLockoutTests
    {
        private static ResumeKit Kit(Action<AccountPolicy> tweak = null, bool lenient = false) => new ResumeKit(LocalFileDatabase.OpenInMemory(), tweak, lenient);

        private static byte[] Junk(int i) => Enumerable.Range(0, 16).Select(b => (byte)(i * 31 + b * 7 + 1)).ToArray();

        // ================================================================== (5a) failed resumes must not lock the owner out
        /// <summary>
        /// An attacker (or just a broken client in the same household) presents garbage tokens from the owner's address. Each costs the attacker one indexed lookup and no hash. They count as address strikes: after 20 the whole ADDRESS
        /// is locked, and the lock covers the password login too (LoginThrottle.RetryAfterMs checks the address first). A failed resume must never close the password path.
        /// </summary>
        [Test]
        public void Verify_JunkResumesFromTheOwnersAddress_DoNotCloseThePasswordLogin()
        {
            using (ResumeKit k = Kit(p => { p.ResumeAttemptsBurst = 30; p.ResumeAttemptsPerSecond = 2; }))
            {
                k.Register("alice");
                string x = ResumeKit.Key("203.0.113.5");
                for (int i = 0; i < 28; i++)
                {
                    k.Clock.Advance(400);
                    k.Svc.Resume(Junk(i), x);
                }
                AccountResult login = k.Svc.Login("alice", ResumeKit.Password, x);
                Assert.IsTrue(login.Ok, "28 garbage resumes (no hash spent) locked the address for the password login too: '" + login.Message + "' retry " + login.RetryAfterMs + " ms");
            }
        }

        /// <summary>
        /// The same on a SHARED address (the connection guard's IsShared: a household, a campus, a carrier's NAT): one script among many players must not lock them all out. The script: every second, ONE junk resume (the per-address
        /// budget is 2 a second; a junk resume costs the attacker nothing and the server one indexed lookup). A refused attempt during a lock is not counted, so the script's cost is a handful of strikes in the first quarter of an hour and then
        /// one every fifteen minutes. The honest player tries to resume (with his valid token) once a minute for an hour.
        /// </summary>
        [Test]
        public void Verify_OneScriptOnASharedAddress_CannotKeepEveryOtherPlayerThereOutByJunkResumes()
        {
            using (ResumeKit k = Kit(p => { p.ResumeAttemptsBurst = 30; p.ResumeAttemptsPerSecond = 2; }))
            {
                AccountRecord a = k.Register("alice");
                byte[] token = k.Remember("alice", "203.0.113.5");
                string x = ResumeKit.Key("203.0.113.5");
                int refusedMinutes = 0, minutes = 60, strikes = 0, sent = 0;
                for (int second = 0; second < minutes * 60; second++)
                {
                    k.Clock.Advance(1_000);
                    AccountResult junk = k.Svc.Resume(Junk(second), x, true);
                    sent++;
                    if (junk.Outcome == LoginOutcome.NeedPassword)
                        strikes++; // the attempt reached the lookup and counted against the address
                    if (second % 60 == 30)
                    {
                        AccountResult honest = k.Svc.Resume((byte[])token.Clone(), x, true);
                        if (honest.Ok)
                            token = honest.ResumeToken;
                        else
                            refusedMinutes++;
                    }
                }
                TestContext.Out.WriteLine("shared address: the honest player was refused in " + refusedMinutes + " of " + minutes + " attempts (one a minute); the script sent " + sent + " junk resumes, " + strikes + " of them reached the lookup; no password hash was spent");
                Assert.LessOrEqual(refusedMinutes, 5, "the honest player on a shared address was refused " + refusedMinutes + " of " + minutes + " times by a script that cost the server " + strikes + " indexed lookups");
            }
        }

        /// <summary>The attacker is at ANOTHER address: nothing he does with junk tokens, or with a spray of random accounts, touches the owner's resume.</summary>
        [Test]
        public void Verify_AnAttackerAtAnotherAddressCannotBlockTheOwnersResumeOrLogin()
        {
            using (ResumeKit k = Kit(p => { p.ResumeAttemptsBurst = 30; p.ResumeAttemptsPerSecond = 2; }))
            {
                k.Register("alice");
                byte[] token = k.Remember("alice", "203.0.113.5");
                for (int i = 0; i < 200; i++)
                {
                    k.Clock.Advance(100);
                    k.Svc.Resume(Junk(i), ResumeKit.Key("198.51.100." + (1 + i % 200)));
                    k.Svc.Login("victim" + i, "wrong-password-" + i, ResumeKit.Key("198.51.100.250"));
                }
                Assert.IsTrue(k.Svc.Resume(token, ResumeKit.Key("203.0.113.5")).Ok, "the owner's resume is untouched");
                Assert.IsTrue(k.Svc.Login("alice", ResumeKit.Password, ResumeKit.Key("203.0.113.5")).Ok);
            }
        }

        // ================================================================== (3) address forms
        /// <summary>
        /// An IPv6 source that embeds an IPv4 address (NAT64 64:ff9b::/96 as a gateway in front of an IPv6-only server sees clients; 6to4 2002::/16) is one /64 and one /48 for EVERY IPv4 client behind it: the token binding (the /48) and every
        /// per-address table (the /64) then treat the whole IPv4 internet behind that gateway as one household.
        /// </summary>
        [Test]
        public void Verify_AnEmbeddedIPv4SourceIsBoundByTheEmbeddedAddress_NotByTheGatewaysPrefix()
        {
            string a = AddressKey.CoarseOfKey(AddressKey.Parse("64:ff9b::198.51.100.7").Key);
            string b = AddressKey.CoarseOfKey(AddressKey.Parse("64:ff9b::203.0.113.9").Key);
            Assert.AreNotEqual(a, b, "two unrelated IPv4 clients behind a NAT64 gateway share one token binding ('" + a + "') and one address-throttle bucket");
        }

        /// <summary>The documented forms that DO fold: v4-mapped is the IPv4 address (one bucket with the plain form), a zone id and a port are ignored.</summary>
        [Test]
        public void Verify_TheDocumentedAddressForms_FoldToOneKey()
        {
            string k = AddressKey.Parse("203.0.113.40").Key;
            Assert.AreEqual(k, AddressKey.Parse("::ffff:203.0.113.40").Key);
            Assert.AreEqual(k, AddressKey.Parse("203.0.113.40:5555").Key);
            Assert.AreEqual(AddressKey.Parse("2001:db8:1:2::1").Key, AddressKey.Parse("[2001:db8:1:2:ffff::7%eth0]:77").Key);
            Assert.AreEqual(AddressKey.UnknownKey, AddressKey.Parse("1").Key);
            Assert.AreEqual(AddressKey.UnknownKey, AddressKey.Parse("0x7f.1").Key);
            Assert.AreEqual(AddressKey.LoopbackKey, AddressKey.Parse("::ffff:127.0.0.1").Key);
        }

        // ================================================================== (5b) the account is under a distributed guess
        [Test]
        public void Verify_TheOwnerWithATokenGetsInWhileAnAccountIsLockedByADistributedGuess()
        {
            using (ResumeKit k = Kit())
            {
                k.Register("alice");
                byte[] token = k.Remember("alice", "203.0.113.5");
                for (int i = 0; i < 40; i++)
                {
                    k.Clock.Advance(50);
                    k.Svc.Login("alice", "guess-number-" + i, ResumeKit.Key("10." + (i / 250) + "." + (i % 250) + ".9"));
                }
                // the account is now "under a distributed guess": a stranger gets one attempt per 5 s
                AccountResult stranger1 = k.Svc.Login("alice", ResumeKit.Password, ResumeKit.Key("192.0.2.77"));
                AccountResult stranger2 = k.Svc.Login("alice", ResumeKit.Password, ResumeKit.Key("192.0.2.78"));
                TestContext.Out.WriteLine("first stranger: ok=" + stranger1.Ok + " '" + stranger1.Message + "'; second stranger the same instant: ok=" + stranger2.Ok + " '" + stranger2.Message + "' retry " + stranger2.RetryAfterMs);
                Assert.IsFalse(stranger2.Ok, "(the locked-account rate is in force)");
                k.Clock.Advance(100);
                AccountResult resumed = k.Svc.Resume(token, ResumeKit.Key("203.0.113.5"));
                Assert.IsTrue(resumed.Ok, "a valid token must open the account whatever the account-level lock says");
            }
        }

        /// <summary>
        /// A locked account gives strangers ONE attempt per 5 s (a rate instead of a lock). The attempt is a SLOT: whoever asks first after it opens takes it, the owner included. An attacker who knows from the answer exactly when the
        /// slot opens (the wait is in the reply) and polls fast takes every slot, so an owner on a NEW device (no token, no known address) never gets a turn. Seeded simulation of the throttle itself (not of the network): the
        /// attacker's addresses are fresh (four attempts each: under the pair limit), his refused polls cost him nothing, the owner retries when told (the slot's opening plus a 50 ms round trip, +-25 ms) or polls every second.
        /// </summary>
        [Test, Explicit("KNOWN LIMIT F4 (lead decision, stated in the doctor text and alerted by sm_account_rate_limited_total): no throttle can make an exclusive guess slot that anonymous callers contend for safe against a fast poller; the owner is not locked out of a device with a token or a known address, and 720 guesses an hour (the cap) is harmless against PBKDF2 + the breached-password list + the length rule. Run it by hand to print the table.")]
        public void Verify_AFastPollerCannotHoldTheLockedAccountsSlotAgainstTheOwnerOnANewDevice()
        {
            var table = new List<string>();
            double worstShare = 1.0;
            foreach (int attackerPollMs in new[] { 1000, 200, 50, 20, 5 })
            {
                foreach (bool ownerRetriesWhenTold in new[] { true, false })
                {
                    int trials = 8, wonWithin10Min = 0;
                    var firsts = new List<long>();
                    int addressesUsed = 0, slotsTaken = 0;
                    for (int seed = 1; seed <= trials; seed++)
                    {
                        long first = SimulateOwnerFirstAdmission(attackerPollMs, ownerRetriesWhenTold, 10 * 60_000L, seed);
                        addressesUsed = Math.Max(addressesUsed, LastSimAddresses);
                        slotsTaken = Math.Max(slotsTaken, LastSimAdmissions);
                        firsts.Add(first);
                        if (first >= 0)
                            wonWithin10Min++;
                    }
                    firsts.Sort();
                    string line = "attacker polls every " + attackerPollMs + " ms, owner " + (ownerRetriesWhenTold ? "retries when told" : "polls every 1 s") + ": owner admitted within 10 min in " + wonWithin10Min + "/" + trials + " trials (attacker: up to " + slotsTaken + " slots taken with " + addressesUsed + " addresses); first admission (s, -1 = never): " + string.Join(",", firsts.Select(f => f < 0 ? "-1" : (f / 1000.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)));
                    table.Add(line);
                    if (attackerPollMs <= 50)
                        worstShare = Math.Min(worstShare, wonWithin10Min / (double)trials);
                }
            }
            foreach (string l in table)
                TestContext.Out.WriteLine(l);
            Assert.GreaterOrEqual(worstShare, 0.5, "an attacker polling every 50 ms or faster keeps the owner out for 10 minutes in most trials:\n" + string.Join("\n", table));
        }

        private static int LastSimAddresses, LastSimAdmissions;

        /// <summary>Returns the simulated time (ms) at which the owner is first admitted at the throttle, or -1 when he never is within <paramref name="durationMs"/>.</summary>
        private static long SimulateOwnerFirstAdmission(int attackerPollMs, bool ownerRetriesWhenTold, long durationMs, int seed)
        {
            var clock = new ManualClock(2_000_000_000L);
            var throttle = new LoginThrottle(clock, 12, new byte[16]);
            long t0 = clock.NowMs;
            for (int i = 0; i < 40; i++) // the distributed guess that put the account in the locked state
            {
                clock.Advance(20);
                throttle.RetryAfterMs("alice", "botA" + i);
                throttle.Failed("alice", "botA" + i);
            }
            clock.Advance(1_000);
            t0 = clock.NowMs;
            var rng = new Random(seed);
            long nextAttacker = t0 + rng.Next(attackerPollMs);
            long nextOwner = t0 + rng.Next(1000);
            int addr = 0, usesOfAddr = 0, admissions = 0;
            while (true)
            {
                long now = Math.Min(nextAttacker, nextOwner);
                if (now - t0 > durationMs)
                {
                    LastSimAddresses = addr + 1;
                    LastSimAdmissions = admissions;
                    return -1;
                }
                clock.NowMs = now;
                if (nextAttacker <= nextOwner)
                {
                    long wait = throttle.RetryAfterMs("alice", "bot" + addr);
                    if (wait == 0)
                    {
                        admissions++;
                        throttle.Failed("alice", "bot" + addr); // he guessed and was wrong: that is what the slot is for
                        if (++usesOfAddr >= 2) // two guesses per address: well under the five an address may make at one account
                        {
                            addr++;
                            usesOfAddr = 0;
                        }
                    }
                    else if (wait > throttle.LockedAccountAttemptIntervalMs + 200)
                    {
                        addr++; // this address is locked by the pair or address limits: a botnet simply uses the next one
                        usesOfAddr = 0;
                    }
                    nextAttacker = now + attackerPollMs;
                }
                else
                {
                    long wait = throttle.RetryAfterMs("alice", "owner-new-device");
                    if (wait == 0)
                    {
                        LastSimAddresses = addr + 1;
                        LastSimAdmissions = admissions;
                        return now - t0;
                    }
                    nextOwner = ownerRetriesWhenTold ? now + wait + 50 + rng.Next(-25, 26) : now + 1000;
                }
            }
        }

        // ================================================================== (4) ORACLES: account enumeration through the new rates
        /// <summary>The locked-account rate is keyed by the NAME, not by the account: an existing and a non-existing name with the same failure history must answer in exactly the same way (text and wait), or the rate is an enumeration oracle.</summary>
        [Test]
        public void Verify_TheLockedAccountRateIsNotAnEnumerationOracle_ExistingAndUnknownNamesAnswerTheSame()
        {
            string Run(string name)
            {
                using (ResumeKit k = Kit())
                {
                    k.Register("alice");
                    var log = new List<string>();
                    for (int i = 0; i < 45; i++)
                    {
                        k.Clock.Advance(40);
                        AccountResult r = k.Svc.Login(name, "guess-" + i, ResumeKit.Key("10." + (i / 250) + "." + (i % 250) + ".9"));
                        log.Add(r.Ok + "|" + r.Message + "|" + r.RetryAfterMs + "|" + r.Reason);
                    }
                    for (int j = 0; j < 6; j++)
                    {
                        AccountResult r = k.Svc.Login(name, "another-" + j, ResumeKit.Key("192.0.2." + (10 + j)));
                        log.Add("S" + r.Ok + "|" + r.Message + "|" + r.RetryAfterMs + "|" + r.Reason);
                        k.Clock.Advance(1_700);
                    }
                    return string.Join("\n", log);
                }
            }
            Assert.AreEqual(Run("ghost-no-such-player"), Run("alice"), "an existing name and a name that does not exist are answered differently under the same attack");
        }

        // ================================================================== (4) ORACLES: timing
        /// <summary>
        /// Latency of AccountService.Resume by the class of the token, interleaved sample by sample so machine drift hits every class alike. A STRANGER can only ever produce the "unknown" class (a 128-bit token cannot be guessed); the
        /// other classes need a token the caller already holds, so a timing difference tells only a token holder about his own token. Prints median / p99 and the probability that a random sample of the class is slower than a random
        /// "unknown" sample (AUC; 0.5 = indistinguishable). This test records the numbers and asserts only that it ran; the report quotes them with the environment.
        /// </summary>
        [Test]
        public void Verify_Timing_ResumeLatencyByTokenClass_LocalFileInMemory()
        {
            MeasureClasses(LocalFileDatabase.OpenInMemory(), 10_000, "LocalFile (in memory)");
        }

        [Test]
        public void Verify_Timing_ResumeLatencyByTokenClass_PostgreSQL()
        {
            string connection = Environment.GetEnvironmentVariable("SM_TEST_POSTGRES");
            if (string.IsNullOrEmpty(connection) || !SqlCharacterDatabase.IsDriverAvailable(SqlDialectKind.PostgreSql))
                Assert.Ignore("Set SM_TEST_POSTGRES.");
            var options = new SqlOptions { Dialect = SqlDialectKind.PostgreSql, ConnectionString = connection };
            SqlCharacterDatabase.DropAll(options);
            MeasureClasses(new SqlCharacterDatabase(options), 2_000, "PostgreSQL 16 on localhost");
        }

        private static void MeasureClasses(ICharacterDatabase inner, int samples, string environment)
        {
            using (ResumeKit k = new ResumeKit(inner, p => { p.TokenRandom = null; }, true))
            {
                AccountRecord a = k.Register("alice");
                string x = ResumeKit.Key("203.0.113.5");
                string other = ResumeKit.Key("198.51.100.9");
                byte[] wrongPrefixToken = k.Remember("alice", "203.0.113.5");
                byte[] chain = k.Remember("alice", "203.0.113.5");
                string[] classes = { "unknown", "wrong network", "expired", "replayed", "ok (rotates)" };
                var times = classes.ToDictionary(c => c, c => new double[samples]);
                double ticksToUs = 1_000_000.0 / Stopwatch.Frequency;
                // warm up every path
                for (int w = 0; w < 50; w++)
                    k.Svc.Resume(Junk(w), x);
                for (int i = 0; i < samples; i++)
                {
                    long t;
                    // unknown
                    byte[] unknown = new byte[16];
                    new Random(i + 1).NextBytes(unknown);
                    t = Stopwatch.GetTimestamp();
                    k.Svc.Resume(unknown, x);
                    times["unknown"][i] = (Stopwatch.GetTimestamp() - t) * ticksToUs;
                    // wrong network: a real token from another /24
                    t = Stopwatch.GetTimestamp();
                    k.Svc.Resume((byte[])wrongPrefixToken.Clone(), other);
                    times["wrong network"][i] = (Stopwatch.GetTimestamp() - t) * ticksToUs;
                    // expired: a token made with a 1 s life, presented after it ran out (the setup is not timed)
                    byte[] exp = new byte[16];
                    new Random(i + 7_000_001).NextBytes(exp);
                    string expKey = AccountsP3VerifyResumeTestsBase.KeyOf(exp, "203.0.113.5");
                    Assert.IsTrue(k.Db.IssueDeviceToken(a.Id, expKey, k.Clock.NowMs, 1_000, "net4/24").IsOk);
                    k.Clock.Advance(2_000);
                    t = Stopwatch.GetTimestamp();
                    k.Svc.Resume(exp, x);
                    times["expired"][i] = (Stopwatch.GetTimestamp() - t) * ticksToUs;
                    // replayed: rotate, wait out the grace, present the old one (the setup is not timed)
                    byte[] rep = new byte[16];
                    new Random(i + 9_000_001).NextBytes(rep);
                    string repKey = AccountsP3VerifyResumeTestsBase.KeyOf(rep, "203.0.113.5");
                    Assert.IsTrue(k.Db.IssueDeviceToken(a.Id, repKey, k.Clock.NowMs, 3_600_000, "net4/24").IsOk);
                    k.Clock.Advance(100);
                    AccountResult rot = k.Svc.Resume((byte[])rep.Clone(), x);
                    Assert.IsTrue(rot.Ok);
                    k.Clock.Advance(k.Policy.ResumeReplayGraceMs + 1_000);
                    t = Stopwatch.GetTimestamp();
                    AccountResult replay = k.Svc.Resume(rep, x);
                    times["replayed"][i] = (Stopwatch.GetTimestamp() - t) * ticksToUs;
                    Assert.IsTrue(replay.Replayed);
                    // a valid token (rotation); the chain is re-made after every replay because a replay revokes the account's tokens
                    chain = k.Remember("alice", "203.0.113.5");
                    k.Clock.Advance(10);
                    t = Stopwatch.GetTimestamp();
                    AccountResult ok = k.Svc.Resume(chain, x);
                    times["ok (rotates)"][i] = (Stopwatch.GetTimestamp() - t) * ticksToUs;
                    Assert.IsTrue(ok.Ok);
                    wrongPrefixToken = k.Remember("alice", "203.0.113.5");
                }
                TestContext.Out.WriteLine("ENVIRONMENT: " + environment + ", .NET " + Environment.Version + ", " + Environment.ProcessorCount + " logical cores shared with other jobs, " + samples + " samples per class, interleaved; microseconds per Resume call");
                double[] u = times["unknown"];
                foreach (string c in classes)
                {
                    double[] s = (double[])times[c].Clone();
                    Array.Sort(s);
                    double auc = ProbabilitySlower(times[c], u);
                    TestContext.Out.WriteLine(c.PadRight(14) + " median " + s[s.Length / 2].ToString("0.0") + "  p90 " + s[(int)(s.Length * 0.9)].ToString("0.0") + "  p99 " + s[(int)(s.Length * 0.99)].ToString("0.0") + "  mean " + s.Average().ToString("0.0") + "   P(slower than an unknown token) = " + auc.ToString("0.000"));
                }
                Assert.Pass("numbers recorded");
            }
        }

        /// <summary>The probability that a random sample of <paramref name="a"/> is larger than a random sample of <paramref name="b"/> (ties count half): the AUC of the best single-threshold classifier.</summary>
        private static double ProbabilitySlower(double[] a, double[] b)
        {
            double[] sb = (double[])b.Clone();
            Array.Sort(sb);
            double wins = 0;
            foreach (double v in a)
            {
                int lo = 0, hi = sb.Length;
                while (lo < hi) { int m = (lo + hi) / 2; if (sb[m] < v) lo = m + 1; else hi = m; }
                int below = lo;
                int hi2 = sb.Length;
                lo = below;
                while (lo < hi2) { int m = (lo + hi2) / 2; if (sb[m] <= v) lo = m + 1; else hi2 = m; }
                int equalOrBelow = lo;
                wins += below + 0.5 * (equalOrBelow - below);
            }
            return wins / ((double)a.Length * sb.Length);
        }
    }
}
#endif
