#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    // Tests of the fixes made after the verification of persistence v2 (findings V-01..V-18 and MV-01..MV-12): the repro tests of the findings are the PersistenceVerify*Tests files; these are the tests of
    // what the fixes add on top (the rules behind them, their edge cases, the crash at every step of the new migration step, the fence of an unstored value move).

    /// <summary>The pure rules: what a section may hold, what an oversize Stage 1 character may still do, what the audit budget and the reserved audit kinds are.</summary>
    [TestFixture]
    public class FixSectionPolicyTests
    {
        [Test]
        public void IsCleanText_RefusesNul_AndUnpairedSurrogates_ButNotPairs()
        {
            Assert.IsTrue(SectionPolicy.IsCleanText(null, out _));
            Assert.IsTrue(SectionPolicy.IsCleanText("", out _));
            Assert.IsTrue(SectionPolicy.IsCleanText("plain é 中 \U0001F600 text", out _));
            Assert.IsFalse(SectionPolicy.IsCleanText("a\0b", out int at));
            Assert.AreEqual(1, at);
            Assert.IsFalse(SectionPolicy.IsCleanText("ab\uD800", out at), "a high surrogate at the very end");
            Assert.AreEqual(2, at);
            Assert.IsFalse(SectionPolicy.IsCleanText("\uDC00x", out at), "a low surrogate first");
            Assert.AreEqual(0, at);
            Assert.IsFalse(SectionPolicy.IsCleanText("\uD800𐀀", out at), "a high surrogate followed by a high one");
            Assert.AreEqual(0, at);
        }

        [Test]
        public void CheckSet_RefusesBadText_AsPolicyViolation_WhateverTheSection()
        {
            var policy = SectionPolicy.CreateDefault();
            foreach (string bad in new[] { "x\0y", "x\uD800y", "x\uDFFFy" })
            {
                DbStatus s = policy.CheckSet(VWorld.Set("n", "profile", bad), out string message);
                Assert.AreEqual(DbStatus.PolicyViolation, s, "text " + bad.Length + " chars: " + message);
            }
            Assert.AreEqual(DbStatus.Ok, policy.CheckSet(VWorld.Set("n", "profile", "fine \U0001F600"), out _));
        }

        [Test]
        public void CheckSet_Strict_StillRefusesAnOversizeSection_AndSoftOnlyFlagsIt()
        {
            var policy = new SectionPolicy { MaxSectionBytes = 100, MaxSaveBytes = 1000 };
            SaveSet big = VWorld.Set("n", "inventory", new string('x', 150));
            Assert.AreEqual(DbStatus.TooLarge, policy.CheckSet(big, out _), "the strict check is unchanged");
            Assert.AreEqual(DbStatus.Ok, policy.CheckSet(big, out string message, out bool oversize));
            Assert.IsTrue(oversize);
            StringAssert.Contains("too large", message);
            Assert.AreEqual(DbStatus.PolicyViolation, policy.CheckSet(VWorld.Set("n", "inventory", new string('x', 150) + "\0"), out _, out oversize),
                "a refusal of another kind is not hidden behind an oversize section");
        }

        [Test]
        public void CheckOversize_AllowsAnOversizeSectionToShrinkOrStay_NeverToGrow_AndNeverANewOne()
        {
            var policy = new SectionPolicy { MaxSectionBytes = 100, MaxSaveBytes = 1000 };
            var stored = new Dictionary<string, long> { { "inventory", 200 }, { "wallet", 10 } };
            Assert.AreEqual(DbStatus.Ok, policy.CheckOversize(VWorld.Set("n", "inventory", new string('x', 150)), stored, out _), "smaller than stored");
            Assert.AreEqual(DbStatus.Ok, policy.CheckOversize(VWorld.Set("n", "inventory", new string('x', 200)), stored, out _), "the same size");
            Assert.AreEqual(DbStatus.TooLarge, policy.CheckOversize(VWorld.Set("n", "inventory", new string('x', 201)), stored, out _), "one byte more");
            Assert.AreEqual(DbStatus.TooLarge, policy.CheckOversize(VWorld.Set("n", "wallet", new string('x', 150)), stored, out _), "a section that was small may not become oversize");
            Assert.AreEqual(DbStatus.TooLarge, policy.CheckOversize(VWorld.Set("n", "newone", new string('x', 150)), stored, out _), "a new section may not be oversize");
            Assert.AreEqual(DbStatus.TooLarge, policy.CheckOversize(VWorld.Set("n", "inventory", new string('x', 150)), null, out _), "nothing known stored: no grandfathering");
        }

        [Test]
        public void CheckOversize_AWholeSaveOverTheSaveCap_MayNotBeBiggerThanWhatItReplaces()
        {
            var policy = new SectionPolicy { MaxSectionBytes = 100, MaxSaveBytes = 250 };
            var stored = new Dictionary<string, long> { { "a", 100 }, { "b", 100 }, { "c", 100 } };
            SaveSet same = VWorld.Set("n", "a", new string('x', 100), "b", new string('x', 100), "c", new string('x', 100));
            Assert.AreEqual(DbStatus.Ok, policy.CheckSet(same, out _, out bool oversize));
            Assert.IsTrue(oversize, "300 bytes in one save, cap 250");
            Assert.AreEqual(DbStatus.Ok, policy.CheckOversize(same, stored, out _), "the same 300 bytes it replaces");
            var grown = new Dictionary<string, long> { { "a", 100 }, { "b", 100 }, { "c", 50 } };
            Assert.AreEqual(DbStatus.TooLarge, policy.CheckOversize(same, grown, out _), "300 bytes replacing 250");
        }

        [Test]
        public void CheckCharacterTotal_ACharacterAlreadyOverTheCap_MayShrinkOrStay_NeverGrow()
        {
            var policy = new SectionPolicy { MaxCharacterBytes = 1000, MaxSectionsPerCharacter = 3 };
            var stored = new Dictionary<string, long> { { "a", 900 }, { "b", 900 } };   // 1800 bytes, over the cap since Stage 1
            Assert.AreEqual(DbStatus.Ok, policy.CheckCharacterTotal(VWorld.Set("n", "b", new string('x', 500)), stored, out _), "shrinks");
            Assert.AreEqual(DbStatus.Ok, policy.CheckCharacterTotal(VWorld.Set("n", "b", new string('x', 900)), stored, out _), "stays");
            Assert.AreEqual(DbStatus.TooLarge, policy.CheckCharacterTotal(VWorld.Set("n", "b", new string('x', 901)), stored, out _), "one byte more");
            Assert.AreEqual(DbStatus.TooLarge, policy.CheckCharacterTotal(VWorld.Set("n", "c", "x"), stored, out _), "a new section on top of 1800 bytes");
            var small = new Dictionary<string, long> { { "a", 10 } };
            Assert.AreEqual(DbStatus.TooLarge, policy.CheckCharacterTotal(VWorld.Set("n", "b", new string('x', 1000)), small, out _), "a character under the cap may not go over it");
            var many = new Dictionary<string, long> { { "a", 1 }, { "b", 1 }, { "c", 1 }, { "d", 1 } };   // 4 sections, cap 3
            Assert.AreEqual(DbStatus.Ok, policy.CheckCharacterTotal(VWorld.Set("n", "a", "xx"), many, out _), "four sections stay four");
            Assert.AreEqual(DbStatus.TooLarge, policy.CheckCharacterTotal(VWorld.Set("n", "e", "x"), many, out _), "the fifth");
        }

        [Test]
        public void HistoryCodec_TryEncode_RefusesARowThatCouldNotBeReadBack()
        {
            Assert.IsTrue(HistoryCodec.TryEncode(new Dictionary<string, string> { { "inventory", "x" } }, out byte[] packed));
            Assert.IsTrue(HistoryCodec.TryDecode(packed, out Dictionary<string, string> back, out _));
            Assert.AreEqual("x", back["inventory"]);
            var huge = new Dictionary<string, string> { { "a", new string('x', 5_000_000) }, { "b", new string('y', 5_000_000) } };   // 10 MB unpacked: over what a reader accepts
            Assert.IsFalse(HistoryCodec.TryEncode(huge, out packed));
            Assert.IsNull(packed);
        }

        [Test]
        public void AuditKinds_ReservedKindsAreTheDatabasesOwn_TheNodesAreNot()
        {
            foreach (string kind in new[]
            {
                AuditKinds.LeaseGranted, AuditKinds.TransferAccepted, AuditKinds.AccountBanned, AuditKinds.DbMigrated, AuditKinds.FencedWrite, AuditKinds.HubEpochClaimed, AuditKinds.NameCollision,
                AuditKinds.MigrationOversize, AuditKinds.AuditRefused, AuditKinds.DeviceReplayed, AuditKinds.NodeRevoked, "LEASE.granted", "write.anything",
            })
                Assert.IsTrue(AuditKinds.IsReserved(kind), kind);
            foreach (string kind in new[] { "note", "node.info", "game.event", "", null, "leased", "writer" })
                Assert.IsFalse(AuditKinds.IsReserved(kind), kind ?? "(null)");
        }

        [Test]
        public void AuditBudget_AlternatingTheCallersClock_DoesNotOpenAWindowEveryTime()
        {
            var budget = new AuditBudget(5);
            int taken = 0;
            for (int i = 0; i < 500; i++)
                if (budget.TryTake(i % 2 == 0 ? 10_000_000L : 20_000_000L))
                    taken++;
            // the caller's clock opens a window by moving on (10,000 s -> 20,000 s); going back to 10,000 s opens none: at most two windows of 5, never one per call
            Assert.LessOrEqual(taken, 10, "taken " + taken + " of 500 calls alternating two timestamps (5 a window)");
            Assert.GreaterOrEqual(taken, 5);
            Assert.AreEqual(500 - taken, budget.Dropped);
        }

        [Test]
        public void AuditBudget_ACallerThatOnceNamedTheFarFuture_CannotFreezeItForGood()
        {
            var budget = new AuditBudget(2, healMs: 300);
            Assert.IsTrue(budget.TryTake(9_000_000_000_000_000L / 1000));
            Assert.IsTrue(budget.TryTake(9_000_000_000_000_000L / 1000));
            Assert.IsFalse(budget.TryTake(1_000), "the window is spent");
            var deadline = Stopwatch.StartNew();
            bool again = false;
            while (!again && deadline.ElapsedMilliseconds < 10_000)
            {
                again = budget.TryTake(1_000);
                if (!again)
                    Thread.Sleep(20);
            }
            Assert.IsTrue(again, "a second of this process's own clock opens a new window whatever the caller's clock says");
        }
    }

    /// <summary>Host generations: a caller may not name a generation its server never reached - but a caller that never registered (Stage 1) is not checked.</summary>
    [TestFixture]
    public class FixGenerationTests
    {
        [TestCase(VRig.Memory)]
        [TestCase(VRig.File)]
        [TestCase(VRig.Sqlite)]
        [TestCase(VRig.Postgres)]
        [TestCase(VRig.PoolSqlite)]
        public void AServerThatNeverRegistered_KeepsWorking_WhateverGenerationItNames(string kind)
        {
            using (VRig rig = VRig.Open(kind))
            {
                var w = new VWorld(rig.Db);
                AccountRecord a = w.Account("stage1");
                CharacterRecord c = w.Char(a, "OldWays");
                var host = new HostRef("never-registered", 7, "city");
                DbResult<LeaseGrant> g = rig.Db.AcquireLease(c.Id, a.Id, host, w.Clock.NowMs, VWorld.Ttl);
                Assert.AreEqual(DbStatus.Ok, g.Status, "the registry has no entry for this server (Stage 1): nothing to compare with");
                Assert.AreEqual(DbStatus.Ok, rig.Db.Save(g.Value.Token, g.Value.Record.Version, VWorld.Set("n", "inventory", "x"), w.Clock.NowMs, VWorld.Ttl).Status);
            }
        }

        [TestCase(VRig.Memory)]
        [TestCase(VRig.File)]
        [TestCase(VRig.Sqlite)]
        [TestCase(VRig.Postgres)]
        public void ATransferToAGenerationAheadOfTheRegistry_IsRefused_ButGenerationZeroAndTheRealOneAreNot(string kind)
        {
            using (VRig rig = VRig.Open(kind))
            {
                var w = new VWorld(rig.Db);
                AccountRecord a = w.Account("ahead");
                CharacterRecord c = w.Char(a, "Ahead");
                HostRef source = w.Host("s0", "city");
                HostRef real = w.Host("s1", "dungeon:1");
                LeaseGrant g = w.Take(c, source);
                DbResult<TransferTicket> ahead = rig.Db.BeginTransfer(g.Token, g.Record.Version, VWorld.Set("hand", "inventory", "x"), new HostRef("s1", real.Generation + 3, "dungeon:1"), w.Clock.NowMs, VWorld.Ttl, null);
                Assert.AreEqual(DbStatus.Fenced, ahead.Status, "a ticket for generation " + (real.Generation + 3) + " of a server at " + real.Generation);
                Assert.AreEqual(g.Record.Version, rig.Db.GetCharacter(c.Id).Version, "nothing was written by the refused hand-off");
                Assert.AreEqual(DbStatus.Ok, rig.Db.BeginTransfer(g.Token, g.Record.Version, VWorld.Set("hand", "inventory", "x"), new HostRef("s1", 0, "dungeon:1"), w.Clock.NowMs, VWorld.Ttl, null).Status,
                    "generation 0 means 'whichever generation accepts'");
            }
        }

        [Test]
        public void TheRulesAreOnePureFunction_ForEveryProvider()
        {
            GenerationLookup registry = id => id == "s1" ? 3L : 0L;
            Assert.IsFalse(CharacterRules.IsGenerationAhead(new HostRef("s1", 3, "city"), registry));
            Assert.IsFalse(CharacterRules.IsGenerationAhead(new HostRef("s1", 2, "city"), registry), "older: the void rule handles it");
            Assert.IsTrue(CharacterRules.IsGenerationAhead(new HostRef("s1", 4, "city"), registry));
            Assert.IsFalse(CharacterRules.IsGenerationAhead(new HostRef("s2", 99, "city"), registry), "unregistered server");
            Assert.IsFalse(CharacterRules.IsGenerationAhead(new HostRef("s1", 99, "city"), null), "no registry");
        }
    }

    /// <summary>"Never entered" means never entered: the fact is kept on the account (V-01), whatever happens to its characters.</summary>
    [TestFixture]
    public class FixEnteredTests
    {
        private const long Day = 24L * 3600 * 1000;

        [TestCase(VRig.Memory)]
        [TestCase(VRig.File)]
        [TestCase(VRig.Sqlite)]
        [TestCase(VRig.Postgres)]
        [TestCase(VRig.PoolSqlite)]
        public void TheFirstLeaseMarksTheAccount_TheMarkSurvivesARestart_AndThePurgeOfDeletedCharacters(string kind)
        {
            using (VRig rig = VRig.Open(kind))
            {
                var w = new VWorld(rig.Db);
                AccountRecord a = w.Account("marked");
                CharacterRecord c = w.Char(a, "Marked");
                Assert.AreEqual(0, rig.Db.GetAccount(a.Id).FirstEnteredMs, "created, not entered");
                HostRef host = w.Host("city-1", "city");
                LeaseGrant g = w.Take(c, host);
                long marked = rig.Db.GetAccount(a.Id).FirstEnteredMs;
                Assert.Greater(marked, 0, "the first lease marks the account");
                w.Clock.Advance(1000);
                Assert.AreEqual(DbStatus.Ok, rig.Db.Release(g.Token, c.Version, null, w.Clock.NowMs));
                LeaseGrant again = w.Take(c, host);
                Assert.AreEqual(marked, rig.Db.GetAccount(a.Id).FirstEnteredMs, "only the FIRST lease counts");
                Assert.AreEqual(DbStatus.Ok, rig.Db.Release(again.Token, again.Record.Version, null, w.Clock.NowMs));
                rig.Kill();   // a crash (local file: nothing flushed, nothing compacted) or a plain reopen
                Assert.AreEqual(marked, rig.Db.GetAccount(a.Id).FirstEnteredMs, "the mark is in the log / the row");
                Assert.AreEqual(DbStatus.Ok, rig.Db.DeleteCharacter(a.Id, c.Id, w.Clock.NowMs));
                w.Clock.Advance(40 * Day);
                Assert.AreEqual(1, rig.Db.PurgeDeletedCharacters(30 * Day, w.Clock.NowMs, 100).Count);
                rig.Reopen();
                rig.Db.PurgeNeverEnteredAccounts(14 * Day, w.Clock.NowMs, 100);
                Assert.IsNotNull(rig.Db.GetAccount(a.Id), "the account entered the world: the evidence is on the account, not in the character that was purged");
            }
        }

        [TestCase(VRig.Memory)]
        [TestCase(VRig.File)]
        [TestCase(VRig.Sqlite)]
        [TestCase(VRig.Postgres)]
        public void AnAccountThatNeverEntered_IsStillPurged_AndABannedOneIsNot(string kind)
        {
            using (VRig rig = VRig.Open(kind))
            {
                var w = new VWorld(rig.Db);
                AccountRecord idle = w.Account("idle");
                w.Char(idle, "Idle");
                AccountRecord banned = w.Account("banned");
                Assert.IsTrue(rig.Db.BanAccount(banned.Id, 0, "test", w.Clock.NowMs, "operator").IsOk);
                AccountRecord fresh = default(AccountRecord);
                w.Clock.Advance(20 * Day);
                fresh = w.Account("fresh");
                BatchResult r = rig.Db.PurgeNeverEnteredAccounts(14 * Day, w.Clock.NowMs, 100);
                Assert.AreEqual(1, r.Count, "only the idle, old, unbanned one");
                Assert.IsNull(rig.Db.GetAccount(idle.Id));
                Assert.IsNull(rig.Db.FindCharacterByName("Idle"), "its characters go with it");
                Assert.IsNotNull(rig.Db.GetAccount(banned.Id));
                Assert.IsNotNull(rig.Db.GetAccount(fresh.Id));
            }
        }
    }

    /// <summary>The local-file log: what a crash can leave, what damage is, and the re-key step of the migrator for a schema 2 folder.</summary>
    [TestFixture]
    public class FixLocalFileTests
    {
        private static string NewFolder(out string parent)
        {
            parent = Path.Combine(Path.GetTempPath(), "sm-fix-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(parent);
            return Path.Combine(parent, "Database");
        }

        private static void Cleanup(string parent)
        {
            try { Directory.Delete(parent, true); } catch (Exception) { }
        }

        [Test]
        public void ALengthFieldRottedInTheMiddleOfTheLog_WithRealFramesAfterIt_IsStillDamage_NotATornTail()
        {
            string folder = NewFolder(out string parent);
            try
            {
                string wal;
                using (LocalFileDatabase d = LocalFileDatabase.Open(folder, new LocalFileOptions { FlushToDisk = false }))
                {
                    d.CreateAccount("one", "hash", 1);
                    d.CreateAccount("two", "hash", 2);
                    d.CreateAccount("three", "hash", 3);
                    wal = Directory.GetFiles(folder, "wal-*.log").Single();
                    d.Abandon();
                }
                byte[] bytes = File.ReadAllBytes(wal);
                // header 16 bytes; then frames: magic(4) length(4) crc(4) payload. Rot the SECOND frame's length to a huge number.
                int first = 16;
                int firstLength = BitConverter.ToInt32(bytes, first + 4);
                int firstFrame = 12 + firstLength;
                // (the first commit of a new database is the instance id etc: find the frame that holds the second account by walking frames)
                int offset = first;
                var starts = new List<int>();
                while (offset + 12 <= bytes.Length)
                {
                    starts.Add(offset);
                    offset += 12 + BitConverter.ToInt32(bytes, offset + 4);
                }
                Assert.GreaterOrEqual(starts.Count, 3, "a few frames (" + firstFrame + " bytes in the first)");
                int victim = starts[starts.Count - 2];
                Buffer.BlockCopy(BitConverter.GetBytes(int.MaxValue / 2), 0, bytes, victim + 4, 4);
                File.WriteAllBytes(wal, bytes);
                Assert.Throws<DbCorruptException>(() => LocalFileDatabase.Open(folder).Dispose(), "frames written after the damage prove it is not the tail");
            }
            finally
            {
                Cleanup(parent);
            }
        }

        [Test]
        public void AzeroedLogAfterThePowerCut_WithDataBehindTheZeros_IsNotQuietlyEmptied()
        {
            string folder = NewFolder(out string parent);
            try
            {
                string wal;
                using (LocalFileDatabase d = LocalFileDatabase.Open(folder, new LocalFileOptions { FlushToDisk = false, CompactAtBytes = 1 }))
                {
                    d.CreateAccount("dev", "hash", 1);   // compacted at once: the snapshot has it, the new log is empty
                    wal = Directory.GetFiles(folder, "wal-*.log").Single();
                    d.Abandon();
                }
                var bytes = new byte[4096];
                bytes[3000] = 7;   // zeros with something behind them is not "a file that never got its data"
                File.WriteAllBytes(wal, bytes);
                Assert.Throws<DbCorruptException>(() => LocalFileDatabase.Open(folder).Dispose());
            }
            finally
            {
                Cleanup(parent);
            }
        }

        private static string Shouty(string name) => (name ?? "").Trim().ToUpperInvariant();

        [Test]
        public void TheReKeyOfASchema2Folder_KilledAtEveryStep_LeavesTheFolderUsable_AndTheNextRunFinishesIt()
        {
            string oldId = NameKeys.AlgorithmId;
            Func<string, string> oldFunc = NameKeys.Skeleton;
            string folder = NewFolder(out string parent);
            try
            {
                using (LocalFileDatabase d = LocalFileDatabase.Open(folder, new LocalFileOptions { FlushToDisk = false }))
                {
                    AccountRecord a = d.CreateAccount("rekey", "hash", 1).Value;
                    foreach (string name in new[] { "Aria", "Borin", "Caela", "ARIA2" })
                        Assert.AreEqual(DbStatus.Ok, d.CreateCharacter(a.Id, name, new Dictionary<string, string> { { "card", name } }, 0, 2).Status);
                }
                NameKeys.Use("test-shouty-2", Shouty);
                MigrationCheck stale = DatabaseMigrator.CheckLocalFile(folder);
                Assert.AreEqual(MigrationState.Current, stale.State);
                Assert.IsTrue(stale.NameKeysStale, stale.Message);
                var names = new List<string>();
                int killedAt = -1;
                for (int k = 0; k < 40; k++)
                {
                    int n = 0;
                    try
                    {
                        MigrationReport r = DatabaseMigrator.MigrateLocalFile(folder, new MigrateOptions
                        {
                            Step = step => { names.Add(step); if (n++ == k) throw new MigrationKilled(step); },
                            Clock = () => 1_800_000_000_000L + k,
                        });
                        Assert.IsTrue(r.Success, "run " + k + ": " + r);
                        Assert.IsTrue(r.Committed || r.Skipped, "a run that ends the work commits it; after a kill past the commit point there is nothing left to do: " + r);
                        killedAt = k;
                        break;
                    }
                    catch (MigrationKilled)
                    {
                        // whatever the state, the folder opens, nothing is lost, and the next attempt can finish
                        using (LocalFileDatabase d = LocalFileDatabase.Open(folder, new LocalFileOptions { FlushToDisk = false }))
                        {
                            Assert.AreEqual(4, d.ListCharacters(d.FindAccountByName("rekey").Id, 3).Count, "after a kill at step " + k + ": nothing lost");
                        }
                    }
                }
                Assert.Greater(killedAt, 3, "there were several steps to kill at: " + string.Join(",", names.Distinct()));
                using (LocalFileDatabase d = LocalFileDatabase.Open(folder, new LocalFileOptions { FlushToDisk = false }))
                {
                    Assert.IsTrue(d.CheckIntegrity().Ok, d.CheckIntegrity().ToString());
                    CharacterRecord aria = d.FindCharacterByName("Aria");
                    Assert.AreEqual(Shouty("Aria"), aria.NameKey, "the keys are the new algorithm's");
                    Assert.AreEqual(4, d.ListCharacters(d.FindAccountByName("rekey").Id, 3).Count);
                }
                Assert.IsFalse(DatabaseMigrator.CheckLocalFile(folder).NameKeysStale);
                Assert.IsTrue(DatabaseMigrator.MigrateLocalFile(folder).Skipped, "a second run has nothing to do");
                Assert.IsNotEmpty(Directory.GetDirectories(parent, "Database.bak-keys-*"), "the re-key took a copy of the folder first");
            }
            finally
            {
                NameKeys.Use(oldId, oldFunc);
                Cleanup(parent);
            }
        }
    }

    /// <summary>The re-key step and the oversize report on the SQL providers.</summary>
    [TestFixture]
    public class FixSqlMigrationTests
    {
        private static string Shouty(string name) => (name ?? "").Trim().ToUpperInvariant();

        [TestCase(VRig.Sqlite)]
        [TestCase(VRig.Postgres)]
        public void TheReKeyOfASchema2Database_KilledAtEveryStep_RollsBack_AndTheNextRunFinishesIt(string kind)
        {
            string oldId = NameKeys.AlgorithmId;
            Func<string, string> oldFunc = NameKeys.Skeleton;
            using (VRig rig = VRig.Open(kind))
            {
                var w = new VWorld(rig.Db);
                AccountRecord a = w.Account("rekey");
                foreach (string name in new[] { "Aria", "Borin", "Caela" })
                    w.Char(a, name);
                try
                {
                    NameKeys.Use("test-shouty-3", Shouty);
                    SqlOptions options = rig.Options();
                    MigrationCheck stale = DatabaseMigrator.CheckSql(options);
                    Assert.AreEqual(MigrationState.Current, stale.State);
                    Assert.IsTrue(stale.NameKeysStale, stale.Message);
                    bool finished = false;
                    for (int k = 0; k < 60 && !finished; k++)
                    {
                        int n = 0;
                        try
                        {
                            MigrationReport r = DatabaseMigrator.MigrateSql(options, new MigrateOptions
                            {
                                Backup = new DeclaredBackup("test"), Step = step => { if (n++ == k) throw new MigrationKilled(step); }, Clock = () => 1_800_000_000_000L + k,
                            });
                            Assert.IsTrue(r.Success, "run " + k + ": " + r);
                            Assert.IsTrue(r.Committed || r.Skipped, r.ToString());
                            finished = true;
                        }
                        catch (MigrationKilled)
                        {
                            Assert.IsTrue(DatabaseMigrator.CheckSql(options).NameKeysStale, "killed at step " + k + ": the transaction was rolled back, the old keys are all still there");
                        }
                    }
                    Assert.IsTrue(finished, "some run finished");
                    Assert.IsFalse(DatabaseMigrator.CheckSql(options).NameKeysStale);
                    using (var db = new SqlCharacterDatabase(new SqlOptions { Dialect = options.Dialect, ConnectionString = options.ConnectionString, CreateSchema = false }))
                    {
                        Assert.IsTrue(db.CheckIntegrity().Ok, db.CheckIntegrity().ToString());
                        Assert.AreEqual(Shouty("Aria"), db.FindCharacterByName("Aria").NameKey);
                        Assert.AreEqual(1, db.ReadAudit(500, null).Count(e => e.Kind == AuditKinds.DbMigrated && e.Detail.Contains("name keys")), "one audit line for the re-key");
                    }
                    Assert.IsTrue(DatabaseMigrator.MigrateSql(options, new MigrateOptions { Backup = new DeclaredBackup("test") }).Skipped);
                }
                finally
                {
                    NameKeys.Use(oldId, oldFunc);
                }
            }
        }

        [TestCase(VRig.Sqlite)]
        [TestCase(VRig.Postgres)]
        public void ASchema2DatabaseWithoutTheFirstEnteredColumn_GetsItAtStart_FilledFromItsCharacters(string kind)
        {
            using (VRig rig = VRig.Open(kind))
            {
                var w = new VWorld(rig.Db);
                AccountRecord played = w.Account("played"), idle = w.Account("idle");
                w.Take(w.Char(played, "Played"), w.Host("city-1", "city"));
                w.Char(idle, "Idle");
                rig.RawExec("ALTER TABLE sm_accounts DROP COLUMN first_entered_ms");   // a database of an earlier build of schema 2
                using (IHubDatabase second = rig.Second())
                {
                    Assert.Greater(second.GetAccount(played.Id).FirstEnteredMs, 0, "an account with a leased character counts as having entered");
                    Assert.AreEqual(0, second.GetAccount(idle.Id).FirstEnteredMs);
                    Assert.IsTrue(second.CheckIntegrity().Ok, second.CheckIntegrity().ToString());
                }
            }
        }

        [TestCase(VRig.Sqlite)]
        [TestCase(VRig.Postgres)]
        public void TheIntegrityCheck_WarnsAboutAnOversizeCharacter_WithoutCallingTheDatabaseBroken(string kind)
        {
            var policy = new StoragePolicy { Sections = new SectionPolicy { MaxSectionBytes = 100, MaxSaveBytes = 100_000, MaxCharacterBytes = 100_000 } };
            using (VRig rig = VRig.Open(kind, policy))
            {
                var w = new VWorld(rig.Db);
                AccountRecord a = w.Account("big");
                CharacterRecord c = w.Char(a, "Big");
                // make the stored section bigger than the cap behind the provider's back (what a Stage 1 database holds)
                rig.RawExec("UPDATE sm_character_sections SET data = '" + new string('x', 300) + "' WHERE character_id = '" + c.Id + "' AND name = 'inventory'");
                IntegrityReport report = rig.Db.CheckIntegrity();
                Assert.IsTrue(report.Ok, report.ToString());
                Assert.AreEqual(1, report.Warnings.Count, report.ToString());
                StringAssert.Contains(c.Id, report.Warnings[0]);
            }
        }
    }

    /// <summary>A database that can be told to run something right before a given call, and to lose the answer of the call (it is executed, then the caller is told "unknown").</summary>
    public sealed class FenceProbeDatabase : DelegatingDatabase
    {
        public int SaveManyCalls;
        public int FenceCall = 2;
        public Action BeforeFence;
        public bool LoseFenceAnswer;

        public FenceProbeDatabase(ICharacterDatabase inner) : base(inner) { }

        public override DbResult<List<long>> SaveMany(IReadOnlyList<SaveItem> items, long nowMs, long ttlMs)
        {
            int n = ++SaveManyCalls;
            if (n == FenceCall && BeforeFence != null)
                BeforeFence();
            DbResult<List<long>> r = base.SaveMany(items, nowMs, ttlMs);
            if (n == FenceCall && LoseFenceAnswer)
                throw new DbUnavailableException("the answer of the fence was lost", null, true);
            return r;
        }
    }

    /// <summary>The fence that makes "this value move was not stored" final (V-09): the late commit can never land, whatever happens to the fence itself.</summary>
    [TestFixture]
    public class FixValueMoveFenceTests
    {
        private static void PumpUntil(SessionRig rig, SessionManager server, Func<bool> done)
        {
            for (int i = 0; i < 12 && !done(); i++)
            {
                rig.Clock.Advance(3_000);
                server.Pump();
            }
        }

        private static ValueMoveResult Pickup(SessionManager server, LiveCharacter s, int memory, Action release, Action revert)
            => ValueMove.Run(server, new[] { new SessionManager.Part { Session = s, Sections = SessionRig.Inv(memory) } }, 1, release: release, revert: revert);

        [Test]
        public void AFenceWhoseAnswerIsLost_IsRecognisedByItsNonce_TheMoveIsNotStored_AndTheLateCommitIsRefused()
        {
            using (var rig = new SessionRig())
            {
                var late = new VerifyLateLandingDatabase(rig.Inner);
                var probe = new FenceProbeDatabase(late) { LoseFenceAnswer = true };
                var server = new SessionManager(probe, "srv", rig.Clock, rig.Options);
                CharacterRecord c = rig.NewChar("Fenced", 10);
                LiveCharacter s = server.Open(rig.Account.Id, c.Id, RealmIds.City).Session;
                int releases = 0, reverts = 0;
                late.DeferNextSaveMany = true;
                ValueMoveResult r = Pickup(server, s, 11, () => releases++, () => reverts++);
                Assert.AreEqual(ValueMoveStatus.Unknown, r.Status);
                PumpUntil(rig, server, () => releases + reverts > 0);
                Assert.AreEqual((0, 1), (releases, reverts), "decided not stored, and only after the fence was found stored (SaveMany calls: " + probe.SaveManyCalls + ")");
                Assert.AreEqual("Conflict", late.Land().Single(), "the held-back commit finds the version moved on by the fence");
                Assert.AreEqual(10, rig.Stored(c), "the record never held the move");
                Assert.AreEqual(SessionState.Active, s.State, "the session is not lost");
                SaveOutcome autosave = server.Save(s, SessionRig.Inv(10));
                Assert.IsTrue(autosave.IsOk, autosave.Status + " " + autosave.Message);
            }
        }

        [Test]
        public void TheHeldBackCommitLandingBeforeTheFence_MeansTheMoveWasStored_AndIsReleasedNotReverted()
        {
            using (var rig = new SessionRig())
            {
                var late = new VerifyLateLandingDatabase(rig.Inner);
                var probe = new FenceProbeDatabase(late);
                var server = new SessionManager(probe, "srv", rig.Clock, rig.Options);
                CharacterRecord c = rig.NewChar("Landed", 10);
                LiveCharacter s = server.Open(rig.Account.Id, c.Id, RealmIds.City).Session;
                int releases = 0, reverts = 0;
                string landed = "";
                probe.BeforeFence = () => landed = string.Join(",", late.Land());   // the request arrives between the look and the fence
                late.DeferNextSaveMany = true;
                ValueMoveResult r = Pickup(server, s, 11, () => releases++, () => reverts++);
                Assert.AreEqual(ValueMoveStatus.Unknown, r.Status);
                PumpUntil(rig, server, () => releases + reverts > 0);
                Assert.AreEqual("Ok", landed);
                Assert.AreEqual((1, 0), (releases, reverts), "the fence conflicted: the move was stored after all");
                Assert.AreEqual(11, rig.Stored(c));
                Assert.AreEqual(SessionState.Active, s.State);
            }
        }

        [Test]
        public void ATradeThatIsFencedOff_FencesEveryCharacterInOneCommit_BothAreRevertedAndBothRecordsStayAsTheyWere()
        {
            using (var rig = new SessionRig())
            {
                var late = new VerifyLateLandingDatabase(rig.Inner);
                var probe = new FenceProbeDatabase(late);
                var server = new SessionManager(probe, "srv", rig.Clock, rig.Options);
                CharacterRecord a = rig.NewChar("FenceA", 10), b = rig.NewChar("FenceB", 10);
                LiveCharacter sa = server.Open(rig.Account.Id, a.Id, RealmIds.City).Session, sb = server.Open(rig.Account.Id, b.Id, RealmIds.City).Session;
                long va = rig.Inner.GetCharacter(a.Id).Version, vb = rig.Inner.GetCharacter(b.Id).Version;
                int reverts = 0, releases = 0;
                late.DeferNextSaveMany = true;
                ValueMoveResult r = ValueMove.Run(server, new[]
                {
                    new SessionManager.Part { Session = sa, Sections = SessionRig.Inv(7) },
                    new SessionManager.Part { Session = sb, Sections = SessionRig.Inv(13) },
                }, 3, release: () => releases++, revert: () => reverts++);
                Assert.AreEqual(ValueMoveStatus.Unknown, r.Status);
                PumpUntil(rig, server, () => releases + reverts > 0);
                Assert.AreEqual((0, 1), (releases, reverts));
                Assert.AreEqual(2, probe.SaveManyCalls, "one commit for the move, ONE for the fence of both characters");
                Assert.AreEqual(va + 1, rig.Inner.GetCharacter(a.Id).Version, "the fence moved A's version on");
                Assert.AreEqual(vb + 1, rig.Inner.GetCharacter(b.Id).Version, "and B's");
                Assert.AreEqual("Conflict", late.Land().Single());
                Assert.AreEqual((10, 10), (rig.Stored(a), rig.Stored(b)), "the trade never reached the records");
            }
        }
    }
}
#endif
