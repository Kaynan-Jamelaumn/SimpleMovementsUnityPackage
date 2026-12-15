#if SM_LOADTEST && FISHNET
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using FishNet.Managing;
using GameNet.Capacity;
using GameNet.Telemetry;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace GameNet.LoadTest
{
    /// <summary>
    /// The user-run CAPACITY KIT. It starts itself, and only when the scripting define SM_LOADTEST is set AND the launch arguments contain <c>-loadtest</c> (the Editor menu passes them through <see cref="EditorArgsKey"/>): the game is untouched otherwise.
    /// <code>-loadtest &lt;movement|combat|dungeon|mixed&gt; -bots N -ramp S -duration S -runs 3 -out report.json [-slo slo.json] [-machineclass LABEL] [-sharedclass yes|no] [-seed n] [-loadavg x] [-container yes|no] [-botradius m]</code>
    /// It needs a running DEDICATED SERVER in this process (start the build with <c>-batchmode -nographics -server</c>, or use the Editor menu). Then: calibration (<see cref="CalibrationBenchmark"/>), a stepped ramp across N/4, N/2, N and 2N bots
    /// (<see cref="RampPlan"/>), repeats at the claimed load, and a <see cref="LoadReport"/> written atomically. Each run is ramp (bots added over -ramp seconds), steady state (-duration seconds, the only part that is measured) and teardown (every bot
    /// despawned; leftovers are reported as a failure). The objectives of slo.json (or the built-in placeholders) are judged by the Telemetry SLO evaluator over the steady phase.
    /// <para>What it does NOT do: it never raises a capacity limit (a person applies a valid report with the Editor menu), it creates no network traffic (the bots have no connection), and it says nothing about any machine class but the one named in <c>-machineclass</c>.</para>
    /// </summary>
    [AddComponentMenu("")]
    public sealed class LoadTestRunner : MonoBehaviour
    {
        /// <summary>The Editor menu stores the arguments of the next play session here (one line per argument); they are read once and erased.</summary>
        public const string EditorArgsKey = "SM.LoadTest.Args";

        /// <summary>The Editor remembers the last report path here (EditorPrefs) for "Open last report".</summary>
        public const string LastReportKey = "SM.LoadTest.LastReport";

        public const float ServerReadyTimeoutSeconds = 180f;
        public const float TeardownTimeoutSeconds = 6f;
        public const float SettleSeconds = 2f;

        private LoadTestOptions options;
        private ServerBotPlayers bots;
        private PerfSampler sampler;
        private PerfSamplerDriver driver;
        private NetworkManager manager;
        private RunRecorder recorder;
        private bool ticking, recording;
        private bool finished;
        private double lastFrameAt = -1;
        private bool tickExceptionLogged;
        private readonly List<string> log = new List<string>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoStart()
        {
            List<string> args = CollectArgs();
            LoadTestOptions o = LoadTestOptions.Parse(args, 0);
            if (!o.Requested)
                return;
            var go = new GameObject("LoadTestRunner") { hideFlags = HideFlags.HideInHierarchy };
            DontDestroyOnLoad(go);
            go.AddComponent<LoadTestRunner>().Begin(o);
        }

        private static List<string> CollectArgs()
        {
            var list = new List<string>();
            try
            {
                string[] cmd = Environment.GetCommandLineArgs();
                for (int i = 1; i < cmd.Length; i++)
                    list.Add(cmd[i]);
            }
            catch (NotSupportedException)
            {
            }
#if UNITY_EDITOR
            string stored = UnityEditor.SessionState.GetString(EditorArgsKey, "");
            if (!string.IsNullOrEmpty(stored))
            {
                UnityEditor.SessionState.EraseString(EditorArgsKey); // one launch only: a later play session must not start a load test by itself
                bool stale = false;
                foreach (string line in stored.Split('\n'))
                {
                    if (line.StartsWith("#stamp ", StringComparison.Ordinal))
                    {
                        // the menu stamps its request: arguments of a launch that never happened (play mode was refused) are ignored a minute later
                        if (long.TryParse(line.Substring(7), NumberStyles.Integer, CultureInfo.InvariantCulture, out long ticks))
                            stale = DateTime.UtcNow.Ticks - ticks > TimeSpan.TicksPerMinute;
                        continue;
                    }
                    if (line.Length > 0 && !stale)
                        list.Add(line);
                }
            }
#endif
            return list;
        }

        private void Begin(LoadTestOptions o)
        {
            options = o;
            StartCoroutine(Flat(Session()));
        }

        // ------------------------------------------------------------------ per-frame work

        private void Update()
        {
            if (bots == null)
                return;
            // the frame time is the REAL time between frames (the clock does not stop or clamp): Time.unscaledDeltaTime may be limited by Time.maximumDeltaTime, which would cap the longest frame the report shows
            double now = Time.realtimeSinceStartupAsDouble;
            double frameMs = lastFrameAt < 0 ? 0.0 : (now - lastFrameAt) * 1000.0;
            lastFrameAt = now;
            float dt = Time.unscaledDeltaTime;
            if (ticking)
            {
                try
                {
                    bots.Tick(dt);
                }
                catch (Exception e)
                {
                    // ServerBotPlayers.Tick guards every bot itself; this is the last net. Fail the run once and log once, never once per frame.
                    recorder?.NoteBotException(e.GetType().Name + ": " + e.Message);
                    if (!tickExceptionLogged)
                    {
                        tickExceptionLogged = true;
                        Debug.LogException(e);
                    }
                }
            }
            if (recording && recorder != null && frameMs > 0.0)
                recorder.AddFrame(frameMs);
        }

        private void OnSample(PerfSample s)
        {
            if (recording && recorder != null)
                recorder.AddSample(s);
        }

        // Runs nested iterators inside ONE coroutine, with a try/catch around every step (C# does not allow a yield inside a try that has a catch).
        private IEnumerator Flat(IEnumerator root)
        {
            var stack = new Stack<IEnumerator>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                object current;
                try
                {
                    IEnumerator top = stack.Peek();
                    if (!top.MoveNext())
                    {
                        stack.Pop();
                        continue;
                    }
                    current = top.Current;
                    if (current is IEnumerator nested)
                    {
                        stack.Push(nested);
                        continue;
                    }
                }
                catch (Exception e)
                {
                    Debug.LogException(e);
                    Say("the capacity kit crashed: " + e.GetType().Name + ": " + e.Message);
                    Quit(LoadTestExit.RunFailed);
                    yield break;
                }
                yield return current;
            }
        }

        // ------------------------------------------------------------------ the session

        private IEnumerator Session()
        {
            Say("starting: profile " + LoadProfiles.Text(options.Profile) + ", " + options.Bots + " bots, ramp " + options.RampSeconds.ToString("0.#", CultureInfo.InvariantCulture) + " s, steady " + options.DurationSeconds.ToString("0.#", CultureInfo.InvariantCulture)
                + " s, " + options.Runs + " headline runs, seed " + options.Seed + ", report " + options.OutPath);
            foreach (string w in options.Warnings)
                Say("warning: " + w);
            if (!options.IsValid)
            {
                foreach (string p in options.Problems)
                    Say("bad argument: " + p);
                Quit(LoadTestExit.BadArguments);
                yield break;
            }

            SloFile customSlo = null;
            string sloSource = "";
            string sloPath = options.SloPath; // only a file the operator NAMED with -slo: a slo.json in the working directory is no longer picked up silently (the report would be judged by objectives nobody chose)
            if (!string.IsNullOrEmpty(sloPath))
            {
                customSlo = LoadTestSlo.TryLoad(sloPath, out IReadOnlyList<string> sloProblems);
                if (customSlo == null)
                {
                    foreach (string p in sloProblems)
                        Say("bad slo file " + CapacityText.Clean(sloPath, 120) + ": " + p);
                    Quit(LoadTestExit.BadArguments);
                    yield break;
                }
                sloSource = "slo file named with -slo: " + CapacityText.Clean(sloPath, 100) + " (" + customSlo.Targets.Count + " objective(s))";
            }

            // wait for a dedicated server with a loaded City and a player prefab
            float started = Time.realtimeSinceStartup;
            string why = "no server yet";
            NetPlayerSpawner spawner = null;
            while (true)
            {
                manager = manager != null ? manager : FishNet.InstanceFinder.NetworkManager;
                spawner = spawner != null ? spawner : FindAnyObjectByType<NetPlayerSpawner>();
                if (NetAuthority.Mode == NetMode.Server && manager != null)
                {
                    bots = new ServerBotPlayers(manager, spawner, options);
                    if (bots.IsReady(out why))
                        break;
                }
                else
                    why = "this process is not running a dedicated server (mode " + NetAuthority.Mode + "): start it with -server or -batchmode, or use the Editor menu";
                if (Time.realtimeSinceStartup - started > ServerReadyTimeoutSeconds)
                {
                    Say("the server was not ready after " + ServerReadyTimeoutSeconds + " s: " + why);
                    Quit(LoadTestExit.ServerNotReady);
                    yield break;
                }
                yield return null;
            }
            yield return Wait(SettleSeconds);

            // sampler
            var probe = new FishNetTrafficProbe(manager);
            sampler = new PerfSampler(probe);
            sampler.SampleReady += OnSample;
            driver = gameObject.AddComponent<PerfSamplerDriver>();
            driver.Sampler = sampler;
            driver.BotCount = () => bots != null ? bots.Count : 0;
            driver.PlayerCount = () => Math.Max(0, CombatEntity.Players.Count - (bots != null ? bots.Count : 0)); // real players only: the bots are counted separately
            foreach (string u in sampler.Unavailable)
                Say("not measured: " + u);

            int tickRate = manager.TimeManager.TickRate;
            double tickMs = tickRate > 0 ? 1000.0 / tickRate : 1000.0 / 30.0;
            SloFile slo = customSlo ?? LoadTestSlo.BuildDefault(tickMs);
            if (customSlo == null)
                sloSource = "built-in PLACEHOLDER objectives (node_tick_p99 <= " + (tickMs * LoadTestSlo.P99TickFactor).ToString("0.##", CultureInfo.InvariantCulture) + " ms, node_tick_p50 <= " + (tickMs * LoadTestSlo.P50TickFactor).ToString("0.##", CultureInfo.InvariantCulture) + " ms)";
            bots.BaselinePlayers = CombatEntity.Players.Count;
            int targetFrameRate = Application.targetFrameRate;
            int vSync = QualitySettings.vSyncCount;
            if (vSync != 0 || targetFrameRate != tickRate)
                Say("WARNING: the frame cap is " + targetFrameRate + " fps with vSync " + vSync + " but the tick rate is " + tickRate + " Hz: the frame cadence is not the tick (HeadlessServer.serverFrameRate may be set, or this is not a dedicated server). The report will be refused by the validator (frame_cap).");

            // calibration and the facts of the machine (idle: no bots yet)
            Say("calibrating (a fixed CPU loop, about a second)...");
            yield return null;
            double calibration = CalibrationBenchmark.Run();
            SessionFacts facts = MakeFacts(calibration, tickRate, sloSource);
            facts.TargetFrameRate = targetFrameRate;
            facts.VSyncCount = vSync;
            facts.ObjectivesDigest = LoadTestSlo.Digest(slo);
            Say("build id: '" + facts.BuildId + "'" + (LoadTestBuildId.IsUsable(facts.BuildId) ? "" : " (NOT USABLE: " + LoadTestBuildId.Explain(facts.BuildId) + ")") + "; objectives " + CapacityText.Clean(sloSource, 160) + " (digest " + facts.ObjectivesDigest.Substring(0, 12) + ")");
            Say("calibration: " + calibration.ToString("0.##", CultureInfo.InvariantCulture) + " ms; load average " + (facts.LoadAverageAtStart < 0 ? "not measured" : facts.LoadAverageAtStart.ToString("0.##", CultureInfo.InvariantCulture) + " (" + facts.LoadAverageSource + ")")
                + "; container or VM " + (facts.Environment.ContainerOrVm ? "yes" : "no") + " (" + facts.ContainerSource + ")");

            long refusedAtStart = NetPayloadBudget.Refused, wouldAtStart = NetPayloadBudget.WouldRefuse;
            var plan = new RampPlan(options.Bots, options.Runs);
            var runs = new List<LoadRun>();
            var planned = new List<PlannedRun>();
            var shares = new List<double>();
            var details = new List<RunRecorder>();
            var detailVerdicts = new List<List<LoadSloVerdict>>();
            var detailLoads = new List<double>();
            bool anyRunFailed = false;

            while (plan.TryNext(out PlannedRun pr))
            {
                recorder = new RunRecorder(pr, options.Profile);
                bots.Recorder = recorder;
                bots.BeginRun();
                lastFrameAt = -1;
                Say("run " + pr.Number + ": " + (pr.Role == PlanRole.Confirm ? "repeat" : "step") + " at " + pr.Load + " " + (LoadProfiles.UnitOf(options.Profile) == CapacityUnit.Runs ? "concurrent runs" : "bots"));
                yield return OneRun(pr, recorder);
                List<LoadSloVerdict> verdicts = LoadTestSlo.Evaluate(slo, recorder.Metrics);
                LoadRun run = recorder.Build(verdicts, pr.Load);
                bool failed = run.Failures.Count > 0;
                anyRunFailed |= failed;
                runs.Add(run);
                planned.Add(pr);
                shares.Add(recorder.GeneratorShare);
                details.Add(recorder);
                detailVerdicts.Add(verdicts);
                detailLoads.Add(pr.Load);
                string first = LoadTestSlo.FirstFailing(verdicts);
                Say("run " + pr.Number + " done: frame p50/p95/p99/max " + run.Tick.P50Ms.ToString("0.##", CultureInfo.InvariantCulture) + "/" + run.Tick.P95Ms.ToString("0.##", CultureInfo.InvariantCulture) + "/" + run.Tick.P99Ms.ToString("0.##", CultureInfo.InvariantCulture)
                    + "/" + run.Tick.MaxMs.ToString("0.##", CultureInfo.InvariantCulture) + " ms, generator share " + (recorder.GeneratorShare * 100).ToString("0.#", CultureInfo.InvariantCulture) + " %" + (first.Length > 0 ? ", BROKE " + first : "")
                    + (run.Invalid ? ", INVALID: " + run.InvalidReason : "") + (failed ? ", FAILURES: " + string.Join("; ", run.Failures.ToArray()) : ""));
                plan.Record(pr, RunVerdict.Of(LoadTestSlo.AnyFailed(verdicts), LoadTestSlo.AnyPassed(verdicts), run.Invalid || failed));
            }
            recorder = null;
            bots.Recorder = null;

            // the report
            LoadReport report = LoadReportBuilder.Build(facts, options.Profile, runs, shares, plan);
            // the kit judges its own report against the class the OPERATOR named (-machineclass) and the kind he named (-sharedclass, default DEDICATED): a container or VM run never validates a dedicated class, whatever the report says about itself.
            // The same holds at apply time: the Editor menu asks the operator for the target class and kind and never takes them from the report.
            MachineClassSpec target = options.SharedClass ? MachineClassSpec.Shared(facts.Environment.MachineClass) : MachineClassSpec.Dedicated(facts.Environment.MachineClass);
            var reasons = new List<string>(LoadReportValidator.Validate(report, facts.BuildId, target));
            if (!LoadTestBuildId.IsUsable(facts.BuildId) && !ReportReasons.Has(reasons, ReportReasons.BuildId))
                reasons.Add(ReportReasons.BuildId + ": " + LoadTestBuildId.Explain(facts.BuildId));

            bool written = WriteReport(report, details, detailVerdicts, detailLoads, facts, refusedAtStart, wouldAtStart, sampler.Unavailable, reasons, plan);
            LoadTestExit exit = LoadTestExits.Decide(anyRunFailed, written, plan.Outcome, reasons.Count);
            string summary = LoadTestSummary.Build(options, facts, plan, runs, planned, reasons, exit, Path.GetFullPath(options.OutPath));
            foreach (string line in summary.Split('\n'))
                Say(line);
            TryWrite(options.OutPath + ".summary.txt", summary);
            Quit(exit);
        }

        private IEnumerator OneRun(PlannedRun pr, RunRecorder rec)
        {
            int target = pr.Load;
            ticking = true;
            // ramp: bots are added at a steady rate over -ramp seconds
            double rate = options.RampSeconds > 0 ? target / options.RampSeconds : double.PositiveInfinity;
            double owed = 0;
            int consecutiveFailures = 0;
            double rampStart = Time.unscaledTimeAsDouble;
            while (bots.Count < target)
            {
                double dt = Time.unscaledDeltaTime;
                owed += double.IsInfinity(rate) ? target : rate * dt;
                int n = (int)Math.Min(owed, target - bots.Count);
                owed -= n;
                for (int i = 0; i < n; i++)
                {
                    if (bots.SpawnOne(out string why))
                        consecutiveFailures = 0;
                    else
                    {
                        rec.Bots.SpawnFailures++;
                        if (++consecutiveFailures >= 5)
                        {
                            rec.Fail("could not spawn bots (" + bots.Count + " of " + target + "): " + why);
                            break;
                        }
                    }
                }
                if (consecutiveFailures >= 5)
                    break;
                if (Time.unscaledTimeAsDouble - rampStart > options.RampSeconds + RunRecorder.RampSlackSeconds)
                {
                    rec.Fail("the ramp did not reach " + target + " bots within " + (options.RampSeconds + RunRecorder.RampSlackSeconds).ToString("0", CultureInfo.InvariantCulture) + " s (" + bots.Count + " alive)");
                    break;
                }
                yield return null;
            }
            if (options.RampSeconds > 0)
                yield return Wait(Math.Max(0.0, options.RampSeconds - (Time.unscaledTimeAsDouble - rampStart)));

            // steady state: the only measured phase
            double steadyStart = Time.unscaledTimeAsDouble;
            rec.BeginSteady(steadyStart);
            rec.Bots.BotsAtSteadyStart = bots.Count;
            recording = true;
            while (Time.unscaledTimeAsDouble - steadyStart < options.DurationSeconds)
                yield return null;
            recording = false;
            rec.EndSteady(Time.unscaledTimeAsDouble);
            rec.Bots.BotsAtSteadyEnd = bots.Count;
            if (bots.Count < (int)Math.Ceiling(target * RunRecorder.MinAliveFraction))
                rec.Fail("only " + bots.Count + " of " + target + " bots were alive at the end of the steady phase");
            else if (rec.Bots.BotsAtSteadyStart < (int)Math.Ceiling(target * RunRecorder.MinAliveFraction))
                rec.Fail("only " + rec.Bots.BotsAtSteadyStart + " of " + target + " bots were alive at the start of the steady phase");

            // teardown: every bot is removed and nothing may be left behind
            bots.DespawnAll();
            double tearStart = Time.unscaledTimeAsDouble;
            string leak = bots.LeakReport();
            while (leak.Length > 0 && Time.unscaledTimeAsDouble - tearStart < TeardownTimeoutSeconds)
            {
                yield return null;
                leak = bots.LeakReport();
            }
            ticking = false;
            if (leak.Length > 0)
                rec.Fail("leak after teardown: " + leak);
            yield return Wait(SettleSeconds);
        }

        private static IEnumerator Wait(double seconds)
        {
            double until = Time.unscaledTimeAsDouble + seconds;
            while (Time.unscaledTimeAsDouble < until)
                yield return null;
        }

        // ------------------------------------------------------------------ facts of the machine

        private SessionFacts MakeFacts(double calibrationMs, int tickRate, string sloSource)
        {
            var f = new SessionFacts
            {
                ReportId = "lt-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + "-s" + options.Seed.ToString(CultureInfo.InvariantCulture),
                BuildId = LoadTestBuildId.Current(Application.version),
                GameVersion = Ascii(Application.version, 40),
                ProtocolVersion = 0, // the report schema has the field for the cluster link; the kit has no link, so it says 0
                CalibrationMs = calibrationMs,
                UnityVersion = Ascii(Application.unityVersion, 40),
                TickRate = tickRate,
                SloSource = sloSource,
                BotsBaseline = CombatEntity.Players.Count,
            };
#if ENABLE_IL2CPP
            string backend = "IL2CPP";
#else
            string backend = "Mono";
#endif
            f.Environment = new EnvironmentDescriptor
            {
                Os = Ascii(SystemInfo.operatingSystem, 100),
                CpuModel = Ascii(SystemInfo.processorType, 100),
                LogicalCores = SystemInfo.processorCount,
                RamMb = SystemInfo.systemMemorySize,
                UnityVersion = f.UnityVersion,
                ScriptingBackend = backend,
                DevelopmentBuild = Debug.isDebugBuild,
                MachineClass = options.MachineClass,
            };
            f.BuildKind = Debug.isDebugBuild ? "development" : "release";
            if (options.LoadAverage.HasValue)
            {
                f.LoadAverageAtStart = options.LoadAverage.Value;
                f.LoadAverageSource = "operator";
            }
            else if (TryReadLoadAverage(out double la))
            {
                f.LoadAverageAtStart = la;
                f.LoadAverageSource = "measured";
            }
            if (options.Container.HasValue)
            {
                f.Environment.ContainerOrVm = options.Container.Value;
                f.ContainerSource = "operator";
                if (!options.Container.Value && TryDetectContainer(out bool looksLikeOne) && looksLikeOne)
                {
                    f.ContainerSource = "operator-overrides-detection";
                    Say("WARNING: -container no overrides the detection: this machine LOOKS like a container or VM. The report says it is not; nothing checked that. A report from a container or VM is not a measurement of a dedicated machine.");
                }
            }
            else if (TryDetectContainer(out bool isContainer))
            {
                f.Environment.ContainerOrVm = isContainer;
                f.ContainerSource = "detected";
            }
            else
            {
                f.Environment.ContainerOrVm = true; // cannot be told: assume the worst (a shared machine never validates a dedicated class)
                f.ContainerSource = "assumed";
            }
            return f;
        }

        private static bool TryReadLoadAverage(out double value)
        {
            value = -1;
            try
            {
                if (!File.Exists("/proc/loadavg"))
                    return false;
                string[] parts = File.ReadAllText("/proc/loadavg").Split(' ');
                return parts.Length > 0 && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out value) && value >= 0;
            }
            catch (Exception)
            {
                value = -1;
                return false;
            }
        }

        // Linux only: a container marker, or a hypervisor flag in the CPU flags. Anything else cannot be told here (the operator says -container yes|no).
        private static bool TryDetectContainer(out bool isContainer)
        {
            isContainer = false;
            try
            {
                if (!File.Exists("/proc/cpuinfo"))
                    return false;
                if (File.Exists("/.dockerenv"))
                {
                    isContainer = true;
                    return true;
                }
                if (File.Exists("/proc/1/cgroup"))
                {
                    string cg = File.ReadAllText("/proc/1/cgroup");
                    if (cg.Contains("docker") || cg.Contains("kubepods") || cg.Contains("containerd") || cg.Contains("lxc"))
                    {
                        isContainer = true;
                        return true;
                    }
                }
                string cpu = File.ReadAllText("/proc/cpuinfo");
                isContainer = cpu.Contains(" hypervisor");
                return true;
            }
            catch (Exception)
            {
                isContainer = false;
                return false;
            }
        }

        // ------------------------------------------------------------------ writing

        private bool WriteReport(LoadReport report, List<RunRecorder> details, List<List<LoadSloVerdict>> verdicts, List<double> loads, SessionFacts facts, long refusedAtStart, long wouldAtStart,
            IReadOnlyList<string> unavailable, IReadOnlyList<string> reasons, RampPlan plan)
        {
            try
            {
                string json = LoadReportJson.Write(report);
                if (!AtomicWrite(options.OutPath, json))
                    return false;
                // read it back: what is on disk must be the report that was judged
                LoadReportReadResult back = LoadReportJson.ReadFile(options.OutPath);
                if (!back.Ok || back.Report == null || back.Report.ComputeDigest() != report.ComputeDigest())
                {
                    Say("the report was written but did not read back identically: " + (back.Errors != null && back.Errors.Count > 0 ? back.Errors[0] : "digest differs"));
                    return false;
                }
                Say("report written and verified: " + Path.GetFullPath(options.OutPath) + " (digest " + report.ComputeDigest() + ")");
#if UNITY_EDITOR
                UnityEditor.EditorPrefs.SetString(LastReportKey, Path.GetFullPath(options.OutPath));
#endif
                // the sidecar: per-second samples, rendering counters, what could not be measured
                var w = new JsonWriter();
                w.BeginObject();
                w.Name("schema").Number(1L);
                w.Name("reportId").String(report.ReportId);
                w.Name("reportDigest").String(report.ComputeDigest());
                w.Name("kit").BeginObject();
                w.Name("profile").String(LoadProfiles.Text(options.Profile));
                w.Name("bots").Number((long)options.Bots);
                w.Name("seed").Number((long)options.Seed);
                w.Name("rampSeconds").Number(options.RampSeconds);
                w.Name("steadySeconds").Number(options.DurationSeconds);
                w.Name("headlineRuns").Number((long)options.Runs);
                w.Name("botRadiusMetres").Number(options.BotRadius);
                w.Name("tickRate").Number((long)facts.TickRate);
                w.Name("objectives").String(facts.SloSource);
                w.Name("buildKind").String(facts.BuildKind);
                w.Name("loadAverageSource").String(facts.LoadAverageSource);
                w.Name("containerSource").String(facts.ContainerSource);
                w.Name("rampOutcome").String(plan.Outcome.ToString());
                w.Name("rampExplanation").String(plan.Explanation);
                w.Name("statement").String("Server-side bots without a connection: network cost is NOT measured and real players cost more. A claim from this report is about these bots on this machine class and build only; it is a lower bound unless the ramp outcome says Known.");
                w.EndObject();
                w.Name("validatorReasons").BeginArray();
                foreach (string r in reasons)
                    w.String(r);
                w.EndArray();
                w.Name("unavailableCounters").BeginArray();
                foreach (string u in unavailable)
                    w.String(u);
                w.EndArray();
                w.Name("outputBudget").BeginObject();
                w.Name("note").String("NetPayloadBudget refusal counters since the session started (the only network numbers this repository keeps)");
                w.Name("refused").Number(NetPayloadBudget.Refused - refusedAtStart);
                w.Name("wouldRefuse").Number(NetPayloadBudget.WouldRefuse - wouldAtStart);
                w.EndObject();
                w.Name("runs").BeginArray();
                for (int i = 0; i < details.Count; i++)
                    details[i].WriteDetail(w, loads[i], verdicts[i]);
                w.EndArray();
                w.EndObject();
                TryWrite(options.OutPath + ".perf.json", w.ToString());
                return true;
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                Say("the report could not be written: " + e.GetType().Name + ": " + e.Message);
                return false;
            }
        }

        private bool AtomicWrite(string path, string text)
        {
            // SafeFileWriter creates a NEW temporary file next to the target (never following a pre-planted link), refuses a link, a directory or a device, and tells the full path
            if (!SafeFileWriter.TryResolve(path, out string full, out string why))
            {
                Say("will not write " + CapacityText.Clean(path, 120) + ": " + why);
                return false;
            }
            Say("writing " + full);
            if (!SafeFileWriter.TryWrite(path, text, out _, out why))
            {
                Say(why);
                return false;
            }
            return true;
        }

        private void TryWrite(string path, string text)
        {
            try
            {
                AtomicWrite(path, text);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[LoadTest] could not write " + path + ": " + e.GetType().Name);
            }
        }

        // ------------------------------------------------------------------ end

        private void Say(string line)
        {
            if (log.Count < 2000)
                log.Add(line);
            Debug.Log("[LoadTest] " + line);
        }

        private void Quit(LoadTestExit code)
        {
            if (finished)
                return;
            finished = true;
            ticking = false;
            recording = false;
            try
            {
                if (bots != null && bots.Count > 0)
                    bots.DespawnAll();
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
            Say("finished with exit code " + (int)code + " (" + code + ")");
#if UNITY_EDITOR
            // in the Editor Quit only ends play mode: the exit code is NOT delivered to a calling script, and a batchmode Editor run (executeMethod) keeps running. Read the summary instead, or run a standalone server build for an exit code.
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit((int)code); // honoured by standalone players
#endif
        }

        private void OnDestroy()
        {
            sampler?.Dispose();
        }

        private static string Ascii(string s, int max)
        {
            if (string.IsNullOrEmpty(s))
                return "unknown";
            var sb = new StringBuilder();
            foreach (char c in s)
            {
                if (sb.Length >= max)
                    break;
                sb.Append(c < ' ' || c > '~' ? '?' : c);
            }
            string r = sb.ToString().Trim();
            return r.Length == 0 ? "unknown" : r;
        }
    }
}
#endif
