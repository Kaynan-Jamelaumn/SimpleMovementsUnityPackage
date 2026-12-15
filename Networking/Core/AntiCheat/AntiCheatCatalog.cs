using System.Collections.Generic;

namespace GameNet.AntiCheat
{
    /// <summary>One detector, described for an operator and for the documentation: what it watches, how far it may act, and (just as important) what it CANNOT see.</summary>
    public sealed class DetectorInfo
    {
        public DetectorInfo(DetectorId id, string name, string watches, AntiCheatAction mayAct, string cannotSee)
        {
            Id = id;
            Name = name;
            Watches = watches;
            MayAct = mayAct;
            CannotSee = cannotSee;
        }

        public DetectorId Id { get; }
        public string Name { get; }
        public string Watches { get; }
        /// <summary>The strongest automatic action this detector can ever lead to (fixed in code).</summary>
        public AntiCheatAction MayAct { get; }
        public string CannotSee { get; }
    }

    /// <summary>One metric the anti-cheat code publishes, for the Telemetry catalog: the label KEYS are fixed enumerations, never a subject, an account, an address or a node.</summary>
    public sealed class AntiCheatMetricInfo
    {
        public AntiCheatMetricInfo(string name, string type, string[] labelKeys, string help)
        {
            Name = name;
            Type = type;
            LabelKeys = labelKeys;
            Help = help;
        }

        public string Name { get; }
        /// <summary>"counter" or "gauge".</summary>
        public string Type { get; }
        public string[] LabelKeys { get; }
        public string Help { get; }
    }

    /// <summary>The self-description of the anti-cheat module: detectors with their blind spots, and the metrics (so a test can prove the code and the catalog agree).</summary>
    public static class AntiCheatCatalog
    {
        private static readonly DetectorInfo[] detectors =
        {
            new DetectorInfo(DetectorId.InvalidRequest, "Invalid requests",
                "Requests the server's own validation refused, in two tiers: impossible for an unmodified client of the SAME protocol and content version (weight 2) and possible under lag or a race (weight 0.1).",
                AntiCheatAction.TempBan,
                "Attackers who speak the protocol correctly; modified clients that never send an invalid value; clients that lie about their version (their impossible requests are then not counted, by design: version skew is never a strike); "
                + "anything the handlers do not validate; and whether a site classified its tier correctly (a wrong tier at one validation site is invisible here)."),
            new DetectorInfo(DetectorId.InputCadence, "Input cadence",
                "How many movement inputs the server consumes per tick and per second against the tick rate, queue depth, and the server's own tick drift. The speed-hack of a server-authoritative game is more inputs than ticks.",
                AntiCheatAction.Flag,
                "Positions (it never looks at them: knockback, dashes, portals and respawns are invisible to it); a cheat small enough to stay inside the burst allowance; inhuman but legal-rate inputs (a bot); and anything not about input volume."),
            new DetectorInfo(DetectorId.ViewClaim, "View claims",
                "The lag compensation rewind a client claims against what its measured round trip justifies: the median of the last 30 claims over RTT x 0.75 + 250 ms (the margin covers interpolation, tick quantisation and path asymmetry), sustained for another 30 claims.",
                AntiCheatAction.Flag,
                "A cheater who inflates only some claims (below the median); a lag switch that inflates the measured RTT; combat that does not report its view tick; aim itself. Depends on the glue reporting the claim as a one-way view age."),
            new DetectorInfo(DetectorId.Aim, "Aim",
                "Evidence for human review: angular snap speed onto a target within a frame, hit rate by distance (confidence-bounded), reaction time. Report-only forever.",
                AntiCheatAction.Flag,
                "An aimbot built to look human (limited snap speed, humanised delay, capped hit rate); triggerbots that only press fire (only the reaction signal sees them); auto-target abilities if reported by mistake (they flag everybody); anything not about aim."),
            new DetectorInfo(DetectorId.SourceLedger, "Source ledger",
                "Bookkeeping instead of statistics: every creation of currency or items carries a source tag, transfers move value, and a balance that rose by more than was explained (beyond the kind's tolerance) is the signal.",
                AntiCheatAction.TempBan,
                "Value created and spent between two balance reports; a drip below the kind's tolerance at every report (ignored by design); duplication through a path that reports a legitimate source; ground items unless the world pool is reported as a subject; who benefits (the mule graph's job). "
                + "A creation path that forgets to report its source looks like minting: the contract on the glue is the whole detector."),
            new DetectorInfo(DetectorId.MuleGraph, "Mule graph",
                "Transfer edges inside a window: many-to-one funnels with no reciprocation, new accounts that only give, rapid forwarding chains (cycles excluded), with a small bonus for a shared address bucket.",
                AntiCheatAction.Flag,
                "Value that leaves through channels not reported as transfers (market, storage); thinly spread mules over many hops or hours; aged or bought accounts; who controls the accounts (a shared address is also a household); login-time correlation (not implemented)."),
        };

        private static readonly string[] None = new string[0];

        private static readonly AntiCheatMetricInfo[] metrics =
        {
            new AntiCheatMetricInfo("sm_anticheat_events_total", "counter", new[] { "detector" }, "Events handed to a detector."),
            new AntiCheatMetricInfo("sm_anticheat_findings_total", "counter", new[] { "detector" }, "Findings a detector raised."),
            new AntiCheatMetricInfo("sm_anticheat_actions_total", "counter", new[] { "detector", "action", "mode" }, "Automatic decisions. mode=shadow is what Enforce WOULD have done: the false-positive estimate of the thresholds."),
            new AntiCheatMetricInfo("sm_anticheat_downgraded_total", "counter", new[] { "reason" }, "Actions the policy turned into a lesser one (breaker, node cap, kick before ban, connection subject, no connection, disabled)."),
            new AntiCheatMetricInfo("sm_anticheat_enforcement_errors_total", "counter", new[] { "action" }, "Enforcement calls that threw."),
            new AntiCheatMetricInfo("sm_anticheat_version_skew_total", "counter", None, "Invalid requests not counted because the client was of another protocol or content version."),
            new AntiCheatMetricInfo("sm_anticheat_breaker_trips_total", "counter", None, "Times the circuit breaker tripped. Page on any increase."),
            new AntiCheatMetricInfo("sm_anticheat_node_trips_total", "counter", None, "Times a node exceeded its cap of automatic kicks or bans (hub). Page on any increase."),
            new AntiCheatMetricInfo("sm_anticheat_evidence_written_total", "counter", None, "Evidence lines handed to the sink."),
            new AntiCheatMetricInfo("sm_anticheat_evidence_dropped_total", "counter", None, "Evidence lines dropped by the write-rate limit or a failing sink."),
            new AntiCheatMetricInfo("sm_anticheat_state_evictions_total", "counter", new[] { "table" }, "Subjects a state table forgot to stay within its size (the detector loses that player's history): non-zero means the tables are smaller than the population."),
            new AntiCheatMetricInfo("sm_anticheat_internal_errors_total", "counter", None, "Reports that failed inside the engine (a bug)."),
            new AntiCheatMetricInfo("sm_anticheat_node_events_dropped_total", "counter", new[] { "reason" }, "Node reports the hub refused (rate, foreign_subject, bad_node)."),
            new AntiCheatMetricInfo("sm_anticheat_mode", "gauge", None, "0 off, 1 shadow, 2 enforce (the mode in effect: Enforce without an enforcement attached shows 1)."),
            new AntiCheatMetricInfo("sm_anticheat_subjects", "gauge", None, "Subjects the ledger remembers."),
            new AntiCheatMetricInfo("sm_anticheat_breaker_open", "gauge", None, "1 while the circuit breaker is open (automatic kicks and bans are flags)."),
            new AntiCheatMetricInfo("sm_anticheat_nodes_tripped", "gauge", None, "Nodes currently downgraded to flags after exceeding their kick or ban cap (hub)."),
        };

        /// <summary>The six detectors with what they watch, how far they may act and what they cannot see.</summary>
        public static IReadOnlyList<DetectorInfo> Detectors => detectors;

        /// <summary>Every metric the engine and the aggregator register (names without labels).</summary>
        public static IReadOnlyList<AntiCheatMetricInfo> Metrics => metrics;

        /// <summary>The detectors as text for a doctor printout or the docs.</summary>
        public static List<string> Describe()
        {
            var lines = new List<string>();
            foreach (DetectorInfo d in detectors)
            {
                lines.Add(d.Name + " (may at most: " + AntiCheatNames.Action(d.MayAct) + ")");
                lines.Add("  watches: " + d.Watches);
                lines.Add("  CANNOT SEE: " + d.CannotSee);
            }
            return lines;
        }
    }
}
