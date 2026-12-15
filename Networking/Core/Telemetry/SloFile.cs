using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace GameNet.Telemetry
{
    /// <summary>What a target measures: the current value, the rate or the increase of a counter over a window, or a percentile of a histogram over a window.</summary>
    public enum SloStatistic
    {
        Value = 0,
        Rate = 1,
        Increase = 2,
        Quantile = 3,
    }

    public enum SloComparison
    {
        Less,
        LessOrEqual,
        Greater,
        GreaterOrEqual,
        Equal,
        NotEqual,
    }

    public enum SloSeverity
    {
        Info = 0,
        Ticket = 1,
        Page = 2,
    }

    /// <summary>How the series that match a target are combined into one number. <c>Auto</c> sums counters and histograms and takes the largest gauge.</summary>
    public enum SloAggregate
    {
        Auto = 0,
        Sum = 1,
        Max = 2,
        Min = 3,
        Average = 4,
    }

    /// <summary>
    /// One service level target: "<c>metric</c>, <c>statistic</c> over <c>window</c>, must be <c>comparison</c> <c>threshold</c>". It is plain data with no behaviour except <see cref="Holds"/>, so the same file can drive an alert-rule generator,
    /// the pass criteria of a load run and a capacity governor's live guard.
    /// </summary>
    public sealed class SloTarget
    {
        public string Id { get; }
        public string Metric { get; }

        /// <summary>Only series that have all these labels count (exact values); series with more labels are included.</summary>
        public IReadOnlyList<KeyValuePair<string, string>> Labels { get; }

        public SloStatistic Statistic { get; }

        /// <summary>For <see cref="SloStatistic.Quantile"/>: the percentile, 0 &lt; p &lt; 100 (99 = p99).</summary>
        public double Percentile { get; }

        public SloComparison Comparison { get; }
        public double Threshold { get; }

        /// <summary>Look-back in milliseconds for rate, increase and percentiles; 0 = since the process started. Ignored by <see cref="SloStatistic.Value"/>.</summary>
        public long WindowMs { get; }

        public SloSeverity Severity { get; }
        public SloAggregate Aggregate { get; }

        /// <summary>True when "no data" (the metric does not exist, or no observation in the window) counts as a failure; the default is that it does not.</summary>
        public bool MissingFails { get; }

        public string Description { get; }

        /// <summary>
        /// True when no code emits the metric yet (the catalog says Planned): the target is listed, evaluated and shown as NO DATA, but its missing data does not count as a failure even if <see cref="MissingFails"/> is set. The day the emitter
        /// ships, the flag goes (the default file takes it from the catalog) and a silent metric starts to fail. Until then nothing about this target is a verdict: it is a placeholder for a rule, and every scrape says how many there are.
        /// </summary>
        public bool Planned { get; }

        public SloTarget(string id, string metric, IEnumerable<KeyValuePair<string, string>> labels, SloStatistic statistic, double percentile, SloComparison comparison, double threshold,
            long windowMs, SloSeverity severity, SloAggregate aggregate, bool missingFails, string description, bool planned = false)
        {
            Planned = planned;
            Id = id ?? throw new ArgumentNullException(nameof(id));
            Metric = metric ?? throw new ArgumentNullException(nameof(metric));
            var list = new List<KeyValuePair<string, string>>(labels ?? new KeyValuePair<string, string>[0]);
            list.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));
            Labels = list;
            Statistic = statistic;
            Percentile = percentile;
            Comparison = comparison;
            Threshold = threshold;
            WindowMs = Math.Max(0, windowMs);
            Severity = severity;
            Aggregate = aggregate;
            MissingFails = missingFails;
            Description = description ?? "";
        }

        /// <summary>The statistic as written in the file: <c>value</c>, <c>rate</c>, <c>increase</c>, <c>p99</c>, <c>p99.9</c>.</summary>
        public string StatisticText => Statistic == SloStatistic.Quantile ? "p" + NumberText.Json(Percentile) : Statistic == SloStatistic.Rate ? "rate" : Statistic == SloStatistic.Increase ? "increase" : "value";

        public string ComparisonText
        {
            get
            {
                switch (Comparison)
                {
                    case SloComparison.Less: return "<";
                    case SloComparison.LessOrEqual: return "<=";
                    case SloComparison.Greater: return ">";
                    case SloComparison.GreaterOrEqual: return ">=";
                    case SloComparison.Equal: return "==";
                    default: return "!=";
                }
            }
        }

        /// <summary>True when <paramref name="observed"/> satisfies the target. Equality tolerates floating-point noise (1e-9 relative).</summary>
        public bool Holds(double observed)
        {
            if (double.IsNaN(observed))
                return false;
            switch (Comparison)
            {
                case SloComparison.Less: return observed < Threshold;
                case SloComparison.LessOrEqual: return observed <= Threshold;
                case SloComparison.Greater: return observed > Threshold;
                case SloComparison.GreaterOrEqual: return observed >= Threshold;
                case SloComparison.Equal: return Near(observed, Threshold);
                default: return !Near(observed, Threshold);
            }
        }

        private static bool Near(double a, double b) => Math.Abs(a - b) <= 1e-9 * Math.Max(1.0, Math.Max(Math.Abs(a), Math.Abs(b)));
    }

    /// <summary>A problem found in an SLO file, with the place it was found (1-based; 0 when not tied to a place).</summary>
    public sealed class SloIssue
    {
        public int Line { get; }
        public int Column { get; }
        public string Message { get; }

        public SloIssue(int line, int column, string message)
        {
            Line = line;
            Column = column;
            Message = message;
        }

        public override string ToString() => Line > 0 ? "line " + Line.ToString(CultureInfo.InvariantCulture) + ", column " + Column.ToString(CultureInfo.InvariantCulture) + ": " + Message : Message;
    }

    public sealed class SloFormatException : Exception
    {
        public IReadOnlyList<SloIssue> Issues { get; }

        public SloFormatException(IReadOnlyList<SloIssue> issues) : base(Describe(issues))
        {
            Issues = issues;
        }

        private static string Describe(IReadOnlyList<SloIssue> issues)
        {
            var sb = new StringBuilder("The SLO file has " + issues.Count.ToString(CultureInfo.InvariantCulture) + " problem(s):");
            for (int i = 0; i < issues.Count && i < 10; i++)
                sb.Append("\n  ").Append(issues[i]);
            return sb.ToString();
        }
    }

    /// <summary>
    /// The service level targets of a server in a small, neutral file (<c>slo.json</c>, strict JSON, parsed by hand: <see cref="MiniJson"/>):
    /// <code>{ "version": 1, "name": "default", "basis": "...", "targets": [ { "id": "login_p99", "metric": "sm_login_seconds", "statistic": "p99", "comparison": "&lt;=", "threshold": 2.0, "window": "5m", "severity": "page" } ] }</code>
    /// Per target: <c>id</c> (lower-case token, unique), <c>metric</c>, optional <c>labels</c> (exact-match filter), <c>statistic</c> (<c>value</c>, <c>rate</c>, <c>increase</c>, <c>p50</c>, <c>p95</c>, <c>p99</c>, <c>p99.9</c>...), <c>comparison</c>
    /// (<c>&lt; &lt;= &gt; &gt;= == !=</c> or <c>lt le gt ge eq ne</c>), <c>threshold</c>, optional <c>window</c> (<c>30s</c>, <c>5m</c>, <c>1h</c>, <c>1d</c>, or seconds as a number; none = since start), <c>severity</c> (<c>page</c>, <c>ticket</c>, <c>info</c>),
    /// <c>aggregate</c> (<c>auto</c>, <c>sum</c>, <c>max</c>, <c>min</c>, <c>avg</c>), <c>missing</c> (<c>pass</c> or <c>fail</c>: what no data means), <c>planned</c> (true: no code emits the metric yet, so no data is shown but never fails) and <c>description</c>. An unknown field is an ERROR (a misspelt <c>treshold</c> must not silently
    /// weaken a target). All problems are collected, each with its line and column. The model says what to measure and what is good; it says nothing about HOW it is enforced.
    /// </summary>
    public sealed class SloFile
    {
        public const int CurrentVersion = 1;
        public const int MaxTargets = 64;

        public int Version { get; }
        public string Name { get; }

        /// <summary>Where the numbers come from (policy target, measurement, placeholder): a file's thresholds must never pass for measurements.</summary>
        public string Basis { get; }

        public IReadOnlyList<SloTarget> Targets { get; }

        public SloFile(string name, string basis, IEnumerable<SloTarget> targets)
        {
            Version = CurrentVersion;
            Name = name ?? "";
            Basis = basis ?? "";
            Targets = new List<SloTarget>(targets ?? throw new ArgumentNullException(nameof(targets)));
        }

        public SloTarget Find(string id)
        {
            foreach (SloTarget t in Targets)
                if (string.Equals(t.Id, id, StringComparison.Ordinal))
                    return t;
            return null;
        }

        // ---- parsing ----

        /// <summary>Parses and validates; throws <see cref="SloFormatException"/> with every problem found.</summary>
        public static SloFile Parse(string text)
        {
            if (TryParse(text, out SloFile file, out IReadOnlyList<SloIssue> issues))
                return file;
            throw new SloFormatException(issues);
        }

        public static bool TryParse(string text, out SloFile file, out IReadOnlyList<SloIssue> issues)
        {
            file = null;
            var found = new List<SloIssue>();
            issues = found;
            JsonValue root;
            try
            {
                root = MiniJson.Parse(text);
            }
            catch (JsonParseException e)
            {
                found.Add(new SloIssue(e.Line, e.Column, e.Message));
                return false;
            }
            if (root.Kind != JsonKind.Object)
            {
                found.Add(new SloIssue(root.Line, root.Column, "The file must be a JSON object."));
                return false;
            }

            string name = "";
            string basis = "";
            JsonValue targetsValue = null;
            foreach (JsonMember m in root.Members)
            {
                switch (m.Name)
                {
                    case "version":
                        if (m.Value.Kind != JsonKind.Number || m.Value.Number != CurrentVersion)
                            found.Add(new SloIssue(m.Value.Line, m.Value.Column, "'version' must be the number " + CurrentVersion.ToString(CultureInfo.InvariantCulture) + "."));
                        break;
                    case "name":
                        name = ReadText(m, 64, found);
                        break;
                    case "basis":
                        basis = ReadText(m, 400, found);
                        break;
                    case "targets":
                        targetsValue = m.Value;
                        break;
                    default:
                        found.Add(new SloIssue(m.Line, m.Column, "Unknown field '" + Shown(m.Name) + "' (allowed: version, name, basis, targets)."));
                        break;
                }
            }
            var targets = new List<SloTarget>();
            if (targetsValue == null)
                found.Add(new SloIssue(root.Line, root.Column, "'targets' is missing."));
            else if (targetsValue.Kind != JsonKind.Array)
                found.Add(new SloIssue(targetsValue.Line, targetsValue.Column, "'targets' must be an array."));
            else
            {
                if (targetsValue.Items.Count == 0)
                    found.Add(new SloIssue(targetsValue.Line, targetsValue.Column, "'targets' is empty."));
                if (targetsValue.Items.Count > MaxTargets)
                    found.Add(new SloIssue(targetsValue.Line, targetsValue.Column, "More than " + MaxTargets.ToString(CultureInfo.InvariantCulture) + " targets."));
                var ids = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < targetsValue.Items.Count && i < MaxTargets; i++)
                {
                    SloTarget t = ParseTarget(targetsValue.Items[i], found);
                    if (t == null)
                        continue;
                    if (!ids.Add(t.Id))
                        found.Add(new SloIssue(targetsValue.Items[i].Line, targetsValue.Items[i].Column, "Duplicate target id '" + t.Id + "'."));
                    targets.Add(t);
                }
            }
            if (found.Count > 0)
                return false;
            file = new SloFile(name, basis, targets);
            return true;
        }

        private static string Shown(string s) => s.Length <= 40 ? s : s.Substring(0, 40) + "...";

        private static string ReadText(JsonMember m, int max, List<SloIssue> issues)
        {
            if (m.Value.Kind != JsonKind.String)
            {
                issues.Add(new SloIssue(m.Value.Line, m.Value.Column, "'" + m.Name + "' must be a string."));
                return "";
            }
            if (m.Value.String.Length > max)
                issues.Add(new SloIssue(m.Value.Line, m.Value.Column, "'" + m.Name + "' is longer than " + max.ToString(CultureInfo.InvariantCulture) + " characters."));
            return m.Value.String;
        }

        private static SloTarget ParseTarget(JsonValue v, List<SloIssue> issues)
        {
            if (v.Kind != JsonKind.Object)
            {
                issues.Add(new SloIssue(v.Line, v.Column, "A target must be an object."));
                return null;
            }
            int before = issues.Count;
            string id = null, metric = null, description = "";
            var labels = new List<KeyValuePair<string, string>>();
            SloStatistic statistic = SloStatistic.Value;
            double percentile = 0;
            bool haveStatistic = false, haveComparison = false, haveThreshold = false;
            SloComparison comparison = SloComparison.LessOrEqual;
            double threshold = 0;
            long windowMs = 0;
            SloSeverity severity = SloSeverity.Ticket;
            SloAggregate aggregate = SloAggregate.Auto;
            bool missingFails = false;
            bool planned = false;

            foreach (JsonMember m in v.Members)
            {
                JsonValue x = m.Value;
                switch (m.Name)
                {
                    case "id":
                        id = ReadToken(m, 48, issues);
                        break;
                    case "metric":
                        if (x.Kind != JsonKind.String || !MetricNameParser.IsValidFamilyName(x.String))
                            issues.Add(new SloIssue(x.Line, x.Column, "'metric' must be a metric name such as sm_login_seconds."));
                        else
                            metric = x.String;
                        break;
                    case "labels":
                        ReadLabels(x, labels, issues);
                        break;
                    case "statistic":
                        if (x.Kind == JsonKind.String && TryParseStatistic(x.String, out statistic, out percentile))
                            haveStatistic = true;
                        else
                            issues.Add(new SloIssue(x.Line, x.Column, "'statistic' must be value, rate, increase or a percentile such as p50, p95, p99, p99.9."));
                        break;
                    case "comparison":
                        if (x.Kind == JsonKind.String && TryParseComparison(x.String, out comparison))
                            haveComparison = true;
                        else
                            issues.Add(new SloIssue(x.Line, x.Column, "'comparison' must be one of < <= > >= == != (or lt le gt ge eq ne)."));
                        break;
                    case "threshold":
                        if (x.Kind == JsonKind.Number)
                        {
                            threshold = x.Number;
                            haveThreshold = true;
                        }
                        else
                            issues.Add(new SloIssue(x.Line, x.Column, "'threshold' must be a number."));
                        break;
                    case "window":
                        if (!TryParseWindow(x, out windowMs, out string windowError))
                            issues.Add(new SloIssue(x.Line, x.Column, windowError));
                        break;
                    case "severity":
                        if (x.Kind == JsonKind.String && TryParseSeverity(x.String, out severity))
                        {
                        }
                        else
                            issues.Add(new SloIssue(x.Line, x.Column, "'severity' must be page, ticket or info."));
                        break;
                    case "aggregate":
                        if (x.Kind == JsonKind.String && TryParseAggregate(x.String, out aggregate))
                        {
                        }
                        else
                            issues.Add(new SloIssue(x.Line, x.Column, "'aggregate' must be auto, sum, max, min or avg."));
                        break;
                    case "missing":
                        if (x.Kind == JsonKind.String && (x.String == "pass" || x.String == "fail"))
                            missingFails = x.String == "fail";
                        else
                            issues.Add(new SloIssue(x.Line, x.Column, "'missing' must be pass or fail."));
                        break;
                    case "planned":
                        if (x.Kind == JsonKind.Bool)
                            planned = x.Bool;
                        else
                            issues.Add(new SloIssue(x.Line, x.Column, "'planned' must be true or false."));
                        break;
                    case "description":
                        description = ReadText(m, 200, issues);
                        break;
                    default:
                        issues.Add(new SloIssue(m.Line, m.Column, "Unknown field '" + Shown(m.Name) + "' in a target (allowed: id, metric, labels, statistic, comparison, threshold, window, severity, aggregate, missing, planned, description)."));
                        break;
                }
            }
            if (id == null && !HasMember(v, "id"))
                issues.Add(new SloIssue(v.Line, v.Column, "A target needs an 'id'."));
            if (metric == null && !HasMember(v, "metric"))
                issues.Add(new SloIssue(v.Line, v.Column, "Target '" + (id ?? "?") + "' needs a 'metric'."));
            if (!haveStatistic && !HasMember(v, "statistic"))
                issues.Add(new SloIssue(v.Line, v.Column, "Target '" + (id ?? "?") + "' needs a 'statistic'."));
            if (!haveComparison && !HasMember(v, "comparison"))
                issues.Add(new SloIssue(v.Line, v.Column, "Target '" + (id ?? "?") + "' needs a 'comparison'."));
            if (!haveThreshold && !HasMember(v, "threshold"))
                issues.Add(new SloIssue(v.Line, v.Column, "Target '" + (id ?? "?") + "' needs a 'threshold'."));
            if (issues.Count > before || id == null || metric == null)
                return null;
            return new SloTarget(id, metric, labels, statistic, percentile, comparison, threshold, windowMs, severity, aggregate, missingFails, description, planned);
        }

        private static bool HasMember(JsonValue o, string name) => o.Get(name) != null;

        private static string ReadToken(JsonMember m, int max, List<SloIssue> issues)
        {
            JsonValue x = m.Value;
            if (x.Kind != JsonKind.String || x.String.Length == 0 || x.String.Length > max || !IsToken(x.String))
            {
                issues.Add(new SloIssue(x.Line, x.Column, "'" + m.Name + "' must be lower-case letters, digits and underscores, starting with a letter, up to " + max.ToString(CultureInfo.InvariantCulture) + " characters."));
                return null;
            }
            return x.String;
        }

        private static bool IsToken(string s)
        {
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                bool ok = (c >= 'a' && c <= 'z') || (i > 0 && ((c >= '0' && c <= '9') || c == '_'));
                if (!ok)
                    return false;
            }
            return true;
        }

        private static void ReadLabels(JsonValue x, List<KeyValuePair<string, string>> labels, List<SloIssue> issues)
        {
            if (x.Kind != JsonKind.Object)
            {
                issues.Add(new SloIssue(x.Line, x.Column, "'labels' must be an object of label key to value."));
                return;
            }
            if (x.Members.Count > MetricNameParser.MaxLabels)
                issues.Add(new SloIssue(x.Line, x.Column, "At most " + MetricNameParser.MaxLabels.ToString(CultureInfo.InvariantCulture) + " labels."));
            foreach (JsonMember l in x.Members)
            {
                if (!MetricNameParser.IsValidLabelKey(l.Name))
                    issues.Add(new SloIssue(l.Line, l.Column, "'" + Shown(l.Name) + "' is not a label key."));
                else if (MetricNameParser.IsForbiddenLabelKey(l.Name))
                    issues.Add(new SloIssue(l.Line, l.Column, "Label key '" + l.Name + "' names an identifier (account, ip, character...): no metric carries one."));
                else if (l.Value.Kind != JsonKind.String || l.Value.String.Length > MetricNameParser.MaxLabelValueChars)
                    issues.Add(new SloIssue(l.Value.Line, l.Value.Column, "A label value must be a string of at most " + MetricNameParser.MaxLabelValueChars.ToString(CultureInfo.InvariantCulture) + " characters."));
                else
                    labels.Add(new KeyValuePair<string, string>(l.Name, l.Value.String));
            }
        }

        internal static bool TryParseStatistic(string text, out SloStatistic statistic, out double percentile)
        {
            statistic = SloStatistic.Value;
            percentile = 0;
            switch (text)
            {
                case "value": return true;
                case "rate": statistic = SloStatistic.Rate; return true;
                case "increase": statistic = SloStatistic.Increase; return true;
            }
            if (text.Length < 2 || text.Length > 8 || text[0] != 'p')
                return false;
            int dots = 0;
            for (int i = 1; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '.')
                    dots++;
                else if (c < '0' || c > '9')
                    return false;
            }
            if (dots > 1 || text[text.Length - 1] == '.' || text[1] == '.')
                return false;
            if (!double.TryParse(text.Substring(1), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double p) || !(p > 0) || !(p < 100))
                return false;
            statistic = SloStatistic.Quantile;
            percentile = p;
            return true;
        }

        internal static bool TryParseComparison(string text, out SloComparison comparison)
        {
            comparison = SloComparison.LessOrEqual;
            switch (text)
            {
                case "<": case "lt": comparison = SloComparison.Less; return true;
                case "<=": case "le": comparison = SloComparison.LessOrEqual; return true;
                case ">": case "gt": comparison = SloComparison.Greater; return true;
                case ">=": case "ge": comparison = SloComparison.GreaterOrEqual; return true;
                case "==": case "eq": comparison = SloComparison.Equal; return true;
                case "!=": case "ne": comparison = SloComparison.NotEqual; return true;
            }
            return false;
        }

        internal static bool TryParseSeverity(string text, out SloSeverity severity)
        {
            severity = SloSeverity.Ticket;
            switch (text)
            {
                case "page": severity = SloSeverity.Page; return true;
                case "ticket": severity = SloSeverity.Ticket; return true;
                case "info": severity = SloSeverity.Info; return true;
            }
            return false;
        }

        internal static bool TryParseAggregate(string text, out SloAggregate aggregate)
        {
            aggregate = SloAggregate.Auto;
            switch (text)
            {
                case "auto": return true;
                case "sum": aggregate = SloAggregate.Sum; return true;
                case "max": aggregate = SloAggregate.Max; return true;
                case "min": aggregate = SloAggregate.Min; return true;
                case "avg": aggregate = SloAggregate.Average; return true;
            }
            return false;
        }

        /// <summary>A window is a number of seconds, or text such as <c>500ms</c> (not below one second), <c>30s</c>, <c>5m</c>, <c>1h</c>, <c>1d</c>; at most 7 days; 0 means "since the process started".</summary>
        internal static bool TryParseWindow(JsonValue x, out long ms, out string error)
        {
            const long Max = 7L * 24 * 3600 * 1000;
            ms = 0;
            error = "'window' must be a number of seconds or text such as 30s, 5m, 1h, 1d (at most 7d).";
            if (x.Kind == JsonKind.Number)
            {
                if (x.Number < 0 || x.Number > Max / 1000.0)
                    return false;
                ms = (long)Math.Round(x.Number * 1000.0);
            }
            else if (x.Kind == JsonKind.String)
            {
                string s = x.String;
                int unitStart = 0;
                while (unitStart < s.Length && s[unitStart] >= '0' && s[unitStart] <= '9')
                    unitStart++;
                if (unitStart == 0 || unitStart > 9 || unitStart == s.Length)
                    return false;
                long n = long.Parse(s.Substring(0, unitStart), CultureInfo.InvariantCulture);
                string unit = s.Substring(unitStart);
                long factor;
                switch (unit)
                {
                    case "ms": factor = 1; break;
                    case "s": factor = 1000; break;
                    case "m": factor = 60_000; break;
                    case "h": factor = 3_600_000; break;
                    case "d": factor = 86_400_000; break;
                    default: return false;
                }
                if (n > Max / factor)
                    return false;
                ms = n * factor;
            }
            else
                return false;
            if (ms > Max)
                return false;
            if (ms > 0 && ms < 1000)
            {
                error = "A window is at least one second (0 means since the process started).";
                return false;
            }
            return true;
        }

        internal static string WindowText(long ms)
        {
            if (ms <= 0)
                return null;
            if (ms % 86_400_000 == 0)
                return (ms / 86_400_000).ToString(CultureInfo.InvariantCulture) + "d";
            if (ms % 3_600_000 == 0)
                return (ms / 3_600_000).ToString(CultureInfo.InvariantCulture) + "h";
            if (ms % 60_000 == 0)
                return (ms / 60_000).ToString(CultureInfo.InvariantCulture) + "m";
            if (ms % 1000 == 0)
                return (ms / 1000).ToString(CultureInfo.InvariantCulture) + "s";
            return ms.ToString(CultureInfo.InvariantCulture) + "ms";
        }

        // ---- writing ----

        /// <summary>The file as JSON (canonical, every field written): <c>Parse(ToJson())</c> gives the same targets.</summary>
        public string ToJson()
        {
            var w = new JsonWriter();
            w.BeginObject();
            w.Name("version").Number((long)Version);
            w.Name("name").String(Name);
            w.Name("basis").String(Basis);
            w.Name("targets").BeginArray();
            foreach (SloTarget t in Targets)
            {
                w.BeginObject();
                w.Name("id").String(t.Id);
                w.Name("metric").String(t.Metric);
                if (t.Labels.Count > 0)
                {
                    w.Name("labels").BeginObject();
                    foreach (KeyValuePair<string, string> l in t.Labels)
                        w.Name(l.Key).String(l.Value);
                    w.EndObject();
                }
                w.Name("statistic").String(t.StatisticText);
                w.Name("comparison").String(t.ComparisonText);
                w.Name("threshold").Number(t.Threshold);
                string window = WindowText(t.WindowMs);
                if (window != null)
                    w.Name("window").String(window);
                w.Name("severity").String(t.Severity == SloSeverity.Page ? "page" : t.Severity == SloSeverity.Ticket ? "ticket" : "info");
                if (t.Aggregate != SloAggregate.Auto)
                    w.Name("aggregate").String(t.Aggregate == SloAggregate.Sum ? "sum" : t.Aggregate == SloAggregate.Max ? "max" : t.Aggregate == SloAggregate.Min ? "min" : "avg");
                if (t.MissingFails)
                    w.Name("missing").String("fail");
                if (t.Planned)
                    w.Name("planned").Bool(true);
                if (t.Description.Length > 0)
                    w.Name("description").String(t.Description);
                w.EndObject();
            }
            w.EndArray();
            w.EndObject();
            return w.ToString();
        }

        /// <summary>
        /// Problems between this file and the <see cref="MetricCatalog"/>: a metric that is not listed, a label key the entry does not allow, a percentile of something that is not a histogram, a rate or increase of a gauge, a value of a histogram.
        /// A file that passes can only name metrics the code can emit. Empty = fine.
        /// </summary>
        public IReadOnlyList<string> Validate(MetricCatalog catalog)
        {
            var problems = new List<string>();
            if (catalog == null)
                throw new ArgumentNullException(nameof(catalog));
            foreach (SloTarget t in Targets)
            {
                MetricInfo info = catalog.Find(t.Metric);
                if (info == null)
                {
                    problems.Add(t.Id + ": metric '" + t.Metric + "' is not in the catalog");
                    continue;
                }
                foreach (KeyValuePair<string, string> l in t.Labels)
                    if (!info.AllowsLabel(l.Key))
                        problems.Add(t.Id + ": label key '" + l.Key + "' is not allowed for " + t.Metric);
                if (t.Statistic == SloStatistic.Quantile && info.Kind != MetricKind.Histogram)
                    problems.Add(t.Id + ": a percentile needs a histogram, but " + t.Metric + " is a " + info.Kind);
                if ((t.Statistic == SloStatistic.Rate || t.Statistic == SloStatistic.Increase) && info.Kind == MetricKind.Gauge)
                    problems.Add(t.Id + ": a rate or an increase needs a counter, but " + t.Metric + " is a gauge");
                if (t.Statistic == SloStatistic.Value && info.Kind == MetricKind.Histogram)
                    problems.Add(t.Id + ": 'value' of a histogram means nothing: use a percentile, rate or increase");
            }
            return problems;
        }

        // ---- the default ----

        /// <summary>
        /// The targets this package ships: login latency p99, hash queue rejections, database operation latency, fenced writes (must be zero), save queue age, main-thread blocking, and two that need no tuning (database up, no bad node proofs).
        /// EVERY NUMBER IN IT IS A PLACEHOLDER POLICY TARGET, not a measurement: nobody has measured this server under load yet (Unity/Mono/IL2CPP included). Replace them with numbers a LoadSim run in a quiet window supports.
        /// </summary>
        public static SloFile Default { get; } = BuildDefault();

        private static SloFile BuildDefault()
        {
            const long Min = 60_000;
            var none = new KeyValuePair<string, string>[0];
            MetricCatalog catalog = MetricCatalog.Default;
            // A target on a metric that no code emits yet (the catalog says Planned) is armed: missing data FAILS the day the emitter ships; until then it is Planned, which keeps it out of the verdicts but never out of sight
            // (sm_slo_targets_no_data, /status). The flag is read from the catalog, so the two cannot drift apart.
            Func<string, bool> planned = metric => catalog.Find(metric)?.Planned ?? false;
            Func<string, string, KeyValuePair<string, string>[], SloStatistic, double, SloComparison, double, long, SloSeverity, SloAggregate, string, SloTarget> t =
                (id, metric, labels, statistic, percentile, comparison, threshold, windowMs, severity, aggregate, description) =>
                    new SloTarget(id, metric, labels, statistic, percentile, comparison, threshold, windowMs, severity, aggregate, planned(metric), description, planned(metric));
            return new SloFile("default",
                "PLACEHOLDER policy targets, not measurements: no load run has produced these numbers. Replace them from a LoadSim report made in a quiet window; keep the ids.",
                new[]
                {
                    t("login_latency_p99", "sm_login_seconds", none, SloStatistic.Quantile, 99, SloComparison.LessOrEqual, 2.0, 5 * Min, SloSeverity.Page, SloAggregate.Auto,
                        "99% of logins finish within the threshold (seconds); includes the password hash and its queue wait"),
                    t("hash_queue_rejections", "sm_hash_rejected_total", none, SloStatistic.Rate, 0, SloComparison.LessOrEqual, 0.05, 5 * Min, SloSeverity.Page, SloAggregate.Auto,
                        "password hashes rejected because the queue was full, per second: sustained rejections mean the login plane is saturated"),
                    t("db_op_latency_p99", "sm_db_op_seconds", none, SloStatistic.Quantile, 99, SloComparison.LessOrEqual, 0.25, 5 * Min, SloSeverity.Page, SloAggregate.Auto,
                        "99% of database operations (all kinds) finish within the threshold (seconds)"),
                    t("fenced_writes_zero", "sm_fenced_writes_total", none, SloStatistic.Increase, 0, SloComparison.Equal, 0, 10 * Min, SloSeverity.Page, SloAggregate.Auto,
                        "writes refused as fenced must be ZERO: any means a zombie node or a split brain"),
                    t("save_queue_age", "sm_save_oldest_pending_seconds", none, SloStatistic.Value, 0, SloComparison.LessOrEqual, 90, 0, SloSeverity.Page, SloAggregate.Max,
                        "the oldest change not yet saved, in seconds: three autosave periods of 30 s; it is the data-loss window"),
                    t("db_up", "sm_db_up", none, SloStatistic.Value, 0, SloComparison.GreaterOrEqual, 1, 0, SloSeverity.Page, SloAggregate.Min,
                        "the database answers (1): 0 means database down; once the metric is emitted, a process that stops reporting it fails the target"),
                    t("bad_node_proof_zero", "sm_security_events_total", new[] { new KeyValuePair<string, string>("kind", "bad_node_proof") }, SloStatistic.Increase, 0, SloComparison.Equal, 0, 10 * Min, SloSeverity.Page, SloAggregate.Auto,
                        "a node that fails its proof is forged or misconfigured: must be ZERO"),
                    t("node_heartbeat_age", "sm_node_heartbeat_age_seconds", none, SloStatistic.Value, 0, SloComparison.LessOrEqual, 120, 0, SloSeverity.Page, SloAggregate.Max,
                        "the WORST node's seconds since its last heartbeat: a node silent for more than 2 minutes is Dead (design CH47: page)"),
                    t("capacity_validated", "sm_capacity_validated", none, SloStatistic.Value, 0, SloComparison.GreaterOrEqual, 1, 0, SloSeverity.Page, SloAggregate.Min,
                        "every capacity dimension's limit comes from a validated load report (1): unvalidated capacity in production pages (design CH47)"),
                    new SloTarget("main_thread_block_p99", "sm_main_thread_blocked_ms", none, SloStatistic.Quantile, 99, SloComparison.LessOrEqual, 250, 5 * Min, SloSeverity.Ticket, SloAggregate.Auto, false,
                        "99% of main-thread stalls (operations over the stall threshold) are shorter than the threshold (milliseconds)"),
                    new SloTarget("main_thread_stall_rate", "sm_main_thread_stalls_total", none, SloStatistic.Rate, 0, SloComparison.LessOrEqual, 0.2, 5 * Min, SloSeverity.Ticket, SloAggregate.Auto, false,
                        "main-thread stalls per second, all operations together"),
                });
        }
    }
}
