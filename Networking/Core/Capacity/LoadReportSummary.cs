using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using GameNet.Telemetry;

namespace GameNet.Capacity
{
    /// <summary>What the validator needs to know about one claim, worked out from the runs.</summary>
    public sealed class ClaimSummary
    {
        public CapacityUnit Unit { get; set; }
        public CapacityScope Scope { get; set; }
        public double Value { get; set; }
        public BoundKind Bound { get; set; }
        public string Profile { get; set; } = "";

        /// <summary>How many runs were made at exactly this load with this profile.</summary>
        public int HeadlineRuns { get; set; }

        /// <summary>Mean of the headline runs' tick p99 (ms); 0 when there are none.</summary>
        public double HeadlineMeanTickP99Ms { get; set; }

        /// <summary>Coefficient of variation (sample standard deviation / mean) of the headline runs' tick p99; -1 when it cannot be computed (fewer than two runs, or a mean that is not positive).</summary>
        public double HeadlineCv { get; set; } = -1;

        /// <summary>Headline runs that did not prove the claim: one with a failing objective, or with no passing objective at all.</summary>
        public int HeadlineUnproven { get; set; }

        /// <summary>True when a run of the same profile above the claimed load breached an objective: the knee was crossed, so a Known claim has evidence.</summary>
        public bool KneeEvidence { get; set; }

        /// <summary>The largest tick (frame) p50 and p99 (ms) over the headline runs; 0 when there are none. The validator compares them with the recorded tick interval: a claim that "holds" cannot rest on runs whose frames were late by a multiple of the tick.</summary>
        public double HeadlineMaxTickP50Ms { get; set; }
        public double HeadlineMaxTickP99Ms { get; set; }
    }

    /// <summary>
    /// The facts of a <see cref="LoadReport"/> that decide whether it is valid, distilled to a small, finite, digestable form. <see cref="LoadReportValidator"/> judges a summary (so the judgement is the same for a fresh report and for the summary
    /// that a <see cref="CapacityFile"/> stores), and the file stores the summary with <see cref="ReportDigest"/> (the digest of the full report) and <see cref="SummaryDigest"/> (the digest of the summary itself).
    /// A digest is a checksum, not a signature: it catches an edited number and a corrupted file, not an operator who recomputes it.
    /// </summary>
    public sealed class LoadReportSummary
    {
        public const int MaxIssuesListed = 12;

        /// <summary>The largest tick rate a report may name (a game server ticks at tens of Hz, not at thousands).</summary>
        public const int MaxTickRate = 1000;

        public int Schema { get; set; } = LoadReport.CurrentSchema;
        public string ReportId { get; set; } = "";
        public string ReportDigest { get; set; } = "";
        public string BuildId { get; set; } = "";
        public string GameVersion { get; set; } = "";
        public int ProtocolVersion { get; set; }
        public EnvironmentDescriptor Environment { get; set; } = new EnvironmentDescriptor();
        public double CalibrationMs { get; set; }
        public double GeneratorCpuShare { get; set; }

        /// <summary>The load average at the start; -1 when it was not measured.</summary>
        public double LoadAverageAtStart { get; set; }

        /// <summary>Which tool wrote the report ("" = not stated), the tick rate and frame cap it was measured under (tick rate 0 = not recorded), and the objective set that judged it.</summary>
        public string Tool { get; set; } = "";
        public int TickRate { get; set; }
        public int TargetFrameRate { get; set; }
        public int VSyncCount { get; set; }
        public string ObjectivesSource { get; set; } = "";
        public string ObjectivesDigest { get; set; } = "";

        public int RunCount { get; set; }

        /// <summary>The shortest run in seconds (0 when there is no run).</summary>
        public double MinDurationSeconds { get; set; }

        /// <summary>Runs flagged Invalid or with failures.</summary>
        public int FlaggedRuns { get; set; }

        /// <summary>Numbers that are not finite, negative where that is impossible, or out of order (p50 &gt; p99...), and text that is not allowed.</summary>
        public int BadNumbers { get; set; }

        public List<ClaimSummary> Claims { get; set; } = new List<ClaimSummary>();

        /// <summary>SHA-256 of the canonical JSON of this summary without this member. Empty until <see cref="Seal"/> is called.</summary>
        public string SummaryDigest { get; set; } = "";

        // ---------------------------------------------------------------------------------------------------------------- from a report

        /// <summary>Distils a report. <paramref name="problems"/> (optional) receives the first few specific problems found in the numbers and text.</summary>
        public static LoadReportSummary From(LoadReport report, List<string> problems = null)
        {
            if (report == null)
                throw new ArgumentNullException(nameof(report));
            var s = new LoadReportSummary();
            int bad = 0;
            Action<string> note = msg =>
            {
                bad++;
                if (problems != null && problems.Count < MaxIssuesListed)
                    problems.Add(msg);
            };

            s.Schema = report.Schema;
            s.ReportId = report.ReportId ?? "";
            s.BuildId = report.BuildId ?? "";
            s.GameVersion = report.GameVersion ?? "";
            s.ProtocolVersion = report.ProtocolVersion;
            EnvironmentDescriptor e = report.Environment ?? new EnvironmentDescriptor();
            s.Environment = new EnvironmentDescriptor
            {
                Os = e.Os ?? "", CpuModel = e.CpuModel ?? "", LogicalCores = e.LogicalCores, RamMb = e.RamMb, UnityVersion = e.UnityVersion ?? "", ScriptingBackend = e.ScriptingBackend ?? "",
                DevelopmentBuild = e.DevelopmentBuild, MachineClass = e.MachineClass ?? "", ContainerOrVm = e.ContainerOrVm,
            };
            s.Tool = report.Tool ?? "";
            s.TickRate = report.TickRate;
            s.TargetFrameRate = report.TargetFrameRate;
            s.VSyncCount = report.VSyncCount;
            s.ObjectivesSource = report.ObjectivesSource ?? "";
            s.ObjectivesDigest = report.ObjectivesDigest ?? "";
            CheckText(s.Tool, LoadReport.MaxIdChars, "tool", note);
            CheckText(s.ObjectivesSource, LoadReport.MaxTextChars, "objectivesSource", note);
            CheckText(s.ObjectivesDigest, 64, "objectivesDigest", note);
            if (report.TickRate < 0 || report.TickRate > MaxTickRate)
                note("tickRate is outside 0.." + MaxTickRate.ToString(CultureInfo.InvariantCulture));
            CheckText(s.ReportId, LoadReport.MaxIdChars, "reportId", note);
            CheckText(s.BuildId, LoadReport.MaxTextChars, "buildId", note);
            CheckText(s.GameVersion, LoadReport.MaxTextChars, "gameVersion", note);
            CheckText(s.Environment.Os, LoadReport.MaxTextChars, "environment.os", note);
            CheckText(s.Environment.CpuModel, LoadReport.MaxTextChars, "environment.cpuModel", note);
            CheckText(s.Environment.UnityVersion, LoadReport.MaxIdChars, "environment.unityVersion", note);
            CheckText(s.Environment.ScriptingBackend, LoadReport.MaxIdChars, "environment.scriptingBackend", note);
            if (s.Environment.MachineClass.Length != 0 && !CapacityText.IsLabel(s.Environment.MachineClass, CapacityDimension.MaxClassChars))
                note("environment.machineClass is not a printable ASCII label of at most " + CapacityDimension.MaxClassChars.ToString(CultureInfo.InvariantCulture) + " characters");

            s.CalibrationMs = CapacityText.IsFinite(report.CalibrationMs) ? report.CalibrationMs : 0;
            if (!CapacityText.IsFinite(report.CalibrationMs) || report.CalibrationMs < 0)
                note("calibrationMs is not a finite non-negative number");
            s.GeneratorCpuShare = CapacityText.IsFinite(report.GeneratorCpuShare) ? report.GeneratorCpuShare : -1;
            if (!CapacityText.IsFinite(report.GeneratorCpuShare))
                note("generatorCpuShare is not finite");
            s.LoadAverageAtStart = CapacityText.IsFinite(report.LoadAverageAtStart) && report.LoadAverageAtStart >= 0 ? report.LoadAverageAtStart : -1; // "not measured": the validator names it

            List<LoadRun> runs = report.Runs ?? new List<LoadRun>();
            List<LoadClaim> claims = report.Claims ?? new List<LoadClaim>();
            if (runs.Count > LoadReport.MaxRuns)
                note("more than " + LoadReport.MaxRuns.ToString(CultureInfo.InvariantCulture) + " runs");
            if (claims.Count > LoadReport.MaxClaims)
                note("more than " + LoadReport.MaxClaims.ToString(CultureInfo.InvariantCulture) + " claims");
            s.RunCount = runs.Count;
            double minDuration = double.MaxValue;
            int flagged = 0;
            for (int i = 0; i < runs.Count; i++)
            {
                LoadRun r = runs[i];
                if (r == null)
                {
                    note("run " + i.ToString(CultureInfo.InvariantCulture) + " is missing");
                    flagged++;
                    continue;
                }
                string rp = "runs[" + i.ToString(CultureInfo.InvariantCulture) + "]";
                CheckRun(r, rp, note);
                double d = CapacityText.IsFinite(r.DurationSeconds) ? r.DurationSeconds : 0;
                if (d < minDuration)
                    minDuration = d;
                if (r.Invalid || (r.Failures != null && r.Failures.Count > 0))
                    flagged++;
            }
            s.MinDurationSeconds = runs.Count == 0 ? 0 : minDuration;
            s.FlaggedRuns = flagged;

            foreach (LoadClaim c in claims)
            {
                if (c == null)
                {
                    note("a claim is missing");
                    continue;
                }
                var cs = new ClaimSummary { Unit = c.Unit, Scope = c.Scope, Value = CapacityText.IsFinite(c.Value) ? c.Value : 0, Bound = c.Bound, Profile = c.Profile ?? "" };
                if (!CapacityText.IsFinite(c.Value))
                    note("a claim value is not finite");
                CheckText(cs.Profile, LoadReport.MaxIdChars, "claim profile", note);
                var ticks = new List<double>();
                double maxP50 = 0, maxP99 = 0;
                foreach (LoadRun r in runs)
                {
                    if (r == null || !string.Equals(r.Profile, c.Profile, StringComparison.Ordinal) || r.Unit != c.Unit || r.Scope != c.Scope || !CapacityText.IsFinite(r.Load))
                        continue;
                    bool failing = HasOutcome(r, LoadVerdictOutcome.Fail);
                    if (Math.Abs(r.Load - c.Value) < 1e-9)
                    {
                        cs.HeadlineRuns++;
                        ticks.Add(r.Tick != null && CapacityText.IsFinite(r.Tick.P99Ms) ? r.Tick.P99Ms : 0);
                        if (r.Tick != null && CapacityText.IsFinite(r.Tick.P50Ms) && r.Tick.P50Ms > maxP50)
                            maxP50 = r.Tick.P50Ms;
                        if (r.Tick != null && CapacityText.IsFinite(r.Tick.P99Ms) && r.Tick.P99Ms > maxP99)
                            maxP99 = r.Tick.P99Ms;
                        if (failing || !HasOutcome(r, LoadVerdictOutcome.Pass))
                            cs.HeadlineUnproven++;
                    }
                    else if (r.Load > c.Value && failing)
                        cs.KneeEvidence = true;
                }
                if (ticks.Count > 0)
                {
                    double sum = 0;
                    foreach (double t in ticks)
                        sum += t;
                    double mean = sum / ticks.Count;
                    cs.HeadlineMeanTickP99Ms = mean;
                    if (ticks.Count >= 2 && mean > 0)
                    {
                        double sq = 0;
                        foreach (double t in ticks)
                            sq += (t - mean) * (t - mean);
                        cs.HeadlineCv = Math.Sqrt(sq / (ticks.Count - 1)) / mean;
                    }
                }
                cs.HeadlineMaxTickP50Ms = maxP50;
                cs.HeadlineMaxTickP99Ms = maxP99;
                s.Claims.Add(cs);
            }
            s.BadNumbers = bad;
            s.ReportDigest = report.ComputeDigest();
            s.Seal();
            return s;
        }

        private static bool HasOutcome(LoadRun r, LoadVerdictOutcome outcome)
        {
            if (r.Verdicts == null)
                return false;
            foreach (LoadSloVerdict v in r.Verdicts)
                if (v != null && v.Outcome == outcome)
                    return true;
            return false;
        }

        private static void CheckText(string s, int max, string what, Action<string> note)
        {
            if (!CapacityText.IsText(s, max))
                note(what + " is too long or contains a control character");
        }

        private static void CheckNumber(double v, string what, Action<string> note)
        {
            if (!CapacityText.IsFinite(v))
                note(what + " is not a finite number");
            else if (v < 0)
                note(what + " is negative");
        }

        private static void CheckRun(LoadRun r, string p, Action<string> note)
        {
            CheckText(r.Profile ?? "", LoadReport.MaxIdChars, p + ".profile", note);
            if (string.IsNullOrEmpty(r.Profile))
                note(p + ".profile is blank");
            CheckNumber(r.Load, p + ".load", note);
            CheckNumber(r.DurationSeconds, p + ".durationSeconds", note);
            // a counter that could not be measured is NaN (null in the file) and must be NAMED in the run's unavailable list; anywhere else a non-finite number is a bad number
            bool noGc = r.Unavailable != null && r.Unavailable.Contains(LoadRun.GcAllocCounter) && double.IsNaN(r.GcAllocBytesPerTick);
            bool noMem = r.Unavailable != null && r.Unavailable.Contains(LoadRun.MemoryCounter) && double.IsNaN(r.MemoryMbStart) && double.IsNaN(r.MemoryMbEnd) && double.IsNaN(r.MemoryMbPeak);
            if (!noGc)
                CheckNumber(r.GcAllocBytesPerTick, p + ".gcAllocBytesPerTick", note);
            if (!noMem)
            {
                CheckNumber(r.MemoryMbStart, p + ".memoryMb.start", note);
                CheckNumber(r.MemoryMbEnd, p + ".memoryMb.end", note);
                CheckNumber(r.MemoryMbPeak, p + ".memoryMb.peak", note);
            }
            if (r.Unavailable != null && r.Unavailable.Count > LoadReport.MaxUnavailablePerRun)
                note(p + " names more than " + LoadReport.MaxUnavailablePerRun.ToString(CultureInfo.InvariantCulture) + " unavailable counters");
            if (r.MeanActiveBots < 0 || double.IsInfinity(r.MeanActiveBots))
                note(p + ".meanActiveBots is negative or infinite");
            if (!noMem && CapacityText.IsFinite(r.MemoryMbPeak) && CapacityText.IsFinite(r.MemoryMbStart) && CapacityText.IsFinite(r.MemoryMbEnd) && r.MemoryMbPeak < Math.Max(r.MemoryMbStart, r.MemoryMbEnd))
                note(p + ".memoryMb.peak is below the start or end value");
            CheckNumber(r.BytesPerSecondUpPerPlayer, p + ".bytesPerSecond.upPerPlayer", note);
            CheckNumber(r.BytesPerSecondDownPerPlayer, p + ".bytesPerSecond.downPerPlayer", note);
            CheckNumber(r.BytesPerSecondUpTotal, p + ".bytesPerSecond.upTotal", note);
            CheckNumber(r.BytesPerSecondDownTotal, p + ".bytesPerSecond.downTotal", note);
            TickStats t = r.Tick;
            if (t == null)
                note(p + ".tick is missing");
            else
            {
                CheckNumber(t.P50Ms, p + ".tick.p50Ms", note);
                CheckNumber(t.P95Ms, p + ".tick.p95Ms", note);
                CheckNumber(t.P99Ms, p + ".tick.p99Ms", note);
                CheckNumber(t.MaxMs, p + ".tick.maxMs", note);
                if (CapacityText.IsFinite(t.P50Ms) && CapacityText.IsFinite(t.P95Ms) && CapacityText.IsFinite(t.P99Ms) && CapacityText.IsFinite(t.MaxMs) && !(t.P50Ms <= t.P95Ms && t.P95Ms <= t.P99Ms && t.P99Ms <= t.MaxMs))
                    note(p + ".tick percentiles are out of order (p50 <= p95 <= p99 <= max is required)");
            }
            if (r.Operations != null)
            {
                if (r.Operations.Count > LoadReport.MaxOperationsPerRun)
                    note(p + " has more than " + LoadReport.MaxOperationsPerRun.ToString(CultureInfo.InvariantCulture) + " operations");
                for (int i = 0; i < r.Operations.Count; i++)
                {
                    OperationStats o = r.Operations[i];
                    string op = p + ".operations[" + i.ToString(CultureInfo.InvariantCulture) + "]";
                    if (o == null)
                    {
                        note(op + " is missing");
                        continue;
                    }
                    CheckText(o.Name ?? "", LoadReport.MaxIdChars, op + ".name", note);
                    if (o.Count < 0)
                        note(op + ".count is negative");
                    CheckNumber(o.CpuMsPerOp, op + ".cpuMsPerOp", note);
                    CheckNumber(o.P50Ms, op + ".p50Ms", note);
                    CheckNumber(o.P95Ms, op + ".p95Ms", note);
                    CheckNumber(o.P99Ms, op + ".p99Ms", note);
                    if (CapacityText.IsFinite(o.P50Ms) && CapacityText.IsFinite(o.P95Ms) && CapacityText.IsFinite(o.P99Ms) && !(o.P50Ms <= o.P95Ms && o.P95Ms <= o.P99Ms))
                        note(op + " percentiles are out of order (p50 <= p95 <= p99 is required)");
                }
            }
            if (r.Verdicts != null)
            {
                if (r.Verdicts.Count > LoadReport.MaxVerdictsPerRun)
                    note(p + " has more than " + LoadReport.MaxVerdictsPerRun.ToString(CultureInfo.InvariantCulture) + " verdicts");
                foreach (LoadSloVerdict v in r.Verdicts)
                {
                    if (v == null || !CapacityText.IsLabel(v.Id ?? "", LoadReport.MaxIdChars))
                        note(p + " has a verdict without a valid id");
                    else if (!double.IsNaN(v.Observed) && !CapacityText.IsFinite(v.Observed))
                        note(p + " verdict '" + CapacityText.Clean(v.Id, 40) + "' has an infinite observed value");
                }
            }
            if (r.Failures != null)
            {
                if (r.Failures.Count > LoadReport.MaxFailuresPerRun)
                    note(p + " has more than " + LoadReport.MaxFailuresPerRun.ToString(CultureInfo.InvariantCulture) + " failures");
                foreach (string f in r.Failures)
                    CheckText(f ?? "", LoadReport.MaxTextChars, p + ".failures", note);
            }
            CheckText(r.InvalidReason ?? "", LoadReport.MaxTextChars, p + ".invalidReason", note);
        }

        // ---------------------------------------------------------------------------------------------------------------- JSON and digest

        /// <summary>The canonical JSON of the summary (the digest is covered by it only when <paramref name="withDigest"/>).</summary>
        public string ToJson(bool withDigest = true)
        {
            var w = new JsonWriter();
            Write(w, withDigest);
            return w.ToString();
        }

        internal void Write(JsonWriter w, bool withDigest)
        {
            w.BeginObject();
            w.Name("schema").Number((long)Schema);
            w.Name("reportId").String(ReportId);
            w.Name("reportDigest").String(ReportDigest);
            w.Name("buildId").String(BuildId);
            w.Name("gameVersion").String(GameVersion);
            w.Name("protocolVersion").Number((long)ProtocolVersion);
            LoadReportJson.WriteEnvironment(w, Environment ?? new EnvironmentDescriptor());
            w.Name("calibrationMs").Number(CalibrationMs);
            w.Name("generatorCpuShare").Number(GeneratorCpuShare);
            w.Name("loadAverageAtStart").Number(LoadAverageAtStart);
            // optional members: written only when recorded (a summary without them is byte for byte what it always was)
            if (!string.IsNullOrEmpty(Tool))
                w.Name("tool").String(Tool);
            if (TickRate > 0)
            {
                w.Name("tickRate").Number((long)TickRate);
                w.Name("targetFrameRate").Number((long)TargetFrameRate);
                w.Name("vSyncCount").Number((long)VSyncCount);
            }
            if (!string.IsNullOrEmpty(ObjectivesSource))
                w.Name("objectivesSource").String(ObjectivesSource);
            if (!string.IsNullOrEmpty(ObjectivesDigest))
                w.Name("objectivesDigest").String(ObjectivesDigest);
            w.Name("runCount").Number((long)RunCount);
            w.Name("minDurationSeconds").Number(MinDurationSeconds);
            w.Name("flaggedRuns").Number((long)FlaggedRuns);
            w.Name("badNumbers").Number((long)BadNumbers);
            w.Name("claims").BeginArray();
            foreach (ClaimSummary c in Claims)
            {
                w.BeginObject();
                w.Name("unit").String(CapacityWords.Text(c.Unit));
                w.Name("scope").String(CapacityWords.Text(c.Scope));
                w.Name("value").Number(c.Value);
                w.Name("bound").String(CapacityWords.Text(c.Bound));
                w.Name("profile").String(c.Profile);
                w.Name("headlineRuns").Number((long)c.HeadlineRuns);
                w.Name("headlineMeanTickP99Ms").Number(c.HeadlineMeanTickP99Ms);
                w.Name("headlineCv").Number(c.HeadlineCv);
                w.Name("headlineUnproven").Number((long)c.HeadlineUnproven);
                w.Name("kneeEvidence").Bool(c.KneeEvidence);
                if (c.HeadlineMaxTickP50Ms > 0)
                    w.Name("headlineMaxTickP50Ms").Number(c.HeadlineMaxTickP50Ms);
                if (c.HeadlineMaxTickP99Ms > 0)
                    w.Name("headlineMaxTickP99Ms").Number(c.HeadlineMaxTickP99Ms);
                w.EndObject();
            }
            w.EndArray();
            if (withDigest)
                w.Name("summaryDigest").String(SummaryDigest);
            w.EndObject();
        }

        /// <summary>The SHA-256 (lower-case hex) of the canonical JSON without the digest member.</summary>
        public string ComputeSummaryDigest()
        {
            using (SHA256 sha = SHA256.Create())
                return LoadReport.Hex(sha.ComputeHash(Encoding.UTF8.GetBytes(ToJson(false))));
        }

        /// <summary>Stores <see cref="ComputeSummaryDigest"/> in <see cref="SummaryDigest"/>.</summary>
        public void Seal() => SummaryDigest = ComputeSummaryDigest();

        /// <summary>True when the stored digest matches the content.</summary>
        public bool DigestMatches() => SummaryDigest.Length == 64 && string.Equals(SummaryDigest, ComputeSummaryDigest(), StringComparison.Ordinal);

        internal static LoadReportSummary Read(JsonValue o, string path, JsonFields f)
        {
            var s = new LoadReportSummary();
            if (o == null)
                return s;
            f.Known(o, path, "schema", "reportId", "reportDigest", "buildId", "gameVersion", "protocolVersion", "environment", "calibrationMs", "generatorCpuShare", "loadAverageAtStart", "runCount", "minDurationSeconds",
                "flaggedRuns", "badNumbers", "claims", "summaryDigest", "tool", "tickRate", "targetFrameRate", "vSyncCount", "objectivesSource", "objectivesDigest");
            s.Schema = (int)f.Int(o, "schema", path, int.MinValue, int.MaxValue);
            s.ReportId = f.Str(o, "reportId", path, true, LoadReport.MaxIdChars, true);
            s.ReportDigest = f.Str(o, "reportDigest", path, true, 64, true);
            s.BuildId = f.Str(o, "buildId", path, true, LoadReport.MaxTextChars);
            s.GameVersion = f.Str(o, "gameVersion", path, true, LoadReport.MaxTextChars);
            s.ProtocolVersion = (int)f.Int(o, "protocolVersion", path, 0, int.MaxValue);
            s.Environment = LoadReportJson.ReadEnvironment(f.Obj(o, "environment", path), JsonFields.Join(path, "environment"), f);
            s.CalibrationMs = f.Num(o, "calibrationMs", path);
            s.GeneratorCpuShare = f.Num(o, "generatorCpuShare", path);
            s.LoadAverageAtStart = f.Num(o, "loadAverageAtStart", path);
            s.Tool = f.Str(o, "tool", path, false, LoadReport.MaxIdChars, true);
            s.TickRate = (int)f.OptInt(o, "tickRate", path, 0, MaxTickRate, 0);
            s.TargetFrameRate = (int)f.OptInt(o, "targetFrameRate", path, -1, 1000000, 0);
            s.VSyncCount = (int)f.OptInt(o, "vSyncCount", path, 0, 8, 0);
            s.ObjectivesSource = f.Str(o, "objectivesSource", path, false, LoadReport.MaxTextChars);
            s.ObjectivesDigest = f.Str(o, "objectivesDigest", path, false, 64, true);
            s.RunCount = (int)f.Int(o, "runCount", path, 0, 100000);
            s.MinDurationSeconds = f.Num(o, "minDurationSeconds", path);
            s.FlaggedRuns = (int)f.Int(o, "flaggedRuns", path, 0, 100000);
            s.BadNumbers = (int)f.Int(o, "badNumbers", path, 0, 1000000);
            IReadOnlyList<JsonValue> claims = f.Arr(o, "claims", path, LoadReport.MaxClaims);
            for (int i = 0; i < claims.Count; i++)
            {
                string p = JsonFields.Index(JsonFields.Join(path, "claims"), i);
                JsonValue c = f.AsObject(claims[i], p);
                if (c == null)
                    continue;
                f.Known(c, p, "unit", "scope", "value", "bound", "profile", "headlineRuns", "headlineMeanTickP99Ms", "headlineCv", "headlineUnproven", "kneeEvidence", "headlineMaxTickP50Ms", "headlineMaxTickP99Ms");
                var cs = new ClaimSummary();
                if (!CapacityWords.TryParse(f.Str(c, "unit", p, true, 32), out CapacityUnit unit))
                    f.Error(JsonFields.Join(p, "unit"), c.Get("unit"), "unknown unit");
                if (!CapacityWords.TryParse(f.Str(c, "scope", p, true, 32), out CapacityScope scope))
                    f.Error(JsonFields.Join(p, "scope"), c.Get("scope"), "unknown scope");
                if (!CapacityWords.TryParse(f.Str(c, "bound", p, true, 16), out BoundKind bound))
                    f.Error(JsonFields.Join(p, "bound"), c.Get("bound"), "must be \"lower\" or \"known\"");
                cs.Unit = unit;
                cs.Scope = scope;
                cs.Bound = bound;
                cs.Value = f.Num(c, "value", p);
                cs.Profile = f.Str(c, "profile", p, true, LoadReport.MaxIdChars, true);
                cs.HeadlineRuns = (int)f.Int(c, "headlineRuns", p, 0, 100000);
                cs.HeadlineMeanTickP99Ms = f.Num(c, "headlineMeanTickP99Ms", p);
                cs.HeadlineCv = f.Num(c, "headlineCv", p);
                cs.HeadlineUnproven = (int)f.Int(c, "headlineUnproven", p, 0, 100000);
                cs.KneeEvidence = f.Bool(c, "kneeEvidence", p);
                cs.HeadlineMaxTickP50Ms = c.Get("headlineMaxTickP50Ms") == null ? 0 : f.Num(c, "headlineMaxTickP50Ms", p, false);
                cs.HeadlineMaxTickP99Ms = c.Get("headlineMaxTickP99Ms") == null ? 0 : f.Num(c, "headlineMaxTickP99Ms", p, false);
                s.Claims.Add(cs);
            }
            s.SummaryDigest = f.Str(o, "summaryDigest", path, true, 64, true);
            return s;
        }
    }
}
