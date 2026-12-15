using System;
using System.Collections.Generic;

namespace GameNet.Capacity
{
    /// <summary>
    /// The live guard with a MEMORY: it keeps the factor in force between evaluations, so one transient breach neither halves the server for good nor is the only thing that can ever move the factor.
    /// <list type="bullet">
    /// <item><b>Lowering</b> (<see cref="LiveGuard.Evaluate(IReadOnlyList{LoadSloVerdict}, double, ISet{string})"/>, a step of <see cref="LiveGuard.StepFactor"/>) happens only when a breach persists for
    /// <see cref="BreachEvaluationsToLower"/> evaluations in a row: one bad reading (a spike, a flood that is already over) changes nothing.</item>
    /// <item><b>Recovery</b> restores ONE step after <see cref="HealthyEvaluationsToRecover"/> healthy evaluations in a row (at least one objective was judged and none failed; NoData is neither), never above 1.0 (the factor of the
    /// limits an operator validated: nothing here ever raises a limit beyond them). Every change raises <see cref="Alarm"/>, so an operator sees a server that was throttled and a server that came back.</item>
    /// </list>
    /// An attacker who can push an objective to Fail therefore costs capacity only for as long as the pressure lasts (plus the recovery time), not until the next restart. Not thread safe: call it from one place (the telemetry tick).
    /// </summary>
    public sealed class LiveGuardTracker
    {
        /// <summary>POLICY number, not a measurement: a breach must be seen this many evaluations in a row before the factor is lowered.</summary>
        public int BreachEvaluationsToLower = 2;

        /// <summary>POLICY number, not a measurement: this many healthy evaluations in a row restore one step.</summary>
        public int HealthyEvaluationsToRecover = 10;

        /// <summary>Called with a short text whenever the factor changes (an operator alarm). Exceptions of the handler are swallowed.</summary>
        public Action<string> Alarm;

        public double Factor { get; private set; } = 1.0;

        public int ConsecutiveBreaches { get; private set; }

        public int ConsecutiveHealthy { get; private set; }

        /// <summary>One evaluation of the current verdicts. The result's <see cref="LiveGuardResult.Factor"/> is the factor in force AFTER this step.</summary>
        public LiveGuardResult Step(IReadOnlyList<LoadSloVerdict> verdicts, ISet<string> objectives = null)
        {
            LiveGuardResult r = LiveGuard.Evaluate(verdicts, Factor, objectives);
            if (r.Breached)
            {
                ConsecutiveHealthy = 0;
                ConsecutiveBreaches++;
                if (ConsecutiveBreaches >= Math.Max(1, BreachEvaluationsToLower) && r.Factor < Factor)
                {
                    Set(r.Factor, "lowered to " + r.Factor.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " (failing: " + string.Join(",", r.FailingIds) + ")");
                    ConsecutiveBreaches = 0; // the next step needs its own persistence
                }
            }
            else
            {
                ConsecutiveBreaches = 0;
                if (Judged(verdicts, objectives) > 0)
                    ConsecutiveHealthy++; // at least one objective had data and none failed
                if (Factor < 1.0 && ConsecutiveHealthy >= Math.Max(1, HealthyEvaluationsToRecover))
                {
                    double up = Factor / LiveGuard.StepFactor;
                    Set(up >= 0.999 ? 1.0 : up, "restored to " + (up >= 0.999 ? 1.0 : up).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " after " + ConsecutiveHealthy + " healthy evaluations");
                    ConsecutiveHealthy = 0;
                }
            }
            r.Factor = Factor;
            return r;
        }

        /// <summary>How many of the verdicts that the guard looks at actually judged something (NoData judges nothing).</summary>
        private static int Judged(IReadOnlyList<LoadSloVerdict> verdicts, ISet<string> objectives)
        {
            int n = 0;
            if (verdicts == null)
                return 0;
            foreach (LoadSloVerdict v in verdicts)
            {
                if (v == null || string.IsNullOrEmpty(v.Id) || v.Outcome == LoadVerdictOutcome.NoData || (objectives != null && !objectives.Contains(v.Id)))
                    continue;
                bool ignored = false;
                for (int i = 0; i < LiveGuard.IgnoredObjectiveIds.Count; i++)
                    if (string.Equals(LiveGuard.IgnoredObjectiveIds[i], v.Id, StringComparison.Ordinal))
                        ignored = true;
                if (!ignored)
                    n++;
            }
            return n;
        }

        private void Set(double factor, string text)
        {
            Factor = factor;
            try
            {
                Alarm?.Invoke("live guard " + text);
            }
            catch (Exception)
            {
            }
        }
    }
}
