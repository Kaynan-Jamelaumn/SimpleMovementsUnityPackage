#if SM_LOADTEST
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using GameNet.Capacity;
using GameNet.Telemetry;

namespace GameNet.LoadTest
{
    /// <summary>
    /// The objectives a load run is judged by. They come from <c>slo.json</c> (<see cref="SloFile"/>, parsed by the Telemetry module) and are evaluated by the Telemetry <see cref="SloEvaluator"/> over exactly the steady phase of the run.
    /// When there is no slo.json the kit uses <see cref="BuildDefault"/>: two node objectives on the frame time that are PLACEHOLDER POLICY, not measurements.
    /// An objective that names a metric this kit does not emit (a database latency, say) comes out as NO DATA, which is never a pass.
    /// </summary>
    public static class LoadTestSlo
    {
        /// <summary>POLICY placeholder: p99 of the frame time may be at most this multiple of the tick interval (1.25 = a frame may run 25 % late in 1 of 100 frames). Replace it with a number your game design supports.</summary>
        public const double P99TickFactor = 1.25;

        /// <summary>
        /// POLICY placeholder: the median frame time may be at most this multiple of the tick interval (a server capped at its tick rate sits at 1.0). 1.10 and not less because a frame limiter only ever overshoots (it sleeps until the target time) by a timer granularity of
        /// a fraction of a millisecond, which at high tick rates is several percent of the tick (0.25 ms on a 4.2 ms tick is 6 %).
        /// </summary>
        public const double P50TickFactor = 1.10;

        /// <summary>A problem line of a broken objective file is cut to this many characters and printed without control characters.</summary>
        public const int MaxProblemChars = 200;

        public const string TickP99Id = "node_tick_p99";
        public const string TickP50Id = "node_tick_p50";

        /// <summary>The built-in objectives for a server whose tick interval is <paramref name="tickIntervalMs"/> (1000 / tick rate).</summary>
        public static SloFile BuildDefault(double tickIntervalMs)
        {
            if (!(tickIntervalMs > 0) || double.IsInfinity(tickIntervalMs))
                tickIntervalMs = 1000.0 / 30.0;
            var none = new KeyValuePair<string, string>[0];
            return new SloFile("loadtest-default",
                "PLACEHOLDER policy objectives of the capacity kit, not measurements: the tick interval is " + tickIntervalMs.ToString("0.###", CultureInfo.InvariantCulture) + " ms and the factors are " + P50TickFactor.ToString("0.##", CultureInfo.InvariantCulture)
                + " (median) and " + P99TickFactor.ToString("0.##", CultureInfo.InvariantCulture) + " (p99). Replace them in your slo.json.",
                new[]
                {
                    new SloTarget(TickP99Id, RunMetrics.FrameMetric, none, SloStatistic.Quantile, 99, SloComparison.LessOrEqual, tickIntervalMs * P99TickFactor, 0, SloSeverity.Page, SloAggregate.Auto, true,
                        "99% of main-thread frames take at most this long (ms): the server keeps its tick rate"),
                    new SloTarget(TickP50Id, RunMetrics.FrameMetric, none, SloStatistic.Quantile, 50, SloComparison.LessOrEqual, tickIntervalMs * P50TickFactor, 0, SloSeverity.Ticket, SloAggregate.Auto, true,
                        "the median main-thread frame takes at most this long (ms)"),
                });
        }

        /// <summary>Reads an slo.json. Returns null and the reasons when the file cannot be used (the run must not start on a broken objective file).</summary>
        public static SloFile TryLoad(string path, out IReadOnlyList<string> problems)
        {
            var list = new List<string>();
            problems = list;
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists)
                {
                    list.Add("the file does not exist: " + CapacityText.Clean(path, MaxProblemChars));
                    return null;
                }
                if (info.Length > 256 * 1024)
                {
                    list.Add("the file is larger than 256 KB");
                    return null;
                }
                string text = File.ReadAllText(path);
                if (SloFile.TryParse(text, out SloFile file, out IReadOnlyList<SloIssue> issues))
                    return file;
                foreach (SloIssue issue in issues)
                    if (list.Count < 8)
                        list.Add(CapacityText.Clean(issue.ToString(), MaxProblemChars)); // a hostile file can put anything (and 100 KB of it) into a member name
                return null;
            }
            catch (Exception e)
            {
                list.Add("the file could not be read (" + e.GetType().Name + ")");
                return null;
            }
        }

        /// <summary>Evaluates the objectives over everything the run's metrics saw. Failing verdicts come first, then passing, then no-data, at most <see cref="LoadReport.MaxVerdictsPerRun"/>.</summary>
        public static List<LoadSloVerdict> Evaluate(SloFile file, RunMetrics metrics)
        {
            var result = new List<LoadSloVerdict>();
            if (file == null || metrics == null)
                return result;
            SloReport report;
            try
            {
                report = new SloEvaluator(file).EvaluateBetween(null, metrics.Snapshot());
            }
            catch (Exception)
            {
                return result;
            }
            return FromReport(report);
        }

        public static List<LoadSloVerdict> FromReport(SloReport report)
        {
            var fails = new List<LoadSloVerdict>();
            var passes = new List<LoadSloVerdict>();
            var noData = new List<LoadSloVerdict>();
            if (report != null)
                foreach (SloResult r in report.Results)
                {
                    string id = r.Target.Id.Length <= LoadReport.MaxIdChars ? r.Target.Id : r.Target.Id.Substring(0, LoadReport.MaxIdChars);
                    switch (r.Outcome)
                    {
                        case SloOutcome.Fail:
                            fails.Add(Recorded(new LoadSloVerdict(id, LoadVerdictOutcome.Fail, r.Observed), r.Target));
                            break;
                        case SloOutcome.Pass:
                            passes.Add(Recorded(new LoadSloVerdict(id, LoadVerdictOutcome.Pass, r.Observed), r.Target));
                            break;
                        default:
                            noData.Add(Recorded(new LoadSloVerdict(id, LoadVerdictOutcome.NoData, double.NaN), r.Target));
                            break;
                    }
                }
            var all = new List<LoadSloVerdict>(fails.Count + passes.Count + noData.Count);
            all.AddRange(fails);
            all.AddRange(passes);
            all.AddRange(noData);
            if (all.Count > LoadReport.MaxVerdictsPerRun)
                all.RemoveRange(LoadReport.MaxVerdictsPerRun, all.Count - LoadReport.MaxVerdictsPerRun);
            return all;
        }

        // what the objective was: the report keeps it so that nobody has to guess what "pass" meant
        private static LoadSloVerdict Recorded(LoadSloVerdict v, SloTarget t)
        {
            v.Threshold = t.Threshold;
            v.Comparison = ComparisonText(t.Comparison);
            v.Statistic = StatisticText(t);
            return v;
        }

        public static string ComparisonText(SloComparison c)
        {
            switch (c)
            {
                case SloComparison.Less: return "<";
                case SloComparison.LessOrEqual: return "<=";
                case SloComparison.Greater: return ">";
                case SloComparison.GreaterOrEqual: return ">=";
                case SloComparison.Equal: return "==";
                default: return "!=";
            }
        }

        public static string StatisticText(SloTarget t)
        {
            switch (t.Statistic)
            {
                case SloStatistic.Quantile: return "p" + t.Percentile.ToString("0.##", CultureInfo.InvariantCulture);
                case SloStatistic.Rate: return "rate";
                case SloStatistic.Increase: return "increase";
                default: return "value";
            }
        }

        /// <summary>SHA-256 (lower-case hex) of the objectives (id, metric, statistic, comparison, threshold, window, missing-fails of each, in file order): it names the objective set a report was judged by without keeping the file.</summary>
        public static string Digest(SloFile file)
        {
            var sb = new StringBuilder();
            if (file != null)
                foreach (SloTarget t in file.Targets)
                    sb.Append(t.Id).Append('|').Append(t.Metric).Append('|').Append(StatisticText(t)).Append('|').Append(ComparisonText(t.Comparison)).Append('|').Append(t.Threshold.ToString("R", CultureInfo.InvariantCulture)).Append('|')
                        .Append(t.WindowMs.ToString(CultureInfo.InvariantCulture)).Append('|').Append(t.MissingFails ? "1" : "0").Append('\n');
            using (SHA256 sha = SHA256.Create())
                return LoadReport.Hex(sha.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString())));
        }

        public static bool AnyFailed(IReadOnlyList<LoadSloVerdict> verdicts)
        {
            if (verdicts != null)
                foreach (LoadSloVerdict v in verdicts)
                    if (v.Outcome == LoadVerdictOutcome.Fail)
                        return true;
            return false;
        }

        public static bool AnyPassed(IReadOnlyList<LoadSloVerdict> verdicts)
        {
            if (verdicts != null)
                foreach (LoadSloVerdict v in verdicts)
                    if (v.Outcome == LoadVerdictOutcome.Pass)
                        return true;
            return false;
        }

        /// <summary>The first failing objective of a run (its id), or "".</summary>
        public static string FirstFailing(IReadOnlyList<LoadSloVerdict> verdicts)
        {
            if (verdicts != null)
                foreach (LoadSloVerdict v in verdicts)
                    if (v.Outcome == LoadVerdictOutcome.Fail)
                        return v.Id;
            return "";
        }
    }
}
#endif
