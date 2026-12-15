using System;
using System.Collections.Generic;
using System.Globalization;

namespace GameNet.Capacity
{
    /// <summary>The machine class a claim is about: the operator's label, and whether that class is a DEDICATED machine (a container or a virtual machine on shared hardware then never counts).</summary>
    public sealed class MachineClassSpec
    {
        public string Label { get; }
        public bool RequiresDedicatedMachine { get; }

        public MachineClassSpec(string label, bool requiresDedicatedMachine)
        {
            Label = label ?? "";
            RequiresDedicatedMachine = requiresDedicatedMachine;
        }

        /// <summary>A class of dedicated machines: a report measured in a container or VM does not count.</summary>
        public static MachineClassSpec Dedicated(string label) => new MachineClassSpec(label, true);

        /// <summary>A class that is itself shared or virtual (a cloud instance, say): a container or VM flag in the report is allowed, but the label must still match exactly.</summary>
        public static MachineClassSpec Shared(string label) => new MachineClassSpec(label, false);

        public override string ToString() => Label + (RequiresDedicatedMachine ? " (dedicated)" : " (shared)");
    }

    /// <summary>Optional extra conditions of a validation.</summary>
    public sealed class ValidationOptions
    {
        /// <summary>When set to <see cref="BoundKind.Known"/>, a claim that is only a lower bound is refused (the caller wants to state a KNEE, not a floor).</summary>
        public BoundKind? RequiredBound { get; set; }

        /// <summary>The calibration (ms, <see cref="CalibrationBenchmark.Run()"/>) of the machine that will RUN the game now; 0 = not checked. When it is more than <see cref="LoadReportValidator.MaxCalibrationSlowdown"/> times the report's, the report does not describe this machine.</summary>
        public double CurrentCalibrationMs { get; set; }
    }

    /// <summary>Stable codes of the reasons <see cref="LoadReportValidator"/> gives. A reason reads "code: sentence".</summary>
    public static class ReportReasons
    {
        public const string Schema = "schema";
        public const string ReportId = "report_id";
        public const string BuildId = "build_id";
        public const string Environment = "environment";
        public const string Calibration = "calibration";
        public const string CalibrationDrift = "calibration_drift";
        public const string Runs = "runs";
        public const string HeadlineRuns = "headline_runs";
        public const string Cv = "cv";
        public const string GeneratorCpu = "generator_cpu";
        public const string LoadAverage = "load_average";
        public const string MachineClass = "machine_class";
        public const string RunFlagged = "run_flagged";
        public const string Bound = "bound";
        public const string Numbers = "numbers";
        public const string Duration = "duration";
        public const string Container = "container";
        public const string Claims = "claims";
        public const string Headline = "headline";
        public const string Tool = "tool";
        public const string TickRate = "tick_rate";
        public const string FrameCap = "frame_cap";
        public const string TickCadence = "tick_cadence";
        public const string Objectives = "objectives";
        public const string ClaimCeiling = "claim_ceiling";

        public static bool Has(IReadOnlyList<string> reasons, string code)
        {
            if (reasons == null)
                return false;
            for (int i = 0; i < reasons.Count; i++)
                if (reasons[i].StartsWith(code + ":", StringComparison.Ordinal))
                    return true;
            return false;
        }
    }

    /// <summary>
    /// Decides whether a <see cref="LoadReport"/> may be believed. <c>Validate</c> returns the list of reasons it may NOT; an EMPTY list means VALID. An invalid report never counts: nothing may be derived from it.
    /// <para>HONEST STATEMENT. A report that passes says exactly this: on the machine class named in it, with the build named in it, in a session that was quiet enough (the policy numbers below), the headline load was held at least
    /// <see cref="MinRuns"/> times, every run was complete and no run failed, the objectives of slo.json held in the headline runs, and the headline tick time was repeatable. It says nothing about any other machine class, any other build,
    /// a different mix of players than the load profile, a longer time than the runs lasted, or a network the bots did not use. A <c>lower</c> bound means "it held at least this much"; only a <c>known</c> claim (a run above the value
    /// breached an objective) says where it stops, and even then only for that profile. A VALID report is evidence, never a promise, and NOT a capacity guarantee. A number measured in a container or a hub-only (.NET) tool is a measurement of THAT, never of
    /// the Unity game server: for node and run scoped claims the validator requires a real Unity version and scripting backend and refuses a report written by the hub load generator (tool <c>loadsim</c>).
    /// A report of the capacity kit must also say the tick rate and the objectives that judged it, its frame cap must be the tick rate, and its headline runs must have kept the tick: the validator compares the recorded frame times with the recorded tick interval,
    /// so an objective file that was too lax cannot make a server that misses its tick "hold".</para>
    /// <para>Every constant below marked POLICY is a policy number: somebody chose it as a reasonable gate, it is not a measurement and it can be argued with. A change of one is a change of policy, to be written in the documents.</para>
    /// </summary>
    public static class LoadReportValidator
    {
        /// <summary>POLICY number, not a measurement: at least this many headline runs (the repetitions at the claimed load).</summary>
        public const int MinRuns = 3;

        /// <summary>POLICY number, not a measurement: the coefficient of variation (sample standard deviation / mean) of the headline runs' tick p99 may not exceed 15 %. Above it the number is too noisy to repeat.</summary>
        public const double MaxCoefficientOfVariation = 0.15;

        /// <summary>POLICY number, not a measurement: the load generator may use at most 70 % of the CPU budget. A generator that eats the machine is measuring itself.</summary>
        public const double MaxGeneratorCpuShare = 0.70;

        /// <summary>POLICY number, not a measurement: the load average at the start may be at most this fraction of the logical cores (cores / 2). A busy machine measures its other work.</summary>
        public const double MaxLoadAveragePerCore = 0.5;

        /// <summary>POLICY number, not a measurement: every run lasts at least this many seconds (a shorter run does not show warm-up, GC or memory growth).</summary>
        public const double MinRunDurationSeconds = 60;

        /// <summary>POLICY number, not a measurement: when the machine now needs more than this multiple of the calibration time of the report's machine, the report does not describe it.</summary>
        public const double MaxCalibrationSlowdown = 1.25;

        /// <summary>The build id the kit falls back to when nothing names the build (no <c>SM_BUILD_ID</c>, no usable version). It is the SAME for every code state, so a report that carries it proves nothing about the build: refused.</summary>
        public const string UnversionedBuildId = "unversioned";

        /// <summary>POLICY number, not a measurement: the largest claimed load that is accepted (twice the capacity kit's largest bot count of 2000). A claim above it is a typo or a forgery, not a measurement.</summary>
        public const double MaxPlausibleClaim = 4000;

        /// <summary>POLICY number, not a measurement: in a headline run the frame p99 may be at most this multiple of the tick interval. A server whose frames are later than that is not keeping its tick, whatever an objective file said (the built-in objective is 1.25).</summary>
        public const double MaxHeadlineP99TickFactor = 1.5;

        /// <summary>POLICY number, not a measurement: in a headline run the median frame may be at most this multiple of the tick interval (the built-in objective is 1.10).</summary>
        public const double MaxHeadlineP50TickFactor = 1.25;

        public static IReadOnlyList<string> Validate(LoadReport report, string expectedBuildId, string targetClass) =>
            Validate(report, expectedBuildId, MachineClassSpec.Dedicated(targetClass), null);

        public static IReadOnlyList<string> Validate(LoadReport report, string expectedBuildId, MachineClassSpec target) =>
            Validate(report, expectedBuildId, target, null);

        /// <summary>The reasons the report is invalid (empty = VALID). A null report is invalid. Never throws.</summary>
        public static IReadOnlyList<string> Validate(LoadReport report, string expectedBuildId, MachineClassSpec target, ValidationOptions options)
        {
            if (report == null)
                return new[] { ReportReasons.Schema + ": there is no report" };
            var problems = new List<string>();
            LoadReportSummary s;
            try
            {
                s = LoadReportSummary.From(report, problems);
            }
            catch (Exception e)
            {
                return new[] { ReportReasons.Numbers + ": the report could not be examined (" + e.GetType().Name + ")" };
            }
            var reasons = new List<string>();
            for (int i = 0; i < problems.Count; i++)
                reasons.Add(ReportReasons.Numbers + ": " + problems[i]);
            AddSummaryReasons(s, expectedBuildId, target, options, reasons);
            return reasons;
        }

        /// <summary>Judges a summary (what a capacity file stores) by the same rules as a report. The digest is NOT checked here (see <see cref="LoadReportSummary.DigestMatches"/> and <see cref="CapacityFile"/>).</summary>
        public static IReadOnlyList<string> ValidateSummary(LoadReportSummary summary, string expectedBuildId, MachineClassSpec target, ValidationOptions options = null)
        {
            if (summary == null)
                return new[] { ReportReasons.Schema + ": there is no report summary" };
            var reasons = new List<string>();
            if (summary.BadNumbers > 0)
                reasons.Add(ReportReasons.Numbers + ": the report had " + summary.BadNumbers.ToString(CultureInfo.InvariantCulture) + " bad numbers or texts");
            AddSummaryReasons(summary, expectedBuildId, target, options, reasons);
            return reasons;
        }

        public static bool IsValid(LoadReport report, string expectedBuildId, MachineClassSpec target, ValidationOptions options = null) =>
            Validate(report, expectedBuildId, target, options).Count == 0;

        /// <summary>A Unity editor version: major.minor.patch then a release letter and number (6000.0.23f1, 2022.3.10f1, 6000.0.0a1), optionally followed by more letter-number groups (a revision such as c1). Anything else is not a Unity version.</summary>
        public static bool IsUnityVersion(string v)
        {
            if (string.IsNullOrEmpty(v) || v.Length > 32)
                return false;
            int i = 0;
            for (int part = 0; part < 3; part++)
            {
                int start = i;
                while (i < v.Length && v[i] >= '0' && v[i] <= '9')
                    i++;
                if (i == start || i - start > 5)
                    return false;
                if (part < 2)
                {
                    if (i >= v.Length || v[i] != '.')
                        return false;
                    i++;
                }
            }
            int groups = 0;
            while (i < v.Length)
            {
                if (!((v[i] >= 'a' && v[i] <= 'z') || (v[i] >= 'A' && v[i] <= 'Z')))
                    return false;
                i++;
                int start = i;
                while (i < v.Length && v[i] >= '0' && v[i] <= '9')
                    i++;
                if (i == start || i - start > 4)
                    return false;
                groups++;
            }
            return groups >= 1;
        }

        /// <summary>The two scripting backends of a Unity player.</summary>
        public static bool IsScriptingBackend(string v) => string.Equals(v, "Mono", StringComparison.Ordinal) || string.Equals(v, "IL2CPP", StringComparison.Ordinal);

        private static void AddSummaryReasons(LoadReportSummary s, string expectedBuildId, MachineClassSpec target, ValidationOptions options, List<string> reasons)
        {
            if (s.Schema != LoadReport.CurrentSchema)
                reasons.Add(ReportReasons.Schema + ": schema version " + s.Schema.ToString(CultureInfo.InvariantCulture) + " is not the supported version " + LoadReport.CurrentSchema.ToString(CultureInfo.InvariantCulture));
            if (!CapacityText.IsLabel(s.ReportId, LoadReport.MaxIdChars))
                reasons.Add(ReportReasons.ReportId + ": the report id is blank or not a printable ASCII label");

            if (string.IsNullOrWhiteSpace(s.BuildId))
                reasons.Add(ReportReasons.BuildId + ": the report names no build");
            else if (string.IsNullOrWhiteSpace(expectedBuildId))
                reasons.Add(ReportReasons.BuildId + ": no expected build id was given, so it cannot be known whether the report is about this build");
            else if (string.Equals(s.BuildId, UnversionedBuildId, StringComparison.Ordinal) || string.Equals(expectedBuildId, UnversionedBuildId, StringComparison.Ordinal))
                reasons.Add(ReportReasons.BuildId + ": the build id is '" + UnversionedBuildId + "' (nothing names this build: no SM_BUILD_ID, no usable version), so every code state has the same id and the report would be 'about this build' for every build: set SM_BUILD_ID (for example to the git commit)");
            else if (!string.Equals(s.BuildId, expectedBuildId, StringComparison.Ordinal))
                reasons.Add(ReportReasons.BuildId + ": the report was measured on build '" + CapacityText.Clean(s.BuildId, 40) + "', this is build '" + CapacityText.Clean(expectedBuildId, 40) + "'");

            EnvironmentDescriptor e = s.Environment ?? new EnvironmentDescriptor();
            List<ClaimSummary> claims = s.Claims ?? new List<ClaimSummary>();
            bool needsUnity = false;
            foreach (ClaimSummary c in claims)
                if (c.Scope != CapacityScope.Hub)
                    needsUnity = true;
            var missing = new List<string>();
            if (string.IsNullOrWhiteSpace(e.Os))
                missing.Add("os");
            if (string.IsNullOrWhiteSpace(e.CpuModel))
                missing.Add("cpuModel");
            if (e.LogicalCores < 1)
                missing.Add("logicalCores");
            if (e.RamMb < 1)
                missing.Add("ramMb");
            if (string.IsNullOrWhiteSpace(e.MachineClass))
                missing.Add("machineClass");
            if (needsUnity && string.IsNullOrWhiteSpace(e.UnityVersion))
                missing.Add("unityVersion");
            if (needsUnity && string.IsNullOrWhiteSpace(e.ScriptingBackend))
                missing.Add("scriptingBackend");
            if (needsUnity && !string.IsNullOrWhiteSpace(e.UnityVersion) && !IsUnityVersion(e.UnityVersion))
                reasons.Add(ReportReasons.Environment + ": '" + CapacityText.Clean(e.UnityVersion, 30) + "' is not a Unity version (like 6000.0.23f1): a node or run claim is a Unity server number");
            if (needsUnity && !string.IsNullOrWhiteSpace(e.ScriptingBackend) && !IsScriptingBackend(e.ScriptingBackend))
                reasons.Add(ReportReasons.Environment + ": '" + CapacityText.Clean(e.ScriptingBackend, 30) + "' is not a Unity scripting backend (Mono or IL2CPP): a node or run claim is a Unity server number");
            if (needsUnity && string.Equals(s.Tool, LoadReport.ToolLoadSim, StringComparison.Ordinal))
                reasons.Add(ReportReasons.Tool + ": the report was written by the hub load generator (" + LoadReport.ToolLoadSim + "), whose numbers are about the hub and never about a Unity game node: it cannot carry a node or run claim");
            if (missing.Count > 0)
                reasons.Add(ReportReasons.Environment + ": the environment descriptor is missing or blank: " + string.Join(", ", missing.ToArray()) + (needsUnity ? " (a node or run claim is a Unity server number: the Unity fields are required)" : ""));

            if (!(s.CalibrationMs > 0) || !CapacityText.IsFinite(s.CalibrationMs))
                reasons.Add(ReportReasons.Calibration + ": the calibration time is missing or zero, so this machine cannot be compared with any other");
            else if (s.CalibrationMs < CalibrationBenchmark.FloorMilliseconds)
                reasons.Add(ReportReasons.Calibration + ": the calibration time of " + CapacityText.Num(s.CalibrationMs) + " ms is below the floor of the benchmark itself (" + CapacityText.Num(CalibrationBenchmark.FloorMilliseconds) + " ms): it did not come from it");
            else if (options != null && options.CurrentCalibrationMs > 0 && CapacityText.IsFinite(options.CurrentCalibrationMs) && options.CurrentCalibrationMs > s.CalibrationMs * MaxCalibrationSlowdown)
                reasons.Add(ReportReasons.CalibrationDrift + ": this machine ran the calibration loop in " + CapacityText.Num(options.CurrentCalibrationMs) + " ms, the report's machine in " + CapacityText.Num(s.CalibrationMs)
                    + " ms (more than " + CapacityText.Num(MaxCalibrationSlowdown) + " times slower: policy number)");

            if (s.RunCount < MinRuns)
                reasons.Add(ReportReasons.Runs + ": " + s.RunCount.ToString(CultureInfo.InvariantCulture) + " runs, at least " + MinRuns.ToString(CultureInfo.InvariantCulture) + " are required (policy number)");
            if (s.FlaggedRuns > 0)
                reasons.Add(ReportReasons.RunFlagged + ": " + s.FlaggedRuns.ToString(CultureInfo.InvariantCulture) + " run(s) are flagged invalid or have failures; an invalid run never counts");
            if (s.RunCount >= 1 && s.MinDurationSeconds < MinRunDurationSeconds)
                reasons.Add(ReportReasons.Duration + ": the shortest run lasted " + CapacityText.Num(s.MinDurationSeconds) + " s, at least " + CapacityText.Num(MinRunDurationSeconds) + " s are required (policy number)");

            if (!(s.GeneratorCpuShare >= 0 && s.GeneratorCpuShare <= 1))
                reasons.Add(ReportReasons.GeneratorCpu + ": the load generator's CPU share is missing or outside 0..1");
            else if (s.GeneratorCpuShare > MaxGeneratorCpuShare)
                reasons.Add(ReportReasons.GeneratorCpu + ": the load generator used " + CapacityText.Num(s.GeneratorCpuShare * 100) + " % of the CPU budget, more than " + CapacityText.Num(MaxGeneratorCpuShare * 100) + " % (policy number): it measured itself");

            if (s.LoadAverageAtStart < 0)
                reasons.Add(ReportReasons.LoadAverage + ": the load average at the start was not measured, so a quiet machine is not shown");
            else if (e.LogicalCores >= 1 && s.LoadAverageAtStart > e.LogicalCores * MaxLoadAveragePerCore)
                reasons.Add(ReportReasons.LoadAverage + ": the load average at the start was " + CapacityText.Num(s.LoadAverageAtStart) + " on " + e.LogicalCores.ToString(CultureInfo.InvariantCulture) + " cores, above cores/2 (policy number): the machine was busy");

            string wanted = target == null ? "" : target.Label;
            if (string.IsNullOrWhiteSpace(wanted))
                reasons.Add(ReportReasons.MachineClass + ": no target machine class was given");
            else if (!string.Equals(e.MachineClass, wanted, StringComparison.Ordinal))
                reasons.Add(ReportReasons.MachineClass + ": the report is about machine class '" + CapacityText.Clean(e.MachineClass, 40) + "', the target class is '" + CapacityText.Clean(wanted, 40) + "'");
            if (target != null && target.RequiresDedicatedMachine && e.ContainerOrVm)
                reasons.Add(ReportReasons.Container + ": the report was measured in a container or virtual machine, the target class is a dedicated machine");

            bool kit = string.Equals(s.Tool, LoadReport.ToolCapacityKit, StringComparison.Ordinal);
            if (kit && s.TickRate <= 0)
                reasons.Add(ReportReasons.TickRate + ": the capacity kit did not record the tick rate, so the frame times cannot be compared with the tick interval");
            if (kit && string.IsNullOrWhiteSpace(s.ObjectivesSource))
                reasons.Add(ReportReasons.Objectives + ": the report does not say which objectives judged it");
            if (s.TickRate > 0 && s.TargetFrameRate != 0 && (s.VSyncCount != 0 || s.TargetFrameRate != s.TickRate)) // a frame cap of 0 means "not recorded" (the capacity kit always records it)
                reasons.Add(ReportReasons.FrameCap + ": the frames were measured with a frame cap of " + s.TargetFrameRate.ToString(CultureInfo.InvariantCulture) + " fps and vSync " + s.VSyncCount.ToString(CultureInfo.InvariantCulture) + ", but the tick rate is "
                    + s.TickRate.ToString(CultureInfo.InvariantCulture) + " Hz: the frame cadence is the tick only when the cap equals the tick rate and vSync is off");
            if (claims.Count == 0)
                reasons.Add(ReportReasons.Claims + ": the report claims nothing");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < claims.Count; i++)
            {
                ClaimSummary c = claims[i];
                string name = CapacityWords.Text(c.Unit) + "/" + CapacityWords.Text(c.Scope);
                if (!seen.Add(name))
                    reasons.Add(ReportReasons.Claims + ": two claims about " + name);
                if (!(c.Value > 0) || !CapacityText.IsFinite(c.Value))
                    reasons.Add(ReportReasons.Claims + ": the claim for " + name + " is not a finite positive number");
                else if (c.Value > MaxPlausibleClaim)
                    reasons.Add(ReportReasons.ClaimCeiling + ": the claim for " + name + " is " + CapacityText.Num(c.Value) + ", above the policy ceiling of " + CapacityText.Num(MaxPlausibleClaim) + " (twice the kit's largest bot count): not accepted as measured");
                if (s.TickRate > 0)
                {
                    double interval = 1000.0 / s.TickRate;
                    if (c.HeadlineRuns > 0 && c.HeadlineMaxTickP99Ms > interval * MaxHeadlineP99TickFactor)
                        reasons.Add(ReportReasons.TickCadence + ": a headline run of " + name + " had a frame p99 of " + CapacityText.Num(c.HeadlineMaxTickP99Ms) + " ms, more than " + CapacityText.Num(MaxHeadlineP99TickFactor) + " times the tick interval of " + CapacityText.Num(interval)
                            + " ms (policy number): the server did not keep its tick, so the load is not shown to hold");
                    if (c.HeadlineRuns > 0 && c.HeadlineMaxTickP50Ms > interval * MaxHeadlineP50TickFactor)
                        reasons.Add(ReportReasons.TickCadence + ": a headline run of " + name + " had a median frame of " + CapacityText.Num(c.HeadlineMaxTickP50Ms) + " ms, more than " + CapacityText.Num(MaxHeadlineP50TickFactor) + " times the tick interval of " + CapacityText.Num(interval)
                            + " ms (policy number): the server did not keep its tick, so the load is not shown to hold");
                }
                if (!CapacityText.IsLabel(c.Profile, LoadReport.MaxIdChars))
                    reasons.Add(ReportReasons.Claims + ": the claim for " + name + " names no load profile");
                if (c.HeadlineRuns < MinRuns)
                    reasons.Add(ReportReasons.HeadlineRuns + ": " + c.HeadlineRuns.ToString(CultureInfo.InvariantCulture) + " run(s) of profile '" + CapacityText.Clean(c.Profile, 30) + "' were made at exactly the claimed load of " + name + " (" + CapacityText.Num(c.Value)
                        + "), at least " + MinRuns.ToString(CultureInfo.InvariantCulture) + " are required (policy number)");
                else if (c.HeadlineCv < 0 || !CapacityText.IsFinite(c.HeadlineCv))
                    reasons.Add(ReportReasons.Cv + ": the variation of the tick time over the headline runs of " + name + " cannot be computed (mean tick time not positive)");
                else if (c.HeadlineCv > MaxCoefficientOfVariation)
                    reasons.Add(ReportReasons.Cv + ": the coefficient of variation of the tick p99 over the headline runs of " + name + " is " + CapacityText.Num(c.HeadlineCv * 100) + " %, more than " + CapacityText.Num(MaxCoefficientOfVariation * 100)
                        + " % (policy number): not repeatable");
                if (c.HeadlineUnproven > 0)
                    reasons.Add(ReportReasons.Headline + ": " + c.HeadlineUnproven.ToString(CultureInfo.InvariantCulture) + " headline run(s) of " + name + " breached an objective or passed none, so the claimed load is not shown to hold");
                if (options != null && options.RequiredBound == BoundKind.Known && c.Bound == BoundKind.Lower)
                    reasons.Add(ReportReasons.Bound + ": the claim for " + name + " is a lower bound (it holds at least this much), a known bound (a found knee) was required");
                if (c.Bound == BoundKind.Known && !c.KneeEvidence)
                    reasons.Add(ReportReasons.Bound + ": the claim for " + name + " says the knee was found, but no run above " + CapacityText.Num(c.Value) + " breached an objective: that is a lower bound, not a known one");
            }
        }
    }
}
