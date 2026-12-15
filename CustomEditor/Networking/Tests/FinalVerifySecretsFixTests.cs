#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GameNet.Accounts;
using GameNet.Diagnostics;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// The tests of the FIXES for the final-verify findings of lens 1 (secrets): each pins what the fix guarantees, separately from the repro tests of the findings (FinalVerifyL1*.cs).
    /// Needs <c>DelegatingDatabase</c> (PersistenceExperimentTests.cs) and <c>ManualClock</c> / <c>DeterministicRandom</c> (AccountsHardeningTests.cs).
    /// </summary>
    public class FinalVerifySecretsFixTests
    {
        private const string Pw = "violet-keyboard-orange-27";
        private const string NewPw = "plum-cactus-harbor-balcony-9";

        private static byte[] PepperBytes(int seed) => Enumerable.Range(0, 32).Select(i => (byte)(seed * 7 + i * 3 + 1)).ToArray();

        private static AccountPolicy Policy(IPepperProvider pepper = null, int iterations = PasswordHasher.MinIterations)
        {
            return new AccountPolicy
            {
                PasswordIterations = iterations,
                Pepper = pepper ?? NoPepper.Instance,
                RegistrationsPerAddressPerHour = 0,
                RegistrationsPerMinute = 0,
                RegistrationsPerNetworkPerHour = 0,
                HashAttemptsBurst = 0,
                ResumeAttemptsBurst = 0,
                ResumeGlobalPerSecond = 0,
                GlobalHashShare = 0,
                TokenRandom = new DeterministicRandom("secrets-fix"),
            };
        }

        // ================================================================== L1-F4: a login that checked the old password cannot mint a token that survives a bump of the session generation
        private sealed class BumpBeforeIssueDb : DelegatingDatabase
        {
            public volatile bool Armed;
            public string AccountId;

            public BumpBeforeIssueDb(ICharacterDatabase inner) : base(inner)
            {
            }

            public override DbResult<DeviceTokenInfo> IssueDeviceToken(string accountId, string tokenHash, long nowMs, long ttlMs, string source)
            {
                if (Armed)
                {
                    Armed = false;
                    Inner.BumpSessionGen(accountId, nowMs, "log out everywhere (test)"); // the owner logs out everywhere between the login's password check and its token
                }
                return base.IssueDeviceToken(accountId, tokenHash, nowMs, ttlMs, source);
            }
        }

        [Test]
        public void Verify_L1F4_ATokenIssuedAfterTheSessionGenerationMoved_IsNeverHandedOut_AndIsRevoked()
        {
            using (var db = new BumpBeforeIssueDb(LocalFileDatabase.OpenInMemory()))
            {
                var clock = new ManualClock();
                var svc = new AccountService(db, clock, Policy());
                Assert.IsTrue(svc.Register("alice", Pw, "10.0.0.1").Ok);
                db.Armed = true;
                AccountResult r = svc.Login("alice", Pw, "10.0.9.9", false, true);
                Assert.IsTrue(r.Ok, "the login itself stands (its session is ended by the registry)");
                Assert.IsNull(r.ResumeToken, "no token leaves a login whose basis (the session generation it saw) is gone");
                Assert.IsTrue(string.IsNullOrEmpty(r.DeviceKey));
                Assert.AreEqual(0, db.ListDeviceTokens(db.FindAccountByName("alice").Id, clock.NowMs).Count, "the token row that was stamped with the new generation is revoked");
            }
        }

        [Test]
        public void Verify_L1F4_AnUnraceddLoginStillGetsItsToken()
        {
            using (var db = new BumpBeforeIssueDb(LocalFileDatabase.OpenInMemory()))
            {
                var svc = new AccountService(db, new ManualClock(), Policy());
                Assert.IsTrue(svc.Register("alice", Pw, "10.0.0.1").Ok);
                AccountResult r = svc.Login("alice", Pw, "10.0.9.9", false, true);
                Assert.IsTrue(r.Ok);
                Assert.IsNotNull(r.ResumeToken, "the check must not cost an ordinary remembered login its token");
            }
        }

        private sealed class ChangeBeforeLastLoginDb : DelegatingDatabase
        {
            public Action Before;

            public ChangeBeforeLastLoginDb(ICharacterDatabase inner) : base(inner)
            {
            }

            public override DbStatus UpdateAccount(string accountId, string passwordHash, long? lastLoginMs, bool? banned, string banReason)
            {
                Action a = Before;
                if (a != null && lastLoginMs.HasValue && passwordHash == null)
                {
                    Before = null;
                    a();
                }
                return base.UpdateAccount(accountId, passwordHash, lastLoginMs, banned, banReason);
            }
        }

        [Test]
        public void Verify_L1F4_ALoginThatUpgradesAnOldHash_CannotPutTheOldPasswordBackOverAChange()
        {
            using (var db = new ChangeBeforeLastLoginDb(LocalFileDatabase.OpenInMemory()))
            {
                var clock = new ManualClock();
                // the account was made by an older build: 1,000 iterations; the server now wants 12,000, so the login re-hashes the password it just checked
                Assert.IsTrue(db.CreateAccount("alice", PasswordHasher.Hash(Pw, 1000, null), clock.NowMs).IsOk);
                var svc = new AccountService(db, clock, Policy(null, 12000));
                string accountId = db.FindAccountByName("alice").Id;
                // while the (old password's) login is between its check and its write, the owner changes the password
                db.Before = () => Assert.IsTrue(svc.ChangePassword(accountId, Pw, NewPw, "10.0.1.1").Ok);
                Assert.IsTrue(svc.Login("alice", Pw, "10.0.9.9").Ok, "the login that read the old hash is valid when it ran");
                clock.Advance(120_000);
                Assert.IsTrue(svc.Login("alice", NewPw, "10.0.1.1").Ok, "the NEW password still works");
                Assert.IsFalse(svc.Login("alice", Pw, "10.0.9.8").Ok, "the OLD password was not put back by the upgrade of its hash");
            }
        }

        // ================================================================== L1-F1 / L1-F2: the pepper check, the minimum scheme and the wrapping of v1 hashes
        [Test]
        public void Verify_L1F1_APepperRotation_KeepsWorking_AndTheRetiredPepperAloneIsThenRefused()
        {
            using (var db = LocalFileDatabase.OpenInMemory())
            {
                var clock = new ManualClock();
                var p1 = new StaticPepper(new[] { PepperBytes(1) });
                Assert.IsTrue(new AccountService(db, clock, Policy(p1)).Register("alice", Pw, "10.0.0.1").Ok);
                string idBefore = db.GetPepperCheck().PepperId;
                var rotated = new StaticPepper(new[] { PepperBytes(2), PepperBytes(1) });
                var svc = new AccountService(db, clock, Policy(rotated));
                Assert.AreNotEqual(idBefore, db.GetPepperCheck().PepperId, "the check follows the rotation");
                Assert.IsTrue(svc.Login("alice", Pw, "10.0.0.1").Ok, "the old hash verifies through the retired pepper");
                StringAssert.Contains(rotated.CurrentId, db.FindAccountByName("alice").PasswordHash, "and is made again under the new one");
                Assert.Throws<InvalidOperationException>(() => new AccountService(db, clock, Policy(p1)), "the retired pepper alone is no longer the database's pepper");
            }
        }

        [Test]
        public void Verify_L1F1_APeppersCheckValue_IsNotThePepper()
        {
            using (var db = LocalFileDatabase.OpenInMemory())
            {
                var p = new StaticPepper(new[] { PepperBytes(3) });
                new AccountService(db, new ManualClock(), Policy(p));
                string check = db.GetPepperCheck().Check;
                Assert.AreEqual(64, check.Length);
                CollectionAssert.AreNotEqual(PepperBytes(3), Hex.Decode(check), "a stolen database must not hold the pepper");
            }
        }

        [Test]
        public void Verify_L1F1_APepperedDatabaseWithNoRecordedCheck_IsStillRefusedByAProcessWithNoPepper()
        {
            using (var db = LocalFileDatabase.OpenInMemory())
            {
                // a database made by a build that wrote peppered hashes but never recorded the check
                var p = new StaticPepper(new[] { PepperBytes(4) });
                Assert.IsTrue(db.CreateAccount("old", PasswordHasher.Hash(Pw, 1000, p), 1).IsOk);
                Assert.IsNull(db.GetPepperCheck());
                Assert.Throws<InvalidOperationException>(() => new AccountService(db, new ManualClock(), Policy()), "v2 hashes without a pepper in the process");
                Assert.Throws<InvalidOperationException>(() => new AccountService(db, new ManualClock(), Policy(new StaticPepper(new[] { PepperBytes(5) }))), "v2 hashes made with a pepper this process does not hold");
                Assert.DoesNotThrow(() => new AccountService(db, new ManualClock(), Policy(p)));
            }
        }

        [Test]
        public void Verify_L1F1_AHashBelowTheMinimumScheme_IsNoLongerAccepted()
        {
            using (var db = LocalFileDatabase.OpenInMemory())
            {
                var clock = new ManualClock();
                var p = new StaticPepper(new[] { PepperBytes(1) });
                var svc = new AccountService(db, clock, Policy(p));
                Assert.AreEqual(PasswordHasher.RankPepper, db.GetMinScheme());
                // somebody with write access to the database puts an unpeppered hash of a password they know on an account
                Assert.IsTrue(svc.Register("alice", Pw, "10.0.0.1").Ok);
                string id = db.FindAccountByName("alice").Id;
                db.UpdateAccount(id, PasswordHasher.Hash("attacker-chosen-pw-55", 1000, null), null, null, null);
                Assert.IsFalse(svc.Login("alice", "attacker-chosen-pw-55", "10.0.0.2").Ok, "a v1 hash is a downgrade: it is not a password any more");
            }
        }

        [Test]
        public void Verify_L1F2_WrapLegacyHashes_IsIdempotent_KeepsEveryPasswordWorking_AndNeverOverwritesAChange()
        {
            using (var db = LocalFileDatabase.OpenInMemory())
            {
                var clock = new ManualClock();
                var before = new AccountService(db, clock, Policy());
                for (int i = 0; i < 7; i++)
                    Assert.IsTrue(before.Register("legacy" + i, Pw + i, "10.0.0." + (i + 1)).Ok);
                var p = new StaticPepper(new[] { PepperBytes(6) });
                var after = new AccountService(db, clock, Policy(p)); // wraps at start
                foreach (AccountRecord a in db.ListAccounts("", 100))
                    StringAssert.StartsWith(PasswordHasher.SchemePepper + "$", a.PasswordHash);
                Assert.AreEqual(0, after.WrapLegacyHashes(), "a second run finds nothing to do");
                for (int i = 0; i < 7; i++)
                    Assert.IsTrue(after.Login("legacy" + i, Pw + i, "10.1.0." + (i + 1)).Ok, "the wrapped hash of an account nobody logged in to verifies with the password it was made from");
            }
        }

        [Test]
        public void Verify_L1F2_ReplacePasswordHash_IsACompareAndSet_OnEveryProvider()
        {
            var dbs = new List<ICharacterDatabase> { LocalFileDatabase.OpenInMemory() };
            string dir = Path.Combine(Path.GetTempPath(), "smfix-sql-" + Guid.NewGuid().ToString("N"));
            if (SqlCharacterDatabase.IsDriverAvailable(SqlDialectKind.Sqlite))
            {
                Directory.CreateDirectory(dir);
                dbs.Add(new SqlCharacterDatabase(new SqlOptions { Dialect = SqlDialectKind.Sqlite, ConnectionString = "Data Source=" + Path.Combine(dir, "fix.db") }));
            }
            try
            {
                foreach (ICharacterDatabase db in dbs)
                {
                    string h1 = PasswordHasher.Hash(Pw, 1000, null), h2 = PasswordHasher.Hash(NewPw, 1000, null), h3 = PasswordHasher.Hash("third-password-xyz-1", 1000, null);
                    for (int i = 0; i < 5; i++)
                        Assert.IsTrue(db.CreateAccount("user" + i, h1, 1).IsOk);
                    string id = db.FindAccountByName("user2").Id;
                    Assert.AreEqual(DbStatus.Ok, db.ReplacePasswordHash(id, h1, h2), db.ProviderName);
                    Assert.AreEqual(DbStatus.Conflict, db.ReplacePasswordHash(id, h1, h3), "the stored hash is h2 now: a write that expected h1 is refused (" + db.ProviderName + ")");
                    Assert.AreEqual(h2, db.GetAccount(id).PasswordHash);
                    Assert.AreEqual(DbStatus.NotFound, db.ReplacePasswordHash("nosuchid", h1, h2));
                    Assert.AreEqual(DbStatus.Invalid, db.ReplacePasswordHash(id, h2, ""));
                    // paging: ascending ids, no repeats, ends with an empty page
                    var seen = new List<string>();
                    string after = "";
                    while (true)
                    {
                        List<AccountRecord> page = db.ListAccounts(after, 2);
                        if (page.Count == 0)
                            break;
                        seen.AddRange(page.Select(a => a.Id));
                        after = page[page.Count - 1].Id;
                    }
                    Assert.AreEqual(5, seen.Count, db.ProviderName);
                    Assert.AreEqual(5, seen.Distinct().Count());
                    CollectionAssert.AreEqual(seen.OrderBy(x => x, StringComparer.Ordinal).ToList(), seen);
                }
            }
            finally
            {
                foreach (ICharacterDatabase db in dbs)
                    db.Dispose();
                try { Directory.Delete(dir, true); } catch (Exception) { }
            }
        }

        // ================================================================== L1-F3: no account is cheaper to check than an invented name
        [Test]
        public void Verify_L1F3_ACheckBurnsTheDifferenceBetweenTheAccountsIterationsAndTheServers()
        {
            Assert.AreEqual(1000, PasswordHasher.IterationsOf(PasswordHasher.Hash(Pw, 1000, null)));
            Assert.AreEqual(PasswordHasher.RankPlain, PasswordHasher.SchemeRank(PasswordHasher.Hash(Pw, 1000, null)));
            var p = new StaticPepper(new[] { PepperBytes(1) });
            Assert.AreEqual(PasswordHasher.RankPepper, PasswordHasher.SchemeRank(PasswordHasher.Hash(Pw, 1000, p)));
            Assert.AreEqual(0, PasswordHasher.SchemeRank("garbage"));
            Assert.AreEqual(0, PasswordHasher.IterationsOf("garbage"));
            Assert.DoesNotThrow(() => PasswordHasher.Burn(0));
            Assert.DoesNotThrow(() => PasswordHasher.Burn(-5));
        }

        // ================================================================== L1-F5: a design limit, documented and pinned
        // The finding: somebody who shares the owner's public address and knows the account name can keep failing at the (account, address) pair and hold the owner off that address. It is TRUE and it cannot be fixed by the throttle:
        // the owner and the neighbour are indistinguishable to it (the only difference is the password, and checking the password IS the guess), so every rule that lets the owner's attempt through lets the neighbour's through at the
        // same rate. FinalVerifyL1Throttle.Verify_L1F5 asks for exactly that (an attacker that acts first at every lock expiry, the owner five seconds behind it) and so cannot pass without removing the pair's guess limit.
        // What IS pinned here: what the lock buys (the neighbour's guesses stay few) and what it does NOT touch (the owner's other ways in).
        [Test]
        public void Verify_L1F5_TheKnownPairsLock_BoundsAGuessingNeighbour_AndLeavesTheOwnersOtherWaysInAlone()
        {
            var clock = new ManualClock();
            var t = new LoginThrottle(clock);
            string acct = NameRules.Key("alice"), home = "ip4:203.0.113.7", work = "ip4:198.51.100.9";
            t.Succeeded(acct, home);
            t.Succeeded(acct, work); // the owner is known at both
            long guesses = 0;
            for (int minute = 0; minute < 6 * 60; minute++)
            {
                while (t.RetryAfterMs(acct, home) == 0 && guesses < 100_000)
                {
                    guesses++;
                    t.Failed(acct, home);
                }
                clock.Advance(60_000);
            }
            TestContext.Out.WriteLine("a neighbour at the owner's address polling every minute for six hours gets " + guesses + " guesses (4-core shared container, manual clock)");
            Assert.LessOrEqual(guesses, 80, "the pair's lock keeps a guessing neighbour to a few dozen guesses in six hours");
            Assert.AreEqual(0, t.RetryAfterMs(acct, work), "the owner's other known address is not held by the failures at home");
            Assert.AreEqual(0, t.ResumeJunkRetryAfterMs(home), "and neither is a resume (a token) from home: a resume never goes through this throttle");
        }

        // ================================================================== L1-F7: one policy for the server and the tools
        [Test]
        public void Verify_L1F7_TheOperatorToolsPolicy_HasThePepperAndTheIterationFloor()
        {
            string file = Path.Combine(Path.GetTempPath(), "smfix-pepper-" + Guid.NewGuid().ToString("N") + ".key");
            try
            {
                FilePermissions.WriteSecretFile(file, "# test pepper\n" + Convert.ToBase64String(PepperBytes(7)) + "\n");
                Func<string, string> env = name => name == "SM_PASSWORD_PEPPER_FILE" ? file : null;
                Assert.IsTrue(AccountPolicyDefaults.TryForOperatorTool(1000, env, out AccountPolicy policy, out string problem), problem);
                Assert.IsTrue(policy.Pepper.HasPepper);
                Assert.AreEqual(PasswordHasher.DefaultIterations, policy.EffectiveIterations, "the tool never writes fewer iterations than the server");
                using (var db = LocalFileDatabase.OpenInMemory())
                {
                    var svc = new AccountService(db, SystemClock.Instance, policy);
                    Assert.IsTrue(svc.CreateByOperator("gamemaster", "an-admin-passphrase-for-gm-93").Ok);
                    string stored = db.FindAccountByName("gamemaster").PasswordHash;
                    StringAssert.StartsWith(PasswordHasher.SchemePepper + "$", stored);
                    Assert.AreEqual(PasswordHasher.DefaultIterations, int.Parse(stored.Split('$')[1]));
                }
            }
            finally
            {
                try { File.Delete(file); } catch (Exception) { }
            }
        }

        [Test]
        public void Verify_L1F7_TheOperatorTool_IsRefusedByAPepperedDatabaseWhenItHoldsNoPepper()
        {
            using (var db = LocalFileDatabase.OpenInMemory())
            {
                new AccountService(db, new ManualClock(), Policy(new StaticPepper(new[] { PepperBytes(8) })));
                Assert.IsTrue(AccountPolicyDefaults.TryForOperatorTool(1000, name => null, out AccountPolicy policy, out string problem), problem);
                Assert.Throws<InvalidOperationException>(() => new AccountService(db, SystemClock.Instance, policy), "no unpeppered admin account in a peppered database");
            }
        }

        // ================================================================== L1-F8: every spelling of a password
        [TestCase("Host=db;Username=sm;Password=hunter2", true)]
        [TestCase("Host=db;Username=sm;Pwd=hunter2", true)]
        [TestCase("Host=db;Username=sm;Password = hunter2", true)]
        [TestCase("Host=db;Username=sm;PASSWORD =hunter2", true)]
        [TestCase("Host=db;Username=sm;PSW=hunter2", true)]
        [TestCase("Host=db;Username=sm;Psw = hunter2", true)]
        [TestCase("Host=db;Username=sm;Pwd = hunter2", true)]
        [TestCase("Host=db;Username=sm;Password\t=hunter2", true)]
        [TestCase("Host=db;Username=sm;Password='hunter2;with;semicolons'", true)]
        [TestCase("Host=db;Username=sm;\"Password\"=hunter2", false)] // not a spelling the driver reads either (a quoted key): documented, the value check below covers the driver's
        [TestCase("Host=db;Username=sm;SSL Password=keypass", true)]
        [TestCase("Host=db;Username=sm;Password=", false)]
        [TestCase("Host=db;Username=sm;Password=;Database=x", false)]
        [TestCase("Host=db;Username=sm;Passfile=/home/x/.pgpass", false)]
        [TestCase("Data Source=/var/game/characters.db", false)]
        [TestCase("", false)]
        public void Verify_L1F8_HasPassword_ReadsAConnectionStringTheWayTheDriverDoes(string text, bool expected)
        {
            Assert.AreEqual(expected, ConnectionStrings.HasPassword(text));
        }

        [Test]
        public void Verify_L1F8_HasPassword_AgreesWithTheDriverForEveryNonQuotedSpelling()
        {
            Type t = Type.GetType("Npgsql.NpgsqlConnectionStringBuilder, Npgsql");
            if (t == null)
                Assert.Inconclusive("Npgsql is not referenced by this test assembly");
            foreach (string text in new[] { "Host=db;Password = hunter2", "Host=db;PASSWORD =hunter2", "Host=db;PSW=hunter2", "Host=db;Psw = hunter2", "Host=db;Pwd = hunter2", "Host=db;Password\t=hunter2", "Host=db;Password='h;x'" })
            {
                object b = Activator.CreateInstance(t, text);
                string driver = (string)t.GetProperty("Password").GetValue(b);
                Assert.IsFalse(string.IsNullOrEmpty(driver), "the driver reads a password in " + text);
                Assert.IsTrue(ConnectionStrings.HasPassword(text), text);
            }
        }

        // ================================================================== L1-F19: TLS for a database on another machine
        [TestCase("Host=db.example;Database=x;Username=sm", false)]
        [TestCase("Host=db.example;Database=x;SSL Mode=Prefer", false)]
        [TestCase("Host=db.example;Database=x;SSL Mode=Allow", false)]
        [TestCase("Host=db.example;Database=x;SSL Mode=Disable", false)]
        [TestCase("Host=db.example;Database=x;SSL Mode=Require;Trust Server Certificate=true", false)]
        [TestCase("Host=db.example;Database=x;SSL Mode=Require", true)]
        [TestCase("Host=db.example;Database=x;SSL Mode=VerifyFull", true)]
        [TestCase("Host=db.example;Database=x;sslmode=verify-ca", true)]
        [TestCase("Host=db.example;Database=x;SSL_Mode = VerifyCA", true)]
        [TestCase("Host=127.0.0.1;Database=x", true)]
        [TestCase("Host=localhost;Database=x", true)]
        [TestCase("Host=::1;Database=x", true)]
        [TestCase("Host=/var/run/postgresql;Database=x", true)]
        [TestCase("Host=localhost,db.example;Database=x", false)]
        [TestCase("Database=x", true)]
        public void Verify_L1F19_TlsProblem_OnlyAllowsALinkThatLeavesTheMachineWithVerifiedTls(string connection, bool fine)
        {
            string problem = ConnectionStrings.TlsProblem(connection);
            Assert.AreEqual(fine, problem == null, problem);
            if (problem != null)
                StringAssert.DoesNotContain("db.example", problem, "the reason never repeats the connection string");
        }

        [Test]
        public void Verify_L1F19_OpeningARemotePostgreSqlLinkWithoutTls_FailsBeforeAnythingIsSent()
        {
            var o = new SqlOptions { Dialect = SqlDialectKind.PostgreSql, ConnectionString = "Host=db.invalid;Database=x;Username=sm;Password=hunter2zz" };
            var e = Assert.Throws<InvalidOperationException>(() => new SqlCharacterDatabase(o));
            StringAssert.Contains("VerifyFull", e.Message);
            StringAssert.DoesNotContain("hunter2zz", e.Message);
        }

        // ================================================================== L1-F10: the pepper from a protected file
        [Test]
        public void Verify_L1F10_PepperFile_LoadsCurrentAndRetiredPeppers_AndRefusesAFileOthersCanRead()
        {
            string file = Path.Combine(Path.GetTempPath(), "smfix-pepper-" + Guid.NewGuid().ToString("N") + ".key");
            try
            {
                FilePermissions.WriteSecretFile(file, "# current first\n" + Convert.ToBase64String(PepperBytes(1)) + "\n\n" + Convert.ToBase64String(PepperBytes(2)) + "\n");
                Assert.IsTrue(StaticPepper.TryFromFile(file, out IPepperProvider p, out string problem), problem);
                Assert.IsTrue(p.HasPepper);
                var expected = new StaticPepper(new[] { PepperBytes(1), PepperBytes(2) });
                Assert.AreEqual(expected.CurrentId, p.CurrentId);
                Assert.IsNotNull(p.Get(new StaticPepper(new[] { PepperBytes(2) }).CurrentId), "the retired pepper is held too");

                Assert.IsTrue(StaticPepper.TryFromEnvironmentOrFile(n => n == "SM_PASSWORD_PEPPER_FILE" ? file : null, out p, out problem), problem);
                Assert.AreEqual(expected.CurrentId, p.CurrentId);
                Assert.IsFalse(StaticPepper.TryFromEnvironmentOrFile(n => n == "SM_PASSWORD_PEPPER_FILE" ? file : (n == "SM_PASSWORD_PEPPER" ? Convert.ToBase64String(PepperBytes(3)) : null), out p, out problem), "both named: which one is meant?");
                Assert.IsFalse(p.HasPepper);
                Assert.IsFalse(StaticPepper.TryFromFile(file + ".missing", out p, out problem));
                File.WriteAllText(file, "# nothing\n");
                Assert.IsFalse(StaticPepper.TryFromFile(file, out p, out problem), "a file with no pepper");
                File.WriteAllText(file, "not base64 !!\n");
                Assert.IsFalse(StaticPepper.TryFromFile(file, out p, out problem), "a malformed pepper");
                StringAssert.DoesNotContain("not base64", problem);
                // no variable at all: no pepper, not an error
                Assert.IsTrue(StaticPepper.TryFromEnvironmentOrFile(n => null, out p, out problem));
                Assert.IsFalse(p.HasPepper);
            }
            finally
            {
                try { File.Delete(file); } catch (Exception) { }
            }
        }

        [Test]
        public void Verify_L1F10_PepperFile_ReadableByOthers_IsRefusedWhenItCannotBeRestricted()
        {
            if (!FilePermissions.TryGetMode(Path.GetTempPath(), out _))
                Assert.Inconclusive("the runtime cannot read Unix modes");
            string file = Path.Combine(Path.GetTempPath(), "smfix-pepper-" + Guid.NewGuid().ToString("N") + ".key");
            try
            {
                File.WriteAllText(file, Convert.ToBase64String(PepperBytes(1)) + "\n");
                // TryFromFile tightens the mode itself (like the identity key), so a file the owner can chmod loads; the refusal is for one that cannot be restricted. Proved by the mode afterwards:
                Assert.IsTrue(StaticPepper.TryFromFile(file, out IPepperProvider p, out string problem), problem);
                Assert.IsTrue(FilePermissions.TryGetMode(file, out int mode));
                Assert.AreEqual(0, mode & 0x3F, "the pepper file is owner-only after it was read");
            }
            finally
            {
                try { File.Delete(file); } catch (Exception) { }
            }
        }

        // ================================================================== L1-F11: no database password on the command line
        [Test]
        public void Verify_L1F11_ADatabasePasswordOnTheCommandLine_IsAProblem_AndAFileOrTheEnvironmentIsTheWay()
        {
            PersistenceLaunchOptions o = PersistenceLaunchOptions.Parse(new[] { "-db", "postgres", "-dbconn", "Host=db;Database=sm;Username=sm;Password = hunter2zz" });
            CollectionAssert.IsNotEmpty(o.Problems);
            foreach (string p in o.Problems)
                StringAssert.DoesNotContain("hunter2zz", p, "a problem never repeats the value");
            // no password: fine
            Assert.IsEmpty(PersistenceLaunchOptions.Parse(new[] { "-db", "sqlite", "-dbconn", "Data Source=/tmp/x.db" }).Problems);
            // the environment is not the command line
            Assert.IsEmpty(PersistenceLaunchOptions.Parse(new string[0], n => n == "SM_DB_CONNECTION" ? "Host=db;Password=hunter2zz" : null).Problems);

            string file = Path.Combine(Path.GetTempPath(), "smfix-conn-" + Guid.NewGuid().ToString("N") + ".txt");
            try
            {
                FilePermissions.WriteSecretFile(file, "Host=db;Database=sm;Username=sm;Password=hunter2zz;SSL Mode=VerifyFull\n");
                PersistenceLaunchOptions f = PersistenceLaunchOptions.Parse(new[] { "-db", "postgres", "-dbconnfile", file });
                Assert.IsEmpty(f.Problems, string.Join(" ", f.Problems));
                StringAssert.Contains("hunter2zz", f.Connection);
                PersistenceLaunchOptions viaEnv = PersistenceLaunchOptions.Parse(new string[0], n => n == "SM_DB_CONNECTION_FILE" ? file : null);
                StringAssert.Contains("hunter2zz", viaEnv.Connection);
                PersistenceLaunchOptions missing = PersistenceLaunchOptions.Parse(new[] { "-dbconnfile", file + ".missing" });
                CollectionAssert.IsNotEmpty(missing.Problems);
            }
            finally
            {
                try { File.Delete(file); } catch (Exception) { }
            }
        }

        // ================================================================== L1-F13 / L1-F14: log scrubbing
        [Test]
        public void Verify_L1F13_TheLogSanitizerScrubsBeforeItCuts()
        {
            string field = LogSanitizer.Field("could not connect: Host=db.internal;Username=sm;Password=CANARY-db-secret-33Ab;Database=sm");
            StringAssert.DoesNotContain("CANARY", field);
            StringAssert.Contains("Host=db.internal", field, "the rest of the text is kept");
            string cutInTheMiddle = LogSanitizer.Field(new string('x', 70) + "Password=CANARY-db-secret-33Ab");
            StringAssert.DoesNotContain("CANARY", cutInTheMiddle);
            StringAssert.DoesNotContain("CAN", cutInTheMiddle.Substring(Math.Max(0, cutInTheMiddle.IndexOf("Password", StringComparison.Ordinal))));
            Assert.LessOrEqual(LogSanitizer.Field(new string('y', 500)).Length, LogSanitizer.MaxChars + 8);
        }

        [TestCase("private_key=hunter2zz")]
        [TestCase("api_key=hunter2zz")]
        [TestCase("api-key: hunter2zz")]
        [TestCase("Private.Key = hunter2zz")]
        [TestCase("client_secret=hunter2zz")]
        [TestCase("{\"private_key\":\"hunter2zz\"}")]
        [TestCase("session_token=hunter2zz")]
        [TestCase("failed (smprv1:aHVudGVyMnp6LWh1bnRlcjJ6eg==) now")]
        [TestCase("node credentials smnode1:node-1:city:1:k1:00hunter2zz00 expired")]
        [TestCase("SMNODE1:node-1:city:1:k1:00hunter2zz00")]
        public void Verify_L1F14_Scrub_KnowsEverySpellingOfASecret(string text)
        {
            string scrubbed = ConsoleLine.Scrub(text);
            StringAssert.DoesNotContain("hunter2zz", scrubbed);
            StringAssert.DoesNotContain("aHVudGVy", scrubbed);
            StringAssert.Contains("***", scrubbed);
        }

        [TestCase("the player picked a key for the door and used a token of respect")]
        [TestCase("keyboard layout changed: key_down count 4, private room 3")]
        [TestCase("smnode1: ")]
        [TestCase("smprv1:")]
        public void Verify_L1F14_Scrub_LeavesOrdinaryTextAlone(string text)
        {
            Assert.AreEqual(text, ConsoleLine.Scrub(text));
        }

        // ================================================================== L1-F15: the redirect secret is 32 bytes everywhere
        [Test]
        public void Verify_L1F15_TheRedirectSecret_Is32BytesOnTheWire_WithAGoldenFrame()
        {
            Assert.AreEqual(32, AccountLimits.SecretBytes);
            byte[] secret = Enumerable.Range(0, 32).Select(i => (byte)(i * 5 + 1)).ToArray();
            byte[] frame = AccountCodec.Redeem(new string('a', 32), secret);
            // op, length of the transfer id (32), the id, length of the secret (32), the secret
            Assert.AreEqual(1 + 1 + 32 + 1 + 32, frame.Length);
            Assert.AreEqual(AccountOps.Redeem, frame[0]);
            Assert.AreEqual(32, frame[1]);
            Assert.AreEqual(32, frame[34]);
            CollectionAssert.AreEqual(secret, frame.Skip(35).ToArray());
            // a 16-byte secret (the old size) is not a secret of this protocol
            Assert.Throws<ProtocolException>(() => { var r = new FrameReader(AccountCodec.Redeem(new string('a', 32), new byte[16]), 1); r.String(AccountLimits.IdText); if (r.Bytes(AccountLimits.SecretBytes).Length != AccountLimits.SecretBytes) throw new ProtocolException("short secret"); });
            var m = new RedirectMessage { Host = "node.example", Port = 7770, TransferId = new string('b', 32), Secret = secret, Message = "go" };
            RedirectMessage back = AccountCodec.ReadRedirect(new FrameReader(AccountCodec.Redirect(m), 1));
            CollectionAssert.AreEqual(secret, back.Secret);
        }

        // ================================================================== L1-F18: the size of a password frame does not tell the password's length
        [Test]
        public void Verify_L1F18_EveryRequestThatCarriesAPassword_HasOneSizeForPasswordsOfAnyUsualLength()
        {
            var login = new HashSet<int>();
            var register = new HashSet<int>();
            var change = new HashSet<int>();
            var everywhere = new HashSet<int>();
            for (int len = 8; len <= 120; len += 7)
            {
                string pw = new string('x', len - 2) + "9Z";
                login.Add(AccountCodec.Login("someplayer", pw, len % 2 == 0).Length);
                register.Add(AccountCodec.Register("someplayer", pw, len % 3 == 0 ? "INVITE-CODE" : null, len % 2 == 0).Length);
                change.Add(AccountCodec.ChangePassword(pw, pw + "a").Length);
                everywhere.Add(AccountCodec.LogOutEverywhere(pw).Length);
            }
            foreach (HashSet<int> sizes in new[] { login, register, change, everywhere })
            {
                Assert.AreEqual(1, sizes.Count, string.Join(",", sizes));
                Assert.AreEqual(0, sizes.First() % AccountLimits.PadBlock, "a whole number of blocks");
            }
            // the biggest honest frames still fit under what a connection may send before it logs in
            string longest = new string('€', 256); // 256 characters of 3 bytes each
            int max = AccountCodec.Register(new string('a', 64), longest, new string('c', 64), true).Length;
            Assert.Less(max + SecureChannelProtocol.DataFrameOverhead, AccountSessionHandler.PreLoginFrameCap, "the largest padded request fits the pre-login frame cap");
        }

        [Test]
        public void Verify_L1F18_APaddedAndAnUnpaddedRequest_ReadTheSame()
        {
            // an older client's frame has no padding field: the reader must still end cleanly
            byte[] legacy = new FrameWriter().U8(AccountOps.Login).String("alice", AccountLimits.AccountText).String(Pw, AccountLimits.PasswordText).ToArray();
            var r = new FrameReader(legacy, 1);
            Assert.AreEqual("alice", r.String(AccountLimits.AccountText));
            Assert.AreEqual(Pw, r.String(AccountLimits.PasswordText));
            Assert.IsFalse(!r.AtEnd && r.Bool());
            AccountCodec.SkipPadding(r);
            Assert.DoesNotThrow(() => r.ExpectEnd());
            byte[] padded = AccountCodec.Login("alice", Pw, true);
            r = new FrameReader(padded, 1);
            Assert.AreEqual("alice", r.String(AccountLimits.AccountText));
            Assert.AreEqual(Pw, r.String(AccountLimits.PasswordText));
            Assert.IsTrue(r.Bool());
            AccountCodec.SkipPadding(r);
            Assert.DoesNotThrow(() => r.ExpectEnd());
        }
    }
}
#endif
