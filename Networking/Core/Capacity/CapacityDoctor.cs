using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace GameNet.Capacity
{
    /// <summary>
    /// The text printout of the capacity state for an operator: for each dimension the configured number, the Stage 1 placeholder, the validated limit (when a valid report is applied), the margin, the effective number and WHY, then the warnings
    /// and what the numbers mean. Pure (no clock, no files); every string that came from a file is cleaned before it is printed.
    /// </summary>
    public static class CapacityDoctor
    {
        public static string Print(CapacityEvaluation evaluation, CapacityFileLoadResult file = null)
        {
            var sb = new StringBuilder();
            sb.Append("Capacity doctor\n");
            if (evaluation == null)
            {
                sb.Append("  no evaluation\n");
                return sb.ToString();
            }
            sb.Append("  target machine class: ").Append(evaluation.TargetClass.Length == 0 ? "(none set: no report can apply)" : "'" + CapacityText.Clean(evaluation.TargetClass, 64) + "'").Append('\n');
            sb.Append("  capacity file: ").Append(Describe(file)).Append('\n');
            sb.Append('\n');
            sb.Append(Row("dimension", "configured", "placeholder", "validated", "margin", "effective", "basis")).Append('\n');
            foreach (CapacityDecision d in evaluation.Decisions)
            {
                string validated = double.IsNaN(d.ValidatedLimit) ? "-" : CapacityText.Num(d.ValidatedLimit) + (d.ValidatedBound == BoundKind.Known ? " (known)" : " (lower)");
                string margin = d.Validated ? CapacityText.Num(d.Margin * 100) + " %" : "-";
                string configured = double.IsNaN(d.Configured) ? "-" : double.IsInfinity(d.Configured) ? "unlimited" : CapacityText.Num(d.Configured);
                sb.Append(Row(d.Dimension.Id, configured, CapacityText.Num(d.Placeholder), validated, margin, CapacityText.Num(d.Effective), BasisText(d.Binding))).Append('\n');
                sb.Append("    why: ").Append(d.Why).Append('\n');
                if (d.Validated)
                    sb.Append("    evidence: load profile '").Append(CapacityText.Clean(d.ValidatedProfile.Length == 0 ? "(not stated)" : d.ValidatedProfile, 40)).Append("'")
                        .Append(d.ValidatedDevelopmentBuild ? ", measured with a DEVELOPMENT build (slower than a release build)" : "")
                        .Append(d.ValidatedBotsOnly ? "; " + CapacityProfiles.BotsNote : "").Append('\n');
                if (!double.IsNaN(d.OperatorLimit))
                    sb.Append("    operator limit: ").Append(CapacityText.Num(d.OperatorLimit)).Append('\n');
                if (!double.IsNaN(d.LiveLimit))
                    sb.Append("    live limit: ").Append(CapacityText.Num(d.LiveLimit)).Append('\n');
            }
            if (evaluation.Warnings.Count > 0)
            {
                sb.Append('\n').Append("  warnings:\n");
                foreach (string w in evaluation.Warnings)
                    sb.Append("    - ").Append(CapacityText.Clean(w, 200)).Append('\n');
            }
            if (file != null && (file.Errors.Count > 0 || file.Warnings.Count > 0))
            {
                sb.Append('\n').Append("  capacity file notes:\n");
                foreach (string e in file.Errors)
                    sb.Append("    ERROR: ").Append(CapacityText.Clean(e, 240)).Append('\n');
                foreach (string w in file.Warnings)
                    sb.Append("    - ").Append(CapacityText.Clean(w, 240)).Append('\n');
            }
            sb.Append('\n');
            sb.Append("  How to read this: a PLACEHOLDER is a safe default somebody chose, not a measurement. A validated limit is what a valid load report of this exact machine class and build showed holding AT LEAST (or, for 'known', where it stopped),\n");
            sb.Append("  less the margin (a policy number). Neither is a promise that the server holds that load with real players: the governor only ever lowers what you configured, and it never raises a limit by itself.\n");
            return sb.ToString();
        }

        private static string Describe(CapacityFileLoadResult f)
        {
            if (f == null)
                return "none given";
            switch (f.State)
            {
                case CapacityFileState.Absent:
                    return "absent (no capacity.json): the placeholders rule";
                case CapacityFileState.Refused:
                    return "REFUSED as a whole (the placeholders rule): " + (f.Errors.Count > 0 ? CapacityText.Clean(f.Errors[0], 200) : "see the notes");
                default:
                    return "loaded (" + f.File.Limits.Count.ToString(CultureInfo.InvariantCulture) + " limit(s), " + f.File.Reports.Count.ToString(CultureInfo.InvariantCulture) + " report(s))";
            }
        }

        private static string BasisText(CapacityBasis b)
        {
            switch (b)
            {
                case CapacityBasis.Configured: return "configured";
                case CapacityBasis.Placeholder: return "placeholder";
                case CapacityBasis.Report: return "report";
                case CapacityBasis.Operator: return "operator";
                case CapacityBasis.Live: return "live";
                default: return "unknown";
            }
        }

        private static string Row(string a, string b, string c, string d, string e, string f, string g) =>
            "  " + a.PadRight(16) + b.PadRight(12) + c.PadRight(13) + d.PadRight(18) + e.PadRight(9) + f.PadRight(11) + g;
    }
}
