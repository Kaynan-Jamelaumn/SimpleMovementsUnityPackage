#if UNITY_EDITOR
using System;
using System.IO;
using GameNet.Persistence;
using UnityEditor;
using UnityEngine;

namespace GameNet.EditorTools
{
    /// <summary>
    /// Network ▸ Persistence: the operator's tools for a live game. Account Admin (ban, unban, reset a password, end every session), invite codes, backup and restore of the local database,
    /// the PostgreSQL backup commands, and the step that must follow a restore. The rules live in <see cref="OperatorTools"/> and <see cref="LocalDatabaseBackup"/> (plain C#, tested in a container); this file is the Unity side.
    /// </summary>
    public static class OperatorMenu
    {

        [MenuItem(SMMenu.Accounts + "Account Admin (ban, unban, reset password)...", false, SMMenu.Order.Accounts + 1)]
        public static void AccountAdmin() => AccountAdminWindow.Open();

        [MenuItem(SMMenu.Accounts + "Generate Invite Codes...", false, SMMenu.Order.Accounts + 2)]
        public static void InviteCodes() => InviteCodesWindow.Open();

        [MenuItem(SMMenu.Persistence + "Backup Local Database...", false, SMMenu.Order.Persistence + 22)]
        public static void BackupLocal()
        {
            if (Application.isPlaying)
            {
                EditorUtility.DisplayDialog("Backup", "Stop the game first: a database that is open while it plays cannot be copied safely.", "OK");
                return;
            }
            string folder = OperatorDatabase.LocalFolder();
            if (!LocalDatabaseBackup.LooksLikeDatabase(folder))
            {
                EditorUtility.DisplayDialog("Backup", "There is no local database yet at\n" + folder, "OK");
                return;
            }
            string backups = EditorUtility.OpenFolderPanel("Where should the backup go? (not inside the database folder)", Path.GetDirectoryName(folder) ?? ".", "");
            if (string.IsNullOrEmpty(backups))
                return;
            LocalBackupResult r = LocalDatabaseBackup.Backup(folder, backups, UnixTime.NowMs());
            EditorUtility.DisplayDialog("Backup", r.Message + (r.Ok ? "\n\nKeep a copy somewhere other than this machine." : ""), "OK");
        }

        [MenuItem(SMMenu.Persistence + "Restore Local Database From Backup...", false, SMMenu.Order.Persistence + 23)]
        public static void RestoreLocal()
        {
            if (Application.isPlaying)
            {
                EditorUtility.DisplayDialog("Restore", "Stop the game first.", "OK");
                return;
            }
            string folder = OperatorDatabase.LocalFolder();
            string backup = EditorUtility.OpenFolderPanel("Choose the backup folder (the one made by Backup Local Database)", Path.GetDirectoryName(folder) ?? ".", "");
            if (string.IsNullOrEmpty(backup))
                return;
            if (!LocalDatabaseBackup.LooksLikeDatabase(backup))
            {
                EditorUtility.DisplayDialog("Restore", "That folder is not a database backup (it has no snapshot.bin and no wal-*.log).", "OK");
                return;
            }
            if (!EditorUtility.DisplayDialog("Restore",
                    $"Replace the database in\n{folder}\n\nwith the backup\n{backup}\n\nWhat is there now is moved to a folder next to it ('.before-restore-<time>'), not deleted. " +
                    "Everything stored after the backup is gone from the live database. Stop every server that uses this folder first.", "Restore", "Cancel"))
                return;
            LocalBackupResult r = LocalDatabaseBackup.Restore(backup, folder, UnixTime.NowMs());
            EditorUtility.DisplayDialog("Restore", r.Message, "OK");
        }

        [MenuItem(SMMenu.Persistence + "PostgreSQL: Copy Backup And Restore Commands", false, SMMenu.Order.Persistence + 62)]
        public static void CopyPgCommands()
        {
            PersistenceSettings s = OperatorDatabase.Settings;
            string connection = Environment.GetEnvironmentVariable("SM_DB_CONNECTION");
            if (string.IsNullOrWhiteSpace(connection) && s != null)
                connection = s.connectionString;
            string file = "simplemovements-" + DateTime.UtcNow.ToString("yyyyMMdd") + ".dump";
            string commands = OperatorTools.PgBackupCommands(connection, file);
            if (commands == null)
            {
                EditorUtility.DisplayDialog("Backup", "No PostgreSQL database is named: set SM_DB_CONNECTION (or the connection string in the Persistence Settings) to something like\nHost=...;Database=...;Username=...\nand try again.", "OK");
                return;
            }
            GUIUtility.systemCopyBuffer = commands;
            EditorUtility.DisplayDialog("Backup", "The commands are on the clipboard (the password is not in them: give it through PGPASSWORD or a .pgpass file).\n\nBack up daily and test a restore into an empty database before you need it.", "OK");
        }

        [MenuItem(SMMenu.Persistence + "After Restoring A Backup (new instance id, end every session)...", false, SMMenu.Order.Persistence + 42)]
        public static void AfterRestore()
        {
            if (!EditorUtility.DisplayDialog("After a restore",
                    "Run this ONCE after a database was restored from a backup, with every server stopped.\n\n" +
                    "It gives the database a new instance id (a process that remembers the old one is refused), deletes every resume token (every remembered device asks for the password again) and ends every live session. " +
                    "It does not undo anything the backup lacks: re-apply the password resets and bans made after the backup BEFORE players are let in.", "Run it", "Cancel"))
                return;
            AccountService accounts = OperatorDatabase.Open(out ICharacterDatabase db, out string backend, out string problem);
            if (accounts == null)
            {
                EditorUtility.DisplayDialog("After a restore", problem, "OK");
                return;
            }
            try
            {
                var hub = db as IHubDatabase;
                if (hub == null)
                {
                    EditorUtility.DisplayDialog("After a restore", "This database cannot do that from here.", "OK");
                    return;
                }
                string id = hub.ChangeDbInstanceId(OperatorTools.CleanOperatorName(Environment.UserName), UnixTime.NowMs());
                EditorUtility.DisplayDialog("After a restore", $"Done ({backend}). The new instance id is {id}.\n\nEvery resume token was deleted and every session ended. Re-apply the resets and bans made after the backup before the server starts.", "OK");
            }
            catch (Exception e)
            {
                EditorUtility.DisplayDialog("After a restore", "It could not be done (nothing was changed): " + e.Message, "OK");
            }
            finally
            {
                try { db.Dispose(); } catch (Exception) { }
            }
        }
    }

    /// <summary>Opens the database the Persistence Settings describe (the SM_DB_* environment variables win over the asset), the way the server does, for the operator's tools.</summary>
    internal static class OperatorDatabase
    {
        public static PersistenceSettings Settings => AssetDatabase.LoadAssetAtPath<PersistenceSettings>(SMAssetsEditor.Folder(SMAssets.Settings) + "/" + PersistenceSettings.AssetName + ".asset");

        public static string LocalFolder()
        {
            PersistenceSettings s = Settings;
            return s != null ? s.ResolveFolder() : Path.Combine(Application.persistentDataPath, "Database");
        }

        /// <summary>The account service over the database, with the same pepper and hashing rules as the server; null and a message when that is not possible. The caller disposes <paramref name="db"/>.</summary>
        public static AccountService Open(out ICharacterDatabase db, out string backendName, out string problem)
        {
            db = null;
            backendName = "";
            problem = "";
            PersistenceSettings s = Settings;
            if (s == null)
            {
                problem = "There is no Persistence Settings asset yet: use Network ▸ Persistence ▸ Create Settings first.";
                return null;
            }
            try
            {
                PersistenceLaunchOptions launch = PersistenceLaunchOptions.Parse(new string[0], Environment.GetEnvironmentVariable);
                string chosen = PersistenceLaunchOptions.NormalizeBackend(launch.Backend);
                bool local = chosen != null ? chosen == "local" : s.backend == PersistenceBackend.LocalFile;
                if (Application.isPlaying && local)
                {
                    problem = "Stop the game first: the local-file database is open while it plays.";
                    return null;
                }
                if (!AccountPolicyDefaults.TryForOperatorTool(s.passwordIterations, Environment.GetEnvironmentVariable, out AccountPolicy policy, out string policyProblem))
                {
                    problem = "The password pepper is not usable, so nothing was done: " + policyProblem;
                    return null;
                }
                db = PersistenceService.OpenDatabase(s, launch, null, out backendName);
                return new AccountService(db, SystemClock.Instance, policy);
            }
            catch (Exception e)
            {
                if (db != null)
                {
                    try { db.Dispose(); } catch (Exception) { }
                    db = null;
                }
                problem = "The database could not be opened: " + e.Message;
                return null;
            }
        }
    }

    /// <summary>
    /// Ban, unban, reset a password, end every session of an account, look an account up. It works on the database the Persistence Settings describe: PostgreSQL while the server runs (a player who is logged in is removed within about a minute
    /// when the server is another process), the local-file database only while nothing else has it open. Every action is written to the audit trail under the operator's name.
    /// </summary>
    public class AccountAdminWindow : EditorWindow
    {
        private string account = "";
        private string reason = "";
        private string operatorName = "";
        private int banDays;
        private string newPassword = "";
        private string repeat = "";
        private string info = "";
        private string status = "";
        private MessageType statusType = MessageType.None;
        private Vector2 scroll;

        public static void Open()
        {
            var w = GetWindow<AccountAdminWindow>(true, "Account Admin", true);
            w.minSize = new Vector2(460f, 560f);
            w.Show();
        }

        private void OnEnable()
        {
            if (string.IsNullOrEmpty(operatorName))
                operatorName = OperatorTools.CleanOperatorName(Environment.UserName);
        }

        private void OnGUI()
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);
            EditorGUILayout.HelpBox(
                "Works on the database the Persistence Settings describe. Use PostgreSQL for a live server: the editor can reach it while the server runs (through a VPN or an SSH tunnel; never expose the database to the internet). " +
                "A ban or a reset ends the account's sessions: a player who is online leaves within about a minute when the server is another process. The local-file database cannot be opened while a server has it.",
                MessageType.Info);
            account = EditorGUILayout.TextField("Account name", account);
            operatorName = EditorGUILayout.TextField("Your name (audit trail)", operatorName);
            using (new EditorGUI.DisabledScope(string.IsNullOrWhiteSpace(account)))
            {
                if (GUILayout.Button("Look up", GUILayout.Height(24f)))
                    Act(null, (accounts, name) => null);

                GUILayout.Space(6f);
                EditorGUILayout.LabelField("Ban", EditorStyles.boldLabel);
                banDays = EditorGUILayout.IntField("Days (0 = for good)", banDays);
                reason = EditorGUILayout.TextField("Reason (for the log)", reason);
                if (GUILayout.Button("Ban account", GUILayout.Height(24f)))
                    Act($"Ban '{account.Trim()}' {(banDays <= 0 ? "for good" : "for " + banDays + " day(s)")}?\n\nEvery session and remembered device of the account ends.",
                        (accounts, name) => accounts.BanByOperator(name, OperatorTools.BanUntil(UnixTime.NowMs(), banDays), string.IsNullOrWhiteSpace(reason) ? "no reason given" : reason.Trim(), OperatorTools.CleanOperatorName(operatorName)));
                if (GUILayout.Button("Unban account", GUILayout.Height(24f)))
                    Act(null, (accounts, name) => accounts.UnbanByOperator(name, OperatorTools.CleanOperatorName(operatorName)));

                GUILayout.Space(6f);
                EditorGUILayout.LabelField("Password", EditorStyles.boldLabel);
                newPassword = EditorGUILayout.PasswordField("New password", newPassword);
                repeat = EditorGUILayout.PasswordField("Repeat", repeat);
                using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(newPassword)))
                {
                    if (GUILayout.Button("Reset password", GUILayout.Height(24f)))
                    {
                        if (newPassword != repeat)
                            Say("The two passwords are not the same.", MessageType.Warning);
                        else
                        {
                            string password = newPassword;
                            Act($"Set a new password for '{account.Trim()}'?\n\nEvery session and remembered device of the account ends. Tell the player the new password in a private message.",
                                (accounts, name) => accounts.SetPasswordByOperator(name, password));
                            newPassword = "";
                            repeat = "";
                        }
                    }
                }

                GUILayout.Space(6f);
                EditorGUILayout.LabelField("Incident", EditorStyles.boldLabel);
                if (GUILayout.Button("End every session of the account", GUILayout.Height(24f)))
                    Act($"End every session and remembered device of '{account.Trim()}'?",
                        (accounts, name) => accounts.EndSessionsByOperator(name, "ended by " + OperatorTools.CleanOperatorName(operatorName)));
            }
            if (!string.IsNullOrEmpty(status))
                EditorGUILayout.HelpBox(status, statusType);
            if (!string.IsNullOrEmpty(info))
                EditorGUILayout.HelpBox(info, MessageType.None);
            EditorGUILayout.EndScrollView();
        }

        /// <summary>Opens the database, runs the action (when it is not null), shows what became of it and the account's state, and closes the database.</summary>
        private void Act(string confirm, Func<AccountService, string, AccountResult> action)
        {
            if (confirm != null && !EditorUtility.DisplayDialog("Account Admin", confirm, "Do it", "Cancel"))
                return;
            AccountService accounts = OperatorDatabase.Open(out ICharacterDatabase db, out string backend, out string problem);
            if (accounts == null)
            {
                Say(problem, MessageType.Error);
                return;
            }
            try
            {
                string name = account.Trim();
                AccountResult r = action(accounts, name);
                if (r != null)
                    Say(r.Message, r.Ok ? MessageType.Info : MessageType.Warning);
                else
                    Say("Looked up in the " + backend + " database.", MessageType.None);
                info = OperatorTools.Describe(db.FindAccountByName(name), UnixTime.NowMs());
            }
            catch (Exception e)
            {
                Say("That could not be done: " + e.Message, MessageType.Error);
            }
            finally
            {
                try { db.Dispose(); } catch (Exception) { }
            }
        }

        private void Say(string text, MessageType type)
        {
            status = text;
            statusType = type;
            Repaint();
        }
    }

    /// <summary>Makes invitation codes: strong random codes for a launch. The server reads them from the SM_INVITE_CODES environment variable (they are never stored in an asset) and keeps only keyed hashes.</summary>
    public class InviteCodesWindow : EditorWindow
    {
        private int count = 20;
        private string codes = "";

        public static void Open()
        {
            var w = GetWindow<InviteCodesWindow>(true, "Invite Codes", true);
            w.minSize = new Vector2(440f, 420f);
            w.Show();
        }

        private void OnGUI()
        {
            EditorGUILayout.HelpBox(
                "1. Generate codes and give them to your players.\n" +
                "2. Give the server the same codes in the environment variable SM_INVITE_CODES (comma separated; Copy as environment value does that).\n" +
                "3. Tick Invite Code Required in the Persistence Settings (or set SM_INVITE_REQUIRED=1).\n\n" +
                "A code works for as many registrations as you leave it in SM_INVITE_CODES: take it out and restart to stop it. Existing accounts are not affected.",
                MessageType.Info);
            count = EditorGUILayout.IntSlider("How many", count, 1, OperatorTools.MaxInviteCodes);
            if (GUILayout.Button("Generate", GUILayout.Height(24f)))
                codes = string.Join("\n", OperatorTools.NewInviteCodes(count));
            EditorGUILayout.TextArea(codes, GUILayout.MinHeight(180f));
            using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(codes)))
            {
                if (GUILayout.Button("Copy codes (one per line)"))
                    GUIUtility.systemCopyBuffer = codes;
                if (GUILayout.Button("Copy as environment value (SM_INVITE_CODES)"))
                    GUIUtility.systemCopyBuffer = OperatorTools.InviteCodesForEnvironment(codes.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries));
            }
        }
    }
}
#endif
