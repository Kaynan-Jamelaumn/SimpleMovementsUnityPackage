using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using GameNet.Telemetry;

namespace GameNet.Capacity
{
    /// <summary>The outcome of reading a report: either a report, or the precise reasons it was refused. Never an exception.</summary>
    public sealed class LoadReportReadResult
    {
        public bool Ok { get; }
        public LoadReport Report { get; }
        public IReadOnlyList<string> Errors { get; }
        public IReadOnlyList<string> Warnings { get; }

        internal LoadReportReadResult(LoadReport report, IReadOnlyList<string> errors, IReadOnlyList<string> warnings)
        {
            Ok = report != null && errors.Count == 0;
            Report = Ok ? report : null;
            Errors = errors;
            Warnings = warnings;
        }
    }

    /// <summary>
    /// Writes and reads <see cref="LoadReport"/> as JSON (schema version 1) on top of the telemetry module's <see cref="JsonWriter"/> and <see cref="MiniJson"/> (no second parser). The reader treats the file as HOSTILE: it is bounded
    /// (<see cref="MaxBytes"/> bytes, <see cref="MiniJson.MaxDepth"/> levels, <see cref="MiniJson.MaxNodes"/> values, at most <see cref="LoadReport.MaxRuns"/> runs...), refuses NaN and infinities (they are not JSON; a model value that is not finite is written as null, which
    /// the reader then refuses for a required number), duplicate members, wrong types, fractional counts and control characters, and answers with the list of precise problems (path, line, column) instead of throwing.
    /// A report that reads fine is only well-formed: it is not yet valid (see <see cref="LoadReportValidator"/>).
    /// </summary>
    public static class LoadReportJson
    {
        public const int MaxBytes = BoundedFile.MaxBytes;

        /// <summary>A parser message is copied into the errors only after it was cut and cleaned: a hostile file can put anything into a member name.</summary>
        public const int MaxErrorChars = 200;

        // ---------------------------------------------------------------------------------------------------------------- write

        /// <summary>The canonical JSON of the report (members in a fixed order, numbers in the invariant culture). A number that is not finite is written as null.</summary>
        public static string Write(LoadReport report)
        {
            if (report == null)
                throw new ArgumentNullException(nameof(report));
            var w = new JsonWriter();
            w.BeginObject();
            w.Name("schema").Number((long)report.Schema);
            w.Name("reportId").String(report.ReportId);
            w.Name("buildId").String(report.BuildId);
            w.Name("gameVersion").String(report.GameVersion);
            w.Name("protocolVersion").Number((long)report.ProtocolVersion);
            WriteEnvironment(w, report.Environment ?? new EnvironmentDescriptor());
            w.Name("calibrationMs").Number(report.CalibrationMs);
            w.Name("generatorCpuShare").Number(report.GeneratorCpuShare);
            w.Name("loadAverageAtStart").Number(report.LoadAverageAtStart);
            // optional members: written only when recorded, so a report without them is byte for byte what it always was
            if (!string.IsNullOrEmpty(report.Tool))
                w.Name("tool").String(report.Tool);
            if (report.TickRate > 0)
            {
                w.Name("tickRate").Number((long)report.TickRate);
                w.Name("targetFrameRate").Number((long)report.TargetFrameRate);
                w.Name("vSyncCount").Number((long)report.VSyncCount);
            }
            if (!string.IsNullOrEmpty(report.ObjectivesSource))
                w.Name("objectivesSource").String(report.ObjectivesSource);
            if (!string.IsNullOrEmpty(report.ObjectivesDigest))
                w.Name("objectivesDigest").String(report.ObjectivesDigest);
            if (!string.IsNullOrEmpty(report.ContainerSource))
                w.Name("containerSource").String(report.ContainerSource);
            if (!string.IsNullOrEmpty(report.LoadAverageSource))
                w.Name("loadAverageSource").String(report.LoadAverageSource);
            w.Name("runs").BeginArray();
            if (report.Runs != null)
                foreach (LoadRun r in report.Runs)
                    WriteRun(w, r ?? new LoadRun());
            w.EndArray();
            w.Name("claims").BeginArray();
            if (report.Claims != null)
                foreach (LoadClaim c in report.Claims)
                {
                    LoadClaim x = c ?? new LoadClaim();
                    w.BeginObject();
                    w.Name("unit").String(CapacityWords.Text(x.Unit));
                    w.Name("scope").String(CapacityWords.Text(x.Scope));
                    w.Name("value").Number(x.Value);
                    w.Name("bound").String(CapacityWords.Text(x.Bound));
                    w.Name("profile").String(x.Profile);
                    w.EndObject();
                }
            w.EndArray();
            w.EndObject();
            return w.ToString();
        }

        internal static void WriteEnvironment(JsonWriter w, EnvironmentDescriptor e)
        {
            w.Name("environment").BeginObject();
            w.Name("os").String(e.Os);
            w.Name("cpuModel").String(e.CpuModel);
            w.Name("logicalCores").Number((long)e.LogicalCores);
            w.Name("ramMb").Number(e.RamMb);
            w.Name("unityVersion").String(e.UnityVersion);
            w.Name("scriptingBackend").String(e.ScriptingBackend);
            w.Name("developmentBuild").Bool(e.DevelopmentBuild);
            w.Name("machineClass").String(e.MachineClass);
            w.Name("containerOrVm").Bool(e.ContainerOrVm);
            w.EndObject();
        }

        private static void WriteRun(JsonWriter w, LoadRun r)
        {
            w.BeginObject();
            w.Name("profile").String(r.Profile);
            w.Name("unit").String(CapacityWords.Text(r.Unit));
            w.Name("scope").String(CapacityWords.Text(r.Scope));
            w.Name("load").Number(r.Load);
            w.Name("durationSeconds").Number(r.DurationSeconds);
            w.Name("operations").BeginArray();
            if (r.Operations != null)
                foreach (OperationStats o in r.Operations)
                {
                    OperationStats x = o ?? new OperationStats();
                    w.BeginObject();
                    w.Name("name").String(x.Name);
                    w.Name("count").Number(x.Count);
                    w.Name("cpuMsPerOp").Number(x.CpuMsPerOp);
                    w.Name("p50Ms").Number(x.P50Ms);
                    w.Name("p95Ms").Number(x.P95Ms);
                    w.Name("p99Ms").Number(x.P99Ms);
                    w.EndObject();
                }
            w.EndArray();
            TickStats t = r.Tick ?? new TickStats();
            w.Name("tick").BeginObject();
            w.Name("p50Ms").Number(t.P50Ms);
            w.Name("p95Ms").Number(t.P95Ms);
            w.Name("p99Ms").Number(t.P99Ms);
            w.Name("maxMs").Number(t.MaxMs);
            w.EndObject();
            w.Name("gcAllocBytesPerTick").Number(r.GcAllocBytesPerTick);
            w.Name("memoryMb").BeginObject();
            w.Name("start").Number(r.MemoryMbStart);
            w.Name("end").Number(r.MemoryMbEnd);
            w.Name("peak").Number(r.MemoryMbPeak);
            w.EndObject();
            w.Name("bytesPerSecond").BeginObject();
            w.Name("upPerPlayer").Number(r.BytesPerSecondUpPerPlayer);
            w.Name("downPerPlayer").Number(r.BytesPerSecondDownPerPlayer);
            w.Name("upTotal").Number(r.BytesPerSecondUpTotal);
            w.Name("downTotal").Number(r.BytesPerSecondDownTotal);
            w.EndObject();
            w.Name("slo").BeginArray();
            if (r.Verdicts != null)
                foreach (LoadSloVerdict v in r.Verdicts)
                {
                    LoadSloVerdict x = v ?? new LoadSloVerdict();
                    w.BeginObject();
                    w.Name("id").String(x.Id);
                    w.Name("outcome").String(LoadSloVerdict.Text(x.Outcome));
                    if (!double.IsNaN(x.Observed))
                        w.Name("observed").Number(x.Observed);
                    if (!double.IsNaN(x.Threshold))
                        w.Name("threshold").Number(x.Threshold);
                    if (!string.IsNullOrEmpty(x.Comparison))
                        w.Name("comparison").String(x.Comparison);
                    if (!string.IsNullOrEmpty(x.Statistic))
                        w.Name("statistic").String(x.Statistic);
                    w.EndObject();
                }
            w.EndArray();
            w.Name("failures").BeginArray();
            if (r.Failures != null)
                foreach (string f in r.Failures)
                    w.String(f);
            w.EndArray();
            w.Name("invalid").Bool(r.Invalid);
            w.Name("invalidReason").String(r.InvalidReason);
            if (r.Unavailable != null && r.Unavailable.Count > 0)
            {
                w.Name("unavailable").BeginArray();
                foreach (string u in r.Unavailable)
                    w.String(u);
                w.EndArray();
            }
            if (!double.IsNaN(r.MeanActiveBots))
                w.Name("meanActiveBots").Number(r.MeanActiveBots);
            w.EndObject();
        }

        // ---------------------------------------------------------------------------------------------------------------- read

        /// <summary>Reads a report from text. Never throws; see <see cref="LoadReportReadResult"/>.</summary>
        public static LoadReportReadResult Read(string text)
        {
            var errors = new List<string>();
            if (text == null)
            {
                errors.Add("no text");
                return new LoadReportReadResult(null, errors, new string[0]);
            }
            if (text.Length > MiniJson.MaxChars)
            {
                errors.Add("the report is " + text.Length.ToString(CultureInfo.InvariantCulture) + " characters, more than the limit of " + MiniJson.MaxChars.ToString(CultureInfo.InvariantCulture) + ": refused without parsing it");
                return new LoadReportReadResult(null, errors, new string[0]);
            }
            if (!MiniJson.TryParse(text, out JsonValue root, out string parseError))
            {
                errors.Add("not valid JSON for a load report: " + CapacityText.Clean(parseError, MaxErrorChars));
                return new LoadReportReadResult(null, errors, new string[0]);
            }
            var f = new JsonFields();
            LoadReport report = ReadReport(root, f);
            f.Finish();
            return new LoadReportReadResult(f.Failed ? null : report, f.Errors, f.Warnings);
        }

        public static bool TryRead(string text, out LoadReport report, out IReadOnlyList<string> errors)
        {
            LoadReportReadResult r = Read(text);
            report = r.Report;
            errors = r.Errors;
            return r.Ok;
        }

        /// <summary>Reads a report file. A file larger than <see cref="MaxBytes"/> is refused WITHOUT being read (bounded memory). Never throws.</summary>
        public static LoadReportReadResult ReadFile(string path)
        {
            string text = BoundedFile.ReadText(path, out _, out string error);
            if (text == null)
                return new LoadReportReadResult(null, new[] { error ?? "cannot read the file" }, new string[0]);
            return Read(text);
        }

        private static LoadReport ReadReport(JsonValue root, JsonFields f)
        {
            JsonValue o = f.AsObject(root, "");
            if (o == null)
                return null;
            f.Known(o, "", "schema", "reportId", "buildId", "gameVersion", "protocolVersion", "environment", "calibrationMs", "generatorCpuShare", "loadAverageAtStart", "runs", "claims",
                "tool", "tickRate", "targetFrameRate", "vSyncCount", "objectivesSource", "objectivesDigest", "containerSource", "loadAverageSource");
            var r = new LoadReport();
            r.Schema = (int)f.Int(o, "schema", "", int.MinValue, int.MaxValue);
            r.ReportId = f.Str(o, "reportId", "", true, LoadReport.MaxIdChars, true);
            r.BuildId = f.Str(o, "buildId", "", true, LoadReport.MaxTextChars);
            r.GameVersion = f.Str(o, "gameVersion", "", true, LoadReport.MaxTextChars);
            r.ProtocolVersion = (int)f.Int(o, "protocolVersion", "", 0, int.MaxValue);
            r.Environment = ReadEnvironment(f.Obj(o, "environment", ""), "environment", f);
            r.CalibrationMs = f.Num(o, "calibrationMs", "");
            r.GeneratorCpuShare = f.Num(o, "generatorCpuShare", "");
            r.LoadAverageAtStart = f.Num(o, "loadAverageAtStart", "");
            r.Tool = f.Str(o, "tool", "", false, LoadReport.MaxIdChars, true);
            r.TickRate = (int)f.OptInt(o, "tickRate", "", 0, 100000, 0);
            r.TargetFrameRate = (int)f.OptInt(o, "targetFrameRate", "", -1, 1000000, 0);
            r.VSyncCount = (int)f.OptInt(o, "vSyncCount", "", 0, 8, 0);
            r.ObjectivesSource = f.Str(o, "objectivesSource", "", false, LoadReport.MaxTextChars);
            r.ObjectivesDigest = f.Str(o, "objectivesDigest", "", false, 64, true);
            r.ContainerSource = f.Str(o, "containerSource", "", false, LoadReport.MaxIdChars, true);
            r.LoadAverageSource = f.Str(o, "loadAverageSource", "", false, LoadReport.MaxIdChars, true);
            IReadOnlyList<JsonValue> runs = f.Arr(o, "runs", "", LoadReport.MaxRuns);
            for (int i = 0; i < runs.Count; i++)
                r.Runs.Add(ReadRun(runs[i], JsonFields.Index("runs", i), f));
            IReadOnlyList<JsonValue> claims = f.Arr(o, "claims", "", LoadReport.MaxClaims);
            for (int i = 0; i < claims.Count; i++)
            {
                string p = JsonFields.Index("claims", i);
                JsonValue c = f.AsObject(claims[i], p);
                if (c == null)
                    continue;
                f.Known(c, p, "unit", "scope", "value", "bound", "profile");
                var claim = new LoadClaim();
                ReadUnitScope(c, p, f, out CapacityUnit unit, out CapacityScope scope);
                claim.Unit = unit;
                claim.Scope = scope;
                claim.Value = f.Num(c, "value", p);
                string bound = f.Str(c, "bound", p, true, 16);
                if (!CapacityWords.TryParse(bound, out BoundKind bk))
                    f.Error(JsonFields.Join(p, "bound"), c.Get("bound"), "must be \"lower\" or \"known\"");
                claim.Bound = bk;
                claim.Profile = f.Str(c, "profile", p, true, LoadReport.MaxIdChars, true);
                r.Claims.Add(claim);
            }
            return r;
        }

        internal static EnvironmentDescriptor ReadEnvironment(JsonValue e, string path, JsonFields f)
        {
            var env = new EnvironmentDescriptor();
            if (e == null)
                return env;
            f.Known(e, path, "os", "cpuModel", "logicalCores", "ramMb", "unityVersion", "scriptingBackend", "developmentBuild", "machineClass", "containerOrVm");
            env.Os = f.Str(e, "os", path, true, LoadReport.MaxTextChars);
            env.CpuModel = f.Str(e, "cpuModel", path, true, LoadReport.MaxTextChars);
            env.LogicalCores = (int)f.Int(e, "logicalCores", path, 0, 100000);
            env.RamMb = f.Int(e, "ramMb", path, 0, 1L << 40);
            env.UnityVersion = f.Str(e, "unityVersion", path, true, LoadReport.MaxIdChars);
            env.ScriptingBackend = f.Str(e, "scriptingBackend", path, true, LoadReport.MaxIdChars);
            env.DevelopmentBuild = f.Bool(e, "developmentBuild", path);
            env.MachineClass = f.Str(e, "machineClass", path, true, CapacityDimension.MaxClassChars, true);
            env.ContainerOrVm = f.Bool(e, "containerOrVm", path);
            return env;
        }

        private static void ReadUnitScope(JsonValue o, string path, JsonFields f, out CapacityUnit unit, out CapacityScope scope)
        {
            string u = f.Str(o, "unit", path, true, 32);
            if (!CapacityWords.TryParse(u, out unit))
                f.Error(JsonFields.Join(path, "unit"), o.Get("unit"), "unknown unit (players, runs, queue, connections or bytesPerSecond)");
            string s = f.Str(o, "scope", path, true, 32);
            if (!CapacityWords.TryParse(s, out scope))
                f.Error(JsonFields.Join(path, "scope"), o.Get("scope"), "unknown scope (hub, node or run)");
        }

        private static LoadRun ReadRun(JsonValue v, string path, JsonFields f)
        {
            var run = new LoadRun();
            JsonValue o = f.AsObject(v, path);
            if (o == null)
                return run;
            f.Known(o, path, "profile", "unit", "scope", "load", "durationSeconds", "operations", "tick", "gcAllocBytesPerTick", "memoryMb", "bytesPerSecond", "slo", "failures", "invalid", "invalidReason", "unavailable", "meanActiveBots");
            run.Profile = f.Str(o, "profile", path, true, LoadReport.MaxIdChars, true);
            ReadUnitScope(o, path, f, out CapacityUnit unit, out CapacityScope scope);
            run.Unit = unit;
            run.Scope = scope;
            run.Load = f.Num(o, "load", path);
            run.DurationSeconds = f.Num(o, "durationSeconds", path);
            IReadOnlyList<JsonValue> ops = f.Arr(o, "operations", path, LoadReport.MaxOperationsPerRun);
            for (int i = 0; i < ops.Count; i++)
            {
                string p = JsonFields.Index(JsonFields.Join(path, "operations"), i);
                JsonValue x = f.AsObject(ops[i], p);
                if (x == null)
                    continue;
                f.Known(x, p, "name", "count", "cpuMsPerOp", "p50Ms", "p95Ms", "p99Ms");
                run.Operations.Add(new OperationStats
                {
                    Name = f.Str(x, "name", p, true, LoadReport.MaxIdChars, true),
                    Count = f.Int(x, "count", p, 0, 1L << 52),
                    CpuMsPerOp = f.Num(x, "cpuMsPerOp", p),
                    P50Ms = f.Num(x, "p50Ms", p),
                    P95Ms = f.Num(x, "p95Ms", p),
                    P99Ms = f.Num(x, "p99Ms", p),
                });
            }
            JsonValue t = f.Obj(o, "tick", path);
            string tp = JsonFields.Join(path, "tick");
            if (t != null)
            {
                f.Known(t, tp, "p50Ms", "p95Ms", "p99Ms", "maxMs");
                run.Tick = new TickStats { P50Ms = f.Num(t, "p50Ms", tp), P95Ms = f.Num(t, "p95Ms", tp), P99Ms = f.Num(t, "p99Ms", tp), MaxMs = f.Num(t, "maxMs", tp) };
            }
            run.GcAllocBytesPerTick = f.NumOrNaN(o, "gcAllocBytesPerTick", path); // null = not measured (the run's unavailable list names it; the summary refuses a NaN that is not named)
            JsonValue m = f.Obj(o, "memoryMb", path);
            string mp = JsonFields.Join(path, "memoryMb");
            if (m != null)
            {
                f.Known(m, mp, "start", "end", "peak");
                run.MemoryMbStart = f.NumOrNaN(m, "start", mp);
                run.MemoryMbEnd = f.NumOrNaN(m, "end", mp);
                run.MemoryMbPeak = f.NumOrNaN(m, "peak", mp);
            }
            JsonValue b = f.Obj(o, "bytesPerSecond", path);
            string bp = JsonFields.Join(path, "bytesPerSecond");
            if (b != null)
            {
                f.Known(b, bp, "upPerPlayer", "downPerPlayer", "upTotal", "downTotal");
                run.BytesPerSecondUpPerPlayer = f.Num(b, "upPerPlayer", bp);
                run.BytesPerSecondDownPerPlayer = f.Num(b, "downPerPlayer", bp);
                run.BytesPerSecondUpTotal = f.Num(b, "upTotal", bp);
                run.BytesPerSecondDownTotal = f.Num(b, "downTotal", bp);
            }
            IReadOnlyList<JsonValue> slo = f.Arr(o, "slo", path, LoadReport.MaxVerdictsPerRun);
            for (int i = 0; i < slo.Count; i++)
            {
                string p = JsonFields.Index(JsonFields.Join(path, "slo"), i);
                JsonValue x = f.AsObject(slo[i], p);
                if (x == null)
                    continue;
                f.Known(x, p, "id", "outcome", "observed", "threshold", "comparison", "statistic");
                var verdict = new LoadSloVerdict { Id = f.Str(x, "id", p, true, LoadReport.MaxIdChars, true) };
                verdict.Threshold = f.NumOrNaN(x, "threshold", p);
                verdict.Comparison = f.Str(x, "comparison", p, false, 4, true);
                verdict.Statistic = f.Str(x, "statistic", p, false, 16, true);
                string oc = f.Str(x, "outcome", p, true, 16);
                if (!LoadSloVerdict.TryParse(oc, out LoadVerdictOutcome outcome))
                    f.Error(JsonFields.Join(p, "outcome"), x.Get("outcome"), "must be \"pass\", \"fail\" or \"noData\"");
                verdict.Outcome = outcome;
                verdict.Observed = f.NumOrNaN(x, "observed", p);
                run.Verdicts.Add(verdict);
            }
            IReadOnlyList<JsonValue> fails = f.Arr(o, "failures", path, LoadReport.MaxFailuresPerRun);
            for (int i = 0; i < fails.Count; i++)
            {
                string p = JsonFields.Index(JsonFields.Join(path, "failures"), i);
                JsonValue x = fails[i];
                if (x.Kind != JsonKind.String)
                    f.Error(p, x, "wrong type: expected a string, found " + JsonFields.KindName(x.Kind));
                else if (!CapacityText.IsText(x.String, LoadReport.MaxTextChars))
                    f.Error(p, x, "too long or contains a control character");
                else
                    run.Failures.Add(x.String);
            }
            run.Invalid = f.Bool(o, "invalid", path);
            run.InvalidReason = o.Get("invalidReason") == null ? "" : f.Str(o, "invalidReason", path, false, LoadReport.MaxTextChars);
            IReadOnlyList<JsonValue> unavailable = f.Arr(o, "unavailable", path, LoadReport.MaxUnavailablePerRun, false);
            for (int i = 0; i < unavailable.Count; i++)
            {
                string p = JsonFields.Index(JsonFields.Join(path, "unavailable"), i);
                JsonValue x = unavailable[i];
                if (x.Kind != JsonKind.String)
                    f.Error(p, x, "wrong type: expected a string, found " + JsonFields.KindName(x.Kind));
                else if (!CapacityText.IsLabel(x.String, LoadReport.MaxIdChars))
                    f.Error(p, x, "must be a printable ASCII label");
                else
                    run.Unavailable.Add(x.String);
            }
            run.MeanActiveBots = f.NumOrNaN(o, "meanActiveBots", path);
            return run;
        }
    }
}
