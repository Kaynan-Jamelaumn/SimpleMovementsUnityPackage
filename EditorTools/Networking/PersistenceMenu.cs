#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using GameNet.Persistence;
using UnityEditor;
using UnityEngine;

namespace GameNet.EditorTools
{
    /// <summary>
    /// Network ▸ Persistence: turn on accounts and saved characters, look into the local database, start over,
    /// and check what a networked game with a database needs.
    /// </summary>
    public static class PersistenceMenu
    {

        // ------------------------------------------------------------------ settings
        [MenuItem(SMMenu.Persistence + "Create Settings (quick local run)", false, SMMenu.Order.Persistence)]
        public static void CreateLocalSettings() => Create(PersistenceBackend.LocalFile);

        [MenuItem(SMMenu.Persistence + "Create Settings (PostgreSQL server)", false, SMMenu.Order.Persistence + 1)]
        public static void CreatePostgresSettings() => Create(PersistenceBackend.PostgreSql);

        private static string SettingsPath => SMAssetsEditor.Folder(SMAssets.Settings) + "/" + PersistenceSettings.AssetName + ".asset";

        private static void Create(PersistenceBackend backend)
        {
            string path = SettingsPath;
            PersistenceSettings existing = AssetDatabase.LoadAssetAtPath<PersistenceSettings>(path);
            if (existing != null)
            {
                Selection.activeObject = existing;
                EditorGUIUtility.PingObject(existing);
                if (!EditorUtility.DisplayDialog("Persistence", $"{path} exists. Replace it with fresh defaults?", "Replace", "Keep it"))
                    return;
                AssetDatabase.DeleteAsset(path);
            }
            var s = ScriptableObject.CreateInstance<PersistenceSettings>();
            s.backend = backend;
            if (backend == PersistenceBackend.PostgreSql)
            {
                // a real server: no password-free entry, no list-skipping
                s.devLoginForHost = false;
                s.autoEnterLastCharacter = false;
            }
            AssetDatabase.CreateAsset(s, path);
            AssetDatabase.SaveAssets();
            Selection.activeObject = s;
            EditorGUIUtility.PingObject(s);
            string next = backend == PersistenceBackend.LocalFile
                ? "Quick local run: nothing to install. Open the Bootstrap scene and use Add Missing Relays To Network World (it adds the Net Login relay), then Network ▸ Play In Editor As ▸ Host: the host logs in by itself as 'dev' and enters its last character.\n\n" +
                  "The database is a folder in the game's persistent data path (Open Local Database Folder)."
                : "PostgreSQL: put the Npgsql driver (and its dependencies) in Assets/Plugins, create an empty database and a user, and give the server its connection string through the SM_DB_CONNECTION environment variable or -dbconn (not in this asset: it is built into the game). " +
                  "The tables are created by the first server that starts (or run the schema script: Copy Schema Script).\n\n" +
                  "Then add the Net Login relay to the Bootstrap scene (Add Missing Relays To Network World).";
            EditorUtility.DisplayDialog("Persistence", $"Created {path}.\n\n{next}", "OK");
        }

        [MenuItem(SMMenu.Persistence + "Select Settings", false, SMMenu.Order.Persistence + 2)]
        public static void SelectSettings()
        {
            PersistenceSettings s = AssetDatabase.LoadAssetAtPath<PersistenceSettings>(SettingsPath);
            if (s == null)
            {
                EditorUtility.DisplayDialog("Persistence", "There is no Persistence Settings asset yet: use Create Settings. Without it the network game has no accounts.", "OK");
                return;
            }
            Selection.activeObject = s;
            EditorGUIUtility.PingObject(s);
        }

        // ------------------------------------------------------------------ accounts
        [MenuItem(SMMenu.Accounts + "Create Account...", false, SMMenu.Order.Accounts)]
        public static void CreateAccount() => PersistenceAccountWindow.Open();

        // ------------------------------------------------------------------ the local database
        private static string LocalFolder()
        {
            PersistenceSettings s = AssetDatabase.LoadAssetAtPath<PersistenceSettings>(SettingsPath);
            return s != null ? s.ResolveFolder() : Path.Combine(Application.persistentDataPath, "Database");
        }

        [MenuItem(SMMenu.Persistence + "Open Local Database Folder", false, SMMenu.Order.Persistence + 20)]
        public static void OpenFolder()
        {
            string folder = LocalFolder();
            Directory.CreateDirectory(folder);
            EditorUtility.RevealInFinder(folder);
        }

        [MenuItem(SMMenu.Persistence + "Show Local Database Contents", false, SMMenu.Order.Persistence + 21)]
        public static void ShowContents() => PersistenceInspectorWindow.Open();

        [MenuItem(SMMenu.Persistence + "Reset Local Database (delete every account and character)", false, SMMenu.Order.Persistence + 24)]
        public static void ResetLocal()
        {
            if (Application.isPlaying)
            {
                EditorUtility.DisplayDialog("Persistence", "Stop the game first: the database is open while it plays.", "OK");
                return;
            }
            string folder = LocalFolder();
            if (!Directory.Exists(folder))
            {
                EditorUtility.DisplayDialog("Persistence", "There is no local database yet.", "OK");
                return;
            }
            if (!EditorUtility.DisplayDialog("Persistence", $"Delete EVERY account and character in\n{folder}\n\nThis cannot be undone.", "Delete everything", "Cancel"))
                return;
            try
            {
                Directory.Delete(folder, true);
                EditorUtility.DisplayDialog("Persistence", "The local database was deleted.", "OK");
            }
            catch (Exception e)
            {
                EditorUtility.DisplayDialog("Persistence", "Could not delete it: " + e.Message, "OK");
            }
        }

        [MenuItem(SMMenu.Persistence + "Migrate Local Database To Schema 2 (copies the folder first)", false, SMMenu.Order.Persistence + 40)]
        public static void MigrateLocal()
        {
            if (Application.isPlaying)
            {
                EditorUtility.DisplayDialog("Persistence", "Stop the game first: the database is open while it plays.", "OK");
                return;
            }
            string folder = LocalFolder();
            MigrationCheck check = DatabaseMigrator.CheckLocalFile(folder);
            if (check.State != MigrationState.NeedsMigration)
            {
                EditorUtility.DisplayDialog("Persistence", "Nothing to migrate: " + check.Message, "OK");
                return;
            }
            if (!EditorUtility.DisplayDialog("Persistence",
                    $"{folder}\n\nwas made by Stage 1 (schema 1). Migrate it to schema 2?\n\nThe whole folder is copied to '{Path.GetFileName(folder)}.bak-v1-<time>' next to it first; nothing is changed if the copy fails. " +
                    "To go back, stop the game, delete the folder and put the copy in its place.", "Migrate", "Cancel"))
                return;
            MigrationReport report = DatabaseMigrator.MigrateLocalFile(folder, new MigrateOptions { Log = Debug.Log });
            string collisions = report.NameCollisions.Count > 0
                ? $"\n\n{report.NameCollisions.Count} character name(s) now look the same as an older character's (they keep their own key and still work; rename one of each pair): " +
                  string.Join(", ", report.NameCollisions.ConvertAll(c => $"'{c.Name}' ~ '{c.WinnerName}'"))
                : "";
            EditorUtility.DisplayDialog("Persistence", DescribeMigration(report, collisions), "OK");
        }

        /// <summary>What the operator is told. A migration that COMMITTED but whose result has findings (an orphan character in the data, say) is not "did not run": the folder IS schema 2 now.</summary>
        private static string DescribeMigration(MigrationReport report, string collisions)
        {
            string oversize = report.Oversize.Count > 0
                ? $"\n\n{report.Oversize.Count} character(s) hold more than the schema 2 size caps allow (Stage 1 had no such caps). Nothing was lost; they can be saved and made smaller, not bigger (see the audit lines 'migration.oversize')."
                : "";
            if (report.Success)
                return $"Migrated.\nBackup: {report.BackupLocation}{collisions}{oversize}";
            if (report.Committed)
                return $"The migration ran and the database is schema 2 now, but the check of the result found problems in the data (nothing was lost; the Stage 1 original is in the backup: {report.BackupLocation}):\n{report.Message}{collisions}{oversize}";
            return "The migration did not run: " + report.Message;
        }

        [MenuItem(SMMenu.Persistence + "Migrate SQLite or PostgreSQL Database To Schema 2 (takes a backup first)", false, SMMenu.Order.Persistence + 41)]
        public static void MigrateSql()
        {
            if (Application.isPlaying)
            {
                EditorUtility.DisplayDialog("Persistence", "Stop the game first.", "OK");
                return;
            }
            PersistenceSettings s = AssetDatabase.LoadAssetAtPath<PersistenceSettings>(SettingsPath);
            string connection = Environment.GetEnvironmentVariable("SM_DB_CONNECTION");
            if (string.IsNullOrWhiteSpace(connection) && s != null)
                connection = s.connectionString;
            if (s == null || string.IsNullOrWhiteSpace(connection) || (s.backend != PersistenceBackend.Sqlite && s.backend != PersistenceBackend.PostgreSql))
            {
                EditorUtility.DisplayDialog("Persistence", "Choose the SQLite or PostgreSQL backend in the Persistence Settings and give it a connection string (the SM_DB_CONNECTION environment variable, or the asset), then try again.", "OK");
                return;
            }
            SqlDialectKind dialect = s.backend == PersistenceBackend.Sqlite ? SqlDialectKind.Sqlite : SqlDialectKind.PostgreSql;
            var options = new SqlOptions { Dialect = dialect, ConnectionString = connection, CreateSchema = false };
            MigrationCheck check = DatabaseMigrator.CheckSql(options);
            if (!check.NeedsMigration && !check.NameKeysStale)
            {
                EditorUtility.DisplayDialog("Persistence", "Nothing to migrate: " + check.Message, "OK");
                return;
            }
            string backups = EditorUtility.OpenFolderPanel("Where should the backup go?", Path.GetDirectoryName(Application.dataPath) ?? ".", "");
            if (string.IsNullOrEmpty(backups))
                return;
            if (!EditorUtility.DisplayDialog("Persistence",
                    $"{check.Message}\n\nSTOP EVERY GAME SERVER that uses this database first (a running Stage 1 server is not stopped by the migration). " +
                    $"A backup is taken into\n{backups}\nbefore anything is changed (PostgreSQL needs pg_dump on the PATH); the change itself is one transaction.", "Migrate", "Cancel"))
                return;
            IBackupStrategy backup = dialect == SqlDialectKind.Sqlite ? (IBackupStrategy)new SqliteFileBackup(backups) : new PgDumpBackup(backups);
            MigrationReport report = DatabaseMigrator.MigrateSql(options, new MigrateOptions { Backup = backup, Log = Debug.Log });
            string collisions = report.NameCollisions.Count > 0
                ? $"\n\n{report.NameCollisions.Count} character name(s) now look the same as an older character's (they keep their own key and still work; rename one of each pair)."
                : "";
            EditorUtility.DisplayDialog("Persistence", DescribeMigration(report, collisions), "OK");
        }

        // ------------------------------------------------------------------ SQL
        [MenuItem(SMMenu.Persistence + "Copy Schema Script (PostgreSQL)", false, SMMenu.Order.Persistence + 60)]
        public static void CopyPostgresSchema()
        {
            GUIUtility.systemCopyBuffer = SqlCharacterDatabase.SchemaScript(SqlDialectKind.PostgreSql);
            EditorUtility.DisplayDialog("Persistence", "The PostgreSQL schema script is on the clipboard. (The first server that starts runs it by itself when Create Schema is on.)", "OK");
        }

        [MenuItem(SMMenu.Persistence + "Copy Schema Script (SQLite)", false, SMMenu.Order.Persistence + 61)]
        public static void CopySqliteSchema()
        {
            GUIUtility.systemCopyBuffer = SqlCharacterDatabase.SchemaScript(SqlDialectKind.Sqlite);
            EditorUtility.DisplayDialog("Persistence", "The SQLite schema script is on the clipboard.", "OK");
        }

        // ------------------------------------------------------------------ check
        [MenuItem(SMMenu.Persistence + "Check Setup", false, SMMenu.Order.Persistence + 3)]
        public static void Check()
        {
            var ok = new StringBuilder();
            var bad = new StringBuilder();
            PersistenceSettings s = AssetDatabase.LoadAssetAtPath<PersistenceSettings>(SettingsPath);
            if (s == null)
                bad.AppendLine("• No Persistence Settings asset: the network game has no accounts (create one with Create Settings).");
            else
            {
                ok.AppendLine($"• Persistence Settings found ({s.backend}, {(s.useDatabase ? "on" : "OFF")}).");
                if (s.backend == PersistenceBackend.PostgreSql && !SqlCharacterDatabase.IsDriverAvailable(SqlDialectKind.PostgreSql))
                    bad.AppendLine("• PostgreSQL is chosen but the Npgsql driver is not in the project (Assets/Plugins).");
                if (s.backend == PersistenceBackend.Sqlite && !SqlCharacterDatabase.IsDriverAvailable(SqlDialectKind.Sqlite))
                    bad.AppendLine("• SQLite is chosen but no SQLite driver (Microsoft.Data.Sqlite or Mono.Data.Sqlite) is in the project.");
                if (!string.IsNullOrEmpty(s.connectionString) && s.connectionString.IndexOf("password", StringComparison.OrdinalIgnoreCase) >= 0)
                    bad.AppendLine("• The connection string in the asset holds a password: it is built into the game. Use the SM_DB_CONNECTION environment variable instead.");
                if (s.devLoginForAllConnections)
                    bad.AppendLine("• Dev Login For All Connections is ON: anyone who can reach the server enters as the dev account. Only for testing on your own machine.");
            }
            if (ItemDatabase.Instance == null)
                bad.AppendLine("• No Item Database: items cannot be named, so the inventory cannot be saved. Run Setup ▸ Create Settings and Databases ▸ Item Database.");
            else
                ok.AppendLine("• Item Database found (it names the items that are saved).");
            if (CharacterCatalog.Instance == null)
                bad.AppendLine("• No Character Catalog: characters cannot be made (Setup ▸ Create Settings and Databases ▸ Character Catalog).");
            else
                ok.AppendLine("• Character Catalog found.");
#if FISHNET
            ok.AppendLine("• Fish-Net is installed. Make sure the Bootstrap scene's Network World has the Net Login relay (Add Missing Relays To Network World).");
#else
            bad.AppendLine("• Fish-Net is not installed (no FISHNET define): the login and save layer for network sessions is not compiled.");
#endif
            EditorUtility.DisplayDialog("Persistence - check", (bad.Length > 0 ? "To fix:\n" + bad + "\n" : "Nothing to fix.\n\n") + "Found:\n" + ok, "OK");
        }
    }

    /// <summary>
    /// Makes an account by hand in the database the Persistence Settings describe: the way in when "Allow Registration" is off (a server for
    /// invited players). Passwords are hashed exactly as the login screen's registration hashes them.
    /// </summary>
    public class PersistenceAccountWindow : EditorWindow
    {
        private string account = "";
        private string password = "";
        private string repeat = "";
        private string status = "";
        private MessageType statusType = MessageType.None;

        public static void Open()
        {
            var w = GetWindow<PersistenceAccountWindow>(true, "Create Account", true);
            w.minSize = new Vector2(400f, 230f);
            w.maxSize = new Vector2(600f, 340f);
            w.Show();
        }

        private void OnGUI()
        {
            EditorGUILayout.HelpBox(
                "Makes an account in the database the Persistence Settings describe (the SM_DB_CONNECTION and SM_DB_TYPE environment variables win over the asset). " +
                "The local-file database cannot be opened while the game runs: stop it first. PostgreSQL can be used while the server runs.",
                MessageType.Info);
            account = EditorGUILayout.TextField("Account name", account);
            password = EditorGUILayout.PasswordField("Password", password);
            repeat = EditorGUILayout.PasswordField("Repeat password", repeat);
            using (new EditorGUI.DisabledScope(string.IsNullOrWhiteSpace(account) || string.IsNullOrEmpty(password)))
            {
                if (GUILayout.Button("Create account", GUILayout.Height(26f)))
                    Create();
            }
            if (!string.IsNullOrEmpty(status))
                EditorGUILayout.HelpBox(status, statusType);
        }

        private void Create()
        {
            if (password != repeat)
            {
                Say("The two passwords are not the same.", MessageType.Warning);
                return;
            }
            PersistenceSettings s = AssetDatabase.LoadAssetAtPath<PersistenceSettings>(SMAssetsEditor.Folder(SMAssets.Settings) + "/" + PersistenceSettings.AssetName + ".asset");
            if (s == null)
            {
                Say("There is no Persistence Settings asset yet: use Create Settings first.", MessageType.Warning);
                return;
            }
            ICharacterDatabase db = null;
            try
            {
                PersistenceLaunchOptions launch = PersistenceLaunchOptions.Parse(new string[0], Environment.GetEnvironmentVariable);
                string chosen = PersistenceLaunchOptions.NormalizeBackend(launch.Backend);
                bool local = chosen != null ? chosen == "local" : s.backend == PersistenceBackend.LocalFile;
                if (Application.isPlaying && local)
                {
                    Say("Stop the game first: the local-file database is open while it plays.", MessageType.Warning);
                    return;
                }
                db = PersistenceService.OpenDatabase(s, launch, null, out string backendName);
                // the same hashing rules as the server: the pepper from SM_PASSWORD_PEPPER_FILE / SM_PASSWORD_PEPPER and the iteration floor (admin and game-master accounts are the ones that matter most, so they are never written in the weaker scheme);
                // a database that a pepper protects is refused by the account service when this process holds none
                if (!AccountPolicyDefaults.TryForOperatorTool(s.passwordIterations, Environment.GetEnvironmentVariable, out AccountPolicy toolPolicy, out string toolProblem))
                {
                    Say("The password pepper is not usable, so no account was made: " + toolProblem, MessageType.Error);
                    return;
                }
                var accounts = new AccountService(db, SystemClock.Instance, toolPolicy);
                AccountResult r = accounts.CreateByOperator(account.Trim(), password);
                if (r.Ok)
                {
                    Say($"Account '{r.Account.Name}' made in the {backendName} database.", MessageType.Info);
                    account = "";
                }
                else
                    Say(r.Message, MessageType.Warning);
            }
            catch (Exception e)
            {
                Say("The database could not be opened: " + e.Message, MessageType.Error);
            }
            finally
            {
                if (db != null)
                {
                    try { db.Dispose(); } catch (Exception) { }
                }
                password = "";
                repeat = "";
            }
        }

        private void Say(string text, MessageType type)
        {
            status = text;
            statusType = type;
            Repaint();
        }
    }

    /// <summary>A read-only look into the local-file database (accounts, characters, who holds them, the audit trail). Works while a server is running.</summary>
    public class PersistenceInspectorWindow : EditorWindow
    {
        private sealed class Row
        {
            public string Account = "";
            public string Name = "";
            public string Card = "";
            public long Version;
            public string Holder = "";
            public string Location = "";
        }

        private readonly List<Row> rows = new List<Row>();
        private readonly List<string> accounts = new List<string>();
        private readonly List<string> audit = new List<string>();
        private string status = "";
        private Vector2 scroll;

        public static void Open()
        {
            var w = GetWindow<PersistenceInspectorWindow>();
            w.titleContent = new GUIContent("Character Database");
            w.Reload();
            w.Show();
        }

        private void OnEnable()
        {
            Reload();
        }

        private void Reload()
        {
            rows.Clear();
            accounts.Clear();
            audit.Clear();
            PersistenceSettings s = AssetDatabase.LoadAssetAtPath<PersistenceSettings>(SMAssetsEditor.Folder(SMAssets.Settings) + "/" + PersistenceSettings.AssetName + ".asset");
            if (s != null && s.backend != PersistenceBackend.LocalFile)
            {
                status = "This window reads the local-file database. The settings use " + s.backend + ": use that database's own tools.";
                return;
            }
            string folder = s != null ? s.ResolveFolder() : Path.Combine(Application.persistentDataPath, "Database");
            if (!Directory.Exists(folder))
            {
                status = "No database yet at " + folder + ".";
                return;
            }
            try
            {
                using (LocalFileDatabase db = LocalFileDatabase.Open(folder, new LocalFileOptions { ReadOnly = true }))
                {
                    long now = UnixTime.NowMs();
                    foreach (AccountRecord a in db.AllAccounts())
                    {
                        accounts.Add($"{a.Name}   made {UnixTime.ToDateTime(a.CreatedMs).ToLocalTime():yyyy-MM-dd HH:mm}   last login {(a.LastLoginMs > 0 ? UnixTime.ToDateTime(a.LastLoginMs).ToLocalTime().ToString("yyyy-MM-dd HH:mm") : "never")}{(a.Banned ? "   BANNED" : "")}");
                        foreach (CharacterSummary c in db.ListCharacters(a.Id, now))
                        {
                            CharacterRecord r = db.GetCharacter(c.Id);
                            string holder = r != null && r.Lease != null ? $"{r.Lease.Host} epoch {r.Lease.Epoch} {r.Lease.State}{(c.Online ? "" : " (void)")}" : "-";
                            string location = r != null ? Short(r.Section(SectionNames.Location)) : "";
                            rows.Add(new Row { Account = a.Name, Name = c.Name, Card = c.Card, Version = c.Version, Holder = holder, Location = location });
                        }
                    }
                    foreach (AuditEntry e in db.ReadAudit(60, null))
                        audit.Add($"{UnixTime.ToDateTime(e.AtMs).ToLocalTime():HH:mm:ss}  {e.Kind}  {e.Detail}");
                    db.Counts(out int accountCount, out int characterCount);
                    status = $"{accountCount} account(s), {characterCount} character(s) in {folder}";
                }
            }
            catch (Exception e)
            {
                status = "Could not read the database: " + e.Message;
            }
        }

        private static string Short(string json)
        {
            if (string.IsNullOrEmpty(json))
                return "";
            LocationData d = JsonUtility.FromJson<LocationData>(json);
            return d != null ? $"{d.realm} ({d.x:0}, {d.y:0}, {d.z:0})" : "";
        }

        private void OnGUI()
        {
            GUILayout.BeginHorizontal(EditorStyles.toolbar);
            if (GUILayout.Button("Refresh", EditorStyles.toolbarButton, GUILayout.Width(70f)))
                Reload();
            GUILayout.Label(status, EditorStyles.miniLabel);
            GUILayout.EndHorizontal();
            scroll = EditorGUILayout.BeginScrollView(scroll);
            GUILayout.Label("Accounts", EditorStyles.boldLabel);
            foreach (string a in accounts)
                GUILayout.Label(a);
            GUILayout.Space(8f);
            GUILayout.Label("Characters", EditorStyles.boldLabel);
            foreach (Row r in rows)
                GUILayout.Label($"{r.Name}  [{r.Account}]  {r.Card}   v{r.Version}   held: {r.Holder}   at: {r.Location}");
            GUILayout.Space(8f);
            GUILayout.Label("Recent changes of authority", EditorStyles.boldLabel);
            foreach (string e in audit)
                GUILayout.Label(e, EditorStyles.miniLabel);
            EditorGUILayout.EndScrollView();
        }
    }
}
#endif
