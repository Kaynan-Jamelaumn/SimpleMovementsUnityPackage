#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    // ADVERSARIAL VERIFICATION of the persistence v2 migration and compatibility work (lens: migration and compatibility).
    // Every test is named Verify_*. A test that FAILS is a finding; a test that passes is extra regression cover that nobody had asked for.
    // The Stage 1 golden fixtures (Fixtures/Stage1) are opened as COPIES only.

    /// <summary>One Stage 1 database in a temporary place, for any of the three providers, so a test can be written once.</summary>
    internal abstract class VerifyStage1Env : IDisposable
    {
        public const long MigrationClock = 1_800_100_000_000L;
        public Stage1Fixtures.Manifest M;

        public abstract string Name { get; }

        /// <summary>Migrates it (the real migrator), with the given step hook (a throw stands for a killed process).</summary>
        public abstract MigrationReport Migrate(Action<string> step = null, IBackupStrategy backup = null);

        /// <summary>Opens the (migrated) database the way a server does: no migration, no repair.</summary>
        public abstract IHubDatabase OpenV2();

        /// <summary>Adds a Stage 1 character the way the Stage 1 code would have written it (before the migration).</summary>
        public abstract void InjectStage1Character(string id, string accountId, string name, long createdMs, IDictionary<string, string> sections);

        /// <summary>Replaces the text of one section of a Stage 1 character (before the migration).</summary>
        public abstract void InjectStage1Section(string characterId, string section, string text);

        public abstract void Dispose();

        public static readonly string[] Names = { "lf-wal-only", "lf-snapshot-wal", "sqlite", "postgres" };

        public static VerifyStage1Env Create(string name)
        {
            switch (name)
            {
                case "lf-wal-only": return new VerifyLocalFileEnv("localfile-wal-only");
                case "lf-snapshot-wal": return new VerifyLocalFileEnv("localfile-snapshot-wal");
                case "sqlite": return new VerifySqliteEnv();
                case "postgres": return new VerifyPostgresEnv();
            }
            throw new ArgumentException(name);
        }

        public static string NewId() => Ids.New();
    }

    internal sealed class VerifyLocalFileEnv : VerifyStage1Env
    {
        public readonly string Parent;
        public readonly string Folder;
        private readonly string fixture;

        public VerifyLocalFileEnv(string fixture)
        {
            this.fixture = fixture;
            Folder = Stage1Fixtures.CopyFolder(fixture, out Parent);
            M = Stage1Fixtures.Load(fixture);
        }

        public override string Name => "localfile/" + fixture;

        public override MigrationReport Migrate(Action<string> step = null, IBackupStrategy backup = null)
            => DatabaseMigrator.MigrateLocalFile(Folder, new MigrateOptions { Clock = () => MigrationClock, Step = step });

        public override IHubDatabase OpenV2() => LocalFileDatabase.Open(Folder);

        private string CurrentLog()
        {
            // the log a Stage 1 build appends to: the snapshot's generation (1 when there is no snapshot)
            long generation = 1;
            string snapshot = Path.Combine(Folder, "snapshot.bin");
            if (File.Exists(snapshot))
                generation = BitConverter.ToInt64(File.ReadAllBytes(snapshot), 8);
            return Path.Combine(Folder, "wal-" + generation + ".log");
        }

        // ---- the Stage 1 frame layout (schema 1): copied from the Stage 1 sources
        private static void Str(BinaryWriter w, string s)
        {
            w.Write(s != null);
            if (s != null)
                w.Write(s);
        }

        private void AppendFrame(Action<BinaryWriter, int> ops, int count)
        {
            var ms = new MemoryStream();
            var w = new BinaryWriter(ms, Encoding.UTF8);
            w.Write(count);
            ops(w, count);
            w.Flush();
            byte[] payload = ms.ToArray();
            var frame = new byte[12 + payload.Length];
            Buffer.BlockCopy(BitConverter.GetBytes(0x4D534442u), 0, frame, 0, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(payload.Length), 0, frame, 4, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(Crc(payload)), 0, frame, 8, 4);
            Buffer.BlockCopy(payload, 0, frame, 12, payload.Length);
            using (var fs = new FileStream(CurrentLog(), FileMode.Append, FileAccess.Write))
                fs.Write(frame, 0, frame.Length);
        }

        private static uint Crc(byte[] data)
        {
            uint c = 0xFFFFFFFFu;
            foreach (byte b in data)
            {
                uint x = (c ^ b) & 0xFF;
                for (int k = 0; k < 8; k++)
                    x = (x & 1) != 0 ? 0xEDB88320u ^ (x >> 1) : x >> 1;
                c = x ^ (c >> 8);
            }
            return c ^ 0xFFFFFFFFu;
        }

        public override void InjectStage1Character(string id, string accountId, string name, long createdMs, IDictionary<string, string> sections)
        {
            int count = 1 + (sections != null ? sections.Count : 0);
            AppendFrame((w, n) =>
            {
                w.Write((byte)2);   // PutChar
                Str(w, id); Str(w, accountId); Str(w, name); Str(w, NameRules.Key(name));
                w.Write(createdMs); w.Write(createdMs); w.Write(0L); w.Write(1L); w.Write(0L);
                Str(w, ""); Str(w, "");
                w.Write(false); w.Write(false);
                if (sections != null)
                    foreach (KeyValuePair<string, string> kv in sections)
                    {
                        w.Write((byte)3);   // PutSection
                        Str(w, id); Str(w, kv.Key); Str(w, kv.Value); w.Write(1L);
                    }
            }, count);
        }

        public override void InjectStage1Section(string characterId, string section, string text)
        {
            AppendFrame((w, n) =>
            {
                w.Write((byte)3);
                Str(w, characterId); Str(w, section); Str(w, text); w.Write(1L);
            }, 1);
        }

        public override void Dispose() => Stage1Fixtures.DeleteQuietly(Parent);
    }

    internal abstract class VerifySqlEnv : VerifyStage1Env
    {
        public SqlOptions Options;

        public DbConnection OpenRaw() => Raw();

        protected DbConnection Raw()
        {
            DbProviderFactory f = SqlCharacterDatabase.FindDriver(Options.Dialect, out _);
            DbConnection c = f.CreateConnection();
            c.ConnectionString = Options.ConnectionString;
            c.Open();
            if (Options.Dialect == SqlDialectKind.Sqlite)
                using (DbCommand p = c.CreateCommand())
                {
                    p.CommandText = "PRAGMA busy_timeout=10000";
                    p.ExecuteNonQuery();
                }
            return c;
        }

        public void Sql(string sql, params object[] kv)
        {
            using (DbConnection c = Raw())
            using (DbCommand cmd = c.CreateCommand())
            {
                cmd.CommandText = sql;
                for (int i = 0; i < kv.Length; i += 2)
                {
                    DbParameter p = cmd.CreateParameter();
                    p.ParameterName = "@" + (string)kv[i];
                    p.Value = kv[i + 1];
                    cmd.Parameters.Add(p);
                }
                cmd.ExecuteNonQuery();
            }
        }

        public object Scalar(string sql)
        {
            using (DbConnection c = Raw())
            using (DbCommand cmd = c.CreateCommand())
            {
                cmd.CommandText = sql;
                return cmd.ExecuteScalar();
            }
        }

        public override MigrationReport Migrate(Action<string> step = null, IBackupStrategy backup = null)
            => DatabaseMigrator.MigrateSql(Options, new MigrateOptions { Backup = backup ?? new FakeBackup(), Step = step, Clock = () => MigrationClock });

        public override IHubDatabase OpenV2() => new SqlCharacterDatabase(Options);

        public override void InjectStage1Character(string id, string accountId, string name, long createdMs, IDictionary<string, string> sections)
        {
            Sql("INSERT INTO sm_characters (id, account_id, name, name_key, created_ms, last_played_ms, version) VALUES (@id, @a, @n, @k, @c, @c, 1)",
                "id", id, "a", accountId, "n", name, "k", NameRules.Key(name), "c", createdMs);
            if (sections != null)
                foreach (KeyValuePair<string, string> kv in sections)
                    InjectStage1Section(id, kv.Key, kv.Value);
        }

        public override void InjectStage1Section(string characterId, string section, string text)
        {
            Sql("DELETE FROM sm_character_sections WHERE character_id = @c AND name = @n", "c", characterId, "n", section);
            Sql("INSERT INTO sm_character_sections (character_id, name, data, version) VALUES (@c, @n, @d, 1)", "c", characterId, "n", section, "d", text);
        }
    }

    internal sealed class VerifySqliteEnv : VerifySqlEnv
    {
        private readonly string dir;

        public VerifySqliteEnv()
        {
            if (!SqlCharacterDatabase.IsDriverAvailable(SqlDialectKind.Sqlite))
                Assert.Ignore("No SQLite driver is installed.");
            dir = Stage1Fixtures.TempDir("vsqlite");
            string file = Path.Combine(dir, "characters.db");
            File.Copy(Path.Combine(Stage1Fixtures.Dir(), "sqlite", "characters.db"), file);
            Options = new SqlOptions { Dialect = SqlDialectKind.Sqlite, ConnectionString = "Data Source=" + file + ";Pooling=False" };
            M = Stage1Fixtures.Load("sqlite");
        }

        public override string Name => "sqlite";

        public override void Dispose()
        {
            try
            {
                Type t = Type.GetType("Microsoft.Data.Sqlite.SqliteConnection, Microsoft.Data.Sqlite", false);
                t?.GetMethod("ClearAllPools")?.Invoke(null, null);
            }
            catch (Exception) { }
            Stage1Fixtures.DeleteQuietly(dir);
        }
    }

    internal sealed class VerifyPostgresEnv : VerifySqlEnv
    {
        public VerifyPostgresEnv()
        {
            string cs = Environment.GetEnvironmentVariable("SM_TEST_POSTGRES");
            if (string.IsNullOrEmpty(cs) || !SqlCharacterDatabase.IsDriverAvailable(SqlDialectKind.PostgreSql))
                Assert.Ignore("Set SM_TEST_POSTGRES to run the PostgreSQL verification.");
            Options = new SqlOptions { Dialect = SqlDialectKind.PostgreSql, ConnectionString = cs + ";Pooling=false" };
            SqlCharacterDatabase.DropAll(Options);
            using (DbConnection c = Raw())
                foreach (string statement in PostgresMigrationTests.Statements(File.ReadAllText(Path.Combine(Stage1Fixtures.Dir(), "postgres", "stage1.sql"), Encoding.UTF8)))
                    using (DbCommand cmd = c.CreateCommand())
                    {
                        cmd.CommandText = statement;
                        cmd.ExecuteNonQuery();
                    }
            M = Stage1Fixtures.Load("postgres");
        }

        public override string Name => "postgres";

        public override void Dispose() { }
    }

    // =====================================================================================================================================
    /// <summary>What a migrated Stage 1 database must be able to DO, not only to hold: the whole life of every Stage 1 character on the v2 code.</summary>
    [TestFixture]
    public class VerifyMigrationLifeTests
    {
        private static long T0(VerifyStage1Env e) => e.M.T0;

        [TestCaseSource(typeof(VerifyStage1Env), nameof(VerifyStage1Env.Names))]
        public void Verify_AMigratedStage1Character_CanBeRenewedSavedAndReleased_ByTheHostThatHeldIt(string provider)
        {
            using (VerifyStage1Env e = VerifyStage1Env.Create(provider))
            {
                Assert.IsTrue(e.Migrate().Success);
                using (IHubDatabase db = e.OpenV2())
                {
                    long t = T0(e) + 1000;
                    // Aria: a live lease of city-1 generation 1 (epoch 1): the node that held it before the upgrade keeps working
                    var aria = e.M.Char("aria");
                    var token = new LeaseToken(aria.Id, new HostRef("city-1", 1, "city"), aria.Epoch);
                    Assert.AreEqual(DbStatus.Ok, db.RenewLease(token, t, 45_000), "renew");
                    DbResult<long> saved = db.Save(token, aria.Version, new SaveSet { Nonce = "n-after-upgrade", Sections = { { "wallet", "{\"gold\":1}" } } }, t + 100, 45_000);
                    Assert.AreEqual(DbStatus.Ok, saved.Status, "save: " + saved);
                    Assert.AreEqual(DbStatus.Ok, db.Release(token, saved.Value, new SaveSet { Nonce = "n-final", Sections = { { "location", "{\"realm\":\"city\",\"x\":9}" } } }, t + 200), "release");
                    Assert.IsNull(db.GetCharacter(aria.Id).Lease, "released");
                    Assert.GreaterOrEqual(db.ListHistory(aria.Id, 10).Count, 1, "a release leaves a history row");
                    // Cleo: held by dungeon-1 generation 2 (accepted before the upgrade)
                    var cleo = e.M.Char("cleo");
                    var ct = new LeaseToken(cleo.Id, new HostRef("dungeon-1", 2, "dungeon:9"), cleo.Epoch);
                    DbResult<long> cs = db.Save(ct, cleo.Version, new SaveSet { Nonce = "c1", Sections = { { "wallet", "{\"gold\":2}" } } }, t + 300, 45_000);
                    Assert.AreEqual(DbStatus.Ok, cs.Status, "cleo save: " + cs);
                    Assert.AreEqual(DbStatus.Ok, db.Release(ct, cs.Value, null, t + 400), "cleo release");
                    Assert.IsTrue(db.CheckIntegrity().Ok, db.CheckIntegrity().ToString());
                }
            }
        }

        [TestCaseSource(typeof(VerifyStage1Env), nameof(VerifyStage1Env.Names))]
        public void Verify_AMigratedStage1Ticket_CanBeAbortedByItsSource_OrAcceptedByItsDestination_OrItsAcceptCanBeRepeated(string provider)
        {
            using (VerifyStage1Env e = VerifyStage1Env.Create(provider))
            {
                Assert.IsTrue(e.Migrate().Success);
                var bryn = e.M.Char("bryn");
                string ticket = bryn.Transfer.Split(':')[0];
                string bob = e.M.Acct("bob").Id;
                long t = T0(e) + 1000;
                using (IHubDatabase db = e.OpenV2())
                {
                    // the destination takes it, and an unanswered Accept that is repeated gets the same grant (the exactly-once rule, across the upgrade)
                    var dest = new HostRef("dungeon-1", 2, "dungeon:7");
                    DbResult<LeaseGrant> a1 = db.AcceptTransfer(bryn.Id, ticket, dest, t, 45_000);
                    Assert.AreEqual(DbStatus.Ok, a1.Status, a1.ToString());
                    DbResult<LeaseGrant> a2 = db.AcceptTransfer(bryn.Id, ticket, dest, t + 10, 45_000);
                    Assert.AreEqual(DbStatus.Ok, a2.Status, "a repeated accept: " + a2);
                    Assert.AreEqual(a1.Value.Token.Epoch, a2.Value.Token.Epoch, "the same epoch: it was not taken twice");
                    // Cleo's ticket was accepted BEFORE the upgrade: the destination may repeat that accept too
                    var cleo = e.M.Char("cleo");
                    DbResult<LeaseGrant> again = db.AcceptTransfer(cleo.Id, cleo.LastTransferId, new HostRef("dungeon-1", 2, "dungeon:9"), t, 45_000);
                    Assert.AreEqual(DbStatus.Ok, again.Status, "a repeated accept of a ticket the Stage 1 code consumed: " + again);
                    Assert.AreEqual(cleo.Epoch, again.Value.Token.Epoch, "no new epoch");
                    // and nobody else can claim it
                    Assert.AreNotEqual(DbStatus.Ok, db.AcceptTransfer(cleo.Id, cleo.LastTransferId, new HostRef("evil-1", 1, "dungeon:9"), t, 45_000).Status);
                }
                using (VerifyStage1Env e2 = VerifyStage1Env.Create(provider))
                {
                    Assert.IsTrue(e2.Migrate().Success);
                    using (IHubDatabase db = e2.OpenV2())
                    {
                        var src = new LeaseToken(bryn.Id, new HostRef("city-1", 1, "city"), bryn.Epoch);
                        DbResult<LeaseGrant> back = db.AbortTransfer(src, ticket, t, 45_000);
                        Assert.AreEqual(DbStatus.Ok, back.Status, "the source takes her back: " + back);
                        Assert.AreEqual(DbStatus.NotFound, db.AcceptTransfer(bryn.Id, ticket, new HostRef("dungeon-1", 2, "dungeon:7"), t + 5, 45_000).Status, "and the ticket is void");
                        Assert.IsTrue(db.CheckIntegrity().Ok, db.CheckIntegrity().ToString());
                    }
                }
            }
        }

        [TestCaseSource(typeof(VerifyStage1Env), nameof(VerifyStage1Env.Names))]
        public void Verify_ATradeAndAHandOff_OnMigratedCharacters_WriteHistoryAndStayConsistent(string provider)
        {
            using (VerifyStage1Env e = VerifyStage1Env.Create(provider))
            {
                Assert.IsTrue(e.Migrate().Success);
                using (IHubDatabase db = e.OpenV2())
                {
                    long t = T0(e) + 100_000;   // every Stage 1 lease has run out
                    string alice = e.M.Acct("alice").Id;
                    var host = new HostRef("city-9", db.RegisterHost("city-9", t), "city");
                    DbResult<LeaseGrant> zoe = db.AcquireLease(e.M.Char("zoe").Id, alice, host, t, 45_000);
                    DbResult<LeaseGrant> maria = db.AcquireLease(e.M.Char("maria").Id, alice, host, t, 45_000);
                    Assert.AreEqual(DbStatus.Ok, zoe.Status, zoe.ToString());
                    Assert.AreEqual(DbStatus.Ok, maria.Status, maria.ToString());
                    var items = new List<SaveItem>
                    {
                        new SaveItem { Token = zoe.Value.Token, ExpectedVersion = zoe.Value.Record.Version, Set = new SaveSet { Nonce = "t1", Sections = { { "wallet", "{\"gold\":0}" } } } },
                        new SaveItem { Token = maria.Value.Token, ExpectedVersion = maria.Value.Record.Version, Set = new SaveSet { Nonce = "t2", Sections = { { "wallet", "{\"gold\":42}" } } } },
                    };
                    DbResult<List<long>> trade = db.SaveMany(items, t + 10, 45_000);
                    Assert.AreEqual(DbStatus.Ok, trade.Status, trade.ToString());
                    Assert.GreaterOrEqual(db.ListHistory(e.M.Char("zoe").Id, 10).Count, 1);
                    Assert.GreaterOrEqual(db.ListHistory(e.M.Char("maria").Id, 10).Count, 1);
                    DbResult<TransferTicket> hand = db.BeginTransfer(zoe.Value.Token, trade.Value[0], new SaveSet { Nonce = "t3", Sections = { { "location", "{\"realm\":\"dungeon\"}" } } },
                        new HostRef("dungeon-1", 2, "dungeon:1"), t + 20, 60_000, null);
                    Assert.AreEqual(DbStatus.Ok, hand.Status, hand.ToString());
                    DbResult<LeaseGrant> acc = db.AcceptTransfer(e.M.Char("zoe").Id, hand.Value.TransferId, new HostRef("dungeon-1", 2, "dungeon:1"), t + 30, 45_000);
                    Assert.AreEqual(DbStatus.Ok, acc.Status, acc.ToString());
                    Assert.IsTrue(db.CheckIntegrity().Ok, db.CheckIntegrity().ToString());
                    // the whole history of the upgrade can be walked back: the pre-trade state exists as a NEW version after a restore
                    HistoryEntry first = db.ListHistory(e.M.Char("maria").Id, 10).Last();
                    Assert.IsNotNull(db.GetHistory(e.M.Char("maria").Id, first.Version), "a row written on the migrated data decodes");
                }
            }
        }

        [TestCaseSource(typeof(VerifyStage1Env), nameof(VerifyStage1Env.Names))]
        public void Verify_EveryStage1Account_CanStillLogIn_ThroughTheAccountService_AfterTheMigration(string provider)
        {
            using (VerifyStage1Env e = VerifyStage1Env.Create(provider))
            {
                Assert.IsTrue(e.Migrate().Success);
                using (IHubDatabase db = e.OpenV2())
                {
                    var svc = new AccountService(db);
                    foreach (var a in e.M.Accounts.Where(x => !x.Banned))
                    {
                        AccountResult r = svc.Login(a.Name, a.Password, "addr:" + a.Name);
                        Assert.IsTrue(r.Ok, a.Name + ": " + r.Message + " " + r.Reason);
                        Assert.AreEqual(a.Id, r.Account.Id);
                    }
                    AccountResult wrong = svc.Login("alice", "not-the-password", "addr:x");
                    Assert.IsFalse(wrong.Ok);
                    AccountResult banned = svc.Login("carol", "carol-pass-5", "addr:c");
                    Assert.IsFalse(banned.Ok, "a Stage 1 ban is still a ban");
                    // the login may upgrade the stored hash (600,000 iterations): the next login must work with whatever it wrote
                    Assert.IsTrue(svc.Login("alice", "alice-pass-5", "addr:alice2").Ok, "the second login, after any hash upgrade");
                    Assert.IsTrue(db.CheckIntegrity().Ok, db.CheckIntegrity().ToString());
                }
            }
        }
    }

    // =====================================================================================================================================
    /// <summary>The LocalFile migration killed twice, at any two steps, and the shapes a crash leaves in a log.</summary>
    [TestFixture]
    public class VerifyMigrationLocalFileCrashTests
    {
        private static readonly string[] Fixtures = { "lf-wal-only", "lf-snapshot-wal" };

        [TestCaseSource(nameof(Fixtures))]
        public void Verify_TwoKillsInARow_AtAnyTwoSteps_ThenAThirdRunFinishes_AndNothingIsLost(string fixture)
        {
            var names = new List<string>();
            using (VerifyStage1Env probe = VerifyStage1Env.Create(fixture))
                Assert.IsTrue(probe.Migrate(names.Add).Success);
            Assert.GreaterOrEqual(names.Count, 9);
            int runs = 0;
            for (int first = 0; first < names.Count; first++)
                for (int second = 0; second <= names.Count; second++)
                {
                    using (var e = (VerifyLocalFileEnv)VerifyStage1Env.Create(fixture))
                    {
                        string label = "kill #1 at " + first + " (" + names[first] + "), kill #2 at " + second + (second < names.Count ? " (" + names[second] + ")" : " (never)");
                        int n = 0;
                        Assert.Throws<MigrationKilled>(() => e.Migrate(step => { if (n++ == first) throw new MigrationKilled(step); }), label);
                        int m = 0;
                        try
                        {
                            e.Migrate(step => { if (m++ == second) throw new MigrationKilled(step); });
                        }
                        catch (MigrationKilled) { }
                        MigrationReport finish = e.Migrate();
                        Assert.IsTrue(finish.Success, label + ": " + finish);
                        using (LocalFileDatabase db = LocalFileDatabase.Open(e.Folder))
                        {
                            Stage1Fixtures.AssertEverythingIsThere(db, e.M, false);
                            Assert.IsTrue(db.CheckIntegrity().Ok, label + ": " + db.CheckIntegrity());
                            Assert.AreEqual(1, db.ReadAudit(500, null).Count(a => a.Kind == AuditKinds.DbMigrated), label + ": migrated exactly once");
                        }
                        // every backup that exists is a faithful copy of the ORIGINAL Stage 1 folder (a second run must never back up a half-migrated folder as a "v1" backup)
                        Dictionary<string, string> original = Stage1Fixtures.Fingerprint(Path.Combine(Stage1Fixtures.Dir(), e.Name.Substring("localfile/".Length)));
                        foreach (string backup in Stage1Fixtures.BackupsOf(e.Folder).Where(b => !b.EndsWith(".partial", StringComparison.Ordinal)))
                            Stage1Fixtures.AssertSame(original, Stage1Fixtures.Fingerprint(backup, true), label + ": the backup " + Path.GetFileName(backup));
                        runs++;
                    }
                }
            Assert.Greater(runs, 100);
        }

        private static string FreshV2WithTwoLogs(out string parent, out string accountId)
        {
            parent = Stage1Fixtures.TempDir("v2log");
            string folder = Path.Combine(parent, "Database");
            using (LocalFileDatabase d = LocalFileDatabase.Open(folder, new LocalFileOptions { FlushToDisk = false, CompactAtBytes = 1 }))
            {
                accountId = d.CreateAccount("dev", "hash", 1).Value.Id;   // compacted at once: a snapshot with everything, and a NEW (empty) log with a header
                d.Abandon();
            }
            return folder;
        }

        /// <summary>
        /// A power cut while the new log's 16-byte header is being written leaves a short or zero-filled file. Nothing can have been committed to a log whose header is not complete (the header is flushed
        /// before the first commit), so the database must open, with everything in its snapshot, and rewrite the header.
        /// </summary>
        [TestCase(0, TestName = "Verify_ALogWithNoBytes_IsEmpty")]
        [TestCase(1, TestName = "Verify_ALogWithOneByteOfItsHeader_IsEmpty")]
        [TestCase(3, TestName = "Verify_ALogWithThreeBytesOfItsHeader_IsEmpty")]
        [TestCase(4, TestName = "Verify_ALogWithOnlyItsMagic_IsEmpty")]
        [TestCase(9, TestName = "Verify_ALogWithHalfAHeader_IsEmpty")]
        [TestCase(15, TestName = "Verify_ALogWithAllButTheLastHeaderByte_IsEmpty")]
        public void Verify_ALogWhoseHeaderWasCutShort_OpensEmpty_NotCorrupt(int keep)
        {
            string folder = FreshV2WithTwoLogs(out string parent, out string accountId);
            try
            {
                string wal = Directory.GetFiles(folder, "wal-*.log").Single();
                byte[] head = File.ReadAllBytes(wal);
                Assert.GreaterOrEqual(head.Length, 16);
                File.WriteAllBytes(wal, head.Take(keep).ToArray());
                using (LocalFileDatabase d = LocalFileDatabase.Open(folder))
                {
                    Assert.AreEqual(accountId, d.FindAccountByName("dev").Id, "everything is in the snapshot");
                    Assert.AreEqual(DbStatus.Ok, d.CreateAccount("dev2", "hash", 2).Status, "and the log is usable again");
                }
            }
            finally
            {
                Stage1Fixtures.DeleteQuietly(parent);
            }
        }

        [TestCase(16, TestName = "Verify_ALogOfSixteenZeroBytes_IsEmpty")]
        [TestCase(4096, TestName = "Verify_ALogOfOneZeroFilledBlock_IsEmpty")]
        public void Verify_AZeroFilledLog_ThatANewFileMayBecomeAfterAPowerCut_OpensEmpty_NotCorrupt(int length)
        {
            string folder = FreshV2WithTwoLogs(out string parent, out string accountId);
            try
            {
                string wal = Directory.GetFiles(folder, "wal-*.log").Single();
                File.WriteAllBytes(wal, new byte[length]);
                using (LocalFileDatabase d = LocalFileDatabase.Open(folder))
                {
                    Assert.AreEqual(accountId, d.FindAccountByName("dev").Id);
                    Assert.AreEqual(DbStatus.Ok, d.CreateAccount("dev2", "hash", 2).Status);
                }
            }
            finally
            {
                Stage1Fixtures.DeleteQuietly(parent);
            }
        }

        /// <summary>A Stage 1 folder with a damaged snapshot or a zero-length one: refused, never read as "empty", never migrated, nothing created.</summary>
        [TestCase(0, TestName = "Verify_AZeroLengthStage1Snapshot_IsRefused_NotTreatedAsAnEmptyDatabase")]
        [TestCase(7, TestName = "Verify_ASevenByteStage1Snapshot_IsRefused_NotTreatedAsAnEmptyDatabase")]
        [TestCase(23, TestName = "Verify_ATwentyThreeByteStage1Snapshot_IsRefused_NotTreatedAsAnEmptyDatabase")]
        public void Verify_ATruncatedSnapshot_IsRefused_AndNoBackupIsMadeOfIt(int keep)
        {
            using (var e = (VerifyLocalFileEnv)VerifyStage1Env.Create("lf-snapshot-wal"))
            {
                string snapshot = Path.Combine(e.Folder, "snapshot.bin");
                File.WriteAllBytes(snapshot, File.ReadAllBytes(snapshot).Take(keep).ToArray());
                Dictionary<string, string> before = Stage1Fixtures.Fingerprint(e.Folder);
                MigrationCheck check = DatabaseMigrator.CheckLocalFile(e.Folder);
                Assert.AreEqual(MigrationState.Unreadable, check.State, check.ToString());
                Assert.IsFalse(e.Migrate().Success);
                Assert.Throws<DbCorruptException>(() => LocalFileDatabase.Open(e.Folder));
                Stage1Fixtures.AssertSame(before, Stage1Fixtures.Fingerprint(e.Folder), "nothing changed");
                Assert.AreEqual(0, Stage1Fixtures.BackupsOf(e.Folder).Count());
            }
        }

        [Test]
        public void Verify_AStage1Process_ThatHoldsTheFolder_StopsTheMigration_BeforeAnyBackupOrWrite()
        {
            using (var e = (VerifyLocalFileEnv)VerifyStage1Env.Create("lf-snapshot-wal"))
            {
                Dictionary<string, string> before = Stage1Fixtures.Fingerprint(e.Folder);
                // exactly what the Stage 1 code does to claim a folder
                using (var stage1Lock = new FileStream(Path.Combine(e.Folder, "db.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
                {
                    stage1Lock.Lock(0, 1);
                    MigrationReport r = e.Migrate();
                    Assert.IsFalse(r.Success, "a running Stage 1 server owns the folder: " + r);
                    Assert.AreEqual(0, Stage1Fixtures.BackupsOf(e.Folder).Count(), "no backup of a folder somebody is writing");
                    Stage1Fixtures.AssertSame(before, Stage1Fixtures.Fingerprint(e.Folder), "and nothing written");
                }
                Assert.IsTrue(e.Migrate().Success, "the lock released, it migrates");
            }
        }

        [Test]
        public void Verify_AFolderNamedWithATrailingSeparatorOrADotSegment_IsBackedUpNextToItself()
        {
            using (var e = (VerifyLocalFileEnv)VerifyStage1Env.Create("lf-wal-only"))
            {
                string odd = e.Folder + Path.DirectorySeparatorChar + "." + Path.DirectorySeparatorChar;
                MigrationReport r = DatabaseMigrator.MigrateLocalFile(odd, new MigrateOptions { Clock = () => VerifyStage1Env.MigrationClock });
                Assert.IsTrue(r.Success, r.ToString());
                Assert.AreEqual(Path.GetFullPath(e.Parent), Path.GetDirectoryName(r.BackupLocation), "the backup is a sibling of the Database folder, not inside it or anywhere else");
                Assert.IsFalse(Directory.GetDirectories(e.Folder).Any(), "no folder was made inside the database folder");
            }
        }

        [Test]
        public void Verify_TwoMigrationsInTheSameSecond_NeverOverwriteABackup()
        {
            using (var e = (VerifyLocalFileEnv)VerifyStage1Env.Create("lf-wal-only"))
            {
                // the first run is killed just before the commit point: a backup exists, the folder is still Stage 1
                int n = 0;
                var names = new List<string>();
                using (var probe = VerifyStage1Env.Create("lf-wal-only"))
                    probe.Migrate(names.Add);
                int kill = names.IndexOf("snapshot.tmp.written");
                Assert.Throws<MigrationKilled>(() => e.Migrate(step => { if (n++ == kill) throw new MigrationKilled(step); }));
                string firstBackup = Stage1Fixtures.BackupsOf(e.Folder).Single();
                string marker = Path.Combine(firstBackup, "MARKER");
                File.WriteAllText(marker, "the first backup");
                Assert.IsTrue(e.Migrate().Success);
                Assert.AreEqual(2, Stage1Fixtures.BackupsOf(e.Folder).Count(), "the same clock reading: a second folder, never the first one reused");
                Assert.IsTrue(File.Exists(marker), "the first backup was not touched");
            }
        }
    }

    // =====================================================================================================================================
    /// <summary>Stage 1 data that the v2 rules would not have let in: very large sections, names of the old alphabet, look-alikes.</summary>
    [TestFixture]
    public class VerifyMigrationOldDataTests
    {
        /// <summary>
        /// Stage 1 allowed a section of 2,000,000 characters; v2 caps it at 256 KiB. The migration KEEPS such a section (nothing lost) - but the character must not become unsaveable without anybody being told:
        /// either a save that does not GROW the oversize section still works (grandfathering), or the migration says which characters the new caps will refuse.
        /// </summary>
        [TestCaseSource(typeof(VerifyStage1Env), nameof(VerifyStage1Env.Names))]
        public void Verify_ACharacterWithAStage1SectionOverTheNewCap_IsNotSilentlyMadeUnsaveable(string provider)
        {
            using (VerifyStage1Env e = VerifyStage1Env.Create(provider))
            {
                var aria = e.M.Char("aria");
                string big = "{\"slots\":\"" + new string('x', 300_000) + "\"}";   // 300,000 chars: fine for Stage 1 (2,000,000), 17% over the v2 cap
                e.InjectStage1Section(aria.Id, "inventory", big);
                MigrationReport report = e.Migrate();
                Assert.IsTrue(report.Success, report.ToString());
                using (IHubDatabase db = e.OpenV2())
                {
                    Assert.AreEqual(big, db.GetCharacter(aria.Id).Section("inventory"), "nothing was lost: the section is there byte for byte");
                    // did the MIGRATION say anything about it? (its report, its integrity check, or the audit lines it wrote itself: the ones stamped with its own clock)
                    string said = report.ToString() + " " + (report.Integrity != null ? report.Integrity.ToString() : "") + " " + string.Join(" ",
                        db.ReadAudit(1000, null).Where(a => a.AtMs == VerifyStage1Env.MigrationClock).Select(a => a.Kind + " " + a.CharacterId + " " + a.Detail));
                    bool told = said.IndexOf(aria.Id, StringComparison.Ordinal) >= 0 || said.IndexOf("inventory", StringComparison.OrdinalIgnoreCase) >= 0
                                || said.IndexOf("too large", StringComparison.OrdinalIgnoreCase) >= 0 || said.IndexOf("over the cap", StringComparison.OrdinalIgnoreCase) >= 0 || said.IndexOf("oversize", StringComparison.OrdinalIgnoreCase) >= 0;
                    long t = e.M.T0 + 1000;
                    var token = new LeaseToken(aria.Id, new HostRef("city-1", 1, "city"), aria.Epoch);
                    // the player picks up a potion: the game writes the inventory again, a little SMALLER than before
                    string smaller = big.Substring(0, big.Length - 10) + "\"}";
                    DbResult<long> save = db.Save(token, aria.Version, new SaveSet { Nonce = "inv", Sections = { { "inventory", smaller } } }, t, 45_000);
                    bool saveWorks = save.Status == DbStatus.Ok;
                    TestContext.Progress.WriteLine("[" + provider + "] oversize save status=" + save.Status + " saveWorks=" + saveWorks + " told=" + told + " said=" + said);
                    Assert.IsTrue(saveWorks || told,
                        "the save of a section the player made SMALLER was refused (" + save.Status + ") and the migration said nothing about it: the character cannot be saved, and the operator learns it from player complaints. report: " + report);
                    // and the logout (the last save) must not lose the session either
                    DbStatus release = db.Release(token, db.GetCharacter(aria.Id).Version, new SaveSet { Nonce = "bye", Sections = { { "inventory", smaller }, { "wallet", "{\"gold\":5}" } } }, t + 10);
                    Assert.IsTrue(release == DbStatus.Ok || told, "the release (logout) of the same character: " + release);
                }
            }
        }

        // ---- names
        private static string C(int codePoint) => char.ConvertFromUtf32(codePoint);

        private static readonly Func<string[]> LookAlikeNames = () => new[]
        {
            "Alice", "Ale" + C(0x0430) + "x",                           // (Cyrillic a)
            C(0xFF21) + "lice", C(0xFF21) + C(0xFF2C) + C(0xFF29) + C(0xFF23) + C(0xFF25),   // fullwidth Latin
            C(0x0131) + "stanbul", "Istanbul", "Ista" + C(0x0147) + "bul",
            "Caf" + C(0x00E9), "Cafe", "Caf" + C(0x00C9),
            "0ld Hero", "Old Hero",                                      // the deleted character's name: free to take
            C(0xFDFA),                                                   // one letter whose compatibility form is eighteen
            "Hero" + C(0x0663), "Hero3",
            "A" + C(0x02B0) + "ria", "Aria2",
            "_Zed_", "Zed",
            "Ann" + C(0x2019) + "e", "Ann'e",
        };

        [TestCaseSource(typeof(VerifyStage1Env), nameof(VerifyStage1Env.Names))]
        public void Verify_LookAlikeAndOldAlphabetNames_NeverFailTheMigration_NeverLoseACharacter_AndKeysStayUnique(string provider)
        {
            using (VerifyStage1Env e = VerifyStage1Env.Create(provider))
            {
                string bob = e.M.Acct("bob").Id;
                var injected = new List<(string id, string name)>();
                long created = e.M.T0 + 5000;
                var seenStage1Keys = new HashSet<string>(e.M.Characters.Where(c => !c.Deleted).Select(c => NameRules.Key(c.Name)), StringComparer.Ordinal);
                foreach (string name in LookAlikeNames())
                {
                    if (!seenStage1Keys.Add(NameRules.Key(name)))
                        continue;   // the Stage 1 unique index would have refused it
                    string id = VerifyStage1Env.NewId();
                    e.InjectStage1Character(id, bob, name, created++, new Dictionary<string, string> { { "card", "x" } });
                    injected.Add((id, name));
                }
                MigrationReport report = e.Migrate();
                Assert.IsTrue(report.Success, report.ToString());
                Assert.IsTrue(report.Integrity.Ok, report.Integrity.ToString());
                using (IHubDatabase db = e.OpenV2())
                {
                    var keys = new Dictionary<string, string>(StringComparer.Ordinal);
                    foreach (var (id, name) in injected.Select(x => (x.id, x.name)).Concat(e.M.Characters.Where(c => !c.Deleted).Select(c => (c.Id, c.Name))))
                    {
                        CharacterRecord r = db.GetCharacter(id);
                        Assert.IsNotNull(r, "lost: '" + name + "'");
                        Assert.AreEqual(name, r.Name, "the name was not rewritten");
                        Assert.IsFalse(keys.TryGetValue(r.NameKey, out string other), "'" + name + "' and " + other + " share the key '" + r.NameKey + "'");
                        keys[r.NameKey] = name;
                    }
                    int losers = report.NameCollisions.Count;
                    Assert.Greater(losers, 6, "a good many of these are the same name to the skeleton: " + string.Join("; ", report.NameCollisions.Select(c => c.Name + "~" + c.WinnerName)));
                    // every look-alike finds the character that kept the name, never nothing and never a second one
                    foreach (NameCollision col in report.NameCollisions)
                    {
                        CharacterRecord found = db.FindCharacterByName(col.Name);
                        Assert.IsNotNull(found, "'" + col.Name + "' finds nobody");
                        Assert.AreEqual(col.WinnerId, found.Id, "'" + col.Name + "' finds the first character of that name");
                    }
                    Assert.AreEqual(DbStatus.Exists, db.CreateCharacter(e.M.Acct("dave").Id, "Old Hero", null, 0, e.M.T0 + 9000).Status, "the name is taken (by 0ld Hero) now");
                }
            }
        }

        [TestCaseSource(typeof(VerifyStage1Env), nameof(VerifyStage1Env.Names))]
        public void Verify_AHundredRandomStage1Names_MigrateWithoutLossOrDuplicateKeys_ForSeveralSeeds(string provider)
        {
            for (int seed = 1; seed <= 3; seed++)
            {
                using (VerifyStage1Env e = VerifyStage1Env.Create(provider))
                {
                    var rng = new Random(seed * 7919);
                    string[] alphabet =
                    {
                        "a", "b", "c", "e", "i", "l", "o", "p", "s", "x", "A", "B", "E", "I", "O", "0", "1", "3", "-", "'", " ", "m", "n", "h",
                        C(0x0430), C(0x0435), C(0x043E), C(0x0440), C(0x0441), C(0x0456), C(0x0391), C(0x03BF), C(0x03B9), C(0x0131), C(0x00E9), C(0x00EB), C(0x0142), C(0xFF41), C(0xFF21), C(0x0663), C(0x00DF), C(0x00E6),
                    };
                    string bob = e.M.Acct("bob").Id;
                    var seen = new HashSet<string>(e.M.Characters.Where(c => !c.Deleted).Select(c => NameRules.Key(c.Name)), StringComparer.Ordinal);
                    var injected = new List<(string id, string name)>();
                    long created = e.M.T0 + 5000;
                    for (int i = 0; i < 100; i++)
                    {
                        int len = 2 + rng.Next(8);
                        var sb = new StringBuilder();
                        for (int k = 0; k < len; k++)
                            sb.Append(alphabet[rng.Next(alphabet.Length)]);
                        string name = sb.ToString().Trim();
                        if (name.Length < 2 || name.Contains("  ") || !seen.Add(NameRules.Key(name)))
                            continue;
                        string id = VerifyStage1Env.NewId();
                        e.InjectStage1Character(id, bob, name, created++, null);
                        injected.Add((id, name));
                    }
                    MigrationReport report = e.Migrate();
                    string why = "seed " + seed + " (" + provider + ")";
                    Assert.IsTrue(report.Success, why + ": " + report);
                    Assert.IsTrue(report.Integrity.Ok, why + ": " + report.Integrity);
                    using (IHubDatabase db = e.OpenV2())
                    {
                        var keys = new HashSet<string>(StringComparer.Ordinal);
                        foreach (var (id, name) in injected)
                        {
                            CharacterRecord r = db.GetCharacter(id);
                            Assert.IsNotNull(r, why + ": lost '" + name + "'");
                            Assert.AreEqual(name, r.Name, why);
                            Assert.IsTrue(keys.Add(r.NameKey), why + ": a shared key '" + r.NameKey + "' (" + name + ")");
                        }
                        // re-running the check on the migrated database finds the same answer
                        Assert.IsTrue(db.CheckIntegrity().Ok, why);
                    }
                    Assert.IsTrue(e.Migrate().Skipped, why + ": a second migration does nothing");
                }
            }
        }
    }

    // =====================================================================================================================================
    /// <summary>The SQL migration: concurrent migrators, the order of backup and lock, the real backup tools.</summary>
    [TestFixture]
    public class VerifyMigrationSqlTests
    {
        private static readonly string[] SqlNames = { "sqlite", "postgres" };

        /// <summary>
        /// Migrator A looks, sees schema 1, and is slow to start its backup; migrator B migrates the whole database meanwhile. A's backup is then a copy of a SCHEMA 2 database that is named and recorded as the
        /// pre-migration ("v1") backup: an operator who restores it "to roll back" restores the new schema. Whatever a migrator calls its backup must be of the schema 1 database.
        /// </summary>
        [TestCaseSource(nameof(SqlNames))]
        public void Verify_ABackupCalledV1_IsNeverTakenOfADatabaseAnotherMigratorAlreadyUpgraded(string provider)
        {
            using (var e = (VerifySqlEnv)VerifyStage1Env.Create(provider))
            {
                var backupA = new FakeBackup();
                var backupB = new FakeBackup();
                using (var atBackup = new ManualResetEventSlim())
                using (var release = new ManualResetEventSlim())
                {
                    Task<MigrationReport> a = Task.Run(() => e.Migrate(step =>
                    {
                        if (step == "backup.begin")
                        {
                            atBackup.Set();
                            release.Wait(60_000);
                        }
                    }, backupA));
                    Assert.IsTrue(atBackup.Wait(60_000), "A reached its backup");
                    MigrationReport b = e.Migrate(null, backupB);
                    Assert.IsTrue(b.Success, b.ToString());
                    Assert.AreEqual("1", backupB.LastSchemaVersionSeen);
                    release.Set();
                    Assert.IsTrue(a.Wait(120_000));
                    MigrationReport ra = a.Result;
                    Assert.IsTrue(ra.Success, ra.ToString());
                    if (backupA.Calls > 0)
                        Assert.AreEqual("1", backupA.LastSchemaVersionSeen,
                            "migrator A took its 'pre-migration' backup of a database that was already schema " + backupA.LastSchemaVersionSeen + " (B had finished); its report records it as the backup: '" + ra.BackupLocation + "'");
                }
            }
        }

        [TestCaseSource(nameof(SqlNames))]
        public void Verify_TwoMigratorsAndAServerStart_InManyInterleavings_LeaveOneMigration_AndAConsistentDatabase(string provider)
        {
            for (int round = 0; round < 8; round++)
            {
                using (var e = (VerifySqlEnv)VerifyStage1Env.Create(provider))
                {
                    var start = new Barrier(3);
                    var reports = new MigrationReport[2];
                    var serverOutcome = new string[1];
                    int spin = round * 37;
                    Task[] tasks =
                    {
                        Task.Run(() => { start.SignalAndWait(); reports[0] = e.Migrate(); }),
                        Task.Run(() => { start.SignalAndWait(); Thread.SpinWait(spin * 1000); reports[1] = e.Migrate(); }),
                        Task.Run(() =>
                        {
                            start.SignalAndWait();
                            Thread.SpinWait(spin * 500);
                            try
                            {
                                using (e.OpenV2()) { serverOutcome[0] = "opened"; }   // a v2 server starting meanwhile: CreateSchema is ON by default
                            }
                            catch (DbSchemaException x) { serverOutcome[0] = "refused: " + x.Message; }
                            catch (Exception x) { serverOutcome[0] = "ERROR " + x.GetType().Name + ": " + x.Message; }
                        }),
                    };
                    Assert.IsTrue(Task.WaitAll(tasks, 180_000), "round " + round + ": finished");
                    string label = "round " + round + " (" + provider + ")";
                    Assert.IsTrue(reports[0].Success, label + ": " + reports[0]);
                    Assert.IsTrue(reports[1].Success, label + ": " + reports[1]);
                    Assert.AreEqual(1, reports.Count(r => !r.Skipped), label + ": exactly one did the work");
                    Assert.IsTrue(serverOutcome[0] == "opened" || serverOutcome[0].StartsWith("refused", StringComparison.Ordinal), label + ": the server start: " + serverOutcome[0]);
                    using (IHubDatabase db = e.OpenV2())
                    {
                        Stage1Fixtures.AssertEverythingIsThere(db, e.M, false);
                        Assert.IsTrue(db.CheckIntegrity().Ok, label + ": " + db.CheckIntegrity());
                        Assert.AreEqual(1, db.ReadAudit(500, null).Count(a => a.Kind == AuditKinds.DbMigrated), label + ": migrated once");
                    }
                }
            }
        }

        [Test]
        public void Verify_ThePgDumpTimeout_IsEnforced_EvenWhenPgDumpSaysNothing()
        {
            if (Environment.OSVersion.Platform != PlatformID.Unix)
                Assert.Ignore("a shell script stands in for pg_dump");
            string dir = Stage1Fixtures.TempDir("fakedump");
            try
            {
                string fake = Path.Combine(dir, "pg_dump");
                File.WriteAllText(fake, "#!/bin/sh\nsleep 25\n");   // pg_dump waiting for a table lock: it neither writes nor exits
                using (var chmod = Process.Start(new ProcessStartInfo("chmod", "+x \"" + fake + "\"") { UseShellExecute = false }))
                    chmod.WaitForExit();
                var backup = new PgDumpBackup(Path.Combine(dir, "out"), fake, 1500);
                var sw = Stopwatch.StartNew();
                BackupResult r = backup.Backup(new BackupRequest { Dialect = SqlDialectKind.PostgreSql, ConnectionString = "Host=127.0.0.1;Port=5432;Username=u;Password=p;Database=d", NowMs = 1_800_000_000_000L });
                sw.Stop();
                Assert.IsFalse(r.Ok);
                Assert.Less(sw.ElapsedMilliseconds, 12_000, "the timeout was 1.5 s; pg_dump (a hung one) held the migration for " + sw.ElapsedMilliseconds + " ms: the ReadToEnd of its stderr comes BEFORE the timed wait");
            }
            finally
            {
                Stage1Fixtures.DeleteQuietly(dir);
            }
        }

        [Test]
        public void Verify_ThePgDumpBackup_RestoresToAStage1Database_ThatMigratesAgain_AndEverythingIsThere()
        {
            string cs = Environment.GetEnvironmentVariable("SM_TEST_POSTGRES");
            if (string.IsNullOrEmpty(cs) || !SqlCharacterDatabase.IsDriverAvailable(SqlDialectKind.PostgreSql))
                Assert.Ignore("PostgreSQL is not configured");
            string dir = Stage1Fixtures.TempDir("restore");
            string restored = "smrestore_vmig_" + Guid.NewGuid().ToString("N").Substring(0, 8);
            var kv = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string part in cs.Split(';'))
            {
                int eq = part.IndexOf('=');
                if (eq > 0)
                    kv[part.Substring(0, eq).Trim()] = part.Substring(eq + 1).Trim();
            }
            try
            {
                using (var e = (VerifyPostgresEnv)VerifyStage1Env.Create("postgres"))
                {
                    MigrationReport report = e.Migrate(null, new PgDumpBackup(dir));
                    Assert.IsTrue(report.Success, report.ToString());
                    Assert.IsTrue(File.Exists(report.BackupLocation), report.BackupLocation);
                    try
                    {
                        e.Sql("CREATE DATABASE " + restored);
                    }
                    catch (Exception x)
                    {
                        Assert.Ignore("the test role may not create databases: " + x.Message);
                    }
                    var psi = new ProcessStartInfo("pg_restore", "--no-owner -h " + kv["Host"] + " -p " + kv["Port"] + " -U " + kv["Username"] + " -d " + restored + " \"" + report.BackupLocation + "\"")
                    { UseShellExecute = false, RedirectStandardError = true };
                    psi.EnvironmentVariables["PGPASSWORD"] = kv["Password"];
                    Process restore;
                    try
                    {
                        restore = Process.Start(psi);
                    }
                    catch (Exception x)
                    {
                        e.Sql("DROP DATABASE IF EXISTS " + restored);
                        Assert.Ignore("pg_restore is not installed: " + x.Message);
                        return;
                    }
                    using (restore)
                    {
                        string err = restore.StandardError.ReadToEnd();
                        restore.WaitForExit(120_000);
                        Assert.AreEqual(0, restore.ExitCode, "pg_restore: " + err);
                    }
                    var restoredOptions = new SqlOptions { Dialect = SqlDialectKind.PostgreSql, ConnectionString = cs.Replace("Database=" + kv["Database"], "Database=" + restored) + ";Pooling=false" };
                    MigrationCheck check = DatabaseMigrator.CheckSql(restoredOptions);
                    Assert.AreEqual(MigrationState.NeedsMigration, check.State, "the backup holds the SCHEMA 1 database: " + check);
                    Assert.AreEqual(4, check.Counts["accounts"]);
                    Assert.AreEqual(10, check.Counts["characters"]);
                    MigrationReport again = DatabaseMigrator.MigrateSql(restoredOptions, new MigrateOptions { Backup = new DeclaredBackup("test"), Clock = () => VerifyStage1Env.MigrationClock });
                    Assert.IsTrue(again.Success, again.ToString());
                    using (var db = new SqlCharacterDatabase(restoredOptions))
                        Stage1Fixtures.AssertEverythingIsThere(db, e.M, false);
                    SqlCharacterDatabase.DropAll(restoredOptions);
                    e.Sql("DROP DATABASE IF EXISTS " + restored);
                }
            }
            finally
            {
                Stage1Fixtures.DeleteQuietly(dir);
            }
        }

        /// <summary>A Stage 1 database whose version row is missing or unreadable is not "schema 1": nothing may be migrated blind.</summary>
        [TestCaseSource(nameof(SqlNames))]
        public void Verify_ADatabaseWithoutAUsableVersionRow_IsNotMigrated_AndNoBackupIsMade(string provider)
        {
            using (var e = (VerifySqlEnv)VerifyStage1Env.Create(provider))
            {
                e.Sql("UPDATE sm_meta SET value = 'banana' WHERE key = 'schema_version'");
                var backup = new FakeBackup();
                MigrationReport r = e.Migrate(null, backup);
                Assert.IsFalse(r.Success, r.ToString());
                Assert.AreEqual(0, backup.Calls);
                e.Sql("DELETE FROM sm_meta WHERE key = 'schema_version'");
                r = e.Migrate(null, backup);
                Assert.IsFalse(r.Success, r.ToString());
                Assert.AreEqual(0, backup.Calls);
                Assert.IsFalse(Convert.ToInt32(e.Scalar(provider == "postgres"
                    ? "SELECT COUNT(*) FROM information_schema.tables WHERE table_schema = current_schema() AND table_name = 'sm_devices'"
                    : "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'sm_devices'")) > 0, "no table of schema 2 was made");
            }
        }

        /// <summary>The migration is one transaction: a statement that fails in the MIDDLE (not a kill: an error) rolls everything back and the report says so; the next run, with the cause gone, succeeds.</summary>
        [TestCaseSource(nameof(SqlNames))]
        public void Verify_AFailureInTheMiddleOfTheMigration_RollsBackEverything_AndTheNextRunSucceeds(string provider)
        {
            using (var e = (VerifySqlEnv)VerifyStage1Env.Create(provider))
            {
                // an index of the name the migration wants, on a table the migration must not be able to index the same way: the CREATE INDEX of schema 2 fails
                string before = Convert.ToString(e.Scalar("SELECT COUNT(*) FROM sm_characters")) + "/" + Convert.ToString(e.Scalar("SELECT COUNT(*) FROM sm_accounts"));
                e.Sql(provider == "postgres" ? "CREATE TABLE sm_devices (x INTEGER)" : "CREATE TABLE sm_devices (x INTEGER)");   // schema 2's CREATE TABLE IF NOT EXISTS skips it, its later CREATE INDEX on token_hash/account_id fails
                MigrationReport failed = e.Migrate();
                Assert.IsFalse(failed.Success, failed.ToString());
                Assert.AreEqual("1", Convert.ToString(e.Scalar("SELECT value FROM sm_meta WHERE key = 'schema_version'")), "the version was not recorded");
                Assert.AreEqual(before, Convert.ToString(e.Scalar("SELECT COUNT(*) FROM sm_characters")) + "/" + Convert.ToString(e.Scalar("SELECT COUNT(*) FROM sm_accounts")));
                Assert.AreEqual(0, Convert.ToInt32(e.Scalar("SELECT COUNT(*) FROM sm_audit WHERE kind = '" + AuditKinds.DbMigrated + "'")), "nothing of the migration is left (not even its audit line)");
                // the column of schema 2 that the first statements added went away with the rollback (no half-migrated tables)
                bool hasIncarnation;
                try { e.Scalar("SELECT incarnation FROM sm_hosts LIMIT 1"); hasIncarnation = true; } catch (Exception) { hasIncarnation = false; }
                Assert.IsFalse(hasIncarnation, "the ALTER TABLEs were rolled back with the rest");
                e.Sql("DROP TABLE sm_devices");
                MigrationReport ok = e.Migrate();
                Assert.IsTrue(ok.Success, ok.ToString());
                using (IHubDatabase db = e.OpenV2())
                {
                    Stage1Fixtures.AssertEverythingIsThere(db, e.M, false);
                    Assert.IsTrue(db.CheckIntegrity().Ok);
                }
            }
        }
    }

    // =====================================================================================================================================
    /// <summary>Stage 1 password hashes and the operator tools, on migrated data.</summary>
    [TestFixture]
    public class VerifyMigrationAccountCompatTests
    {
        [TestCaseSource(typeof(VerifyStage1Env), nameof(VerifyStage1Env.Names))]
        public void Verify_WithAPepperConfigured_EveryStage1Account_StillLogsIn_AndTheHashIsUpgradedOnce(string provider)
        {
            using (VerifyStage1Env e = VerifyStage1Env.Create(provider))
            {
                Assert.IsTrue(e.Migrate().Success);
                using (IHubDatabase db = e.OpenV2())
                {
                    var pepper = new StaticPepper(new[] { Enumerable.Range(1, 32).Select(i => (byte)i).ToArray() });
                    var svc = new AccountService(db, null, new AccountPolicy { Pepper = pepper, RequirePepper = true, PasswordIterations = 1000 });
                    var alice = e.M.Acct("alice");
                    AccountResult first = svc.Login(alice.Name, alice.Password, "addr:1");
                    Assert.IsTrue(first.Ok, first.Message + " " + first.Reason);
                    string stored = db.GetAccount(alice.Id).PasswordHash;
                    StringAssert.StartsWith(PasswordHasher.SchemePepper + "$", stored, "the Stage 1 hash was replaced by a peppered one at the first login");
                    Assert.IsTrue(svc.Login(alice.Name, alice.Password, "addr:2").Ok, "and the peppered one works");
                    Assert.IsFalse(svc.Login(alice.Name, alice.Password + "!", "addr:3").Ok);
                    // an account that did not log in was wrapped when the service started (L1-F2: every Stage 1 hash is wrapped with the pepper, without its password)
                    var bob = e.M.Acct("bob");
                    string wrapped = db.GetAccount(bob.Id).PasswordHash;
                    StringAssert.StartsWith(PasswordHasher.SchemePepper + "$", wrapped, "a dormant Stage 1 account is wrapped with the pepper at the first start with one");
                    Assert.IsNull(PasswordHasher.WrapV1(wrapped, pepper), "(wrapping is idempotent: a wrapped hash is not wrapped again)");
                    Assert.IsTrue(PasswordHasher.Verify(bob.Password, wrapped, pepper), "the wrap of a Stage 1 hash verifies with the password");
                }
            }
        }

        /// <summary>Stage 1 verified a stored hash by deriving as many bytes as the stored hash has (it accepted 16 bytes or more); a hash imported from elsewhere in that shape must still verify.</summary>
        [Test]
        public void Verify_AStage1HashOfADifferentKeyLength_StillVerifies()
        {
            byte[] salt = Enumerable.Range(10, 16).Select(i => (byte)i).ToArray();
            foreach (int length in new[] { 16, 20, 24, 32, 48, 64 })
            {
                byte[] dk;
#pragma warning disable SYSLIB0060 // the constructor Stage 1 used (obsolete from .NET 10; the same bytes as Rfc2898DeriveBytes.Pbkdf2)
                using (var kdf = new System.Security.Cryptography.Rfc2898DeriveBytes(Encoding.UTF8.GetBytes("correct horse battery"), salt, 120_000, System.Security.Cryptography.HashAlgorithmName.SHA256))
                    dk = kdf.GetBytes(length);
#pragma warning restore SYSLIB0060
                string stored = "pbkdf2-sha256$120000$" + Convert.ToBase64String(salt) + "$" + Convert.ToBase64String(dk);
                Assert.IsTrue(PasswordHasher.Verify("correct horse battery", stored), "a Stage 1 hash with a " + length + "-byte key verified in Stage 1 (it derives as many bytes as are stored)");
                Assert.IsFalse(PasswordHasher.Verify("correct horse batterz", stored));
            }
        }

        [TestCaseSource(typeof(VerifyStage1Env), nameof(VerifyStage1Env.Names))]
        public void Verify_TheOperatorsTools_WorkOnMigratedData(string provider)
        {
            using (VerifyStage1Env e = VerifyStage1Env.Create(provider))
            {
                Assert.IsTrue(e.Migrate().Success);
                using (IHubDatabase db = e.OpenV2())
                {
                    long later = e.M.T0 + 40L * 24 * 3600 * 1000;
                    // the daily snapshot: a first history row for every character that has none (the Stage 1 data has no history at all)
                    BatchResult snap = db.SnapshotHistory(later, 1, 100);
                    Assert.Greater(snap.Count, 0, "the snapshot hook wrote rows for migrated characters");
                    // an operator restores a released character to its first history row: a NEW version, never a rewrite
                    var zoe = e.M.Char("zoe");
                    long before = db.GetCharacter(zoe.Id).Version;
                    HistoryEntry first = db.ListHistory(zoe.Id, 10).Last();
                    DbResult<long> restored = db.RestoreFromHistory(zoe.Id, first.Version, "operator", later);
                    Assert.AreEqual(DbStatus.Ok, restored.Status, restored.ToString());
                    Assert.Greater(restored.Value, before, "a new version");
                    Assert.AreEqual(Stage1Fixtures.Digest(db.GetCharacter(zoe.Id)), zoe.SectionsSha, "the sections are those the Stage 1 code had written");
                    // a character somebody holds cannot be restored under them
                    var aria = e.M.Char("aria");
                    DbResult<long> held = db.RestoreFromHistory(aria.Id, db.ListHistory(aria.Id, 10).Last().Version, "operator", e.M.T0 + 1000);
                    Assert.AreNotEqual(DbStatus.Ok, held.Status, "Aria's Stage 1 lease is live at that moment");
                    // the soft-deleted Old Hero is purged for good, the banned and the played accounts stay, Dave (never entered) goes
                    BatchResult gone = db.PurgeDeletedCharacters(30L * 24 * 3600 * 1000, later, 100);
                    Assert.AreEqual(1, gone.Count);
                    BatchResult accounts = db.PurgeNeverEnteredAccounts(30L * 24 * 3600 * 1000, later, 100);
                    Assert.AreEqual(1, accounts.Count, "only Dave never entered the world");
                    Assert.IsNull(db.FindAccountByName("dave"));
                    Assert.IsNotNull(db.FindAccountByName("carol"), "a banned account is never purged for being idle");
                    Assert.IsNotNull(db.FindAccountByName("alice"));
                    Assert.IsTrue(db.CheckIntegrity().Ok, db.CheckIntegrity().ToString());
                }
            }
        }
    }

    // =====================================================================================================================================
    /// <summary>The log of a schema 2 LocalFile database after a crash: every cut of the last frame, bit rot, and a torn frame whose payload holds data that looks like a frame.</summary>
    [TestFixture]
    public class VerifyMigrationLogTests
    {
        private static string NewFolder(out string parent)
        {
            parent = Stage1Fixtures.TempDir("vlog");
            return Path.Combine(parent, "Database");
        }

        [Test]
        public void Verify_ALogCutAtEveryByteOfItsLastFrame_OpensWithEveryEarlierCommit_AndNeverTheCutOne()
        {
            string folder = NewFolder(out string parent);
            try
            {
                long sizeBefore, sizeAfter;
                string wal;
                using (LocalFileDatabase d = LocalFileDatabase.Open(folder, new LocalFileOptions { FlushToDisk = false }))
                {
                    d.CreateAccount("first", "hash", 1);
                    wal = Directory.GetFiles(folder, "wal-*.log").Single();
                    sizeBefore = new FileInfo(wal).Length;
                    d.CreateAccount("second", "hash", 2);
                    sizeAfter = new FileInfo(wal).Length;
                    d.Abandon();
                }
                Assert.Greater(sizeAfter, sizeBefore);
                byte[] full = File.ReadAllBytes(wal);
                for (long cut = sizeBefore; cut < sizeAfter; cut++)
                {
                    File.WriteAllBytes(wal, full.Take((int)cut).ToArray());
                    using (LocalFileDatabase d = LocalFileDatabase.Open(folder, new LocalFileOptions { FlushToDisk = false }))
                    {
                        Assert.IsNotNull(d.FindAccountByName("first"), "cut at " + cut + ": the earlier commit is there");
                        Assert.IsNull(d.FindAccountByName("second"), "cut at " + cut + ": an unfinished write was never acknowledged and is not there");
                        Assert.AreEqual(DbStatus.Ok, d.CreateAccount("third", "hash", 3).Status, "cut at " + cut + ": and the log takes new commits");
                        d.Abandon();
                    }
                }
                File.WriteAllBytes(wal, full);
                using (LocalFileDatabase d = LocalFileDatabase.Open(folder))
                    Assert.IsNotNull(d.FindAccountByName("second"), "the whole log has both");
            }
            finally
            {
                Stage1Fixtures.DeleteQuietly(parent);
            }
        }

        [Test]
        public void Verify_ADamagedFrameInTheMiddleOfTheLog_RefusesToOpen_AndChangesNothing()
        {
            string folder = NewFolder(out string parent);
            try
            {
                using (LocalFileDatabase d = LocalFileDatabase.Open(folder, new LocalFileOptions { FlushToDisk = false }))
                {
                    for (int i = 0; i < 6; i++)
                        d.CreateAccount("acct" + i, "hash", i + 1);
                    d.Abandon();
                }
                string wal = Directory.GetFiles(folder, "wal-*.log").Single();
                byte[] bytes = File.ReadAllBytes(wal);
                bytes[16 + 20] ^= 0x55;   // inside the first frame's payload
                File.WriteAllBytes(wal, bytes);
                Dictionary<string, string> before = Stage1Fixtures.Fingerprint(folder);
                Assert.Throws<DbCorruptException>(() => LocalFileDatabase.Open(folder));
                Stage1Fixtures.AssertSame(before, Stage1Fixtures.Fingerprint(folder), "a refusal writes nothing (the damaged log is evidence)");
            }
            finally
            {
                Stage1Fixtures.DeleteQuietly(parent);
            }
        }

        private static uint Crc(byte[] data, int offset, int count)
        {
            uint c = 0xFFFFFFFFu;
            for (int i = offset; i < offset + count; i++)
            {
                uint x = (c ^ data[i]) & 0xFF;
                for (int k = 0; k < 8; k++)
                    x = (x & 1) != 0 ? 0xEDB88320u ^ (x >> 1) : x >> 1;
                c = x ^ (c >> 8);
            }
            return c ^ 0xFFFFFFFFu;
        }

        /// <summary>
        /// A write cut short is cut off when the database opens. But the check that tells a cut write from damage in the middle ("a valid frame further on") scans the cut tail for ANY byte run that
        /// looks like a valid frame: a section text is a player's data, and one that contains a (self-consistent) frame - magic, length, CRC are all computable by anybody - turns a harmless torn
        /// tail into "the log is damaged": the database refuses to open after the crash, until an operator moves the log aside (losing its commits).
        /// </summary>
        [Test]
        public void Verify_ATornTail_WhoseSurvivingPayloadContainsAnotherFrame_IsStillATornTail_NotCorruption()
        {
            string folder = NewFolder(out string parent);
            try
            {
                string wal;
                using (LocalFileDatabase d = LocalFileDatabase.Open(folder, new LocalFileOptions { FlushToDisk = false }))
                {
                    d.CreateAccount("first", "hash", 1);
                    wal = Directory.GetFiles(folder, "wal-*.log").Single();
                    d.Abandon();
                }
                // the frame a player's data could contain: magic "MSDB", length 4, a payload of an empty change list, and its CRC
                var payload = new byte[] { 0, 0, 0, 0 };
                var embedded = new byte[12 + 4];
                Buffer.BlockCopy(BitConverter.GetBytes(0x4D534442u), 0, embedded, 0, 4);
                Buffer.BlockCopy(BitConverter.GetBytes(4), 0, embedded, 4, 4);
                Buffer.BlockCopy(BitConverter.GetBytes(Crc(payload, 0, 4)), 0, embedded, 8, 4);
                Buffer.BlockCopy(payload, 0, embedded, 12, 4);
                // a big commit that was cut short: its header claims 10,000 bytes, 40 arrived, and they include the embedded frame
                var torn = new byte[12 + 8 + embedded.Length + 8];
                Buffer.BlockCopy(BitConverter.GetBytes(0x4D534442u), 0, torn, 0, 4);
                Buffer.BlockCopy(BitConverter.GetBytes(10_000), 0, torn, 4, 4);
                Buffer.BlockCopy(BitConverter.GetBytes(0xDEADBEEFu), 0, torn, 8, 4);
                Buffer.BlockCopy(embedded, 0, torn, 12 + 8, embedded.Length);
                using (var fs = new FileStream(wal, FileMode.Append, FileAccess.Write))
                    fs.Write(torn, 0, torn.Length);
                using (LocalFileDatabase d = LocalFileDatabase.Open(folder))
                {
                    Assert.IsNotNull(d.FindAccountByName("first"));
                    Assert.AreEqual(DbStatus.Ok, d.CreateAccount("second", "hash", 2).Status);
                }
            }
            finally
            {
                Stage1Fixtures.DeleteQuietly(parent);
            }
        }

        // ---- the quick local run
        [Test]
        public void Verify_TheQuickLocalRun_CreatesSchema2Directly_MakesNoBackup_NeedsNoMigration_AndAStage1ReaderRefusesItAtEveryMoment()
        {
            string folder = NewFolder(out string parent);
            try
            {
                var moments = new List<string>();
                var options = new LocalFileOptions { FlushToDisk = false, MigrationStep = moments.Add };
                using (LocalFileDatabase d = LocalFileDatabase.Open(folder, options))
                {
                    Assert.AreEqual(SchemaVersions.Current, d.GetSchemaVersion());
                    Assert.AreEqual(MigrationState.Current, DatabaseMigrator.CheckLocalFile(folder).State, "no migration step: it is current at once");
                    Assert.Throws<DbCorruptException>(() => Stage1LocalFileReader.Open(folder), "a Stage 1 build refuses it even before the first commit");
                    for (int i = 0; i < 40; i++)
                    {
                        long host = d.RegisterHost("main", 100 + i);
                        Assert.AreEqual(i + 1, host);
                        d.CreateAccount("dev" + i, "hash", 200 + i);
                        if (i % 9 == 0)
                            Assert.Throws<DbCorruptException>(() => Stage1LocalFileReader.Open(folder));
                    }
                    d.Abandon();
                }
                Assert.IsFalse(moments.Any(m => m.StartsWith("backup", StringComparison.Ordinal)), "a new database takes no backup: " + string.Join(",", moments));
                Assert.AreEqual(0, Directory.GetDirectories(parent).Count(x => x != folder), "and leaves no folder beside it");
                using (LocalFileDatabase d = LocalFileDatabase.Open(folder))
                {
                    Assert.IsNotNull(d.FindAccountByName("dev39"));
                    Assert.AreEqual(40, d.GetHost("main").Generation);
                }
                // zero-setup also means: the folder may not exist yet, and an empty folder is fine
                string deep = Path.Combine(parent, "a", "b", "c");
                using (LocalFileDatabase d = LocalFileDatabase.Open(deep))
                    Assert.AreEqual(DbStatus.Ok, d.CreateAccount("xyz", "hash", 1).Status);
                string empty = Path.Combine(parent, "empty");
                Directory.CreateDirectory(empty);
                using (LocalFileDatabase d = LocalFileDatabase.Open(empty))
                    Assert.AreEqual(DbStatus.Ok, d.CreateAccount("xyz", "hash", 1).Status);
            }
            finally
            {
                Stage1Fixtures.DeleteQuietly(parent);
            }
        }

        [TestCaseSource(typeof(VerifyStage1Env), nameof(VerifyStage1Env.Names))]
        public void Verify_TheLargestStage1Section_MigratesByteForByte(string provider)
        {
            using (VerifyStage1Env e = VerifyStage1Env.Create(provider))
            {
                var zoe = e.M.Char("zoe");
                var sb = new StringBuilder(2_000_000);
                var rng = new Random(5);
                while (sb.Length < 2_000_000)
                    sb.Append((char)('a' + rng.Next(26))).Append(rng.Next(7) == 0 ? "é中Ж" : "");
                string big = sb.ToString(0, 2_000_000);   // Stage 1's cap: 2,000,000 characters (a cut that may not fall inside a surrogate pair: there are none here)
                e.InjectStage1Section(zoe.Id, "knowledge", big);
                MigrationReport r = e.Migrate();
                Assert.IsTrue(r.Success, r.ToString());
                using (IHubDatabase db = e.OpenV2())
                    Assert.IsTrue(string.Equals(big, db.GetCharacter(zoe.Id).Section("knowledge"), StringComparison.Ordinal), "the section is there byte for byte");
            }
        }
    }

    // =====================================================================================================================================
    /// <summary>The schema SCRIPT (the editor puts it on the clipboard "for people who prefer to run it themselves") against databases it was not meant for.</summary>
    [TestFixture]
    public class VerifyMigrationSchemaScriptTests
    {
        private static IEnumerable<string> Statements(string script)
        {
            foreach (string statement in PostgresMigrationTests.Statements(script))
                yield return statement;
        }

        private static readonly string[] SqlNames = { "sqlite", "postgres" };

        /// <summary>The script on a NEW database is a new schema 2 database a server can open without creating anything.</summary>
        [TestCaseSource(nameof(SqlNames))]
        public void Verify_TheSchemaScript_OnAnEmptyDatabase_IsASchema2Database_ThatOpensWithCreateSchemaOff(string provider)
        {
            using (var e = (VerifySqlEnv)VerifyStage1Env.Create(provider))
            {
                SqlCharacterDatabase.DropAll(e.Options);
                foreach (string sql in Statements(SqlCharacterDatabase.SchemaScript(e.Options.Dialect)))
                    e.Sql(sql);
                var o = new SqlOptions { Dialect = e.Options.Dialect, ConnectionString = e.Options.ConnectionString, CreateSchema = false };
                Assert.AreEqual(MigrationState.Current, DatabaseMigrator.CheckSql(o).State);
                using (var db = new SqlCharacterDatabase(o))
                {
                    Assert.AreEqual(SchemaVersions.Current, db.GetSchemaVersion());
                    Assert.IsTrue(Ids.IsWellFormed(db.GetDbInstanceId()), "the server gives the database its instance id when it first opens it");
                    Assert.AreEqual(DbStatus.Ok, db.CreateAccount("abcd", "hash", 1).Status);
                    Assert.IsTrue(db.CheckIntegrity().Ok, db.CheckIntegrity().ToString());
                }
            }
        }

        /// <summary>
        /// Somebody runs the script on a Stage 1 database (the menu offers it; the script says not to, but nothing stops them). The script adds the new columns and leaves the version at 1: the migrator, run afterwards,
        /// must still be able to finish (every step of the expand-only upgrade has to be safe to repeat), and not be stuck for good on "duplicate column".
        /// </summary>
        [TestCaseSource(nameof(SqlNames))]
        public void Verify_TheSchemaScript_RunOnAStage1Database_DoesNotMakeItUnmigratable(string provider)
        {
            using (var e = (VerifySqlEnv)VerifyStage1Env.Create(provider))
            {
                foreach (string sql in Statements(SqlCharacterDatabase.SchemaScript(e.Options.Dialect)))
                {
                    try { e.Sql(sql); }
                    catch (Exception) { /* a SQLite client stops at the first duplicate; a careful one carries on: try both orders below */ }
                }
                Assert.AreEqual("1", Convert.ToString(e.Scalar("SELECT value FROM sm_meta WHERE key = 'schema_version'")), "the script leaves the version alone (INSERT ... ON CONFLICT DO NOTHING)");
                MigrationReport r = e.Migrate();
                Assert.IsTrue(r.Success, "the migration after a run of the script: " + r);
                using (IHubDatabase db = e.OpenV2())
                {
                    Stage1Fixtures.AssertEverythingIsThere(db, e.M, false);
                    Assert.IsTrue(db.CheckIntegrity().Ok, db.CheckIntegrity().ToString());
                }
            }
        }
    }

    // =====================================================================================================================================
    /// <summary>The server's own path on a migrated database: a session manager that registers its host, takes a Stage 1 character, saves and closes.</summary>
    [TestFixture]
    public class VerifyMigrationSessionTests
    {
        private sealed class Clock : IClock
        {
            public long NowMs { get; set; }
        }

        [TestCaseSource(typeof(VerifyStage1Env), nameof(VerifyStage1Env.Names))]
        public void Verify_AServerThatRestartsOnAMigratedDatabase_VoidsTheOldLeases_AndPlaysEveryStage1Character(string provider)
        {
            using (VerifyStage1Env e = VerifyStage1Env.Create(provider))
            {
                Assert.IsTrue(e.Migrate().Success);
                using (IHubDatabase db = e.OpenV2())
                {
                    var clock = new Clock { NowMs = e.M.T0 + 5_000 };
                    var sessions = new SessionManager(db, "city-1", clock, new PersistenceOptions());
                    Assert.AreEqual(2, sessions.Generation, "city-1 was generation 1 under Stage 1: this start is generation 2 and Aria's old lease is void");
                    string alice = e.M.Acct("alice").Id, bob = e.M.Acct("bob").Id;
                    foreach (string label in new[] { "aria", "zoe", "void", "maria" })
                    {
                        var c = e.M.Char(label);
                        OpenResult r = sessions.Open(alice, c.Id, "city");
                        Assert.IsTrue(r.IsOk, label + ": " + r.Status + " " + r.Message);
                        clock.NowMs += 100;
                        SaveOutcome saved = sessions.Save(r.Session, new Dictionary<string, string> { { "wallet", "{\"gold\":" + label.Length + "}" } }, true);
                        Assert.AreEqual(DbStatus.Ok, saved.Status, label + " save: " + saved.Message);
                        clock.NowMs += 100;
                        SaveOutcome closed = sessions.Close(r.Session, new Dictionary<string, string> { { "location", "{\"realm\":\"city\",\"x\":1}" } });
                        Assert.AreEqual(DbStatus.Ok, closed.Status, label + " close: " + closed.Message);
                    }
                    // Cleo is held by dungeon-1 generation 2: still live, so this city refuses her
                    Assert.AreEqual(DbStatus.Held, sessions.Open(alice, e.M.Char("cleo").Id, "city").Status);
                    // Bryn was being handed off BY city-1 generation 1, which is dead now: her lease is void and the restarted city takes her back; the ticket dies with it (exactly once)
                    string ticket = e.M.Char("bryn").Transfer.Split(':')[0];
                    OpenResult bryn = sessions.Open(bob, e.M.Char("bryn").Id, "city");
                    Assert.IsTrue(bryn.IsOk, bryn.Status + " " + bryn.Message);
                    DbResult<LeaseGrant> late = db.AcceptTransfer(e.M.Char("bryn").Id, ticket, new HostRef("dungeon-1", 2, "dungeon:7"), clock.NowMs, 45_000);
                    Assert.AreNotEqual(DbStatus.Ok, late.Status, "the destination can no longer take a character the source took back: " + late);
                    Assert.AreEqual(DbStatus.Banned, sessions.Open(e.M.Acct("carol").Id, e.M.Char("cato").Id, "city").Status);
                    Assert.IsTrue(db.CheckIntegrity().Ok, db.CheckIntegrity().ToString());
                }
            }
        }
    }

    // =====================================================================================================================================
    /// <summary>What the migration's report says when the data it migrated has problems of its own.</summary>
    [TestFixture]
    public class VerifyMigrationReportTests
    {
        /// <summary>
        /// A Stage 1 database that was edited by hand (a SQL DELETE of an account, an operator's clean-up) holds a character whose account is gone. The migration cannot fix that and must not lose the
        /// character; the integrity check of the result finds it. But the migration COMMITTED: the report must not say the migration failed ("did not run" in the editor), or the operator restores the backup and
        /// tries again for ever. A committed migration with findings is success with a list of findings.
        /// </summary>
        [TestCaseSource(typeof(VerifyStage1Env), nameof(VerifyStage1Env.Names))]
        public void Verify_AMigrationThatCommitted_NeverReportsItselfAsFailedBecauseOfWhatItFoundInTheData(string provider)
        {
            using (VerifyStage1Env e = VerifyStage1Env.Create(provider))
            {
                string orphan = VerifyStage1Env.NewId();
                e.InjectStage1Character(orphan, VerifyStage1Env.NewId(), "Orphan", e.M.T0 + 7000, new Dictionary<string, string> { { "card", "x" } });
                MigrationReport report = e.Migrate();
                bool committed;
                using (IHubDatabase db = e.OpenV2())
                    committed = db.GetCharacter(orphan) != null;
                Assert.IsTrue(committed, "the orphan character is not lost");
                if (e is VerifyLocalFileEnv lf)
                    Assert.AreEqual(MigrationState.Current, DatabaseMigrator.CheckLocalFile(lf.Folder).State, "the folder IS schema 2 now");
                else
                    Assert.AreEqual(MigrationState.Current, DatabaseMigrator.CheckSql(((VerifySqlEnv)e).Options).State, "the database IS schema 2 now");
                Assert.IsTrue(report.Success || (report.Integrity != null && !report.Integrity.Ok && report.Message.IndexOf("did not run", StringComparison.OrdinalIgnoreCase) < 0 && report.Message.IndexOf("rolled back", StringComparison.OrdinalIgnoreCase) < 0),
                    "report.Success=" + report.Success + ", message: '" + report.Message + "': the editor shows 'The migration did not run: ...' for it, though the data is migrated and the Stage 1 original is only in the backup");
                Assert.IsNotNull(report.Integrity);
                Assert.IsFalse(report.Integrity.Ok, "the finding itself is reported");
            }
        }
    }

    // =====================================================================================================================================
    /// <summary>The name key algorithm changes after the database is already schema 2: the integrity check and the log both say "run the migrator's re-key step".</summary>
    [TestFixture]
    public class VerifyMigrationRekeyTests
    {
        private static string Shouty(string name) => (name ?? "").Trim().ToUpperInvariant().Replace('0', 'O');   // a different skeleton: upper case, so every old key differs

        [TestCaseSource(typeof(VerifyStage1Env), nameof(VerifyStage1Env.Names))]
        public void Verify_WhenTheNameKeyAlgorithmChanges_TheMigrator_CanReKeyAnAlreadySchema2Database_AsTheIntegrityCheckPromises(string provider)
        {
            string oldId = NameKeys.AlgorithmId;
            Func<string, string> oldFunc = NameKeys.Skeleton;
            using (VerifyStage1Env e = VerifyStage1Env.Create(provider))
            {
                Assert.IsTrue(e.Migrate().Success);
                try
                {
                    NameKeys.Use("test-shouty-1", Shouty);
                    string complaint;
                    using (IHubDatabase db = e.OpenV2())
                    {
                        IntegrityReport r = db.CheckIntegrity();
                        Assert.IsFalse(r.Ok, "the keys were made by another algorithm: the check says so");
                        complaint = r.ToString();
                    }
                    StringAssert.Contains("migrator", complaint, "and it names the cure: the migrator's re-key step");
                    // the cure: run the migrator
                    MigrationReport again = e.Migrate();
                    Assert.IsTrue(again.Success, again.ToString());
                    using (IHubDatabase db = e.OpenV2())
                    {
                        IntegrityReport after = db.CheckIntegrity();
                        Assert.IsTrue(after.Ok, "after the migrator's re-key step the database is consistent again, but the migrator answered '" + again + "' (skipped=" + again.Skipped + ") and the check still says: " + after);
                        var aria = e.M.Char("aria");
                        Assert.AreEqual(Shouty(aria.Name), db.GetCharacter(aria.Id).NameKey, "the keys are the new algorithm's");
                    }
                }
                finally
                {
                    NameKeys.Use(oldId, oldFunc);
                }
            }
        }
    }

    // =====================================================================================================================================
    /// <summary>Compaction (the log folded into a new snapshot) when the disk refuses the next log: the database must stop acknowledging commits it cannot write.</summary>
    [TestFixture]
    public class VerifyMigrationCompactionTests
    {
        /// <summary>
        /// The new snapshot is swapped in, the old log is closed, and creating the NEXT log fails (disk full, no inodes, a permission, a directory in the way). Compaction's failure is swallowed
        /// ("the log is intact and keeps being used") - but the old log is already closed and no new one exists. From then on a commit must either be written or refused; it must never be ACKNOWLEDGED
        /// and kept in memory only: after a restart it is simply gone.
        /// </summary>
        [Test]
        public void Verify_WhenCompactionCannotCreateTheNextLog_LaterCommitsAreRefusedOrDurable_NeverAcknowledgedAndLost()
        {
            string parent = Stage1Fixtures.TempDir("vcompact");
            try
            {
                string folder = Path.Combine(parent, "Database");
                var acknowledged = new List<string>();
                var notes = new List<string>();
                using (LocalFileDatabase d = LocalFileDatabase.Open(folder, new LocalFileOptions { FlushToDisk = false, CompactAtBytes = 100, Log = notes.Add }))
                {
                    // the next log of generation 1 is generation 2: put a DIRECTORY there, as a full disk or a permission would be in the way
                    Directory.CreateDirectory(Path.Combine(folder, "wal-2.log"));
                    for (int i = 0; i < 6; i++)
                    {
                        string name = "acct" + i;
                        DbResult<AccountRecord> r;
                        try
                        {
                            r = d.CreateAccount(name, "hash", 100 + i);
                        }
                        catch (DbUnavailableException)
                        {
                            continue;   // a refusal is an honest answer: the caller knows it is not stored
                        }
                        if (r.Status == DbStatus.Ok)
                            acknowledged.Add(name);
                    }
                    d.Abandon();   // the process is killed
                }
                Assert.Greater(acknowledged.Count, 0);
                Directory.Delete(Path.Combine(folder, "wal-2.log"));   // whatever was in the way is gone when the operator restarts the server
                using (LocalFileDatabase d = LocalFileDatabase.Open(folder))
                {
                    var lost = acknowledged.Where(n => d.FindAccountByName(n) == null).ToList();
                    Assert.IsEmpty(lost, "acknowledged commits that a restart does not find: " + string.Join(", ", lost) + " (the database said: " + string.Join(" | ", notes) + ")");
                }
            }
            finally
            {
                Stage1Fixtures.DeleteQuietly(parent);
            }
        }
    }

    // =====================================================================================================================================
    /// <summary>A Stage 1 character that is much larger than any v2 rule allows, put through the v2 write paths that leave a history row.</summary>
    [TestFixture]
    public class VerifyMigrationHugeCharacterTests
    {
        private static string RandomText(int chars, int seed)
        {
            var bytes = new byte[chars * 3 / 4 + 4];
            new Random(seed).NextBytes(bytes);
            return Convert.ToBase64String(bytes).Substring(0, chars);
        }

        /// <summary>
        /// Stage 1 allowed 64 sections of 2,000,000 characters in one save, with no limit on the whole character. After the migration such a character is logged out (Release writes a history row of ALL
        /// its sections, in the same commit). The row is written to the log and then applied; if applying it can fail, the log holds a commit that no restart can read: the database never opens again.
        /// Whatever the answer to the logout is (refused, or stored), the database must still open afterwards.
        /// </summary>
        [TestCaseSource(typeof(VerifyStage1Env), nameof(VerifyStage1Env.Names))]
        public void Verify_ALogoutOfAHugeStage1Character_IsNotRefusedForEver_AndNeverMakesTheDatabaseUnopenable(string provider)
        {
            using (VerifyStage1Env e = VerifyStage1Env.Create(provider))
            {
                var aria = e.M.Char("aria");
                for (int i = 0; i < 6; i++)
                    e.InjectStage1Section(aria.Id, "knowledge" + i, RandomText(1_950_000, 11 + i));   // 11.7 million characters that do not compress: 12 MB (v2 allows 2 MiB a character)
                MigrationReport report = e.Migrate();
                Assert.IsTrue(report.Success, report.ToString());
                string outcome;
                DbStatus release;
                bool told;
                using (IHubDatabase db = e.OpenV2())
                {
                    string said = report.ToString() + " " + (report.Integrity != null ? report.Integrity.ToString() : "") + " " + string.Join(" ",
                        db.ReadAudit(1000, null).Where(a => a.AtMs == VerifyStage1Env.MigrationClock).Select(a => a.Kind + " " + a.CharacterId + " " + a.Detail));
                    told = said.IndexOf(aria.Id, StringComparison.Ordinal) >= 0 || said.IndexOf("too large", StringComparison.OrdinalIgnoreCase) >= 0 || said.IndexOf("oversize", StringComparison.OrdinalIgnoreCase) >= 0
                           || said.IndexOf("over the cap", StringComparison.OrdinalIgnoreCase) >= 0;
                    long t = e.M.T0 + 1000;
                    var token = new LeaseToken(aria.Id, new HostRef("city-1", 1, "city"), aria.Epoch);
                    try
                    {
                        release = db.Release(token, aria.Version, new SaveSet { Nonce = "bye", Sections = { { "wallet", "{\"gold\":1}" } } }, t);
                        outcome = "release: " + release;
                    }
                    catch (Exception x)
                    {
                        release = DbStatus.Unavailable;
                        outcome = "release threw " + x.GetType().Name + ": " + x.Message;
                    }
                    TestContext.Progress.WriteLine("[" + provider + "] huge character: " + outcome + "; told=" + told);
                    if (db is LocalFileDatabase lf)
                        lf.Abandon();   // the process is killed right after the logout
                }
                try
                {
                    using (IHubDatabase again = e.OpenV2())
                    {
                        Assert.IsNotNull(again.GetCharacter(aria.Id), "the character is still there");
                        Assert.IsNotNull(again.FindAccountByName("alice"));
                    }
                }
                catch (Exception x)
                {
                    Assert.Fail("after '" + outcome + "' the database does not open any more: " + x.GetType().Name + ": " + x.Message);
                }
                Assert.IsTrue(release == DbStatus.Ok || told,
                    "the logout of a migrated Stage 1 character over the 2 MiB character cap was refused (" + outcome + "), with a one-line wallet save, and the migration never said these characters exist: it can never log out, its session is lost every time");
            }
        }
    }

    // =====================================================================================================================================
    /// <summary>"Nothing is lost" taken literally: every field of every record, before and after, except the ones the migration says it changes.</summary>
    [TestFixture]
    public class VerifyMigrationFidelityTests
    {
        private static readonly HashSet<string> ChangedByDesign = new HashSet<string>(StringComparer.Ordinal)
        {
            "NameKey", "SessionGen", "BanId", "Transfer.State", "LastTransfer",
            "FirstEnteredMs",   // Stage 1 never recorded who played: the migration fills it in from the characters and the last login (checked in FixEnteredTests / the migration tests)
        };

        private static void Dump(object o, string prefix, string relative, SortedDictionary<string, string> into)
        {
            if (ChangedByDesign.Contains(relative))
                return;
            string path = prefix + relative;
            if (o == null)
            {
                into[path] = "<null>";
                return;
            }
            Type t = o.GetType();
            if (t.IsPrimitive || t == typeof(string) || t.IsEnum)
            {
                into[path] = Convert.ToString(o, System.Globalization.CultureInfo.InvariantCulture);
                return;
            }
            if (o is IDictionary<string, SectionData> sections)
            {
                foreach (KeyValuePair<string, SectionData> kv in sections)
                {
                    into[path + "[" + kv.Key + "].Data.sha"] = Stage1Fixtures.Digest(new CharacterRecord { Sections = { { kv.Key, kv.Value } } });
                    into[path + "[" + kv.Key + "].Version"] = kv.Value.Version.ToString();
                }
                into[path + ".count"] = sections.Count.ToString();
                return;
            }
            foreach (System.Reflection.FieldInfo f in t.GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
                Dump(f.GetValue(o), prefix, relative.Length == 0 ? f.Name : relative + "." + f.Name, into);
        }

        private static SortedDictionary<string, string> Everything(IHubDatabase db, Stage1Fixtures.Manifest m)
        {
            var d = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (var a in m.Accounts)
                Dump(db.FindAccountByName(a.Name), "account:" + a.Label + ":", "", d);
            foreach (var c in m.Characters.Where(x => !x.Deleted))
                Dump(db.GetCharacter(c.Id), "character:" + c.Label + ":", "", d);
            foreach (var h in m.Hosts.Keys)
                Dump(db.GetHost(h), "host:" + h + ":", "", d);
            return d;
        }

        private static readonly (string table, string columns, string order)[] V1Tables =
        {
            ("sm_hosts", "server_id, generation, started_ms", "server_id"),
            ("sm_accounts", "id, name, name_key, password_hash, created_ms, last_login_ms, banned, ban_reason", "id"),
            ("sm_characters", "id, account_id, name, created_ms, last_played_ms, deleted_ms, version, epoch, last_nonce, last_transfer_id, lease_server, lease_generation, lease_realm, lease_state, lease_expires_ms, " +
                              "xfer_id, xfer_from_server, xfer_from_generation, xfer_from_realm, xfer_to_server, xfer_to_realm, xfer_created_ms, xfer_expires_ms, xfer_version", "id"),
            ("sm_character_sections", "character_id, name, data, version", "character_id, name"),
            ("sm_audit", "id, at_ms, kind, character_id, account_id, server_id, detail", "id"),
        };

        private static Dictionary<string, List<string>> RawRows(VerifySqlEnv e)
        {
            var d = new Dictionary<string, List<string>>();
            foreach (var (table, columns, order) in V1Tables)
            {
                var rows = new List<string>();
                using (DbConnection c = e.OpenRaw())
                using (DbCommand cmd = c.CreateCommand())
                {
                    cmd.CommandText = "SELECT " + columns + " FROM " + table + " ORDER BY " + order;
                    using (DbDataReader r = cmd.ExecuteReader())
                        while (r.Read())
                        {
                            var sb = new StringBuilder();
                            for (int i = 0; i < r.FieldCount; i++)
                                sb.Append(Convert.ToString(r.GetValue(i), System.Globalization.CultureInfo.InvariantCulture)).Append('\u001f');
                            rows.Add(sb.ToString());
                        }
                }
                d[table] = rows;
            }
            return d;
        }

        [TestCaseSource(typeof(VerifyStage1Env), nameof(VerifyStage1Env.Names))]
        public void Verify_EveryFieldOfEveryStage1Record_IsTheSameAfterTheMigration_ExceptWhatItChangesByDesign(string provider)
        {
            using (VerifyStage1Env e = VerifyStage1Env.Create(provider))
            {
                if (e is VerifyLocalFileEnv lf)
                {
                    SortedDictionary<string, string> before;
                    List<AuditEntry> auditBefore;
                    using (LocalFileDatabase ro = LocalFileDatabase.Open(lf.Folder, new LocalFileOptions { ReadOnly = true }))   // the Stage 1 data as the v2 reader sees it, nothing written
                    {
                        before = Everything(ro, e.M);
                        auditBefore = ro.ReadAudit(100_000, null);
                    }
                    Assert.IsTrue(e.Migrate().Success);
                    using (IHubDatabase db = e.OpenV2())
                    {
                        SortedDictionary<string, string> after = Everything(db, e.M);
                        CollectionAssert.AreEqual(before.Keys, after.Keys, "the same fields");
                        foreach (string key in before.Keys)
                            Assert.AreEqual(before[key], after[key], provider + ": " + key + " changed in the migration");
                        List<AuditEntry> auditAfter = db.ReadAudit(100_000, null);
                        foreach (AuditEntry old in auditBefore)
                        {
                            AuditEntry now = auditAfter.FirstOrDefault(x => x.Id == old.Id);
                            Assert.IsNotNull(now, provider + ": audit line #" + old.Id + " was lost");
                            Assert.AreEqual(old + "|" + old.AtMs, now + "|" + now.AtMs, provider + ": audit line #" + old.Id);
                        }
                    }
                }
                else
                {
                    var sql = (VerifySqlEnv)e;
                    Dictionary<string, List<string>> before = RawRows(sql);
                    Assert.IsTrue(e.Migrate().Success);
                    Dictionary<string, List<string>> after = RawRows(sql);
                    foreach (var (table, columns, order) in V1Tables)
                    {
                        List<string> b = before[table], a = after[table];
                        if (table == "sm_audit")
                            a = a.Take(b.Count).ToList();   // the migration appends its own lines
                        Assert.AreEqual(b.Count, a.Count, table + ": the number of rows");
                        for (int i = 0; i < b.Count; i++)
                        {
                            string bs = b[i], as_ = a[i];
                            if (table == "sm_accounts")
                            {
                                // ban_id is a v2 column; nothing of the Stage 1 columns may change
                            }
                            Assert.AreEqual(bs, as_, table + " row " + i + " changed in the migration");
                        }
                    }
                }
                // the facts the Stage 1 generator knows (its own code made these nonces): the save nonces a reconcile after the upgrade looks for
                using (IHubDatabase db = e.OpenV2())
                {
                    Assert.AreEqual("n3", db.GetCharacterHeader(e.M.Char("aria").Id).LastNonce, "Aria's last save nonce");
                    Assert.AreEqual("z2", db.GetCharacterHeader(e.M.Char("zoe").Id).LastNonce, "Zoe's release nonce");
                    Assert.AreEqual("b2", db.GetCharacterHeader(e.M.Char("bryn").Id).LastNonce, "Bryn's hand-off nonce");
                    Assert.AreEqual("c1", db.GetCharacterHeader(e.M.Char("cleo").Id).LastNonce, "Cleo's hand-off nonce");
                }
            }
        }
    }

    // =====================================================================================================================================
    /// <summary>The three verbs (Check, Migrate, Verify) behave alike for every provider, and Verify can be asked at any stage.</summary>
    [TestFixture]
    public class VerifyMigrationVerbsTests
    {
        [TestCaseSource(typeof(VerifyStage1Env), nameof(VerifyStage1Env.Names))]
        public void Verify_TheVerifyVerb_AnswersWithAReport_OnAStage1Database_ForEveryProvider(string provider)
        {
            using (VerifyStage1Env e = VerifyStage1Env.Create(provider))
            {
                IntegrityReport r = null;
                try
                {
                    r = e is VerifyLocalFileEnv lf ? DatabaseMigrator.VerifyLocalFile(lf.Folder) : DatabaseMigrator.VerifySql(((VerifySqlEnv)e).Options);
                }
                catch (Exception x)
                {
                    Assert.Fail("Verify on a Stage 1 database threw " + x.GetType().Name + " (" + x.Message + ") where the LocalFile provider answers with a report that says 'schema version is 1': an operator tool that verifies before it migrates cannot tell the providers apart");
                }
                Assert.IsNotNull(r);
                Assert.IsFalse(r.Ok);
                StringAssert.Contains("schema version", r.ToString());
            }
        }

        [TestCaseSource(typeof(VerifyStage1Env), nameof(VerifyStage1Env.Names))]
        public void Verify_ACheckAfterTheMigration_AndAMigrateAfterThat_ChangeNothing(string provider)
        {
            using (VerifyStage1Env e = VerifyStage1Env.Create(provider))
            {
                Assert.IsTrue(e.Migrate().Success);
                MigrationCheck check = e is VerifyLocalFileEnv lf ? DatabaseMigrator.CheckLocalFile(lf.Folder) : DatabaseMigrator.CheckSql(((VerifySqlEnv)e).Options);
                Assert.AreEqual(MigrationState.Current, check.State);
                Assert.IsTrue(check.CanStart);
                Assert.AreEqual(4, check.Counts["accounts"]);
                Assert.AreEqual(10, check.Counts["characters"]);
                IntegrityReport v = e is VerifyLocalFileEnv lf2 ? DatabaseMigrator.VerifyLocalFile(lf2.Folder) : DatabaseMigrator.VerifySql(((VerifySqlEnv)e).Options);
                Assert.IsTrue(v.Ok, v.ToString());
                MigrationReport again = e.Migrate();
                Assert.IsTrue(again.Success && again.Skipped, again.ToString());
            }
        }
    }
}
#endif
