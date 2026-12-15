using System;
using GameNet.Diagnostics;

namespace GameNet.Capacity
{
    /// <summary>
    /// Publishes the governor's decisions through <see cref="IMetrics"/> (the names are in <c>MetricCatalog</c>): <c>sm_capacity_limit{dim}</c> (the effective limit), <c>sm_capacity_configured{dim}</c> (what the operator configured, only when it is a number),
    /// <c>sm_capacity_validated{dim}</c> (1 when a valid applied load report of the target class backs the dimension, 0 when the limit is only a placeholder or a configured number),
    /// and <c>sm_capacity_file_state{state}</c> (1 on the current state of the capacity file, 0 on the others). The label values come from FIXED sets: the dimension id of a KNOWN dimension (players_node, runs_node, queue_node) and the three file states.
    /// Never a machine class, a report id or anything else that could grow.
    /// </summary>
    public static class CapacityMetrics
    {
        public static string StateLabel(CapacityFileState state) => state == CapacityFileState.Loaded ? "loaded" : state == CapacityFileState.Refused ? "refused" : "absent";

        public static void Publish(IMetrics metrics, CapacityEvaluation evaluation, CapacityFileState fileState)
        {
            IMetrics m = metrics ?? NullMetrics.Instance;
            if (evaluation != null)
                foreach (CapacityDecision d in evaluation.Decisions)
                {
                    string id = d.Dimension.Id;
                    m.Gauge("sm_capacity_limit{dim=\"" + id + "\"}", "The effective capacity limit of a dimension").Set(d.Effective);
                    m.Gauge("sm_capacity_validated{dim=\"" + id + "\"}", "1 when the dimension's limit is backed by a validated load report, 0 when it is a placeholder").Set(d.Validated ? 1 : 0);
                    if (!double.IsNaN(d.Configured) && !double.IsInfinity(d.Configured))
                        m.Gauge("sm_capacity_configured{dim=\"" + id + "\"}", "The capacity the operator configured for a dimension (before the governor)").Set(d.Configured);
                }
            m.Gauge("sm_capacity_file_state{state=\"absent\"}", "1 on the current state of the capacity file (absent, loaded or refused)").Set(fileState == CapacityFileState.Absent ? 1 : 0);
            m.Gauge("sm_capacity_file_state{state=\"loaded\"}", "1 on the current state of the capacity file (absent, loaded or refused)").Set(fileState == CapacityFileState.Loaded ? 1 : 0);
            m.Gauge("sm_capacity_file_state{state=\"refused\"}", "1 on the current state of the capacity file (absent, loaded or refused)").Set(fileState == CapacityFileState.Refused ? 1 : 0);
        }
    }
}
