#if UNITY_EDITOR
using System.IO;
using System.Linq;
using System.Text;
using GameNet.Persistence;
using GameNet.Security;
using UnityEditor;
using UnityEngine;

namespace GameNet.EditorTools
{
    /// <summary>
    /// Tools ▸ SimpleMovements ▸ Network ▸ Build: the builds for REAL players. The local test builds of the Build menu are development builds that the Run menu starts with -allowinsecuredev; these are release builds, held to
    /// the production rules, and they check the settings first (a client that could not log in, or a server that would refuse to start, is found here and not by your players). The result goes to Builds/Live/.
    /// </summary>
    public static class LiveBuildMenu
    {
        private const string Root = SMMenu.Root + "Network/Build/";

        [MenuItem(Root + "Live Dedicated Server (release)...", false, SMMenu.Network + 43)]
        public static void BuildServer()
        {
            PersistenceSettings p = OperatorDatabase.Settings;
            SecuritySettings sec = LoadSecurity();
            PreflightReport report = LivePreflight.ForServer(
                p != null, p != null && p.useDatabase, p != null && p.devLoginForAllConnections,
                sec != null && sec.transportIsEncrypted,
                sec == null || sec.rpcGuardMode == RpcGuardMode.Enforce,
                sec == null || sec.outputBudgetMode == RpcGuardMode.Enforce,
                p != null && p.backend == PersistenceBackend.LocalFile);
            if (!Confirm(report, "Live server"))
                return;
            // DisplayDialogComplex returns 0 for the first button, 1 for the second (also what Escape and the close box give) and 2 for the third: the middle one is Cancel
            int choice = EditorUtility.DisplayDialogComplex("Live server", "Which platform will the server run on?\n\n(The Dedicated Server module for it must be installed: Unity Hub ▸ Installs ▸ Add modules.)", "Linux", "Cancel", "Windows");
            if (choice == 1)
                return;
            BuildTarget target = choice == 0 ? BuildTarget.StandaloneLinux64 : BuildTarget.StandaloneWindows64;
            string exe = Build(true, target);
            if (exe == null)
                return;
            EditorUtility.DisplayDialog("Live server",
                "Built: " + exe + "\n\n" +
                "On the server machine:\n" +
                "• set SM_SERVER_KEY_FILE, SM_PASSWORD_PEPPER_FILE (and SM_DB_CONNECTION for PostgreSQL) to files that only the server's account can read;\n" +
                "• open UDP port 7770;\n" +
                "• start it with  -batchmode -nographics -server -port 7770  (run it as a service that restarts it).\n\n" +
                "If it exits at once with code 2, its log says what is missing ([Security] REFUSED TO START).", "OK");
            EditorUtility.RevealInFinder(exe);
        }

        [MenuItem(Root + "Live Client (release)...", false, SMMenu.Network + 44)]
        public static void BuildClient()
        {
            SecuritySettings sec = LoadSecurity();
            PreflightReport report = LivePreflight.ForClient(sec != null, sec != null ? sec.pinnedServerKeys.Count : 0, sec != null && sec.allowTrustOnFirstUse, sec != null && sec.redirectAllowPrivateAddresses);
            if (!Confirm(report, "Live client"))
                return;
            string exe = Build(false, DesktopTarget());
            if (exe == null)
                return;
            EditorUtility.DisplayDialog("Live client",
                "Built: " + exe + "\n\nThe client has your server's public key built in and trusts nothing else. Set the Bootstrap scene's Net Bootstrap ▸ Default Address to your server's name before you build, " +
                "so players only press Join. Raise the version in Player Settings for every update: the client and the server must be built from the same version.", "OK");
            EditorUtility.RevealInFinder(exe);
        }

        private static SecuritySettings LoadSecurity() => AssetDatabase.LoadAssetAtPath<SecuritySettings>(SMAssetsEditor.Folder(SMAssets.Settings) + "/" + SecuritySettings.AssetName + ".asset");

        /// <summary>Shows what the checks found. False when the build must not go on.</summary>
        private static bool Confirm(PreflightReport report, string title)
        {
            if (!report.CanBuild)
            {
                EditorUtility.DisplayDialog(title + ": not ready", "Fix these first:\n\n" + Bullets(report.Blockers) + (report.Warnings.Count > 0 ? "\nAlso:\n\n" + Bullets(report.Warnings) : ""), "OK");
                return false;
            }
            if (report.Warnings.Count > 0)
                return EditorUtility.DisplayDialog(title, "The build can go on, but:\n\n" + Bullets(report.Warnings), "Build anyway", "Cancel");
            return true;
        }

        private static string Bullets(System.Collections.Generic.List<string> lines)
        {
            var sb = new StringBuilder();
            foreach (string l in lines)
                sb.Append("• ").Append(l).Append("\n\n");
            return sb.ToString();
        }

        private static string Build(bool server, BuildTarget target)
        {
            string[] scenes = EditorBuildSettings.scenes.Where(s => s.enabled && File.Exists(s.path)).Select(s => s.path).ToArray();
            if (scenes.Length == 0)
            {
                EditorUtility.DisplayDialog("Live build", "No scenes in File ▸ Build Settings. Create the Bootstrap scene first.", "OK");
                return null;
            }
            string folder = Path.Combine("Builds", "Live", (server ? "Server-" : "Client-") + target);
            string exe = Path.Combine(folder, ExecutableName(server, target));
            Directory.CreateDirectory(folder);
            var options = new BuildPlayerOptions
            {
                scenes = scenes,
                target = target,
                locationPathName = exe,
                options = BuildOptions.None, // a release build: no development flag, so no insecure convenience can be switched on in it
            };
            if (server)
                options.subtarget = (int)StandaloneBuildSubtarget.Server;
            UnityEditor.Build.Reporting.BuildReport report = BuildPipeline.BuildPlayer(options);
            bool ok = report.summary.result == UnityEditor.Build.Reporting.BuildResult.Succeeded;
            if (!ok)
            {
                EditorUtility.DisplayDialog("Live build", $"The {(server ? "server" : "client")} build failed ({report.summary.result}). Read the Console." +
                                                          (server ? "\n\nA server build needs the Dedicated Server module for the platform (Unity Hub ▸ Installs ▸ Add modules)." : ""), "OK");
                return null;
            }
            Debug.Log($"[Net] Built the live {(server ? "server" : "client")}: {Path.GetFullPath(exe)}");
            return Path.GetFullPath(exe);
        }

        private static string ExecutableName(bool server, BuildTarget target)
        {
            string name = server ? "Server" : "Client";
            switch (target)
            {
                case BuildTarget.StandaloneOSX: return name + ".app";
                case BuildTarget.StandaloneLinux64: return name + ".x86_64";
                default: return name + ".exe";
            }
        }

        private static BuildTarget DesktopTarget()
        {
            BuildTarget active = EditorUserBuildSettings.activeBuildTarget;
            switch (active)
            {
                case BuildTarget.StandaloneWindows:
                case BuildTarget.StandaloneWindows64:
                case BuildTarget.StandaloneLinux64:
                case BuildTarget.StandaloneOSX:
                    return active;
            }
            switch (Application.platform)
            {
                case RuntimePlatform.OSXEditor: return BuildTarget.StandaloneOSX;
                case RuntimePlatform.LinuxEditor: return BuildTarget.StandaloneLinux64;
                default: return BuildTarget.StandaloneWindows64;
            }
        }
    }
}
#endif
