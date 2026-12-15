using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace GameNet.Persistence
{
    /// <summary>
    /// The pure parts of the operator's editor tools (Tools ▸ SimpleMovements ▸ Network ▸ Persistence): what an account looks like to the operator, invite codes, the length of a ban, the backup commands for PostgreSQL.
    /// Nothing here touches Unity, so the rules are tested in a container.
    /// </summary>
    public static class OperatorTools
    {
        public const int MaxInviteCodes = 500;
        public const int MaxBanDays = 36_500;

        /// <summary>The operator's name as it is written in the audit trail: 1 to 32 letters, digits, '.', '_' or '-' (anything else is replaced, so a name from the operating system is always usable).</summary>
        public static string CleanOperatorName(string name)
        {
            var sb = new StringBuilder();
            foreach (char c in name ?? "")
            {
                if (sb.Length >= 32)
                    break;
                bool plain = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '.' || c == '_' || c == '-';
                sb.Append(plain ? c : '_');
            }
            return sb.Length == 0 ? "operator" : sb.ToString();
        }

        /// <summary>The end of a ban of <paramref name="days"/> days from now (0 or less = for good, which the database writes as 0). Absurd lengths are cut to <see cref="MaxBanDays"/>.</summary>
        public static long BanUntil(long nowMs, int days)
        {
            if (days <= 0)
                return 0;
            return nowMs + Math.Min(days, MaxBanDays) * 86_400_000L;
        }

        /// <summary>Fresh, distinct invite codes (100 bits each). <paramref name="count"/> is held to 1 to <see cref="MaxInviteCodes"/>.</summary>
        public static List<string> NewInviteCodes(int count)
        {
            int n = Math.Max(1, Math.Min(MaxInviteCodes, count));
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var list = new List<string>(n);
            while (list.Count < n)
            {
                string code = InviteCodeBook.NewCode();
                if (seen.Add(code))
                    list.Add(code);
            }
            return list;
        }

        /// <summary>The value for the SM_INVITE_CODES environment variable: the codes, comma separated.</summary>
        public static string InviteCodesForEnvironment(IEnumerable<string> codes) => string.Join(",", codes ?? new string[0]);

        /// <summary>What the operator sees about an account: never the password hash.</summary>
        public static string Describe(AccountRecord a, long nowMs)
        {
            if (a == null)
                return "That account does not exist.";
            var sb = new StringBuilder();
            sb.Append("Account '").Append(a.Name).Append("'\n");
            sb.Append("  made:        ").Append(Stamp(a.CreatedMs)).Append('\n');
            sb.Append("  last login:  ").Append(a.LastLoginMs > 0 ? Stamp(a.LastLoginMs) : "never").Append('\n');
            if (a.IsBannedAt(nowMs))
            {
                sb.Append("  status:      BANNED ").Append(a.BannedUntilMs == 0 ? "for good" : "until " + Stamp(a.BannedUntilMs)).Append(" (ref ").Append(AccountService.BanReference(a.Id)).Append(")\n");
                if (!string.IsNullOrEmpty(a.BanReason))
                    sb.Append("  reason:      ").Append(a.BanReason).Append('\n');
            }
            else if (a.Banned)
                sb.Append("  status:      not banned now (the ban ran out ").Append(Stamp(a.BannedUntilMs)).Append(")\n");
            else
                sb.Append("  status:      not banned\n");
            sb.Append("  sessions:    generation ").Append(a.SessionGen.ToString(CultureInfo.InvariantCulture)).Append(" (it goes up whenever every session of the account is ended)");
            return sb.ToString();
        }

        private static string Stamp(long ms) => UnixTime.ToDateTime(ms).ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);

        /// <summary>
        /// The shell commands that back up (and restore) a PostgreSQL database, written from a connection string WITHOUT its password (the operator gives the password through PGPASSWORD or a .pgpass file, never on a command line).
        /// Null when the connection string names no database.
        /// </summary>
        public static string PgBackupCommands(string connectionString, string dumpFile)
        {
            Dictionary<string, string> kv = ParseConnectionString(connectionString);
            string db = Pick(kv, "database", "db");
            if (string.IsNullOrEmpty(db))
                return null;
            string host = Pick(kv, "host", "server");
            string port = Pick(kv, "port");
            string user = Pick(kv, "username", "user id", "userid", "user", "uid");
            string common = (host.Length > 0 ? " -h " + Quote(host) : "") + (port.Length > 0 ? " -p " + Quote(port) : "") + (user.Length > 0 ? " -U " + Quote(user) : "");
            string file = Quote(string.IsNullOrWhiteSpace(dumpFile) ? "simplemovements.dump" : dumpFile);
            return "# back up (run while the server runs; the password comes from PGPASSWORD or ~/.pgpass)\n" +
                   "pg_dump" + common + " -d " + Quote(db) + " -F c -f " + file + "\n\n" +
                   "# restore into an EMPTY database, with every server stopped (then run sm-hub post-restore, or the editor's After Restoring A Backup)\n" +
                   "pg_restore" + common + " -d " + Quote(db) + " --no-owner " + file + "\n";
        }

        private static string Quote(string s) => s.IndexOfAny(new[] { ' ', '\t', '"', '\'', ';', '&', '|', '$', '`', '\\', '<', '>', '(', ')' }) < 0 ? s : "\"" + s.Replace("\"", "") + "\"";

        private static string Pick(Dictionary<string, string> kv, params string[] names)
        {
            foreach (string n in names)
                if (kv.TryGetValue(n, out string v) && !string.IsNullOrWhiteSpace(v))
                    return v.Trim();
            return "";
        }

        private static Dictionary<string, string> ParseConnectionString(string text)
        {
            var kv = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string part in (text ?? "").Split(';'))
            {
                int eq = part.IndexOf('=');
                if (eq <= 0)
                    continue;
                kv[part.Substring(0, eq).Trim()] = part.Substring(eq + 1).Trim();
            }
            return kv;
        }
    }

    /// <summary>The outcome of a backup or a restore of the local-file database.</summary>
    public sealed class LocalBackupResult
    {
        public bool Ok;
        public string Message = "";
        /// <summary>The backup made (Backup) or the safety copy of what was replaced (Restore).</summary>
        public string Path = "";
    }

    /// <summary>
    /// Backup and restore of the local-file database folder. Both refuse while any process holds the database (a copy of a database that is being written is not a backup), never touch what they cannot verify,
    /// and a restore keeps what it replaces in a safety copy next to it.
    /// </summary>
    public static class LocalDatabaseBackup
    {
        private const string LockName = "db.lock";

        /// <summary>A folder that holds a local-file database: a snapshot or at least one write-ahead log.</summary>
        public static bool LooksLikeDatabase(string folder)
        {
            try
            {
                if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
                    return false;
                return File.Exists(System.IO.Path.Combine(folder, "snapshot.bin")) || Directory.GetFiles(folder, "wal-*.log").Length > 0;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>True when another process (or this one) holds the database folder open. <paramref name="problem"/> says why it cannot be told when it cannot.</summary>
        public static bool IsInUse(string folder, out string problem)
        {
            problem = "";
            string path = System.IO.Path.Combine(folder, LockName);
            if (!File.Exists(path))
                return false;
            try
            {
                using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                    return false;
            }
            catch (IOException)
            {
                return true;
            }
            catch (Exception e)
            {
                problem = e.Message;
                return true; // what cannot be checked is treated as in use
            }
        }

        public static LocalBackupResult Backup(string folder, string backupsFolder, long nowMs)
        {
            if (!LooksLikeDatabase(folder))
                return Fail("There is no local database in " + folder + ".");
            if (string.IsNullOrWhiteSpace(backupsFolder))
                return Fail("No backup folder was given.");
            if (Inside(backupsFolder, folder))
                return Fail("The backup folder is inside the database folder: choose another place.");
            if (IsInUse(folder, out string why))
                return Fail("The database is in use (is the game or the server running?): stop it first, then back up." + (why.Length > 0 ? " (" + why + ")" : ""));
            string target = null;
            try
            {
                Directory.CreateDirectory(backupsFolder);
                string name = new DirectoryInfo(folder).Name;
                string stamp = UnixTime.ToDateTime(nowMs).ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
                target = System.IO.Path.Combine(backupsFolder, name + ".backup-" + stamp);
                for (int i = 2; Directory.Exists(target); i++)
                    target = System.IO.Path.Combine(backupsFolder, name + ".backup-" + stamp + "-" + i);
                CopyTree(folder, target);
                if (!LooksLikeDatabase(target))
                    throw new IOException("the copy does not look like a database");
                return new LocalBackupResult { Ok = true, Path = target, Message = "Backup made: " + target };
            }
            catch (Exception e)
            {
                TryDelete(target);
                return Fail("The backup could not be made (nothing was changed): " + e.Message);
            }
        }

        public static LocalBackupResult Restore(string backupFolder, string targetFolder, long nowMs)
        {
            if (!LooksLikeDatabase(backupFolder))
                return Fail("That folder is not a database backup (no snapshot.bin and no wal-*.log in it).");
            if (string.IsNullOrWhiteSpace(targetFolder))
                return Fail("No database folder was given.");
            if (Inside(targetFolder, backupFolder) || Inside(backupFolder, targetFolder))
                return Fail("The backup and the database folder must not be inside one another.");
            string stampedSafety = null;
            bool moved = false;
            try
            {
                if (Directory.Exists(targetFolder))
                {
                    if (IsInUse(targetFolder, out string why))
                        return Fail("The database is in use (is the game or the server running?): stop it first, then restore." + (why.Length > 0 ? " (" + why + ")" : ""));
                    string stamp = UnixTime.ToDateTime(nowMs).ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
                    stampedSafety = targetFolder.TrimEnd('/', '\\') + ".before-restore-" + stamp;
                    for (int i = 2; Directory.Exists(stampedSafety); i++)
                        stampedSafety = targetFolder.TrimEnd('/', '\\') + ".before-restore-" + stamp + "-" + i;
                    Directory.Move(targetFolder, stampedSafety);
                    moved = true;
                }
                CopyTree(backupFolder, targetFolder);
                if (!LooksLikeDatabase(targetFolder))
                    throw new IOException("the restored folder does not look like a database");
                return new LocalBackupResult
                {
                    Ok = true,
                    Path = stampedSafety ?? "",
                    Message = "Restored." + (stampedSafety != null ? " What was there before is kept in " + stampedSafety + "." : "") +
                              " Now run After Restoring A Backup (a new instance id, every session ended) before the server starts.",
                };
            }
            catch (Exception e)
            {
                TryDelete(targetFolder);
                if (moved)
                {
                    try { Directory.Move(stampedSafety, targetFolder); }
                    catch (Exception) { return Fail("The restore failed (" + e.Message + ") and the old database could not be put back: it is in " + stampedSafety + "."); }
                }
                return Fail("The restore failed and the old database was left as it was: " + e.Message);
            }
        }

        private static void CopyTree(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (string file in Directory.GetFiles(from))
            {
                if (string.Equals(System.IO.Path.GetFileName(file), LockName, StringComparison.OrdinalIgnoreCase))
                    continue;
                string dest = System.IO.Path.Combine(to, System.IO.Path.GetFileName(file));
                File.Copy(file, dest, false);
                if (new FileInfo(file).Length != new FileInfo(dest).Length)
                    throw new IOException("the copy of " + System.IO.Path.GetFileName(file) + " is not the same size");
            }
            foreach (string dir in Directory.GetDirectories(from))
                CopyTree(dir, System.IO.Path.Combine(to, new DirectoryInfo(dir).Name));
        }

        private static bool Inside(string path, string folder)
        {
            string p = System.IO.Path.GetFullPath(path).Replace('\\', '/').TrimEnd('/') + "/";
            string f = System.IO.Path.GetFullPath(folder).Replace('\\', '/').TrimEnd('/') + "/";
            return p.StartsWith(f, StringComparison.OrdinalIgnoreCase);
        }

        private static void TryDelete(string folder)
        {
            try
            {
                if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder))
                    Directory.Delete(folder, true);
            }
            catch (Exception)
            {
            }
        }

        private static LocalBackupResult Fail(string message) => new LocalBackupResult { Ok = false, Message = message };
    }

    /// <summary>What the checks before a LIVE build found: blockers stop the build, warnings are shown first.</summary>
    public sealed class PreflightReport
    {
        public readonly List<string> Blockers = new List<string>();
        public readonly List<string> Warnings = new List<string>();
        public bool CanBuild => Blockers.Count == 0;
    }

    /// <summary>The checks the editor makes before it builds the game for real players (a client that could not log in, or a server that would refuse to start, is found here and not by the players).</summary>
    public static class LivePreflight
    {
        public static PreflightReport ForClient(bool hasSecuritySettings, int pinnedServerKeys, bool trustOnFirstUse, bool allowPrivateRedirects)
        {
            var r = new PreflightReport();
            if (!hasSecuritySettings)
                r.Blockers.Add("There are no Security Settings: a built client trusts no server it has not met, so nobody could log in. Network ▸ Security ▸ Create Security Settings (published game), then Generate Server Identity.");
            else
            {
                if (pinnedServerKeys == 0)
                    r.Blockers.Add("No server key is pinned in the Security Settings: the client could not verify your server. Network ▸ Security ▸ Generate Server Identity pins it for you.");
                if (trustOnFirstUse)
                    r.Blockers.Add("Trust On First Use is on in the Security Settings: the first server a client meets would be trusted, which a published game must not do. Create the settings again for a published game.");
                if (allowPrivateRedirects)
                    r.Warnings.Add("Redirects to private addresses are allowed in the Security Settings: fine for a LAN, not for a public game.");
            }
            return r;
        }

        public static PreflightReport ForServer(bool hasPersistenceSettings, bool useDatabase, bool devLoginForAll, bool transportDeclaredEncrypted, bool callGuardEnforced, bool outputBudgetEnforced, bool localFileDatabase)
        {
            var r = new PreflightReport();
            if (!hasPersistenceSettings || !useDatabase)
                r.Blockers.Add("There are no Persistence Settings (or they are off): a live server needs accounts, and a build of it refuses to start without them.");
            if (devLoginForAll)
                r.Blockers.Add("Dev Login For All Connections is ON in the Persistence Settings: anybody who can connect would enter without a password. Turn it off.");
            if (!transportDeclaredEncrypted)
                r.Warnings.Add("Transport Is Encrypted is not ticked in the Security Settings: the server will only start with -allowunencryptedtransport (gameplay traffic can then be read and tampered with by someone on the network path).");
            if (!callGuardEnforced)
                r.Warnings.Add("The RPC guard is not on Enforce: calls from clients are not being refused.");
            if (!outputBudgetEnforced)
                r.Warnings.Add("The output budget is not on Enforce.");
            if (localFileDatabase)
                r.Warnings.Add("The database is the local-file one: only one process can use it, and the editor's account tools cannot reach it while the server runs. PostgreSQL is the choice for a live server.");
            return r;
        }
    }
}
