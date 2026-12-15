#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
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
    /// SECOND ROUND of the adversarial verification of the Unity side of the capacity kit (the first round is CapacityVerifyUnityTests.cs). Everything here is either a read of the SOURCE (what Unity would do cannot run in a container) or the kit's pure chain with FABRICATED frame times;
    /// no number in this file is a measurement of anything. A Verify_* test that FAILS is a finding: its message says what the kit lets through.
    /// </summary>
    public class CapacityVerifyUnitySourceTests
    {
        private static string Root([CallerFilePath] string here = "")
        {
            string p = here;
            if (!Path.IsPathRooted(p))
                p = Path.Combine(Directory.GetCurrentDirectory(), p);
            string dir = Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(p))));
            if (dir == null || !Directory.Exists(Path.Combine(dir, "Networking", "Runtime", "LoadTest")))
                Assert.Ignore("the source tree is not next to this test (" + p + ")");
            return dir;
        }

        private static string Kit(string root, string file) => File.ReadAllText(Path.Combine(root, "Networking", "Runtime", "LoadTest", file));

        /// <summary>The text of the method that starts with <paramref name="signature"/>, up to its closing brace (brace counting; the kit has no braces inside string literals of those methods that matter here).</summary>
        private static string Body(string source, string signature)
        {
            int at = source.IndexOf(signature, StringComparison.Ordinal);
            Assert.GreaterOrEqual(at, 0, "signature not found: " + signature);
            int open = source.IndexOf('{', at);
            int depth = 0;
            for (int i = open; i < source.Length; i++)
            {
                if (source[i] == '{')
                    depth++;
                else if (source[i] == '}' && --depth == 0)
                    return source.Substring(at, i - at + 1);
            }
            Assert.Fail("unbalanced braces after " + signature);
            return "";
        }

        [Test]
        public void Verify_Source_NegativeControl_BodyFindsTheUpdateMethodAndItsCalls()
        {
            string runner = Kit(Root(), "LoadTestRunner.cs");
            string update = Body(runner, "private void Update()");
            StringAssert.Contains("bots.Tick(dt)", update);
            StringAssert.DoesNotContain("private void OnSample", update);
        }

        [Test]
        public void Verify_Exceptions_ABotThatThrowsInTickIsNotLeftToUnityToLogEveryFrameWhileTheRunGoesOn()
        {
            // LoadTestRunner.Update (LoadTestRunner.cs:92-101) calls bots.Tick(dt) with no try/catch, and ServerBotPlayers.Tick (ServerBotPlayers.cs:255-311) has none around its loop either (only Attack, EnterPortal, LeaveDungeon, SpawnOne,
            // Despawn have one). An exception from Sense, Brain.Step or the entity reads goes to Unity's log once per frame and the coroutine carries on: the run is never marked failed, its frame times are those of bots that stopped moving, and the report can be VALID.
            string root = Root();
            string update = Body(Kit(root, "LoadTestRunner.cs"), "private void Update()");
            string tick = Body(Kit(root, "ServerBotPlayers.cs"), "public void Tick(float dt)");
            bool guarded = (update.Contains("try") && update.Contains("catch")) || (tick.Contains("try") && tick.Contains("catch"));
            Assert.IsTrue(guarded, "neither LoadTestRunner.Update nor ServerBotPlayers.Tick catches an exception from the bot loop: it would repeat every frame, invisible to the report (the run must be failed via RunRecorder.Fail)");
        }

        [Test]
        public void Verify_Api_AProfilerRecorderIsOnlyDisposedWhenItWasStarted()
        {
            // PerfSampler.Dispose (PerfSampler.cs:228-243) disposes all eight ProfilerRecorder fields. In a release build gcAlloc and the four render recorders are DEFAULT structs (never started: allocEnabled / renderEnabled are false), and Start()
            // also returns default on an exception. Unity's ProfilerRecorder.Dispose on a default (handle 0) struct is not something this review can prove to be a no-op: guard it with .Valid.
            string dispose = Body(Kit(Root(), "PerfSampler.cs"), "public void Dispose()");
            var unguarded = new List<string>();
            foreach (Match m in Regex.Matches(dispose, @"^\s*(\w+)\.Dispose\(\);", RegexOptions.Multiline))
            {
                string name = m.Groups[1].Value;
                if (name == "process")
                    continue;
                unguarded.Add(name);
            }
            Assert.IsEmpty(unguarded, "ProfilerRecorder(s) disposed without a .Valid check (default structs in a release build): " + string.Join(", ", unguarded));
        }

        [Test]
        public void Verify_Menu_TheOneLaunchArgumentsAreErasedEvenWhenPlayModeIsNeverEntered()
        {
            // LoadTestMenu.RunLocal stores the arguments in SessionState (LoadTestMenu.cs:191) and relies on LoadTestRunner.CollectArgs to erase them (LoadTestRunner.cs:75). If Unity refuses to enter play mode (compile errors, a modal dialog,
            // a cancelled domain reload) nothing erases them, and the NEXT play session of the Editor, for whatever reason it is started (Host, Client, an unrelated scene), starts a load test by itself.
            string menu = File.ReadAllText(Path.Combine(Root(), "CustomEditor", "Networking", "LoadTestMenu.cs"));
            Assert.IsTrue(Regex.IsMatch(menu, @"EraseString\(\s*ArgsKey\s*\)"),
                "the menu never erases its SessionState arguments itself (no EraseString(ArgsKey)): a play session that was not entered leaves them for the next one");
        }

        [Test]
        public void Verify_Measurement_TheFrameCapTheNumbersWereTakenAtIsRecordedNextToTheTickRate()
        {
            // The objectives are multiples of the tick interval but what is measured is the cadence of FRAMES, which is the tick rate only because HeadlessServer.serverFrameRate defaults to 0 = tick rate (HeadlessServer.cs:58, 15).
            // serverFrameRate is a public inspector field: at 100 fps with a 30 Hz tick the median frame is 10 ms and the median objective (35 ms) cannot fail. Nothing in the kit reads Application.targetFrameRate, vSyncCount or HeadlessServer.
            string root = Root();
            var seen = new List<string>();
            foreach (string f in Directory.GetFiles(Path.Combine(root, "Networking", "Runtime", "LoadTest"), "*.cs", SearchOption.AllDirectories))
                if (Regex.IsMatch(File.ReadAllText(f), @"targetFrameRate|vSyncCount|serverFrameRate"))
                    seen.Add(Path.GetFileName(f));
            Assert.IsNotEmpty(seen, "the kit never records or checks the frame cap (Application.targetFrameRate / vSyncCount) it measured under, so a measurement at a different cap than the tick rate is accepted and applied");
        }

        [Test]
        public void Verify_Honesty_TheReadmeNamesThePerOwnerSnapshotWorkTheBotsSkip()
        {
            // the game's own server code builds per-owner state only when the owner is a valid connection: NetInventory.cs:282-283 (inventory snapshot every send), NetInjuries.cs:136-139 (an injuries snapshot of up to 64 KiB),
            // NetRuneMagic.cs:97-99 (rune views), NetAbilityCaster.cs:593 and 661 (slot polling and slot state). That is SERVER CPU, not network transport, and a bot (no owner) never pays it. The README's honesty list names serialisation of observer RPCs,
            // the reconcile, login and persistence, but not these snapshot builds.
            string root = Root();
            string readme = File.ReadAllText(Path.Combine(root, "Networking", "Runtime", "LoadTest", "README.md"));
            string[] gated =
            {
                Path.Combine("Networking", "Runtime", "Inventory", "NetInventory.cs"),
                Path.Combine("Networking", "Runtime", "Status", "NetInjuries.cs"),
                Path.Combine("Networking", "Runtime", "RuneMagic", "NetRuneMagic.cs"),
            };
            foreach (string g in gated)
                Assert.IsTrue(Regex.IsMatch(File.ReadAllText(Path.Combine(root, g)), @"owner\s*==\s*null\s*\|\||owner\s*!=\s*null\s*&&\s*owner\.Is"), "the premise of this test changed: " + g + " no longer gates work on a valid owner");
            Assert.IsTrue(Regex.IsMatch(readme, "snapshot", RegexOptions.IgnoreCase),
                "the honesty statement lists what bots skip but not the per-owner state snapshots (inventory, injuries up to 64 KiB, runes, ability slots) that the server builds for every real owner: that is CPU a bot never costs");
        }
    }

#if SM_LOADTEST
    public class CapacityVerifyUnityMeasurementTests
    {
        private const string Build = "build-verify2";
        private const string Class = "verify2-class-8core";

        private static SessionFacts Facts() => new SessionFacts
        {
            ReportId = "lt-verify2-s1",
            BuildId = Build,
            GameVersion = "1.0",
            CalibrationMs = 120,
            LoadAverageAtStart = 0.2,
            LoadAverageSource = "measured",
            ContainerSource = "detected",
            UnityVersion = "6000.0.0f1",
            TickRate = 30,
            SloSource = "built-in",
            Environment = new EnvironmentDescriptor { Os = "Linux", CpuModel = "Test CPU", LogicalCores = 8, RamMb = 32768, UnityVersion = "6000.0.0f1", ScriptingBackend = "IL2CPP", MachineClass = Class, ContainerOrVm = false },
        };

        private static string Verdict(double tickMs, Func<int, double> frame, int frames = 1800)
        {
            long now = 0;
            var rec = new RunRecorder(new PlannedRun(16, PlanRole.Ascend, 1), LoadProfile.Movement, () => now);
            rec.BeginSteady(0);
            for (int i = 0; i < frames; i++)
                rec.AddFrame(frame(i));
            now = 60000;
            rec.EndSteady(60);
            List<LoadSloVerdict> v = LoadTestSlo.Evaluate(LoadTestSlo.BuildDefault(tickMs), rec.Metrics);
            return string.Join(",", v.Select(x => x.Id + ":" + x.Outcome + "@" + x.Observed.ToString("0.00", CultureInfo.InvariantCulture)));
        }

        [Test]
        public void Verify_Objectives_NegativeControl_ARunFarTooSlowFailsTheMedianObjective()
        {
            Assert.IsTrue(Verdict(1000.0 / 30, i => 80).Contains(LoadTestSlo.TickP50Id + ":Fail"));
            Assert.IsFalse(Verdict(1000.0 / 30, i => 33.4).Contains("Fail"));
        }

        [Test]
        public void Verify_Objectives_AFrameLimiterOnlyEverOvershootsAndAHealthyServerMustStillPassAtEveryTickRate()
        {
            // Unity's Application.targetFrameRate limiter sleeps UNTIL the target time and so is never early: its frames are tick + a small positive overshoot (0.05 to 0.45 ms here, a typical timer granularity), not tick +- noise.
            // With bucket edges of about 16 % resolution the median objective (1.05 x tick) lies inside a bucket, and linear interpolation inside a bucket decides the verdict: a frame that is 0.1 ms over a bucket edge puts the WHOLE median in the next bucket.
            var failing = new List<string>();
            for (int hz = 5; hz <= 240; hz++)
            {
                double tick = 1000.0 / hz;
                var rnd = new Random(1000 + hz);
                string v = Verdict(tick, i => tick + 0.05 + rnd.NextDouble() * 0.40);
                if (v.Contains("Fail"))
                    failing.Add(hz + " Hz");
            }
            Assert.IsEmpty(failing, failing.Count + " of 236 tick rates judge a server that keeps its cadence (every frame within 0.45 ms of the tick) as BREAKING an objective (the ramp would stop at its smallest step: 'nothing holds'): " + string.Join(", ", failing));
        }

        [Test]
        public void Verify_Objectives_TheTickRatesAnOperatorActuallyUsesAreNotAmongTheFalseFailures()
        {
            // 15, 20, 24, 25, 30, 40, 50, 60, 64, 90, 100, 120 Hz with the overshoot of a typical limiter and 0.5 % of frames hit by a 12 ms GC or loading hitch
            var failing = new List<string>();
            foreach (int hz in new[] { 10, 15, 20, 24, 25, 30, 40, 50, 60, 64, 90, 100, 120 })
            {
                double tick = 1000.0 / hz;
                var rnd = new Random(77 + hz);
                string v = Verdict(tick, i => tick + 0.05 + rnd.NextDouble() * 0.40 + (rnd.NextDouble() < 0.005 ? 12 : 0), 3600);
                if (v.Contains("Fail"))
                    failing.Add(hz + " Hz: " + v);
            }
            Assert.IsEmpty(failing, "healthy servers judged as broken: " + string.Join(" | ", failing));
        }

        [Test]
        public void Verify_Generator_TheShareIsAgainstWallTimeSoAFrameCapDilutesAGeneratorThatEatsTheProcess()
        {
            // 60 s of steady state at a 30 Hz cap. The process used 0.25 cores (15 s of CPU: the server is nearly idle) and the bots' own logic was 12 s of it: 80 % of what the process did was the load generator.
            // RunRecorder.GeneratorShare (RunRecorder.cs:218-225) divides by the 60 s of WALL time (including the sleep the frame cap adds): 20 %, so the run is not marked invalid and the report's generatorCpuShare says 0.2.
            long now = 0;
            var rec = new RunRecorder(new PlannedRun(16, PlanRole.Ascend, 1), LoadProfile.Combat, () => now);
            rec.BeginSteady(0);
            for (int i = 0; i < 1800; i++)
                rec.AddFrame(33.33);
            rec.AddGeneratorMs(12000);
            for (int s = 0; s < 60; s++)
                rec.AddSample(new PerfSample { AtSeconds = s, Frames = 30, FrameMsMean = 33.33, FrameMsMax = 34, ProcessCpuCores = 0.25 });
            now = 60000;
            rec.EndSteady(60);
            Assert.Greater(rec.GeneratorShare, LoadReportValidator.MaxGeneratorCpuShare,
                "the generator used 12 s of the 15 s of process CPU (80 %, limit " + LoadReportValidator.MaxGeneratorCpuShare + ") but the recorder says " + rec.GeneratorShare.ToString("0.00", CultureInfo.InvariantCulture) + " because it divides by wall time");
        }

        [Test]
        public void Verify_Load_TheLoadOfARunCountsBotsThatAreDeadAndWaitingForTheirReplacement()
        {
            // ServerBotPlayers keeps a dead or incapacitated bot in its list for RespawnDelaySeconds (2 s) before it is replaced (ServerBotPlayers.cs:271-283), and the run's load is the planned count (RunRecorder.Build(verdicts, load)),
            // while the kit's own alive check only demands 95 % of the bots to exist at the start and the end of the steady phase (LoadTestRunner.cs:328-331). BotCounters records Deaths but nothing records how many bots were ACTIVE on average.
            var members = typeof(BotCounters).GetMembers().Select(m => m.Name).Concat(typeof(RunRecorder).GetMembers().Select(m => m.Name)).ToList();
            Assert.IsTrue(members.Any(n => Regex.IsMatch(n, "Active|AliveSeconds|DeadSeconds|BotSeconds|MeanAlive|AverageBots", RegexOptions.IgnoreCase)),
                "nothing records the average number of bots that were alive and acting during the steady phase: a combat run whose bots die every ten seconds (each dead one waits 2 s) is reported at its planned load");
        }

        [Test]
        public void Verify_Claim_TheAppliedBotsOnlyLimitIsLabelledAsComingFromBotsInTheDoctorOutput()
        {
            // A report from the kit has unit Players, bound Lower ("holds AT LEAST this much") and profile 'bots-...': the load was server-side players without a connection, so real players cost MORE. 'At least' is therefore the wrong direction for real players.
            // The governor then lifts maxPlayers from the placeholder (16) to margin x claim; the doctor is the screen an operator reads afterwards. The Apply dialog says it once, in a modal; the file and the doctor do not carry it.
            long now = 0;
            var plan = new RampPlan(16, 3);
            var runs = new List<LoadRun>();
            var shares = new List<double>();
            SloFile slo = LoadTestSlo.BuildDefault(1000.0 / 30);
            while (plan.TryNext(out PlannedRun pr))
            {
                var rec = new RunRecorder(pr, LoadProfile.Movement, () => now);
                rec.BeginSteady(0);
                for (int i = 0; i < 1800; i++)
                    rec.AddFrame(33.4);
                rec.AddGeneratorMs(180);
                now = 60000;
                rec.EndSteady(60);
                rec.Bots.BotsAtSteadyStart = pr.Load;
                rec.Bots.BotsAtSteadyEnd = pr.Load;
                List<LoadSloVerdict> v = LoadTestSlo.Evaluate(slo, rec.Metrics);
                LoadRun run = rec.Build(v, pr.Load);
                runs.Add(run);
                shares.Add(rec.GeneratorShare);
                plan.Record(pr, RunVerdict.Of(LoadTestSlo.AnyFailed(v), LoadTestSlo.AnyPassed(v), run.Invalid || run.Failures.Count > 0));
                now = 0;
            }
            LoadReport report = LoadReportBuilder.Build(Facts(), LoadProfile.Movement, runs, shares, plan);
            var ctx = new CapacityFileContext(Build, MachineClassSpec.Dedicated(Class));
            CapacityApplyResult applied = CapacityFile.Empty.Apply(report, ctx, "2024-06-07T10:00:00Z", "applied from the Editor menu");
            Assert.IsTrue(applied.Ok, string.Join("\n", applied.Reasons));
            CapacityEvaluation ev = CapacityGovernor.Evaluate(Class, new[] { new ConfiguredCapacity(CapacityUnit.Players, CapacityScope.Node, 100) }, applied.File.Limits, CapacityGovernor.DefaultMarginFraction);
            double effective = ev.Find(CapacityUnit.Players, CapacityScope.Node).Effective;
            Assert.Greater(effective, CapacityPlaceholders.MaxPlayersPerNode, "premise: the applied report lifts the players cap above the placeholder (that is what applying is for)");
            string doctor = CapacityDoctor.Print(ev, null);
            Assert.IsTrue(Regex.IsMatch(doctor, "bot", RegexOptions.IgnoreCase),
                "after applying a report measured with connectionless server-side bots the doctor says the players cap is " + effective + " (validated, 'lower' bound) and never mentions that the measurement had no network cost; a real-player number would be lower");
        }
    }
#endif
}
#endif
