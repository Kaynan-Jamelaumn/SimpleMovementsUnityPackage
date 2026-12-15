using System;

namespace GameNet.AntiCheat
{
    /// <summary>
    /// What the engine may DO to a player, implemented by the game (or the hub). The engine calls it only in Enforce mode, never inside one of its own locks, on the thread that reported the event, and
    /// swallows any exception it throws (counted). Implementations must be fast and must not block: enqueue the work and carry it out on the right thread (a kick must run on the Unity main thread).
    /// <para>The <c>reason</c> strings are short internal codes ("ac:IR"), never words a player should read: a ban message shows only "banned, ref X" with the <c>banId</c>.</para>
    /// </summary>
    public interface IEnforcement
    {
        /// <summary>Disconnect the connection <paramref name="connKey"/> (the one the newest report for that subject came from).</summary>
        void Kick(long connKey, string reason);

        /// <summary>
        /// Refuse the account <paramref name="subject"/> for <paramref name="durationMs"/> and disconnect its connections. <see cref="AntiCheatEngine.PermanentDurationMs"/> (long.MaxValue) means "until an operator
        /// lifts it" and is only ever passed by <see cref="AntiCheatEngine.OperatorBan"/>: an implementation must cap the arithmetic (<c>now + duration</c> overflows).
        /// </summary>
        void TempBan(string subject, long durationMs, string banId, string reason);

        /// <summary>Mark <paramref name="subject"/> for human review (a list an operator reads, an alert). Changes nothing for the player.</summary>
        void Flag(string subject, string reason);
    }

    /// <summary>
    /// An <see cref="IEnforcement"/> that also needs to know WHERE a kick goes: at the hub a connection key only means something together with the node it belongs to. The aggregator calls this
    /// overload instead of <see cref="IEnforcement.Kick"/> when the enforcement implements it, and WITHOUT it a hub never kicks (a connection key from one node could name another node's connection):
    /// the kick becomes a flag.
    /// </summary>
    public interface IOriginAwareEnforcement : IEnforcement
    {
        void Kick(string origin, long connKey, string reason);
    }

    /// <summary>A durable place for evidence lines (a rotating file, a hub table). Called in Shadow and Enforce mode, outside the engine's locks; must be fast and never throw (the engine swallows what does).</summary>
    public interface IEvidenceSink
    {
        void Write(EvidenceRecord record);
    }

    /// <summary>
    /// One piece of evidence, as written to an <see cref="IEvidenceSink"/> and returned to an operator. <see cref="Json"/> is the ready-to-store JSON line: valid JSON, no raw control characters, no newline,
    /// bounded in size, numbers in the invariant culture. Fields that came from outside (subject, origin, detail) are escaped and truncated; no address and no name is ever in it.
    /// </summary>
    public sealed class EvidenceRecord
    {
        public EvidenceRecord(long id, long unixMs, string subject, DetectorId detector, AntiCheatAction action, bool applied, AntiCheatMode mode, string reason, double score, double detectorScore, string detail, int count, string origin, string banId, string json)
        {
            Id = id;
            UnixMs = unixMs;
            Subject = subject ?? "";
            Detector = detector;
            Action = action;
            Applied = applied;
            Mode = mode;
            Reason = reason ?? "";
            Score = score;
            DetectorScore = detectorScore;
            Detail = detail ?? "";
            Count = count;
            Origin = origin ?? "";
            BanId = banId ?? "";
            Json = json ?? "";
        }

        public long Id { get; }
        /// <summary>Wall-clock milliseconds since 1970 when it was recorded.</summary>
        public long UnixMs { get; }
        public string Subject { get; }
        public DetectorId Detector { get; }
        /// <summary>The action this record documents (what the policy decided; None for a plain strike that did not reach a decision).</summary>
        public AntiCheatAction Action { get; }
        /// <summary>True only when the engine was in Enforce mode and called the enforcement.</summary>
        public bool Applied { get; }
        public AntiCheatMode Mode { get; }
        public string Reason { get; }
        public double Score { get; }
        public double DetectorScore { get; }
        public string Detail { get; }
        /// <summary>How many times the same thing was merged into this record.</summary>
        public int Count { get; }
        /// <summary>The node that reported it (hub only; empty otherwise).</summary>
        public string Origin { get; }
        /// <summary>The reference shown to a banned player ("banned, ref X"); empty unless this record documents a ban that was really issued.</summary>
        public string BanId { get; }
        public string Json { get; }
    }

    /// <summary>A copy of one subject's ledger for an operator's screen (a live subject keeps changing: this never does).</summary>
    public sealed class SubjectSnapshot
    {
        public SubjectSnapshot(string subject, double totalScore, double[] scores, int flags, int kicks, int bans, long connKey, string lastOrigin)
        {
            Subject = subject;
            TotalScore = totalScore;
            Scores = scores;
            Flags = flags;
            Kicks = kicks;
            Bans = bans;
            ConnKey = connKey;
            LastOrigin = lastOrigin ?? "";
        }

        public string Subject { get; }
        public double TotalScore { get; }
        /// <summary>One score per <see cref="ScoreComponent"/> (index = the enum value), decayed to the moment of the snapshot.</summary>
        public double[] Scores { get; }
        public int Flags { get; }
        public int Kicks { get; }
        public int Bans { get; }
        public long ConnKey { get; }
        public string LastOrigin { get; }

        public double ScoreOf(ScoreComponent c) => (int)c >= 0 && (int)c < Scores.Length ? Scores[(int)c] : 0.0;
    }

    /// <summary>Counters of everything the engine kept for itself (all bounded) and everything it has done, for a status page.</summary>
    public readonly struct AntiCheatStats
    {
        public AntiCheatStats(int subjects, long evictions, long events, long findings, long flags, long kicks, long bans, long downgraded, long ignored, bool breakerOpen, long evidenceWritten, long evidenceDropped)
        {
            Subjects = subjects;
            Evictions = evictions;
            Events = events;
            Findings = findings;
            Flags = flags;
            Kicks = kicks;
            Bans = bans;
            Downgraded = downgraded;
            Ignored = ignored;
            BreakerOpen = breakerOpen;
            EvidenceWritten = evidenceWritten;
            EvidenceDropped = evidenceDropped;
        }

        public int Subjects { get; }
        public long Evictions { get; }
        public long Events { get; }
        public long Findings { get; }
        /// <summary>Decisions of each kind (Shadow: would-be decisions; Enforce: real ones).</summary>
        public long Flags { get; }
        public long Kicks { get; }
        public long Bans { get; }
        /// <summary>Actions the policy turned into a lesser one (cooldown excepted): breaker, caps, "kick before ban", connection subjects.</summary>
        public long Downgraded { get; }
        /// <summary>Events ignored as malformed (no subject, NaN, negative amount...).</summary>
        public long Ignored { get; }
        public bool BreakerOpen { get; }
        public long EvidenceWritten { get; }
        public long EvidenceDropped { get; }
    }

    /// <summary>The standard way to attach the code to one clock (tests, simulations): a settable millisecond counter.</summary>
    public sealed class AntiCheatClock
    {
        private long now;

        public AntiCheatClock(long startMs = 1_000_000)
        {
            now = startMs;
        }

        public long NowMs
        {
            get => System.Threading.Interlocked.Read(ref now);
            set => System.Threading.Interlocked.Exchange(ref now, value);
        }

        public void Advance(long ms) => System.Threading.Interlocked.Add(ref now, ms);

        /// <summary>The clock as a delegate for the constructors that take a <c>Func&lt;long&gt;</c>.</summary>
        public long Read() => System.Threading.Interlocked.Read(ref now);

        public Func<long> Source => Read;
    }
}
