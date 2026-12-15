using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

namespace GameNet.Persistence
{
    // The explicit migration of a Stage 1 (schema 1) database to schema 2.
    //
    //   * A server start only CHECKS: an older schema is refused with "run the migration", a newer one is refused too. Nothing is changed by starting.
    //   * Migrate takes a BACKUP FIRST (a folder copy for the local-file database; a backup strategy the operator supplies for SQL), then changes the data,
    //     records the version LAST, is idempotent (migrating a migrated database does nothing) and crash-safe: killed at any step, the next run either
    //     finishes or finds the old data intact.
    //   * Verify checks the invariants of the result.
    // Plain C#, no UnityEngine. The steps are named and a test can kill the process model at each of them (MigrateOptions.Step).

    /// <summary>Where a database stands relative to this build.</summary>
    public enum MigrationState
    {
        /// <summary>Nothing there yet: it will be created as schema 2 directly (no migration step for a new database).</summary>
        Fresh,
        /// <summary>Schema 2: this build can use it.</summary>
        Current,
        /// <summary>Schema 1 (Stage 1): run the migration.</summary>
        NeedsMigration,
        /// <summary>Made by a newer build: this one must not touch it.</summary>
        Newer,
        /// <summary>Not a database of this game, or damaged.</summary>
        Unreadable,
    }

    /// <summary>The answer of a check (read-only).</summary>
    public sealed class MigrationCheck
    {
        public MigrationState State;
        public int FoundVersion;
        public int TargetVersion = SchemaVersions.Current;
        public string Message = "";
        /// <summary>
        /// A schema 2 database whose character name keys were made by another algorithm than this build's (<see cref="NameKeys.AlgorithmId"/>): the migrator's re-key step makes them again (backup first,
        /// collisions reported). The database is still <see cref="MigrationState.Current"/>: a server may start on it, with name uniqueness only partly enforced until then.
        /// </summary>
        public bool NameKeysStale;
        /// <summary>What the database holds (null when it could not be read).</summary>
        public SortedDictionary<string, long> Counts;

        public bool NeedsMigration => State == MigrationState.NeedsMigration;
        /// <summary>A server may start on it as it is.</summary>
        public bool CanStart => State == MigrationState.Fresh || State == MigrationState.Current;

        public override string ToString() => State + " (found " + FoundVersion + ", this build " + TargetVersion + "): " + Message;
    }

    /// <summary>What a migration did.</summary>
    public sealed class MigrationReport
    {
        public bool Success;
        /// <summary>
        /// The change was made and is permanent (the folder or database IS schema 2 now). It can be true while <see cref="Success"/> is false: the integrity check of the result found problems in the
        /// DATA (an orphan character, say) - the migration did run, nothing was lost, and the findings are in <see cref="Integrity"/>.
        /// </summary>
        public bool Committed;
        /// <summary>Nothing to do: the database was new, or already schema 2.</summary>
        public bool Skipped;
        public int FromVersion;
        public int ToVersion = SchemaVersions.Current;
        /// <summary>Where the backup is (a folder, a file, or the operator's own description).</summary>
        public string BackupLocation = "";
        public SortedDictionary<string, long> Before = new SortedDictionary<string, long>(StringComparer.Ordinal);
        public SortedDictionary<string, long> After = new SortedDictionary<string, long>(StringComparer.Ordinal);
        /// <summary>Character names whose skeleton keys collided: they were NOT lost or renamed; the later ones keep a key of their own and should be renamed by an operator.</summary>
        public readonly List<NameCollision> NameCollisions = new List<NameCollision>();
        /// <summary>
        /// Characters the schema 2 size caps would refuse to grow (Stage 1 allowed sections of 2,000,000 characters and no cap on a whole character). Their data is kept byte for byte; they can still be
        /// saved, shrunk and logged out. Entries read "character id: what is over". Each is also an audit line of kind <see cref="AuditKinds.MigrationOversize"/>.
        /// </summary>
        public readonly List<string> Oversize = new List<string>();
        /// <summary>The integrity check of the result.</summary>
        public IntegrityReport Integrity;
        public string Message = "";

        public override string ToString() => (Success ? (Skipped ? "nothing to migrate" : "migrated") : (Committed ? "MIGRATED, with findings" : "FAILED")) +
                                             (Oversize.Count > 0 ? " (" + Oversize.Count + " character(s) over the new size caps: they can be shrunk, not grown)" : "") +
                                             (string.IsNullOrEmpty(Message) ? "" : ": " + Message);
    }

    /// <summary>Thrown by a test's step hook to stand for a killed process: the migrator does NOT clean up after it (a killed process does not).</summary>
    public sealed class MigrationKilled : Exception
    {
        public MigrationKilled(string where) : base("process killed at " + where) { }
    }

    /// <summary>Options of a migration.</summary>
    public sealed class MigrateOptions
    {
        /// <summary>SQL only: takes the backup before anything is changed. Required for SQL (a migration without a backup is refused); the local-file database copies its folder itself.</summary>
        public IBackupStrategy Backup;
        public Action<string> Log;
        /// <summary>Called at every named step; a throw stands for a killed process (tests).</summary>
        public Action<string> Step;
        /// <summary>The time used for the backup's name and the audit line (null = the system clock).</summary>
        public Func<long> Clock;
        /// <summary>The recomputation of character name keys (null = <see cref="NameKeys.ForCharacter"/>).</summary>
        public Func<string, string> NameKey;
        /// <summary>Run the integrity check after the migration (default true) and put it in the report.</summary>
        public bool VerifyAfter = true;
    }

    // ------------------------------------------------------------------ backups
    /// <summary>What a backup strategy is asked to save.</summary>
    public sealed class BackupRequest
    {
        public SqlDialectKind Dialect;
        public string ConnectionString = "";
        /// <summary>An open connection to the database with no transaction in progress (for a strategy that backs up with SQL, e.g. SQLite's VACUUM INTO).</summary>
        public DbConnection Connection;
        public string Reason = "";
        public long NowMs;
    }

    public sealed class BackupResult
    {
        public bool Ok;
        /// <summary>Where the backup is (or the operator's description of it).</summary>
        public string Location = "";
        public string Message = "";

        public static BackupResult Success(string location) => new BackupResult { Ok = true, Location = location ?? "" };
        public static BackupResult Failure(string message) => new BackupResult { Ok = false, Message = message ?? "" };
    }

    /// <summary>
    /// Supplied by the operator tool: makes a backup of a SQL database before the migration touches it. If it fails (returns a failure or throws) the migration does not start.
    /// </summary>
    public interface IBackupStrategy
    {
        BackupResult Backup(BackupRequest request);
    }

    /// <summary>The operator says a backup exists (a snapshot, point-in-time recovery): nothing is done here, and the migration records the description. For use when the tool cannot make the backup itself.</summary>
    public sealed class DeclaredBackup : IBackupStrategy
    {
        private readonly string description;

        public DeclaredBackup(string description)
        {
            if (string.IsNullOrWhiteSpace(description))
                throw new ArgumentException("Say where the backup is.", nameof(description));
            this.description = description;
        }

        public BackupResult Backup(BackupRequest request) => BackupResult.Success("declared by the operator: " + description);
    }

    /// <summary>SQLite: <c>VACUUM INTO</c> a new file (a consistent copy even while the database is in use).</summary>
    public sealed class SqliteFileBackup : IBackupStrategy
    {
        private readonly string directory;

        public SqliteFileBackup(string directory)
        {
            this.directory = directory;
        }

        public BackupResult Backup(BackupRequest request)
        {
            if (request == null || request.Connection == null || request.Dialect != SqlDialectKind.Sqlite)
                return BackupResult.Failure("this strategy backs up a SQLite database through its connection");
            GameNet.Security.FilePermissions.PrepareSecretFolder(directory);
            string stamp = UnixTime.ToDateTime(request.NowMs).ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
            string path = Path.Combine(directory, "characters-v1-" + stamp + ".db");
            int n = 1;
            while (File.Exists(path))
                path = Path.Combine(directory, "characters-v1-" + stamp + "-" + (++n) + ".db");
            using (DbCommand cmd = request.Connection.CreateCommand())
            {
                cmd.CommandText = "VACUUM INTO '" + path.Replace("'", "''") + "'";
                cmd.ExecuteNonQuery();
            }
            return File.Exists(path) && new FileInfo(path).Length > 0 ? BackupResult.Success(path) : BackupResult.Failure("the backup file was not written");
        }
    }

    /// <summary>PostgreSQL: runs <c>pg_dump -Fc</c> into a file (the tool must be installed; the password goes in the child's environment, never on its command line).</summary>
    public sealed class PgDumpBackup : IBackupStrategy
    {
        private readonly string directory;
        private readonly string executable;
        private readonly int timeoutMs;

        public PgDumpBackup(string directory, string executable = "pg_dump", int timeoutMs = 10 * 60 * 1000)
        {
            this.directory = directory;
            this.executable = executable;
            this.timeoutMs = timeoutMs;
        }

        public BackupResult Backup(BackupRequest request)
        {
            if (request == null || request.Dialect != SqlDialectKind.PostgreSql)
                return BackupResult.Failure("this strategy backs up a PostgreSQL database");
            Dictionary<string, string> kv = ParseConnectionString(request.ConnectionString);
            kv.TryGetValue("host", out string host);
            kv.TryGetValue("port", out string port);
            string user = Get(kv, "username", "user id", "user");
            string password = Get(kv, "password", "pwd");
            string database = Get(kv, "database", "db");
            if (string.IsNullOrEmpty(database))
                return BackupResult.Failure("the connection string names no database");
            GameNet.Security.FilePermissions.PrepareSecretFolder(directory);
            string stamp = UnixTime.ToDateTime(request.NowMs).ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
            // the dump's file name comes from the database name, which is operator text: it never carries a path separator or a quote
            string fileBase = SafeFileName(database);
            string path = Path.Combine(directory, fileBase + "-v1-" + stamp + ".dump");
            int n = 1;
            while (File.Exists(path))
                path = Path.Combine(directory, fileBase + "-v1-" + stamp + "-" + (++n) + ".dump");
            var psi = new ProcessStartInfo
            {
                FileName = executable, UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true, CreateNoWindow = true,
            };
            // EVERY value is one quoted argument, whatever the connection string held (a database of "game -f /etc/cron.d/x" must not become a second -f); each value follows its option letter, so a value that starts
            // with '-' is still only that option's argument
            foreach (string value in new[] { host, port, user, database })
                if (value != null && HasControlCharacter(value))
                    return BackupResult.Failure("the connection string holds a control character where pg_dump needs a name");
            psi.Arguments = "-Fc --no-owner --no-privileges -f " + QuoteArgument(path) + " -h " + QuoteArgument(string.IsNullOrEmpty(host) ? "localhost" : host) + " -p " + QuoteArgument(string.IsNullOrEmpty(port) ? "5432" : port) +
                            (string.IsNullOrEmpty(user) ? "" : " -U " + QuoteArgument(user)) + " -d " + QuoteArgument(database);
            if (!string.IsNullOrEmpty(password))
                psi.EnvironmentVariables["PGPASSWORD"] = password;
            try
            {
                using (Process p = Process.Start(psi))
                {
                    if (p == null)
                        return BackupResult.Failure("pg_dump could not be started");
                    // both pipes are drained on their own threads: the wait below is the ONLY thing that decides when we stop waiting (a pg_dump that waits for a table lock neither writes nor exits)
                    var stderr = new StringBuilder();
                    p.ErrorDataReceived += (s, a) => { if (a.Data != null) lock (stderr) { if (stderr.Length < 16 * 1024) stderr.AppendLine(a.Data); } };
                    p.OutputDataReceived += (s, a) => { };
                    p.BeginErrorReadLine();
                    p.BeginOutputReadLine();
                    if (!p.WaitForExit(timeoutMs))
                    {
                        try { KillTree(p); } catch (Exception) { }
                        return BackupResult.Failure("pg_dump did not finish in " + timeoutMs + " ms and was stopped");
                    }
                    p.WaitForExit();   // lets the asynchronous readers see the end of the streams
                    if (p.ExitCode != 0)
                    {
                        string err;
                        lock (stderr)
                            err = stderr.ToString();
                        return BackupResult.Failure("pg_dump failed (" + p.ExitCode + "): " + err.Trim());
                    }
                }
            }
            catch (Exception e)
            {
                return BackupResult.Failure("pg_dump could not be run: " + e.Message);
            }
            return File.Exists(path) && new FileInfo(path).Length > 0 ? BackupResult.Success(path) : BackupResult.Failure("pg_dump wrote no file");
        }

        private static bool HasControlCharacter(string value)
        {
            foreach (char c in value)
                if (c < ' ' || c == '\u007f')
                    return true;
            return false;
        }

        /// <summary>A file name made of letters, digits, '.', '-' and '_' only (everything else, path separators included, becomes '_'; never empty, never starting with a dot).</summary>
        internal static string SafeFileName(string name)
        {
            var sb = new StringBuilder();
            foreach (char c in name ?? "")
                sb.Append(c >= '0' && c <= '9' || c >= 'A' && c <= 'Z' || c >= 'a' && c <= 'z' || c == '-' || c == '_' || c == '.' ? c : '_');
            if (sb.Length == 0 || sb[0] == '.')
                sb.Insert(0, '_');
            if (sb.Length > 64)
                sb.Length = 64;
            return sb.ToString();
        }

        /// <summary>One command-line argument, quoted so that the platform's argument parser (the Windows rules, which .NET follows on every platform) gives it back as ONE argument.</summary>
        internal static string QuoteArgument(string value)
        {
            var sb = new StringBuilder("\"");
            int backslashes = 0;
            foreach (char c in value ?? "")
            {
                if (c == '\\')
                {
                    backslashes++;
                    continue;
                }
                if (c == '"')
                {
                    sb.Append('\\', backslashes * 2 + 1).Append('"');
                    backslashes = 0;
                    continue;
                }
                sb.Append('\\', backslashes).Append(c);
                backslashes = 0;
            }
            sb.Append('\\', backslashes * 2).Append('"');
            return sb.ToString();
        }

        private static void KillTree(Process p)
        {
            // Kill(entireProcessTree) exists on newer runtimes only: use it when it is there (pg_dump may have children), else stop the process itself
            System.Reflection.MethodInfo tree = typeof(Process).GetMethod("Kill", new[] { typeof(bool) });
            if (tree != null)
            {
                try { tree.Invoke(p, new object[] { true }); return; } catch (Exception) { }
            }
            p.Kill();
        }

        private static string Get(Dictionary<string, string> kv, params string[] names)
        {
            foreach (string n in names)
                if (kv.TryGetValue(n, out string v))
                    return v;
            return "";
        }

        internal static Dictionary<string, string> ParseConnectionString(string text)
        {
            var kv = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string part in (text ?? "").Split(';'))
            {
                int i = part.IndexOf('=');
                if (i > 0)
                    kv[part.Substring(0, i).Trim()] = part.Substring(i + 1).Trim();
            }
            return kv;
        }
    }

    /// <summary>The folder copy a local-file migration takes before it writes anything: <c>&lt;folder&gt;.bak-v1-&lt;utc&gt;</c>, written aside as <c>.partial</c>, verified byte for byte, then renamed into place.</summary>
    public static class FolderBackup
    {
        public static string Make(string folder, long nowMs, string tag, Action<string> step)
        {
            string full = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string parent = Path.GetDirectoryName(full) ?? ".";
            string prefix = Path.GetFileName(full) + ".bak-" + tag + "-";
            string stamp = UnixTime.ToDateTime(nowMs).ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
            // the leftovers of an attempt that was killed half way are not backups
            foreach (string stale in Directory.GetDirectories(parent, prefix + "*.partial"))
            {
                try { Directory.Delete(stale, true); } catch (Exception) { }
            }
            string final = Path.Combine(parent, prefix + stamp);
            int n = 1;
            while (Directory.Exists(final))
                final = Path.Combine(parent, prefix + stamp + "-" + (++n));
            string partial = final + ".partial";
            GameNet.Security.FilePermissions.PrepareSecretFolder(partial); // the backup holds every hash too
            Step(step, "backup.begin");
            var copied = new List<string>();
            int i = 0;
            foreach (string file in Directory.GetFiles(full))
            {
                string name = Path.GetFileName(file);
                if (name == "db.lock")
                    continue;
                string target = Path.Combine(partial, name);
                using (var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    GameNet.Security.FilePermissions.RestrictSecretFile(target);
                    input.CopyTo(output);
                    output.Flush(true);
                }
                copied.Add(name);
                Step(step, "backup.file." + (i++));
            }
            foreach (string name in copied)
                if (!SameBytes(Path.Combine(full, name), Path.Combine(partial, name)))
                    throw new IOException("The backup of '" + name + "' does not match the original: nothing was changed.");
            Step(step, "backup.verified");
            Directory.Move(partial, final);
            Step(step, "backup.renamed");
            return final;
        }

        private static void Step(Action<string> step, string name)
        {
            if (step != null)
                step(name);
        }

        private static bool SameBytes(string a, string b)
        {
            using (var x = new FileStream(a, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var y = new FileStream(b, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (x.Length != y.Length)
                    return false;
                var bx = new byte[64 * 1024];
                var by = new byte[64 * 1024];
                while (true)
                {
                    int rx = Fill(x, bx), ry = Fill(y, by);
                    if (rx != ry)
                        return false;
                    if (rx == 0)
                        return true;
                    for (int k = 0; k < rx; k++)
                        if (bx[k] != by[k])
                            return false;
                }
            }
        }

        private static int Fill(Stream s, byte[] buffer)
        {
            int total = 0;
            while (total < buffer.Length)
            {
                int n = s.Read(buffer, total, buffer.Length - total);
                if (n <= 0)
                    break;
                total += n;
            }
            return total;
        }
    }

    /// <summary>
    /// The entry points of the migration: <c>Check*</c> (what a server start does: look, never change), <c>Migrate*</c> (backup, change, record the version, verify) and <c>Verify*</c>
    /// (the integrity invariants of a schema 2 database).
    /// </summary>
    public static class DatabaseMigrator
    {
        // ================================================================== local file
        public static MigrationCheck CheckLocalFile(string folder)
        {
            MigrationCheck check = LocalFileDatabase.InspectFolder(folder);
            if (check.State == MigrationState.NeedsMigration || check.State == MigrationState.Current)
            {
                try
                {
                    using (LocalFileDatabase db = LocalFileDatabase.Open(folder, new LocalFileOptions { ReadOnly = true }))
                    {
                        check.Counts = db.CountsForReport();
                        if (check.State == MigrationState.Current && db.NameKeyAlgorithmInUse != NameKeys.AlgorithmId)
                        {
                            check.NameKeysStale = true;
                            check.Message = "schema 2, but the character name keys were made by '" + db.NameKeyAlgorithmInUse + "' and this build computes '" + NameKeys.AlgorithmId + "': run the migrator's re-key step";
                        }
                    }
                }
                catch (Exception e)
                {
                    check.State = MigrationState.Unreadable;
                    check.Message = "the folder could not be read: " + e.Message;
                }
            }
            return check;
        }

        public static MigrationReport MigrateLocalFile(string folder, MigrateOptions options = null)
        {
            options = options ?? new MigrateOptions();
            var report = new MigrationReport();
            MigrationCheck check = LocalFileDatabase.InspectFolder(folder);
            report.FromVersion = check.FoundVersion;
            if (check.State == MigrationState.Current)
            {
                // a schema 2 folder whose name keys were made by another algorithm: the re-key step (backup first, then the names, in one swap of the snapshot)
                MigrationCheck keys = CheckLocalFile(folder);
                if (keys.State == MigrationState.Current && keys.NameKeysStale)
                    return RekeyLocalFile(folder, options, report);
            }
            if (check.State == MigrationState.Fresh || check.State == MigrationState.Current)
            {
                report.Success = true;
                report.Skipped = true;
                report.Message = check.State == MigrationState.Fresh ? "there is no database yet: a new one starts as schema 2" : "the database is schema 2 already";
                return report;
            }
            if (check.State != MigrationState.NeedsMigration)
            {
                report.Message = check.Message;
                return report;
            }
            try
            {
                using (LocalFileDatabase db = LocalFileDatabase.Open(folder, new LocalFileOptions
                {
                    AutoMigrate = true, MigrationStep = options.Step, MigrationClock = options.Clock, Log = options.Log, NameKeyFunction = options.NameKey,
                }))
                {
                    MigrationReport done = db.LastMigration;
                    if (done != null)
                    {
                        report = done;
                        report.Committed = true;
                        if (options.VerifyAfter)
                            report.Integrity = db.CheckIntegrity();
                    }
                }
                report.Success = report.Integrity == null || report.Integrity.Ok;
                if (!report.Success)
                    report.Message = "the migrated database fails its integrity check: " + report.Integrity;
            }
            catch (LocalFileDatabase.SimulatedCrash)
            {
                throw; // a test killed the process model here: no cleanup, no report
            }
            catch (MigrationKilled)
            {
                throw;
            }
            catch (Exception e)
            {
                report.Success = false;
                report.Message = e.Message;
            }
            return report;
        }

        private static MigrationReport RekeyLocalFile(string folder, MigrateOptions options, MigrationReport report)
        {
            try
            {
                using (LocalFileDatabase db = LocalFileDatabase.Open(folder, new LocalFileOptions
                {
                    MigrationStep = options.Step, MigrationClock = options.Clock, Log = options.Log, NameKeyFunction = options.NameKey,
                }))
                {
                    MigrationReport done = db.RekeyNames();
                    if (done == null)
                    {
                        report.Success = true;
                        report.Skipped = true;
                        report.Message = "the name keys are the current algorithm's already";
                        return report;
                    }
                    report = done;
                    report.Committed = true;
                    if (options.VerifyAfter)
                        report.Integrity = db.CheckIntegrity();
                }
                report.Success = report.Integrity == null || report.Integrity.Ok;
                report.Message = report.Success
                    ? "the character name keys were made again with '" + NameKeys.AlgorithmId + "' (" + report.NameCollisions.Count + " collision(s))"
                    : "the name keys were made again, but the database fails its integrity check: " + report.Integrity;
            }
            catch (LocalFileDatabase.SimulatedCrash)
            {
                throw;
            }
            catch (MigrationKilled)
            {
                throw;
            }
            catch (Exception e)
            {
                report.Success = false;
                report.Message = e.Message;
            }
            return report;
        }

        public static IntegrityReport VerifyLocalFile(string folder)
        {
            using (LocalFileDatabase db = LocalFileDatabase.Open(folder, new LocalFileOptions { ReadOnly = true }))
                return db.CheckIntegrity();
        }

        // ================================================================== SQL
        public static MigrationCheck CheckSql(SqlOptions options) => SqlCharacterDatabase.CheckSchema(options);

        public static MigrationReport MigrateSql(SqlOptions options, MigrateOptions migrate) => SqlCharacterDatabase.MigrateSchema(options, migrate ?? new MigrateOptions());

        public static IntegrityReport VerifySql(SqlOptions options)
        {
            using (var db = new SqlCharacterDatabase(CloneForTool(options)))
                return db.CheckIntegrity();
        }

        private static SqlOptions CloneForTool(SqlOptions o) => new SqlOptions
        {
            Dialect = o.Dialect, ConnectionString = o.ConnectionString, ConnectionFactory = o.ConnectionFactory, CommandTimeoutSeconds = o.CommandTimeoutSeconds, CreateSchema = false, Log = o.Log,
            SkipSchemaCheck = true,   // a verify tool LOOKS: on a Stage 1 database it answers with a report (the schema version is 1), as the local-file verify does, instead of refusing to open
        };
    }
}
