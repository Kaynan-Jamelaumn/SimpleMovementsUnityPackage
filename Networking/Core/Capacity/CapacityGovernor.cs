using System;
using System.Collections.Generic;
using System.Globalization;

namespace GameNet.Capacity
{
    /// <summary>What bound the effective value of a dimension.</summary>
    public enum CapacityBasis
    {
        /// <summary>The operator's own configured number was the smallest.</summary>
        Configured = 0,
        /// <summary>The Stage 1 placeholder (a default, never a measurement).</summary>
        Placeholder = 1,
        /// <summary>A validated limit of a valid, applied load report, reduced by the margin.</summary>
        Report = 2,
        /// <summary>An operator limit (lowers only).</summary>
        Operator = 3,
        /// <summary>The live SLO guard (lowers only).</summary>
        Live = 4,
        /// <summary>The dimension is not known to the governor (it has no placeholder): the configured number is passed through unchanged.</summary>
        Unknown = 5,
    }

    /// <summary>The configured (operator-chosen) value of one dimension: the number the game would use without the governor.</summary>
    public sealed class ConfiguredCapacity
    {
        public CapacityUnit Unit { get; }
        public CapacityScope Scope { get; }

        /// <summary>The configured number; NaN or +infinity mean "not configured / unlimited".</summary>
        public double Value { get; }

        public ConfiguredCapacity(CapacityUnit unit, CapacityScope scope, double value)
        {
            Unit = unit;
            Scope = scope;
            Value = value;
        }
    }

    /// <summary>Everything the governor worked out for one dimension, for the game, the metrics and the doctor.</summary>
    public sealed class CapacityDecision
    {
        public CapacityDimension Dimension { get; internal set; }

        /// <summary>What the operator configured; NaN when nothing (or NaN) was configured.</summary>
        public double Configured { get; internal set; } = double.NaN;

        /// <summary>The Stage 1 placeholder; NaN for an unknown dimension.</summary>
        public double Placeholder { get; internal set; } = double.NaN;

        /// <summary>The validated limit (the measured number of the smallest applicable valid report limit, BEFORE the margin); NaN when no valid report applies.</summary>
        public double ValidatedLimit { get; internal set; } = double.NaN;

        public BoundKind? ValidatedBound { get; internal set; }
        public string ReportId { get; internal set; } = "";

        /// <summary>The load profile of the limit that binds the ceiling ("" when no report applies) and whether it was measured with a development build. The doctor and the Why text print them.</summary>
        public string ValidatedProfile { get; internal set; } = "";
        public bool ValidatedDevelopmentBuild { get; internal set; }

        /// <summary>True when the binding report limit comes from server-side bots without a connection (network and per-owner state cost not measured).</summary>
        public bool ValidatedBotsOnly => CapacityProfiles.IsBots(ValidatedProfile);

        /// <summary>How many report limits (different profiles of the same dimension and class) were considered: the smallest ceiling won.</summary>
        public int ValidatedLimitCount { get; internal set; }

        /// <summary>The margin that was used (a fraction, after clamping).</summary>
        public double Margin { get; internal set; }

        /// <summary>The ceiling before the configured value and the lowering limits: the placeholder, or the validated limit x (1 - margin).</summary>
        public double Ceiling { get; internal set; } = double.NaN;

        public double OperatorLimit { get; internal set; } = double.NaN;
        public double LiveLimit { get; internal set; } = double.NaN;

        /// <summary>The number the game may use. Finite, never negative, never above the configured value, whole for count units. For a dimension the governor does not know (<see cref="CapacityBasis.Unknown"/>) it is NOT governed: the configured number passes through (rounded down for counts) and "unset" or "unlimited" is <see cref="double.MaxValue"/> (no cap), never 0.</summary>
        public double Effective { get; internal set; }

        public CapacityBasis Binding { get; internal set; }

        /// <summary>True when a valid applied load report of the target class backs this dimension.</summary>
        public bool Validated { get; internal set; }

        public string Why { get; internal set; } = "";
        public IReadOnlyList<string> Warnings { get; internal set; } = new string[0];

        /// <summary><see cref="Effective"/> as an int, clamped to the int range.</summary>
        public int EffectiveInt => Effective >= int.MaxValue ? int.MaxValue : Effective <= 0 ? 0 : (int)Effective;
    }

    /// <summary>The decisions for every dimension the governor knows, with the warnings (unknown dimensions, other classes, unusable limits). Warnings are not errors: the game goes on with the placeholders.</summary>
    public sealed class CapacityEvaluation
    {
        public string TargetClass { get; internal set; } = "";
        public IReadOnlyList<CapacityDecision> Decisions { get; internal set; } = new CapacityDecision[0];
        public IReadOnlyList<string> Warnings { get; internal set; } = new string[0];

        public CapacityDecision Find(CapacityUnit unit, CapacityScope scope)
        {
            foreach (CapacityDecision d in Decisions)
                if (d.Dimension.Unit == unit && d.Dimension.Scope == scope)
                    return d;
            return null;
        }

        /// <summary>The effective value of a dimension, or the NaN when the governor does not know it.</summary>
        public double Effective(CapacityUnit unit, CapacityScope scope)
        {
            CapacityDecision d = Find(unit, scope);
            return d == null ? double.NaN : d.Effective;
        }
    }

    /// <summary>
    /// The CLAMP-ONLY capacity governor: pure functions, no clock, no state, no I/O.
    /// <para>For one dimension: <c>effective = floor( min(configured, ceiling, operator limits, live limits) )</c> where the ceiling is the Stage 1 placeholder (<see cref="CapacityPlaceholders"/>) unless a VALID load report of the target class
    /// has been applied by an operator, in which case it is <c>validated limit x (1 - margin)</c> (for a <c>lower</c> bound that is "at most what was measured to hold, less the margin"; a <c>known</c> bound uses the same formula).
    /// So it can only LOWER what the operator configured or keep it; it never raises a configured number, and it only lets the effective value exceed the placeholder when the operator configured more AND a valid applied report supports it.
    /// Operator limits and live limits can only lower. Unknown dimensions, limits of another machine class, limits that are not finite or negative, and report limits that are not validated are IGNORED with a warning, never an error.</para>
    /// <para>HONEST STATEMENT. The effective number is "the smaller of what you configured and what the evidence we hold allows". With no applied report the evidence is nothing and the number is a PLACEHOLDER: it says the server is safe by default, NOT that the server holds that many players.
    /// With a report, the number means "a valid load report of this exact machine class and build showed at least this much holding, and we keep a margin below it (a policy number)". It never means that the server will hold that load in production:
    /// real players, content and networks differ from the load profile, and a container or hub-only measurement is never a Unity node measurement. The governor never raises itself from live data; there is no auto-raising.</para>
    /// <para>Whether a limit really comes from a valid report is decided by <see cref="CapacityFile"/> (it re-validates and checks digests on every load) and <see cref="LoadReportValidator"/>; the governor trusts the <see cref="CapacityLimit.Validated"/> flag of the limits it is given,
    /// so only trusted code may build such limits by hand (the tests do).</para>
    /// </summary>
    public static class CapacityGovernor
    {
        /// <summary>POLICY number, not a measurement: the default safety margin below a validated limit (20 %).</summary>
        public const double DefaultMarginFraction = 0.20;

        /// <summary>POLICY number, not a measurement: the smallest margin the governor honours (5 %): a smaller (or negative) margin is raised to this.</summary>
        public const double MinMarginFraction = 0.05;

        private const int MaxWarnings = 32;

        /// <summary>The margin the governor will actually use: NaN becomes the default, then it is clamped to [<see cref="MinMarginFraction"/>, 1].</summary>
        public static double ClampMargin(double margin)
        {
            if (double.IsNaN(margin))
                margin = DefaultMarginFraction;
            if (margin < MinMarginFraction)
                margin = MinMarginFraction;
            if (margin > 1)
                margin = 1;
            return margin;
        }

        /// <summary>The effective value of one dimension. See <see cref="Decide"/> for the details.</summary>
        public static double Effective(CapacityDimension dimension, double configured, IReadOnlyList<CapacityLimit> limits, double marginFraction) =>
            Decide(dimension, configured, limits, marginFraction).Effective;

        /// <summary>The decision for one dimension with the reasons. Never throws for any numbers; a null dimension is a programming error (ArgumentNullException).</summary>
        public static CapacityDecision Decide(CapacityDimension dimension, double configured, IReadOnlyList<CapacityLimit> limits, double marginFraction)
        {
            if (dimension == null)
                throw new ArgumentNullException(nameof(dimension));
            var warnings = new List<string>();
            double margin = ClampMargin(marginFraction);
            var d = new CapacityDecision { Dimension = dimension, Margin = margin };
            d.Configured = double.IsNaN(configured) ? double.NaN : configured;
            double cfg = double.IsNaN(configured) ? double.PositiveInfinity : configured < 0 ? 0 : configured;

            if (!CapacityPlaceholders.TryGet(dimension.Unit, dimension.Scope, out double placeholder))
            {
                d.Binding = CapacityBasis.Unknown;
                d.Effective = Finish(dimension, double.IsPositiveInfinity(cfg) ? double.MaxValue : cfg); // not governed: the configured number passes through; unset and unlimited stay "no cap" (double.MaxValue), never 0
                d.Why = "the governor does not know dimension " + dimension.Id + " (it has no placeholder): the configured number is passed through unchanged";
                warnings.Add("dimension " + dimension.Id + " is unknown to the governor and was left alone");
                d.Warnings = warnings;
                return d;
            }
            d.Placeholder = placeholder;

            bool trustReports = dimension.Class.Length > 0;
            bool haveReport = false;
            double reportCeiling = double.PositiveInfinity;
            double lowerOperator = double.PositiveInfinity;
            double lowerLive = double.PositiveInfinity;
            if (limits != null)
            {
                foreach (CapacityLimit l in limits)
                {
                    if (l == null || l.Dimension == null || !l.Dimension.SameKind(dimension))
                        continue;
                    string label = CapacityWords.Text(l.Source) + " limit for " + l.Dimension;
                    if (!CapacityText.IsFinite(l.Value) || l.Value < 0)
                    {
                        AddWarning(warnings, label + " ignored: the number is not finite and non-negative");
                        continue;
                    }
                    bool sameClass = l.Dimension.Equals(dimension);
                    if (l.Source == CapacitySource.Report)
                    {
                        if (!sameClass)
                            AddWarning(warnings, label + " ignored: it was measured for another machine class than '" + CapacityText.Clean(dimension.Class, 40) + "'");
                        else if (!trustReports)
                            AddWarning(warnings, label + " ignored: no target machine class is set, so no report can apply");
                        else if (!l.Validated || string.IsNullOrEmpty(l.ReportId))
                            AddWarning(warnings, label + " ignored: it is not validated or names no report");
                        else
                        {
                            double c = l.Value * (1.0 - margin);
                            if (c < reportCeiling || !haveReport)
                            {
                                reportCeiling = c;
                                d.ValidatedLimit = l.Value;
                                d.ValidatedBound = l.Bound;
                                d.ReportId = l.ReportId;
                                d.ValidatedProfile = l.Profile;
                                d.ValidatedDevelopmentBuild = l.DevelopmentBuild;
                            }
                            d.ValidatedLimitCount++;
                            haveReport = true;
                        }
                        continue;
                    }
                    // operator, live and placeholder limits can only LOWER
                    if (!sameClass && l.Dimension.Class.Length != 0)
                    {
                        AddWarning(warnings, label + " ignored: it is for another machine class");
                        continue;
                    }
                    if (l.Source == CapacitySource.Live)
                        lowerLive = Math.Min(lowerLive, l.Value);
                    else
                        lowerOperator = Math.Min(lowerOperator, l.Value);
                }
            }
            d.Validated = haveReport;
            double ceiling = haveReport ? reportCeiling : placeholder;
            d.Ceiling = ceiling;
            d.OperatorLimit = double.IsPositiveInfinity(lowerOperator) ? double.NaN : lowerOperator;
            d.LiveLimit = double.IsPositiveInfinity(lowerLive) ? double.NaN : lowerLive;

            // the smallest term binds; on a tie the earlier of: configured, ceiling, operator, live
            double best = cfg;
            CapacityBasis basis = CapacityBasis.Configured;
            if (ceiling < best)
            {
                best = ceiling;
                basis = haveReport ? CapacityBasis.Report : CapacityBasis.Placeholder;
            }
            if (lowerOperator < best)
            {
                best = lowerOperator;
                basis = CapacityBasis.Operator;
            }
            if (lowerLive < best)
            {
                best = lowerLive;
                basis = CapacityBasis.Live;
            }
            d.Binding = basis;
            d.Effective = Finish(dimension, best);
            d.Why = Explain(d, cfg);
            d.Warnings = warnings;
            return d;
        }

        private static void AddWarning(List<string> warnings, string text)
        {
            if (warnings.Count < MaxWarnings && !warnings.Contains(text))
                warnings.Add(text);
        }

        /// <summary>Never NaN, never negative, whole for count units, finite.</summary>
        private static double Finish(CapacityDimension dimension, double v)
        {
            if (double.IsNaN(v) || v <= 0)
                return 0;
            if (v > double.MaxValue)
                v = double.MaxValue;
            return dimension.IsCount ? Math.Floor(v) : v;
        }

        private static string Explain(CapacityDecision d, double cfg)
        {
            string eff = CapacityText.Num(d.Effective);
            switch (d.Binding)
            {
                case CapacityBasis.Configured:
                    return "the configured value " + eff + " is within the ceiling of " + CapacityText.Num(d.Ceiling) + (d.Validated ? " (validated)" : " (the placeholder)");
                case CapacityBasis.Placeholder:
                    return "limited to the Stage 1 placeholder " + CapacityText.Num(d.Placeholder) + " (configured " + (double.IsPositiveInfinity(cfg) ? "nothing" : CapacityText.Num(cfg)) + "): no valid load report of class '" + CapacityText.Clean(d.Dimension.Class, 40)
                        + "' is applied; a placeholder is a default, not a measurement";
                case CapacityBasis.Report:
                    return "limited to " + eff + " = validated limit " + CapacityText.Num(d.ValidatedLimit) + " (" + (d.ValidatedBound == BoundKind.Known ? "known bound" : "lower bound: it held at least this much") + ", report " + CapacityText.Clean(d.ReportId, 40)
                        + (d.ValidatedProfile.Length > 0 ? ", profile " + CapacityText.Clean(d.ValidatedProfile, 40) : "") + (d.ValidatedDevelopmentBuild ? ", measured with a DEVELOPMENT build" : "")
                        + ") less a margin of " + CapacityText.Num(d.Margin * 100) + " %" + (d.ValidatedLimitCount > 1 ? "; the smallest of " + d.ValidatedLimitCount.ToString(CultureInfo.InvariantCulture) + " report limits (several load profiles)" : "")
                        + (d.ValidatedBotsOnly ? "; evidence from " + CapacityProfiles.BotsNote : "");
                case CapacityBasis.Operator:
                    return "limited to " + eff + " by an operator limit of " + CapacityText.Num(d.OperatorLimit);
                default:
                    return "lowered to " + eff + " by the live guard (live limit " + CapacityText.Num(d.LiveLimit) + ")";
            }
        }

        /// <summary>
        /// The decisions for every dimension the governor knows, for the machine class <paramref name="targetClass"/>. <paramref name="configured"/> may be null or partial (a missing dimension is "not configured": its effective value is its ceiling).
        /// Configured entries and limits for dimensions that are not known are ignored with a warning. Never throws for any input.
        /// </summary>
        public static CapacityEvaluation Evaluate(string targetClass, IReadOnlyList<ConfiguredCapacity> configured, IReadOnlyList<CapacityLimit> limits, double marginFraction)
        {
            var result = new CapacityEvaluation { TargetClass = targetClass ?? "" };
            var warnings = new List<string>();
            IReadOnlyList<CapacityDimension> known = CapacityPlaceholders.Known(targetClass ?? "");
            if (known.Count == 0)
            {
                AddWarning(warnings, "the target machine class is not a valid label: no dimension was evaluated");
                result.Warnings = warnings;
                return result;
            }
            if (configured != null)
                foreach (ConfiguredCapacity c in configured)
                    if (c != null && !CapacityPlaceholders.IsKnown(c.Unit, c.Scope))
                        AddWarning(warnings, "configured value for unknown dimension " + CapacityWords.Text(c.Unit) + "/" + CapacityWords.Text(c.Scope) + " ignored");
            if (limits != null)
                foreach (CapacityLimit l in limits)
                    if (l != null && l.Dimension != null && !CapacityPlaceholders.IsKnown(l.Dimension.Unit, l.Dimension.Scope))
                        AddWarning(warnings, "limit for unknown dimension " + CapacityWords.Text(l.Dimension.Unit) + "/" + CapacityWords.Text(l.Dimension.Scope) + " ignored");
            var decisions = new List<CapacityDecision>(known.Count);
            foreach (CapacityDimension dim in known)
            {
                double cfg = double.NaN;
                if (configured != null)
                    foreach (ConfiguredCapacity c in configured)
                        if (c != null && c.Unit == dim.Unit && c.Scope == dim.Scope)
                        {
                            cfg = c.Value; // the last entry for a dimension wins
                        }
                CapacityDecision d = Decide(dim, cfg, limits, marginFraction);
                decisions.Add(d);
                foreach (string w in d.Warnings)
                    AddWarning(warnings, w);
            }
            result.Decisions = decisions;
            result.Warnings = warnings;
            return result;
        }
    }
}
