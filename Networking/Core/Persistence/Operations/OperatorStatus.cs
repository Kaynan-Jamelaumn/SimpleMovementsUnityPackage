using System;
using System.Globalization;
using System.Text;

namespace GameNet.Persistence
{
    /// <summary>
    /// The one line the server's status log carries for the persistence layer: sessions, saves in flight, queue depth, value moves in escrow, failures. Pure formatting of numbers the caller read (so a test can check the text and the thresholds).
    /// The line starts with <c>[Persistence]</c>; a part that needs an operator's attention is marked with <c>!</c> so a log search for it is enough.
    /// </summary>
    public static class OperatorStatus
    {
        public static string Format(SessionGauges g, PersistenceStats s, ExecutorKind executor, string backend, long databaseFailures = 0)
        {
            if (s == null)
                s = new PersistenceStats();
            var ci = CultureInfo.InvariantCulture;
            var sb = new StringBuilder(220);
            sb.Append("[Persistence] ").Append(g.Total).Append(" session(s)");
            if (g.Total != g.Active)
            {
                sb.Append(" (");
                bool first = true;
                Part(sb, ref first, g.Active, "active");
                Part(sb, ref first, g.InTransit, "in transit");
                Part(sb, ref first, g.Parked, "parked");
                Part(sb, ref first, g.Closing, "closing");
                Part(sb, ref first, g.Lost, "LOST!");
                sb.Append(')');
            }
            sb.Append(" · ").Append(executor == ExecutorKind.Pooled ? "pooled" : "inline");
            if (!string.IsNullOrEmpty(backend))
                sb.Append(' ').Append(backend);
            sb.Append(" · in flight: ").Append(g.UnansweredWrites).Append(" write(s), queue ").Append(g.CellJobs + g.PoolQueue + g.PoolBlockingQueue).Append(", events ").Append(g.EventsQueued);
            sb.Append(" · escrow ").Append(g.InEscrow).Append(g.InEscrow > 0 ? "!" : "");
            if (g.UnsettledGroups > 0)
                sb.Append(" · unsettled trades ").Append(g.UnsettledGroups).Append('!');
            sb.Append(" · ").Append(s.Saves).Append(" saves (avg ").Append(s.AverageSaveMs.ToString("0.0", ci)).Append(" ms, max ").Append(s.MaxSaveMs.ToString("0.0", ci)).Append(" ms, ").Append(s.BytesWritten / 1024).Append(" KB)");
            sb.Append(" · ").Append(s.AtomicSaves).Append(" trades, ").Append(s.ValueMoves).Append(" value moves (").Append(s.ValueMovesUnknown).Append(" unknown)");
            sb.Append(" · failures ").Append(s.SaveFailures + databaseFailures);
            long odd = s.Fenced + s.Conflicts + s.Alarms + s.Faults + s.EventFaults;
            if (odd > 0)
                sb.Append(" · fenced ").Append(s.Fenced).Append(", conflicts ").Append(s.Conflicts).Append(", alarms ").Append(s.Alarms).Append(", faults ").Append(s.Faults + s.EventFaults).Append('!');
            return sb.ToString();
        }

        private static void Part(StringBuilder sb, ref bool first, int n, string what)
        {
            if (n <= 0)
                return;
            if (!first)
                sb.Append(", ");
            first = false;
            sb.Append(n).Append(' ').Append(what);
        }
    }
}
