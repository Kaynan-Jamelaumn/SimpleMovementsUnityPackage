using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Text;

namespace GameNet.Persistence
{
    /// <summary>
    /// The SQL schema, as DDL. A new database is the Stage 1 tables plus <see cref="Upgrade"/> - the same statements a migration runs on a Stage 1 database - so a migrated database and a
    /// new one have exactly the same structure by construction. Every change is EXPAND-ONLY: columns are added with a default, tables and indexes are added, nothing is dropped or renamed.
    /// </summary>
    internal static class SqlSchema
    {
        public const string UniqueNameIndex = "CREATE UNIQUE INDEX IF NOT EXISTS ux_sm_characters_name ON sm_characters (name_key) WHERE deleted_ms = 0";

        /// <summary>Every table, in an order that can be dropped one after the other.</summary>
        public static readonly string[] AllTables =
        {
            "sm_audit", "sm_character_sections", "sm_character_history", "sm_devices", "sm_runs", "sm_nodes", "sm_characters", "sm_accounts", "sm_hosts", "sm_meta",
        };

        /// <summary>The tables of the schema Stage 1 made (schema 1), exactly.</summary>
        public static List<string> V1Tables(bool pg)
        {
            string auditId = pg ? "id BIGSERIAL PRIMARY KEY" : "id INTEGER PRIMARY KEY AUTOINCREMENT";
            return new List<string>
            {
                "CREATE TABLE IF NOT EXISTS sm_meta (key TEXT PRIMARY KEY, value TEXT NOT NULL)",
                "CREATE TABLE IF NOT EXISTS sm_hosts (server_id TEXT PRIMARY KEY, generation BIGINT NOT NULL, started_ms BIGINT NOT NULL)",
                "CREATE TABLE IF NOT EXISTS sm_accounts (" +
                    "id TEXT PRIMARY KEY, name TEXT NOT NULL, name_key TEXT NOT NULL UNIQUE, password_hash TEXT NOT NULL, " +
                    "created_ms BIGINT NOT NULL, last_login_ms BIGINT NOT NULL DEFAULT 0, banned INTEGER NOT NULL DEFAULT 0, ban_reason TEXT NOT NULL DEFAULT '')",
                "CREATE TABLE IF NOT EXISTS sm_characters (" +
                    "id TEXT PRIMARY KEY, account_id TEXT NOT NULL, name TEXT NOT NULL, name_key TEXT NOT NULL, " +
                    "created_ms BIGINT NOT NULL, last_played_ms BIGINT NOT NULL, deleted_ms BIGINT NOT NULL DEFAULT 0, " +
                    "version BIGINT NOT NULL, epoch BIGINT NOT NULL DEFAULT 0, last_nonce TEXT NOT NULL DEFAULT '', last_transfer_id TEXT NOT NULL DEFAULT '', " +
                    "lease_server TEXT NOT NULL DEFAULT '', lease_generation BIGINT NOT NULL DEFAULT 0, lease_realm TEXT NOT NULL DEFAULT '', " +
                    "lease_state INTEGER NOT NULL DEFAULT 0, lease_expires_ms BIGINT NOT NULL DEFAULT 0, " +
                    "xfer_id TEXT NOT NULL DEFAULT '', xfer_from_server TEXT NOT NULL DEFAULT '', xfer_from_generation BIGINT NOT NULL DEFAULT 0, " +
                    "xfer_from_realm TEXT NOT NULL DEFAULT '', xfer_to_server TEXT NOT NULL DEFAULT '', xfer_to_realm TEXT NOT NULL DEFAULT '', " +
                    "xfer_created_ms BIGINT NOT NULL DEFAULT 0, xfer_expires_ms BIGINT NOT NULL DEFAULT 0, xfer_version BIGINT NOT NULL DEFAULT 0)",
                UniqueNameIndex,
                "CREATE INDEX IF NOT EXISTS ix_sm_characters_account ON sm_characters (account_id)",
                "CREATE TABLE IF NOT EXISTS sm_character_sections (" +
                    "character_id TEXT NOT NULL, name TEXT NOT NULL, data TEXT NOT NULL, version BIGINT NOT NULL, PRIMARY KEY (character_id, name))",
                "CREATE TABLE IF NOT EXISTS sm_audit (" + auditId + ", at_ms BIGINT NOT NULL, kind TEXT NOT NULL, " +
                    "character_id TEXT NOT NULL DEFAULT '', account_id TEXT NOT NULL DEFAULT '', server_id TEXT NOT NULL DEFAULT '', detail TEXT NOT NULL DEFAULT '')",
                "CREATE INDEX IF NOT EXISTS ix_sm_audit_character ON sm_audit (character_id, id)",
            };
        }

        /// <summary>Schema 1 -> schema 2, expand-only. In a migration these run inside the one transaction, after which the version is recorded.</summary>
        public static List<string> Upgrade(bool pg)
        {
            string add = pg ? " ADD COLUMN IF NOT EXISTS " : " ADD COLUMN ";
            string blob = pg ? "BYTEA" : "BLOB";
            return new List<string>
            {
                "ALTER TABLE sm_hosts" + add + "incarnation TEXT NOT NULL DEFAULT ''",
                "ALTER TABLE sm_accounts" + add + "banned_until_ms BIGINT NOT NULL DEFAULT 0",
                "ALTER TABLE sm_accounts" + add + "ban_id TEXT NOT NULL DEFAULT ''",
                "ALTER TABLE sm_accounts" + add + "session_gen BIGINT NOT NULL DEFAULT 1",
                "ALTER TABLE sm_accounts" + add + "first_entered_ms BIGINT NOT NULL DEFAULT 0",
                "ALTER TABLE sm_characters" + add + "xfer_secret_hash TEXT NOT NULL DEFAULT ''",
                "ALTER TABLE sm_characters" + add + "xfer_state INTEGER NOT NULL DEFAULT 0",
                "ALTER TABLE sm_characters" + add + "xfer_to_generation BIGINT NOT NULL DEFAULT 0",
                "ALTER TABLE sm_characters" + add + "redeemed_by_binding TEXT NOT NULL DEFAULT ''",
                "ALTER TABLE sm_characters" + add + "redeemed_by_node TEXT NOT NULL DEFAULT ''",
                "ALTER TABLE sm_characters" + add + "redeemed_by_conn BIGINT NOT NULL DEFAULT 0",
                "ALTER TABLE sm_characters" + add + "redeemed_ms BIGINT NOT NULL DEFAULT 0",
                "CREATE UNIQUE INDEX IF NOT EXISTS ux_sm_characters_xfer ON sm_characters (xfer_id) WHERE xfer_id <> ''",   // a transfer id belongs to one character: two connections cannot both begin it
                "CREATE INDEX IF NOT EXISTS ix_sm_audit_at ON sm_audit (at_ms)",
                "CREATE TABLE IF NOT EXISTS sm_character_history (" +
                    "character_id TEXT NOT NULL, version BIGINT NOT NULL, at_ms BIGINT NOT NULL, server_id TEXT NOT NULL DEFAULT '', epoch BIGINT NOT NULL DEFAULT 0, " +
                    "reason TEXT NOT NULL DEFAULT '', section_count INTEGER NOT NULL DEFAULT 0, sections_gz " + blob + " NOT NULL, PRIMARY KEY (character_id, version))",
                "CREATE INDEX IF NOT EXISTS ix_sm_history_at ON sm_character_history (at_ms)",
                "CREATE TABLE IF NOT EXISTS sm_devices (" +
                    "token_hash TEXT PRIMARY KEY, prev_hash TEXT NOT NULL DEFAULT '', account_id TEXT NOT NULL, created_ms BIGINT NOT NULL, expires_ms BIGINT NOT NULL, " +
                    "last_used_ms BIGINT NOT NULL, rotated_ms BIGINT NOT NULL DEFAULT 0, session_gen BIGINT NOT NULL DEFAULT 1, source TEXT NOT NULL DEFAULT '', retired_hash TEXT NOT NULL DEFAULT '')",
                "CREATE INDEX IF NOT EXISTS ix_sm_devices_account ON sm_devices (account_id)",
                "CREATE INDEX IF NOT EXISTS ix_sm_devices_prev ON sm_devices (prev_hash) WHERE prev_hash <> ''",
                // plain indexes for the lookups of a presented token by its previous and its retired hash: a partial index is not usable by a PREPARED statement with a generic plan (the planner cannot prove the parameter is not empty)
                "CREATE INDEX IF NOT EXISTS ix_sm_devices_prev_all ON sm_devices (prev_hash)",
                "CREATE INDEX IF NOT EXISTS ix_sm_devices_retired ON sm_devices (retired_hash)",
                "CREATE TABLE IF NOT EXISTS sm_runs (" +
                    "run_id TEXT PRIMARY KEY, host_id TEXT NOT NULL DEFAULT '', host_generation BIGINT NOT NULL DEFAULT 0, state INTEGER NOT NULL DEFAULT 0, " +
                    "members TEXT NOT NULL DEFAULT '', created_ms BIGINT NOT NULL DEFAULT 0, expires_ms BIGINT NOT NULL DEFAULT 0, attempts INTEGER NOT NULL DEFAULT 0)",
                "CREATE TABLE IF NOT EXISTS sm_nodes (" +
                    "node_id TEXT PRIMARY KEY, role TEXT NOT NULL DEFAULT '', serial BIGINT NOT NULL DEFAULT 0, advertise_host TEXT NOT NULL DEFAULT '', " +
                    "advertise_port INTEGER NOT NULL DEFAULT 0, secret_version BIGINT NOT NULL DEFAULT 0, revoked INTEGER NOT NULL DEFAULT 0)",
            };
        }
    }

    public sealed partial class SqlCharacterDatabase
    {
        /// <summary>
        /// Drops every table of the character database (a developer's reset of a test or local database). EVERYTHING in them is lost.
        /// </summary>
        public static void DropAll(SqlOptions options)
        {
            using (var db = new SqlCharacterDatabase(new SqlOptions
            {
                Dialect = options.Dialect, ConnectionString = options.ConnectionString, ConnectionFactory = options.ConnectionFactory,
                CommandTimeoutSeconds = options.CommandTimeoutSeconds, CreateSchema = false, Log = options.Log, SkipSchemaCheck = true,
            }))
            {
                lock (db.gate)
                {
                    foreach (string table in SqlSchema.AllTables)
                        db.Exec("DROP TABLE IF EXISTS " + table);
                }
            }
        }

        // ================================================================== schema
        private bool TableExists(string name)
        {
            object v = pg
                ? Scalar("SELECT 1 FROM information_schema.tables WHERE table_schema = current_schema() AND table_name = @t", "t", name)
                : Scalar("SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = @t", "t", name);
            return v != null && !(v is DBNull);
        }

        private bool AnyTable()
        {
            foreach (string t in SqlSchema.AllTables)
                if (TableExists(t))
                    return true;
            return false;
        }

        /// <summary>Creates the tables when there are NONE (a new database is schema 2 at once). An existing database is never changed here.</summary>
        private void EnsureSchema()
        {
            try
            {
                Exec(pg ? "BEGIN" : "BEGIN IMMEDIATE");
                // two servers starting together must not both create the tables
                if (pg)
                    Exec("SELECT pg_advisory_xact_lock(727274001)");
                if (!AnyTable())
                {
                    foreach (string sql in SqlSchema.V1Tables(pg))
                        Exec(sql);
                    foreach (string sql in SqlSchema.Upgrade(pg))
                        Exec(sql);
                    InsertMetaDefaults(true);
                }
                Exec("COMMIT");
            }
            catch (Exception e)
            {
                TryRollback();
                throw new DbUnavailableException("The database tables could not be created: " + e.Message, e);
            }
        }

        private bool ColumnExists(string table, string column)
        {
            if (pg)
            {
                object v = Scalar("SELECT 1 FROM information_schema.columns WHERE table_schema = current_schema() AND table_name = @t AND column_name = @c", "t", table, "c", column);
                return v != null && !(v is DBNull);
            }
            using (DbCommand cmd = Command("PRAGMA table_info(" + table + ")"))
            using (DbDataReader r = cmd.ExecuteReader())
                while (r.Read())
                    if (string.Equals(S(r, 1), column, StringComparison.OrdinalIgnoreCase))
                        return true;
            return false;
        }

        /// <summary>
        /// A schema 2 database written by an earlier build of schema 2 has no <c>first_entered_ms</c> on its accounts: the column is added (expand-only, default 0) and filled from the characters that were
        /// ever leased and from the last login, as the migration does. Nothing else about a schema 2 database is changed by a server start.
        /// </summary>
        private void EnsureFirstEnteredColumn()
        {
            if (ColumnExists("sm_accounts", "first_entered_ms"))
                return;
            Exec("ALTER TABLE sm_accounts ADD COLUMN first_entered_ms BIGINT NOT NULL DEFAULT 0");
            Exec("UPDATE sm_accounts SET first_entered_ms = COALESCE((SELECT MIN(CASE WHEN c.last_played_ms > 0 THEN c.last_played_ms ELSE 1 END) FROM sm_characters c " +
                 "WHERE c.account_id = sm_accounts.id AND c.epoch > 0), CASE WHEN last_login_ms > 0 THEN last_login_ms ELSE 0 END) WHERE first_entered_ms = 0");
        }

        /// <summary>
        /// A schema 2 database written before device tokens had a tombstone has no <c>retired_hash</c> on <c>sm_devices</c>: the column and the two plain lookup indexes are added (expand-only, default empty: no token is a tombstone yet).
        /// </summary>
        private void EnsureRetiredHashColumn()
        {
            if (ColumnExists("sm_devices", "retired_hash"))
                return;
            Exec("ALTER TABLE sm_devices ADD COLUMN retired_hash TEXT NOT NULL DEFAULT ''");
            Exec("CREATE INDEX IF NOT EXISTS ix_sm_devices_prev_all ON sm_devices (prev_hash)");
            Exec("CREATE INDEX IF NOT EXISTS ix_sm_devices_retired ON sm_devices (retired_hash)");
        }

        /// <summary>The facts a new schema 2 database starts with. The version goes in last.</summary>
        private void InsertMetaDefaults(bool withVersion)
        {
            Exec("INSERT INTO sm_meta (key, value) VALUES (@k, @v) ON CONFLICT (key) DO NOTHING", "k", MetaKeys.DbInstanceId, "v", Ids.New());
            Exec("INSERT INTO sm_meta (key, value) VALUES (@k, @v) ON CONFLICT (key) DO NOTHING", "k", MetaKeys.NameKeyAlgo, "v", NameKeys.AlgorithmId);
            if (withVersion)
                Exec("INSERT INTO sm_meta (key, value) VALUES (@k, @v) ON CONFLICT (key) DO NOTHING", "k", MetaKeys.SchemaVersion, "v", SchemaVersion.ToString(CultureInfo.InvariantCulture));
        }

        /// <summary>
        /// What a server start does: LOOKS. Older schema: refused with the instruction to run the migration; newer: refused. Nothing is changed.
        /// </summary>
        private void CheckSchemaVersion()
        {
            int found;
            try
            {
                string v = MetaText(MetaKeys.SchemaVersion);
                found = v != null && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : 0;
            }
            catch (Exception e)
            {
                throw new DbUnavailableException("The database tables are missing or unreadable (turn Create Schema on, or run the schema script): " + e.Message, e);
            }
            if (found == 0)
                throw new DbUnavailableException("The database tables are missing or unreadable (turn Create Schema on, or run the schema script).");
            if (found > SchemaVersion)
                throw new DbSchemaException("The database was made by a newer version of the game (schema " + found + ", this build knows " + SchemaVersion + ").", found, SchemaVersion);
            if (found < SchemaVersion)
                throw new DbSchemaException(
                    "The database was made by Stage 1 (schema " + found + ") and this build needs schema " + SchemaVersion + ". It is not changed by a server start: run the migration " +
                    "(DatabaseMigrator.MigrateSql, which first takes a backup the operator tool supplies).", found, SchemaVersion);
            // a schema 2 database that lost its instance id (hand-edited, restored from a partial dump) gets one now
            InTransaction(true, () =>
            {
                InsertMetaDefaults(false);
                EnsureFirstEnteredColumn();
                EnsureRetiredHashColumn();
                return true;
            });
            string algo = MetaText(MetaKeys.NameKeyAlgo);
            if (algo != null && algo != NameKeys.AlgorithmId && options.Log != null)
                options.Log("The character name keys were made by '" + algo + "' but this build computes '" + NameKeys.AlgorithmId + "': run the migrator's re-key step, or name uniqueness is only partly enforced.");
        }

        /// <summary>The schema as a script (what <c>Create Schema</c> runs), for people who prefer to run it themselves.</summary>
        public static string SchemaScript(SqlDialectKind dialect)
        {
            bool p = dialect == SqlDialectKind.PostgreSql;
            var sb = new StringBuilder();
            sb.AppendLine("-- Simple Movements character database, schema version " + SchemaVersion + " (" + (p ? "PostgreSQL" : "SQLite") + ")");
            sb.AppendLine("-- A new database: run all of it. A Stage 1 database is NOT changed by a server start: migrate it with DatabaseMigrator (it takes a backup first).");
            sb.AppendLine("-- Part 1: the Stage 1 tables.");
            foreach (string sql in SqlSchema.V1Tables(p))
                sb.AppendLine(sql + ";");
            sb.AppendLine("-- Part 2: schema 2 (expand-only: columns with defaults, new tables and indexes).");
            foreach (string sql in SqlSchema.Upgrade(p))
                sb.AppendLine(sql + ";");
            sb.AppendLine("-- Part 3: the facts of a new database (the server fills in db_instance_id and name_key_algo when it opens; the version is written last).");
            sb.AppendLine("INSERT INTO sm_meta (key, value) VALUES ('schema_version', '" + SchemaVersion + "') ON CONFLICT (key) DO NOTHING;");
            return sb.ToString();
        }

        // ================================================================== looking at a database (no changes)
        /// <summary>The schema a database holds, without changing anything (what a server start asks first).</summary>
        public static MigrationCheck CheckSchema(SqlOptions options)
        {
            var check = new MigrationCheck();
            try
            {
                using (var db = new SqlCharacterDatabase(new SqlOptions
                {
                    Dialect = options.Dialect, ConnectionString = options.ConnectionString, ConnectionFactory = options.ConnectionFactory,
                    CommandTimeoutSeconds = options.CommandTimeoutSeconds, CreateSchema = false, SkipSchemaCheck = true, Log = options.Log,
                }))
                {
                    lock (db.gate)
                    {
                        if (!db.TableExists("sm_meta"))
                        {
                            if (db.AnyTable())
                            {
                                check.State = MigrationState.Unreadable;
                                check.Message = "some tables of the character database exist but sm_meta does not";
                            }
                            else
                            {
                                check.State = MigrationState.Fresh;
                                check.Message = "there are no tables yet: a new database starts as schema 2";
                            }
                            return check;
                        }
                        string v = db.MetaText(MetaKeys.SchemaVersion);
                        int found = v != null && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : 0;
                        check.FoundVersion = found;
                        if (found == SchemaVersions.Current)
                        {
                            check.State = MigrationState.Current;
                            check.Message = "schema 2";
                            string algo = db.MetaText(MetaKeys.NameKeyAlgo);
                            if (algo != null && algo != NameKeys.AlgorithmId)
                            {
                                check.NameKeysStale = true;
                                check.Message = "schema 2, but the character name keys were made by '" + algo + "' and this build computes '" + NameKeys.AlgorithmId + "': run the migrator's re-key step";
                            }
                        }
                        else if (found == SchemaVersions.Stage1)
                        {
                            check.State = MigrationState.NeedsMigration;
                            check.Message = "the database was made by Stage 1 (schema 1): run the migration, which first takes a backup";
                        }
                        else if (found > SchemaVersions.Current)
                        {
                            check.State = MigrationState.Newer;
                            check.Message = "the database was made by a newer build (schema " + found + "): this build must not open it";
                        }
                        else
                        {
                            check.State = MigrationState.Unreadable;
                            check.Message = "the schema version is missing or unknown";
                        }
                        if (check.State == MigrationState.Current || check.State == MigrationState.NeedsMigration)
                        {
                            var counts = new SortedDictionary<string, long>(StringComparer.Ordinal);
                            db.CountsSql(counts, found >= SchemaVersions.Current);
                            check.Counts = counts;
                        }
                    }
                }
            }
            catch (Exception e)
            {
                check.State = MigrationState.Unreadable;
                check.Message = "the database could not be read: " + e.Message;
            }
            return check;
        }

        private long Count(string sql) => Convert.ToInt64(Scalar(sql), CultureInfo.InvariantCulture);

        /// <summary>What the database holds, counted. <paramref name="v2"/>: the schema 2 columns exist (a pending hand-off then excludes the ones that ended).</summary>
        private void CountsSql(SortedDictionary<string, long> into, bool v2)
        {
            into["accounts"] = Count("SELECT COUNT(*) FROM sm_accounts");
            into["characters"] = Count("SELECT COUNT(*) FROM sm_characters WHERE deleted_ms = 0");
            into["characters.deleted"] = Count("SELECT COUNT(*) FROM sm_characters WHERE deleted_ms <> 0");
            into["sections"] = Count("SELECT COUNT(*) FROM sm_character_sections");
            into["leases"] = Count("SELECT COUNT(*) FROM sm_characters WHERE lease_state <> 0");
            into["transfers"] = Count(v2 ? "SELECT COUNT(*) FROM sm_characters WHERE xfer_id <> '' AND xfer_state NOT IN (4, 5)" : "SELECT COUNT(*) FROM sm_characters WHERE xfer_id <> ''");
            into["audit"] = Count("SELECT COUNT(*) FROM sm_audit");
            into["hosts"] = Count("SELECT COUNT(*) FROM sm_hosts");
        }

        // ================================================================== the migration
        /// <summary>
        /// Migrates a Stage 1 database to schema 2: the backup strategy first (no strategy, no migration), then ONE transaction under the advisory lock that adds the columns and tables, fixes the data,
        /// recomputes the name keys (reporting collisions) and records the version LAST. Killed at any statement, the transaction is rolled back by the server and the old data is untouched; run again,
        /// it finishes. Idempotent: a database that is schema 2 already is left alone.
        /// </summary>
        internal static MigrationReport MigrateSchema(SqlOptions options, MigrateOptions migrate)
        {
            var report = new MigrationReport { FromVersion = SchemaVersions.Stage1 };
            MigrationCheck check = CheckSchema(options);
            report.FromVersion = check.FoundVersion;
            bool rekeyOnly = check.State == MigrationState.Current && check.NameKeysStale;
            if ((check.State == MigrationState.Fresh || check.State == MigrationState.Current) && !rekeyOnly)
            {
                report.Success = true;
                report.Skipped = true;
                report.Message = check.State == MigrationState.Fresh ? "there is no database yet: a new one starts as schema 2" : "the database is schema 2 already";
                return report;
            }
            if (check.State != MigrationState.NeedsMigration && !rekeyOnly)
            {
                report.Message = check.Message;
                return report;
            }
            if (migrate.Backup == null)
            {
                report.Message = "no backup strategy was given: a migration without a backup is refused (supply a PgDumpBackup, a SqliteFileBackup, or a DeclaredBackup for a backup you made yourself)";
                return report;
            }
            using (var db = new SqlCharacterDatabase(new SqlOptions
            {
                Dialect = options.Dialect, ConnectionString = options.ConnectionString, ConnectionFactory = options.ConnectionFactory,
                CommandTimeoutSeconds = Math.Max(options.CommandTimeoutSeconds, 120), CreateSchema = false, SkipSchemaCheck = true, Log = options.Log,
            }))
                return db.RunMigration(options, migrate, report, rekeyOnly);
        }

        private MigrationReport RunMigration(SqlOptions original, MigrateOptions m, MigrationReport report, bool rekeyOnly)
        {
            lock (gate)
            {
                long now = m.Clock != null ? m.Clock() : UnixTime.NowMs();
                Action<string> step = m.Step ?? (_ => { });
                // 1) the backup, before anything is changed
                step("backup.begin");
                // Another migrator may have finished while this one was getting here (or waiting for its turn): a backup taken now would be a copy of the NEW schema, filed as the pre-migration one.
                if (AnotherMigrationFinished(rekeyOnly))
                {
                    report.Success = true;
                    report.Skipped = true;
                    report.Message = "another migration finished first";
                    return report;
                }
                BackupResult backup;
                try
                {
                    backup = m.Backup.Backup(new BackupRequest { Dialect = original.Dialect, ConnectionString = original.ConnectionString, Connection = Connection(), NowMs = now, Reason = rekeyOnly ? "re-key of the character names" : "migration to schema 2" });
                }
                catch (MigrationKilled)
                {
                    throw;
                }
                catch (Exception e)
                {
                    report.Message = "the backup failed, so nothing was changed: " + e.Message;
                    return report;
                }
                if (backup == null || !backup.Ok)
                {
                    report.Message = "the backup failed, so nothing was changed: " + (backup != null ? backup.Message : "no answer");
                    return report;
                }
                if (AnotherMigrationFinished(rekeyOnly))
                {
                    // it happened while the dump was running: whether the dump saw the old or the new schema is not known, so it is not offered as the backup of anything
                    report.Success = true;
                    report.Skipped = true;
                    report.Message = "another migration finished first (the backup that was taken meanwhile is not recorded: " + backup.Location + ")";
                    return report;
                }
                report.BackupLocation = backup.Location;
                step("backup.done");

                // 2) one transaction
                int n = 0;
                void Run(string sql, params object[] args)
                {
                    step("sql." + (n++));
                    Exec(sql, args);
                }
                try
                {
                    step("tx.begin");
                    Exec(pg ? "BEGIN" : "BEGIN IMMEDIATE");
                    if (pg)
                        Run("SELECT pg_advisory_xact_lock(727274001)");
                    // under the lock another migrator may have finished first
                    string v = MetaText(MetaKeys.SchemaVersion);
                    bool done = v != null && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int have) && have >= SchemaVersions.Current;
                    if (rekeyOnly)
                        done = done && MetaText(MetaKeys.NameKeyAlgo) == NameKeys.AlgorithmId;
                    if (done)
                    {
                        Exec("COMMIT");
                        report.Success = true;
                        report.Skipped = true;
                        report.Message = "another migration finished first";
                        return report;
                    }
                    if (rekeyOnly)
                    {
                        // a schema 2 database: only the name keys are made again (the unique index is rebuilt in the same transaction, which proves they are unique)
                        string algo = MetaText(MetaKeys.NameKeyAlgo) ?? "";
                        CountsSql(report.Before, true);
                        RekeyNames(report, Run, m.NameKey);
                        Run("INSERT INTO sm_meta (key, value) VALUES (@k, @v) ON CONFLICT (key) DO UPDATE SET value = excluded.value", "k", MetaKeys.NameKeyAlgo, "v", NameKeys.AlgorithmId);
                        Run("INSERT INTO sm_audit (at_ms, kind, character_id, account_id, server_id, detail) VALUES (@at, @k, '', '', '', @d)",
                            "at", now, "k", AuditKinds.DbMigrated, "d", "character name keys '" + algo + "' -> '" + NameKeys.AlgorithmId + "'" + (report.NameCollisions.Count > 0 ? "; " + report.NameCollisions.Count + " name collision(s)" : ""));
                        foreach (NameCollision col in report.NameCollisions)
                            Run("INSERT INTO sm_audit (at_ms, kind, character_id, account_id, server_id, detail) VALUES (@at, @k, @c, '', '', @d)",
                                "at", now, "k", AuditKinds.NameCollision, "c", col.CharacterId, "d", "'" + col.Name + "' collides with '" + col.WinnerName + "' (" + col.WinnerId + "); keeps key '" + col.KeptKey + "'");
                    }
                    else
                    {
                        CountsSql(report.Before, false);
                        foreach (string sql in SqlSchema.Upgrade(pg))
                        {
                            if (ColumnAlreadyThere(sql))
                                step("sql." + (n++));   // SQLite has no ADD COLUMN IF NOT EXISTS: a column a schema script already added is not added twice, so the migration can always finish
                            else
                                Run(sql);
                        }
                        Run("UPDATE sm_characters SET xfer_state = 1 WHERE xfer_id <> ''");
                        // Stage 1 never recorded who played: an account with a leased character, or one that ever logged in, counts as having entered (erasing an account is not undone)
                        Run("UPDATE sm_accounts SET first_entered_ms = COALESCE((SELECT MIN(CASE WHEN c.last_played_ms > 0 THEN c.last_played_ms ELSE 1 END) FROM sm_characters c " +
                            "WHERE c.account_id = sm_accounts.id AND c.epoch > 0), CASE WHEN last_login_ms > 0 THEN last_login_ms ELSE 0 END) WHERE first_entered_ms = 0");
                        // bans get a reference the player can be told
                        var banned = new List<string>();
                        using (DbCommand cmd = Command("SELECT id FROM sm_accounts WHERE banned <> 0 AND ban_id = ''"))
                        using (DbDataReader r = cmd.ExecuteReader())
                            while (r.Read())
                                banned.Add(S(r, 0));
                        foreach (string id in banned)
                            Run("UPDATE sm_accounts SET ban_id = @b WHERE id = @id", "b", AccountRules.NewBanId(), "id", id);
                        RekeyNames(report, Run, m.NameKey);
                        InsertMetaDefaultsMigration(Run, now, report);
                        // Stage 1 allowed sections of 2,000,000 characters and no cap on a whole character: say which characters the new caps will not let GROW (they keep every byte)
                        int audited = 0;
                        foreach (KeyValuePair<string, string> o in FindOversize(policy.Sections))
                        {
                            report.Oversize.Add(o.Key + ": " + o.Value);
                            if (++audited <= 1000)
                                Run("INSERT INTO sm_audit (at_ms, kind, character_id, account_id, server_id, detail) VALUES (@at, @k, @c, '', '', @d)",
                                    "at", now, "k", AuditKinds.MigrationOversize, "c", o.Key, "d", AccountRules.Clip("oversize: " + o.Value, policy.MaxAuditDetailChars));
                        }
                        // the version is recorded LAST, in the same transaction
                        Run("INSERT INTO sm_meta (key, value) VALUES ('schema_version', '" + SchemaVersion + "') ON CONFLICT (key) DO UPDATE SET value = excluded.value");
                    }
                    step("tx.commit");
                    Exec("COMMIT");
                    report.Committed = true;
                }
                catch (MigrationKilled)
                {
                    throw; // a killed process does not roll back: the server does, when the connection drops
                }
                catch (Exception e)
                {
                    TryRollback();
                    report.Message = "the migration failed and was rolled back (the database is as it was): " + e.Message;
                    return report;
                }
                CountsSql(report.After, true);
                if (m.VerifyAfter)
                {
                    try
                    {
                        report.Integrity = CheckIntegrity();
                    }
                    catch (Exception e)
                    {
                        report.Message = "the migration was made, but the check of its result failed: " + e.Message;
                        return report;
                    }
                }
                report.Success = report.Integrity == null || report.Integrity.Ok;
                if (!report.Success)
                    report.Message = "the migrated database fails its integrity check: " + report.Integrity;
                return report;
            }
        }

        /// <summary>Is the migration that was about to be made already made (by another migrator)? Looks at the schema version and, for a re-key, the algorithm of the keys.</summary>
        private bool AnotherMigrationFinished(bool rekeyOnly)
        {
            try
            {
                string v = MetaText(MetaKeys.SchemaVersion);
                bool current = v != null && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int have) && have >= SchemaVersions.Current;
                return rekeyOnly ? current && MetaText(MetaKeys.NameKeyAlgo) == NameKeys.AlgorithmId : current;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>Characters whose sections are over the caps of <paramref name="p"/>: id and what is over (a section, the total, the number of sections).</summary>
        private List<KeyValuePair<string, string>> FindOversize(SectionPolicy p)
        {
            string len = ByteLength("data");
            var perCharacter = new SortedDictionary<string, List<KeyValuePair<string, long>>>(StringComparer.Ordinal);
            using (DbCommand cmd = Command("SELECT character_id, name, " + len + " FROM sm_character_sections WHERE " + len + " > @cap", "cap", p.MaxSectionBytes))
            using (DbDataReader r = cmd.ExecuteReader())
                while (r.Read())
                {
                    if (!perCharacter.TryGetValue(S(r, 0), out List<KeyValuePair<string, long>> list))
                        perCharacter[S(r, 0)] = list = new List<KeyValuePair<string, long>>();
                    list.Add(new KeyValuePair<string, long>(S(r, 1), L(r, 2)));
                }
            using (DbCommand cmd = Command("SELECT character_id FROM sm_character_sections GROUP BY character_id HAVING SUM(" + len + ") > @tot OR COUNT(*) > @cnt", "tot", p.MaxCharacterBytes, "cnt", p.MaxSectionsPerCharacter))
            using (DbDataReader r = cmd.ExecuteReader())
                while (r.Read())
                    if (!perCharacter.ContainsKey(S(r, 0)))
                        perCharacter[S(r, 0)] = new List<KeyValuePair<string, long>>();
            var found = new List<KeyValuePair<string, string>>();
            foreach (KeyValuePair<string, List<KeyValuePair<string, long>>> kv in perCharacter)
            {
                Dictionary<string, long> all = SectionBytes(kv.Key);
                string text = OversizeScan.Describe(p, all);
                if (text != null)
                    found.Add(new KeyValuePair<string, string>(kv.Key, text));
            }
            return found;
        }

        private static readonly System.Text.RegularExpressions.Regex AddColumn =
            new System.Text.RegularExpressions.Regex(@"^ALTER TABLE (\w+) ADD COLUMN (?:IF NOT EXISTS )?(\w+) ", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

        /// <summary>SQLite only: is the column that an <c>ALTER TABLE ... ADD COLUMN</c> statement adds there already? (PostgreSQL has IF NOT EXISTS.)</summary>
        private bool ColumnAlreadyThere(string sql)
        {
            if (pg)
                return false;
            System.Text.RegularExpressions.Match m = AddColumn.Match(sql);
            if (!m.Success)
                return false;
            using (DbCommand cmd = Command("PRAGMA table_info(" + m.Groups[1].Value + ")"))
            using (DbDataReader r = cmd.ExecuteReader())
                while (r.Read())
                    if (string.Equals(S(r, 1), m.Groups[2].Value, StringComparison.OrdinalIgnoreCase))
                        return true;
            return false;
        }

        private void RekeyNames(MigrationReport report, Action<string, object[]> run, Func<string, string> keyOf)
        {
            var entries = new List<NameKeyPlanner.Entry>();
            using (DbCommand cmd = Command("SELECT id, name, name_key, created_ms, deleted_ms FROM sm_characters"))
            using (DbDataReader r = cmd.ExecuteReader())
                while (r.Read())
                    entries.Add(new NameKeyPlanner.Entry { Id = S(r, 0), Name = S(r, 1), OldKey = S(r, 2), CreatedMs = L(r, 3), Deleted = L(r, 4) != 0 });
            NameKeyPlanner.Plan plan = NameKeyPlanner.Make(entries, keyOf ?? NameKeys.ForCharacter);
            report.NameCollisions.AddRange(plan.Collisions);
            // the unique index is dropped while the keys change (they may pass through each other's values) and made again, which proves they are unique
            run("DROP INDEX IF EXISTS ux_sm_characters_name", new object[0]);
            foreach (NameKeyPlanner.Entry e in entries)
                if (plan.NewKeys[e.Id] != e.OldKey)
                    run("UPDATE sm_characters SET name_key = @k WHERE id = @id", new object[] { "k", plan.NewKeys[e.Id], "id", e.Id });
            run(SqlSchema.UniqueNameIndex, new object[0]);
        }

        private void InsertMetaDefaultsMigration(Action<string, object[]> run, long now, MigrationReport report)
        {
            run("INSERT INTO sm_meta (key, value) VALUES (@k, @v) ON CONFLICT (key) DO NOTHING", new object[] { "k", MetaKeys.DbInstanceId, "v", Ids.New() });
            run("INSERT INTO sm_meta (key, value) VALUES (@k, @v) ON CONFLICT (key) DO UPDATE SET value = excluded.value", new object[] { "k", MetaKeys.NameKeyAlgo, "v", NameKeys.AlgorithmId });
            run("INSERT INTO sm_meta (key, value) VALUES (@k, @v) ON CONFLICT (key) DO UPDATE SET value = excluded.value", new object[] { "k", MetaKeys.MigratedFrom, "v", SchemaVersions.Stage1 + "@" + now });
            run("INSERT INTO sm_audit (at_ms, kind, character_id, account_id, server_id, detail) VALUES (@at, @k, '', '', '', @d)",
                new object[] { "at", now, "k", AuditKinds.DbMigrated, "d", "schema " + SchemaVersions.Stage1 + " -> " + SchemaVersions.Current + (report.NameCollisions.Count > 0 ? "; " + report.NameCollisions.Count + " name collision(s)" : "") });
            foreach (NameCollision col in report.NameCollisions)
                run("INSERT INTO sm_audit (at_ms, kind, character_id, account_id, server_id, detail) VALUES (@at, @k, @c, '', '', @d)",
                    new object[] { "at", now, "k", AuditKinds.NameCollision, "c", col.CharacterId, "d", "'" + col.Name + "' collides with '" + col.WinnerName + "' (" + col.WinnerId + "); keeps key '" + col.KeptKey + "'" });
        }
    }
}
