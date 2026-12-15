using System;

namespace GameNet.AntiCheat
{
    /// <summary>
    /// How the anti-cheat engine behaves. <see cref="Off"/> does no work at all. <see cref="Shadow"/> records everything (scores, evidence, metrics, log lines) and works out what it WOULD do, but never acts:
    /// that is the mode to run first, and the number of would-be actions per hour is the false-positive estimate of the thresholds. <see cref="Enforce"/> acts (kick, temporary ban) and is only ever chosen
    /// explicitly, after the thresholds have been calibrated on real traffic in Shadow.
    /// </summary>
    public enum AntiCheatMode : byte
    {
        Off = 0,
        Shadow = 1,
        Enforce = 2,
    }

    /// <summary>
    /// What the engine decided about a subject. There is deliberately no permanent ban here: code can flag, kick and ban for a limited time; a permanent ban is an operator action through
    /// <see cref="AntiCheatEngine.OperatorBan"/>, which needs an operator id.
    /// </summary>
    public enum AntiCheatAction : byte
    {
        None = 0,
        /// <summary>Mark the subject for human review. Never changes what the player can do.</summary>
        Flag = 1,
        /// <summary>Disconnect the current connection. The player can log in again.</summary>
        Kick = 2,
        /// <summary>Refuse the account for a limited time (24 hours by default, 7 days at most).</summary>
        TempBan = 3,
    }

    /// <summary>
    /// The CLOSED set of things the game can tell the engine (one readonly struct each, see the <c>*Event</c> types; <see cref="IAntiCheatReporter"/> has exactly one <c>Report</c> overload per kind).
    /// Nothing else can be reported: a new kind is a design decision, not a string.
    /// </summary>
    public enum AntiCheatEventKind : byte
    {
        InvalidRequest = 0,
        InputSample = 1,
        ViewClaim = 2,
        AimSample = 3,
        ValueCreated = 4,
        ValueBalance = 5,
        Transfer = 6,
        Login = 7,
    }

    /// <summary>The detectors. <see cref="Operator"/> is not a detector: it labels the actions a human operator took.</summary>
    public enum DetectorId : byte
    {
        InvalidRequest = 0,
        InputCadence = 1,
        ViewClaim = 2,
        Aim = 3,
        SourceLedger = 4,
        MuleGraph = 5,
        Operator = 6,
    }

    /// <summary>
    /// The score components a subject's ledger keeps (several per detector where the signals have different confidence). Decisions are made per component, so a weak signal can never be added
    /// to other weak signals until it looks strong: only the components marked as able to act (see <see cref="AntiCheatCatalog"/>) can ever reach a kick or a ban.
    /// </summary>
    public enum ScoreComponent : byte
    {
        /// <summary>A request an unmodified client of the same protocol and content version cannot send.</summary>
        InvalidImpossible = 0,
        /// <summary>A request that is possible under lag or a race (stale sequence number, a slot that just moved). Never acts alone.</summary>
        InvalidPossible = 1,
        InputCadence = 2,
        ViewClaim = 3,
        Aim = 4,
        /// <summary>A balance rose by more than was explained, but by less than the "large" amount.</summary>
        SourceMinor = 5,
        /// <summary>A balance rose by more than the large (high confidence) amount without any recorded source.</summary>
        SourceMajor = 6,
        MuleGraph = 7,
    }

    /// <summary>How sure a client-side check is that a request is an attack. See <see cref="InvalidRequestDetector"/>.</summary>
    public enum InvalidRequestTier : byte
    {
        /// <summary>Possible for an honest client under lag, a race or a stale view (stale sequence number, a slot that just moved, a target that just died). Weight 0.1, and never enough alone for anything.</summary>
        PossibleUnderLagOrRace = 0,
        /// <summary>IMPOSSIBLE for an unmodified client of the SAME protocol and content version as the server (NaN or infinity, an undefined enum value, a foreign slot id, text longer than the client allows,
        /// a failed MAC). The highest-precision signal: weight 2, and counted only when the versions the client announced equal the server's.</summary>
        Impossible = 1,
    }

    /// <summary>Fixed names used as metric label values and in evidence (never anything that came from a player).</summary>
    public static class AntiCheatNames
    {
        private static readonly string[] detectors = { "invalid_request", "input_cadence", "view_claim", "aim", "source_ledger", "mule_graph", "operator" };
        private static readonly string[] actions = { "none", "flag", "kick", "temp_ban" };
        private static readonly string[] modes = { "off", "shadow", "enforce" };
        private static readonly string[] components =
        {
            "invalid_impossible", "invalid_possible", "input_cadence", "view_claim", "aim", "source_minor", "source_major", "mule_graph",
        };

        public const int DetectorCount = 7;
        public const int ComponentCount = 8;

        public static string Detector(DetectorId d) => (int)d >= 0 && (int)d < detectors.Length ? detectors[(int)d] : "unknown";

        public static string Action(AntiCheatAction a) => (int)a >= 0 && (int)a < actions.Length ? actions[(int)a] : "unknown";

        public static string Mode(AntiCheatMode m) => (int)m >= 0 && (int)m < modes.Length ? modes[(int)m] : "unknown";

        public static string Component(ScoreComponent c) => (int)c >= 0 && (int)c < components.Length ? components[(int)c] : "unknown";

        /// <summary>The detector a component belongs to.</summary>
        public static DetectorId DetectorOf(ScoreComponent c)
        {
            switch (c)
            {
                case ScoreComponent.InvalidImpossible:
                case ScoreComponent.InvalidPossible:
                    return DetectorId.InvalidRequest;
                case ScoreComponent.InputCadence:
                    return DetectorId.InputCadence;
                case ScoreComponent.ViewClaim:
                    return DetectorId.ViewClaim;
                case ScoreComponent.Aim:
                    return DetectorId.Aim;
                case ScoreComponent.SourceMinor:
                case ScoreComponent.SourceMajor:
                    return DetectorId.SourceLedger;
                default:
                    return DetectorId.MuleGraph;
            }
        }

        /// <summary>
        /// The strongest action each component may EVER lead to, fixed in code: a setting can lower it but never raise it. Only the "impossible request" and "large unexplained value" components may
        /// kick or ban; the aim monitor, the cadence and view-claim monitors and the mule graph can only flag for a human (the first two are report-only forever: their false-positive risk is real and the
        /// evidence is meant for review); the lag-tolerant request tier and the minor ledger signal cannot even flag alone.
        /// </summary>
        public static AntiCheatAction CeilingOf(ScoreComponent c)
        {
            switch (c)
            {
                case ScoreComponent.InvalidImpossible:
                case ScoreComponent.SourceMajor:
                    return AntiCheatAction.TempBan;
                case ScoreComponent.InputCadence:
                case ScoreComponent.ViewClaim:
                case ScoreComponent.Aim:
                case ScoreComponent.SourceMinor:
                case ScoreComponent.MuleGraph:
                    return AntiCheatAction.Flag;
                default:
                    return AntiCheatAction.None;
            }
        }
    }

    /// <summary>
    /// Subjects are opaque strings: an ACCOUNT key (a pseudonymous id, never a name) once the player is logged in, otherwise the CONNECTION key. A connection can be kicked but not banned (there is no
    /// account to refuse), so the engine turns a ban into a kick for connection subjects. Keep one string per connection and reuse it: building it per event costs an allocation per event.
    /// </summary>
    public static class AntiCheatSubject
    {
        public const int MaxLength = 64;
        public const string ConnectionPrefix = "conn:";

        /// <summary>The subject of a connection that has no account yet (or whose account is unknown).</summary>
        public static string ForConnection(long connKey) => ConnectionPrefix + connKey.ToString(System.Globalization.CultureInfo.InvariantCulture);

        public static bool IsConnection(string subject) => subject != null && subject.StartsWith(ConnectionPrefix, StringComparison.Ordinal);

        /// <summary>
        /// A label-like string (an rpc id, a value kind) kept as it is when it is short, and replaced by the constant "(long)" when it is not: no allocation, and a hostile sender cannot make the engine
        /// compare or store megabytes. Null becomes an empty string.
        /// </summary>
        public static string BoundedKey(string s, int maxLength) => s == null ? "" : s.Length <= maxLength ? s : "(long)";

        /// <summary>
        /// The key the tables use: the same instance when it is already fine, a bounded stand-in (first 48 characters, a marker and a hash of its start, its end and its length) when it is too long, null when it is
        /// missing. An over-long key is not an error worth failing on, but it must not be stored whole.
        /// </summary>
        public static string Normalize(string subject)
        {
            if (string.IsNullOrEmpty(subject))
                return null;
            if (subject.Length <= MaxLength)
                return subject;
            // hashing is bounded as well: the first 256 characters, the last 64 and the length (a megabyte key must not cost a millisecond per event)
            uint h = 2166136261;
            int head = Math.Min(subject.Length, 256);
            for (int i = 0; i < head; i++)
                h = (h ^ subject[i]) * 16777619;
            for (int i = Math.Max(head, subject.Length - 64); i < subject.Length; i++)
                h = (h ^ subject[i]) * 16777619;
            h = (h ^ (uint)subject.Length) * 16777619;
            // never cut a surrogate pair in half: a lone high surrogate at the end of the stored key is invalid UTF-16 (replaced by '?' in some sinks, an exception in strict encoders); the hash still covers the whole text
            int keep = char.IsHighSurrogate(subject[47]) ? 47 : 48;
            return subject.Substring(0, keep) + "~" + h.ToString("x8", System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    /// <summary>What the engine decided for one report.</summary>
    public readonly struct AntiCheatDecision
    {
        private readonly string reason;
        private readonly string subject;

        /// <summary>The nothing-happened decision (what a quiet event, an event in Off mode and a bad event all return).</summary>
        public static readonly AntiCheatDecision None = default(AntiCheatDecision);

        public AntiCheatDecision(AntiCheatAction action, AntiCheatAction suggested, DetectorId detector, string reason, double score, double detectorScore, long evidenceId, bool permanent = false, bool enforcementFailed = false, string subject = null)
        {
            this.subject = subject;
            Action = action;
            Suggested = suggested;
            Detector = detector;
            this.reason = reason;
            Score = score;
            DetectorScore = detectorScore;
            EvidenceId = evidenceId;
            Permanent = permanent;
            EnforcementFailed = enforcementFailed;
        }

        /// <summary>The subject the decision is about. It can differ from the subject of the event that caused it (a transfer can flag the receiver or the giver). Empty for no decision.</summary>
        public string Subject => subject ?? "";

        /// <summary>What was DONE: always <see cref="AntiCheatAction.None"/> unless the engine is in Enforce mode and called the enforcement.</summary>
        public AntiCheatAction Action { get; }

        /// <summary>What the policy decided, whatever the mode (after cooldowns and the circuit breaker). In Shadow mode this is "what Enforce would have done".</summary>
        public AntiCheatAction Suggested { get; }

        public DetectorId Detector { get; }

        /// <summary>A short internal code for logs and evidence. It is never shown to a player: it would tell a cheater which rule caught them.</summary>
        public string Reason => reason ?? "";

        /// <summary>The subject's total score (all components, decayed to now) after this report.</summary>
        public double Score { get; }

        /// <summary>The score of the component that produced this decision.</summary>
        public double DetectorScore { get; }

        /// <summary>The evidence record written for this decision (0 = none).</summary>
        public long EvidenceId { get; }

        /// <summary>True only for an operator's permanent ban.</summary>
        public bool Permanent { get; }

        /// <summary>The enforcement threw while carrying the action out (the attempt still counts against the caps).</summary>
        public bool EnforcementFailed { get; }

        public bool IsNone => Action == AntiCheatAction.None && Suggested == AntiCheatAction.None;

        public override string ToString() =>
            "AntiCheatDecision{" + AntiCheatNames.Action(Action) + (Suggested != Action ? " (suggested " + AntiCheatNames.Action(Suggested) + ")" : "") + ", " + Reason +
            ", score " + Score.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + ", evidence " + EvidenceId.ToString(System.Globalization.CultureInfo.InvariantCulture) + "}";
    }

    /// <summary>
    /// What a detector found in one event: the component to score, how many points, a fixed reason code, and a few numbers (formatted into text only when an evidence record is actually written, so
    /// a quiet event and a repeated finding allocate nothing).
    /// </summary>
    public struct Finding
    {
        public ScoreComponent Component;
        /// <summary>Score points to add (always greater than 0 for a real finding).</summary>
        public double Weight;
        /// <summary>One of <see cref="AntiCheatReasons"/>.</summary>
        public string Reason;
        /// <summary>The subject the finding is about (it can differ from the event's subject: the collector of a funnel, the giver of a transfer).</summary>
        public string Subject;
        public long ConnKey;
        /// <summary>Something that identifies WHAT it was about without allocating (an rpc id, a value kind, a peer): used to merge repeated evidence.</summary>
        public string Key;
        public double N1;
        public double N2;
        public double N3;
        public long L1;
        public long L2;
        /// <summary>Evidence text a detector already built (the mule graph lists its peers). Only built when a finding is actually raised, never on a quiet event; null = the engine formats the numbers above.</summary>
        public string Detail;

        public bool IsFinding => Weight > 0 && Subject != null;
    }

    /// <summary>The reason codes: short, fixed, internal.</summary>
    public static class AntiCheatReasons
    {
        public const string ImpossibleRequest = "impossible_request";
        public const string PossibleRequest = "possible_request";
        public const string InputSurplus = "input_surplus";
        public const string InputBurst = "input_burst";
        public const string InputRate = "input_rate";
        public const string InputQueue = "input_queue";
        public const string ViewClaimHigh = "view_claim_high";
        public const string AimSnap = "aim_snap";
        public const string AimHitRate = "aim_hit_rate";
        public const string AimReaction = "aim_reaction";
        public const string UnexplainedValue = "unexplained_value";
        public const string UnexplainedValueLarge = "unexplained_value_large";
        public const string MuleFunnel = "mule_funnel";
        public const string MuleOnlyGives = "mule_only_gives";
        public const string MuleChain = "mule_chain";
        public const string OperatorBan = "operator_ban";
        public const string OperatorClear = "operator_clear";
        public const string VersionSkew = "version_skew";
        public const string BreakerTripped = "breaker_tripped";
        public const string NodeCapTripped = "node_cap_tripped";
    }
}
