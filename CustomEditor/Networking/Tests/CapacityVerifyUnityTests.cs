#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using NUnit.Framework;
#if SM_LOADTEST
using GameNet.Capacity;
using GameNet.LoadTest;
using GameNet.Telemetry;
#endif

namespace GameNet.Tests
{
    /// <summary>
    /// ADVERSARIAL VERIFICATION of the Unity side of the capacity kit (Networking/Runtime/LoadTest, CustomEditor/Networking/LoadTestMenu.cs): does it stay INERT without SM_LOADTEST, and can its report claim more than was measured.
    /// The first class reads the SOURCE FILES (the stub type check cannot see an editor-only API that leaks into runtime code, because the stubs declare UnityEditor everywhere). The second class drives the kit's pure chain with FABRICATED runs; no number in this file
    /// is a measurement of anything. A test that FAILS here is a defect report: the message says what the kit lets through.
    /// </summary>
    public class CapacityVerifyUnityInertTests
    {
        private static string Root([CallerFilePath] string here = "")
        {
            string p = here;
            if (!Path.IsPathRooted(p))
                p = Path.Combine(Directory.GetCurrentDirectory(), p);
            // .../CustomEditor/Networking/Tests/<this file>
            string dir = Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(p))));
            if (dir == null || !Directory.Exists(Path.Combine(dir, "Networking", "Runtime", "LoadTest")))
                Assert.Ignore("the source tree is not next to this test (" + p + ")");
            return dir;
        }

        private sealed class Cond
        {
            public string Text;
            public bool InElse;
        }

        /// <summary>Reads a file with a tiny preprocessor model: returns (line number, line, the stack of open #if branches) for every non-comment content line.</summary>
        private static IEnumerable<(int No, string Line, List<Cond> Stack)> Scan(string path)
        {
            string[] lines = File.ReadAllLines(path);
            var stack = new List<Cond>();
            for (int i = 0; i < lines.Length; i++)
            {
                string t = lines[i].Trim();
                if (t.StartsWith("#if ", StringComparison.Ordinal))
                {
                    stack.Add(new Cond { Text = t.Substring(4), InElse = false });
                    continue;
                }
                if (t.StartsWith("#elif ", StringComparison.Ordinal))
                {
                    stack[stack.Count - 1].Text = t.Substring(6);
                    stack[stack.Count - 1].InElse = true;
                    continue;
                }
                if (t == "#else")
                {
                    stack[stack.Count - 1].InElse = true;
                    continue;
                }
                if (t == "#endif")
                {
                    stack.RemoveAt(stack.Count - 1);
                    continue;
                }
                if (t.Length == 0 || t.StartsWith("//", StringComparison.Ordinal))
                    continue;
                yield return (i + 1, lines[i], stack.Select(c => new Cond { Text = c.Text, InElse = c.InElse }).ToList());
            }
        }

        private static bool Under(List<Cond> stack, string symbol) => stack.Any(c => !c.InElse && c.Text.Contains(symbol) && !c.Text.Contains("!" + symbol));

        private static IEnumerable<string> KitFiles(string root) => Directory.GetFiles(Path.Combine(root, "Networking", "Runtime", "LoadTest"), "*.cs", SearchOption.AllDirectories);

        [Test]
        public void Verify_Inert_NegativeControl_TheScannerFlagsALeakAndAcceptsAGuardedUse()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "verify-inert-" + Guid.NewGuid().ToString("N") + ".cs");
            try
            {
                File.WriteAllText(tmp, string.Join("\n", new[]
                {
                    "#if SM_LOADTEST",
                    "class A {",
                    "#if UNITY_EDITOR",
                    "  void Ok() { UnityEditor.EditorApplication.isPlaying = false; }",
                    "#else",
                    "  void Leak1() { UnityEditor.EditorApplication.isPlaying = false; }",
                    "#endif",
                    "  [RuntimeInitializeOnLoadMethod] static void Init() { }",
                    "}",
                    "#endif",
                    "class B { void Leak2() { UnityEditor.SessionState.EraseString(\"x\"); } }",
                }));
                var flagged = new List<string>();
                foreach (var (no, line, stack) in Scan(tmp))
                    if (Regex.IsMatch(line, @"\bUnityEditor\b") && !Under(stack, "UNITY_EDITOR"))
                        flagged.Add(line.Trim().Substring(0, 12));
                Assert.AreEqual(2, flagged.Count, "the scanner must flag the #else branch and the unguarded class, and accept the guarded use: " + string.Join(" | ", flagged));
            }
            finally
            {
                File.Delete(tmp);
            }
        }

        [Test]
        public void Verify_Inert_EveryRuntimeFileOfTheKitIsOneBigIfSmLoadtest()
        {
            string root = Root();
            var bad = new List<string>();
            foreach (string f in KitFiles(root))
            {
                string[] lines = File.ReadAllLines(f).Where(l => l.Trim().Length > 0).ToArray();
                if (lines.Length == 0 || !lines[0].StartsWith("#if SM_LOADTEST", StringComparison.Ordinal))
                    bad.Add(f + ": the first line is not '#if SM_LOADTEST...'");
                if (lines.Length == 0 || lines[lines.Length - 1].Trim() != "#endif")
                    bad.Add(f + ": the last line is not '#endif'");
                // the outer #if must stay open to the very end (an early #endif would leave code compiled into every build)
                int depth = 0;
                for (int i = 0; i < lines.Length - 1; i++)
                {
                    string t = lines[i].Trim();
                    if (t.StartsWith("#if ", StringComparison.Ordinal))
                        depth++;
                    else if (t == "#endif")
                        depth--;
                    if (depth < 1)
                        bad.Add(f + ": the outer #if is closed before the last line (line " + (i + 1) + " of the non-blank lines)");
                }
            }
            Assert.IsEmpty(bad, string.Join("\n", bad));
        }

        [Test]
        public void Verify_Inert_NoRuntimeInitializeMethodOrEditorApiOutsideItsDefine()
        {
            string root = Root();
            var bad = new List<string>();
            foreach (string f in KitFiles(root))
                foreach (var (no, line, stack) in Scan(f))
                {
                    if (line.Contains("RuntimeInitializeOnLoadMethod") && !Under(stack, "SM_LOADTEST"))
                        bad.Add(f + ":" + no + " RuntimeInitializeOnLoadMethod outside #if SM_LOADTEST");
                    if (Regex.IsMatch(line, @"\bUnityEditor\b") && !Under(stack, "UNITY_EDITOR"))
                        bad.Add(f + ":" + no + " UnityEditor referenced outside #if UNITY_EDITOR (breaks every player build)");
                    if (Regex.IsMatch(line, @"\bEditorApplication\b|\bEditorPrefs\b|\bSessionState\b|\bAssetDatabase\b|\bEditorUtility\b") && !Under(stack, "UNITY_EDITOR"))
                        bad.Add(f + ":" + no + " editor type used outside #if UNITY_EDITOR: " + line.Trim());
                }
            Assert.IsEmpty(bad, string.Join("\n", bad));
        }

        [Test]
        public void Verify_Inert_NothingOutsideTheKitFolderReferencesTheKitExceptUnderItsDefine()
        {
            string root = Root();
            var bad = new List<string>();
            var names = new Regex(@"GameNet\.LoadTest|\bLoadTestRunner\b|\bServerBotPlayers\b|\bLoadTestBot\b|\bPerfSampler\b|\bServerScriptedInput\b|\bRunRecorder\b|\bRampPlan\b|\bBotBrain\b");
            foreach (string f in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                string rel = f.Substring(root.Length).Replace('\\', '/');
                if (rel.Contains("/Networking/Runtime/LoadTest/") || rel.Contains("/CustomEditor/Networking/Tests/") || rel.Contains("~/") || rel.EndsWith("/LoadTestMenu.cs", StringComparison.Ordinal))
                    continue;
                foreach (var (no, line, stack) in Scan(f))
                    if (names.IsMatch(line) && !Under(stack, "SM_LOADTEST"))
                        bad.Add(rel + ":" + no + " references the kit outside #if SM_LOADTEST: " + line.Trim());
            }
            Assert.IsEmpty(bad, string.Join("\n", bad));
        }

        [Test]
        public void Verify_Inert_TheMenuIsTheOnlyAlwaysCompiledPartAndItNamesNoKitType()
        {
            string root = Root();
            string menu = Path.Combine(root, "CustomEditor", "Networking", "LoadTestMenu.cs");
            var bad = new List<string>();
            var kitTypes = new Regex(@"\bLoadTestRunner\b|\bServerBotPlayers\b|\bPerfSampler\b|\bRampPlan\b|\bRunRecorder\b|\bLoadTestOptions\b|\bLoadTestSlo\b|\bLoadTestBuildId\b|GameNet\.LoadTest");
            string[] lines = File.ReadAllLines(menu).Where(l => l.Trim().Length > 0).ToArray();
            Assert.IsTrue(lines[0].StartsWith("#if UNITY_EDITOR", StringComparison.Ordinal), "the menu must be editor-only");
            foreach (var (no, line, stack) in Scan(menu))
                if (kitTypes.IsMatch(line))
                    bad.Add("LoadTestMenu.cs:" + no + " names a kit type that only exists with SM_LOADTEST: " + line.Trim());
            Assert.IsEmpty(bad, string.Join("\n", bad));
        }

        [Test]
        public void Verify_Inert_TheEditorKeysOfTheMenuAndTheRunnerAreTheSameStrings()
        {
            string root = Root();
            string runner = File.ReadAllText(Path.Combine(root, "Networking", "Runtime", "LoadTest", "LoadTestRunner.cs"));
            string menu = File.ReadAllText(Path.Combine(root, "CustomEditor", "Networking", "LoadTestMenu.cs"));
            Match a = Regex.Match(runner, "EditorArgsKey\\s*=\\s*\"([^\"]+)\"");
            Match b = Regex.Match(menu, "ArgsKey\\s*=\\s*\"([^\"]+)\"");
            Match c = Regex.Match(runner, "LastReportKey\\s*=\\s*\"([^\"]+)\"");
            Match d = Regex.Match(menu, "LastReportKey\\s*=\\s*\"([^\"]+)\"");
            Assert.IsTrue(a.Success && b.Success && c.Success && d.Success);
            Assert.AreEqual(a.Groups[1].Value, b.Groups[1].Value, "the menu and the runner use different SessionState keys: the run would start without its arguments");
            Assert.AreEqual(c.Groups[1].Value, d.Groups[1].Value, "the menu and the runner use different EditorPrefs keys: 'Open last report' would never find the report");
        }

        [Test]
        public void Verify_Inert_TheKitUsesNoReflectionSoNoLinkXmlIsNeeded()
        {
            string root = Root();
            var bad = new List<string>();
            var refl = new Regex(@"System\.Reflection|\bActivator\.|\btypeof\(|\.GetMethod\(|\.GetField\(|\.GetProperty\(|\bAssembly\.");
            foreach (string f in KitFiles(root))
                foreach (var (no, line, stack) in Scan(f))
                    if (refl.IsMatch(line))
                        bad.Add(f + ":" + no + " " + line.Trim());
            Assert.IsEmpty(bad, "reflection in the kit means IL2CPP stripping can remove what it needs; add a link.xml or avoid it:\n" + string.Join("\n", bad));
        }
    }

#if SM_LOADTEST
    /// <summary>The kit's pure chain against fabricated runs: can a report be VALID while the thing it is about never happened?</summary>
    public class CapacityVerifyUnityChainTests
    {
        private const string Build = "build-verify";
        private const string Class = "verify-class-8core";

        private static SessionFacts Facts() => new SessionFacts
        {
            ReportId = "lt-verify-s1",
            BuildId = Build,
            GameVersion = "1.0",
            CalibrationMs = 120,
            LoadAverageAtStart = 0.2,
            LoadAverageSource = "measured",
            ContainerSource = "detected",
            UnityVersion = "6000.0.0f1",
            TickRate = 30,
            SloSource = "built-in",
            Environment = new EnvironmentDescriptor
            {
                Os = "Linux",
                CpuModel = "Test CPU",
                LogicalCores = 8,
                RamMb = 32768,
                UnityVersion = "6000.0.0f1",
                ScriptingBackend = "IL2CPP",
                MachineClass = Class,
                ContainerOrVm = false,
            },
        };

        private sealed class Played
        {
            public RampPlan Plan;
            public List<LoadRun> Runs = new List<LoadRun>();
            public List<double> Shares = new List<double>();
            public LoadReport Report;
            public IReadOnlyList<string> Reasons;
        }

        /// <summary>The kit's loop (RampPlan, RunRecorder, SLO evaluator, report builder, validator) with a server that keeps its tick perfectly and bots whose counters are given by <paramref name="counters"/>.</summary>
        private static Played Play(LoadProfile profile, Action<BotCounters, int> counters, int bots = 16, Action<RunRecorder, int> more = null)
        {
            var p = new Played { Plan = new RampPlan(bots, 3) };
            SloFile slo = LoadTestSlo.BuildDefault(1000.0 / 30);
            while (p.Plan.TryNext(out PlannedRun pr))
            {
                long now = 0;
                var rec = new RunRecorder(pr, profile, () => now);
                rec.BeginSteady(0);
                for (int i = 0; i < 60 * 30; i++)
                    rec.AddFrame(33.4);
                rec.AddGeneratorMs(180);
                now = 60000;
                rec.EndSteady(60);
                rec.Bots.BotsAtSteadyStart = pr.Load;
                rec.Bots.BotsAtSteadyEnd = pr.Load;
                counters?.Invoke(rec.Bots, pr.Load);
                more?.Invoke(rec, pr.Load);
                List<LoadSloVerdict> v = LoadTestSlo.Evaluate(slo, rec.Metrics);
                LoadRun run = rec.Build(v, pr.Load);
                p.Runs.Add(run);
                p.Shares.Add(rec.GeneratorShare);
                p.Plan.Record(pr, RunVerdict.Of(LoadTestSlo.AnyFailed(v), LoadTestSlo.AnyPassed(v), run.Invalid || run.Failures.Count > 0));
            }
            p.Report = LoadReportBuilder.Build(Facts(), profile, p.Runs, p.Shares, p.Plan);
            p.Reasons = LoadReportValidator.Validate(p.Report, Build, MachineClassSpec.Dedicated(Class));
            return p;
        }

        private static bool Refused(Played p) => p.Reasons.Count > 0 || p.Runs.Any(r => r.Invalid || r.Failures.Count > 0);

        [Test]
        public void Verify_Claim_AControlGroup_AHealthyMovementSessionIsValid()
        {
            Played p = Play(LoadProfile.Movement, null);
            Assert.AreEqual(0, p.Reasons.Count, string.Join("\n", p.Reasons));
            Assert.AreEqual(1, p.Report.Claims.Count);
        }

        [Test]
        public void Verify_Claim_ACombatSessionInWhichNoBotEverAttackedMustNotBeAValidClaim()
        {
            // what ServerBotPlayers.Attack counts when the player prefab has no equipped weapon: AttackCalls and NoWeaponAttempts, no operation, no AttacksStarted (ServerBotPlayers.cs:402-411)
            Played p = Play(LoadProfile.Combat, (c, load) =>
            {
                c.AttackCalls = load * 60;
                c.NoWeaponAttempts = load * 60;
                c.AttacksStarted = 0;
            });
            Assert.IsTrue(Refused(p),
                "a 'combat' session in which every attack was refused for want of a weapon produced a VALID report with a claim of " + (p.Report.Claims.Count > 0 ? p.Report.Claims[0].Value.ToString() : "none") +
                " players (profile '" + (p.Report.Claims.Count > 0 ? p.Report.Claims[0].Profile : "") + "'). README section 4 says 'the report says so in failures ... it does not pretend', but only the sidecar counts noWeaponAttempts; nothing marks the run.");
        }

        [Test]
        public void Verify_Claim_ADungeonSessionInWhichNoBotEverEnteredAPortalMustNotClaimConcurrentRuns()
        {
            // what ServerBotPlayers.EnterPortal counts when Portal.TryEnter refuses (full shared run, re-entry cooldown, closed portal): PortalRefusals only
            Played p = Play(LoadProfile.Dungeon, (c, load) =>
            {
                c.PortalEntries = 0;
                c.PortalRefusals = load * 20;
            });
            Assert.IsTrue(Refused(p),
                "a 'dungeon' session in which no bot ever entered a dungeon produced a VALID report claiming " + (p.Report.Claims.Count > 0 ? p.Report.Claims[0].Value + " " + p.Report.Claims[0].Unit : "nothing") +
                " (unit Runs). The only guard is 'no open portal found' (ServerBotPlayers.cs:390-394); a portal that exists but refuses everybody is accepted.");
        }

        [Test]
        public void Verify_Claim_ADungeonSessionClaimsBotsAsRuns_ThereIsNoCounterOfDistinctRuns()
        {
            // DungeonSession.Runs is public (DungeonSession.cs:250), but the recorder has no place for 'runs alive at the steady phase': Load is the number of BOTS, and a shared portal puts all of them in ONE run
            var counterFields = typeof(BotCounters).GetFields().Select(f => f.Name).Concat(typeof(BotCounters).GetProperties().Select(f => f.Name)).ToList();
            Assert.IsTrue(counterFields.Any(n => Regex.IsMatch(n, "Runs|Run(Count|Peak)|Concurrent", RegexOptions.IgnoreCase) && !n.StartsWith("Dungeon", StringComparison.Ordinal)),
                "BotCounters has no field for the number of distinct dungeon runs that were alive (fields: " + string.Join(", ", counterFields) + "): the 'runs per node' claim is a bot count");
        }

        [Test]
        public void Verify_Claim_ThereIsNoEvidenceThatTheBotsMovedAtAll()
        {
            // the movement and mixed profiles depend on Fish-Net running Replicate for an unowned object (NetPlayerMovement.cs:381-385); if it does not, the bots stand still and the frame times are those of an idle world
            var members = typeof(BotCounters).GetMembers().Concat(typeof(RunRecorder).GetMembers()).Select(m => m.Name).ToList();
            Assert.IsTrue(members.Any(n => Regex.IsMatch(n, "Moved|Displace|Distance|Travel|Walked|Speed", RegexOptions.IgnoreCase)),
                "neither BotCounters nor RunRecorder can record how far the bots actually travelled, so a 'movement' report from bots that never moved is indistinguishable from a good one (and would claim the highest step of the ramp)");
        }

        [Test]
        public void Verify_Report_AnUnavailableCounterIsNotWrittenAsAMeasuredZero()
        {
            // a release build has no 'GC Allocated In Frame' counter and a platform may refuse Process: every sample then carries null (PerfSampler.OnFrame); RunRecorder.Build writes 0
            Played p = Play(LoadProfile.Movement, null, more: (rec, load) =>
            {
                for (int i = 0; i < 60; i++)
                    rec.AddSample(new PerfSample { AtSeconds = i, Frames = 30, FrameMsMean = 33.4, FrameMsMax = 34 });
            });
            LoadRun r = p.Runs[0];
            Assert.IsFalse(r.GcAllocBytesPerTick == 0 && r.MemoryMbPeak == 0 && r.MemoryMbStart == 0,
                "with every memory and allocation counter unavailable the report says gcAllocBytesPerTick=0 and memoryMb=0 (the same shape as a measured zero); only the sidecar says null. The kit's own honesty statement covers bandwidth, not these");
        }

        [Test]
        public void Verify_Report_TheClaimNamesTheTickRateItWasMeasuredAt()
        {
            // the objectives are multiples of the tick interval (LoadTestSlo.cs:38-40), so 'holds 32 bots' means something very different at 20 Hz and at 60 Hz, and the frame cap (HeadlessServer.cs:58) is the tick rate;
            // SessionFacts.TickRate exists (LoadTestReport.cs:63) but only the sidecar and the summary carry it: the LoadReport that is digested and applied does not
            Played p = Play(LoadProfile.Movement, null);
            string json = LoadReportJson.Write(p.Report);
            Assert.IsTrue(Regex.IsMatch(json, "tickRate|tickHz|tickIntervalMs|\\\"hz\\\"", RegexOptions.IgnoreCase),
                "the report that gets applied to capacity.json says nothing about the tick rate its numbers were measured at; a report from a 20 Hz test is accepted for a 60 Hz server");
        }

        [Test]
        public void Verify_Menu_TheLimitTheApplyDialogPromisesIsTheLimitTheGovernorGives()
        {
            // LoadTestMenu.ApplyReport (LoadTestMenu.cs:303) tells the operator "the governor would allow at most floor(value * (1 - margin) + 1e-9)"; the governor itself has no epsilon
            CapacityDimension.TryCreate(CapacityUnit.Players, CapacityScope.Node, Class, out CapacityDimension dim);
            var off = new List<string>();
            for (int v = 1; v <= 3000; v++)
            {
                double promised = Math.Floor(v * (1.0 - CapacityGovernor.DefaultMarginFraction) + 1e-9);
                var limit = new CapacityLimit(dim, v, CapacitySource.Report, true, "r1", "2024-01-01T00:00:00Z", "", BoundKind.Lower);
                double actual = Math.Floor(CapacityGovernor.Decide(dim, 1e9, new[] { limit }, CapacityGovernor.DefaultMarginFraction).Effective);
                if (actual != promised)
                    off.Add(v + ": dialog says " + promised + ", governor gives " + actual);
            }
            Assert.IsEmpty(off, "the Apply dialog and the governor disagree for " + off.Count + " claim values, first: " + string.Join("; ", off.Take(5)));
        }

        private static string VerdictAt(double tickMs, Func<int, double> frame, int frames = 1800)
        {
            long now = 0;
            var rec = new RunRecorder(new PlannedRun(16, PlanRole.Ascend, 1), LoadProfile.Movement, () => now);
            rec.BeginSteady(0);
            for (int i = 0; i < frames; i++)
                rec.AddFrame(frame(i));
            now = 60000;
            rec.EndSteady(60);
            List<LoadSloVerdict> v = LoadTestSlo.Evaluate(LoadTestSlo.BuildDefault(tickMs), rec.Metrics);
            return string.Join(",", v.Select(x => x.Id + ":" + x.Outcome + "@" + x.Observed.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)));
        }

        [Test]
        public void Verify_Objectives_AHealthyCappedServerPassesWhateverTheTickRateAndTheBucketEdges()
        {
            // a server that keeps its cadence: frames of tick +- 1.5 % (a frame limiter is not perfect), for every tick rate an operator may set. The objectives are 1.05 x tick (median) and 1.25 x tick (p99).
            var failures = new List<string>();
            var rnd = new Random(12345);
            foreach (int hz in new[] { 10, 15, 20, 24, 25, 30, 32, 40, 45, 50, 60, 64, 90, 100, 120 })
            {
                double tick = 1000.0 / hz;
                for (int rep = 0; rep < 5; rep++)
                {
                    string v = VerdictAt(tick, i => tick * (1 + (rnd.NextDouble() - 0.5) * 0.03));
                    if (v.Contains("Fail"))
                        failures.Add(hz + " Hz (tick " + tick.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " ms): " + v);
                }
            }
            Assert.IsEmpty(failures, "a perfectly healthy capped server was judged as BREAKING an objective (so the ramp would stop at its smallest step and claim nothing):\n" + string.Join("\n", failures.Take(10)));
        }

        [Test]
        public void Verify_Objectives_Sweep_EveryIntegerTickRateFromFiveTo240HzForAHealthyServer()
        {
            var failing = new List<int>();
            for (int hz = 5; hz <= 240; hz++)
            {
                double tick = 1000.0 / hz;
                if (VerdictAt(tick, i => tick).Contains("Fail"))
                    failing.Add(hz);
            }
            Assert.IsEmpty(failing, failing.Count + " of 236 integer tick rates make a server whose EVERY frame is exactly one tick long fail an objective: " + string.Join(", ", failing));
        }

        [Test]
        public void Verify_Objectives_Sweep_AServerWhoseEveryFrameIsThirtyPercentLateMustFailTheP99ObjectiveAtEveryTickRate()
        {
            // the p99 objective is 1.25 x tick; every frame at 1.30 x tick is 4 % beyond it. The histogram resolution (about 16 %) decides.
            var passing = new List<int>();
            for (int hz = 5; hz <= 240; hz++)
            {
                double tick = 1000.0 / hz;
                if (VerdictAt(tick, i => tick * 1.30).Contains(LoadTestSlo.TickP99Id + ":Pass"))
                    passing.Add(hz);
            }
            Assert.IsEmpty(passing, passing.Count + " of 236 tick rates PASS the p99 objective with every frame 30 % late (limit 25 %): " + string.Join(", ", passing.Take(40)));
        }

        [Test]
        public void Verify_Objectives_AServerThatIsLateByTwentyPercentOfTheTickIsNotPassedOnTheMedian()
        {
            // median frame 1.20 x tick: the median objective (<= 1.05 x tick) must fail, at every tick rate
            var passed = new List<string>();
            foreach (int hz in new[] { 10, 20, 25, 30, 40, 50, 60, 100 })
            {
                double tick = 1000.0 / hz;
                string v = VerdictAt(tick, i => tick * 1.20);
                if (v.Contains(LoadTestSlo.TickP50Id + ":Pass"))
                    passed.Add(hz + " Hz: " + v);
            }
            Assert.IsEmpty(passed, "a server whose every frame is 20 % late passed the median objective: " + string.Join(" | ", passed));
        }

        [Test]
        public void Verify_Mix_TheHeadlineRunsOfTheMixedProfileHaveTheSameRolesRegardlessOfTheSpawnCounter()
        {
            // History: ServerBotPlayers used a session-cumulative spawn counter, so the bots of run k were not the bots of run 1. LEAD DECISION (finding F-mix): the real fix is in the Unity code (ServerBotPlayers now takes each bot's
            // role, seed and spawn point from its slot WITHIN the run: BotSlots, reset at the start of every run; proven by TheSlotsOfARunStartAtZeroAgainSoEveryRunAtTheSameLoadHasTheSameMix), so this model resets the slot counter per run
            // exactly like the production code does and pins that, with the 4/5/1-per-ten pattern and the ramp steps, every headline run at the same load has the same mix. No deaths are modelled.
            var differing = new List<string>();
            for (int n = 4; n <= 64; n++)
            {
                int[] steps = RampPlan.BuildSteps(n);
                // a server that always keeps up: the claim is the top step, headline runs at the top step
                int top = steps[steps.Length - 1];
                var plan = new List<int>(steps) { top, top };
                int index = 0;
                var mixes = new List<string>();
                foreach (int load in plan)
                {
                    index = 0; // per-run slots (BotSlots)
                    int d = 0, c = 0, m = 0;
                    for (int i = 0; i < load; i++)
                    {
                        BotRole role = BotMix.RoleFor(LoadProfile.Mixed, index++);
                        if (role == BotRole.Dungeon) d++;
                        else if (role == BotRole.Combat) c++;
                        else m++;
                    }
                    if (load == top)
                        mixes.Add(m + "/" + c + "/" + d);
                }
                if (mixes.Distinct().Count() > 1)
                    differing.Add("N=" + n + ": headline runs at " + top + " bots have movement/combat/dungeon = " + string.Join(" , ", mixes));
            }
            Assert.IsEmpty(differing, "the 'repeat' runs the validator takes the coefficient of variation over do not run the same load:\n" + string.Join("\n", differing.Take(12)) + (differing.Count > 12 ? "\n... " + (differing.Count - 12) + " more N" : ""));
        }
    }
#endif
}
#endif
