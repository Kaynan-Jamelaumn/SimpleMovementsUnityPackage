#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using GameNet.Persistence;
using GameNet.Security;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace GameNet.EditorTools
{
    /// <summary>
    /// Network ▸ Security: the few things that keep other players' passwords and the server safe, made easy to do right.
    /// <list type="bullet">
    /// <item>Create the Security Settings (what a client trusts; strict for a published game, relaxed for development).</item>
    /// <item>Generate the server's identity: a key pair whose PUBLIC half is built into the game (so a client only talks to the real server) and whose PRIVATE half stays on the server.</item>
    /// <item>Generate a password pepper (a server secret that makes a stolen database useless), saved to a protected file.</item>
    /// <item>Check Setup, and a build step that REFUSES to build a game with a private key or a database password inside it.</item>
    /// </list>
    /// </summary>
    public static class SecurityMenu
    {

        private static string SettingsPath => SMAssetsEditor.Folder(SMAssets.Settings) + "/" + SecuritySettings.AssetName + ".asset";

        // ------------------------------------------------------------------ settings
        [MenuItem(SMMenu.Security + "Create Security Settings (development)", false, SMMenu.Order.Security)]
        public static void CreateDevelopmentSettings() => Create(true);

        [MenuItem(SMMenu.Security + "Create Security Settings (published game)", false, SMMenu.Order.Security + 1)]
        public static void CreateReleaseSettings() => Create(false);

        [MenuItem(SMMenu.Security + "Select Security Settings", false, SMMenu.Order.Security + 2)]
        public static void SelectSettings()
        {
            SecuritySettings s = AssetDatabase.LoadAssetAtPath<SecuritySettings>(SettingsPath);
            if (s == null)
            {
                EditorUtility.DisplayDialog("Security", "There are no Security Settings yet: use Create Security Settings. Without the asset a build trusts no server it has not met before, and the editor trusts the first key a server shows.", "OK");
                return;
            }
            Selection.activeObject = s;
            EditorGUIUtility.PingObject(s);
        }

        private static SecuritySettings Create(bool development)
        {
            string path = SettingsPath;
            SecuritySettings existing = AssetDatabase.LoadAssetAtPath<SecuritySettings>(path);
            if (existing != null)
            {
                Selection.activeObject = existing;
                EditorGUIUtility.PingObject(existing);
                if (!EditorUtility.DisplayDialog("Security", $"{path} exists. Replace it with fresh defaults? (Pinned keys in it would be lost.)", "Replace", "Keep it"))
                    return existing;
                AssetDatabase.DeleteAsset(path);
            }
            var s = ScriptableObject.CreateInstance<SecuritySettings>();
            s.allowTrustOnFirstUse = development;
            s.redirectAllowPrivateAddresses = development;
            AssetDatabase.CreateAsset(s, path);
            AssetDatabase.SaveAssets();
            Selection.activeObject = s;
            EditorGUIUtility.PingObject(s);
            EditorUtility.DisplayDialog("Security",
                development
                    ? $"Created {path} for DEVELOPMENT: clients remember the first server key they see, and redirects to local addresses are allowed.\n\nBefore you publish: Generate Server Identity, and create the settings again for a published game."
                    : $"Created {path} for a PUBLISHED game: clients connect only to a server that holds a key pinned here.\n\nNext: Generate Server Identity (it pins the public key for you).",
                "OK");
            return s;
        }

        // ------------------------------------------------------------------ the server's identity
        [MenuItem(SMMenu.Security + "Generate Server Identity...", false, SMMenu.Order.Security + 20)]
        public static void GenerateIdentity()
        {
            // the dialog opens in the user's own folder, not in the project (the project folder is normally the root of the source repository, where a private key gets committed)
            string path = EditorUtility.SaveFilePanel("Where should the server's PRIVATE key be saved? (keep it out of the project and out of source control)", SecretsFolder(), "server-identity.key", "key");
            if (string.IsNullOrEmpty(path))
                return;
            string full = Path.GetFullPath(path);
            if (IsInside(full, Application.dataPath))
            {
                EditorUtility.DisplayDialog("Security", "That file is inside this project's Assets folder: it would be built into the game and every player could read it. Choose a folder outside Assets.", "OK");
                return;
            }
            if (IsInside(full, Path.GetDirectoryName(Application.dataPath)))
            {
                EditorUtility.DisplayDialog("Security", "That file is inside this project's folder, which is normally the root of its source repository: a private key there is committed sooner or later. Choose a folder outside the project.", "OK");
                return;
            }
            if (File.Exists(full) && !EditorUtility.DisplayDialog("Security", $"{full} exists. Replace it with a NEW identity? Clients that pin the old public key would refuse the new server until the game is updated.", "Replace", "Cancel"))
                return;
            ServerIdentity id = ServerIdentity.Generate();
            try
            {
                string dir = Path.GetDirectoryName(full);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                    FilePermissions.TryRestrict(dir, FilePermissions.OwnerOnlyDirectory);
                }
                FilePermissions.WriteSecretFile(full, "# Simple Movements server identity (PRIVATE key). Keep this file secret and backed up; never commit it.\n" + id.ToPrivateText()); // owner-only from the first byte
            }
            catch (Exception e)
            {
                EditorUtility.DisplayDialog("Security", "The key file could not be written: " + e.Message, "OK");
                return;
            }
            SecuritySettings s = AssetDatabase.LoadAssetAtPath<SecuritySettings>(SettingsPath);
            bool pinned = false;
            if (s != null || EditorUtility.DisplayDialog("Security", "There are no Security Settings yet. Create them (for a published game) and pin the new public key?", "Create", "Not now"))
            {
                if (s == null)
                    s = Create(false);
                if (s != null && !s.pinnedServerKeys.Contains(id.PublicKeyText))
                {
                    s.pinnedServerKeys.Add(id.PublicKeyText);
                    EditorUtility.SetDirty(s);
                    AssetDatabase.SaveAssets();
                    pinned = true;
                }
            }
            EditorGUIUtility.systemCopyBuffer = id.PublicKeyText;
            EditorUtility.DisplayDialog("Security",
                "Server identity made.\n\n" +
                "Public key (copied to the clipboard; safe to share, built into the game):\n" + id.PublicKeyText + "\n\n" +
                "Fingerprint (what a player or an operator can compare):\n" + id.Fingerprint + "\n\n" +
                (pinned ? "The public key was pinned in the Security Settings.\n\n" : "Pin it in the Security Settings (Pinned Server Keys) before you build the game.\n\n") +
                "The PRIVATE key is in:\n" + full + "\n\n" +
                "Give it to the SERVER only: set the environment variable SM_SERVER_KEY_FILE to that path (or SM_SERVER_KEY to the key text). Never put it in the game, and keep it out of source control.",
                "OK");
        }

        private static bool IsInside(string file, string folder)
        {
            string f = Path.GetFullPath(file).Replace('\\', '/').TrimEnd('/') + "/";
            string d = Path.GetFullPath(folder).Replace('\\', '/').TrimEnd('/') + "/";
            return f.StartsWith(d, StringComparison.OrdinalIgnoreCase);
        }

        [MenuItem(SMMenu.Security + "Pin Public Key From Clipboard", false, SMMenu.Order.Security + 21)]
        public static void PinFromClipboard()
        {
            string text = (EditorGUIUtility.systemCopyBuffer ?? "").Trim();
            if (!KeyText.TryParsePublic(text, out _, out string error))
            {
                EditorUtility.DisplayDialog("Security", "The clipboard does not hold a server PUBLIC key (smpub1:...): " + error, "OK");
                return;
            }
            SecuritySettings s = AssetDatabase.LoadAssetAtPath<SecuritySettings>(SettingsPath);
            if (s == null)
                s = Create(false);
            if (s == null)
                return;
            if (!s.pinnedServerKeys.Contains(text))
            {
                s.pinnedServerKeys.Add(text);
                EditorUtility.SetDirty(s);
                AssetDatabase.SaveAssets();
            }
            EditorUtility.DisplayDialog("Security", "Pinned. Fingerprint: " + Fingerprints.Of(Convert.FromBase64String(text.Substring(KeyText.PublicPrefix.Length).Trim())), "OK");
        }

        // ------------------------------------------------------------------ the pepper
        [MenuItem(SMMenu.Security + "Generate Password Pepper (saves it to a protected file)...", false, SMMenu.Order.Security + 22)]
        public static void GeneratePepper()
        {
            // The pepper is the one secret that makes a stolen database useless: it never goes through the clipboard (clipboard history, cloud clipboard sync and clipboard managers keep it) but into a file that only its owner can read.
            string path = EditorUtility.SaveFilePanel("Where should the password PEPPER be saved? (keep it out of the project and out of source control)", SecretsFolder(), "password-pepper.key", "key");
            if (string.IsNullOrEmpty(path))
                return;
            string full = Path.GetFullPath(path);
            if (IsInside(full, Application.dataPath) || IsInside(full, Path.GetDirectoryName(Application.dataPath)))
            {
                EditorUtility.DisplayDialog("Security", "That file is inside this project: it would be built into the game or committed to source control. Choose a folder outside the project.", "OK");
                return;
            }
            if (File.Exists(full) && !EditorUtility.DisplayDialog("Security", $"{full} exists. Replace it with a NEW pepper? Accounts hashed under the old one could no longer log in unless the old pepper is kept as a retired one.", "Replace", "Cancel"))
                return;
            var bytes = new byte[32];
            SystemRandom.Instance.GetBytes(bytes);
            try
            {
                string dir = Path.GetDirectoryName(full);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                    FilePermissions.TryRestrict(dir, FilePermissions.OwnerOnlyDirectory);
                }
                FilePermissions.WriteSecretFile(full, "# Simple Movements password pepper. Keep this file secret and back it up apart from the database. One pepper per line, the current one first, retired ones after it.\n" + Convert.ToBase64String(bytes) + "\n");
            }
            catch (Exception e)
            {
                EditorUtility.DisplayDialog("Security", "The pepper file could not be written: " + e.Message, "OK");
                return;
            }
            Array.Clear(bytes, 0, bytes.Length);
            EditorUtility.DisplayDialog("Security",
                "A new password pepper was saved to:\n" + full + "\n\n" +
                "Give it to the SERVER by naming the file in the environment variable SM_PASSWORD_PEPPER_FILE (the file must stay readable by the server's account only), and back it up separately from the database: " +
                "without it nobody can log in, with it a stolen database alone cannot be attacked. Never put it in the game, the project or the database.\n\n" +
                "To replace a pepper later keep the old one in the same file, on a line below the new one.", "OK");
        }

        /// <summary>A folder in the user's own profile (never the project) where a secret may be saved by default.</summary>
        private static string SecretsFolder()
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return string.IsNullOrEmpty(home) ? Environment.CurrentDirectory : home;
        }

        // ------------------------------------------------------------------ remembered keys
        [MenuItem(SMMenu.Security + "Forget Remembered Server Keys (this machine)", false, SMMenu.Order.Security + 23)]
        public static void ForgetKeys()
        {
            if (!EditorUtility.DisplayDialog("Security", "Forget the server keys this machine remembered by trust on first use? The next connection to a server will remember its key again.", "Forget", "Cancel"))
                return;
            int n = new PlayerPrefsKeyStore().ForgetAll();
            EditorUtility.DisplayDialog("Security", n + " remembered key(s) forgotten.", "OK");
        }

        // ------------------------------------------------------------------ the setup self-check
        [MenuItem(SMMenu.Security + "Run Self Checks", false, SMMenu.Order.Security + 40)]
        public static void RunSelfChecks()
        {
            List<CheckResult> results = NetSelfChecks.Build(false).RunAll();
            string text = SelfCheckRegistry.Format(results);
            Debug.Log("[Security] Setup self-check:\n" + text);
            EditorUtility.DisplayDialog("Security - self checks (client side; a running server also checks its database, relay and identity)", text.Length > 1800 ? text.Substring(0, 1800) + "\n..." : text, "OK");
        }

        // ------------------------------------------------------------------ the server calls
        [MenuItem(SMMenu.Security + "Check Server Calls (RPC Guard)", false, SMMenu.Order.Security + 41)]
        public static void CheckServerCalls()
        {
            List<RpcScanFinding> findings = RpcSourceScanner.ScanFolder(Application.dataPath);
            if (findings.Count == 0)
            {
                EditorUtility.DisplayDialog("Security - server calls",
                    "Every [ServerRpc] handler in this project starts with the shared gate (NetRpcGuard.Enter) and names a call that is defined with its limits.\n\n" +
                    "Not covered by it, and each marked with  // rpc-guard-ok: reason  as a decision: Fish-Net's [Replicate] prediction input (the player's movement: only its owner can feed it, Fish-Net's own queue bounds it, the server sanitises it) and any RegisterBroadcast.", "OK");
                return;
            }
            var sb = new StringBuilder();
            foreach (RpcScanFinding f in findings)
                sb.AppendLine(f.File.Replace('\\', '/').Replace(Application.dataPath.Replace('\\', '/'), "Assets") + ":" + f.Line + " " + f.Message);
            Debug.LogError("[Security] Server calls without the shared gate:\n" + sb);
            EditorUtility.DisplayDialog("Security - server calls",
                findings.Count + " problem(s): a [ServerRpc] handler that does not start with  if (!NetRpcGuard.Enter(conn, MyRpc)) return;  (a stranger who has not logged in could call it), or a [Replicate] / RegisterBroadcast without a  // rpc-guard-ok: reason  comment. See the Console for the list.", "OK");
        }

        // ------------------------------------------------------------------ the cryptography self-test
        [MenuItem(SMMenu.Security + "Run Crypto Self Test", false, SMMenu.Order.Security + 42)]
        public static void RunSelfTest()
        {
            SelfTestResult r = SelfTest.Run(true);
            Debug.Log("[Security] " + r.Summary());
            EditorUtility.DisplayDialog("Security - crypto self test",
                r.Summary() + "\n\nThis ran in the EDITOR's runtime. A game build (IL2CPP, a console...) runs the same test when a server starts and before a client shows the login screen: " +
                "a build whose cryptography computes a wrong answer refuses to log in.", "OK");
        }

        // ------------------------------------------------------------------ the check
        [MenuItem(SMMenu.Security + "Check Setup", false, SMMenu.Order.Security + 3)]
        public static void CheckSetup()
        {
            List<string> lines = Check();
            string text = string.Join("\n", lines);
            Debug.Log("[Security] Setup check:\n" + text);
            EditorUtility.DisplayDialog("Security - setup check", text.Length > 1800 ? text.Substring(0, 1800) + "\n..." : text, "OK");
        }

        /// <summary>What is fine and what is not, one line each (✔ fine, ⚠ should be fixed before publishing, ✖ wrong now).</summary>
        public static List<string> Check()
        {
            var lines = new List<string>();
            SecuritySettings s = AssetDatabase.LoadAssetAtPath<SecuritySettings>(SettingsPath);
            if (s == null)
                lines.Add("⚠ No Security Settings asset: a build trusts no unknown server, and the editor trusts the first key a server shows (create it: Create Security Settings).");
            else
            {
                lines.Add(s.pinnedServerKeys.Count > 0 ? $"✔ {s.pinnedServerKeys.Count} server key(s) pinned." : "⚠ No server key is pinned (Generate Server Identity): a published client could not verify any server.");
                foreach (string p in s.Problems())
                    lines.Add((p.Contains("PRIVATE") ? "✖ " : "⚠ ") + p);
                bool messageLimitOk = s.maxClientMessageKiB >= SecuritySettings.MinClientMessageKiB && s.maxClientMessageKiB <= SecuritySettings.MaxClientMessageKiB;
                lines.Add(messageLimitOk
                    ? $"✔ The server accepts client messages of at most {s.maxClientMessageKiB} KiB (applied to the network library when a server starts; the server's self-check reads it back)."
                    : $"✖ Max Client Message is {s.maxClientMessageKiB} KiB: it must be {SecuritySettings.MinClientMessageKiB}-{SecuritySettings.MaxClientMessageKiB} KiB.");
            }
            PersistenceSettings ps = AssetDatabase.LoadAssetAtPath<PersistenceSettings>(SMAssetsEditor.Folder(SMAssets.Settings) + "/" + PersistenceSettings.AssetName + ".asset");
            if (ps == null)
                lines.Add("• No Persistence Settings: the game runs without accounts (no passwords involved).");
            else
            {
                if (HasPassword(ps.connectionString))
                    lines.Add("✖ The Persistence Settings' connection string contains a password: it would be built into the game. Use the SM_DB_CONNECTION environment variable.");
                if (!string.IsNullOrWhiteSpace(ps.connectionString) && ps.backend == PersistenceBackend.PostgreSql && ConnectionStrings.TlsProblem(ps.connectionString) != null)
                    lines.Add("✖ The Persistence Settings' connection string reaches another machine without verified TLS: add 'SSL Mode=VerifyFull' (the server refuses to open such a link unless SM_DB_ALLOW_INSECURE=1).");
                if (ps.devLoginForAllConnections)
                    lines.Add("⚠ Dev Login For All Connections is on: anybody could log in without a password (a build ignores it; the editor honours it).");
                if (ps.devLoginForHost)
                    lines.Add("⚠ Dev Login For Host is on: the host's own player skips the password (fine for the quick local run; turn it off for a game other people host).");
                if (ps.passwordIterations < PasswordHasher.DefaultIterations)
                    lines.Add($"• Password Iterations ({ps.passwordIterations}) is below {PasswordHasher.DefaultIterations}: the server uses {PasswordHasher.DefaultIterations} anyway.");
            }
            string dbConnection = Environment.GetEnvironmentVariable("SM_DB_CONNECTION");
            if (!string.IsNullOrWhiteSpace(dbConnection) && ConnectionStrings.TlsProblem(dbConnection) != null)
                lines.Add("✖ SM_DB_CONNECTION reaches another machine without verified TLS: add 'SSL Mode=VerifyFull' (the server refuses to open such a link unless SM_DB_ALLOW_INSECURE=1).");
            string pepper = Environment.GetEnvironmentVariable("SM_PASSWORD_PEPPER");
            string pepperFile = Environment.GetEnvironmentVariable("SM_PASSWORD_PEPPER_FILE");
            lines.Add(string.IsNullOrWhiteSpace(pepper) && string.IsNullOrWhiteSpace(pepperFile)
                ? "⚠ Neither SM_PASSWORD_PEPPER_FILE nor SM_PASSWORD_PEPPER is set in this environment: passwords are stored without a pepper (a dedicated server refuses to start without one)."
                : !string.IsNullOrWhiteSpace(pepperFile) ? "✔ A password pepper file is named in this environment." : "✔ A password pepper is set in this environment (a file, SM_PASSWORD_PEPPER_FILE, is the safer place for it).");
            string key = Environment.GetEnvironmentVariable("SM_SERVER_KEY");
            string keyFile = Environment.GetEnvironmentVariable("SM_SERVER_KEY_FILE");
            lines.Add(!string.IsNullOrWhiteSpace(key) || !string.IsNullOrWhiteSpace(keyFile)
                ? "✔ A server key is configured in this environment."
                : "• No SM_SERVER_KEY / SM_SERVER_KEY_FILE in this environment: a host or the editor makes its own key file; a dedicated server needs one (Generate Server Identity).");
            foreach (string leak in FindPrivateKeysInAssets())
                lines.Add("✖ A private key is stored in the project's assets: " + leak);
            return lines;
        }

        /// <summary>Does the connection string carry a password, under ANY spelling the database driver reads (<c>Password = x</c>, <c>PSW=x</c>, a tab before the <c>=</c>...)? The one parser: <see cref="ConnectionStrings"/>.</summary>
        internal static bool HasPassword(string connectionString) => ConnectionStrings.HasPassword(connectionString);

        private static readonly HashSet<string> BinaryExtensions = new HashSet<string> { ".meta", ".png", ".jpg", ".jpeg", ".tga", ".psd", ".exr", ".wav", ".mp3", ".ogg", ".fbx", ".mp4", ".bank", ".dll", ".so" };

        /// <summary>Text files under the folders that are built into a game (Resources, StreamingAssets) that hold a private key.</summary>
        internal static List<string> FindPrivateKeysInAssets()
        {
            var found = new List<string>();
            string root = Application.dataPath;
            foreach (string folder in new[] { "Resources", "StreamingAssets" })
            {
                string dir = Path.Combine(root, folder);
                if (!Directory.Exists(dir))
                    continue;
                foreach (string file in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                {
                    string ext = Path.GetExtension(file).ToLowerInvariant();
                    if (BinaryExtensions.Contains(ext))
                        continue; // pictures, sounds and models cannot hold a key as text (and are large)
                    try
                    {
                        var info = new FileInfo(file);
                        if (info.Length > 2 * 1024 * 1024)
                            continue;
                        string text = File.ReadAllText(file, Encoding.UTF8);
                        if (KeyText.ContainsPrivateKey(text))
                            found.Add(file.Substring(root.Length).Replace('\\', '/'));
                    }
                    catch (Exception)
                    {
                        // an unreadable file cannot be checked: it is not reported as a leak
                    }
                }
            }
            return found;
        }
    }

    /// <summary>
    /// Runs before every build: a private server key or a database password inside the game's assets would be handed to every player, so the build STOPS.
    /// (A development build may carry a connection-string password: it is a throwaway database on the developer's machine; it is only warned about.)
    /// </summary>
    public sealed class SecurityBuildGuard : IPreprocessBuildWithReport
    {
        public int callbackOrder => -1000;

        public void OnPreprocessBuild(BuildReport report)
        {
            var errors = new List<string>();
            bool development = (report.summary.options & BuildOptions.Development) != 0;
            foreach (string guid in AssetDatabase.FindAssets("t:SecuritySettings"))
            {
                var asset = AssetDatabase.LoadAssetAtPath<SecuritySettings>(AssetDatabase.GUIDToAssetPath(guid));
                if (asset != null && KeyText.ContainsPrivateKey(JsonUtility.ToJson(asset)))
                    errors.Add("The Security Settings '" + AssetDatabase.GUIDToAssetPath(guid) + "' contain a PRIVATE server key (smprv1:...). Remove it and treat that key as stolen: generate a new identity.");
            }
            foreach (string guid in AssetDatabase.FindAssets("t:PersistenceSettings"))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var asset = AssetDatabase.LoadAssetAtPath<PersistenceSettings>(path);
                if (asset == null || !SecurityMenu.HasPassword(asset.connectionString))
                    continue;
                string message = "The Persistence Settings '" + path + "' hold a database connection string with a PASSWORD: it would be built into the game. Use the SM_DB_CONNECTION environment variable instead.";
                if (development)
                    Debug.LogWarning("[Security] " + message + " (allowed in a development build.)");
                else
                    errors.Add(message);
            }
            foreach (string leak in SecurityMenu.FindPrivateKeysInAssets())
                errors.Add("A private key is stored in " + leak + ", which is built into the game.");
            SecuritySettings security = SecuritySettings.Active;
            if (security.maxClientMessageKiB < SecuritySettings.MinClientMessageKiB || security.maxClientMessageKiB > SecuritySettings.MaxClientMessageKiB)
                errors.Add("Security Settings > Max Client Message is " + security.maxClientMessageKiB + " KiB: it must be " + SecuritySettings.MinClientMessageKiB + "-" + SecuritySettings.MaxClientMessageKiB + " KiB (below it honest split payloads are refused, above it one stranger's message can cost the server too much).");
            if (security.enforceRpcGuardAtBuild)
            {
                List<RpcScanFinding> unguarded = RpcSourceScanner.ScanFolder(Application.dataPath);
                int shown = 0;
                foreach (RpcScanFinding f in unguarded)
                {
                    if (shown++ >= 10)
                    {
                        errors.Add("... and " + (unguarded.Count - 10) + " more server calls without the shared gate (Network > Security > Check Server Calls).");
                        break;
                    }
                    errors.Add("Server call without the shared gate: " + f.File.Replace('\\', '/').Replace(Application.dataPath.Replace('\\', '/'), "Assets") + ":" + f.Line + " " + f.Message);
                }
            }
            if (errors.Count > 0)
                throw new BuildFailedException("Security check failed:\n- " + string.Join("\n- ", errors));
        }
    }
}
#endif
