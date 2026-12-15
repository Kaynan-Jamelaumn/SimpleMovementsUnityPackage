using System;
using System.Collections.Generic;
using System.Globalization;
using GameNet.Telemetry;

namespace GameNet.Capacity
{
    /// <summary>What the game is running as: the build id and the machine class it must be measured for, plus optional extra conditions. A capacity file is judged against it on every load.</summary>
    public sealed class CapacityFileContext
    {
        public string ExpectedBuildId { get; }
        public MachineClassSpec Target { get; }
        public ValidationOptions Options { get; }

        public CapacityFileContext(string expectedBuildId, MachineClassSpec target, ValidationOptions options = null)
        {
            ExpectedBuildId = expectedBuildId ?? "";
            Target = target ?? MachineClassSpec.Dedicated("");
            Options = options;
        }
    }

    public enum CapacityFileState
    {
        /// <summary>There is no capacity file: nothing changes, the placeholders rule.</summary>
        Absent = 0,
        /// <summary>The file was read, its digests matched and its numbers agree with the report summaries; reports that no longer count (other build or class, failing the policy) were dropped with a warning.</summary>
        Loaded = 1,
        /// <summary>The file was refused as a whole (hand-edited numbers, bad digest, unreadable, too large): the placeholders rule.</summary>
        Refused = 2,
    }

    /// <summary>The outcome of loading a capacity file. <see cref="File"/> is never null: it is <see cref="CapacityFile.Empty"/> unless the state is Loaded.</summary>
    public sealed class CapacityFileLoadResult
    {
        public CapacityFileState State { get; }
        public CapacityFile File { get; }
        public IReadOnlyList<string> Errors { get; }

        /// <summary>Warnings: unknown dimensions, dropped reports (with their reasons), ignored limits. Not errors.</summary>
        public IReadOnlyList<string> Warnings { get; }

        internal CapacityFileLoadResult(CapacityFileState state, CapacityFile file, IReadOnlyList<string> errors, IReadOnlyList<string> warnings)
        {
            State = state;
            File = file ?? CapacityFile.Empty;
            Errors = errors ?? new string[0];
            Warnings = warnings ?? new string[0];
        }
    }

    /// <summary>The outcome of applying a report or a limit to a file in memory. When <see cref="Ok"/> is false the file is unchanged and <see cref="Reasons"/> says why (for a report: the validator's reasons).</summary>
    public sealed class CapacityApplyResult
    {
        public bool Ok { get; }
        public CapacityFile File { get; }
        public IReadOnlyList<string> Reasons { get; }
        public IReadOnlyList<string> Warnings { get; }

        internal CapacityApplyResult(bool ok, CapacityFile file, IReadOnlyList<string> reasons, IReadOnlyList<string> warnings)
        {
            Ok = ok;
            File = file;
            Reasons = reasons ?? new string[0];
            Warnings = warnings ?? new string[0];
        }
    }

    /// <summary>
    /// <c>capacity.json</c>: what an operator has APPLIED to the governor: a list of limits, each with the id of the report that justifies it and the validated flag, plus the SUMMARY of each applied report with two digests.
    /// The file is immutable in memory; <see cref="Apply"/> and the other verbs return a new file, and nothing here writes a file or reads a clock (<c>appliedAtUtc</c> is text the operator supplies).
    /// <para>LOADING is the trust gate. <see cref="Parse"/> refuses the WHOLE file (the placeholders then rule) when a summary's digest does not match its content, when a limit claims to be validated by a report that is not in the file, or when a limit's number,
    /// class or bound does not match the report summary it names (a hand-edited number), or when an operator limit claims to be validated. It then RE-VALIDATES every summary with <see cref="LoadReportValidator"/> against the running build and target class;
    /// a report that no longer passes (another build after an upgrade, another machine class, a policy number it fails) is DROPPED with a warning, so its limits stop counting. Limits for unknown dimensions, and limits of source placeholder or live, are dropped with a warning.</para>
    /// <para>HONEST STATEMENT. The digests are checksums, not signatures: they catch a typo, a hand-edited number and a corrupted or truncated file. They do NOT stop somebody with write access who recomputes them, and they cannot prove that the report was produced by a real measurement:
    /// trust in the file is trust in the operator who applied it, exactly as for any other configuration file. <see cref="VerifyAgainst"/> checks the file against the original report when the report file is at hand.</para>
    /// </summary>
    public sealed class CapacityFile
    {
        public const int CurrentSchema = 1;
        public const int MaxLimits = 64;
        public const int MaxReports = 16;

        public static readonly CapacityFile Empty = new CapacityFile(new LoadReportSummary[0], new CapacityLimit[0]);

        public IReadOnlyList<LoadReportSummary> Reports { get; }
        public IReadOnlyList<CapacityLimit> Limits { get; }

        private CapacityFile(IReadOnlyList<LoadReportSummary> reports, IReadOnlyList<CapacityLimit> limits)
        {
            Reports = reports;
            Limits = limits;
        }

        // ---------------------------------------------------------------------------------------------------------------- operator verbs

        /// <summary>
        /// Applies a report. The report must be VALID for <paramref name="context"/> (see <see cref="LoadReportValidator"/>); otherwise nothing changes and the reasons are returned. A valid report becomes one limit per claim of a dimension
        /// the governor knows (the others are ignored with a warning). It SUPERSEDES earlier report limits for the same dimension, class AND load profile (re-measuring the same thing is how a limit moves in either direction); a report of ANOTHER profile
        /// is different evidence and never replaces the stricter measurement (the governor takes the smallest ceiling). Applying the same report twice gives the same file. When the file would hold more than <see cref="MaxReports"/> reports the oldest report of another
        /// machine class is dropped (with a warning), so what Apply writes is always a file that <see cref="Parse"/> accepts.
        /// </summary>
        public CapacityApplyResult Apply(LoadReport report, CapacityFileContext context, string appliedAtUtc, string note)
        {
            if (context == null)
                throw new ArgumentNullException(nameof(context));
            var reasons = new List<string>();
            if (!CapacityText.IsText(appliedAtUtc ?? "", CapacityLimit.MaxAppliedAtChars))
                reasons.Add("input: appliedAtUtc must be text of at most " + CapacityLimit.MaxAppliedAtChars.ToString(CultureInfo.InvariantCulture) + " characters without control characters");
            if (!CapacityText.IsText(note ?? "", CapacityLimit.MaxNoteChars))
                reasons.Add("input: the note must be text of at most " + CapacityLimit.MaxNoteChars.ToString(CultureInfo.InvariantCulture) + " characters without control characters");
            reasons.AddRange(LoadReportValidator.Validate(report, context.ExpectedBuildId, context.Target, context.Options));
            if (reasons.Count > 0)
                return new CapacityApplyResult(false, this, reasons, null);

            LoadReportSummary summary = LoadReportSummary.From(report);
            var warnings = new List<string>();
            string cls = summary.Environment.MachineClass;
            var newLimits = new List<CapacityLimit>();
            foreach (ClaimSummary c in summary.Claims)
            {
                if (!CapacityPlaceholders.IsKnown(c.Unit, c.Scope))
                {
                    warnings.Add("claim for unknown dimension " + CapacityWords.Text(c.Unit) + "/" + CapacityWords.Text(c.Scope) + " ignored");
                    continue;
                }
                CapacityDimension.TryCreate(c.Unit, c.Scope, cls, out CapacityDimension dim);
                newLimits.Add(new CapacityLimit(dim, c.Value, CapacitySource.Report, true, summary.ReportId, appliedAtUtc ?? "", note ?? "", c.Bound, c.Profile, summary.Environment.DevelopmentBuild));
            }
            var limits = new List<CapacityLimit>();
            foreach (CapacityLimit l in Limits)
            {
                bool superseded = false;
                if (l.Source == CapacitySource.Report)
                {
                    if (string.Equals(l.ReportId, summary.ReportId, StringComparison.Ordinal))
                        superseded = true;
                    foreach (CapacityLimit n in newLimits)
                        if (n.Dimension.Equals(l.Dimension) && string.Equals(n.Profile, l.Profile, StringComparison.Ordinal))
                            superseded = true;
                }
                if (!superseded)
                    limits.Add(l);
            }
            limits.AddRange(newLimits);
            while (CountReports(limits) > MaxReports)
            {
                string victim = OldestOtherReport(limits, summary.ReportId, cls);
                if (victim == null)
                    break;
                limits.RemoveAll(l => l.Source == CapacitySource.Report && string.Equals(l.ReportId, victim, StringComparison.Ordinal));
                warnings.Add("the file would hold more than " + MaxReports.ToString(CultureInfo.InvariantCulture) + " reports: the oldest report '" + CapacityText.Clean(victim, 40) + "' and its limits were dropped");
            }
            if (limits.Count > MaxLimits)
                return new CapacityApplyResult(false, this, new[] { "input: the file would hold more than " + MaxLimits.ToString(CultureInfo.InvariantCulture) + " limits" }, null);
            return new CapacityApplyResult(true, Rebuild(limits, newLimits.Count > 0 ? summary : null, summary.ReportId), null, warnings);
        }

        /// <summary>Adds an OPERATOR limit: it can only lower. A value that is not finite or is negative is refused. An existing operator limit for the same dimension is replaced.</summary>
        public CapacityApplyResult WithOperatorLimit(CapacityDimension dimension, double value, string appliedAtUtc, string note)
        {
            if (dimension == null)
                throw new ArgumentNullException(nameof(dimension));
            var reasons = new List<string>();
            if (!CapacityText.IsFinite(value) || value < 0)
                reasons.Add("input: an operator limit must be a finite number, not negative");
            if (!CapacityText.IsText(appliedAtUtc ?? "", CapacityLimit.MaxAppliedAtChars))
                reasons.Add("input: appliedAtUtc must be text of at most " + CapacityLimit.MaxAppliedAtChars.ToString(CultureInfo.InvariantCulture) + " characters without control characters");
            if (!CapacityText.IsText(note ?? "", CapacityLimit.MaxNoteChars))
                reasons.Add("input: the note must be text of at most " + CapacityLimit.MaxNoteChars.ToString(CultureInfo.InvariantCulture) + " characters without control characters");
            if (reasons.Count > 0)
                return new CapacityApplyResult(false, this, reasons, null);
            var limits = new List<CapacityLimit>();
            foreach (CapacityLimit l in Limits)
                if (!(l.Source == CapacitySource.Operator && l.Dimension.Equals(dimension)))
                    limits.Add(l);
            limits.Add(new CapacityLimit(dimension, value, CapacitySource.Operator, false, "", appliedAtUtc ?? "", note ?? ""));
            if (limits.Count > MaxLimits)
                return new CapacityApplyResult(false, this, new[] { "input: the file would hold more than " + MaxLimits.ToString(CultureInfo.InvariantCulture) + " limits" }, null);
            return new CapacityApplyResult(true, Rebuild(limits, null, null), null, null);
        }

        /// <summary>Removes the report with this id and every limit it justifies (the way back to the placeholders).</summary>
        public CapacityFile RemoveReport(string reportId)
        {
            var limits = new List<CapacityLimit>();
            foreach (CapacityLimit l in Limits)
                if (!(l.Source == CapacitySource.Report && string.Equals(l.ReportId, reportId, StringComparison.Ordinal)))
                    limits.Add(l);
            return Rebuild(limits, null, null);
        }

        // keeps only the summaries that some report limit still refers to; adds the new one
        private CapacityFile Rebuild(List<CapacityLimit> limits, LoadReportSummary added, string addedId)
        {
            var reports = new List<LoadReportSummary>();
            foreach (LoadReportSummary s in Reports)
            {
                if (added != null && string.Equals(s.ReportId, addedId, StringComparison.Ordinal))
                    continue;
                if (UsedBy(limits, s.ReportId))
                    reports.Add(s);
            }
            if (added != null && UsedBy(limits, added.ReportId))
                reports.Add(added);
            reports.Sort((a, b) => string.CompareOrdinal(a.ReportId, b.ReportId));
            limits.Sort(CompareLimits);
            return new CapacityFile(reports, limits);
        }

        private static int CountReports(List<CapacityLimit> limits)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (CapacityLimit l in limits)
                if (l.Source == CapacitySource.Report)
                    ids.Add(l.ReportId);
            return ids.Count;
        }

        // the report to drop when there are too many: other machine classes first (they cannot apply to this target anyway), then the oldest applied-at text, then the id
        private static string OldestOtherReport(List<CapacityLimit> limits, string keepId, string keepClass)
        {
            string best = null;
            bool bestSameClass = true;
            string bestAt = "";
            foreach (CapacityLimit l in limits)
            {
                if (l.Source != CapacitySource.Report || string.Equals(l.ReportId, keepId, StringComparison.Ordinal))
                    continue;
                bool same = string.Equals(l.Dimension.Class, keepClass, StringComparison.Ordinal);
                int c = best == null ? -1 : same.CompareTo(bestSameClass);
                if (c == 0)
                    c = string.CompareOrdinal(l.AppliedAtUtc, bestAt);
                if (c == 0)
                    c = string.CompareOrdinal(l.ReportId, best);
                if (best == null || c < 0)
                {
                    best = l.ReportId;
                    bestSameClass = same;
                    bestAt = l.AppliedAtUtc;
                }
            }
            return best;
        }

        private static bool UsedBy(List<CapacityLimit> limits, string reportId)
        {
            foreach (CapacityLimit l in limits)
                if (l.Source == CapacitySource.Report && string.Equals(l.ReportId, reportId, StringComparison.Ordinal))
                    return true;
            return false;
        }

        private static int CompareLimits(CapacityLimit a, CapacityLimit b)
        {
            int c = string.CompareOrdinal(CapacityWords.Text(a.Source), CapacityWords.Text(b.Source));
            if (c != 0)
                return c;
            c = ((int)a.Dimension.Unit).CompareTo((int)b.Dimension.Unit);
            if (c != 0)
                return c;
            c = ((int)a.Dimension.Scope).CompareTo((int)b.Dimension.Scope);
            if (c != 0)
                return c;
            c = string.CompareOrdinal(a.Dimension.Class, b.Dimension.Class);
            if (c != 0)
                return c;
            c = string.CompareOrdinal(a.Profile, b.Profile);
            return c != 0 ? c : string.CompareOrdinal(a.ReportId, b.ReportId);
        }

        /// <summary>Compares the file with the original report file: the reasons (empty = the report named in the file is exactly the report given).</summary>
        public IReadOnlyList<string> VerifyAgainst(LoadReport report)
        {
            var reasons = new List<string>();
            if (report == null)
            {
                reasons.Add("there is no report to compare with");
                return reasons;
            }
            LoadReportSummary mine = null;
            foreach (LoadReportSummary s in Reports)
                if (string.Equals(s.ReportId, report.ReportId, StringComparison.Ordinal))
                    mine = s;
            if (mine == null)
            {
                reasons.Add("the file holds no report with id '" + CapacityText.Clean(report.ReportId, 40) + "'");
                return reasons;
            }
            LoadReportSummary fresh = LoadReportSummary.From(report);
            if (!string.Equals(fresh.ReportDigest, mine.ReportDigest, StringComparison.Ordinal))
                reasons.Add("the report digest in the file is not the digest of this report: it is another report, or this one was edited");
            if (!string.Equals(fresh.SummaryDigest, mine.SummaryDigest, StringComparison.Ordinal))
                reasons.Add("the summary in the file does not match the summary of this report");
            return reasons;
        }

        // ---------------------------------------------------------------------------------------------------------------- write

        /// <summary>The canonical JSON of the file (fixed member order, sorted lists, invariant numbers).</summary>
        public string ToJson()
        {
            var w = new JsonWriter();
            w.BeginObject();
            w.Name("schema").Number((long)CurrentSchema);
            w.Name("reports").BeginArray();
            foreach (LoadReportSummary s in Reports)
                s.Write(w, true);
            w.EndArray();
            w.Name("limits").BeginArray();
            foreach (CapacityLimit l in Limits)
            {
                w.BeginObject();
                w.Name("unit").String(CapacityWords.Text(l.Dimension.Unit));
                w.Name("scope").String(CapacityWords.Text(l.Dimension.Scope));
                w.Name("class").String(l.Dimension.Class);
                w.Name("value").Number(l.Value);
                w.Name("source").String(CapacityWords.Text(l.Source));
                w.Name("validated").Bool(l.Validated);
                w.Name("reportId").String(l.ReportId);
                w.Name("appliedAtUtc").String(l.AppliedAtUtc);
                w.Name("note").String(l.Note);
                w.Name("bound").String(CapacityWords.Text(l.Bound));
                w.EndObject();
            }
            w.EndArray();
            w.EndObject();
            return w.ToString();
        }

        // ---------------------------------------------------------------------------------------------------------------- read

        /// <summary>Reads a capacity file from disk. A missing file is <see cref="CapacityFileState.Absent"/> (not an error). A file over the size limit is refused without being read. Never throws.</summary>
        public static CapacityFileLoadResult ReadFile(string path, CapacityFileContext context)
        {
            string text = BoundedFile.ReadText(path, out bool missing, out string error);
            if (text == null)
            {
                if (missing)
                    return new CapacityFileLoadResult(CapacityFileState.Absent, Empty, null, null);
                return Refused(error ?? "cannot read the file");
            }
            return Parse(text, context);
        }

        private static CapacityFileLoadResult Refused(string error) => new CapacityFileLoadResult(CapacityFileState.Refused, Empty, new[] { error }, null);

        /// <summary>Reads and checks a capacity file (see the class remarks). Never throws.</summary>
        public static CapacityFileLoadResult Parse(string text, CapacityFileContext context)
        {
            try
            {
                return ParseCore(text, context ?? new CapacityFileContext("", MachineClassSpec.Dedicated("")));
            }
            catch (Exception e)
            {
                return Refused("the file could not be examined (" + e.GetType().Name + ")");
            }
        }

        private static CapacityFileLoadResult ParseCore(string text, CapacityFileContext ctx)
        {
            if (text == null)
                return Refused("no text");
            if (text.Length > MiniJson.MaxChars)
                return Refused("the capacity file is " + text.Length.ToString(CultureInfo.InvariantCulture) + " characters, more than the limit of " + MiniJson.MaxChars.ToString(CultureInfo.InvariantCulture) + ": refused without parsing it");
            if (!MiniJson.TryParse(text, out JsonValue root, out string parseError))
                return Refused("not valid JSON for a capacity file: " + CapacityText.Clean(parseError, LoadReportJson.MaxErrorChars));
            var f = new JsonFields();
            JsonValue o = f.AsObject(root, "");
            if (o == null)
            {
                f.Finish();
                return new CapacityFileLoadResult(CapacityFileState.Refused, Empty, f.Errors, f.Warnings);
            }
            f.Known(o, "", "schema", "reports", "limits");
            long schema = f.Int(o, "schema", "", int.MinValue, int.MaxValue);
            if (!f.Failed && schema != CurrentSchema)
                f.Error("schema", o.Get("schema"), "unsupported capacity file schema " + schema.ToString(CultureInfo.InvariantCulture) + " (supported: " + CurrentSchema.ToString(CultureInfo.InvariantCulture) + ")");

            var summaries = new List<LoadReportSummary>();
            var byId = new Dictionary<string, LoadReportSummary>(StringComparer.Ordinal);
            IReadOnlyList<JsonValue> reports = f.Arr(o, "reports", "", MaxReports);
            for (int i = 0; i < reports.Count; i++)
            {
                string p = JsonFields.Index("reports", i);
                JsonValue ro = f.AsObject(reports[i], p);
                if (ro == null)
                    continue;
                LoadReportSummary s = LoadReportSummary.Read(ro, p, f);
                if (f.Failed)
                    continue;
                if (!s.DigestMatches())
                    f.Error(p, ro, "the summary digest does not match the content: the file was edited or damaged (refused as a whole)");
                else if (byId.ContainsKey(s.ReportId))
                    f.Error(p, ro, "report id '" + CapacityText.Clean(s.ReportId, 40) + "' appears twice");
                else
                {
                    byId[s.ReportId] = s;
                    summaries.Add(s);
                }
            }

            var parsed = new List<CapacityLimit>();
            IReadOnlyList<JsonValue> limits = f.Arr(o, "limits", "", MaxLimits);
            for (int i = 0; i < limits.Count; i++)
            {
                string p = JsonFields.Index("limits", i);
                JsonValue lo = f.AsObject(limits[i], p);
                if (lo == null)
                    continue;
                f.Known(lo, p, "unit", "scope", "class", "value", "source", "validated", "reportId", "appliedAtUtc", "note", "bound");
                string unitText = f.Str(lo, "unit", p, true, 32);
                string scopeText = f.Str(lo, "scope", p, true, 32);
                string cls = f.Str(lo, "class", p, true, CapacityDimension.MaxClassChars, true);
                double value = f.Num(lo, "value", p);
                string sourceText = f.Str(lo, "source", p, true, 16);
                bool validated = f.Bool(lo, "validated", p);
                string reportId = f.Str(lo, "reportId", p, true, LoadReport.MaxIdChars, true);
                string at = f.Str(lo, "appliedAtUtc", p, true, CapacityLimit.MaxAppliedAtChars);
                string note = f.Str(lo, "note", p, true, CapacityLimit.MaxNoteChars);
                string boundText = f.Str(lo, "bound", p, true, 16);
                if (f.Failed)
                    continue;
                if (!CapacityWords.TryParse(sourceText, out CapacitySource source))
                {
                    f.Error(JsonFields.Join(p, "source"), lo.Get("source"), "unknown source (placeholder, report, operator or live)");
                    continue;
                }
                if (!CapacityWords.TryParse(boundText, out BoundKind bound))
                {
                    f.Error(JsonFields.Join(p, "bound"), lo.Get("bound"), "must be \"lower\" or \"known\"");
                    continue;
                }
                if (!CapacityWords.TryParse(unitText, out CapacityUnit unit) || !CapacityWords.TryParse(scopeText, out CapacityScope scope) || !CapacityPlaceholders.IsKnown(unit, scope))
                {
                    f.Warn(p, lo, "limit for unknown dimension '" + CapacityText.Clean(unitText, 20) + "/" + CapacityText.Clean(scopeText, 20) + "' ignored");
                    continue;
                }
                if (value < 0)
                {
                    f.Error(JsonFields.Join(p, "value"), lo.Get("value"), "a limit cannot be negative");
                    continue;
                }
                CapacityDimension.TryCreate(unit, scope, cls, out CapacityDimension dim);
                if (source == CapacitySource.Placeholder || source == CapacitySource.Live)
                {
                    f.Warn(p, lo, "a " + CapacityWords.Text(source) + " limit is not stored in a capacity file: ignored");
                    continue;
                }
                if (source == CapacitySource.Operator)
                {
                    if (validated)
                    {
                        f.Error(JsonFields.Join(p, "validated"), lo.Get("validated"), "an operator limit cannot be validated (only a report validates): the file was edited (refused as a whole)");
                        continue;
                    }
                    parsed.Add(new CapacityLimit(dim, value, source, false, "", at, note, bound));
                    continue;
                }
                // source = report
                if (!validated)
                {
                    f.Warn(p, lo, "a report limit that is not validated counts for nothing: ignored");
                    continue;
                }
                if (!byId.TryGetValue(reportId, out LoadReportSummary summary))
                {
                    f.Error(JsonFields.Join(p, "reportId"), lo.Get("reportId"), "the limit claims to be validated by report '" + CapacityText.Clean(reportId, 40) + "', which is not in the file (refused as a whole)");
                    continue;
                }
                ClaimSummary claim = null;
                foreach (ClaimSummary c in summary.Claims)
                    if (c.Unit == unit && c.Scope == scope)
                        claim = c;
                if (claim == null || claim.Value != value || claim.Bound != bound || !string.Equals(summary.Environment.MachineClass, cls, StringComparison.Ordinal))
                {
                    f.Error(p, lo, "the limit's number, bound or machine class does not match the report summary '" + CapacityText.Clean(reportId, 40) + "' (hand-edited; refused as a whole)");
                    continue;
                }
                parsed.Add(new CapacityLimit(dim, value, source, true, reportId, at, note, bound, claim.Profile, summary.Environment.DevelopmentBuild)); // the profile and the build kind come from the digest-checked summary, never from the limit's own text
            }
            f.Finish();
            if (f.Failed)
                return new CapacityFileLoadResult(CapacityFileState.Refused, Empty, f.Errors, f.Warnings);

            // every summary must pass the validator again, against THIS build and class; one that does not is dropped with its limits
            var warnings = new List<string>(f.Warnings);
            var dropped = new HashSet<string>(StringComparer.Ordinal);
            foreach (LoadReportSummary s in summaries)
            {
                IReadOnlyList<string> reasons = LoadReportValidator.ValidateSummary(s, ctx.ExpectedBuildId, ctx.Target, ctx.Options);
                if (reasons.Count > 0)
                {
                    dropped.Add(s.ReportId);
                    warnings.Add("report '" + CapacityText.Clean(s.ReportId, 40) + "' no longer counts and its limits were dropped: " + string.Join("; ", Shorten(reasons)));
                }
            }
            var keptLimits = new List<CapacityLimit>();
            foreach (CapacityLimit l in parsed)
                if (!(l.Source == CapacitySource.Report && dropped.Contains(l.ReportId)))
                    keptLimits.Add(l);
            var keptReports = new List<LoadReportSummary>();
            foreach (LoadReportSummary s in summaries)
                if (!dropped.Contains(s.ReportId) && UsedBy(keptLimits, s.ReportId))
                    keptReports.Add(s);
            keptLimits.Sort(CompareLimits);
            return new CapacityFileLoadResult(CapacityFileState.Loaded, new CapacityFile(keptReports, keptLimits), null, warnings);
        }

        private static string[] Shorten(IReadOnlyList<string> reasons)
        {
            int n = Math.Min(reasons.Count, 4);
            var a = new string[n + (reasons.Count > n ? 1 : 0)];
            for (int i = 0; i < n; i++)
                a[i] = reasons[i];
            if (reasons.Count > n)
                a[n] = "and " + (reasons.Count - n).ToString(CultureInfo.InvariantCulture) + " more";
            return a;
        }
    }
}
