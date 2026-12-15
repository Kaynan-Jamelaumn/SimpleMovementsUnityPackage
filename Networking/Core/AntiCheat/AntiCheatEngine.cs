using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using GameNet.Diagnostics;

namespace GameNet.AntiCheat
{
    /// <summary>
    /// The server-side anti-cheat engine: what a SERVER-AUTHORITATIVE game with client prediction can actually see of a malicious client. Movement, speeds, stamina and position come from the server, so classic speed
    /// and teleport detectors would only ever flag the server's own knockbacks; instead it watches what a client CAN do: send requests no unmodified client can send (<see cref="InvalidRequestDetector"/>), flood the
    /// movement input queue (<see cref="InputCadenceMonitor"/>), claim more lag compensation than its connection justifies (<see cref="ViewClaimMonitor"/>), aim inhumanly (<see cref="AimMonitor"/>, report-only),
    /// make currency or items from nothing (<see cref="SourceLedger"/>) and funnel value through mules (<see cref="MuleGraph"/>).
    /// <para><b>Modes.</b> Built with no settings it is <see cref="AntiCheatMode.Off"/> (no work, no memory). Built with settings it starts in <see cref="AntiCheatMode.Shadow"/>: it records scores, evidence, metrics and
    /// log lines and works out what it WOULD do, but never acts. <see cref="AntiCheatMode.Enforce"/> is an explicit choice made after calibration (it needs an <see cref="IEnforcement"/>; without one the engine stays in
    /// Shadow). In Shadow the counters <c>sm_anticheat_actions_total{mode="shadow"}</c> are exactly what Enforce would have done: the false-positive estimate of the thresholds.</para>
    /// <para><b>Policy.</b> Only the "impossible request" and "large unexplained value" components can ever kick or ban; every other signal can at most flag for a human (fixed in code). A temporary ban needs an earlier kick
    /// and lasts 24 hours by default; there is no permanent ban in code (<see cref="OperatorPermanentBan"/> needs an operator id). A per-detector and per-subject cooldown stops repeats, and a cap on automatic kicks and bans
    /// per hour TRIPS A CIRCUIT BREAKER: further automatic kicks and bans become flags plus an alarm until the cooldown passes or an operator resets it.</para>
    /// <para><b>The engine performs no I/O.</b> It calls <see cref="IEnforcement"/> (Enforce mode only) and <see cref="IEvidenceSink"/> (Shadow and Enforce) synchronously on the reporting thread, outside its own locks,
    /// and swallows what they throw: implement them as "enqueue and return" (a kick must run on the Unity main thread). Everything else is bounded: subjects (least recently used), evidence per subject
    /// (count and bytes), writes per second, log lines per minute, hour-long action windows.</para>
    /// <para><b>Wiring (the Unity glue, written later):</b> keep one subject string per connection (<see cref="AntiCheatSubject"/>: the account key once logged in, otherwise the connection key); report
    /// <see cref="InputSampleEvent"/> from the server tick, <see cref="InvalidRequestEvent"/> at every validation site (choosing the tier), <see cref="ViewClaimEvent"/> where the view tick is read,
    /// <see cref="AimSampleEvent"/> for manually aimed attacks, <see cref="ValueCreatedEvent"/> at EVERY creation path, <see cref="TransferEvent"/> for every move between subjects and
    /// <see cref="ValueBalanceEvent"/> at saves; call <see cref="Report(in LoginEvent)"/> after login; show a banned player only "banned, ref" plus the ban id, never a reason.</para>
    /// Every public member is thread-safe and none throws.
    /// </summary>
    public sealed class AntiCheatEngine : IAntiCheatReporter
    {
        /// <summary>The ban duration only an operator can pass to <see cref="IEnforcement.TempBan"/>: "until an operator lifts it".</summary>
        public const long PermanentDurationMs = long.MaxValue;

        private const long Never = long.MinValue;
        private const int Components = AntiCheatNames.ComponentCount;

        private struct Rule
        {
            public double Flag;
            public double Kick;
            public double Ban;
            public double Cap;
            public double PerMinute;
            public double DecayPerMs;
            public AntiCheatAction Ceiling;
        }

        private sealed class LedgerState
        {
            public readonly double[] Score = new double[Components];
            public readonly double[] Accrued = new double[Components];
            public readonly long[] WindowStart = new long[Components];
            public readonly long[] LastFlagMs = new long[Components];
            public readonly long[] LastKickMs = new long[Components];
            public readonly long[] LastBanMs = new long[Components];
            public long ScoreAtMs;
            public long LastAutoActionMs = Never;
            public long LastKickAppliedMs = Never;
            public long LastKickShadowMs = Never;
            public long ConnKey;
            public string Origin;
            public bool HasHistory;
            public int Flags;
            public int Kicks;
            public int Bans;
            public EvidenceRing Ring;

            public LedgerState()
            {
                for (int i = 0; i < Components; i++)
                {
                    WindowStart[i] = Never;
                    LastFlagMs[i] = Never;
                    LastKickMs[i] = Never;
                    LastBanMs[i] = Never;
                }
            }
        }

        // the tables that forget a subject to stay within MaxSubjects / MaxMuleNodes: the label values of sm_anticheat_state_evictions_total{table}
        private static readonly string[] EvictionTables = { "scores", "input_cadence", "view_claim", "aim", "source_ledger", "mule_graph" };

        private static readonly string[] ComponentCodes = { "ac:IR", "ac:IR", "ac:IC", "ac:VC", "ac:AM", "ac:SL", "ac:SL", "ac:MG" };

        private readonly AntiCheatSettings cfg;
        private readonly IEnforcement enforcement;
        private readonly IOriginAwareEnforcement originEnforcement;
        private readonly IEvidenceSink sink;
        private readonly SMLog log;
        private readonly Func<long> nowMs;
        private readonly Func<long> unixMs;
        private readonly bool hubMode;
        private readonly bool unconfigured;
        private int mode;
        // hub only: no ownership hook and no explicit acceptance means a node's accusations are evidence, never grounds for a kick or a ban (see AntiCheatAggregator)
        private volatile bool unverifiedOrigins;

        private readonly InvalidRequestDetector invalid;
        private readonly InputCadenceMonitor cadence;
        private readonly ViewClaimMonitor view;
        private readonly AimMonitor aim;
        private readonly SourceLedger ledger;
        private readonly MuleGraph mule;

        private readonly SubjectTable<LedgerState> subjects;
        private readonly Rule[] rules = new Rule[Components];
        private readonly ActionGovernor governor;

        // output limits (evidence lines per second, log lines per minute): one small lock, never held while calling out
        private readonly object outGate = new object();
        private RateBucket evidenceBucket;
        private RateBucket logBucket;
        private long logSuppressed;

        private readonly object rngGate = new object();
        private readonly RandomNumberGenerator rng;
        private readonly byte[] rngBuf = new byte[4];
        private readonly HMACSHA256 addrHmac;
        private readonly object addrGate = new object();
        private long banCounter;
        private long evidenceCounter;

        // statistics
        private long statEvents;
        private long statFindings;
        private long statFlags;
        private long statKicks;
        private long statBans;
        private long statDowngraded;
        private long statEvidenceWritten;
        private long statEvidenceDropped;
        private long statInternalErrors;

        // metrics (all created once, here: no string is built on a hot path, and the label values come from fixed enums)
        private readonly ICounter[] mEvents = new ICounter[AntiCheatNames.DetectorCount];
        private readonly ICounter[] mFindings = new ICounter[AntiCheatNames.DetectorCount];
        private readonly ICounter[,,] mActions = new ICounter[AntiCheatNames.DetectorCount, 4, 3];
        private readonly ICounter[] mDowngraded = new ICounter[DowngradeNames.Count];
        private readonly ICounter[] mEnforceErrors = new ICounter[4];
        private readonly ICounter mVersionSkew;
        private readonly ICounter mBreakerTrips;
        private readonly ICounter mNodeTrips;
        private readonly ICounter mEvidenceWritten;
        private readonly ICounter mEvidenceDropped;
        private readonly ICounter mInternalErrors;
        private readonly ICounter[] mEvictions = new ICounter[EvictionTables.Length];
        private readonly int[] evictionLogged = new int[EvictionTables.Length];
        private readonly IGauge gMode;
        private readonly IGauge gSubjects;
        private readonly IGauge gBreaker;
        private readonly IGauge gNodesTripped;

        [ThreadStatic]
        private static Finding[] findingScratch;

        /// <summary>An engine that is OFF: it does nothing, remembers nothing and costs one volatile read per report.</summary>
        public AntiCheatEngine() : this(null)
        {
        }

        /// <summary>
        /// An engine configured by <paramref name="settings"/> (copied and normalized; null = OFF). The mode starts as <see cref="AntiCheatSettings.Mode"/>, which is SHADOW unless somebody chose otherwise.
        /// </summary>
        /// <param name="enforcement">What a kick, a ban or a flag does. Without it Enforce mode behaves as Shadow.</param>
        /// <param name="evidence">Where evidence lines go (Shadow and Enforce).</param>
        /// <param name="nowMs">Monotonic milliseconds (tests inject a virtual clock; default is a Stopwatch).</param>
        /// <param name="unixMs">Wall-clock milliseconds since 1970, only used to stamp evidence and ban references.</param>
        public AntiCheatEngine(AntiCheatSettings settings, IEnforcement enforcement = null, IEvidenceSink evidence = null, IMetrics metrics = null, ILogSink logSink = null, Func<long> nowMs = null, Func<long> unixMs = null)
            : this(settings, enforcement, evidence, metrics, logSink, nowMs, unixMs, false)
        {
        }

        internal AntiCheatEngine(AntiCheatSettings settings, IEnforcement enforcement, IEvidenceSink evidence, IMetrics metrics, ILogSink logSink, Func<long> nowMs, Func<long> unixMs, bool hubMode)
        {
            bool off = settings == null;
            unconfigured = off;
            cfg = (settings ?? new AntiCheatSettings { Mode = AntiCheatMode.Off, MaxSubjects = 64, MaxMuleNodes = 64, Shards = 1 }).Normalized();
            this.enforcement = enforcement;
            originEnforcement = enforcement as IOriginAwareEnforcement;
            sink = evidence;
            this.nowMs = nowMs ?? DefaultClock.Source;
            this.unixMs = unixMs ?? DefaultClock.UnixSource;
            this.hubMode = hubMode;
            mode = (int)(off ? AntiCheatMode.Off : cfg.Mode);
            IMetrics m = metrics ?? NullMetrics.Instance;
            log = new SMLog(logSink, "anticheat");

            invalid = new InvalidRequestDetector(cfg);
            cadence = new InputCadenceMonitor(cfg);
            view = new ViewClaimMonitor(cfg);
            aim = new AimMonitor(cfg);
            ledger = new SourceLedger(cfg);
            mule = new MuleGraph(cfg);
            governor = new ActionGovernor(cfg);
            // Three ranks of memory: a subject that was flagged, kicked or banned is the last to be forgotten, then one that merely has a score, then a quiet one (a login). Inventing subject keys,
            // even ones that each earn a score, can therefore never wash a decided subject out of the ledger.
            subjects = new SubjectTable<LedgerState>(cfg.MaxSubjects, cfg.Shards, () => new LedgerState(), s => (s.Flags | s.Kicks | s.Bans) != 0 ? 2 : s.HasHistory ? 1 : 0);
            BuildRules();
            subjects.OnEvict = () => NoteEviction(0);
            cadence.EvictionHook = () => NoteEviction(1);
            view.EvictionHook = () => NoteEviction(2);
            aim.EvictionHook = () => NoteEviction(3);
            ledger.EvictionHook = () => NoteEviction(4);
            mule.EvictionHook = () => NoteEviction(5);

            evidenceBucket.Configure(cfg.EvidenceLinesPerSecond, Math.Max(2.0, cfg.EvidenceLinesPerSecond * 2));
            logBucket.Configure(cfg.LogLinesPerMinute / 60.0, Math.Max(5.0, cfg.LogLinesPerMinute / 6.0));

            if (!off)
            {
                try
                {
                    rng = RandomNumberGenerator.Create();
                }
                catch (Exception)
                {
                    rng = null; // ban references fall back to a counter
                }
                byte[] key;
                if (cfg.AddressSalt.Length > 0)
                {
                    key = Encoding.UTF8.GetBytes(cfg.AddressSalt);
                }
                else
                {
                    key = new byte[32];
                    if (rng != null)
                        rng.GetBytes(key);
                    else
                        for (int i = 0; i < key.Length; i++)
                            key[i] = (byte)(i * 31 + 7);
                }
                addrHmac = new HMACSHA256(key);
            }

            // metric registration: fixed label sets only (detector, action, mode, reason): never a subject, an account, an address or a node
            for (int d = 0; d < AntiCheatNames.DetectorCount; d++)
            {
                string dn = AntiCheatNames.Detector((DetectorId)d);
                if (d != (int)DetectorId.Operator)
                {
                    mEvents[d] = m.Counter("sm_anticheat_events_total{detector=\"" + dn + "\"}", "Events handed to a detector");
                    mFindings[d] = m.Counter("sm_anticheat_findings_total{detector=\"" + dn + "\"}", "Findings a detector raised");
                }
                for (int a = 1; a <= 3; a++)
                    for (int md = 1; md <= 2; md++)
                        mActions[d, a, md] = m.Counter("sm_anticheat_actions_total{detector=\"" + dn + "\",action=\"" + AntiCheatNames.Action((AntiCheatAction)a) + "\",mode=\"" + AntiCheatNames.Mode((AntiCheatMode)md) + "\"}",
                            "Automatic decisions (mode shadow: what Enforce WOULD have done; mode enforce: what was done)");
            }
            for (int r = 1; r < DowngradeNames.Count; r++)
                mDowngraded[r] = m.Counter("sm_anticheat_downgraded_total{reason=\"" + DowngradeNames.Of((DowngradeReason)r) + "\"}", "Actions the policy turned into a lesser one");
            for (int a = 1; a <= 3; a++)
                mEnforceErrors[a] = m.Counter("sm_anticheat_enforcement_errors_total{action=\"" + AntiCheatNames.Action((AntiCheatAction)a) + "\"}", "Enforcement calls that threw");
            for (int t = 0; t < EvictionTables.Length; t++)
                mEvictions[t] = m.Counter("sm_anticheat_state_evictions_total{table=\"" + EvictionTables[t] + "\"}", "Subjects a state table forgot to stay within its size: its detector loses that player's history (size MaxSubjects for the population)");
            mVersionSkew = m.Counter("sm_anticheat_version_skew_total", "Invalid requests not counted because the client was of another protocol or content version");
            mBreakerTrips = m.Counter("sm_anticheat_breaker_trips_total", "Times the circuit breaker tripped (automatic kicks and bans became flags): an alarm");
            mNodeTrips = m.Counter("sm_anticheat_node_trips_total", "Times a node exceeded its cap of automatic kicks or bans (hub): an alarm");
            mEvidenceWritten = m.Counter("sm_anticheat_evidence_written_total", "Evidence lines handed to the sink");
            mEvidenceDropped = m.Counter("sm_anticheat_evidence_dropped_total", "Evidence lines dropped by the write-rate limit");
            mInternalErrors = m.Counter("sm_anticheat_internal_errors_total", "Reports that failed inside the engine (a bug: they are swallowed so the game keeps running)");
            gMode = m.Gauge("sm_anticheat_mode", "0 off, 1 shadow, 2 enforce (the mode in effect: Enforce without an enforcement attached acts as, and shows, 1)");
            gSubjects = m.Gauge("sm_anticheat_subjects", "Subjects the ledger currently remembers");
            gBreaker = m.Gauge("sm_anticheat_breaker_open", "1 while the circuit breaker is open");
            gNodesTripped = m.Gauge("sm_anticheat_nodes_tripped", "Nodes currently downgraded to flags after exceeding their kick or ban cap (hub)");
            gMode.Set((int)EffectiveMode);
        }

        private static class DefaultClock
        {
            private static readonly long origin = System.Diagnostics.Stopwatch.GetTimestamp();
            public static readonly Func<long> Source = () =>
            {
                long ticks = System.Diagnostics.Stopwatch.GetTimestamp() - origin;
                long f = System.Diagnostics.Stopwatch.Frequency;
                return 3_600_000 + ticks / f * 1000 + ticks % f * 1000 / f;
            };

            public static readonly Func<long> UnixSource = () => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        }

        private void NoteEviction(int table)
        {
            mEvictions[table].Inc();
            // once per table: the first time a detector forgets a subject the operator must hear it (the rate is in the counter, the list of subjects is not worth a line each)
            if (Interlocked.Exchange(ref evictionLogged[table], 1) == 0)
                LogAlways(LogLevel.Warn, "an anti-cheat state table is full and forgets players: its detector loses their history; raise MaxSubjects (or set ExpectedConcurrentPlayers)", "table", EvictionTables[table],
                    "max_subjects", cfg.MaxSubjects.ToString(CultureInfo.InvariantCulture));
        }

        private void BuildRules()
        {
            AntiCheatAction cap = cfg.MaxAutomaticAction;
            for (int i = 0; i < Components; i++)
            {
                var c = (ScoreComponent)i;
                AntiCheatAction ceiling = AntiCheatNames.CeilingOf(c);
                if (ceiling > cap)
                    ceiling = cap;
                double half;
                double flag, kick = double.MaxValue, ban = double.MaxValue, perMinute = double.MaxValue;
                switch (c)
                {
                    case ScoreComponent.InvalidImpossible:
                        half = cfg.InvalidHalfLifeSeconds;
                        flag = cfg.InvalidFlagScore;
                        kick = cfg.InvalidKickScore;
                        ban = cfg.InvalidBanScore;
                        perMinute = cfg.InvalidMaxPointsPerMinute;
                        break;
                    case ScoreComponent.InvalidPossible:
                        half = cfg.InvalidHalfLifeSeconds;
                        flag = double.MaxValue;
                        break;
                    case ScoreComponent.InputCadence:
                        half = cfg.CadenceHalfLifeSeconds;
                        flag = cfg.CadenceFlagScore;
                        perMinute = cfg.CadenceMaxPointsPerMinute;
                        break;
                    case ScoreComponent.ViewClaim:
                        half = cfg.ViewHalfLifeSeconds;
                        flag = cfg.ViewFlagScore;
                        perMinute = cfg.ViewMaxPointsPerMinute;
                        break;
                    case ScoreComponent.Aim:
                        half = cfg.AimHalfLifeSeconds;
                        flag = cfg.AimFlagScore;
                        perMinute = cfg.AimMaxPointsPerMinute;
                        break;
                    case ScoreComponent.SourceMinor:
                        half = cfg.LedgerHalfLifeSeconds;
                        flag = cfg.LedgerFlagScore;
                        break;
                    case ScoreComponent.SourceMajor:
                        half = cfg.LedgerHalfLifeSeconds;
                        flag = cfg.LedgerFlagScore;
                        kick = cfg.LedgerKickScore;
                        ban = cfg.LedgerBanScore;
                        break;
                    default:
                        half = cfg.MuleHalfLifeSeconds;
                        flag = cfg.MuleFlagScore;
                        perMinute = cfg.MuleMaxPointsPerMinute;
                        break;
                }
                double top = Math.Max(flag == double.MaxValue ? 0 : flag, Math.Max(kick == double.MaxValue ? 0 : kick, ban == double.MaxValue ? 0 : ban));
                rules[i] = new Rule
                {
                    Flag = flag,
                    Kick = kick,
                    Ban = ban,
                    Cap = c == ScoreComponent.InvalidPossible ? cfg.PossibleScoreCap : Math.Max(top * 4.0, 1.0),
                    PerMinute = perMinute,
                    DecayPerMs = Math.Log(2.0) / (half * 1000.0),
                    Ceiling = ceiling,
                };
            }
        }

        // =============================================================================================== state and status

        /// <summary>The configured mode (a settable, thread-safe switch for an operator: Off, Shadow, Enforce). An engine built with NO settings is off for good: asking it to switch on is refused (and logged).</summary>
        public AntiCheatMode Mode
        {
            get => (AntiCheatMode)Volatile.Read(ref mode);
            set
            {
                if (value != AntiCheatMode.Off && value != AntiCheatMode.Shadow && value != AntiCheatMode.Enforce)
                    return;
                if (unconfigured && value != AntiCheatMode.Off)
                {
                    // built with no settings: there is no configuration to run on (its tables are the smallest possible, it keeps no address key): it is OFF for good. Build it with settings to have one that can be switched.
                    LogAlways(LogLevel.Warn, "anti-cheat was built without settings and stays off", "requested", AntiCheatNames.Mode(value));
                    return;
                }
                int old = Interlocked.Exchange(ref mode, (int)value);
                if (old != (int)value)
                {
                    if (value == AntiCheatMode.Enforce)
                    {
                        // a fresh budget: the breaker and the hour of kicks that a SHADOW engine simulated (would-be actions count against the caps, which is how Shadow estimates false positives) must not stop the first real cheater
                        governor.ResetAll();
                        gBreaker.Set(0);
                        gNodesTripped.Set(0);
                    }
                    gMode.Set((int)EffectiveMode); // the mode IN EFFECT: a dashboard must not show Enforce for an engine that has nothing to enforce with
                    Log(LogLevel.Security, "anti-cheat mode changed", "from", AntiCheatNames.Mode((AntiCheatMode)old), "to", AntiCheatNames.Mode(value));
                }
            }
        }

        /// <summary>What really happens: Enforce needs an enforcement, so without one an "Enforce" engine runs as Shadow.</summary>
        public AntiCheatMode EffectiveMode
        {
            get
            {
                var m = (AntiCheatMode)Volatile.Read(ref mode);
                return m == AntiCheatMode.Enforce && enforcement == null ? AntiCheatMode.Shadow : m;
            }
        }

        /// <summary>The normalized copy of the settings the engine runs on.</summary>
        public AntiCheatSettings Settings => cfg;

        public InvalidRequestDetector InvalidRequests => invalid;
        public InputCadenceMonitor InputCadence => cadence;
        public ViewClaimMonitor ViewClaims => view;
        public AimMonitor Aim => aim;
        public SourceLedger Ledger => ledger;
        public MuleGraph Mules => mule;

        /// <summary>The number of subjects the ledger remembers (never more than <see cref="AntiCheatSettings.MaxSubjects"/>).</summary>
        public int TrackedSubjects => subjects.Count;

        public bool BreakerOpen
        {
            get
            {
                bool open = governor.BreakerOpen(nowMs());
                gBreaker.Set(open ? 1 : 0); // the gauge an alert is wired to follows the truth, also when the breaker closed by itself
                return open;
            }
        }

        public AntiCheatStats Stats
        {
            get
            {
                long ignoredTotal = invalid.Ignored + cadence.Ignored + view.Ignored + aim.Ignored + ledger.Ignored + mule.Ignored;
                return new AntiCheatStats(
                    subjects.Count, subjects.Evictions, Interlocked.Read(ref statEvents), Interlocked.Read(ref statFindings), Interlocked.Read(ref statFlags), Interlocked.Read(ref statKicks),
                    Interlocked.Read(ref statBans), Interlocked.Read(ref statDowngraded), ignoredTotal, governor.BreakerOpen(nowMs()), Interlocked.Read(ref statEvidenceWritten), Interlocked.Read(ref statEvidenceDropped));
            }
        }

        /// <summary>Reports that failed INSIDE the engine (a bug). They are swallowed so the game keeps running; tests assert this stays 0.</summary>
        public long InternalErrors => Interlocked.Read(ref statInternalErrors);

        /// <summary>Automatic bans issued in the last hour (against the cap).</summary>
        public int AutoBansLastHour => governor.BansLastHour(nowMs());

        public int AutoKicksLastHour => governor.KicksLastHour(nowMs());

        public long BreakerTrips => governor.BreakerTrips;

        /// <summary>Lines for an operator's doctor printout: mode, counters, breaker and every tunable number with whether it is a PLACEHOLDER.</summary>
        public List<string> Doctor()
        {
            var lines = new List<string>();
            AntiCheatStats s = Stats;
            lines.Add("anti-cheat mode: " + AntiCheatNames.Mode(Mode) + (Mode != EffectiveMode ? " (acts as " + AntiCheatNames.Mode(EffectiveMode) + ": no enforcement attached)" : "") +
                      (unconfigured ? " (built without settings: off for good)" : "") + (hubMode ? ", role: hub aggregator (merges the reports of every node)" : ", role: one process"));
            lines.Add("subjects " + s.Subjects.ToString(CultureInfo.InvariantCulture) + ", events " + s.Events.ToString(CultureInfo.InvariantCulture) + ", findings " + s.Findings.ToString(CultureInfo.InvariantCulture) +
                      ", flags " + s.Flags.ToString(CultureInfo.InvariantCulture) + ", kicks " + s.Kicks.ToString(CultureInfo.InvariantCulture) + ", bans " + s.Bans.ToString(CultureInfo.InvariantCulture) +
                      " (" + (EffectiveMode == AntiCheatMode.Enforce ? "real" : "WOULD-BE, shadow") + "), downgraded " + s.Downgraded.ToString(CultureInfo.InvariantCulture) + ", ignored " + s.Ignored.ToString(CultureInfo.InvariantCulture));
            lines.Add("circuit breaker: " + (s.BreakerOpen ? "OPEN (automatic kicks and bans are flags)" : "closed") + ", automatic bans last hour " + AutoBansLastHour.ToString(CultureInfo.InvariantCulture) + "/" + cfg.MaxAutoBansPerHour.ToString(CultureInfo.InvariantCulture));
            long evictedTotal = subjects.Evictions + cadence.Evictions + view.Evictions + aim.Evictions + ledger.Evictions + mule.Evictions;
            lines.Add("state tables: " + subjects.Count.ToString(CultureInfo.InvariantCulture) + " subjects of " + cfg.MaxSubjects.ToString(CultureInfo.InvariantCulture) + " allowed; evictions scores " + subjects.Evictions.ToString(CultureInfo.InvariantCulture) +
                      ", input_cadence " + cadence.Evictions.ToString(CultureInfo.InvariantCulture) + ", view_claim " + view.Evictions.ToString(CultureInfo.InvariantCulture) + ", aim " + aim.Evictions.ToString(CultureInfo.InvariantCulture) +
                      ", source_ledger " + ledger.Evictions.ToString(CultureInfo.InvariantCulture) + ", mule_graph " + mule.Evictions.ToString(CultureInfo.InvariantCulture) +
                      (evictedTotal > 0 ? "  WARNING: a table that evicts forgets players before their next sample and its detector goes blind: raise MaxSubjects / MaxMuleNodes or set ExpectedConcurrentPlayers" : ""));
            if (unverifiedOrigins)
                lines.Add("hub: NO ownership hook and no explicit acceptance of unverified nodes: node accusations are recorded as evidence but never kick or ban (pass hostsSubject, or acceptUnverifiedSubjects: true for a single trusted node)");
            lines.Add("ledger: untagged creations " + ledger.UntaggedCreations.ToString(CultureInfo.InvariantCulture) + " (each one is a creation path that does not report its source)");
            lines.Add("version skew ignored: " + invalid.VersionSkewIgnored.ToString(CultureInfo.InvariantCulture));
            lines.Add("NOTHING BELOW HAS BEEN MEASURED ON REAL PLAYERS: every [PLACEHOLDER] is a guess; read the shadow counters before enforcing.");
            lines.AddRange(cfg.Describe());
            return lines;
        }

        // =============================================================================================== reporting

        public AntiCheatDecision Report(in InvalidRequestEvent e) => Report((string)null, e);
        public AntiCheatDecision Report(in InputSampleEvent e) => Report((string)null, e);
        public AntiCheatDecision Report(in ViewClaimEvent e) => Report((string)null, e);
        public AntiCheatDecision Report(in AimSampleEvent e) => Report((string)null, e);
        public AntiCheatDecision Report(in ValueCreatedEvent e) => Report((string)null, e);
        public AntiCheatDecision Report(in ValueBalanceEvent e) => Report((string)null, e);
        public AntiCheatDecision Report(in TransferEvent e) => Report((string)null, e);
        public AntiCheatDecision Report(in LoginEvent e) => Report((string)null, e);

        internal AntiCheatDecision Report(string origin, in InvalidRequestEvent e)
        {
            if (Volatile.Read(ref mode) == (int)AntiCheatMode.Off)
                return AntiCheatDecision.None;
            try
            {
                Count(DetectorId.InvalidRequest);
                if (!invalid.Observe(e, out Finding f))
                    return AntiCheatDecision.None;
                if (ReferenceEquals(f.Reason, AntiCheatReasons.VersionSkew))
                    mVersionSkew.Inc();
                return Apply(in f, origin);
            }
            catch (Exception ex)
            {
                return Failed(ex);
            }
        }

        internal AntiCheatDecision Report(string origin, in InputSampleEvent e)
        {
            if (Volatile.Read(ref mode) == (int)AntiCheatMode.Off)
                return AntiCheatDecision.None;
            try
            {
                Count(DetectorId.InputCadence);
                if (!cadence.Observe(e, nowMs(), out Finding f))
                    return AntiCheatDecision.None;
                return Apply(in f, origin);
            }
            catch (Exception ex)
            {
                return Failed(ex);
            }
        }

        internal AntiCheatDecision Report(string origin, in ViewClaimEvent e)
        {
            if (Volatile.Read(ref mode) == (int)AntiCheatMode.Off)
                return AntiCheatDecision.None;
            try
            {
                Count(DetectorId.ViewClaim);
                if (!view.Observe(e, nowMs(), out Finding f))
                    return AntiCheatDecision.None;
                return Apply(in f, origin);
            }
            catch (Exception ex)
            {
                return Failed(ex);
            }
        }

        internal AntiCheatDecision Report(string origin, in AimSampleEvent e)
        {
            if (Volatile.Read(ref mode) == (int)AntiCheatMode.Off)
                return AntiCheatDecision.None;
            try
            {
                Count(DetectorId.Aim);
                if (!aim.Observe(e, nowMs(), out Finding f))
                    return AntiCheatDecision.None;
                return Apply(in f, origin);
            }
            catch (Exception ex)
            {
                return Failed(ex);
            }
        }

        internal AntiCheatDecision Report(string origin, in ValueCreatedEvent e)
        {
            if (Volatile.Read(ref mode) == (int)AntiCheatMode.Off)
                return AntiCheatDecision.None;
            try
            {
                Count(DetectorId.SourceLedger);
                ledger.OnCreated(e, nowMs());
                return AntiCheatDecision.None;
            }
            catch (Exception ex)
            {
                return Failed(ex);
            }
        }

        internal AntiCheatDecision Report(string origin, in ValueBalanceEvent e)
        {
            if (Volatile.Read(ref mode) == (int)AntiCheatMode.Off)
                return AntiCheatDecision.None;
            try
            {
                Count(DetectorId.SourceLedger);
                if (!ledger.OnBalance(e, nowMs(), out Finding f, origin))
                    return AntiCheatDecision.None;
                return Apply(in f, origin);
            }
            catch (Exception ex)
            {
                return Failed(ex);
            }
        }

        internal AntiCheatDecision Report(string origin, in TransferEvent e)
        {
            if (Volatile.Read(ref mode) == (int)AntiCheatMode.Off)
                return AntiCheatDecision.None;
            try
            {
                Count(DetectorId.MuleGraph);
                long now = nowMs();
                ledger.OnTransfer(e, now);
                // the scratch array is RENTED for the duration of the call: an enforcement or a sink that reports again from inside its callback (on this same thread) finds none and makes its own,
                // so it can never overwrite findings this call has not applied yet
                Finding[] results = findingScratch;
                findingScratch = null;
                if (results == null)
                    results = new Finding[4];
                try
                {
                    int n = mule.OnTransfer(e, now, results);
                    AntiCheatDecision best = AntiCheatDecision.None;
                    for (int i = 0; i < n; i++)
                    {
                        Finding f = results[i];
                        results[i] = default(Finding);
                        AntiCheatDecision d = Apply(in f, origin);
                        if (d.Suggested > best.Suggested || best.IsNone)
                            best = d;
                    }
                    return best;
                }
                finally
                {
                    Array.Clear(results, 0, results.Length);
                    findingScratch = results;
                }
            }
            catch (Exception ex)
            {
                return Failed(ex);
            }
        }

        internal AntiCheatDecision Report(string origin, in LoginEvent e)
        {
            if (Volatile.Read(ref mode) == (int)AntiCheatMode.Off)
                return AntiCheatDecision.None;
            try
            {
                Count(DetectorId.MuleGraph);
                long now = nowMs();
                mule.OnLogin(e.Subject, HashAddress(e.AddressKey), e.AccountAgeSeconds, now);
                RegisterConnection(e.Subject, e.ConnKey, origin, now);
                return AntiCheatDecision.None;
            }
            catch (Exception ex)
            {
                return Failed(ex);
            }
        }

        private void Count(DetectorId d)
        {
            Interlocked.Increment(ref statEvents);
            mEvents[(int)d].Inc();
        }

        private AntiCheatDecision Failed(Exception ex)
        {
            Interlocked.Increment(ref statInternalErrors);
            mInternalErrors.Inc();
            Log(LogLevel.Error, "anti-cheat report failed", "error", ex.GetType().Name);
            return AntiCheatDecision.None;
        }

        // remembers which connection a subject is on: a kick needs it, and the ledger-driven detectors (balances, transfers) carry none of their own
        private void RegisterConnection(string subject, long connKey, string origin, long now)
        {
            subject = AntiCheatSubject.Normalize(subject);
            if (subject == null || connKey == 0)
                return;
            bool created;
            SubjectTable<LedgerState>.Shard shard = subjects.ShardFor(subject);
            lock (shard.Gate)
            {
                LedgerState st = shard.GetOrCreate(subject, out created);
                if (created)
                    st.ScoreAtMs = now;
                NoteConnection(st, connKey, origin);
            }
            if (created)
                gSubjects.Set(subjects.Count);
        }

        // A connection key is only meaningful together with the node it came from (keys are node-monotonic: node A's connection 7 and node B's connection 7 are two different players). So when a report arrives
        // from ANOTHER node and brings no key of its own (a balance or a transfer carries none), the key remembered from the previous node is forgotten instead of being sent to the wrong node:
        // the kick the rules wanted becomes a flag (DowngradeReason.NoConnection), never a kick of somebody else's connection. The caller holds the subject's shard lock.
        private static void NoteConnection(LedgerState st, long connKey, string origin)
        {
            if (origin != null && !string.Equals(st.Origin, origin, StringComparison.Ordinal))
                st.ConnKey = 0;
            if (connKey != 0)
                st.ConnKey = connKey;
            if (origin != null)
                st.Origin = origin;
        }

        // a keyed hash of an address bucket: never the address itself
        private long HashAddress(string addressKey)
        {
            if (string.IsNullOrEmpty(addressKey) || addrHmac == null)
                return 0;
            byte[] input = Encoding.UTF8.GetBytes(addressKey.Length > 128 ? addressKey.Substring(0, 128) : addressKey);
            byte[] h;
            lock (addrGate)
                h = addrHmac.ComputeHash(input);
            long v = BitConverter.ToInt64(h, 0);
            return v == 0 ? 1 : v;
        }

        // =============================================================================================== the policy

        private static bool Within(long now, long last, long windowMs) => last != Never && (now < last || now - last < windowMs);

        private void Decay(LedgerState st, long now)
        {
            long dt = now - st.ScoreAtMs;
            if (dt < 0)
            {
                st.ScoreAtMs = now; // the clock went back: no decay, re-anchor
                return;
            }
            if (dt == 0)
                return;
            for (int i = 0; i < Components; i++)
            {
                double v = st.Score[i];
                if (v <= 0)
                    continue;
                v *= Math.Exp(-rules[i].DecayPerMs * dt);
                st.Score[i] = v < 1e-6 ? 0.0 : v;
            }
            st.ScoreAtMs = now;
        }

        private static double Total(LedgerState st)
        {
            double t = 0;
            for (int i = 0; i < Components; i++)
                t += st.Score[i];
            return t;
        }

        private AntiCheatDecision Apply(in Finding f, string origin)
        {
            if (!f.IsFinding)
                return AntiCheatDecision.None;
            string subject = AntiCheatSubject.Normalize(f.Subject);
            if (subject == null)
                return AntiCheatDecision.None;
            long now = nowMs();
            AntiCheatMode effective = EffectiveMode;
            if (effective == AntiCheatMode.Off)
                return AntiCheatDecision.None;
            bool enforcing = effective == AntiCheatMode.Enforce;

            int c = (int)f.Component;
            Rule rule = rules[c];
            DetectorId det = AntiCheatNames.DetectorOf(f.Component);
            AntiCheatAction suggested = AntiCheatAction.None;
            DowngradeReason note = DowngradeReason.None;
            bool breakerTripped = false, nodeTripped = false, created, governorBlocked = false;
            double compScore, total;
            long evidenceId;
            long connKey;
            string banId = null;
            string line = null;
            EvidenceRecord record = null;
            int entryCount;

            Interlocked.Increment(ref statFindings);
            mFindings[(int)det].Inc();

            SubjectTable<LedgerState>.Shard shard = subjects.ShardFor(subject);
            lock (shard.Gate)
            {
                LedgerState st = shard.GetOrCreate(subject, out created);
                if (created)
                    st.ScoreAtMs = now;
                if (st.Ring == null)
                    st.Ring = new EvidenceRing(cfg.EvidenceRecordsPerSubject, cfg.EvidenceBytesPerSubject);
                Decay(st, now);

                // ---- accrual: a per-minute limit on the points one subject can gain, so a flood is not a jump to a ban
                double w = f.Weight;
                if (rule.PerMinute < double.MaxValue)
                {
                    if (st.WindowStart[c] == Never || now < st.WindowStart[c] || now - st.WindowStart[c] >= 60_000)
                    {
                        st.WindowStart[c] = now;
                        st.Accrued[c] = 0;
                    }
                    double room = rule.PerMinute - st.Accrued[c];
                    if (room < 0)
                        room = 0;
                    if (w > room)
                        w = room;
                    st.Accrued[c] += w;
                }
                double after = st.Score[c] + w;
                if (after > rule.Cap)
                    after = rule.Cap;
                st.Score[c] = after;
                if (after > 0)
                    st.HasHistory = true;
                compScore = after;
                total = Total(st);
                NoteConnection(st, f.ConnKey, origin);
                connKey = st.ConnKey;

                // ---- what the thresholds ask for
                AntiCheatAction desired = AntiCheatAction.None;
                if (rule.Ceiling >= AntiCheatAction.TempBan && compScore >= rule.Ban)
                    desired = AntiCheatAction.TempBan;
                else if (rule.Ceiling >= AntiCheatAction.Kick && compScore >= rule.Kick)
                    desired = AntiCheatAction.Kick;
                else if (rule.Ceiling >= AntiCheatAction.Flag && compScore >= rule.Flag)
                    desired = AntiCheatAction.Flag;

                AntiCheatAction a = desired;
                if (a == AntiCheatAction.TempBan && AntiCheatSubject.IsConnection(subject))
                {
                    a = AntiCheatAction.Kick; // there is no account to refuse
                    note = DowngradeReason.Connection;
                }
                if (a == AntiCheatAction.TempBan && cfg.RequireKickBeforeBan)
                {
                    long lastKick = enforcing ? st.LastKickAppliedMs : st.LastKickShadowMs;
                    if (lastKick == Never || (now >= lastKick && now - lastKick > cfg.EscalationWindowMs))
                    {
                        a = AntiCheatAction.Kick; // kick first: a transient bug gets a kick, only abuse that continues after it gets a ban
                        note = DowngradeReason.NeedsKick;
                    }
                }
                if (a == AntiCheatAction.TempBan && (cfg.MaxAutoBansPerHour <= 0 || (origin != null && cfg.NodeMaxAutoBansPerHour <= 0)))
                {
                    a = AntiCheatAction.Kick; // automatic bans are switched off by their cap being zero
                    note = DowngradeReason.Disabled;
                }
                if (a == AntiCheatAction.Kick && (connKey == 0 || (origin != null && originEnforcement == null)))
                {
                    // Nothing to disconnect, or (at the hub) a connection key that only means something together with its node: without an origin-aware enforcement a kick could hit another node's connection.
                    // This comes AFTER every downgrade to a kick (no account to ban, a ban needs a kick first, bans switched off): a kick that came from one of them needs a connection as well.
                    a = AntiCheatAction.Flag;
                    note = DowngradeReason.NoConnection;
                }
                if (a >= AntiCheatAction.Kick && origin != null && unverifiedOrigins)
                {
                    a = AntiCheatAction.Flag; // a node whose subjects the hub cannot verify can accuse, never act
                    note = DowngradeReason.UnverifiedOrigin;
                }
                a = Cooldown(st, c, a, now);
                if (a >= AntiCheatAction.Kick)
                {
                    // the cooldowns were applied first: the governor counts an approved action at once
                    bool strong = rule.Kick < double.MaxValue && compScore >= rule.Kick * cfg.StrongKickFactor;
                    AntiCheatAction g = governor.Authorize(a, origin, now, AntiCheatSubject.IsConnection(subject), strong, out DowngradeReason gr, out breakerTripped, out nodeTripped);
                    if (g != a)
                    {
                        a = g;
                        note = gr;
                        governorBlocked = true; // an action that reached the governor and was refused is always worth counting
                        a = Cooldown(st, c, a, now); // a flag is still limited by its own cooldown
                    }
                    gBreaker.Set(governor.BreakerOpen(now) ? 1 : 0); // follows the truth in both directions (the breaker closes by itself when its cooldown passes)
                }
                suggested = a;

                // ---- book the decision
                if (a >= AntiCheatAction.Flag)
                {
                    st.LastFlagMs[c] = now;
                    if (a == AntiCheatAction.Flag)
                    {
                        st.Flags++;
                    }
                    else if (a == AntiCheatAction.Kick)
                    {
                        st.LastKickMs[c] = now;
                        st.LastAutoActionMs = now;
                        if (enforcing)
                            st.LastKickAppliedMs = now;
                        else
                            st.LastKickShadowMs = now;
                        st.Kicks++;
                    }
                    else
                    {
                        st.LastBanMs[c] = now;
                        st.LastAutoActionMs = now;
                        st.Bans++;
                        if (enforcing)
                            banId = NewBanId();
                    }
                }

                // ---- evidence: merge a repeat into the newest entry, otherwise add one
                long unix = unixMs();
                EvidenceEntry entry = st.Ring.FindMergeable(f.Component, f.Reason, f.Key, now, cfg.EvidenceCoalesceMs);
                if (entry == null)
                {
                    string detail = f.Detail ?? FormatDetail(in f);
                    if (detail.Length > cfg.EvidenceDetailMaxChars)
                        detail = detail.Substring(0, cfg.EvidenceDetailMaxChars);
                    entry = new EvidenceEntry
                    {
                        Id = Interlocked.Increment(ref evidenceCounter),
                        FirstMs = now,
                        LastMs = now,
                        FirstUnixMs = unix,
                        LastUnixMs = unix,
                        Component = f.Component,
                        Reason = f.Reason,
                        Key = f.Key,
                        Detail = detail,
                        Origin = origin,
                        Count = 1,
                        Weight = w,
                        Score = compScore,
                    };
                    st.Ring.Add(entry);
                }
                else
                {
                    entry.Count++;
                    entry.LastMs = now;
                    entry.LastUnixMs = unix;
                    entry.Weight += w;
                    entry.Score = compScore;
                }
                if (suggested > entry.Action)
                {
                    entry.Action = suggested;
                    entry.Applied = enforcing;
                }
                evidenceId = entry.Id;
                entryCount = entry.Count;

                if (suggested != AntiCheatAction.None && sink != null)
                {
                    var recent = new List<EvidenceEntry>(8);
                    int take = Math.Min(8, st.Ring.Count);
                    for (int i = take - 1; i >= 0; i--)
                        recent.Add(st.Ring.Newest(i));
                    line = EvidenceLine.Build(cfg.EvidenceLineMaxChars, entry.Id, unix, effective, subject, det, f.Component, suggested, enforcing, f.Reason, total, compScore, origin, banId, connKey,
                        entry.Detail, entryCount, cfg.EvidenceDetailMaxChars, recent);
                    record = new EvidenceRecord(entry.Id, unix, subject, det, suggested, enforcing, effective, f.Reason, total, compScore, entry.Detail, entryCount, origin, banId, line);
                }
            }

            if (created)
                gSubjects.Set(subjects.Count);

            // ---- everything below runs outside every lock
            if (note != DowngradeReason.None && (suggested != AntiCheatAction.None || governorBlocked))
            {
                // counted when a lesser action was really proposed, or when the breaker or a node cap refused an action (a policy downgrade that ends in a cooldown is not an event worth a counter)
                Interlocked.Increment(ref statDowngraded);
                mDowngraded[(int)note].Inc();
            }
            if (breakerTripped)
            {
                mBreakerTrips.Inc();
                gBreaker.Set(1);
                LogAlways(LogLevel.Security, "ALARM: anti-cheat circuit breaker tripped, automatic actions of that class are now flags", "detector", AntiCheatNames.Detector(det), "reason", AntiCheatReasons.BreakerTripped,
                    "cooldown_ms", cfg.BreakerCooldownMs.ToString(CultureInfo.InvariantCulture));
            }
            if (nodeTripped)
            {
                mNodeTrips.Inc();
                gNodesTripped.Set(governor.NodesTripped(now));
                LogAlways(LogLevel.Security, "ALARM: a node exceeded its cap of automatic kicks or bans, its reports are now flags", "node", origin ?? "", "reason", AntiCheatReasons.NodeCapTripped,
                    "cooldown_ms", cfg.NodeTripCooldownMs.ToString(CultureInfo.InvariantCulture));
            }

            bool failed = false;
            if (suggested != AntiCheatAction.None)
            {
                int md = enforcing ? 2 : 1;
                mActions[(int)det, (int)suggested, md].Inc();
                if (suggested == AntiCheatAction.Flag)
                    Interlocked.Increment(ref statFlags);
                else if (suggested == AntiCheatAction.Kick)
                    Interlocked.Increment(ref statKicks);
                else
                    Interlocked.Increment(ref statBans);

                if (record != null)
                    WriteEvidence(record, now);
                if (enforcing)
                    failed = !Carry(suggested, subject, connKey, origin, banId, ComponentCodes[c], cfg.TempBanDurationMs);
                Log(enforcing ? LogLevel.Security : LogLevel.Info, enforcing ? "anti-cheat decision" : "anti-cheat decision (shadow: not applied)",
                    "subject", subject, "detector", AntiCheatNames.Detector(det), "action", AntiCheatNames.Action(suggested), "reason", f.Reason,
                    "score", total.ToString("0.##", CultureInfo.InvariantCulture), "evidence", evidenceId.ToString(CultureInfo.InvariantCulture));
            }

            return new AntiCheatDecision(enforcing ? suggested : AntiCheatAction.None, suggested, det, f.Reason, total, compScore, evidenceId, false, failed, subject);
        }

        // the cooldowns: the same component flags a subject at most every FlagCooldownMs, kicks every KickCooldownMs, bans every BanCooldownMs, and no subject gets two automatic kicks or bans
        // closer than SubjectActionCooldownMs. A suppressed action is NOTHING (not a lesser one): the subject was dealt with a moment ago.
        private AntiCheatAction Cooldown(LedgerState st, int c, AntiCheatAction a, long now)
        {
            switch (a)
            {
                case AntiCheatAction.Flag:
                    return Within(now, st.LastFlagMs[c], cfg.FlagCooldownMs) ? AntiCheatAction.None : a;
                case AntiCheatAction.Kick:
                    return Within(now, st.LastKickMs[c], cfg.KickCooldownMs) || Within(now, st.LastAutoActionMs, cfg.SubjectActionCooldownMs) ? AntiCheatAction.None : a;
                case AntiCheatAction.TempBan:
                    return Within(now, st.LastBanMs[c], cfg.BanCooldownMs) || Within(now, st.LastAutoActionMs, cfg.SubjectActionCooldownMs) ? AntiCheatAction.None : a;
                default:
                    return a;
            }
        }

        private string NewBanId()
        {
            long n = Interlocked.Increment(ref banCounter);
            uint v;
            lock (rngGate)
            {
                if (rng != null)
                {
                    rng.GetBytes(rngBuf);
                    v = (uint)(rngBuf[0] | (rngBuf[1] << 8) | (rngBuf[2] << 16) | (rngBuf[3] << 24));
                }
                else
                {
                    v = (uint)(n * 2654435761u);
                }
            }
            const string hex = "0123456789ABCDEF";
            var chars = new char[8];
            for (int i = 0; i < 8; i++)
                chars[i] = hex[(int)((v >> (28 - 4 * i)) & 15)];
            return new string(chars);
        }

        private static string FormatDetail(in Finding f)
        {
            var sb = new StringBuilder(96);
            CultureInfo ic = CultureInfo.InvariantCulture;
            switch (f.Component)
            {
                case ScoreComponent.InvalidImpossible:
                case ScoreComponent.InvalidPossible:
                    sb.Append("rpc=").Append(f.Key).Append(" protocol=").Append(f.L1.ToString(ic)).Append(" content=").Append(f.L2.ToString(ic));
                    break;
                case ScoreComponent.InputCadence:
                    sb.Append("debt=").Append(f.N1.ToString("0.##", ic)).Append(" per_second=").Append(f.N2.ToString("0.##", ic)).Append(" queue=").Append(f.N3.ToString("0", ic))
                        .Append(" d_ticks=").Append(f.L1.ToString(ic)).Append(" consumed=").Append(f.L2.ToString(ic));
                    break;
                case ScoreComponent.ViewClaim:
                    sb.Append("median_excess_ms=").Append(f.N1.ToString("0.#", ic)).Append(" limit_ms=").Append(f.N2.ToString("0.#", ic)).Append(" rtt_ms=").Append(f.N3.ToString("0.#", ic)).Append(" window=").Append(f.L1.ToString(ic));
                    break;
                case ScoreComponent.Aim:
                    sb.Append("n=").Append(f.N1.ToString("0.##", ic)).Append(" metric=").Append(f.N2.ToString("0.###", ic)).Append(" bucket=").Append(f.N3.ToString("0", ic)).Append(" shots=").Append(f.L1.ToString(ic));
                    break;
                case ScoreComponent.SourceMinor:
                case ScoreComponent.SourceMajor:
                    sb.Append("kind=").Append(f.Key).Append(" unexplained=").Append(f.N1.ToString("0", ic)).Append(" expected=").Append(f.N2.ToString("0", ic)).Append(" balance=").Append(f.L1.ToString(ic)).Append(" previous=").Append(f.L2.ToString(ic));
                    break;
                default:
                    sb.Append("n1=").Append(f.N1.ToString("0.##", ic)).Append(" n2=").Append(f.N2.ToString("0.##", ic)).Append(" n3=").Append(f.N3.ToString("0.##", ic));
                    break;
            }
            return sb.ToString();
        }

        // =============================================================================================== output (outside the locks)

        // limited = false is for the records of a human operator's action (an audit trail of who banned whom: rare by construction, and never to be lost to a flood of routine evidence)
        private void WriteEvidence(EvidenceRecord record, long now, bool limited = true)
        {
            bool allowed = true;
            if (limited)
            {
                lock (outGate)
                    allowed = evidenceBucket.TryTake(now);
            }
            if (!allowed)
            {
                Interlocked.Increment(ref statEvidenceDropped);
                mEvidenceDropped.Inc();
                return;
            }
            try
            {
                sink.Write(record);
                Interlocked.Increment(ref statEvidenceWritten);
                mEvidenceWritten.Inc();
            }
            catch (Exception)
            {
                Interlocked.Increment(ref statEvidenceDropped);
                mEvidenceDropped.Inc();
            }
        }

        // hands one action to the enforcement; false when it threw (counted: the attempt still counts against the caps)
        private bool Carry(AntiCheatAction a, string subject, long connKey, string origin, string banId, string reasonCode, long banMs)
        {
            try
            {
                switch (a)
                {
                    case AntiCheatAction.Flag:
                        enforcement.Flag(subject, reasonCode);
                        break;
                    case AntiCheatAction.Kick:
                        if (origin != null && originEnforcement != null)
                            originEnforcement.Kick(origin, connKey, reasonCode);
                        else
                            enforcement.Kick(connKey, reasonCode);
                        break;
                    case AntiCheatAction.TempBan:
                        enforcement.TempBan(subject, banMs, banId ?? "", reasonCode);
                        break;
                }
                return true;
            }
            catch (Exception ex)
            {
                if ((int)a >= 1 && (int)a <= 3)
                    mEnforceErrors[(int)a].Inc();
                Log(LogLevel.Error, "anti-cheat enforcement failed", "action", AntiCheatNames.Action(a), "error", ex.GetType().Name);
                return false;
            }
        }

        // Alarms (a tripped breaker or node cap: once per cooldown) and operator actions (a human's command) bypass the limit that bounds the routine lines: they are the lines nobody may lose.
        private void LogAlways(LogLevel level, string message, params string[] fields) => log.Write(level, message, fields);

        private void Log(LogLevel level, string message, params string[] fields)
        {
            bool allowed;
            long suppressed = 0;
            lock (outGate)
            {
                allowed = logBucket.TryTake(nowMs());
                if (allowed)
                {
                    suppressed = logSuppressed;
                    logSuppressed = 0;
                }
                else
                {
                    logSuppressed++;
                }
            }
            if (!allowed)
                return;
            if (suppressed > 0)
                log.Write(LogLevel.Warn, "anti-cheat log lines were left out to bound the log", "count", suppressed.ToString(CultureInfo.InvariantCulture));
            log.Write(level, message, fields);
        }

        // =============================================================================================== operator tools

        private static bool ValidOperatorId(string id)
        {
            if (string.IsNullOrWhiteSpace(id) || id.Length > 64)
                return false;
            for (int i = 0; i < id.Length; i++)
                if (EvidenceJson.NeedsEscape(id[i]))
                    return false;
            return true;
        }

        /// <summary>
        /// A ban by a human operator. Needs an operator id (it is part of the evidence: who did it, and why), works in every mode, and is not counted by the automatic caps or stopped by the circuit breaker.
        /// <paramref name="durationMs"/> is limited to 1 ms .. <see cref="PermanentDurationMs"/>. Returns <see cref="AntiCheatDecision.None"/> when the id is missing or invalid, the subject is unknown or there is no enforcement to carry it out.
        /// </summary>
        public AntiCheatDecision OperatorBan(string subject, string operatorId, string reason, long durationMs)
        {
            try
            {
                subject = AntiCheatSubject.Normalize(subject);
                if (subject == null || !ValidOperatorId(operatorId) || enforcement == null)
                {
                    LogAlways(LogLevel.Warn, "operator ban refused", "operator", ValidOperatorId(operatorId) ? operatorId : "(missing or invalid)", "has_subject", subject != null ? "yes" : "no", "has_enforcement", enforcement != null ? "yes" : "no");
                    return AntiCheatDecision.None;
                }
                if (durationMs < 1)
                    durationMs = 1;
                if (AntiCheatSubject.IsConnection(subject))
                    return OperatorKickConnection(subject, operatorId, reason);
                bool permanent = durationMs == PermanentDurationMs;
                string banId = NewBanId();
                long now = nowMs();
                long unix = unixMs();
                string detail = "operator=" + operatorId + " duration_ms=" + (permanent ? "permanent" : durationMs.ToString(CultureInfo.InvariantCulture)) + " why=" + (reason ?? "");
                if (detail.Length > cfg.EvidenceDetailMaxChars)
                    detail = detail.Substring(0, cfg.EvidenceDetailMaxChars);
                double total = 0;
                long evidenceId = Interlocked.Increment(ref evidenceCounter);
                SubjectTable<LedgerState>.Shard shard = subjects.ShardFor(subject);
                long connKey = 0;
                lock (shard.Gate)
                {
                    LedgerState st = shard.GetOrCreate(subject, out bool created);
                    if (created)
                        st.ScoreAtMs = now;
                    if (st.Ring == null)
                        st.Ring = new EvidenceRing(cfg.EvidenceRecordsPerSubject, cfg.EvidenceBytesPerSubject);
                    Decay(st, now);
                    total = Total(st);
                    st.Bans++;
                    st.HasHistory = true;
                    connKey = st.ConnKey;
                    st.Ring.Add(new EvidenceEntry
                    {
                        Id = evidenceId,
                        FirstMs = now,
                        LastMs = now,
                        FirstUnixMs = unix,
                        LastUnixMs = unix,
                        Component = ScoreComponent.InvalidImpossible,
                        Reason = AntiCheatReasons.OperatorBan,
                        Key = "operator",
                        Detail = detail,
                        Count = 1,
                        Weight = 0,
                        Score = total,
                        Action = AntiCheatAction.TempBan,
                        Applied = true,
                    });
                }
                gSubjects.Set(subjects.Count);
                Interlocked.Increment(ref statBans);
                mActions[(int)DetectorId.Operator, (int)AntiCheatAction.TempBan, 2].Inc();
                if (sink != null)
                {
                    string line = EvidenceLine.Build(cfg.EvidenceLineMaxChars, evidenceId, unix, AntiCheatMode.Enforce, subject, DetectorId.Operator, ScoreComponent.InvalidImpossible, AntiCheatAction.TempBan, true,
                        AntiCheatReasons.OperatorBan, total, total, null, banId, connKey, detail, 1, cfg.EvidenceDetailMaxChars, null);
                    WriteEvidence(new EvidenceRecord(evidenceId, unix, subject, DetectorId.Operator, AntiCheatAction.TempBan, true, AntiCheatMode.Enforce, AntiCheatReasons.OperatorBan, total, total, detail, 1, null, banId, line), now, false);
                }
                bool ok = Carry(AntiCheatAction.TempBan, subject, connKey, null, banId, "ac:OP", durationMs);
                LogAlways(LogLevel.Security, "operator ban", "subject", subject, "operator", operatorId, "permanent", permanent ? "yes" : "no", "ban", banId);
                return new AntiCheatDecision(AntiCheatAction.TempBan, AntiCheatAction.TempBan, DetectorId.Operator, AntiCheatReasons.OperatorBan, total, total, evidenceId, permanent, !ok, subject);
            }
            catch (Exception ex)
            {
                return Failed(ex);
            }
        }

        // a connection has no account to refuse: the operator's ban of "conn:N" is a kick of the connection key the engine remembers, and the decision says Kick
        private AntiCheatDecision OperatorKickConnection(string subject, string operatorId, string reason)
        {
            long now = nowMs();
            long unix = unixMs();
            long connKey = 0;
            SubjectTable<LedgerState>.Shard shard = subjects.ShardFor(subject);
            lock (shard.Gate)
            {
                if (shard.TryGet(subject, out LedgerState st))
                    connKey = st.ConnKey;
            }
            string detail = "operator=" + operatorId + " connection_kick why=" + (reason ?? "");
            if (detail.Length > cfg.EvidenceDetailMaxChars)
                detail = detail.Substring(0, cfg.EvidenceDetailMaxChars);
            long evidenceId = Interlocked.Increment(ref evidenceCounter);
            bool ok = false;
            if (connKey != 0)
                ok = Carry(AntiCheatAction.Kick, subject, connKey, null, null, "ac:OP", 0);
            if (sink != null)
            {
                string line = EvidenceLine.Build(cfg.EvidenceLineMaxChars, evidenceId, unix, AntiCheatMode.Enforce, subject, DetectorId.Operator, ScoreComponent.InvalidImpossible, AntiCheatAction.Kick, true,
                    AntiCheatReasons.OperatorBan, 0, 0, null, null, connKey, detail, 1, cfg.EvidenceDetailMaxChars, null);
                WriteEvidence(new EvidenceRecord(evidenceId, unix, subject, DetectorId.Operator, AntiCheatAction.Kick, true, AntiCheatMode.Enforce, AntiCheatReasons.OperatorBan, 0, 0, detail, 1, null, null, line), now, false);
            }
            LogAlways(LogLevel.Security, "operator ban of a connection became a kick", "subject", subject, "operator", operatorId, "has_connection", connKey != 0 ? "yes" : "no");
            return new AntiCheatDecision(AntiCheatAction.Kick, AntiCheatAction.Kick, DetectorId.Operator, AntiCheatReasons.OperatorBan, 0, 0, evidenceId, false, connKey == 0 || !ok, subject);
        }

        /// <summary>The only way to a permanent ban: an operator, by id. See <see cref="OperatorBan"/>.</summary>
        public AntiCheatDecision OperatorPermanentBan(string subject, string operatorId, string reason) => OperatorBan(subject, operatorId, reason, PermanentDurationMs);

        /// <summary>Forgets a subject's scores, cooldowns and evidence (after a review that found no cheating; or before switching a Shadow engine to Enforce). Needs an operator id.</summary>
        public bool OperatorClear(string subject, string operatorId)
        {
            subject = AntiCheatSubject.Normalize(subject);
            if (subject == null || !ValidOperatorId(operatorId))
                return false;
            SubjectTable<LedgerState>.Shard shard = subjects.ShardFor(subject);
            bool removed;
            lock (shard.Gate)
                removed = shard.Remove(subject);
            if (removed)
            {
                gSubjects.Set(subjects.Count);
                LogAlways(LogLevel.Security, "operator cleared a subject", "subject", subject, "operator", operatorId, "reason", AntiCheatReasons.OperatorClear);
            }
            return removed;
        }

        /// <summary>Closes a tripped circuit breaker and forgets the hour's kicks and bans (an operator decided the alarm was understood). Needs an operator id.</summary>
        public bool ResetBreaker(string operatorId)
        {
            if (!ValidOperatorId(operatorId))
                return false;
            governor.ResetBreaker();
            gBreaker.Set(0);
            LogAlways(LogLevel.Security, "operator reset the anti-cheat circuit breaker", "operator", operatorId);
            return true;
        }

        internal ActionGovernor Governor => governor;

        /// <summary>Hub: node reports are evidence only (never a kick or a ban) because nothing verifies which subjects a node hosts.</summary>
        internal bool UnverifiedOrigins
        {
            get => unverifiedOrigins;
            set => unverifiedOrigins = value;
        }

        internal void RefreshGauges()
        {
            gBreaker.Set(governor.BreakerOpen(nowMs()) ? 1 : 0);
            gNodesTripped.Set(governor.NodesTripped(nowMs()));
        }

        // =============================================================================================== reading state

        /// <summary>A copy of one subject's ledger, or null when the subject is unknown.</summary>
        public SubjectSnapshot GetSubject(string subject)
        {
            subject = AntiCheatSubject.Normalize(subject);
            if (subject == null)
                return null;
            long now = nowMs();
            SubjectTable<LedgerState>.Shard shard = subjects.ShardFor(subject);
            lock (shard.Gate)
            {
                if (!shard.TryGet(subject, out LedgerState st))
                    return null;
                Decay(st, now);
                return Snapshot(subject, st);
            }
        }

        private static SubjectSnapshot Snapshot(string subject, LedgerState st)
        {
            var scores = new double[Components];
            Array.Copy(st.Score, scores, Components);
            return new SubjectSnapshot(subject, Total(st), scores, st.Flags, st.Kicks, st.Bans, st.ConnKey, st.Origin);
        }

        /// <summary>Copies of the evidence kept for a subject, oldest first, each with its JSON line (empty for an unknown subject).</summary>
        public IReadOnlyList<EvidenceRecord> GetEvidence(string subject)
        {
            subject = AntiCheatSubject.Normalize(subject);
            var result = new List<EvidenceRecord>();
            if (subject == null)
                return result;
            SubjectTable<LedgerState>.Shard shard = subjects.ShardFor(subject);
            lock (shard.Gate)
            {
                if (!shard.TryGet(subject, out LedgerState st) || st.Ring == null)
                    return result;
                var entries = new List<EvidenceEntry>(st.Ring.Count);
                st.Ring.CopyTo(entries);
                double total = Total(st);
                for (int i = 0; i < entries.Count; i++)
                {
                    EvidenceEntry e = entries[i];
                    DetectorId det = e.Reason == AntiCheatReasons.OperatorBan ? DetectorId.Operator : AntiCheatNames.DetectorOf(e.Component);
                    string line = EvidenceLine.Build(cfg.EvidenceLineMaxChars, e.Id, e.LastUnixMs, e.Applied ? AntiCheatMode.Enforce : AntiCheatMode.Shadow, subject, det, e.Component, e.Action, e.Applied, e.Reason, total, e.Score,
                        e.Origin, null, st.ConnKey, e.Detail, e.Count, cfg.EvidenceDetailMaxChars, null);
                    result.Add(new EvidenceRecord(e.Id, e.LastUnixMs, subject, det, e.Action, e.Applied, e.Applied ? AntiCheatMode.Enforce : AntiCheatMode.Shadow, e.Reason, total, e.Score, e.Detail, e.Count, e.Origin, null, line));
                }
            }
            return result;
        }

        /// <summary>The subjects with the highest total score (for an operator's list), highest first.</summary>
        public List<SubjectSnapshot> Top(int count)
        {
            long now = nowMs();
            var all = new List<SubjectSnapshot>();
            subjects.ForEachLocked((key, st) =>
            {
                Decay(st, now);
                if (st.HasHistory)
                    all.Add(Snapshot(key, st));
            });
            all.Sort((a, b) => b.TotalScore.CompareTo(a.TotalScore));
            if (count >= 0 && all.Count > count)
                all.RemoveRange(count, all.Count - count);
            return all;
        }
    }
}
