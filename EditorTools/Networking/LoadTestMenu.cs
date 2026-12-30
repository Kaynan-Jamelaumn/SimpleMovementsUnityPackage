#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using GameNet.Capacity;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace GameNet.EditorTools
{
    /// <summary>
    /// Network ▸ Load Test: the Editor side of the user-run capacity kit (Networking/Runtime/LoadTest). This file is ALWAYS compiled so that the menu is visible before the kit is: "Enable Load-Test Define" adds the scripting define SM_LOADTEST
    /// to the active build target (after a confirmation), which compiles the kit; "Disable" takes it out again. Nothing here changes any game behaviour by itself.
    /// <para>The menu can run a local test in play mode (a dedicated server in the Editor, with the arguments passed through SessionState for ONE launch), open the last report, print the capacity doctor and apply a report to <c>capacity.json</c>.
    /// APPLYING is the only thing that can raise a limit, and only a person can do it: the dialog states the margin, the bound kind and that the operator accepts the responsibility. Everything here is Editor code that nobody has run: see the README of the kit for what to check.</para>
    /// </summary>
    [InitializeOnLoad]
    public static class LoadTestMenu
    {
        static LoadTestMenu()
        {
            // when play mode ends (or never started) the one-launch arguments must not survive to the next play session
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        private static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredEditMode)
                SessionState.EraseString(ArgsKey);
        }

        private const string Define = "SM_LOADTEST";

        // these two must equal LoadTestRunner.EditorArgsKey and LoadTestRunner.LastReportKey (that class only exists with the define set)
        private const string ArgsKey = "SM.LoadTest.Args";
        private const string LastReportKey = "SM.LoadTest.LastReport";
        private const string StampPrefix = "#stamp "; // first line of the stored arguments: UTC ticks of the launch request (the kit's runner reads it)

        /// <summary>Where the capacity file lives: the project folder. THE GAME DOES NOT READ IT YET (the startup glue is still to be written); a server build needs it next to its executable.</summary>
        public static string CapacityFilePath => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "capacity.json"));

        /// <summary>The build id the kit puts into a report (the same rule as LoadTestBuildId, which only exists with the define set; with the cluster code compiled it is that code's own id).</summary>
        private static string ExpectedBuildId()
        {
#if SM_CLUSTER
            return GameNet.Cluster.BuildId.Current;
#else
            string env = null;
            try
            {
                env = Environment.GetEnvironmentVariable("SM_BUILD_ID");
            }
            catch (Exception)
            {
            }
            string s = SanitizeId(env);
            if (s.Length > 0)
                return s;
            s = SanitizeId(Application.version);
            return s.Length > 0 ? ("v" + s).Substring(0, Math.Min(64, s.Length + 1)) : "unversioned";
#endif
        }

        private static bool BuildIdUsable(string id) =>
            !string.IsNullOrWhiteSpace(id) && id != LoadReportValidator.UnversionedBuildId && id != "v0.1.0" && id != "v0.1" && id != "v1.0" && id != "v1.0.0"; // the same rule as the kit's build-id check (that class only exists with the define)

        private static string SanitizeId(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return "";
            var sb = new StringBuilder();
            foreach (char c in raw.Trim())
            {
                if (sb.Length >= 64)
                    break;
                bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '.' || c == '_' || c == '+' || c == ':' || c == '-';
                sb.Append(ok ? c : '_');
            }
            return sb.ToString();
        }

        // ------------------------------------------------------------------ the define

        // A Dedicated Server build subtarget (Standalone platform, "Server" subtarget) keeps its OWN define list under NamedBuildTarget.Server: the standalone list is not the one such a build reads.
        private static NamedBuildTarget ActiveTarget()
        {
            BuildTargetGroup group = BuildPipeline.GetBuildTargetGroup(EditorUserBuildSettings.activeBuildTarget);
            if (group == BuildTargetGroup.Standalone && EditorUserBuildSettings.standaloneBuildSubtarget == StandaloneBuildSubtarget.Server)
                return NamedBuildTarget.Server;
            return NamedBuildTarget.FromBuildTargetGroup(group);
        }

        private static string ActiveTargetName() =>
            BuildPipeline.GetBuildTargetGroup(EditorUserBuildSettings.activeBuildTarget) == BuildTargetGroup.Standalone && EditorUserBuildSettings.standaloneBuildSubtarget == StandaloneBuildSubtarget.Server
                ? "Dedicated Server (" + EditorUserBuildSettings.activeBuildTarget + ")"
                : EditorUserBuildSettings.activeBuildTarget.ToString();

        private static List<string> ReadDefines(NamedBuildTarget target)
        {
            string text = PlayerSettings.GetScriptingDefineSymbols(target) ?? "";
            var list = new List<string>();
            foreach (string d in text.Split(';'))
            {
                string t = d.Trim();
                if (t.Length > 0 && !list.Contains(t))
                    list.Add(t);
            }
            return list;
        }

        public static bool DefineEnabled => ReadDefines(ActiveTarget()).Contains(Define);

        [MenuItem(SMMenu.LoadTest + "Enable Load-Test Define", false, SMMenu.Order.LoadTest)]
        public static void EnableDefine()
        {
            NamedBuildTarget target = ActiveTarget();
            if (ReadDefines(target).Contains(Define))
                return;
            if (!EditorUtility.DisplayDialog("Enable Load-Test Define",
                    "This adds the scripting define " + Define + " to the player settings of the active build target (" + ActiveTargetName() + ").\n\n" +
                    "It compiles the capacity kit (server-side test players and a command-line load test) into every build and every play session for that target until you disable it. The kit does nothing unless a process is started with -loadtest, " +
                    "but a build made with the define is a TEST build: do not ship it.\n\nUnity will recompile the scripts now. A Dedicated Server target and Build Profiles keep their own define lists: repeat this for them, or add " + Define + " there by hand.",
                    "Enable", "Cancel"))
                return;
            List<string> defines = ReadDefines(target);
            defines.Add(Define);
            PlayerSettings.SetScriptingDefineSymbols(target, string.Join(";", defines.ToArray()));
        }

        [MenuItem(SMMenu.LoadTest + "Enable Load-Test Define", true)]
        private static bool EnableDefineValidate() => !DefineEnabled;

        [MenuItem(SMMenu.LoadTest + "Disable Load-Test Define", false, SMMenu.Order.LoadTest + 1)]
        public static void DisableDefine()
        {
            NamedBuildTarget target = ActiveTarget();
            List<string> defines = ReadDefines(target);
            if (!defines.Remove(Define))
                return;
            if (!EditorUtility.DisplayDialog("Disable Load-Test Define",
                    "This removes " + Define + " from the player settings of the active build target (" + ActiveTargetName() + "). The capacity kit is then no longer compiled and the game is exactly as it was without it. Unity will recompile the scripts.",
                    "Disable", "Cancel"))
                return;
            PlayerSettings.SetScriptingDefineSymbols(target, string.Join(";", defines.ToArray()));
        }

        [MenuItem(SMMenu.LoadTest + "Disable Load-Test Define", true)]
        private static bool DisableDefineValidate() => DefineEnabled;

        // ------------------------------------------------------------------ a local run

        [MenuItem(SMMenu.LoadTest + "Run 3-Run Local Test/Mixed", false, SMMenu.Order.LoadTest + 20)]
        private static void RunMixed() => RunLocal("mixed");

        [MenuItem(SMMenu.LoadTest + "Run 3-Run Local Test/Movement", false, SMMenu.Order.LoadTest + 21)]
        private static void RunMovement() => RunLocal("movement");

        [MenuItem(SMMenu.LoadTest + "Run 3-Run Local Test/Combat", false, SMMenu.Order.LoadTest + 22)]
        private static void RunCombat() => RunLocal("combat");

        [MenuItem(SMMenu.LoadTest + "Run 3-Run Local Test/Dungeon", false, SMMenu.Order.LoadTest + 23)]
        private static void RunDungeon() => RunLocal("dungeon");

        private static string LocalMachineClass()
        {
            string label = "editor-" + SystemInfo.processorCount.ToString(CultureInfo.InvariantCulture) + "core-" + (SystemInfo.systemMemorySize / 1024).ToString(CultureInfo.InvariantCulture) + "gb";
            var sb = new StringBuilder();
            foreach (char c in label)
                sb.Append(char.IsLetterOrDigit(c) && c < 128 || c == '-' ? c : '-');
            return sb.ToString();
        }

        private static void RunLocal(string profile)
        {
            if (!DefineEnabled)
            {
                EditorUtility.DisplayDialog("Load test", "The capacity kit is not compiled: use 'Enable Load-Test Define' first.", "OK");
                return;
            }
#if !FISHNET
            EditorUtility.DisplayDialog("Load test", "The kit drives Fish-Net server players: this project does not define FISHNET.", "OK");
            return;
#else
            if (EditorApplication.isPlaying)
            {
                EditorUtility.DisplayDialog("Load test", "Stop play mode first.", "OK");
                return;
            }
            SceneAsset boot = AssetDatabase.LoadAssetAtPath<SceneAsset>(NetworkSetupMenu.BootstrapPath);
            if (boot == null)
            {
                EditorUtility.DisplayDialog("Load test", "No Bootstrap scene at " + NetworkSetupMenu.BootstrapPath + ". Use the Network menu's 'Create Bootstrap Scene' first.", "OK");
                return;
            }
            string machineClass = LocalMachineClass();
            string folder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "LoadTestReports"));
            string report = Path.Combine(folder, "loadtest-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".json");
            int bots = (int)CapacityPlaceholders.MaxPlayersPerNode;
            if (!EditorUtility.DisplayDialog("Run local load test (" + profile + ")",
                    "Enters play mode as a DEDICATED SERVER in this Editor and runs the capacity kit with " + bots + " bots (the Stage 1 placeholder number, not a measurement): a stepped ramp over " + Math.Max(1, (bots + 3) / 4) + ", " + Math.Max(1, (bots + 1) / 2) + ", " + bots + " and " + bots * 2 +
                    " bots, 10 s ramp and 60 s steady state per run, 3 headline runs, about " + (6 * 80 / 60) + " to " + (7 * 80 / 60) + " minutes. Play mode stops by itself.\n\n" +
                    "Machine class label: " + machineClass + ". A run in the Editor is an EDITOR measurement (slower than a build, other windows compete for the CPU): use it to check the kit, then run a release server build on the real machine for numbers that mean anything.\n\n" +
                    "Report: " + report + "\nNothing here changes any limit.",
                    "Start", "Cancel"))
                return;
            var args = new List<string>
            {
                "-loadtest", profile, "-bots", bots.ToString(CultureInfo.InvariantCulture), "-ramp", "10", "-duration", "60", "-runs", "3", "-out", report, "-machineclass", machineClass,
            };
            args.Insert(0, StampPrefix + DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture)); // the runner ignores arguments older than a minute: a launch that never happened cannot start a test later
            SessionState.SetString(ArgsKey, string.Join("\n", args.ToArray()));
            SessionState.SetString(NetworkSetupMenu.EditorModeKey, NetMode.Server.ToString());
            EditorSceneManager.playModeStartScene = boot;
            EditorApplication.isPlaying = true;
            EditorApplication.delayCall += EraseIfPlayModeWasRefused;
#endif
        }

        // Unity can refuse to enter play mode (compile errors, a modal dialog): then nothing consumes the arguments, and they must not wait for the next, unrelated play session
        private static void EraseIfPlayModeWasRefused()
        {
            if (!EditorApplication.isPlayingOrWillChangePlaymode)
                SessionState.EraseString(ArgsKey);
        }

        // ------------------------------------------------------------------ reports

        private static string LastReport => EditorPrefs.GetString(LastReportKey, "");

        [MenuItem(SMMenu.LoadTest + "Open Last Report", false, SMMenu.Order.LoadTest + 41)]
        public static void OpenLastReport()
        {
            string path = LastReport;
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                EditorUtility.DisplayDialog("Load test", "No report was written by a local run yet. A headless run writes where -out says.", "OK");
                return;
            }
            string summary = "";
            try
            {
                string txt = path + ".summary.txt";
                if (File.Exists(txt))
                    summary = File.ReadAllText(txt);
            }
            catch (Exception)
            {
            }
            if (summary.Length > 1800)
                summary = summary.Substring(0, 1800) + "\n... (the rest is in " + path + ".summary.txt)";
            EditorUtility.DisplayDialog("Last load report", path + "\n\n" + summary, "OK");
            EditorUtility.RevealInFinder(path);
        }

        // ------------------------------------------------------------------ the target class: set by the OPERATOR, never read off a report

        private const string TargetClassKey = "SM.LoadTest.TargetClass";
        private const string TargetKindKey = "SM.LoadTest.TargetKind";

        // EditorPrefs are per machine: the key carries a stable hash of the project folder so that two projects do not share a target
        private static string ProjectKey(string key)
        {
            uint h = 2166136261;
            foreach (char c in Application.dataPath ?? "")
                h = unchecked((h ^ c) * 16777619);
            return key + "." + h.ToString("x8", CultureInfo.InvariantCulture);
        }

        /// <summary>The machine class the operator says the game server runs on ("" = not set: no report can apply).</summary>
        public static string TargetClass => EditorPrefs.GetString(ProjectKey(TargetClassKey), "");

        /// <summary>True when that class is a DEDICATED machine (a report measured in a container or VM never validates it). The default is dedicated.</summary>
        public static bool TargetIsDedicated => EditorPrefs.GetString(ProjectKey(TargetKindKey), "dedicated") != "shared";

        internal static void SetTarget(string label, bool dedicated)
        {
            EditorPrefs.SetString(ProjectKey(TargetClassKey), label ?? "");
            EditorPrefs.SetString(ProjectKey(TargetKindKey), dedicated ? "dedicated" : "shared");
        }

        private static MachineClassSpec TargetSpec() => new MachineClassSpec(TargetClass, TargetIsDedicated);

        [MenuItem(SMMenu.LoadTest + "Set Target Machine Class...", false, SMMenu.Order.LoadTest + 40)]
        public static void OpenTargetWindow() => EditorWindow.GetWindow<LoadTestTargetWindow>(true, "Load test target", true).Show();

        // the machine that applies a report now runs the fixed calibration loop: a report from a machine that was clearly faster does not describe this one (0 when it cannot run)
        private static double CurrentCalibrationMs()
        {
            try
            {
                return CalibrationBenchmark.Run();
            }
            catch (Exception)
            {
                return 0;
            }
        }

        private static string Clean(string s, int max = 200) => CapacityText.Clean(s, max);

        [MenuItem(SMMenu.LoadTest + "Print Capacity Doctor", false, SMMenu.Order.LoadTest + 42)]
        public static void PrintDoctor()
        {
            // the target class is what the OPERATOR set (a report cannot name its own target)
            string targetClass = TargetClass;
            var ctx = new CapacityFileContext(ExpectedBuildId(), TargetSpec(), new ValidationOptions { CurrentCalibrationMs = CurrentCalibrationMs() });
            CapacityFileLoadResult file = CapacityFile.ReadFile(CapacityFilePath, ctx);
            // "configured" is the Stage 1 placeholder here: the game does not read the capacity file yet, so nothing else is configured
            var configured = new List<ConfiguredCapacity>
            {
                new ConfiguredCapacity(CapacityUnit.Players, CapacityScope.Node, CapacityPlaceholders.MaxPlayersPerNode),
                new ConfiguredCapacity(CapacityUnit.Runs, CapacityScope.Node, CapacityPlaceholders.ConcurrentRunsPerHost),
                new ConfiguredCapacity(CapacityUnit.Queue, CapacityScope.Node, CapacityPlaceholders.QueueLength),
            };
            CapacityEvaluation evaluation = CapacityGovernor.Evaluate(targetClass, configured, file.File.Limits, CapacityGovernor.DefaultMarginFraction);
            string text = CapacityDoctor.Print(evaluation, file);
            Debug.Log("[LoadTest] " + text);
            EditorUtility.DisplayDialog("Capacity doctor", text.Length > 1800 ? text.Substring(0, 1800) + "\n... (the full text is in the Console)" : text, "OK");
        }

        [MenuItem(SMMenu.LoadTest + "Apply Report To Capacity File", false, SMMenu.Order.LoadTest + 43)]
        public static void ApplyReport()
        {
            string path = LastReport;
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
                path = EditorUtility.OpenFilePanel("Load report to apply", Path.GetFullPath(Path.Combine(Application.dataPath, "..")), "json");
            if (string.IsNullOrEmpty(path))
                return;
            LoadReportReadResult read = LoadReportJson.ReadFile(path);
            if (!read.Ok || read.Report == null)
            {
                EditorUtility.DisplayDialog("Apply report", "The report could not be read:\n" + Join(read.Errors, 8), "OK");
                return;
            }
            LoadReport report = read.Report;
            if (string.IsNullOrEmpty(TargetClass))
            {
                EditorUtility.DisplayDialog("Apply report", "No target machine class is set. A report cannot name its own target: use 'Set Target Machine Class...' to say which machine class (and whether it is a dedicated machine) your game server runs on, then apply again.", "OK");
                return;
            }
            MachineClassSpec spec = TargetSpec();
            double calibrationNow = CurrentCalibrationMs();
            var options = new ValidationOptions { CurrentCalibrationMs = calibrationNow };
            var ctx = new CapacityFileContext(ExpectedBuildId(), spec, options);
            IReadOnlyList<string> reasons = LoadReportValidator.Validate(report, ExpectedBuildId(), spec, options);
            if (reasons.Count > 0)
            {
                EditorUtility.DisplayDialog("Apply report", "The report is REFUSED by the validator and cannot change any limit:\n" + Join(reasons, 10), "OK");
                return;
            }
            if (!BuildIdUsable(ExpectedBuildId()))
            {
                EditorUtility.DisplayDialog("Apply report", "The build id is '" + ExpectedBuildId() + "', which names no build: every code state would have the same id. Set the environment variable SM_BUILD_ID (for example to the git commit) and measure again.", "OK");
                return;
            }
            CapacityFileLoadResult existing = CapacityFile.ReadFile(CapacityFilePath, ctx);
            if (existing.State == CapacityFileState.Refused)
            {
                if (!EditorUtility.DisplayDialog("Apply report", "The existing capacity file was refused as a whole:\n" + Join(existing.Errors, 6) + "\n\nContinue with an empty file? The old file is kept as capacity.json.bak.", "Continue", "Cancel"))
                    return;
            }
            CapacityFile baseFile = existing.State == CapacityFileState.Loaded ? existing.File : CapacityFile.Empty;
            string appliedAt = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
            CapacityApplyResult result = baseFile.Apply(report, ctx, appliedAt, "applied from the Editor menu");
            if (!result.Ok)
            {
                EditorUtility.DisplayDialog("Apply report", "Nothing was applied:\n" + Join(result.Reasons, 8), "OK");
                return;
            }
            var claims = new StringBuilder();
            foreach (LoadClaim c in report.Claims)
            {
                double effective = Math.Floor(c.Value * (1.0 - CapacityGovernor.DefaultMarginFraction) + 1e-9);
                claims.Append("  ").Append(CapacityWords.Text(c.Unit)).Append(" per ").Append(CapacityWords.Text(c.Scope)).Append(", profile ").Append(Clean(c.Profile, 40)).Append(": ").Append(c.Value.ToString("0.##", CultureInfo.InvariantCulture)).Append(c.Bound == BoundKind.Known
                    ? " (KNOWN: an objective broke above it and held again at it). "
                    : " (LOWER BOUND: it holds at least this much, the knee was NOT found). ")
                    .Append("With the default margin of ").Append((CapacityGovernor.DefaultMarginFraction * 100).ToString("0.#", CultureInfo.InvariantCulture)).Append(" % the governor would allow at most ").Append(effective.ToString("0.##", CultureInfo.InvariantCulture)).Append(".\n");
            }
            bool botsOnly = report.Claims.Exists(c => CapacityProfiles.IsBots(c.Profile));
            var what = new StringBuilder();
            what.Append("Report ").Append(Clean(report.ReportId, 64)).Append(" (build '").Append(Clean(report.BuildId, 64)).Append("', tool ").Append(string.IsNullOrEmpty(report.Tool) ? "not stated" : Clean(report.Tool, 32)).Append(", Unity ").Append(Clean(report.Environment.UnityVersion, 32)).Append(' ').Append(Clean(report.Environment.ScriptingBackend, 16))
                .Append(report.Environment.DevelopmentBuild ? ", DEVELOPMENT build or Editor: slower than a release build" : ", release build").Append(")\n");
            what.Append("Target you set: machine class '").Append(Clean(spec.Label, 64)).Append("', ").Append(spec.RequiresDedicatedMachine ? "a dedicated machine" : "a shared machine or VM").Append(". The report was measured on class '").Append(Clean(report.Environment.MachineClass, 64)).Append("', container or VM: ")
                .Append(report.Environment.ContainerOrVm ? "yes" : "no").Append(string.IsNullOrEmpty(report.ContainerSource) ? "" : " (" + Clean(report.ContainerSource, 40) + ")").Append(".\n");
            what.Append("Judged by: ").Append(string.IsNullOrEmpty(report.ObjectivesSource) ? "objectives not recorded" : Clean(report.ObjectivesSource, 120)).Append("; tick rate ").Append(report.TickRate > 0 ? report.TickRate.ToString(CultureInfo.InvariantCulture) + " Hz" : "not recorded")
                .Append(report.TickRate > 0 ? ", frame cap " + report.TargetFrameRate.ToString(CultureInfo.InvariantCulture) + " fps, vSync " + report.VSyncCount.ToString(CultureInfo.InvariantCulture) : "").Append(". This machine ran the calibration loop in ").Append(calibrationNow.ToString("0.##", CultureInfo.InvariantCulture))
                .Append(" ms, the report's machine in ").Append(report.CalibrationMs.ToString("0.##", CultureInfo.InvariantCulture)).Append(" ms.\n");
            if (!EditorUtility.DisplayDialog("Apply report to the capacity file",
                    what + "\nIt would set:\n" + claims +
                    (botsOnly ? "\nTHE EVIDENCE IS " + CapacityProfiles.BotsNote.ToUpperInvariant() + ". " : "\n") +
                    "'Holds' means the frames still kept their cadence: the server was not yet saturated at this load. No headroom was measured; the margin is the governor's policy default.\n\n" +
                    "The governor only CLAMPS what is configured (for example NetBootstrap.maxPlayers): applying lifts its ceiling from the Stage 1 placeholders (16 players per node, 1 run per host) to the number above, so it changes what the server accepts only if you also configure a higher number. " +
                    "A report of ANOTHER load profile never replaces this one: the governor takes the smallest ceiling over all applied profiles.\n\n" +
                    "By pressing Apply you, the operator, accept responsibility that this machine class, this build and this kind of load stand for your real server. The file holds checksums, not signatures: it catches typos, not an operator.\n\nFile: " + CapacityFilePath,
                    "Apply (I accept responsibility)", "Cancel"))
                return;
            try
            {
                string target = CapacityFilePath;
                if (File.Exists(target) && existing.State == CapacityFileState.Refused)
                    File.Copy(target, target + ".bak", true);
                if (!SafeFileWriter.TryWrite(target, result.File.ToJson(), out string full, out string why))
                {
                    EditorUtility.DisplayDialog("Apply report", "The capacity file could not be written: " + Clean(why), "OK");
                    return;
                }
                string warn = result.Warnings != null && result.Warnings.Count > 0 ? "\n\n" + Join(result.Warnings, 4) : "";
                EditorUtility.DisplayDialog("Apply report", "Written: " + full + "\nThe game does not read this file yet: copy it next to a server build once the startup glue reads it." + warn, "OK");
            }
            catch (Exception e)
            {
                EditorUtility.DisplayDialog("Apply report", "The capacity file could not be written: " + e.GetType().Name + ": " + Clean(e.Message), "OK");
            }
        }

        private static string Join(IReadOnlyList<string> lines, int max)
        {
            if (lines == null || lines.Count == 0)
                return "(no details)";
            var sb = new StringBuilder();
            for (int i = 0; i < lines.Count && i < max; i++)
                sb.Append("- ").Append(Clean(lines[i])).Append('\n');
            if (lines.Count > max)
                sb.Append("... and ").Append(lines.Count - max).Append(" more");
            return sb.ToString();
        }
    }

    /// <summary>The operator's statement of the machine class the game server runs on and whether it is a dedicated machine. A load report cannot say this about itself: the validator judges every report against what is typed here.</summary>
    internal sealed class LoadTestTargetWindow : EditorWindow
    {
        private string label = "";
        private bool dedicated = true;

        private void OnEnable()
        {
            label = LoadTestMenu.TargetClass;
            dedicated = LoadTestMenu.TargetIsDedicated;
        }

        private void OnGUI()
        {
            GUILayout.Label("The machine class your game server runs on (the same label you pass as -machineclass).");
            label = EditorGUILayout.TextField("Machine class", label);
            dedicated = EditorGUILayout.Toggle("A dedicated machine (not a container or VM)", dedicated);
            EditorGUILayout.HelpBox("A load report measured in a container or VM never validates a dedicated machine class. A report cannot choose its own target.", MessageType.Info);
            if (GUILayout.Button("Save"))
                LoadTestMenu.SetTarget((label ?? "").Trim(), dedicated);
        }
    }
}
#endif
