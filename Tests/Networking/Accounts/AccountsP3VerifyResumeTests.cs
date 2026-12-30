#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// ADVERSARIAL verification of the resume-token lifecycle at the account-service level (CH24), on LocalFile and PostgreSQL. Every test asserts the property a professional online game needs; a FAILING test is a finding
    /// (named in the report with its file:line). Tests that pass are the evidence that an attack was tried and did not work. Nothing here edits production code.
    /// </summary>
    public abstract class AccountsP3VerifyResumeTestsBase
    {
        protected abstract ICharacterDatabase CreateDb();

        private ResumeKit Kit(Action<AccountPolicy> tweak = null, bool lenient = false) => new ResumeKit(CreateDb(), tweak, lenient);

        /// <summary>The lookup key a token has in the database (the same derivation the service uses: SHA-256("SMDEV1|" + /24 or /48 of the source + "|" + token)).</summary>
        internal static string KeyOf(byte[] token, string ip)
        {
            string binding = AddressKey.CoarseOfKey(AddressKey.ForConnection(ip, false).Key);
            byte[] label = Encoding.ASCII.GetBytes("SMDEV1|" + binding + "|");
            var data = new byte[label.Length + token.Length];
            Buffer.BlockCopy(label, 0, data, 0, label.Length);
            Buffer.BlockCopy(token, 0, data, label.Length, token.Length);
            using (SHA256 sha = SHA256.Create())
                return Hex.Encode(sha.ComputeHash(data));
        }

        private static string Handle(byte[] token, string ip) => KeyOf(token, ip).Substring(0, DeviceRules.HandleChars);

        // ================================================================== (2) RACES
        /// <summary>
        /// Several connections present the SAME token at the same instant (the owner starts the game twice; a thief races the owner). The database must serialise them: afterwards the account has ONE live current token, and at most
        /// one of the tokens the callers were handed is it. (The callers that were handed a dead token are reported by the next test.)
        /// </summary>
        [Test]
        public void Verify_ConcurrentResumesOfOneToken_NeverLeaveTwoLiveTokens()
        {
            const int threads = 6;
            const int rounds = 12;
            int worstSuccesses = 0;
            using (ResumeKit k = Kit(p => p.TokenRandom = null)) // the OS generator: the deterministic test generator is not thread safe
            {
                for (int round = 0; round < rounds; round++)
                {
                    string name = "racer" + round;
                    AccountRecord a = k.Register(name);
                    byte[] t0 = k.Remember(name, "10.0.0.5");
                    k.Clock.Advance(1_000);
                    var results = new AccountResult[threads];
                    var barrier = new Barrier(threads);
                    var pool = new Thread[threads];
                    for (int i = 0; i < threads; i++)
                    {
                        int me = i;
                        byte[] mine = (byte[])t0.Clone();
                        pool[i] = new Thread(() =>
                        {
                            barrier.SignalAndWait();
                            results[me] = k.Svc.Resume(mine, ResumeKit.Key("10.0.0.5"));
                        });
                        pool[i].Start();
                    }
                    foreach (Thread t in pool)
                        t.Join();
                    List<DeviceTokenInfo> rows = k.Db.ListDeviceTokens(a.Id, k.Clock.NowMs);
                    Assert.AreEqual(1, rows.Count, "one device, one live current token");
                    int ok = results.Count(r => r != null && r.Ok);
                    worstSuccesses = Math.Max(worstSuccesses, ok);
                    int liveHandedOut = results.Count(r => r != null && r.Ok && Handle(r.ResumeToken, "10.0.0.5") == rows[0].Id);
                    Assert.LessOrEqual(liveHandedOut, 1, "two callers were handed the one live token");
                    Assert.AreEqual(1, liveHandedOut, "the live token must have been handed to somebody (otherwise the owner is locked out of the device)");
                    Assert.IsTrue(results.All(r => r != null && !r.Replayed), "a concurrent copy inside the grace is not a replay");
                }
            }
            TestContext.Out.WriteLine("most callers that were told 'Ok' for ONE token in one round: " + worstSuccesses + " of " + threads + " (the others hold a token that is already dead)");
        }

        /// <summary>
        /// The same race, looked at from the loser's side. DECISION (lead, F9): the database keeps exactly ONE live token per device (the test above), so when two connections present the same token at the same instant both are told
        /// "logged in" but at most one of them holds the token that works for the NEXT resume; the other one types the password once on its next start (a rare UX cost: the owner starting the game twice in the same instant). Allowing both to
        /// keep a working token would let a thief who races the owner end with a second live token, which is worse. This test pins the chosen policy (at most one caller holds a dead token); it was the failing repro of finding F9.
        /// </summary>
        [Test]
        public void Verify_Characterization_ConcurrentResumes_AtMostOneCallerHoldsADeadToken()
        {
            using (ResumeKit k = Kit(p => p.TokenRandom = null))
            {
                AccountRecord a = k.Register("alice");
                byte[] t0 = k.Remember("alice", "10.0.0.5");
                k.Clock.Advance(1_000);
                var results = new AccountResult[2];
                var barrier = new Barrier(2);
                var pool = new Thread[2];
                for (int i = 0; i < 2; i++)
                {
                    int me = i;
                    byte[] mine = (byte[])t0.Clone();
                    pool[i] = new Thread(() =>
                    {
                        barrier.SignalAndWait();
                        results[me] = k.Svc.Resume(mine, ResumeKit.Key("10.0.0.5"));
                    });
                    pool[i].Start();
                }
                foreach (Thread t in pool)
                    t.Join();
                Assert.IsTrue(results[0].Ok && results[1].Ok, "both are inside the rotation grace of each other");
                List<string> live = k.Db.ListDeviceTokens(a.Id, k.Clock.NowMs).Select(r => r.Id).ToList();
                int dead = results.Count(r => !live.Contains(Handle(r.ResumeToken, "10.0.0.5")));
                Assert.LessOrEqual(dead, 1, "more than one caller was told 'logged in' and handed a token that is already dead (policy: at most one; the loser types the password once)");
                Assert.GreaterOrEqual(results.Length - dead, 1, "the live token must have been handed to somebody");
            }
        }

        // ================================================================== (1) THEFT
        /// <summary>
        /// The owner resumes (A becomes B, the owner holds B). A thief who copied A from the owner's disk presents it INSIDE the grace window: the thief is logged in, gets a token, and the owner's B is dead.
        /// The theft must not be SILENT: the owner's next resume with B has to be recognised as what it is (a token that a grace re-issue replaced) and alarm, otherwise the thief's chain runs for ever.
        /// </summary>
        [Test]
        public void Verify_TheftInsideTheOwnersGraceWindow_IsNotSilent()
        {
            using (ResumeKit k = Kit())
            {
                AccountRecord a = k.Register("alice");
                byte[] A = k.Remember("alice", "10.0.0.5");
                k.Clock.Advance(1_000);
                AccountResult owner = k.Resume(A, "10.0.0.5");
                Assert.IsTrue(owner.Ok);
                byte[] B = owner.ResumeToken;
                k.Clock.Advance(30_000); // inside the 2 minute grace
                AccountResult thief = k.Resume(A, "10.0.0.9"); // same /24: the binding does not tell them apart
                Assert.IsTrue(thief.Ok, "(this is the grace path working as designed)");
                k.Clock.Advance(60_000);
                AccountResult ownerNext = k.Resume(B, "10.0.0.5");
                Assert.IsFalse(ownerNext.Ok, "the owner's token was replaced by the thief's grace use");
                bool alarm = ownerNext.Replayed || k.Db.ReadAudit(1000, null).Any(e => e.Kind == AuditKinds.DeviceReplayed);
                Assert.IsTrue(alarm, "theft inside the grace window leaves no evidence at all: the owner just hears NeedPassword, the thief's chain (" + thief.ResumeToken.Length + " byte token) keeps rotating for the token lifetime");
            }
        }

        /// <summary>
        /// ...and the thief's chain must not outlive the owner's discovery: after the owner's NeedPassword and password login, the thief's token (made inside the grace) must not still open the account for 30 days.
        /// A grace use is a doubt about the device: the sound way is to remember that a token was replaced by a grace re-issue (a tombstone) and treat its later presentation as a replay.
        /// </summary>
        [Test]
        public void Verify_TheftInsideTheOwnersGraceWindow_TheThiefChainDoesNotSurviveTheOwnersNextVisit()
        {
            using (ResumeKit k = Kit())
            {
                k.Register("alice");
                byte[] A = k.Remember("alice", "10.0.0.5");
                k.Clock.Advance(1_000);
                AccountResult owner = k.Resume(A, "10.0.0.5");
                byte[] B = owner.ResumeToken;
                k.Clock.Advance(30_000);
                AccountResult thief = k.Resume(A, "10.0.0.9");
                Assert.IsTrue(thief.Ok);
                k.Clock.Advance(60_000);
                k.Resume(B, "10.0.0.5"); // the owner: NeedPassword
                k.Clock.Advance(5_000);
                k.Remember("alice", "10.0.0.5"); // the owner types the password and is remembered again
                k.Clock.Advance(5_000);
                AccountResult thiefAgain = k.Resume(thief.ResumeToken, "10.0.0.9");
                Assert.IsFalse(thiefAgain.Ok, "the thief is still in, a day later, a month later: nothing ever told anybody");
            }
        }

        /// <summary>The good case of theft: the thief uses the copy FIRST and the owner comes later (after the grace): the owner hears NeedPassword, every token is revoked, the thief's chain is dead and there is audit evidence.</summary>
        [Test]
        public void Verify_ThiefFirstThenOwnerAfterTheGrace_ChainDiesAndEvidenceExists()
        {
            using (ResumeKit k = Kit())
            {
                AccountRecord a = k.Register("alice");
                byte[] A = k.Remember("alice", "10.0.0.5");
                k.Clock.Advance(1_000);
                AccountResult thief = k.Resume((byte[])A.Clone(), "10.0.0.9");
                Assert.IsTrue(thief.Ok);
                k.Clock.Advance(k.Policy.ResumeReplayGraceMs + 5_000);
                AccountResult owner = k.Resume(A, "10.0.0.5");
                Assert.IsFalse(owner.Ok);
                Assert.AreEqual(LoginOutcome.NeedPassword, owner.Outcome);
                Assert.IsTrue(owner.Replayed);
                Assert.IsFalse(k.Resume(thief.ResumeToken, "10.0.0.9").Ok, "the thief's token died");
                Assert.AreEqual(0, k.Db.ListDeviceTokens(a.Id, k.Clock.NowMs).Count);
                Assert.IsTrue(k.Db.ReadAudit(100, null).Any(e => e.Kind == AuditKinds.DeviceReplayed && e.AccountId == a.Id));
            }
        }

        /// <summary>
        /// A lost answer and a late reconnect (the hub restarted between the rotation and the answer; the client is opened again three minutes later) is indistinguishable from a replay: the OWNER's other devices are signed out
        /// too, with a theft alarm. A stale copy of ONE device's token must not sign out the account's OTHER devices (its family is that device).
        /// </summary>
        [Test]
        public void Verify_AStaleCopyOfOneDevicesToken_DoesNotSignOutTheAccountsOtherDevices()
        {
            using (ResumeKit k = Kit())
            {
                AccountRecord a = k.Register("alice");
                byte[] phone = k.Remember("alice", "10.0.0.5");
                byte[] laptop = k.Remember("alice", "10.0.0.5");
                k.Clock.Advance(1_000);
                Assert.IsTrue(k.Resume(phone, "10.0.0.5").Ok); // the answer is lost: the phone still holds the old token
                k.Clock.Advance(k.Policy.ResumeReplayGraceMs + 60_000); // the player opens the game again a few minutes later
                AccountResult phoneAgain = k.Resume(phone, "10.0.0.5");
                Assert.IsFalse(phoneAgain.Ok);
                Assert.IsTrue(phoneAgain.Replayed, "(this is what the design calls theft evidence)");
                Assert.IsTrue(k.Resume(laptop, "10.0.0.5").Ok, "the laptop, which did nothing wrong, is signed out as well: " + k.Db.ListDeviceTokens(a.Id, k.Clock.NowMs).Count + " device(s) left");
            }
        }

        // ================================================================== (3) BINDING
        /// <summary>Under Prefix binding a token issued to a client whose address could not be read ("?") or that arrived through a local relay ("loopback") is bound to the shared bucket of ALL such clients: the binding silently becomes "anywhere". Fail closed: no token.</summary>
        [Test]
        public void Verify_NoTokenIsIssuedUnderPrefixBindingToAnAddressThatCannotBeBound()
        {
            using (ResumeKit k = Kit())
            {
                k.Register("alice");
                foreach (string raw in new[] { "", "garbage", "0.0.0.0", "127.0.0.1" })
                {
                    string key = AddressKey.ForConnection(raw, false).Key;
                    AccountResult r = k.Svc.Login("alice", ResumeKit.Password, key, false, true);
                    Assert.IsTrue(r.Ok);
                    Assert.IsNull(r.ResumeToken, "address '" + raw + "' (key '" + key + "') is one bucket for everybody: a token issued there opens the account from every other address in that bucket");
                    k.Clock.Advance(60_000);
                }
            }
        }

        [Test]
        public void Verify_V4MappedAndPlainV4AreOneBinding_AndEveryOtherV6Prefix_IsAnother()
        {
            using (ResumeKit k = Kit())
            {
                k.Register("alice");
                AccountResult r = k.Svc.Login("alice", ResumeKit.Password, AddressKey.ForConnection("203.0.113.40", false).Key, false, true);
                byte[] t = r.ResumeToken;
                Assert.IsTrue(k.Svc.Resume((byte[])t.Clone(), AddressKey.ForConnection("::ffff:203.0.113.99", false).Key).Ok, "a v4-mapped source of the same /24 is the same network");
                // after that rotation the token is new: take a fresh one for the negative cases
                AccountResult r2 = k.Svc.Login("alice", ResumeKit.Password, AddressKey.ForConnection("2001:db8:1:2::1", false).Key, false, true);
                byte[] t6 = r2.ResumeToken;
                Assert.IsFalse(k.Svc.Resume((byte[])t6.Clone(), AddressKey.ForConnection("2001:db8:2:2::1", false).Key).Ok, "another /48");
                Assert.IsFalse(k.Svc.Resume((byte[])t6.Clone(), AddressKey.ForConnection("203.0.113.40", false).Key).Ok, "the v4 side of a dual-stack host is another network");
                Assert.IsTrue(k.Svc.Resume((byte[])t6.Clone(), AddressKey.ForConnection("2001:db8:1:ffff::9", false).Key).Ok, "the same /48 (another /64 of it)");
            }
        }

        // ================================================================== (5) LOCKOUT / SESSION CREDIT
        /// <summary>A resume that succeeds (the attacker's OWN account, a copied token) must never wipe the ADDRESS's failure count: interleaving cheap successes between guesses must not make the address lock unreachable.</summary>
        [Test]
        public void Verify_AResumeSuccessDoesNotResetTheAddressFailureCount()
        {
            using (ResumeKit k = Kit(p => { p.ResumeAttemptsBurst = 0; }))
            {
                k.Register("mallory");
                byte[] own = k.Remember("mallory", "198.51.100.7");
                string x = ResumeKit.Key("198.51.100.7");
                int failuresBeforeLock = 0;
                bool locked = false;
                for (int i = 0; i < 80 && !locked; i++)
                {
                    k.Clock.Advance(100);
                    AccountResult bad = k.Svc.Resume(Enumerable.Repeat((byte)(i + 1), 16).ToArray(), x);
                    if (bad.Outcome == LoginOutcome.Wait)
                        locked = true;
                    else
                        failuresBeforeLock++;
                    if (i % 5 == 4 && !locked)
                    {
                        AccountResult good = k.Svc.Resume(own, x);
                        if (good.Ok)
                            own = good.ResumeToken;
                    }
                }
                Assert.IsTrue(locked, "the address lock was never reached with a success every five failures");
                Assert.LessOrEqual(failuresBeforeLock, 25, "the lock is at 20 failures; successes in between must not have postponed it");
            }
        }

        /// <summary>A resume with a stolen token marks the thief's address as the owner's usual address for 30 days (LoginThrottle.Succeeded -> known[]): that address is then exempt from the account-level rate and uses the owner's reserved hash lane.</summary>
        [Test]
        public void Verify_AResumeWithAStolenTokenDoesNotMakeTheThiefsAddressAnOwnerAddress()
        {
            using (ResumeKit k = Kit())
            {
                k.Register("alice");
                byte[] A = k.Remember("alice", "10.0.0.5");
                k.Clock.Advance(1_000);
                string thiefAddress = ResumeKit.Key("10.0.0.99");
                Assert.IsFalse(k.Svc.Throttle.IsKnownAddress(NameRules.Key("alice"), thiefAddress));
                Assert.IsTrue(k.Svc.Resume(A, thiefAddress).Ok);
                Assert.IsFalse(k.Svc.Throttle.IsKnownAddress(NameRules.Key("alice"), thiefAddress), "possession of a token proves nothing about the address: it must not unlock the owner's privileges at the password path");
            }
        }

        // ================================================================== (6) REVOCATION AND BACKUPS
        /// <summary>A ban voids tokens and refuses new leases, but a character that is ALREADY leased keeps its lease: the game server renews it (and saves) for as long as the banned player stays connected. (CH39 asks for a 60 s grace then refusal.)</summary>
        [Test]
        public void Verify_ABannedAccountsAlreadyLeasedCharacterIsNotRenewedForever()
        {
            using (ICharacterDatabase db = CreateDb())
            {
                var clock = new ManualClock();
                AccountRecord a = db.CreateAccount("alice", "not-a-real-hash", clock.NowMs).Value;
                CharacterRecord c = db.CreateCharacter(a.Id, "Alicia", null, 0, clock.NowMs).Value;
                long gen = db.RegisterHost("srv", clock.NowMs);
                var host = new HostRef("srv", gen, "city");
                DbResult<LeaseGrant> g = db.AcquireLease(c.Id, a.Id, host, clock.NowMs, 30_000);
                Assert.IsTrue(g.IsOk, g.ToString());
                Assert.IsTrue(db.BanAccount(a.Id, 0, "cheating", clock.NowMs, "operator-eve").IsOk);
                DbStatus last = DbStatus.Ok;
                for (int i = 0; i < 20; i++) // ten minutes of the game server's renew loop
                {
                    clock.Advance(30_000 - 1_000);
                    last = db.RenewLease(g.Value.Token, clock.NowMs, 30_000);
                    if (last != DbStatus.Ok)
                        break;
                }
                Assert.AreNotEqual(DbStatus.Ok, last, "ten minutes after the ban the banned player's character is still leased and renewed: the ban only ends the NEXT login");
            }
        }

        /// <summary>
        /// A DB RESTORE from an older backup brings back everything that was revoked after the backup: tokens (this test), the previous password, bans. This is the same for every revocation (they are rows) but it must be a
        /// documented operator step. The test proves the facts; the report asks for a token epoch in sm_meta (mixed into the lookup key) that a restore procedure bumps.
        /// </summary>
        [Test]
        public void Verify_Characterization_ARestoreFromAnOlderBackupRevivesARevokedToken()
        {
            string folder = Path.Combine(Path.GetTempPath(), "p3lens-restore-" + Guid.NewGuid().ToString("N"));
            string backup = folder + "-backup";
            Directory.CreateDirectory(folder);
            try
            {
                var clock = new ManualClock();
                byte[] token;
                string ip = ResumeKit.Key("10.0.0.5");
                string id;
                var policy = new AccountPolicy { PasswordIterations = PasswordHasher.MinIterations, RegistrationsPerAddressPerHour = 0, RegistrationsPerMinute = 0, HashAttemptsBurst = 0, ResumeAttemptsBurst = 0 };
                using (LocalFileDatabase db = LocalFileDatabase.Open(folder))
                {
                    var svc = new AccountService(db, clock, policy);
                    AccountResult reg = svc.Register("alice", ResumeKit.Password, ip);
                    Assert.IsTrue(reg.Ok, reg.Message);
                    id = reg.Account.Id;
                    AccountResult login = svc.Login("alice", ResumeKit.Password, ip, false, true);
                    token = login.ResumeToken;
                }
                CopyFolder(folder, backup);
                using (LocalFileDatabase db = LocalFileDatabase.Open(folder))
                {
                    var svc = new AccountService(db, clock, policy);
                    clock.Advance(1_000);
                    Assert.IsTrue(svc.ChangePassword(id, ResumeKit.Password, "a-brand-new-password-9", ip).Ok);
                    Assert.IsFalse(svc.Resume((byte[])token.Clone(), ip).Ok, "revoked by the password change");
                }
                Directory.Delete(folder, true);
                CopyFolder(backup, folder); // the restore
                using (LocalFileDatabase db = LocalFileDatabase.Open(folder))
                {
                    var svc = new AccountService(db, clock, policy);
                    clock.Advance(1_000);
                    bool revived = svc.Resume((byte[])token.Clone(), ip).Ok;
                    bool oldPassword = svc.Login("alice", ResumeKit.Password, ip).Ok;
                    TestContext.Out.WriteLine("after restoring the older backup: revoked token works again = " + revived + ", the OLD password works again = " + oldPassword);
                    Assert.IsTrue(revived && oldPassword, "characterization: a restore revives what was revoked (tokens and the previous password)");
                }
            }
            finally
            {
                try { Directory.Delete(folder, true); } catch (Exception) { }
                try { Directory.Delete(backup, true); } catch (Exception) { }
            }
        }

        private static void CopyFolder(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (string f in Directory.GetFiles(from))
                File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true);
            foreach (string d in Directory.GetDirectories(from))
                CopyFolder(d, Path.Combine(to, Path.GetFileName(d)));
        }
    }

    public class AccountsP3VerifyResumeLocalFileTests : AccountsP3VerifyResumeTestsBase
    {
        protected override ICharacterDatabase CreateDb() => LocalFileDatabase.OpenInMemory();
    }

    public class AccountsP3VerifyResumePostgresTests : AccountsP3VerifyResumeTestsBase
    {
        protected override ICharacterDatabase CreateDb()
        {
            string connection = Environment.GetEnvironmentVariable("SM_TEST_POSTGRES");
            if (string.IsNullOrEmpty(connection) || !SqlCharacterDatabase.IsDriverAvailable(SqlDialectKind.PostgreSql))
                Assert.Ignore("Set SM_TEST_POSTGRES to a test database's connection string (and install Npgsql) to run the PostgreSQL tests.");
            var options = new SqlOptions { Dialect = SqlDialectKind.PostgreSql, ConnectionString = connection };
            SqlCharacterDatabase.DropAll(options);
            return new SqlCharacterDatabase(options);
        }
    }
}
#endif
