#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>A backup strategy for tests: records what it was asked, and can look at the database at that moment.</summary>
    public sealed class FakeBackup : IBackupStrategy
    {
        public int Calls;
        public Func<BackupRequest, BackupResult> Behaviour;
        public string LastSchemaVersionSeen = "";

        public BackupResult Backup(BackupRequest request)
        {
            Interlocked.Increment(ref Calls);
            using (DbCommand cmd = request.Connection.CreateCommand())
            {
                cmd.CommandText = "SELECT value FROM sm_meta WHERE key = 'schema_version'";
                LastSchemaVersionSeen = Convert.ToString(cmd.ExecuteScalar());
            }
            return Behaviour != null ? Behaviour(request) : BackupResult.Success("fake backup #" + Calls);
        }
    }

    /// <summary>
    /// The migration of the SQL providers: the Stage 1 fixtures (a SQLite file and a PostgreSQL dump written by the Stage 1 code), the backup strategy, one transaction under the advisory lock, a kill at
    /// EVERY statement, concurrent migrators, a schema equal to a new database's.
    /// </summary>
    public abstract class SqlMigrationTests
    {
        protected Stage1Fixtures.Manifest manifest;

        protected abstract string FixtureName { get; }
        protected abstract SqlDialectKind Dialect { get; }

        /// <summary>Makes a schema 1 database from the fixture (the previous one is replaced) and returns the options to reach it.</summary>
        protected abstract SqlOptions LoadFixture();

        /// <summary>The options of an EMPTY database (everything dropped).</summary>
        protected abstract SqlOptions EmptyDatabase();

        protected abstract IBackupStrategy RealBackup(string directory);

        protected virtual void Cleanup() { }

        [SetUp]
        public void SetUp()
        {
            manifest = Stage1Fixtures.Load(FixtureName);
        }

        [TearDown]
        public void TearDown() => Cleanup();

        // ------------------------------------------------------------------ raw access (to look at the database without the provider)
        protected DbConnection Raw(SqlOptions o)
        {
            DbProviderFactory f = SqlCharacterDatabase.FindDriver(o.Dialect, out _);
            DbConnection c = f.CreateConnection();
            c.ConnectionString = o.ConnectionString;
            c.Open();
            if (o.Dialect == SqlDialectKind.Sqlite)
                using (DbCommand p = c.CreateCommand())
                {
                    p.CommandText = "PRAGMA busy_timeout=10000";
                    p.ExecuteNonQuery();
                }
            return c;
        }

        protected object Scalar(SqlOptions o, string sql)
        {
            using (DbConnection c = Raw(o))
            using (DbCommand cmd = c.CreateCommand())
            {
                cmd.CommandText = sql;
                return cmd.ExecuteScalar();
            }
        }

        protected bool TableExists(SqlOptions o, string table)
        {
            object v = o.Dialect == SqlDialectKind.PostgreSql
                ? Scalar(o, "SELECT 1 FROM information_schema.tables WHERE table_schema = current_schema() AND table_name = '" + table + "'")
                : Scalar(o, "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = '" + table + "'");
            return v != null && !(v is DBNull);
        }

        /// <summary>A hash of every row of the Stage 1 tables (what must be unchanged if a migration did not commit).</summary>
        protected string RawDigest(SqlOptions o)
        {
            var sb = new StringBuilder();
            using (DbConnection c = Raw(o))
                foreach (string table in new[] { "sm_meta", "sm_hosts", "sm_accounts", "sm_characters", "sm_character_sections", "sm_audit" })
                {
                    string order = table == "sm_character_sections" ? "1, 2" : "1";
                    using (DbCommand cmd = c.CreateCommand())
                    {
                        cmd.CommandText = "SELECT * FROM " + table + " ORDER BY " + order;
                        using (DbDataReader r = cmd.ExecuteReader())
                        {
                            sb.Append('[').Append(table).Append(':').Append(r.FieldCount).Append("]\n");
                            while (r.Read())
                            {
                                for (int i = 0; i < r.FieldCount; i++)
                                    sb.Append(Convert.ToString(r.GetValue(i), System.Globalization.CultureInfo.InvariantCulture)).Append('|');
                                sb.Append('\n');
                            }
                        }
                    }
                }
            using (SHA256 sha = SHA256.Create())
                return string.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString())).Select(b => b.ToString("x2")));
        }

        protected string SchemaVersionText(SqlOptions o) => Convert.ToString(Scalar(o, "SELECT value FROM sm_meta WHERE key = 'schema_version'"));

        /// <summary>The structure of the database: every column and index, normalised, sorted.</summary>
        protected List<string> DescribeSchema(SqlOptions o)
        {
            var lines = new List<string>();
            using (DbConnection c = Raw(o))
            {
                if (o.Dialect == SqlDialectKind.PostgreSql)
                {
                    using (DbCommand cmd = c.CreateCommand())
                    {
                        cmd.CommandText = "SELECT table_name, column_name, data_type, is_nullable, COALESCE(column_default, '') FROM information_schema.columns WHERE table_schema = current_schema() AND table_name LIKE 'sm\\_%' ORDER BY table_name, ordinal_position";
                        using (DbDataReader r = cmd.ExecuteReader())
                            while (r.Read())
                                lines.Add("col " + r.GetString(0) + "." + r.GetString(1) + " " + r.GetString(2) + " null=" + r.GetString(3) + " default=" + r.GetString(4).Replace("public.", "") + " #" + lines.Count);
                    }
                    using (DbCommand cmd = c.CreateCommand())
                    {
                        cmd.CommandText = "SELECT tablename, indexname, indexdef FROM pg_indexes WHERE schemaname = current_schema() AND tablename LIKE 'sm\\_%' ORDER BY tablename, indexname";
                        using (DbDataReader r = cmd.ExecuteReader())
                            while (r.Read())
                                lines.Add("idx " + r.GetString(0) + "." + r.GetString(1) + " " + r.GetString(2).Replace("public.", "").Replace(" ON ", " on "));
                    }
                }
                else
                {
                    var tables = new List<string>();
                    using (DbCommand cmd = c.CreateCommand())
                    {
                        cmd.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' AND name LIKE 'sm\\_%' ESCAPE '\\' ORDER BY name";
                        using (DbDataReader r = cmd.ExecuteReader())
                            while (r.Read())
                                tables.Add(r.GetString(0));
                    }
                    foreach (string t in tables)
                        using (DbCommand cmd = c.CreateCommand())
                        {
                            cmd.CommandText = "PRAGMA table_info(" + t + ")";
                            using (DbDataReader r = cmd.ExecuteReader())
                                while (r.Read())
                                    lines.Add("col " + t + "." + r.GetString(1) + " " + r.GetString(2) + " notnull=" + r.GetValue(3) + " default=" + Convert.ToString(r.GetValue(4)) + " pk=" + r.GetValue(5) + " #" + lines.Count);
                        }
                    using (DbCommand cmd = c.CreateCommand())
                    {
                        cmd.CommandText = "SELECT tbl_name, name, COALESCE(sql, '') FROM sqlite_master WHERE type = 'index' AND tbl_name LIKE 'sm\\_%' ESCAPE '\\' ORDER BY tbl_name, name";
                        using (DbDataReader r = cmd.ExecuteReader())
                            while (r.Read())
                                lines.Add("idx " + r.GetString(0) + "." + r.GetString(1) + " " + r.GetString(2));
                    }
                }
            }
            // the position counter makes a reordering of columns a difference; the lines themselves are compared in order
            return lines.Select(l => l.Substring(0, l.LastIndexOf(" #", StringComparison.Ordinal) >= 0 ? l.LastIndexOf(" #", StringComparison.Ordinal) : l.Length)).ToList();
        }

        private static MigrateOptions Migrate(IBackupStrategy backup, Action<string> step = null) => new MigrateOptions { Backup = backup, Step = step, Clock = () => 1_800_100_000_000L };

        // ------------------------------------------------------------------ looking is not changing
        [Test]
        public void ACheck_SaysWhatIsNeeded_AndAServerStart_RefusesButChangesNothing()
        {
            SqlOptions o = LoadFixture();
            string before = RawDigest(o);
            MigrationCheck check = DatabaseMigrator.CheckSql(o);
            Assert.AreEqual(MigrationState.NeedsMigration, check.State, check.ToString());
            Assert.AreEqual(1, check.FoundVersion);
            Assert.AreEqual(4, check.Counts["accounts"]);
            Assert.AreEqual(10, check.Counts["characters"]);
            Assert.AreEqual(1, check.Counts["characters.deleted"]);
            Assert.AreEqual(1, check.Counts["transfers"]);
            Assert.AreEqual(before, RawDigest(o));

            DbSchemaException e = Assert.Throws<DbSchemaException>(() => new SqlCharacterDatabase(o), "CreateSchema is on by default: it must still not touch an existing database");
            Assert.IsTrue(e.NeedsMigration);
            StringAssert.Contains("migration", e.Message);
            Assert.AreEqual(before, RawDigest(o), "the data is as it was");
            Assert.AreEqual("1", SchemaVersionText(o));
            Assert.IsFalse(TableExists(o, "sm_devices"), "no table of schema 2 was made by the start");
            Assert.Throws<DbSchemaException>(() => new SqlCharacterDatabase(new SqlOptions { Dialect = o.Dialect, ConnectionString = o.ConnectionString, CreateSchema = false }));
        }

        [Test]
        public void Migrate_WithoutABackupStrategy_IsRefused_AndAFailingBackupStopsEverything()
        {
            SqlOptions o = LoadFixture();
            string before = RawDigest(o);
            MigrationReport none = DatabaseMigrator.MigrateSql(o, new MigrateOptions());
            Assert.IsFalse(none.Success);
            StringAssert.Contains("backup", none.Message);
            Assert.AreEqual(before, RawDigest(o));

            var failing = new FakeBackup { Behaviour = r => BackupResult.Failure("disk full") };
            MigrationReport r1 = DatabaseMigrator.MigrateSql(o, Migrate(failing));
            Assert.IsFalse(r1.Success);
            StringAssert.Contains("disk full", r1.Message);
            Assert.AreEqual("1", failing.LastSchemaVersionSeen, "the backup looked at a schema 1 database");

            var throwing = new FakeBackup { Behaviour = r => throw new IOException("the backup tool crashed") };
            MigrationReport r2 = DatabaseMigrator.MigrateSql(o, Migrate(throwing));
            Assert.IsFalse(r2.Success);
            StringAssert.Contains("crashed", r2.Message);
            Assert.AreEqual(before, RawDigest(o), "no migration without a backup: nothing was changed");
            Assert.AreEqual("1", SchemaVersionText(o));
        }

        // ------------------------------------------------------------------ the migration keeps everything
        [Test]
        public void Migrate_KeepsEveryAccountAndCharacter_HashesVerify_TheBackupWasTakenFirst()
        {
            SqlOptions o = LoadFixture();
            var backup = new FakeBackup();
            MigrationReport report = DatabaseMigrator.MigrateSql(o, Migrate(backup));
            Assert.IsTrue(report.Success, report.ToString());
            Assert.IsFalse(report.Skipped);
            Assert.AreEqual(1, backup.Calls);
            Assert.AreEqual("1", backup.LastSchemaVersionSeen, "the backup was taken while the database was still schema 1");
            StringAssert.Contains("fake backup", report.BackupLocation);
            Assert.IsTrue(report.Integrity.Ok, report.Integrity.ToString());
            foreach (string key in new[] { "accounts", "characters", "characters.deleted", "sections", "leases", "transfers", "hosts" })
                Assert.AreEqual(report.Before[key], report.After[key], key);
            Assert.AreEqual(report.Before["audit"] + 1 + report.NameCollisions.Count, report.After["audit"]);
            Assert.AreEqual("2", SchemaVersionText(o));
            Stage1Fixtures.AssertCollisionReport(report, manifest);
            using (var db = new SqlCharacterDatabase(o))
            {
                Assert.AreEqual(SchemaVersions.Current, db.GetSchemaVersion());
                Stage1Fixtures.AssertEverythingIsThere(db, manifest);
                Assert.IsTrue(Ids.IsWellFormed(db.GetDbInstanceId()));
                Assert.IsTrue(db.CheckIntegrity().Ok, db.CheckIntegrity().ToString());
                foreach (Stage1Fixtures.Character c in manifest.Characters)
                    Assert.AreEqual(0, db.ListHistory(c.Id, 10).Count, "Stage 1 had no history");
                Assert.AreEqual(1, db.ReadAudit(500, null).Count(e => e.Kind == AuditKinds.DbMigrated));
                Assert.AreEqual(2, db.ReadAudit(500, null).Count(e => e.Kind == AuditKinds.NameCollision));
                Assert.AreEqual(manifest.Char("maria").Id, db.FindCharacterByName(manifest.Char("maria2").Name).Id);
                Assert.AreEqual(DbStatus.Exists, db.CreateCharacter(manifest.Acct("dave").Id, "MARIA", null, 0, manifest.T0 + 6).Status);
            }
        }

        [Test]
        public void Migrate_LeasesAndTickets_SurviveOrAreVoidedSafely()
        {
            SqlOptions o = LoadFixture();
            Assert.IsTrue(DatabaseMigrator.MigrateSql(o, Migrate(new FakeBackup())).Success);
            using (var db = new SqlCharacterDatabase(o))
                Stage1Fixtures.AssertAuthorityStates(db, manifest);
        }

        [Test]
        public void Migrate_AStage1Ticket_IsAcceptedByItsDestination_OrRefusedWhenSecretsAreRequired_OrVoidAfterItsTime()
        {
            SqlOptions o = LoadFixture();
            Assert.IsTrue(DatabaseMigrator.MigrateSql(o, Migrate(new FakeBackup())).Success);
            string bryn = manifest.Char("bryn").Id;
            string ticket = manifest.Char("bryn").Transfer.Split(':')[0];
            var dungeon = new HostRef("dungeon-1", 2, "dungeon:7");
            long t0 = manifest.T0;
            using (var strict = new SqlCharacterDatabase(new SqlOptions { Dialect = o.Dialect, ConnectionString = o.ConnectionString, Policy = new StoragePolicy { RequireTransferSecret = true } }))
                Assert.AreEqual(DbStatus.Denied, strict.AcceptTransfer(bryn, ticket, dungeon, t0 + 1000, 45_000, "").Status);
            using (var db = new SqlCharacterDatabase(o))
            {
                long after = t0 + 450 + 60_000 + 1;
                // it ran out: the character is playable again, the ticket void
                HostRef home = new HostRef("city-1", db.RegisterHost("city-1", after), "city");
                DbResult<LeaseGrant> g = db.AcquireLease(bryn, manifest.Acct("bob").Id, home, after, 45_000);
                Assert.AreEqual(DbStatus.Ok, g.Status, g.ToString());
                Assert.AreEqual(DbStatus.NotFound, db.AcceptTransfer(bryn, ticket, dungeon, after, 45_000).Status);
            }
            // and, on a fresh copy, the destination takes it in time
            SqlOptions o2 = LoadFixture();
            Assert.IsTrue(DatabaseMigrator.MigrateSql(o2, Migrate(new FakeBackup())).Success);
            using (var db = new SqlCharacterDatabase(o2))
            {
                DbResult<LeaseGrant> accepted = db.AcceptTransfer(bryn, ticket, dungeon, t0 + 1000, 45_000);
                Assert.AreEqual(DbStatus.Ok, accepted.Status, accepted.ToString());
                Assert.AreEqual(TransferState.Accepted, db.GetTransfer(ticket).State);
            }
        }

        [Test]
        public void Migrate_Twice_DoesNothingTheSecondTime()
        {
            SqlOptions o = LoadFixture();
            var backup = new FakeBackup();
            Assert.IsTrue(DatabaseMigrator.MigrateSql(o, Migrate(backup)).Success);
            string after = DescribeSchema(o).Aggregate("", (a, b) => a + b + "\n");
            MigrationReport again = DatabaseMigrator.MigrateSql(o, Migrate(backup));
            Assert.IsTrue(again.Success, again.ToString());
            Assert.IsTrue(again.Skipped);
            Assert.AreEqual(1, backup.Calls, "no second backup");
            Assert.AreEqual(after, DescribeSchema(o).Aggregate("", (a, b) => a + b + "\n"));
            Assert.AreEqual(MigrationState.Current, DatabaseMigrator.CheckSql(o).State);
        }

        // ------------------------------------------------------------------ crash at every statement
        [Test]
        public void Migrate_KilledAtEveryStep_LeavesTheOldDatabaseIntact_AndTheNextRunFinishes()
        {
            SqlOptions o = LoadFixture();
            var names = new List<string>();
            Assert.IsTrue(DatabaseMigrator.MigrateSql(o, Migrate(new FakeBackup(), names.Add)).Success);
            Assert.GreaterOrEqual(names.Count, 30, string.Join(",", names));   // the backup, the transaction and every DDL/DML statement of the migration is a step
            Assert.AreEqual("backup.begin", names[0]);
            Assert.IsTrue(names.Contains("tx.begin") && names.Contains("tx.commit"));
            for (int kill = 0; kill < names.Count; kill++)
            {
                o = LoadFixture();
                string before = RawDigest(o);
                int n = 0;
                string killedAt = names[kill];
                Assert.Throws<MigrationKilled>(() => DatabaseMigrator.MigrateSql(o, Migrate(new FakeBackup(), step =>
                {
                    if (n++ == kill)
                        throw new MigrationKilled(step);
                })), "step " + kill + " (" + killedAt + ")");
                string label = "killed at step " + kill + " (" + killedAt + ")";
                Assert.AreEqual("1", SchemaVersionText(o), label + ": the version is recorded last, in the same transaction: not recorded");
                Assert.AreEqual(before, RawDigest(o), label + ": the old data is intact");
                Assert.IsFalse(TableExists(o, "sm_devices"), label + ": the new tables went with the transaction");
                MigrationReport finish = DatabaseMigrator.MigrateSql(o, Migrate(new FakeBackup()));
                Assert.IsTrue(finish.Success, label + ": " + finish);
                using (var db = new SqlCharacterDatabase(o))
                {
                    Stage1Fixtures.AssertEverythingIsThere(db, manifest, kill % 10 == 0);
                    Assert.IsTrue(db.CheckIntegrity().Ok, label + ": " + db.CheckIntegrity());
                }
            }
        }

        [Test]
        public void Migrate_TwoMigratorsAtOnce_ExactlyOneDoesTheWork()
        {
            SqlOptions o = LoadFixture();
            var backups = new[] { new FakeBackup(), new FakeBackup() };
            var start = new Barrier(2);
            var reports = new MigrationReport[2];
            Task[] tasks = Enumerable.Range(0, 2).Select(i => Task.Run(() =>
            {
                start.SignalAndWait();
                reports[i] = DatabaseMigrator.MigrateSql(o, Migrate(backups[i]));
            })).ToArray();
            Assert.IsTrue(Task.WaitAll(tasks, 120_000), "the migrators finished");
            Assert.IsTrue(reports[0].Success, reports[0].ToString());
            Assert.IsTrue(reports[1].Success, reports[1].ToString());
            Assert.AreEqual(1, reports.Count(r => !r.Skipped), "one migrated, the other found it done under the lock");
            using (var db = new SqlCharacterDatabase(o))
            {
                Stage1Fixtures.AssertEverythingIsThere(db, manifest, false);
                Assert.IsTrue(db.CheckIntegrity().Ok);
                Assert.AreEqual(1, db.ReadAudit(500, null).Count(e => e.Kind == AuditKinds.DbMigrated), "migrated once");
            }
        }

        // ------------------------------------------------------------------ structure
        [Test]
        public void ASchema1DatabaseAfterTheMigration_HasExactlyTheStructureOfANewOne()
        {
            SqlOptions o = LoadFixture();
            Assert.IsTrue(DatabaseMigrator.MigrateSql(o, Migrate(new FakeBackup())).Success);
            List<string> migrated = DescribeSchema(o);
            SqlOptions fresh = EmptyDatabase();
            using (new SqlCharacterDatabase(fresh)) { }
            List<string> created = DescribeSchema(fresh);
            CollectionAssert.AreEqual(created, migrated, "a migrated database and a new one are the same database");
            foreach (string table in new[] { "sm_meta", "sm_hosts", "sm_accounts", "sm_characters", "sm_character_sections", "sm_audit", "sm_character_history", "sm_devices", "sm_runs", "sm_nodes" })
                Assert.IsTrue(created.Any(l => l.StartsWith("col " + table + ".")), table);
            foreach (string column in new[] { "sm_hosts.incarnation", "sm_accounts.banned_until_ms", "sm_accounts.ban_id", "sm_accounts.session_gen", "sm_characters.xfer_secret_hash", "sm_characters.xfer_state",
                                              "sm_characters.xfer_to_generation", "sm_characters.redeemed_by_binding", "sm_characters.redeemed_by_node", "sm_characters.redeemed_by_conn", "sm_character_history.sections_gz",
                                              "sm_devices.token_hash", "sm_runs.host_generation", "sm_nodes.secret_version" })
                Assert.IsTrue(created.Any(l => l.StartsWith("col " + column + " ")), column);
        }

        [Test]
        public void ANewDatabase_NeedsNoMigration_AndHasItsFacts()
        {
            SqlOptions o = EmptyDatabase();
            Assert.AreEqual(MigrationState.Fresh, DatabaseMigrator.CheckSql(o).State);
            MigrationReport r = DatabaseMigrator.MigrateSql(o, new MigrateOptions());
            Assert.IsTrue(r.Success);
            Assert.IsTrue(r.Skipped, "nothing to migrate: a new database starts as schema 2");
            using (var db = new SqlCharacterDatabase(o))
            {
                Assert.AreEqual(SchemaVersions.Current, db.GetSchemaVersion());
                Assert.IsTrue(Ids.IsWellFormed(db.GetDbInstanceId()));
                Assert.IsTrue(db.CheckIntegrity().Ok);
            }
            Assert.AreEqual(MigrationState.Current, DatabaseMigrator.CheckSql(o).State);
            // opening twice keeps the instance id
            string id1, id2;
            using (var db = new SqlCharacterDatabase(o)) id1 = db.GetDbInstanceId();
            using (var db = new SqlCharacterDatabase(o)) id2 = db.GetDbInstanceId();
            Assert.AreEqual(id1, id2);
        }

        [Test]
        public void ADatabaseWithoutTables_AndNoPermissionToMakeThem_SaysSo()
        {
            SqlOptions o = EmptyDatabase();
            var e = Assert.Throws<DbUnavailableException>(() => new SqlCharacterDatabase(new SqlOptions { Dialect = o.Dialect, ConnectionString = o.ConnectionString, CreateSchema = false }));
            StringAssert.Contains("missing or unreadable", e.Message);
        }

        [Test]
        public void ANewerSchema_IsRefused_NeverMigrated()
        {
            SqlOptions o = LoadFixture();
            Assert.IsTrue(DatabaseMigrator.MigrateSql(o, Migrate(new FakeBackup())).Success);
            using (DbConnection c = Raw(o))
            using (DbCommand cmd = c.CreateCommand())
            {
                cmd.CommandText = "UPDATE sm_meta SET value = '3' WHERE key = 'schema_version'";
                cmd.ExecuteNonQuery();
            }
            DbSchemaException e = Assert.Throws<DbSchemaException>(() => new SqlCharacterDatabase(o));
            Assert.AreEqual(3, e.FoundVersion);
            Assert.IsFalse(e.NeedsMigration);
            Assert.AreEqual(MigrationState.Newer, DatabaseMigrator.CheckSql(o).State);
            var backup = new FakeBackup();
            Assert.IsFalse(DatabaseMigrator.MigrateSql(o, Migrate(backup)).Success);
            Assert.AreEqual(0, backup.Calls);
        }

        [Test]
        public void AStage1Build_RefusesASchema2Database_ItsOwnCheckSaysNewer()
        {
            SqlOptions o = LoadFixture();
            Assert.IsTrue(DatabaseMigrator.MigrateSql(o, Migrate(new FakeBackup())).Success);
            // Stage 1's CheckSchemaVersion reads exactly this row and refuses when it is greater than the 1 it knows
            string value = Scalar(o, "SELECT value FROM sm_meta WHERE key = 'schema_version'").ToString();
            Assert.Greater(int.Parse(value), 1, "a Stage 1 build finds schema " + value + " and refuses to run");
        }

        // ------------------------------------------------------------------ the real backups
        [Test]
        public void TheRealBackupTool_MakesABackupTheMigrationRecords()
        {
            SqlOptions o = LoadFixture();
            string dir = Stage1Fixtures.TempDir("backup");
            try
            {
                MigrationReport report = DatabaseMigrator.MigrateSql(o, Migrate(RealBackup(dir)));
                Assert.IsTrue(report.Success, report.ToString());
                Assert.IsTrue(File.Exists(report.BackupLocation), report.BackupLocation);
                Assert.Greater(new FileInfo(report.BackupLocation).Length, 1000);
                StringAssert.Contains("-v1-", Path.GetFileName(report.BackupLocation));
                AfterRealBackup(report.BackupLocation);
            }
            finally
            {
                Stage1Fixtures.DeleteQuietly(dir);
            }
        }

        protected virtual void AfterRealBackup(string backupFile) { }

        [Test]
        public void ADeclaredBackup_IsRecordedAsTheOperatorsWord()
        {
            SqlOptions o = LoadFixture();
            MigrationReport report = DatabaseMigrator.MigrateSql(o, Migrate(new DeclaredBackup("PITR base backup of 2026-11-26 03:00")));
            Assert.IsTrue(report.Success);
            StringAssert.Contains("PITR", report.BackupLocation);
            Assert.Throws<ArgumentException>(() => new DeclaredBackup(" "));
        }
    }

    public class SqliteMigrationTests : SqlMigrationTests
    {
        private string dir;
        private string file;

        protected override string FixtureName => "sqlite";
        protected override SqlDialectKind Dialect => SqlDialectKind.Sqlite;

        private void Need()
        {
            if (!SqlCharacterDatabase.IsDriverAvailable(SqlDialectKind.Sqlite))
                Assert.Ignore("No SQLite driver is installed.");
        }

        protected override SqlOptions LoadFixture()
        {
            Need();
            Cleanup();
            dir = Stage1Fixtures.TempDir("sqlite");
            file = Path.Combine(dir, "characters.db");
            File.Copy(Path.Combine(Stage1Fixtures.Dir(), "sqlite", "characters.db"), file);
            return new SqlOptions { Dialect = SqlDialectKind.Sqlite, ConnectionString = "Data Source=" + file + ";Pooling=False" };
        }

        protected override SqlOptions EmptyDatabase()
        {
            Need();
            Cleanup();
            dir = Stage1Fixtures.TempDir("sqlite");
            file = Path.Combine(dir, "characters.db");
            return new SqlOptions { Dialect = SqlDialectKind.Sqlite, ConnectionString = "Data Source=" + file + ";Pooling=False" };
        }

        protected override IBackupStrategy RealBackup(string directory) => new SqliteFileBackup(directory);

        protected override void AfterRealBackup(string backupFile)
        {
            // the backup is a Stage 1 database with everything in it
            MigrationCheck check = DatabaseMigrator.CheckSql(new SqlOptions { Dialect = SqlDialectKind.Sqlite, ConnectionString = "Data Source=" + backupFile });
            Assert.AreEqual(MigrationState.NeedsMigration, check.State);
            Assert.AreEqual(4, check.Counts["accounts"]);
            Assert.AreEqual(10, check.Counts["characters"]);
        }

        protected override void Cleanup()
        {
            if (dir == null)
                return;
            Microsoft_Data_Sqlite_ClearPools();
            Stage1Fixtures.DeleteQuietly(dir);
            dir = null;
        }

        private static void Microsoft_Data_Sqlite_ClearPools()
        {
            try
            {
                Type t = Type.GetType("Microsoft.Data.Sqlite.SqliteConnection, Microsoft.Data.Sqlite", false);
                if (t != null)
                    t.GetMethod("ClearAllPools")?.Invoke(null, null);
            }
            catch (Exception) { }
        }
    }

    public class PostgresMigrationTests : SqlMigrationTests
    {
        private string connection;

        protected override string FixtureName => "postgres";
        protected override SqlDialectKind Dialect => SqlDialectKind.PostgreSql;

        private SqlOptions Options()
        {
            connection = Environment.GetEnvironmentVariable("SM_TEST_POSTGRES");
            if (string.IsNullOrEmpty(connection) || !SqlCharacterDatabase.IsDriverAvailable(SqlDialectKind.PostgreSql))
                Assert.Ignore("Set SM_TEST_POSTGRES to a test database's connection string (and install Npgsql) to run the PostgreSQL tests.");
            // no pooling: a killed process's connection really closes, and the server rolls its transaction back
            return new SqlOptions { Dialect = SqlDialectKind.PostgreSql, ConnectionString = connection + ";Pooling=false" };
        }

        protected override SqlOptions EmptyDatabase()
        {
            SqlOptions o = Options();
            SqlCharacterDatabase.DropAll(o);
            return o;
        }

        protected override SqlOptions LoadFixture()
        {
            SqlOptions o = Options();
            SqlCharacterDatabase.DropAll(o);
            using (DbConnection c = Raw(o))
                foreach (string statement in Statements(File.ReadAllText(Path.Combine(Stage1Fixtures.Dir(), "postgres", "stage1.sql"), Encoding.UTF8)))
                    using (DbCommand cmd = c.CreateCommand())
                    {
                        cmd.CommandText = statement;
                        cmd.ExecuteNonQuery();
                    }
            return o;
        }

        /// <summary>The statements of a plain pg_dump: split at ';' outside quotes, comments and psql meta-commands dropped.</summary>
        internal static IEnumerable<string> Statements(string script)
        {
            var current = new StringBuilder();
            bool quote = false;
            foreach (string rawLine in script.Replace("\r\n", "\n").Split('\n'))
            {
                string line = rawLine;
                if (!quote && (line.StartsWith("--", StringComparison.Ordinal) || line.StartsWith("\\", StringComparison.Ordinal)))
                    continue;
                foreach (char ch in line)
                {
                    if (ch == '\'')
                        quote = !quote;
                    current.Append(ch);
                    if (ch == ';' && !quote)
                    {
                        string statement = current.ToString().Trim();
                        current.Clear();
                        if (statement.Length > 1)
                            yield return statement;
                    }
                }
                current.Append('\n');
            }
            string rest = current.ToString().Trim();
            if (rest.Length > 0)
                yield return rest;
        }

        protected override IBackupStrategy RealBackup(string directory)
        {
            if (!HasPgDump())
                Assert.Ignore("pg_dump is not installed here.");
            return new PgDumpBackup(directory);
        }

        private static bool HasPgDump()
        {
            try
            {
                var psi = new ProcessStartInfo("pg_dump", "--version") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
                using (Process p = Process.Start(psi))
                {
                    p.WaitForExit(10_000);
                    return p.ExitCode == 0;
                }
            }
            catch (Exception)
            {
                return false;
            }
        }

        protected override void AfterRealBackup(string backupFile)
        {
            // a custom-format archive: it starts with PGDMP
            byte[] head = new byte[5];
            using (var fs = File.OpenRead(backupFile))
                fs.Read(head, 0, 5);
            Assert.AreEqual("PGDMP", Encoding.ASCII.GetString(head));
        }

        [Test]
        public void TheFixtureLoader_SplitsAPgDump_IntoItsStatements()
        {
            string[] statements = Statements("SET a = 1;\n-- comment\n\\restrict x\nINSERT INTO t VALUES ('a;b', 'it''s');\nSELECT 1;\n").ToArray();
            Assert.AreEqual(3, statements.Length);
            StringAssert.Contains("'a;b'", statements[1]);
            StringAssert.Contains("it''s", statements[1]);
        }
    }
}
#endif
