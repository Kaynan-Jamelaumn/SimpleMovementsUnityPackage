using System;
using System.Collections.Generic;
using GameNet.Telemetry;

namespace GameNet.Capacity
{
    /// <summary>What the live guard decided from the current objective verdicts.</summary>
    public sealed class LiveGuardResult
    {
        /// <summary>True when at least one considered objective is failing now.</summary>
        public bool Breached { get; internal set; }

        public IReadOnlyList<string> FailingIds { get; internal set; } = new string[0];

        /// <summary>The factor (0..1) to multiply the effective limits by: never above the factor that was passed in, so it can only go DOWN.</summary>
        public double Factor { get; internal set; } = 1.0;

        /// <summary>How many verdicts were looked at (the capacity objective itself is not).</summary>
        public int Considered { get; internal set; }
    }

    /// <summary>
    /// The live guard: when the service objectives (slo.json) are breached WHILE the server runs, it lowers the effective limits one step at a time. It can only LOWER, never raise: the factor it returns is never above the one passed in, and
    /// nothing in this module ever turns a good reading into a higher limit (there is no auto-raising governor: raising needs an operator to apply a valid load report).
    /// These functions are STATELESS: they lower relative to the factor the CALLER passes in, so a caller that does not carry the factor back in gets the full limit again on the next clean reading. Use <see cref="LiveGuardTracker"/> (it keeps the factor,
    /// needs a persistent breach before it lowers and restores at most the operator-validated limit, one step after many healthy evaluations) in a running server.
    /// NoData is not a breach (the guard cannot judge what is not measured), and the objective about capacity itself (<c>capacity_validated</c>) is never fed back into the limits it describes.
    /// </summary>
    public static class LiveGuard
    {
        /// <summary>POLICY number, not a measurement: each evaluation that finds a breach multiplies the factor by 0.9.</summary>
        public const double StepFactor = 0.9;

        /// <summary>POLICY number, not a measurement: the live guard never lowers below half (0.5) of what the governor allows, so a noisy objective cannot close the server.</summary>
        public const double MinFactor = 0.5;

        /// <summary>Objective ids that must not feed the guard.</summary>
        public static readonly IReadOnlyList<string> IgnoredObjectiveIds = new[] { "capacity_validated" };

        /// <summary>A one-shot reading from a factor of 1.0. STATELESS: it forgets the previous factor, so a server must not call it in a loop: use <see cref="LiveGuardTracker"/> or pass the factor in force to the overload below.</summary>
        [Obsolete("Stateless: it starts from factor 1.0 on every call. Use LiveGuardTracker, or Evaluate(verdicts, currentFactor, objectives) with the factor in force.", false)]
        public static LiveGuardResult Evaluate(IReadOnlyList<LoadSloVerdict> verdicts) => Evaluate(verdicts, 1.0, null);

        /// <summary>The same for the SLO monitor's report.</summary>
        public static LiveGuardResult Evaluate(SloReport report, double currentFactor = 1.0, ISet<string> objectives = null) => Evaluate(FromSloReport(report), currentFactor, objectives);

        /// <param name="verdicts">The current verdicts (null = none).</param>
        /// <param name="currentFactor">The factor in force; the result is never above it (NaN counts as 1).</param>
        /// <param name="objectives">Only these objective ids count (null = all except <see cref="IgnoredObjectiveIds"/>).</param>
        public static LiveGuardResult Evaluate(IReadOnlyList<LoadSloVerdict> verdicts, double currentFactor, ISet<string> objectives)
        {
            double cur = double.IsNaN(currentFactor) || currentFactor > 1 ? 1.0 : currentFactor < 0 ? 0 : currentFactor;
            var failing = new List<string>();
            int considered = 0;
            if (verdicts != null)
                foreach (LoadSloVerdict v in verdicts)
                {
                    if (v == null || string.IsNullOrEmpty(v.Id) || IsIgnored(v.Id) || (objectives != null && !objectives.Contains(v.Id)))
                        continue;
                    considered++;
                    if (v.Outcome == LoadVerdictOutcome.Fail && !failing.Contains(v.Id))
                        failing.Add(v.Id);
                }
            var r = new LiveGuardResult { Considered = considered, FailingIds = failing, Breached = failing.Count > 0 };
            double next = cur;
            if (r.Breached)
                next = Math.Min(cur, Math.Max(MinFactor, cur * StepFactor));
            r.Factor = next;
            return r;
        }

        private static bool IsIgnored(string id)
        {
            for (int i = 0; i < IgnoredObjectiveIds.Count; i++)
                if (string.Equals(IgnoredObjectiveIds[i], id, StringComparison.Ordinal))
                    return true;
            return false;
        }

        /// <summary><paramref name="effective"/> multiplied by the guard's factor: never above <paramref name="effective"/>. NaN and negative give 0.</summary>
        public static double Apply(double effective, LiveGuardResult result)
        {
            if (double.IsNaN(effective) || effective <= 0)
                return 0;
            double f = result == null || double.IsNaN(result.Factor) || result.Factor > 1 ? 1.0 : result.Factor < 0 ? 0 : result.Factor;
            return effective * f;
        }

        /// <summary>The guard's result as a Live limit for the governor (lowers only): the decision's effective value times the factor, rounded down for count units. Null when nothing is breached.</summary>
        public static CapacityLimit ToLimit(CapacityDecision decision, LiveGuardResult result, string appliedAtUtc)
        {
            if (decision == null || result == null || result.Factor >= 1.0)
                return null;
            double v = Apply(decision.Effective, result);
            if (decision.Dimension.IsCount)
                v = Math.Floor(v);
            return new CapacityLimit(decision.Dimension, v, CapacitySource.Live, false, "", appliedAtUtc ?? "", "live guard: " + string.Join(",", ToArray(result.FailingIds)));
        }

        private static string[] ToArray(IReadOnlyList<string> list)
        {
            var a = new string[list.Count];
            for (int i = 0; i < a.Length; i++)
                a[i] = list[i];
            return a;
        }

        public static List<LoadSloVerdict> FromSloReport(SloReport report)
        {
            var list = new List<LoadSloVerdict>();
            if (report == null)
                return list;
            foreach (SloResult r in report.Results)
            {
                LoadVerdictOutcome o = r.Outcome == SloOutcome.Pass ? LoadVerdictOutcome.Pass : r.Outcome == SloOutcome.Fail ? LoadVerdictOutcome.Fail : LoadVerdictOutcome.NoData;
                list.Add(new LoadSloVerdict(r.Target.Id, o, r.Observed));
            }
            return list;
        }
    }
}
