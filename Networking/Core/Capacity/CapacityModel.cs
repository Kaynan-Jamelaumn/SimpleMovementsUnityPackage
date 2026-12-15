using System;
using System.Collections.Generic;
using System.Globalization;

namespace GameNet.Capacity
{
    /// <summary>What a capacity limit counts.</summary>
    public enum CapacityUnit
    {
        Players = 0,
        Runs = 1,
        Queue = 2,
        Connections = 3,
        BytesPerSecond = 4,
    }

    /// <summary>What the limit is a limit OF: the whole hub, one game node (one Unity server process), or one dungeon run.</summary>
    public enum CapacityScope
    {
        Hub = 0,
        Node = 1,
        Run = 2,
    }

    /// <summary>Where a limit came from. Only <see cref="Report"/> (a VALID load report that an operator applied) may ever let the effective value rise above the placeholder; the other three can only lower it.</summary>
    public enum CapacitySource
    {
        /// <summary>The Stage 1 default (see <see cref="CapacityPlaceholders"/>): a number somebody chose, never a measurement.</summary>
        Placeholder = 0,
        /// <summary>The number a valid <see cref="LoadReport"/> supports, applied by an operator through a <see cref="CapacityFile"/>.</summary>
        Report = 1,
        /// <summary>A number the operator typed: lowers only.</summary>
        Operator = 2,
        /// <summary>A number the live SLO guard derived while the server runs: lowers only.</summary>
        Live = 3,
    }

    /// <summary>What kind of statement a load report makes about a number.</summary>
    public enum BoundKind
    {
        /// <summary>"It held AT LEAST this much": nobody found where it stops holding. The honest default.</summary>
        Lower = 0,
        /// <summary>"We found the knee": a run above this value breached a service objective and the runs at this value did not.</summary>
        Known = 1,
    }

    /// <summary>The words used for the enums in the JSON files and in the dimension id. Fixed, ASCII, ordinal.</summary>
    public static class CapacityWords
    {
        public static string Text(CapacityUnit u)
        {
            switch (u)
            {
                case CapacityUnit.Players: return "players";
                case CapacityUnit.Runs: return "runs";
                case CapacityUnit.Queue: return "queue";
                case CapacityUnit.Connections: return "connections";
                case CapacityUnit.BytesPerSecond: return "bytesPerSecond";
                default: return "unknown";
            }
        }

        public static string Text(CapacityScope s)
        {
            switch (s)
            {
                case CapacityScope.Hub: return "hub";
                case CapacityScope.Node: return "node";
                case CapacityScope.Run: return "run";
                default: return "unknown";
            }
        }

        public static string Text(CapacitySource s)
        {
            switch (s)
            {
                case CapacitySource.Placeholder: return "placeholder";
                case CapacitySource.Report: return "report";
                case CapacitySource.Operator: return "operator";
                case CapacitySource.Live: return "live";
                default: return "unknown";
            }
        }

        public static string Text(BoundKind b) => b == BoundKind.Known ? "known" : "lower";

        public static bool TryParse(string text, out CapacityUnit unit)
        {
            for (int i = 0; i <= 4; i++)
                if (string.Equals(text, Text((CapacityUnit)i), StringComparison.Ordinal))
                {
                    unit = (CapacityUnit)i;
                    return true;
                }
            unit = CapacityUnit.Players;
            return false;
        }

        public static bool TryParse(string text, out CapacityScope scope)
        {
            for (int i = 0; i <= 2; i++)
                if (string.Equals(text, Text((CapacityScope)i), StringComparison.Ordinal))
                {
                    scope = (CapacityScope)i;
                    return true;
                }
            scope = CapacityScope.Hub;
            return false;
        }

        public static bool TryParse(string text, out CapacitySource source)
        {
            for (int i = 0; i <= 3; i++)
                if (string.Equals(text, Text((CapacitySource)i), StringComparison.Ordinal))
                {
                    source = (CapacitySource)i;
                    return true;
                }
            source = CapacitySource.Placeholder;
            return false;
        }

        public static bool TryParse(string text, out BoundKind bound)
        {
            if (string.Equals(text, "lower", StringComparison.Ordinal))
            {
                bound = BoundKind.Lower;
                return true;
            }
            if (string.Equals(text, "known", StringComparison.Ordinal))
            {
                bound = BoundKind.Known;
                return true;
            }
            bound = BoundKind.Lower;
            return false;
        }
    }

    /// <summary>Small text rules shared by the capacity files. Pure.</summary>
    internal static class CapacityText
    {
        /// <summary>A short label (machine class, report id, profile name): 1..max printable ASCII characters, no leading or trailing space.</summary>
        public static bool IsLabel(string s, int max)
        {
            if (s == null || s.Length == 0 || s.Length > max)
                return false;
            if (s[0] == ' ' || s[s.Length - 1] == ' ')
                return false;
            for (int i = 0; i < s.Length; i++)
                if (s[i] < 0x20 || s[i] > 0x7e)
                    return false;
            return true;
        }

        /// <summary>Free text (a note, a CPU model): at most max characters, no control characters, no lone surrogates. May be empty.</summary>
        public static bool IsText(string s, int max)
        {
            if (s == null)
                return false;
            if (s.Length > max)
                return false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c < 0x20 || c == 0x7f || (c >= 0x80 && c < 0xa0) || c == 0x2028 || c == 0x2029)
                    return false;
                if (char.IsHighSurrogate(c))
                {
                    if (i + 1 >= s.Length || !char.IsLowSurrogate(s[i + 1]))
                        return false;
                    i++;
                }
                else if (char.IsLowSurrogate(c))
                    return false;
            }
            return true;
        }

        /// <summary>Makes any string safe to print on one line: control characters become '?', the length is cut.</summary>
        public static string Clean(string s, int max = 80)
        {
            if (string.IsNullOrEmpty(s))
                return "";
            int n = Math.Min(s.Length, max);
            var chars = new char[n];
            for (int i = 0; i < n; i++)
            {
                char c = s[i];
                chars[i] = c < 0x20 || c == 0x7f || (c >= 0x80 && c < 0xa0) || c == 0x2028 || c == 0x2029 || char.IsSurrogate(c) ? '?' : c;
            }
            string r = new string(chars);
            return s.Length > max ? r + "..." : r;
        }

        public static string Num(double v)
        {
            if (double.IsNaN(v))
                return "-";
            if (double.IsPositiveInfinity(v))
                return "inf";
            if (double.IsNegativeInfinity(v))
                return "-inf";
            return v.ToString("0.###", CultureInfo.InvariantCulture);
        }

        public static bool IsFinite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);
    }

    /// <summary>
    /// One thing that can be limited: a unit (players, runs...), a scope (hub, node, run) and the MACHINE CLASS the number was measured for (a free-form label chosen by the operator, for example "8-core dedicated, 32 GB").
    /// Two dimensions are the same only when all three match; a limit measured for another class never applies. Immutable.
    /// </summary>
    public sealed class CapacityDimension : IEquatable<CapacityDimension>
    {
        public const int MaxClassChars = 64;

        public CapacityUnit Unit { get; }
        public CapacityScope Scope { get; }

        /// <summary>The machine class label ("" = not class specific: only a placeholder or an operator or live limit may have it).</summary>
        public string Class { get; }

        public CapacityDimension(CapacityUnit unit, CapacityScope scope, string machineClass)
        {
            if (!TryCreate(unit, scope, machineClass, out CapacityDimension d))
                throw new ArgumentException("The machine class must be empty or 1.." + MaxClassChars.ToString(CultureInfo.InvariantCulture) + " printable ASCII characters without leading or trailing space.", nameof(machineClass));
            Unit = unit;
            Scope = scope;
            Class = d.Class;
        }

        private CapacityDimension(CapacityUnit unit, CapacityScope scope, string machineClass, bool trusted)
        {
            Unit = unit;
            Scope = scope;
            Class = machineClass;
        }

        public static bool TryCreate(CapacityUnit unit, CapacityScope scope, string machineClass, out CapacityDimension dimension)
        {
            string c = machineClass ?? "";
            if (c.Length != 0 && !CapacityText.IsLabel(c, MaxClassChars))
            {
                dimension = null;
                return false;
            }
            dimension = new CapacityDimension(unit, scope, c, true);
            return true;
        }

        /// <summary>The unit and scope as one word that is safe in a metric label, a file and a table: "players_node". The machine class is not part of it (a label value must come from a small fixed set).</summary>
        public string Id => CapacityWords.Text(Unit).ToLowerInvariant() + "_" + CapacityWords.Text(Scope);

        /// <summary>True for units that count whole things (players, runs, queue places, connections): the governor rounds their effective value DOWN.</summary>
        public bool IsCount => Unit != CapacityUnit.BytesPerSecond;

        public bool SameKind(CapacityDimension other) => other != null && Unit == other.Unit && Scope == other.Scope;

        public bool Equals(CapacityDimension other) => other != null && Unit == other.Unit && Scope == other.Scope && string.Equals(Class, other.Class, StringComparison.Ordinal);

        public override bool Equals(object obj) => Equals(obj as CapacityDimension);

        public override int GetHashCode() => ((int)Unit * 31 + (int)Scope) * 397 ^ StringComparer.Ordinal.GetHashCode(Class);

        public override string ToString() => Id + (Class.Length == 0 ? "" : "@" + Class);
    }

    /// <summary>
    /// One number that limits a dimension, with where it came from. <see cref="AppliedAtUtc"/> is TEXT the operator wrote (this module never reads a wall clock). Immutable.
    /// <para><see cref="Validated"/> is a CLAIM that the number comes from a valid load report of the right class. Only <see cref="CapacityFile"/> (which re-validates the embedded report summary and its digest on every load)
    /// produces limits with <see cref="Validated"/> set from untrusted storage; code that builds one by hand is trusted code.</para>
    /// </summary>
    public sealed class CapacityLimit
    {
        public const int MaxNoteChars = 200;
        public const int MaxAppliedAtChars = 40;

        public CapacityDimension Dimension { get; }
        public double Value { get; }
        public CapacitySource Source { get; }
        public bool Validated { get; }
        public string ReportId { get; }
        public string AppliedAtUtc { get; }
        public string Note { get; }

        /// <summary>For a <see cref="CapacitySource.Report"/> limit: whether the report only showed the number holds at least (Lower) or found where it stops (Known).</summary>
        public BoundKind Bound { get; }

        /// <summary>For a report limit: the load PROFILE that earned the number ("bots-mixed", "bots-movement"...; "" for a limit that is not from a report). Two limits of the same dimension and class but different profiles are different evidence and both stay in force: the smaller ceiling wins.</summary>
        public string Profile { get; }

        /// <summary>For a report limit: whether the measurement was made with a development build or the Editor (slower than a release build).</summary>
        public bool DevelopmentBuild { get; }

        /// <summary>True when the number comes from server-side bots without a connection: network and per-owner state cost were not measured.</summary>
        public bool BotsOnly => CapacityProfiles.IsBots(Profile);

        public CapacityLimit(CapacityDimension dimension, double value, CapacitySource source, bool validated, string reportId, string appliedAtUtc, string note, BoundKind bound = BoundKind.Lower, string profile = "", bool developmentBuild = false)
        {
            Profile = profile ?? "";
            DevelopmentBuild = developmentBuild;
            Dimension = dimension ?? throw new ArgumentNullException(nameof(dimension));
            Value = value;
            Source = source;
            Validated = validated;
            ReportId = reportId ?? "";
            AppliedAtUtc = appliedAtUtc ?? "";
            Note = note ?? "";
            Bound = bound;
        }

        public override string ToString() =>
            CapacityWords.Text(Source) + " " + Dimension + " = " + CapacityText.Num(Value) + (Validated ? " (validated by " + CapacityText.Clean(ReportId, 40) + (Profile.Length > 0 ? ", profile " + CapacityText.Clean(Profile, 40) : "") + ")" : "");
    }

    /// <summary>
    /// THE ONE PLACE for the Stage 1 defaults. Every number here is a PLACEHOLDER: somebody chose it so that a server is safe by default; it is NOT a measurement and nobody may say "this server holds N players" because of it.
    /// They are the ceilings of <see cref="CapacityGovernor"/> until a valid load report of the target machine class has been applied.
    /// </summary>
    public static class CapacityPlaceholders
    {
        /// <summary>PLACEHOLDER: players per game node (the Stage 1 default of <c>NetBootstrap.maxPlayers</c>).</summary>
        public const double MaxPlayersPerNode = 16;

        /// <summary>PLACEHOLDER: concurrent dungeon runs per host.</summary>
        public const double ConcurrentRunsPerHost = 1;

        /// <summary>PLACEHOLDER: how many players may wait for a place when the node is full (0 = refuse at once).</summary>
        public const double QueueLength = 0;

        /// <summary>The placeholder of a (unit, scope) pair, or false when the governor does not know that dimension (it then refuses to touch it).</summary>
        public static bool TryGet(CapacityUnit unit, CapacityScope scope, out double value)
        {
            if (scope == CapacityScope.Node)
            {
                if (unit == CapacityUnit.Players)
                {
                    value = MaxPlayersPerNode;
                    return true;
                }
                if (unit == CapacityUnit.Runs)
                {
                    value = ConcurrentRunsPerHost;
                    return true;
                }
                if (unit == CapacityUnit.Queue)
                {
                    value = QueueLength;
                    return true;
                }
            }
            value = 0;
            return false;
        }

        public static bool IsKnown(CapacityUnit unit, CapacityScope scope) => TryGet(unit, scope, out _);

        /// <summary>The dimensions the governor knows (those that have a placeholder), for a machine class.</summary>
        public static IReadOnlyList<CapacityDimension> Known(string machineClass)
        {
            var list = new List<CapacityDimension>(3);
            if (!CapacityDimension.TryCreate(CapacityUnit.Players, CapacityScope.Node, machineClass, out CapacityDimension a))
                return list;
            CapacityDimension.TryCreate(CapacityUnit.Runs, CapacityScope.Node, machineClass, out CapacityDimension b);
            CapacityDimension.TryCreate(CapacityUnit.Queue, CapacityScope.Node, machineClass, out CapacityDimension c);
            list.Add(a);
            list.Add(b);
            list.Add(c);
            return list;
        }

        /// <summary>The placeholders as limits (source Placeholder, not validated): what the doctor and the metrics show as "placeholder".</summary>
        public static IReadOnlyList<CapacityLimit> AsLimits(string machineClass)
        {
            var list = new List<CapacityLimit>();
            foreach (CapacityDimension d in Known(machineClass))
            {
                TryGet(d.Unit, d.Scope, out double v);
                list.Add(new CapacityLimit(d, v, CapacitySource.Placeholder, false, "", "", "Stage 1 placeholder: a default, not a measurement"));
            }
            return list;
        }
    }
}
