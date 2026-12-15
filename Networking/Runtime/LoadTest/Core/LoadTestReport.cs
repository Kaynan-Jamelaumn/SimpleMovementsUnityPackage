#if SM_LOADTEST
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using GameNet.Capacity;

namespace GameNet.LoadTest
{
    /// <summary>
    /// How a headless load test ends (the process exit code). 0 means the whole chain worked AND the report would be accepted by the validator; every other code says which link broke. The numbers are chosen to stay clear of the
    /// codes the game already uses (2 configuration, and the cluster codes 3 to 5).
    /// </summary>
    public enum LoadTestExit
    {
        /// <summary>The session finished, the report is written and the validator accepts it for the machine class it names.</summary>
        Ok = 0,
        /// <summary>The session finished and the report is written, but the validator REFUSES it (the reasons are printed): the numbers exist, they cannot be applied.</summary>
        ReportRefused = 10,
        /// <summary>Even the smallest step broke an objective (or proved nothing): no load is shown to hold, nothing is claimed.</summary>
        NothingHolds = 11,
        /// <summary>A run failed (bots could not be spawned, an exception, a leak after teardown): the report, if written, is flagged.</summary>
        RunFailed = 12,
        /// <summary>The command line is wrong or the slo file is unusable: nothing ran.</summary>
        BadArguments = 13,
        /// <summary>The server did not come up (or its world did not load, or it has no player prefab) in time: nothing ran.</summary>
        ServerNotReady = 14,
        /// <summary>The report could not be written to the requested path.</summary>
        ReportNotWritten = 15,
    }

    public static class LoadTestExits
    {
        /// <summary>The exit code for a finished session. A failed run beats everything; then an unwritable report; then no claim; then a refusal.</summary>
        public static LoadTestExit Decide(bool anyRunFailed, bool reportWritten, RampOutcome outcome, int validatorReasons)
        {
            if (anyRunFailed)
                return LoadTestExit.RunFailed;
            if (!reportWritten)
                return LoadTestExit.ReportNotWritten;
            if (outcome == RampOutcome.NothingHolds)
                return LoadTestExit.NothingHolds;
            return validatorReasons > 0 ? LoadTestExit.ReportRefused : LoadTestExit.Ok;
        }
    }

    /// <summary>The facts of the session that are not run numbers.</summary>
    public sealed class SessionFacts
    {
        public string ReportId = "";
        public string BuildId = "";
        public string GameVersion = "";
        public int ProtocolVersion;
        public EnvironmentDescriptor Environment = new EnvironmentDescriptor();
        public double CalibrationMs;
        public double LoadAverageAtStart = -1;
        /// <summary>"measured" (read from the operating system), "operator" (-loadavg) or "unavailable".</summary>
        public string LoadAverageSource = "unavailable";
        /// <summary>"detected", "operator" or "assumed" (could not be told, so it is assumed to be a container or VM).</summary>
        public string ContainerSource = "assumed";
        public string UnityVersion = "";
        public string BuildKind = "";
        public int TickRate;
        public int BotsBaseline;
        public string SloSource = "";
        /// <summary>Application.targetFrameRate (0 = not recorded, -1 = Unity's "no cap") and QualitySettings.vSyncCount at the start of the session.</summary>
        public int TargetFrameRate;
        public int VSyncCount;
        /// <summary>SHA-256 hex of the objective set ("" = not recorded), see <see cref="LoadTestSlo.Digest"/>.</summary>
        public string ObjectivesDigest = "";
    }

    public static class LoadReportBuilder
    {
        private static string Cut(string s, int max) => string.IsNullOrEmpty(s) ? "" : CapacityText.Clean(s, max - 3);

        /// <summary>
        /// Puts the session together as a <see cref="LoadReport"/> (schema 1). The generator share of the report is the WORST run's (the validator wants the generator never to have eaten the machine). The claim is the plan's: a lower bound or a known
        /// bound, for the unit of the profile at scope node. No claim is written when the plan found no load that holds.
        /// A run that was INVALID and lies ABOVE the claimed load (the ramp stopped there because the generator starved) is a limit of the kit, not part of the claim: it stays in the sidecar, not in the report, and its generator share does not count
        /// (otherwise the documented "the claim is the largest step that held" path would always end in a refused report). An invalid or failed run AT or BELOW the claim stays and the report is refused.
        /// </summary>
        public static LoadReport Build(SessionFacts f, LoadProfile profile, IReadOnlyList<LoadRun> runs, IReadOnlyList<double> generatorShares, RampPlan plan)
        {
            var report = new LoadReport
            {
                ReportId = f.ReportId,
                BuildId = f.BuildId,
                GameVersion = f.GameVersion ?? "",
                ProtocolVersion = f.ProtocolVersion,
                Environment = f.Environment,
                CalibrationMs = f.CalibrationMs,
                LoadAverageAtStart = f.LoadAverageAtStart,
                Tool = LoadReport.ToolCapacityKit,
                TickRate = f.TickRate,
                TargetFrameRate = f.TargetFrameRate,
                VSyncCount = f.VSyncCount,
                ObjectivesSource = Cut(f.SloSource, LoadReport.MaxTextChars),
                ObjectivesDigest = f.ObjectivesDigest ?? "",
                ContainerSource = f.ContainerSource ?? "",
                LoadAverageSource = f.LoadAverageSource ?? "",
            };
            double claimLoad = plan != null && plan.ClaimLoad > 0 ? plan.ClaimLoad : -1;
            var excluded = new HashSet<int>();
            if (runs != null)
                for (int i = 0; i < runs.Count; i++)
                {
                    LoadRun r = runs[i];
                    if (claimLoad > 0 && r.Invalid && r.Failures.Count == 0 && r.Load > claimLoad)
                    {
                        excluded.Add(i); // the generator gave out above the claim: a limit of the kit, kept in the sidecar only
                        continue;
                    }
                    if (report.Runs.Count < LoadReport.MaxRuns)
                        report.Runs.Add(r);
                }
            double worst = 0;
            if (generatorShares != null)
                for (int i = 0; i < generatorShares.Count; i++)
                    if (!excluded.Contains(i) && generatorShares[i] > worst)
                        worst = generatorShares[i];
            report.GeneratorCpuShare = Math.Min(1.0, Math.Max(0.0, worst));
            if (plan != null && plan.ClaimLoad > 0)
                report.Claims.Add(new LoadClaim { Unit = LoadProfiles.UnitOf(profile), Scope = CapacityScope.Node, Value = plan.ClaimLoad, Bound = plan.Bound, Profile = LoadProfiles.ReportId(profile) });
            return report;
        }
    }

    /// <summary>The human summary printed at the end of a session. It says what held, the first objective that broke, whether the knee was found, what the validator says and what the kit did NOT measure.</summary>
    public static class LoadTestSummary
    {
        public static string Build(LoadTestOptions o, SessionFacts f, RampPlan plan, IReadOnlyList<LoadRun> runs, IReadOnlyList<PlannedRun> plans, IReadOnlyList<string> validatorReasons, LoadTestExit exit, string reportPath)
        {
            var sb = new StringBuilder();
            sb.Append("=== Capacity kit: ").Append(LoadProfiles.Text(o.Profile)).Append(", ").Append(o.Bots.ToString(CultureInfo.InvariantCulture)).Append(" bots (seed ").Append(o.Seed.ToString(CultureInfo.InvariantCulture)).Append(") ===\n");
            sb.Append("machine class: ").Append(string.IsNullOrEmpty(f.Environment.MachineClass) ? "(none given)" : f.Environment.MachineClass)
                .Append("; build ").Append(f.BuildId).Append(LoadTestBuildId.IsUsable(f.BuildId) ? "" : " (NOT A USABLE BUILD ID: " + LoadTestBuildId.Explain(f.BuildId) + ")").Append("; Unity ").Append(f.UnityVersion).Append(" ").Append(f.Environment.ScriptingBackend).Append(f.Environment.DevelopmentBuild ? " (development build)" : " (release build)").Append('\n');
            sb.Append("calibration: this machine ran the fixed loop in ").Append(Num(f.CalibrationMs)).Append(" ms; load average at start ").Append(f.LoadAverageAtStart < 0 ? "not measured" : Num(f.LoadAverageAtStart) + " (" + f.LoadAverageSource + ")")
                .Append("; container or VM: ").Append(f.Environment.ContainerOrVm ? "yes" : "no").Append(" (").Append(f.ContainerSource).Append(")\n");
            sb.Append("objectives: ").Append(string.IsNullOrEmpty(f.SloSource) ? "(none)" : f.SloSource).Append('\n');
            sb.Append("tick rate ").Append(f.TickRate.ToString(CultureInfo.InvariantCulture)).Append(" Hz, frame cap ").Append(f.TargetFrameRate == 0 ? "not recorded" : f.TargetFrameRate.ToString(CultureInfo.InvariantCulture) + " fps").Append(", vSync ").Append(f.VSyncCount.ToString(CultureInfo.InvariantCulture))
                .Append(f.TargetFrameRate != 0 && (f.TargetFrameRate != f.TickRate || f.VSyncCount != 0) ? " (THE FRAME CAP IS NOT THE TICK RATE: the frame cadence is not the tick, the report will be refused)" : "")
                .Append(". Frame times are the wall-clock time between main-thread frames (steady phase only).\n");
            if (f.ContainerSource == "operator" && f.Environment.ContainerOrVm == false)
                sb.Append("note: the operator said this is NOT a container or VM (-container no); nothing here checked it. A report from a container or VM is not a measurement of a dedicated machine.\n");
            sb.Append('\n');

            sb.Append("Runs (load = ").Append(LoadProfiles.UnitOf(o.Profile) == CapacityUnit.Runs ? "concurrent dungeon runs, one bot each" : "bots").Append("):\n");
            string firstBroken = "";
            int firstBrokenLoad = -1;
            if (runs != null)
                for (int i = 0; i < runs.Count; i++)
                {
                    LoadRun r = runs[i];
                    string role = plans != null && i < plans.Count && plans[i].Role == PlanRole.Confirm ? "repeat" : "step";
                    string failing = "";
                    int passes = 0, noData = 0;
                    foreach (LoadSloVerdict v in r.Verdicts)
                    {
                        if (v.Outcome == LoadVerdictOutcome.Fail && failing.Length == 0)
                            failing = v.Id;
                        else if (v.Outcome == LoadVerdictOutcome.Pass)
                            passes++;
                        else if (v.Outcome == LoadVerdictOutcome.NoData)
                            noData++;
                    }
                    if (failing.Length > 0 && firstBroken.Length == 0)
                    {
                        firstBroken = failing;
                        firstBrokenLoad = (int)r.Load;
                    }
                    sb.Append("  #").Append((i + 1).ToString(CultureInfo.InvariantCulture)).Append(' ').Append(role).Append(" at ").Append(Num(r.Load)).Append(": frame p50 ").Append(Num(r.Tick.P50Ms)).Append(" / p95 ").Append(Num(r.Tick.P95Ms))
                        .Append(" / p99 ").Append(Num(r.Tick.P99Ms)).Append(" / max ").Append(Num(r.Tick.MaxMs)).Append(" ms over ").Append(Num(r.DurationSeconds)).Append(" s; objectives: ").Append(passes.ToString(CultureInfo.InvariantCulture)).Append(" held");
                    if (failing.Length > 0)
                        sb.Append(", BROKE ").Append(failing);
                    if (noData > 0)
                        sb.Append(", ").Append(noData.ToString(CultureInfo.InvariantCulture)).Append(" no data");
                    if (r.Invalid)
                        sb.Append(" [INVALID: ").Append(r.InvalidReason).Append(']');
                    foreach (string fail in r.Failures)
                        sb.Append(" [FAILED: ").Append(fail).Append(']');
                    sb.Append('\n');
                }

            sb.Append('\n');
            sb.Append("What held: ");
            if (plan.ClaimLoad > 0)
                sb.Append(plan.ClaimLoad.ToString(CultureInfo.InvariantCulture)).Append(LoadProfiles.UnitOf(o.Profile) == CapacityUnit.Runs ? " concurrent runs" : " bots").Append(" on this machine class, with the objectives above. \"Holds\" means the frames still kept their cadence: the server was not yet saturated at this load. NO HEADROOM was measured (the only margin is the capacity governor's default of ")
                    .Append(Num(CapacityGovernor.DefaultMarginFraction * 100)).Append(" %, a policy number).\n");
            else
                sb.Append("nothing: no load is shown to hold.\n");
            if (firstBroken.Length > 0)
                sb.Append("The first objective that broke: ").Append(firstBroken).Append(" at ").Append(firstBrokenLoad.ToString(CultureInfo.InvariantCulture)).Append(".\n");
            else
                sb.Append("No objective broke in any run.\n");
            sb.Append("Ramp: ").Append(plan.Explanation).Append('\n');
            if (plan.Outcome == RampOutcome.Known)
                sb.Append("The claim is marked KNOWN: an objective broke above it and held again at it.\n");
            else
                sb.Append("This is a LOWER BOUND unless the knee was found: the claim says \"holds at least this much\", not \"this is the limit\". The knee was NOT found in this session.\n");

            sb.Append('\n');
            if (validatorReasons == null || validatorReasons.Count == 0)
                sb.Append("Validator: VALID for machine class '").Append(f.Environment.MachineClass).Append("' (policy numbers: at least ").Append(LoadReportValidator.MinRuns.ToString(CultureInfo.InvariantCulture)).Append(" headline runs, CV <= ")
                    .Append(Num(LoadReportValidator.MaxCoefficientOfVariation * 100)).Append(" %, runs >= ").Append(Num(LoadReportValidator.MinRunDurationSeconds)).Append(" s). It may be applied to the capacity file by an operator.\n");
            else
            {
                sb.Append("Validator: the report is REFUSED (it cannot change any limit):\n");
                foreach (string reason in validatorReasons)
                    sb.Append("  - ").Append(reason).Append('\n');
            }

            sb.Append('\n');
            sb.Append("What this does NOT say:\n");
            sb.Append("  - The bots are server-side players without a connection: nothing was serialised or sent to them, so NETWORK COST WAS NOT MEASURED (bandwidth fields in the report are 0 and mean \"not measured\"). Real players cost more than these bots, so ");
            sb.Append("a claim from bots overstates what real players would hold; test with real clients before you trust it.\n");
            sb.Append("  - The server also builds per-owner state snapshots (inventory, injuries, runes, ability slots) for every real player; a bot has no owner and never costs that work (see the README).\n");
            sb.Append("  - It says nothing about any other machine class, build, scene content or player behaviour than the ones named above.\n");
            if (f.Environment.DevelopmentBuild)
                sb.Append("  - This was a DEVELOPMENT build (or the Editor): slower than a release build; the numbers are for that build only.\n");
            sb.Append("Exit code ").Append(((int)exit).ToString(CultureInfo.InvariantCulture)).Append(" (").Append(exit).Append("); report: ").Append(reportPath).Append('\n');
            return sb.ToString();
        }

        private static string Num(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
    }
}
#endif
