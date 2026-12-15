#if SM_LOADTEST
using System;
using System.Collections.Generic;
using System.Globalization;
using GameNet.Capacity;

namespace GameNet.LoadTest
{
    /// <summary>What the simulated players do. The kit drives SERVER-SIDE bots through the game's own server code; see the README of this folder for exactly which server call each profile reaches.</summary>
    public enum LoadProfile
    {
        /// <summary>Random walks and waypoint loops through the same movement code real clients use.</summary>
        Movement = 0,
        /// <summary>Walk to the nearest mob in range and attack it through the real server attack call, respecting cooldowns.</summary>
        Combat = 1,
        /// <summary>Walk to a dungeon portal, enter through <c>Portal.TryEnter</c>, move inside, leave through <c>DungeonSession.Exit</c>.</summary>
        Dungeon = 2,
        /// <summary>A fixed mix of the three (see <see cref="BotMix"/>).</summary>
        Mixed = 3,
    }

    public static class LoadProfiles
    {
        public static string Text(LoadProfile p)
        {
            switch (p)
            {
                case LoadProfile.Movement: return "movement";
                case LoadProfile.Combat: return "combat";
                case LoadProfile.Dungeon: return "dungeon";
                default: return "mixed";
            }
        }

        /// <summary>The profile label that goes into the load report: "bots-" says that the players were server-side bots without a connection (so no network cost was measured).</summary>
        public static string ReportId(LoadProfile p) => "bots-" + Text(p);

        public static bool TryParse(string text, out LoadProfile profile)
        {
            profile = LoadProfile.Mixed;
            if (string.IsNullOrEmpty(text))
                return false;
            for (int i = 0; i <= 3; i++)
                if (string.Equals(text, Text((LoadProfile)i), StringComparison.OrdinalIgnoreCase))
                {
                    profile = (LoadProfile)i;
                    return true;
                }
            return false;
        }

        /// <summary>The unit the load of a profile counts: bots (players) for movement, combat and mixed; concurrent dungeon runs (one bot per run) for dungeon.</summary>
        public static CapacityUnit UnitOf(LoadProfile p) => p == LoadProfile.Dungeon ? CapacityUnit.Runs : CapacityUnit.Players;
    }

    /// <summary>
    /// The command line of a load test: <c>-loadtest [profile] -bots N -ramp S -duration S -runs R -out file</c> plus the optional <c>-slo file</c>, <c>-machineclass label</c>, <c>-seed n</c>, <c>-loadavg x</c>, <c>-container yes|no</c>,
    /// <c>-botradius m</c>, <c>-sharedclass yes|no</c>. Pure: no Unity types. Unknown arguments are ignored (the game's own launch options share the command line); the value of an unknown option is skipped because it does not start with a dash.
    /// A flag that is present with a bad value is a PROBLEM (the run does not start), never a silent default.
    /// </summary>
    public sealed class LoadTestOptions
    {
        /// <summary>The Stage 1 placeholder number of players per node: the default load to TEST (it is not a measurement and not a promise).</summary>
        public const int DefaultBots = (int)CapacityPlaceholders.MaxPlayersPerNode;

        public const int MaxBots = 2000;
        public const double MaxRampSeconds = 3600;
        public const double MaxDurationSeconds = 7200;
        public const int MaxRuns = 12;
        public const int MaxBotRadius = 500;
        public const int MaxPathChars = 260;

        /// <summary>-loadtest was present.</summary>
        public bool Requested { get; private set; }
        public LoadProfile Profile { get; private set; } = LoadProfile.Mixed;
        public int Bots { get; private set; } = DefaultBots;
        /// <summary>Seconds over which the bots of one run are added (POLICY default 10).</summary>
        public double RampSeconds { get; private set; } = 10;
        /// <summary>Seconds of steady state per run (POLICY default 60: the validator requires at least 60 s).</summary>
        public double DurationSeconds { get; private set; } = 60;
        /// <summary>Headline runs at the claimed load (the validator requires at least 3).</summary>
        public int Runs { get; private set; } = 3;
        public string OutPath { get; private set; } = "loadtest-report.json";
        public string SloPath { get; private set; } = "";
        public string MachineClass { get; private set; } = "";
        public int Seed { get; private set; } = 1;
        /// <summary>The operator's own statement of the load average (the kit cannot read one off Windows); null = measure it.</summary>
        public double? LoadAverage { get; private set; }
        /// <summary>The operator's statement whether this is a container or a virtual machine; null = detect, and assume yes when it cannot be told.</summary>
        public bool? Container { get; private set; }
        /// <summary>The operator's statement that the machine class he is measuring is ITSELF a shared or virtual machine (a cloud instance): only then may a report measured in a container or VM validate it. The default is a DEDICATED class, for which a container or VM report never validates.</summary>
        public bool SharedClass { get; private set; }
        /// <summary>Bots walk within this many metres of their spawn point (the realm has no bounds the kit could read).</summary>
        public double BotRadius { get; private set; } = 25;

        public List<string> Problems { get; } = new List<string>();
        /// <summary>Things that are allowed but make the report unusable for applying (shown once at the start).</summary>
        public List<string> Warnings { get; } = new List<string>();

        public bool IsValid => Problems.Count == 0;

        public static LoadTestOptions Parse(IList<string> args, int first = 0)
        {
            var o = new LoadTestOptions();
            if (args == null)
                return o;
            for (int i = Math.Max(0, first); i < args.Count; i++)
            {
                string raw = args[i];
                if (string.IsNullOrEmpty(raw) || raw[0] != '-')
                    continue;
                string name = raw.TrimStart('-');
                string inline = null;
                int eq = name.IndexOf('=');
                if (eq >= 0)
                {
                    inline = name.Substring(eq + 1);
                    name = name.Substring(0, eq);
                }
                name = name.ToLowerInvariant();
                int at = i;

                string Value(bool optional)
                {
                    if (inline != null)
                        return inline;
                    if (at + 1 < args.Count && !string.IsNullOrEmpty(args[at + 1]) && args[at + 1][0] != '-')
                    {
                        i = at + 1;
                        return args[at + 1];
                    }
                    return null;
                }

                switch (name)
                {
                    case "loadtest":
                    {
                        o.Requested = true;
                        string v = Value(true);
                        if (!string.IsNullOrEmpty(v) && !LoadProfiles.TryParse(v, out LoadProfile p))
                            o.Problems.Add("-loadtest: unknown profile '" + Clean(v) + "' (movement, combat, dungeon, mixed)");
                        else if (!string.IsNullOrEmpty(v))
                        {
                            LoadProfiles.TryParse(v, out p);
                            o.Profile = p;
                        }
                        break;
                    }
                    case "bots":
                        o.Bots = (int)ReadNumber(o, "-bots", Value(false), 1, MaxBots, true, o.Bots);
                        break;
                    case "ramp":
                        o.RampSeconds = ReadNumber(o, "-ramp", Value(false), 0, MaxRampSeconds, false, o.RampSeconds);
                        break;
                    case "duration":
                        o.DurationSeconds = ReadNumber(o, "-duration", Value(false), 1, MaxDurationSeconds, false, o.DurationSeconds);
                        break;
                    case "runs":
                        o.Runs = (int)ReadNumber(o, "-runs", Value(false), 1, MaxRuns, true, o.Runs);
                        break;
                    case "seed":
                        o.Seed = (int)ReadNumber(o, "-seed", Value(false), int.MinValue + 1, int.MaxValue, true, o.Seed);
                        break;
                    case "botradius":
                        o.BotRadius = ReadNumber(o, "-botradius", Value(false), 5, MaxBotRadius, false, o.BotRadius);
                        break;
                    case "loadavg":
                    {
                        string v = Value(false);
                        double d = ReadNumber(o, "-loadavg", v, 0, 100000, false, double.NaN);
                        if (!double.IsNaN(d))
                            o.LoadAverage = d;
                        break;
                    }
                    case "container":
                    {
                        string v = Value(false);
                        if (string.Equals(v, "yes", StringComparison.OrdinalIgnoreCase) || string.Equals(v, "true", StringComparison.OrdinalIgnoreCase))
                            o.Container = true;
                        else if (string.Equals(v, "no", StringComparison.OrdinalIgnoreCase) || string.Equals(v, "false", StringComparison.OrdinalIgnoreCase))
                            o.Container = false;
                        else
                            o.Problems.Add("-container: expected yes or no");
                        break;
                    }
                    case "sharedclass":
                    {
                        string v = Value(false);
                        if (string.Equals(v, "yes", StringComparison.OrdinalIgnoreCase) || string.Equals(v, "true", StringComparison.OrdinalIgnoreCase))
                            o.SharedClass = true;
                        else if (string.Equals(v, "no", StringComparison.OrdinalIgnoreCase) || string.Equals(v, "false", StringComparison.OrdinalIgnoreCase))
                            o.SharedClass = false;
                        else
                            o.Problems.Add("-sharedclass: expected yes or no");
                        break;
                    }
                    case "out":
                        o.OutPath = ReadPath(o, "-out", Value(false), o.OutPath);
                        break;
                    case "slo":
                        o.SloPath = ReadPath(o, "-slo", Value(false), o.SloPath);
                        break;
                    case "machineclass":
                    {
                        string v = Value(false);
                        if (!CapacityText.IsLabel(v ?? "", CapacityDimension.MaxClassChars))
                            o.Problems.Add("-machineclass: expected a printable ASCII label of at most " + CapacityDimension.MaxClassChars.ToString(CultureInfo.InvariantCulture) + " characters, for example 8core-dedicated-32gb");
                        else
                            o.MachineClass = v;
                        break;
                    }
                }
            }
            if (o.Requested)
                o.CheckConsistency();
            return o;
        }

        private void CheckConsistency()
        {
            if (string.IsNullOrEmpty(MachineClass))
                Warnings.Add("no -machineclass: the report will be refused by the validator (the environment descriptor needs a machine class)");
            if (DurationSeconds < LoadReportValidator.MinRunDurationSeconds)
                Warnings.Add("-duration " + Num(DurationSeconds) + " is below the " + Num(LoadReportValidator.MinRunDurationSeconds) + " s the validator requires: a smoke test, its report will be refused");
            if (Runs < LoadReportValidator.MinRuns)
                Warnings.Add("-runs " + Runs.ToString(CultureInfo.InvariantCulture) + " is below the " + LoadReportValidator.MinRuns.ToString(CultureInfo.InvariantCulture) + " headline runs the validator requires: a smoke test, its report will be refused");
        }

        private static double ReadNumber(LoadTestOptions o, string flag, string text, double min, double max, bool integer, double fallback)
        {
            if (string.IsNullOrEmpty(text))
            {
                o.Problems.Add(flag + ": a number is required");
                return fallback;
            }
            double d;
            bool ok = integer
                ? TryInt(text, out d)
                : double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out d);
            if (!ok || double.IsNaN(d) || double.IsInfinity(d) || d < min || d > max)
            {
                o.Problems.Add(flag + ": '" + Clean(text) + "' is not a number from " + Num(min) + " to " + Num(max));
                return fallback;
            }
            return d;
        }

        private static bool TryInt(string text, out double d)
        {
            bool ok = long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out long l);
            d = l;
            return ok;
        }

        private static string ReadPath(LoadTestOptions o, string flag, string text, string fallback)
        {
            if (string.IsNullOrEmpty(text) || text.Length > MaxPathChars)
            {
                o.Problems.Add(flag + ": a file path of 1 to " + MaxPathChars.ToString(CultureInfo.InvariantCulture) + " characters is required");
                return fallback;
            }
            foreach (char c in text)
                if (c < ' ' || c == (char)127)
                {
                    o.Problems.Add(flag + ": the path contains a control character");
                    return fallback;
                }
            return text;
        }

        private static string Clean(string s)
        {
            if (s == null)
                return "";
            var sb = new System.Text.StringBuilder();
            foreach (char c in s)
            {
                if (sb.Length >= 40)
                    break;
                sb.Append(c < ' ' || c > '~' ? '?' : c);
            }
            return sb.ToString();
        }

        private static string Num(double d) => d.ToString("0.###", CultureInfo.InvariantCulture);
    }
}
#endif
