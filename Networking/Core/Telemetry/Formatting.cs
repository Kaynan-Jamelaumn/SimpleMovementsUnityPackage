using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace GameNet.Telemetry
{
    /// <summary>Numbers as text, the same on every machine: always the invariant culture (a Turkish or Brazilian process must not print a decimal comma into a Prometheus scrape or a JSON file).</summary>
    public static class NumberText
    {
        /// <summary>The Prometheus form: <c>NaN</c>, <c>+Inf</c>, <c>-Inf</c>; a whole number below 10^15 without a decimal point; anything else in the shortest form that reads back the same.</summary>
        public static string Prometheus(double v)
        {
            if (double.IsNaN(v))
                return "NaN";
            if (double.IsPositiveInfinity(v))
                return "+Inf";
            if (double.IsNegativeInfinity(v))
                return "-Inf";
            return Finite(v);
        }

        /// <summary>The JSON form: like <see cref="Prometheus"/> for finite numbers; NaN and infinities are not JSON, so they are <c>null</c>.</summary>
        public static string Json(double v) => double.IsNaN(v) || double.IsInfinity(v) ? "null" : Finite(v);

        public static string Integer(long v) => v.ToString(CultureInfo.InvariantCulture);

        private static string Finite(double v)
        {
            if (v == Math.Floor(v) && Math.Abs(v) < 1e15)
                return ((long)v).ToString(CultureInfo.InvariantCulture);
            return v.ToString("R", CultureInfo.InvariantCulture);
        }
    }

    /// <summary>
    /// A small JSON writer on a <see cref="StringBuilder"/>: commas and quoting are handled, strings are escaped (quotes, backslashes, control characters, U+2028/2029, lone surrogates), numbers are culture independent
    /// (NaN and infinities become <c>null</c>). It writes what it is told in the order it is told: ending something that was not begun throws <see cref="InvalidOperationException"/> (a bug in the caller, never data-dependent).
    /// </summary>
    public sealed class JsonWriter
    {
        private const int MaxDepth = 32;
        private readonly StringBuilder sb;
        private readonly int[] counts = new int[MaxDepth + 1];
        private readonly char[] kinds = new char[MaxDepth + 1]; // 'o' object, 'a' array
        private int depth;
        private bool afterName;

        public JsonWriter(StringBuilder target = null)
        {
            sb = target ?? new StringBuilder(256);
        }

        public int Length => sb.Length;

        public JsonWriter BeginObject()
        {
            BeforeValue();
            Push('o');
            sb.Append('{');
            return this;
        }

        public JsonWriter EndObject()
        {
            if (depth == 0 || kinds[depth] != 'o' || afterName)
                throw new InvalidOperationException("No object to end.");
            depth--;
            sb.Append('}');
            return this;
        }

        public JsonWriter BeginArray()
        {
            BeforeValue();
            Push('a');
            sb.Append('[');
            return this;
        }

        public JsonWriter EndArray()
        {
            if (depth == 0 || kinds[depth] != 'a')
                throw new InvalidOperationException("No array to end.");
            depth--;
            sb.Append(']');
            return this;
        }

        /// <summary>The name of the next member of the current object.</summary>
        public JsonWriter Name(string name)
        {
            if (depth == 0 || kinds[depth] != 'o' || afterName)
                throw new InvalidOperationException("A name is only valid inside an object, before its value.");
            if (counts[depth]++ > 0)
                sb.Append(',');
            AppendString(sb, name);
            sb.Append(':');
            afterName = true;
            return this;
        }

        public JsonWriter String(string value)
        {
            BeforeValue();
            AppendString(sb, value);
            return this;
        }

        public JsonWriter Number(double value)
        {
            BeforeValue();
            sb.Append(NumberText.Json(value));
            return this;
        }

        public JsonWriter Number(long value)
        {
            BeforeValue();
            sb.Append(NumberText.Integer(value));
            return this;
        }

        public JsonWriter Bool(bool value)
        {
            BeforeValue();
            sb.Append(value ? "true" : "false");
            return this;
        }

        public JsonWriter Null()
        {
            BeforeValue();
            sb.Append("null");
            return this;
        }

        /// <summary>Inserts text that is ALREADY valid JSON (a value another writer made). The caller vouches for it.</summary>
        public JsonWriter Raw(string json)
        {
            BeforeValue();
            sb.Append(json);
            return this;
        }

        public override string ToString() => sb.ToString();

        private void BeforeValue()
        {
            if (afterName)
            {
                afterName = false;
                return;
            }
            if (depth > 0)
            {
                if (kinds[depth] == 'o')
                    throw new InvalidOperationException("A value inside an object needs a name first.");
                if (counts[depth]++ > 0)
                    sb.Append(',');
            }
        }

        private void Push(char kind)
        {
            if (depth >= MaxDepth)
                throw new InvalidOperationException("JSON nested too deeply.");
            depth++;
            kinds[depth] = kind;
            counts[depth] = 0;
        }

        internal static void AppendString(StringBuilder sb, string s)
        {
            sb.Append('"');
            if (s != null)
            {
                for (int i = 0; i < s.Length; i++)
                {
                    char c = s[i];
                    if (c == '"')
                        sb.Append('\\').Append('"');
                    else if (c == '\\')
                        sb.Append('\\').Append('\\');
                    else if (c == '\n')
                        sb.Append('\\').Append('n');
                    else if (c == '\r')
                        sb.Append('\\').Append('r');
                    else if (c == '\t')
                        sb.Append('\\').Append('t');
                    else if (c < 0x20 || c == 0x7f || (c >= 0x80 && c < 0xa0) || c == 0x2028 || c == 0x2029)
                        AppendUnicodeEscape(sb, c);
                    else if (char.IsHighSurrogate(c))
                    {
                        if (i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]))
                        {
                            sb.Append(c).Append(s[i + 1]);
                            i++;
                        }
                        else
                            AppendUnicodeEscape(sb, (char)0xfffd);
                    }
                    else if (char.IsLowSurrogate(c))
                        AppendUnicodeEscape(sb, (char)0xfffd);
                    else
                        sb.Append(c);
                }
            }
            sb.Append('"');
        }

        private static void AppendUnicodeEscape(StringBuilder sb, char c)
        {
            const string hex = "0123456789abcdef";
            sb.Append('\\').Append('u');
            sb.Append(hex[(c >> 12) & 15]).Append(hex[(c >> 8) & 15]).Append(hex[(c >> 4) & 15]).Append(hex[c & 15]);
        }
    }

    /// <summary>
    /// Renders a <see cref="MetricSnapshot"/> in the Prometheus text exposition format 0.0.4: <c># HELP</c> and <c># TYPE</c> lines, escaped help and label values, histograms as <c>_bucket{le=...}</c> (cumulative, ending in +Inf),
    /// <c>_sum</c> and <c>_count</c>. Families and series come out in a fixed order, so the same data always gives the same text. Numbers are invariant-culture. The output is bounded: when the next family would not fit in
    /// <c>maxChars</c> the text ends with a comment saying so (a scrape is cut at a family boundary, never in the middle of a line).
    /// </summary>
    public static class PrometheusFormatter
    {
        public const string ContentType = "text/plain; version=0.0.4; charset=utf-8";
        public const int DefaultMaxChars = 4 * 1024 * 1024;
        private const string TruncatedNote = "# truncated: output limit reached\n";

        public static string Format(MetricSnapshot snapshot, int maxChars = DefaultMaxChars)
        {
            var sb = new StringBuilder(4096);
            Write(sb, snapshot, maxChars);
            return sb.ToString();
        }

        /// <summary>Appends the exposition to <paramref name="target"/>; false when it was cut because of <paramref name="maxChars"/>.</summary>
        public static bool Write(StringBuilder target, MetricSnapshot snapshot, int maxChars = DefaultMaxChars)
        {
            if (target == null)
                throw new ArgumentNullException(nameof(target));
            if (snapshot == null)
                return true;
            int start = target.Length;
            var family = new StringBuilder(1024);
            for (int i = 0; i < snapshot.Families.Count; i++)
            {
                FamilySnapshot f = snapshot.Families[i];
                if (f.Series.Count == 0 || !MetricNameParser.IsValidFamilyName(f.Name))
                    continue;
                family.Length = 0;
                WriteFamily(family, f);
                if (target.Length - start + family.Length + TruncatedNote.Length > maxChars)
                {
                    // the note is part of the budget: the output never exceeds maxChars, however small the limit (a limit smaller than the note gets an empty body)
                    if (target.Length - start + TruncatedNote.Length <= maxChars)
                        target.Append(TruncatedNote);
                    return false;
                }
                target.Append(family);
            }
            return true;
        }

        private static void WriteFamily(StringBuilder sb, FamilySnapshot f)
        {
            if (f.Help.Length > 0)
            {
                sb.Append("# HELP ").Append(f.Name).Append(' ');
                AppendHelp(sb, f.Help);
                sb.Append('\n');
            }
            sb.Append("# TYPE ").Append(f.Name).Append(' ').Append(f.Kind == MetricKind.Counter ? "counter" : f.Kind == MetricKind.Gauge ? "gauge" : "histogram").Append('\n');
            for (int i = 0; i < f.Series.Count; i++)
            {
                SeriesSnapshot s = f.Series[i];
                if (f.Kind == MetricKind.Histogram && s.IsHistogram)
                    WriteHistogram(sb, f.Name, s);
                else if (f.Kind != MetricKind.Histogram)
                {
                    sb.Append(f.Name);
                    AppendLabels(sb, s.Labels, null);
                    sb.Append(' ').Append(NumberText.Prometheus(s.Value)).Append('\n');
                }
            }
        }

        private static void WriteHistogram(StringBuilder sb, string name, SeriesSnapshot s)
        {
            long cumulative = 0;
            for (int b = 0; b < s.BucketCounts.Length; b++)
            {
                if (s.BucketCounts[b] > 0)
                    cumulative += s.BucketCounts[b];
                string le = b < s.Bounds.Length ? NumberText.Prometheus(s.Bounds[b]) : "+Inf";
                sb.Append(name).Append("_bucket");
                AppendLabels(sb, s.Labels, le);
                sb.Append(' ').Append(NumberText.Integer(cumulative)).Append('\n');
            }
            sb.Append(name).Append("_sum");
            AppendLabels(sb, s.Labels, null);
            sb.Append(' ').Append(NumberText.Prometheus(s.Sum)).Append('\n');
            sb.Append(name).Append("_count");
            AppendLabels(sb, s.Labels, null);
            sb.Append(' ').Append(NumberText.Integer(cumulative)).Append('\n');
        }

        private static void AppendLabels(StringBuilder sb, KeyValuePair<string, string>[] labels, string le)
        {
            if (labels.Length == 0 && le == null)
                return;
            sb.Append('{');
            bool first = true;
            for (int i = 0; i < labels.Length; i++)
            {
                if (!MetricNameParser.IsValidLabelKey(labels[i].Key))
                    continue;
                if (!first)
                    sb.Append(',');
                first = false;
                sb.Append(labels[i].Key).Append('=').Append('"');
                MetricNameParser.AppendEscapedLabelValue(sb, labels[i].Value ?? "");
                sb.Append('"');
            }
            if (le != null)
            {
                if (!first)
                    sb.Append(',');
                sb.Append("le=\"").Append(le).Append('"');
            }
            sb.Append('}');
        }

        private static void AppendHelp(StringBuilder sb, string help)
        {
            for (int i = 0; i < help.Length; i++)
            {
                char c = help[i];
                if (c == '\\')
                    sb.Append('\\').Append('\\');
                else if (c == '\n' || c == '\r')
                    sb.Append('\\').Append('n');
                else if (c < 0x20)
                    sb.Append(' ');
                else
                    sb.Append(c);
            }
        }
    }

    /// <summary>
    /// A snapshot as JSON (hand-written writer, escaped, bounded): <c>{"schema":"sm-metrics/1","unix_ms":..,"uptime_ms":..,"truncated":false,"families":[{"name":..,"type":..,"help":..,"series":[...]}]}</c>.
    /// A counter or gauge series is <c>{"labels":{..},"value":n}</c>; a histogram series is <c>{"labels":{..},"count":n,"sum":x,"buckets":[{"le":0.5,"count":cumulative},..,{"le":"+Inf","count":n}]}</c>.
    /// Like the Prometheus text, it is cut at a family boundary when it would pass <c>maxChars</c> (and says <c>"truncated":true</c>).
    /// </summary>
    public static class JsonSnapshot
    {
        public const string Schema = "sm-metrics/1";
        public const int DefaultMaxChars = 4 * 1024 * 1024;

        public static string Format(MetricSnapshot snapshot, int maxChars = DefaultMaxChars)
        {
            if (snapshot == null)
                snapshot = MetricSnapshot.Empty;
            const int Reserve = 64; // the closing brackets and the truncated flag
            var families = new StringBuilder(4096);
            bool truncated = false;
            int budget = Math.Max(Reserve, maxChars) - 200;
            int written = 0;
            for (int i = 0; i < snapshot.Families.Count; i++)
            {
                string text = FamilyJson(snapshot.Families[i]);
                if (families.Length + text.Length + 1 > budget)
                {
                    truncated = true;
                    break;
                }
                if (written++ > 0)
                    families.Append(',');
                families.Append(text);
            }
            var w = new JsonWriter(new StringBuilder(families.Length + 160));
            w.BeginObject();
            w.Name("schema").String(Schema);
            w.Name("unix_ms").Number(snapshot.UnixTimeMs);
            w.Name("uptime_ms").Number(snapshot.UptimeMs);
            w.Name("truncated").Bool(truncated);
            w.Name("families").Raw("[" + families + "]");
            w.EndObject();
            return w.ToString();
        }

        private static string FamilyJson(FamilySnapshot f)
        {
            var w = new JsonWriter();
            w.BeginObject();
            w.Name("name").String(f.Name);
            w.Name("type").String(f.Kind == MetricKind.Counter ? "counter" : f.Kind == MetricKind.Gauge ? "gauge" : "histogram");
            w.Name("help").String(f.Help);
            w.Name("series").BeginArray();
            for (int i = 0; i < f.Series.Count; i++)
            {
                SeriesSnapshot s = f.Series[i];
                w.BeginObject();
                w.Name("labels").BeginObject();
                for (int k = 0; k < s.Labels.Length; k++)
                    w.Name(s.Labels[k].Key).String(s.Labels[k].Value);
                w.EndObject();
                if (f.Kind == MetricKind.Histogram && s.IsHistogram)
                {
                    long cumulative = 0;
                    var buckets = new List<long>(s.BucketCounts.Length);
                    for (int b = 0; b < s.BucketCounts.Length; b++)
                    {
                        if (s.BucketCounts[b] > 0)
                            cumulative += s.BucketCounts[b];
                        buckets.Add(cumulative);
                    }
                    w.Name("count").Number(cumulative);
                    w.Name("sum").Number(s.Sum);
                    w.Name("buckets").BeginArray();
                    for (int b = 0; b < buckets.Count; b++)
                    {
                        w.BeginObject();
                        if (b < s.Bounds.Length)
                            w.Name("le").Number(s.Bounds[b]);
                        else
                            w.Name("le").String("+Inf");
                        w.Name("count").Number(buckets[b]);
                        w.EndObject();
                    }
                    w.EndArray();
                }
                else
                    w.Name("value").Number(s.Value);
                w.EndObject();
            }
            w.EndArray();
            w.EndObject();
            return w.ToString();
        }
    }
}
