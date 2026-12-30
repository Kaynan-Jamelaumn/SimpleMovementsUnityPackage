#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>The operator's editor tools, the parts that are plain C#: unban, what the operator sees of an account, invite codes, the backup and restore of the local database, the checks before a live build.</summary>
    public class PersistenceOperatorToolsTests
    {
        private string temp;

        [SetUp]
        public void SetUp()
        {
            temp = Path.Combine(Path.GetTempPath(), "smops-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
        }

        [TearDown]
        public void TearDown()
        {
            try { Directory.Delete(temp, true); } catch (Exception) { }
        }

        private static AccountService Service(ICharacterDatabase db, ManualClock clock) =>
            new AccountService(db, clock, new AccountPolicy { PasswordIterations = PasswordHasher.MinIterations, RegistrationsPerAddressPerHour = 0, RegistrationsPerMinute = 0 });

        // ====================================================================== unban
        [Test]
        public void Ban_ThenUnban_TheAccountLogsInAgain_AndBothAreAudited()
        {
            var clock = new ManualClock();
            using (ICharacterDatabase db = LocalFileDatabase.OpenInMemory())
            {
                AccountService accounts = Service(db, clock);
                Assert.IsTrue(accounts.CreateByOperator("alice", "long-enough-pass").Ok);
                Assert.IsTrue(accounts.Login("alice", "long-enough-pass", "10.0.0.1").Ok);
                Assert.IsTrue(accounts.BanByOperator("alice", 0, "cheating", "ops").Ok);
                AccountResult banned = accounts.Login("alice", "long-enough-pass", "10.0.0.1");
                Assert.IsFalse(banned.Ok, "a banned account cannot log in");
                StringAssert.Contains("banned", banned.Message);

                AccountResult lifted = accounts.UnbanByOperator("alice", "ops");
                Assert.IsTrue(lifted.Ok, lifted.Message);
                clock.Advance(60_000);
                Assert.IsTrue(accounts.Login("alice", "long-enough-pass", "10.0.0.1").Ok, "the owner is back");
                string audit = string.Join("\n", ((IHubDatabase)db).ReadAudit(100, null).Select(a => a.Kind + " " + a.Detail));
                StringAssert.Contains("ops", audit);
            }
        }

        [Test]
        public void Unban_RefusesAnAccountThatIsNotBanned_AndOneThatDoesNotExist()
        {
            var clock = new ManualClock();
            using (ICharacterDatabase db = LocalFileDatabase.OpenInMemory())
            {
                AccountService accounts = Service(db, clock);
                Assert.IsTrue(accounts.CreateByOperator("bob", "long-enough-pass").Ok);
                Assert.IsFalse(accounts.UnbanByOperator("bob", "ops").Ok);
                Assert.IsFalse(accounts.UnbanByOperator("nobody", "ops").Ok);
            }
        }

        [Test]
        public void ABanThatRanOut_IsReportedAsOver_AndTheAccountCanLogIn()
        {
            var clock = new ManualClock();
            using (ICharacterDatabase db = LocalFileDatabase.OpenInMemory())
            {
                AccountService accounts = Service(db, clock);
                Assert.IsTrue(accounts.CreateByOperator("carol", "long-enough-pass").Ok);
                long until = OperatorTools.BanUntil(clock.NowMs, 2);
                Assert.AreEqual(clock.NowMs + 2 * 86_400_000L, until);
                Assert.IsTrue(accounts.BanByOperator("carol", until, "spam", "ops").Ok);
                AccountRecord during = db.FindAccountByName("carol");
                StringAssert.Contains("BANNED until", OperatorTools.Describe(during, clock.NowMs));
                clock.Advance(3 * 86_400_000L);
                AccountRecord after = db.FindAccountByName("carol");
                StringAssert.Contains("not banned now", OperatorTools.Describe(after, clock.NowMs));
                Assert.IsTrue(accounts.Login("carol", "long-enough-pass", "10.0.0.2").Ok);
            }
        }

        [Test]
        public void Describe_ShowsTheStateOfAnAccount_NeverItsPasswordHash()
        {
            var a = new AccountRecord { Id = "acc1", Name = "dave", CreatedMs = 1_700_000_000_000, PasswordHash = "pbkdf2-sha256-w$600000$SECRET-HASH-TEXT", Banned = true, BannedUntilMs = 0, BanReason = "griefing", SessionGen = 4 };
            string text = OperatorTools.Describe(a, 1_800_000_000_000);
            StringAssert.Contains("dave", text);
            StringAssert.Contains("BANNED for good", text);
            StringAssert.Contains("griefing", text);
            StringAssert.Contains("ref " + AccountService.BanReference("acc1"), text);
            StringAssert.DoesNotContain("SECRET-HASH", text);
            StringAssert.Contains("never", text, "no login yet");
            Assert.AreEqual("That account does not exist.", OperatorTools.Describe(null, 0));
        }

        [Test]
        public void BanDuration_ZeroOrLess_IsForGood_AndAbsurdLengthsAreCut()
        {
            Assert.AreEqual(0, OperatorTools.BanUntil(1000, 0));
            Assert.AreEqual(0, OperatorTools.BanUntil(1000, -5));
            Assert.AreEqual(1000 + OperatorTools.MaxBanDays * 86_400_000L, OperatorTools.BanUntil(1000, int.MaxValue));
        }

        [Test]
        public void OperatorNames_AreMadeFitForTheAuditTrail()
        {
            Assert.AreEqual("Ana.Maria", OperatorTools.CleanOperatorName("Ana.Maria"));
            Assert.AreEqual("a_b_c", OperatorTools.CleanOperatorName("a b\nc"));
            Assert.AreEqual("operator", OperatorTools.CleanOperatorName(""));
            Assert.AreEqual("operator", OperatorTools.CleanOperatorName(null));
            Assert.AreEqual(32, OperatorTools.CleanOperatorName(new string('x', 100)).Length);
        }

        // ====================================================================== invite codes
        [Test]
        public void InviteCodes_AreDistinct_WellFormed_AndAcceptedByTheBook()
        {
            var codes = OperatorTools.NewInviteCodes(50);
            Assert.AreEqual(50, codes.Count);
            Assert.AreEqual(50, codes.Distinct().Count());
            var book = new InviteCodeBook();
            foreach (string c in codes)
            {
                Assert.AreEqual(23, c.Length, c);
                Assert.IsTrue(book.Add(c), c);
            }
            Assert.AreEqual(50, book.Count);
            Assert.AreEqual(1, OperatorTools.NewInviteCodes(0).Count, "at least one");
            Assert.AreEqual(OperatorTools.MaxInviteCodes, OperatorTools.NewInviteCodes(100_000).Count, "at most the cap");
            string env = OperatorTools.InviteCodesForEnvironment(codes);
            Assert.AreEqual(49, env.Count(ch => ch == ','));
            StringAssert.DoesNotContain(" ", env);
        }

        // ====================================================================== PostgreSQL commands
        [Test]
        public void PgBackupCommands_NeverCarryThePassword_AndQuoteWhatNeedsIt()
        {
            string cmd = OperatorTools.PgBackupCommands("Host=db.example;Port=5433;Database=simple movements;Username=sm;Password=CANARY-secret;SSL Mode=VerifyFull", "backup.dump");
            StringAssert.Contains("pg_dump -h db.example -p 5433 -U sm -d \"simple movements\" -F c -f backup.dump", cmd);
            StringAssert.Contains("pg_restore", cmd);
            StringAssert.DoesNotContain("CANARY", cmd);
            StringAssert.DoesNotContain("Password", cmd);
            Assert.IsNull(OperatorTools.PgBackupCommands("Host=x;Username=y", "f"), "no database named");
            Assert.IsNull(OperatorTools.PgBackupCommands("", "f"));
        }

        // ====================================================================== backup and restore
        private string MakeDatabase(string name, params string[] accountNames)
        {
            string folder = Path.Combine(temp, name);
            using (LocalFileDatabase db = LocalFileDatabase.Open(folder, new LocalFileOptions()))
                foreach (string n in accountNames)
                    Assert.IsTrue(db.CreateAccount(n, "hash", 1_700_000_000_000).IsOk);
            return folder;
        }

        private static string[] Names(string folder)
        {
            using (LocalFileDatabase db = LocalFileDatabase.Open(folder, new LocalFileOptions()))
                return db.AllAccounts().Select(a => a.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        }

        [Test]
        public void Backup_CopiesTheDatabase_ToAFreshFolder_AndTheCopyOpens()
        {
            string folder = MakeDatabase("db", "alice", "bob");
            LocalBackupResult r = LocalDatabaseBackup.Backup(folder, Path.Combine(temp, "backups"), 1_700_000_000_000);
            Assert.IsTrue(r.Ok, r.Message);
            StringAssert.Contains("backup-", r.Path);
            Assert.IsFalse(File.Exists(Path.Combine(r.Path, "db.lock")), "the lock file is not part of a backup");
            CollectionAssert.AreEqual(new[] { "alice", "bob" }, Names(r.Path));
            // a second backup in the same second does not overwrite the first
            LocalBackupResult again = LocalDatabaseBackup.Backup(folder, Path.Combine(temp, "backups"), 1_700_000_000_000);
            Assert.IsTrue(again.Ok, again.Message);
            Assert.AreNotEqual(r.Path, again.Path);
        }

        [Test]
        public void Backup_RefusesADatabaseThatIsInUse_AMissingOne_AndABackupFolderInsideIt()
        {
            string folder = MakeDatabase("db", "alice");
            using (LocalFileDatabase open = LocalFileDatabase.Open(folder, new LocalFileOptions()))
            {
                LocalBackupResult busy = LocalDatabaseBackup.Backup(folder, Path.Combine(temp, "backups"), 1_700_000_000_000);
                Assert.IsFalse(busy.Ok);
                StringAssert.Contains("in use", busy.Message);
                Assert.IsFalse(Directory.Exists(Path.Combine(temp, "backups")) && Directory.GetDirectories(Path.Combine(temp, "backups")).Length > 0, "nothing half-made is left behind");
            }
            Assert.IsFalse(LocalDatabaseBackup.Backup(Path.Combine(temp, "nothing"), Path.Combine(temp, "b"), 1).Ok);
            LocalBackupResult inside = LocalDatabaseBackup.Backup(folder, Path.Combine(folder, "backups"), 1);
            Assert.IsFalse(inside.Ok);
            StringAssert.Contains("inside", inside.Message);
        }

        [Test]
        public void Restore_PutsTheBackupBack_KeepsWhatItReplaced_AndRefusesWhileTheDatabaseIsInUse()
        {
            string folder = MakeDatabase("db", "alice", "bob");
            LocalBackupResult backup = LocalDatabaseBackup.Backup(folder, Path.Combine(temp, "backups"), 1_700_000_000_000);
            Assert.IsTrue(backup.Ok, backup.Message);
            using (LocalFileDatabase db = LocalFileDatabase.Open(folder, new LocalFileOptions()))
                Assert.IsTrue(db.CreateAccount("mallory", "hash", 1_700_000_000_001).IsOk);
            CollectionAssert.AreEqual(new[] { "alice", "bob", "mallory" }, Names(folder));

            using (LocalFileDatabase open = LocalFileDatabase.Open(folder, new LocalFileOptions()))
            {
                LocalBackupResult busy = LocalDatabaseBackup.Restore(backup.Path, folder, 1_700_000_100_000);
                Assert.IsFalse(busy.Ok);
                StringAssert.Contains("in use", busy.Message);
            }
            CollectionAssert.AreEqual(new[] { "alice", "bob", "mallory" }, Names(folder), "a refused restore changes nothing");

            LocalBackupResult restored = LocalDatabaseBackup.Restore(backup.Path, folder, 1_700_000_100_000);
            Assert.IsTrue(restored.Ok, restored.Message);
            CollectionAssert.AreEqual(new[] { "alice", "bob" }, Names(folder));
            StringAssert.Contains("before-restore", restored.Path);
            CollectionAssert.AreEqual(new[] { "alice", "bob", "mallory" }, Names(restored.Path), "what was replaced is kept");
            StringAssert.Contains("After Restoring A Backup", restored.Message);
        }

        [Test]
        public void Restore_RefusesAFolderThatIsNotABackup_AndNestedFolders()
        {
            string folder = MakeDatabase("db", "alice");
            string junk = Path.Combine(temp, "junk");
            Directory.CreateDirectory(junk);
            File.WriteAllText(Path.Combine(junk, "notes.txt"), "x");
            LocalBackupResult r = LocalDatabaseBackup.Restore(junk, folder, 1);
            Assert.IsFalse(r.Ok);
            CollectionAssert.AreEqual(new[] { "alice" }, Names(folder), "the database is untouched");
            Assert.IsFalse(LocalDatabaseBackup.Restore(folder, Path.Combine(folder, "inner"), 1).Ok);
        }

        [Test]
        public void Restore_IntoAFolderThatDoesNotExistYet_Works()
        {
            string folder = MakeDatabase("db", "alice");
            LocalBackupResult backup = LocalDatabaseBackup.Backup(folder, Path.Combine(temp, "backups"), 5);
            string fresh = Path.Combine(temp, "fresh");
            LocalBackupResult r = LocalDatabaseBackup.Restore(backup.Path, fresh, 6);
            Assert.IsTrue(r.Ok, r.Message);
            CollectionAssert.AreEqual(new[] { "alice" }, Names(fresh));
        }

        // ====================================================================== before a live build
        [Test]
        public void ALiveClientBuild_NeedsAPinnedKey_AndNoTrustOnFirstUse()
        {
            Assert.IsFalse(LivePreflight.ForClient(false, 0, false, false).CanBuild, "no settings");
            Assert.IsFalse(LivePreflight.ForClient(true, 0, false, false).CanBuild, "no pinned key");
            Assert.IsFalse(LivePreflight.ForClient(true, 1, true, false).CanBuild, "first-use trust");
            PreflightReport ok = LivePreflight.ForClient(true, 1, false, false);
            Assert.IsTrue(ok.CanBuild);
            Assert.IsEmpty(ok.Warnings);
            Assert.AreEqual(1, LivePreflight.ForClient(true, 1, false, true).Warnings.Count, "private redirects only warn");
        }

        [Test]
        public void ALiveServerBuild_NeedsAccounts_AndNoOpenDevLogin_AndWarnsAboutTheRest()
        {
            Assert.IsFalse(LivePreflight.ForServer(false, false, false, true, true, true, false).CanBuild);
            Assert.IsFalse(LivePreflight.ForServer(true, false, false, true, true, true, false).CanBuild, "database off");
            Assert.IsFalse(LivePreflight.ForServer(true, true, true, true, true, true, false).CanBuild, "dev login for all");
            PreflightReport clean = LivePreflight.ForServer(true, true, false, true, true, true, false);
            Assert.IsTrue(clean.CanBuild);
            Assert.IsEmpty(clean.Warnings);
            PreflightReport loose = LivePreflight.ForServer(true, true, false, false, false, false, true);
            Assert.IsTrue(loose.CanBuild, "warnings do not stop a build");
            Assert.AreEqual(4, loose.Warnings.Count);
        }
    }
}
#endif
