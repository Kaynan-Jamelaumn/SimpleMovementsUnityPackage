using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;

namespace GameNet.AntiCheat
{
    /// <summary>Where a number in <see cref="AntiCheatSettings"/> comes from. Honesty about this is the point: nothing here has been measured on real players yet.</summary>
    public enum TunableKind
    {
        /// <summary>PLACEHOLDER: a number somebody had to pick, NOT measured. Run in Shadow mode, read the would-be-action counters and the evidence, and set it from data before enforcing anything.</summary>
        Placeholder = 0,
        /// <summary>A number the design review (consolidated.json CH40, abuse review F11, DESIGN2 section 5) gave. Still tunable, still to be confirmed by data.</summary>
        FromDesign = 1,
        /// <summary>A resource bound (memory, CPU, rate of writes): a safety limit, not a detection threshold.</summary>
        Limit = 2,
    }

    /// <summary>Marks a numeric setting as one of <see cref="TunableKind"/> and says why it has this value and how to calibrate it. A test requires it on every numeric field.</summary>
    [AttributeUsage(AttributeTargets.Field)]
    public sealed class TunableAttribute : Attribute
    {
        public TunableAttribute(TunableKind kind, string note)
        {
            Kind = kind;
            Note = note ?? "";
        }

        public TunableKind Kind { get; }
        public string Note { get; }
    }

    /// <summary>What counts as "unexplained" for one kind of value (a currency, an item id). The game sets these per kind; the defaults are only a start.</summary>
    public sealed class ValueKindPolicy
    {
        [Tunable(TunableKind.Placeholder, "A rise up to this amount without a recorded source is ignored (rounding in the game's own accounting, an unreported 1-unit path). Set per kind from the largest gap honest play shows in Shadow.")]
        public long Tolerance = 100;

        [Tunable(TunableKind.Placeholder, "Unexplained rise at which the ledger raises a flag (and the weight is scaled so this amount alone reaches the flag score). Set per kind: 1000 gold is small, 3 rare items are not.")]
        public long FlagAmount = 1000;

        [Tunable(TunableKind.Placeholder, "Unexplained rise at which the ledger is HIGH CONFIDENCE (kick, then a temporary ban if it happens again). Must be large: it is the only value rule that can ever act.")]
        public long HighConfidenceAmount = 100_000;

        public ValueKindPolicy Clone() => (ValueKindPolicy)MemberwiseClone();
    }

    /// <summary>
    /// Every knob of the anti-cheat engine, as a plain class with public fields. A new <see cref="AntiCheatEngine"/> built from a settings object starts in SHADOW mode (record, count, never act); built with no
    /// settings it is OFF. <b>Every number here is either a PLACEHOLDER (not measured; see <see cref="TunableKind"/>), a value the design review gave, or a resource limit</b>: none of them has been calibrated on real
    /// player traffic, and the engine says so in <see cref="Describe"/> (which an operator's doctor printout shows). The engine works on a normalized COPY (<see cref="Normalized"/>): out-of-range numbers (NaN,
    /// negative, absurd) are clamped to safe bounds, never trusted.
    /// <para>The model: a detector turns an event into a <see cref="Finding"/> (a component and some points). A subject's ledger keeps one decayed score per component. A component reaches a Flag, a Kick or a TempBan
    /// when its score crosses that component's thresholds; the strongest action a component may ever lead to is fixed in code (<see cref="AntiCheatNames.CeilingOf"/>). Cooldowns, "kick before ban" and the circuit
    /// breaker then decide whether the action really happens.</para>
    /// </summary>
    public sealed class AntiCheatSettings
    {
        // ====================================================================================== mode and identity

        /// <summary>Shadow by default: a settings object means "the anti-cheat exists", which means "observe it". Enforce is an explicit decision.</summary>
        public AntiCheatMode Mode = AntiCheatMode.Shadow;

        [Tunable(TunableKind.FromDesign, "The server's protocol version (the version byte of the hello). Set it from the real constant: an InvalidRequest is only counted when the client announced exactly this.")]
        public int ServerProtocolVersion = 1;

        [Tunable(TunableKind.FromDesign, "The server's content version (a build number or a content hash). Set it from the real value; see ServerProtocolVersion.")]
        public long ServerContentVersion = 1;

        [Tunable(TunableKind.Placeholder, "ASSUMED server tick rate (30: believed to be the Fish-Net TimeManager default, not verified here). Set it from TimeManager.TickRate; the input cadence is judged against it.")]
        public int TickRate = 30;

        /// <summary>Key for the hash of an address key (the engine never stores or writes an address). Empty = a random key per process, which is fine unless evidence from two runs must be comparable.</summary>
        public string AddressSalt = "";

        // ====================================================================================== bounds

        [Tunable(TunableKind.Limit, "Subjects every stateful detector remembers (the least recently used are forgotten first; one with a score outranks a quiet one, and one that was flagged, kicked or banned outranks both). It must be LARGER than the players online at once: with a table smaller than the population every detector forgets a player before its next sample (a cyclic access pattern defeats any LRU) and a speed hacker is never seen. Entries are allocated on demand, so a big number costs nothing until the players are there. Evictions are counted (sm_anticheat_state_evictions_total{table}) and printed by Doctor().")]
        public int MaxSubjects = 32_768;

        [Tunable(TunableKind.Limit, "Players expected online at once (0 = not told). When set, MaxSubjects and MaxMuleNodes are raised to at least twice this number, and Doctor() says so: size the tables from the population, not the other way round. A hub for 20,000 players says 20000.")]
        public int ExpectedConcurrentPlayers = 0;

        [Tunable(TunableKind.Limit, "A value amount (a Transfer, a creation, a balance) above this is not a real amount: the event is ignored and counted instead of being saturated into an expectation (two transfers of long.MaxValue must never turn an honest sender into a minter). Far above any currency you will ever hold.")]
        public long MaxEventAmount = 1_000_000_000_000L;

        [Tunable(TunableKind.Limit, "Lock stripes of every subject table: reports for different subjects rarely wait for each other.")]
        public int Shards = 16;

        [Tunable(TunableKind.Limit, "Evidence records kept per subject (a ring: the oldest is dropped).")]
        public int EvidenceRecordsPerSubject = 16;

        [Tunable(TunableKind.Limit, "Bytes of evidence kept per subject (an estimate of the memory it takes).")]
        public int EvidenceBytesPerSubject = 8192;

        [Tunable(TunableKind.Limit, "Longest evidence line written to the sink, in characters. Longer content is cut, never the structure.")]
        public int EvidenceLineMaxChars = 2048;

        [Tunable(TunableKind.Limit, "Longest free-text detail of one evidence entry, in characters.")]
        public int EvidenceDetailMaxChars = 240;

        [Tunable(TunableKind.Placeholder, "Repeats of the same finding inside this window are counted in the newest evidence entry instead of adding one (a flood must not push the one useful record out of the ring).")]
        public long EvidenceCoalesceMs = 60_000;

        [Tunable(TunableKind.Limit, "Evidence lines per second the sink may be given (burst twice that); the rest are counted and dropped, so a mass flag cannot flood a disk.")]
        public double EvidenceLinesPerSecond = 20;

        [Tunable(TunableKind.Limit, "Log lines per minute the engine writes (the rest are counted).")]
        public int LogLinesPerMinute = 60;

        // ====================================================================================== score ledger: decay and accrual

        [Tunable(TunableKind.Placeholder, "Half-life of the InvalidRequest scores. Long enough that a cheater who reconnects after a kick is still remembered, short enough that an honest bug is forgotten within the hour.")]
        public double InvalidHalfLifeSeconds = 900;

        [Tunable(TunableKind.Placeholder, "Half-life of the input cadence score.")]
        public double CadenceHalfLifeSeconds = 600;

        [Tunable(TunableKind.Placeholder, "Half-life of the view claim score.")]
        public double ViewHalfLifeSeconds = 1800;

        [Tunable(TunableKind.Placeholder, "Half-life of the aim score (aim evidence is slow to accumulate and meant for review).")]
        public double AimHalfLifeSeconds = 3600;

        [Tunable(TunableKind.Placeholder, "Half-life of the source ledger scores: an unexplained creation is not forgiven within a day.")]
        public double LedgerHalfLifeSeconds = 86400;

        [Tunable(TunableKind.Placeholder, "Half-life of the mule graph score.")]
        public double MuleHalfLifeSeconds = 21600;

        // ====================================================================================== InvalidRequest

        [Tunable(TunableKind.FromDesign, "Points of a request IMPOSSIBLE for an unmodified client of the same protocol and content version (design: weight 2).")]
        public double ImpossibleWeight = 2.0;

        [Tunable(TunableKind.FromDesign, "Points of a request possible under lag or a race (design: weight 0.1).")]
        public double PossibleWeight = 0.1;

        [Tunable(TunableKind.Placeholder, "The possible-under-lag score can never exceed this, and it must stay below InvalidFlagScore: lag alone can never flag anybody. It only adds colour to the evidence.")]
        public double PossibleScoreCap = 2.0;

        [Tunable(TunableKind.Placeholder, "Impossible-request score that raises a flag: 3 is two impossible requests within one half-life (two requests are 4 points before decay, and decay would put a 4.0 threshold just out of reach).")]
        public double InvalidFlagScore = 3.0;

        [Tunable(TunableKind.Placeholder, "Impossible-request score that kicks: 9 is five impossible requests within a couple of minutes (five are 10 points before decay). HIGH CONFIDENCE rule: calibrate in Shadow before enforcing.")]
        public double InvalidKickScore = 9.0;

        [Tunable(TunableKind.Placeholder, "Impossible-request score that earns a temporary ban (ten of them, after a kick). HIGH CONFIDENCE rule: calibrate in Shadow before enforcing.")]
        public double InvalidBanScore = 20.0;

        [Tunable(TunableKind.Placeholder, "Most points the impossible tier can add to one subject per minute: a client bug that loops, or a fuzzer, cannot jump to a ban in one second; abuse has to persist for minutes.")]
        public double InvalidMaxPointsPerMinute = 12;

        // ====================================================================================== InputCadence (report-only)

        [Tunable(TunableKind.Placeholder, "Server ticks of unused input budget a client may bank (a stall of this many ticks is forgiven when its queued inputs arrive at once). 90 ticks = 3 s at 30 Hz. The bank grows beyond this while the client's reported input queue is deep (the queued inputs ARE the stall), up to CadenceMaxBankTicks.")]
        public int CadenceBurstAllowanceTicks = 90;

        [Tunable(TunableKind.Limit, "The most input credit a client can ever bank, whatever its queue depth says (10 s at 30 Hz): a stall of this many ticks followed by a catch-up is paid for by the ticks it took; a longer one is a reconnect.")]
        public int CadenceMaxBankTicks = 300;

        [Tunable(TunableKind.Placeholder, "Inputs consumed beyond the banked budget before one violation is recorded (the time-manipulation signal: more movement inputs than server ticks).")]
        public int CadenceDebtLimitTicks = 15;

        [Tunable(TunableKind.Placeholder, "Inputs consumed in ONE tick above which a violation is recorded (the server's catch-up after a stall consumes a few; far more is not catch-up).")]
        public int CadenceMaxMovesPerTick = 20;

        [Tunable(TunableKind.Placeholder, "Length of the wall-clock window the per-second rate is judged over.")]
        public long CadenceRateWindowMs = 1000;

        [Tunable(TunableKind.Placeholder, "A window counts as fast when inputs consumed per second exceed tick rate times this.")]
        public double CadenceRateFactor = 1.5;

        [Tunable(TunableKind.Placeholder, "Fast windows in a row before the rate is a signal.")]
        public int CadenceRateSustainWindows = 3;

        [Tunable(TunableKind.Placeholder, "Tick drift: when the server's own tick rate is off nominal by more than this fraction the per-second comparison is meaningless (the server itself is running slow or catching up) and is skipped.")]
        public double CadenceTickDriftTolerance = 0.2;

        [Tunable(TunableKind.Placeholder, "Queued inputs at or above which the queue counts as deep (1.5 s of input at 30 Hz). A deep queue alone means nothing (a server that drains one input per tick keeps the whole stall as a standing queue): it only counts together with consumption above one input per tick over the same period.")]
        public int CadenceQueueDepthLimit = 45;

        [Tunable(TunableKind.Placeholder, "A deep queue is only a signal after it stayed deep this long.")]
        public long CadenceQueueSustainMs = 5000;

        [Tunable(TunableKind.Placeholder, "A gap between two samples longer than this starts a fresh session for the monitor (a reconnect, a scene change).")]
        public long CadenceStaleMs = 5000;

        [Tunable(TunableKind.Placeholder, "Points of one surplus violation.")]
        public double CadenceSurplusWeight = 1.0;

        [Tunable(TunableKind.Placeholder, "Points of one sustained per-second rate violation.")]
        public double CadenceRateWeight = 1.0;

        [Tunable(TunableKind.Placeholder, "Points of one sustained deep-queue violation.")]
        public double CadenceQueueWeight = 0.5;

        [Tunable(TunableKind.Placeholder, "Points of one burst (too many inputs in one tick) violation.")]
        public double CadenceBurstWeight = 0.25;

        [Tunable(TunableKind.Placeholder, "Cadence score that raises a flag. Report-only: this is the strongest thing the cadence monitor can ever do.")]
        public double CadenceFlagScore = 4.0;

        [Tunable(TunableKind.Placeholder, "Most cadence points one subject can accrue per minute.")]
        public double CadenceMaxPointsPerMinute = 6;

        // ====================================================================================== ViewClaim (report-only)

        [Tunable(TunableKind.FromDesign, "Claims the median is taken over (design: the last 30).")]
        public int ViewClaimWindow = 30;

        [Tunable(TunableKind.FromDesign, "Rewind budget per millisecond of round trip (design: RTT/2). ASSUMES the claim is the one-way view age; see ViewClaimMonitor for what the glue must report.")]
        public double ViewClaimRttFactor = 0.5;

        [Tunable(TunableKind.Placeholder, "Rewind budget added to RTT/2 before the median claim counts as too high. The design said 100 ms, but an honest claim already contains the client's interpolation delay (2 ticks = 66 ms, 3 ticks = 100 ms at 30 Hz) plus the quantisation to a tick (up to 33 ms) plus the asymmetry of the path and the lag of the smoothed ping: a fixed 100 ms flagged 12 percent of Wi-Fi and half of the mobile players in the false-positive model. 250 ms still catches a client that claims the server's clamp (350 ms) on a good connection. Better: have the glue report the claim net of interpolation and set this from the 99.9th percentile of honest excess measured in Shadow.")]
        public double ViewClaimMarginMs = 250;

        [Tunable(TunableKind.Placeholder, "Extra rewind allowed per millisecond of round trip, on top of RTT x ViewClaimRttFactor: the server cannot see how the round trip splits between the two directions (an honest client on an asymmetric path claims up to a whole RTT of one-way age), and the smoothed ping lags a spike by seconds, so the error of the estimate grows with the round trip itself. 0.25 means RTT x 0.75 + margin.")]
        public double ViewClaimAsymmetryFactor = 0.25;

        [Tunable(TunableKind.Placeholder, "Claims in a row, after the window is full, for which the median must stay over the margin before the first finding (1 = judge at once). A transient (a long lag spike, a roaming handover) must persist across windows to count.")]
        public int ViewClaimSustainClaims = 30;

        [Tunable(TunableKind.Placeholder, "Claims made while the measured RTT exceeds this are not judged (the connection is too bad to tell lag from abuse).")]
        public double ViewClaimMaxRttMs = 2000;

        [Tunable(TunableKind.Limit, "A claim above this is clamped before it enters the window (the server clamps rewinds far lower anyway; the value only has to be finite).")]
        public double ViewClaimMaxClaimMs = 5000;

        [Tunable(TunableKind.Placeholder, "Points of one view claim finding (equal to the flag score: the first time the median stays over the limit flags).")]
        public double ViewClaimWeight = 4.0;

        [Tunable(TunableKind.Placeholder, "While the median stays over the limit the finding is repeated at most this often.")]
        public long ViewClaimReemitMs = 60_000;

        [Tunable(TunableKind.Placeholder, "View claim score that raises a flag. Report-only.")]
        public double ViewFlagScore = 4.0;

        [Tunable(TunableKind.Placeholder, "Most view claim points per subject per minute.")]
        public double ViewMaxPointsPerMinute = 8;

        // ====================================================================================== Aim (report-only forever)

        [Tunable(TunableKind.Placeholder, "Angular speed (degrees per second, over the last frame) of a SNAP. An ASSUMPTION about what is far beyond any legitimate flick, not a measurement: record the fastest hits of your own mouse and gamepad players in Shadow and set it above them.")]
        public double AimSnapDegPerSecond = 4000;

        [Tunable(TunableKind.Placeholder, "Shots the snap and reaction signals look back over.")]
        public int AimWindow = 20;

        [Tunable(TunableKind.Placeholder, "Snap shots that HIT among the last AimWindow shots before the snap signal fires.")]
        public int AimSnapHitsToFlag = 6;

        [Tunable(TunableKind.Placeholder, "Upper edges of the distance buckets the hit rate is judged in, meters (4 buckets: below the first edge, ..., beyond the last).")]
        public double[] AimDistanceEdgesMeters = { 10, 25, 50 };

        [Tunable(TunableKind.Placeholder, "Hit rate ASSUMED to be beyond what a player sustains, per distance bucket (one value per bucket; not a measurement: take them from the best honest players in Shadow). Hitscan with auto-aim can be 100 percent by design: report only manually aimed attacks.")]
        public double[] AimMaxPlausibleHitRate = { 0.97, 0.95, 0.90, 0.85 };

        [Tunable(TunableKind.Placeholder, "Shots in a distance bucket before its hit rate is judged at all.")]
        public int AimMinShotsPerBucket = 60;

        [Tunable(TunableKind.Placeholder, "Confidence of the hit-rate test: the LOWER bound of the rate (a Wilson interval with this z, 2.58 = 99 percent) must exceed the plausible rate before it counts.")]
        public double AimWilsonZ = 2.58;

        [Tunable(TunableKind.Placeholder, "Reaction times below this (milliseconds from becoming targetable to the shot) are ASSUMED to be faster than a player can react (not a measurement: check against the fastest honest reactions you record in Shadow).")]
        public double AimMinReactionMs = 100;

        [Tunable(TunableKind.Placeholder, "Superhuman reactions among the last AimWindow shots before the reaction signal fires.")]
        public int AimFastReactionsToFlag = 8;

        [Tunable(TunableKind.Placeholder, "Points of one aim signal.")]
        public double AimWeight = 1.0;

        [Tunable(TunableKind.Placeholder, "A signal that stays true is repeated at most this often.")]
        public long AimReemitMs = 60_000;

        [Tunable(TunableKind.Placeholder, "Aim score that raises a flag. The aim monitor can NEVER kick or ban: this is its ceiling.")]
        public double AimFlagScore = 4.0;

        [Tunable(TunableKind.Placeholder, "Most aim points per subject per minute.")]
        public double AimMaxPointsPerMinute = 6;

        // ====================================================================================== SourceLedger

        /// <summary>The policy of every kind that has no entry in <see cref="ValueKinds"/>.</summary>
        public ValueKindPolicy DefaultValueKind = new ValueKindPolicy();

        /// <summary>Per-kind overrides (a currency, an item id): the game knows the scale of each.</summary>
        public Dictionary<string, ValueKindPolicy> ValueKinds = new Dictionary<string, ValueKindPolicy>(StringComparer.Ordinal);

        /// <summary>The policy of every kind whose id starts with one of <see cref="ItemKindPrefixes"/> and has no entry in <see cref="ValueKinds"/>: items are counted in copies, not in currency.</summary>
        public ValueKindPolicy ItemValueKind = new ValueKindPolicy { Tolerance = 2, FlagAmount = 1, HighConfidenceAmount = 100 };

        /// <summary>Kind ids that start with one of these are items (they use <see cref="ItemValueKind"/>): "item:rare_sword", "item7". Everything else without an entry in <see cref="ValueKinds"/> is a currency (<see cref="DefaultValueKind"/>).</summary>
        public string[] ItemKindPrefixes = { "item" };

        [Tunable(TunableKind.Limit, "Kinds of value tracked per subject. A kind with a baseline is never forgotten to make room for one without (an attacker cannot wash the gold baseline out with junk transfers): events for a NEW kind are dropped while the table is full of baselines, and only a balance of a new kind may replace the least recently updated baseline.")]
        public int MaxKindsPerSubject = 64;

        [Tunable(TunableKind.Placeholder, "A balance that comes from ANOTHER node than the previous one (the player hopped between hosts) is judged this long after the first report of the gap: the events that explain it travel over a different link and may arrive after the balance. Same-node reports are judged at once.")]
        public long LedgerGraceMs = 20_000;

        [Tunable(TunableKind.Placeholder, "Outgoing transfers younger than this at the moment of a balance may not be in that balance yet (an autosave snapshot taken a moment before the trade commit): they explain the NEXT balance instead of being counted against this one.")]
        public long LedgerRecentSentMs = 10_000;

        [Tunable(TunableKind.Placeholder, "A transfer identical to the previous one of the same sender and kind within this time is treated as a possible duplicate (an at-least-once link retried it): it is not counted against the sender's balance. Give the events sequence numbers at the link to be exact.")]
        public long LedgerDuplicateWindowMs = 2_000;

        [Tunable(TunableKind.Placeholder, "A rise up to the kind's tolerance is not thrown away: it is carried and decays with this half-life, and what has accumulated is judged with the next gap. A drip of 99 gold at every autosave is caught within minutes; the game's own rounding (a few gold now and then) decays away. The drip tolerated forever is about tolerance x 0.69 / half-life.")]
        public double LedgerResidualHalfLifeSeconds = 600;

        [Tunable(TunableKind.Placeholder, "Points of one HIGH CONFIDENCE unexplained creation (the kick threshold: one such event kicks, a second after the kick bans).")]
        public double LedgerMajorWeight = 10.0;

        [Tunable(TunableKind.Placeholder, "Ledger score that raises a flag.")]
        public double LedgerFlagScore = 4.0;

        [Tunable(TunableKind.Placeholder, "Large-unexplained-creation score that kicks. HIGH CONFIDENCE rule: only meaningful when EVERY creation path reports a source; calibrate in Shadow first.")]
        public double LedgerKickScore = 10.0;

        [Tunable(TunableKind.Placeholder, "Large-unexplained-creation score that earns a temporary ban: 15 is a second large creation within one half-life (a day) of the first, after a kick. HIGH CONFIDENCE rule.")]
        public double LedgerBanScore = 15.0;

        // ====================================================================================== MuleGraph (flag only)

        [Tunable(TunableKind.Placeholder, "Transfers older than this are not part of the graph.")]
        public long MuleWindowSeconds = 21600;

        [Tunable(TunableKind.Placeholder, "Distinct givers who gave to one subject and got nothing back before it is a funnel. A guild leader with a few donors is honest; many strangers is not.")]
        public int MuleFunnelSources = 8;

        [Tunable(TunableKind.Placeholder, "Minimum total value of a funnel or only-gives pattern, in units of the kind's FlagAmount.")]
        public double MuleFunnelMinUnits = 5.0;

        [Tunable(TunableKind.Placeholder, "A reverse flow counts as reciprocation (a trade, not tribute) only when its value is at least this fraction of what it answers, both measured in units of the kind's FlagAmount: one junk item or one gold coin sent back does not turn 20,000 gold of tribute into a trade.")]
        public double MuleReciprocityFraction = 0.25;

        [Tunable(TunableKind.Placeholder, "A funnel only counts when at least this share of the receiver's recent givers LOOK RELATED to it: a young account (or one whose age is unknown) or one on the receiver's address bucket. A guild bank or a charity collects from many OLD accounts; an alt farm collects from young ones.")]
        public double MuleFunnelRelatedShare = 0.75;

        [Tunable(TunableKind.Placeholder, "A chain hop is judged only when the forwarded value is at least this many units of the kind's FlagAmount: small gifts between ordinary players forward 'the same amount within minutes' by coincidence now and then.")]
        public double MuleChainMinUnits = 3.0;

        [Tunable(TunableKind.Placeholder, "An account younger than this (from the login event) is NEW.")]
        public long MuleNewAccountSeconds = 86400;

        [Tunable(TunableKind.Placeholder, "Transfers a new account makes without ever receiving anything before it looks like it only gives.")]
        public int MuleOnlyGiveTransfers = 5;

        [Tunable(TunableKind.Placeholder, "Minimum total value an only-gives account gave, in units of the kind's FlagAmount.")]
        public double MuleOnlyGiveMinUnits = 2.0;

        [Tunable(TunableKind.Placeholder, "Hops of a chain (A gives to B who forwards to C ...) before it is a laundering pattern.")]
        public int MuleChainDepth = 4;

        [Tunable(TunableKind.Placeholder, "A hop belongs to a chain only when it follows the previous one within this time (5 minutes: a script takes seconds, a person a minute or two).")]
        public long MuleChainHopSeconds = 300;

        [Tunable(TunableKind.Placeholder, "A hop belongs to a chain only when the forwarded amount is within this fraction of what was received, in both directions (0.8 = between 80 and 120 percent): a mule passes nearly all of it on; honest gold between active traders is random, and in a dense economy random coincidences of looser rules DO happen (the simulation found them).")]
        public double MuleChainForwardFraction = 0.8;

        [Tunable(TunableKind.Placeholder, "Extra points when giver and receiver logged in from the same address bucket (an alt feeding its main). A shared address is also a household or a cafe: never a finding alone.")]
        public double MuleSameAddressBonus = 2.0;

        [Tunable(TunableKind.Placeholder, "Points of a funnel finding.")]
        public double MuleFunnelWeight = 4.0;

        [Tunable(TunableKind.Placeholder, "Points of an only-gives finding (the flag score: the pattern is rare enough for honest new players that one finding is a flag for a human).")]
        public double MuleOnlyGiveWeight = 4.0;

        [Tunable(TunableKind.Placeholder, "Points of a chain finding (the flag score).")]
        public double MuleChainWeight = 4.0;

        [Tunable(TunableKind.Placeholder, "A pattern that stays true is repeated at most this often.")]
        public long MuleReemitSeconds = 600;

        [Tunable(TunableKind.Placeholder, "Mule graph score that raises a flag. Flag only: a human decides about economy cases.")]
        public double MuleFlagScore = 4.0;

        [Tunable(TunableKind.Placeholder, "Most mule graph points per subject per minute.")]
        public double MuleMaxPointsPerMinute = 8;

        /// <summary>Subjects that collect value for a living (a guild bank, a charity, an auction house): never the target of a funnel finding. A subject key that starts with one of these is exempt. Empty by default: the game names its institutions.</summary>
        public string[] MuleInstitutionPrefixes = new string[0];

        [Tunable(TunableKind.Limit, "Distinct peers remembered per subject and direction.")]
        public int MaxPeersPerSubject = 12;

        [Tunable(TunableKind.Limit, "Subjects the mule graph remembers (see MaxSubjects: size it for the population).")]
        public int MaxMuleNodes = 32_768;

        // ====================================================================================== policy

        /// <summary>The strongest action automatic rules may take at all (a flag-only or a kick-only deployment). It can only LOWER what <see cref="AntiCheatNames.CeilingOf"/> allows per component, never raise it.</summary>
        public AntiCheatAction MaxAutomaticAction = AntiCheatAction.TempBan;

        [Tunable(TunableKind.FromDesign, "A temporary ban needs an earlier automatic kick of the same subject: a transient bug gets a kick, only abuse that continues after the kick gets a ban.")]
        public bool RequireKickBeforeBan = true;

        [Tunable(TunableKind.FromDesign, "Length of an automatic temporary ban (design: 24 h). Never longer than 7 days; there is no automatic permanent ban.")]
        public long TempBanDurationMs = 86_400_000;

        [Tunable(TunableKind.Placeholder, "How long a kick stays on record for the 'kick before ban' rule.")]
        public long EscalationWindowMs = 86_400_000;

        [Tunable(TunableKind.Placeholder, "A component's flag is raised at most this often per subject.")]
        public long FlagCooldownMs = 900_000;

        [Tunable(TunableKind.Placeholder, "A component kicks a subject at most this often.")]
        public long KickCooldownMs = 300_000;

        [Tunable(TunableKind.Placeholder, "A component bans a subject at most this often (about as long as the ban itself).")]
        public long BanCooldownMs = 86_400_000;

        [Tunable(TunableKind.Placeholder, "After any automatic kick or ban of a subject, no other automatic kick or ban of it for this long: a kicked cheater who reconnects and carries on is banned no sooner than this (10 minutes), never within the same minute.")]
        public long SubjectActionCooldownMs = 600_000;

        [Tunable(TunableKind.FromDesign, "Automatic temporary bans this process may issue per hour (design: 3). The next one trips the circuit breaker: it and every later one become a flag plus an alarm.")]
        public int MaxAutoBansPerHour = 3;

        [Tunable(TunableKind.Placeholder, "Automatic kicks this process may issue per hour, in total, never more. Three classes draw on it: connections that have no account yet (anybody can open them for free: at most a third), accounts with ordinary evidence (at most a third) and accounts with STRONG evidence (a component score at least StrongKickFactor times its kick threshold: any of it). A class that runs out trips the circuit breaker for that class (a rule that kicks half the server is a bug, not a cheater); the other classes keep working, so throw-away connections or accounts cannot switch off the kicks of the cheater that matters.")]
        public int MaxAutoKicksPerHour = 30;

        [Tunable(TunableKind.Placeholder, "A kick is STRONG when the component score is at least this multiple of the kick threshold: a mis-calibrated rule produces scores just over the line, not far above it.")]
        public double StrongKickFactor = 1.2;

        [Tunable(TunableKind.Placeholder, "How long a tripped breaker stays open (automatic bans, and the kicks of the class that tripped it, become flags) unless an operator resets it.")]
        public long BreakerCooldownMs = 3_600_000;

        // ====================================================================================== hub aggregation

        [Tunable(TunableKind.FromDesign, "Automatic temporary bans attributable to ONE node per hour (design: 3). A node that goes over has everything it reports downgraded to a flag and raises an alarm.")]
        public int NodeMaxAutoBansPerHour = 3;

        [Tunable(TunableKind.Placeholder, "Automatic kicks attributable to ONE node per hour. A node can only kick the connections it hosts, so this protects the OTHER nodes: without it one node could use up MaxAutoKicksPerHour and trip the process breaker that stops automatic action for everybody. Going over trips the node exactly like the ban cap.")]
        public int NodeMaxAutoKicksPerHour = 10;

        [Tunable(TunableKind.Placeholder, "How long a node stays downgraded after tripping its cap unless an operator resets it.")]
        public long NodeTripCooldownMs = 3_600_000;

        [Tunable(TunableKind.Limit, "Events per second the hub accepts from one node (burst twice that), not counting ledger events.")]
        public double NodeEventsPerSecond = 2000;

        [Tunable(TunableKind.Limit, "Ledger events (creations, balances, transfers, logins) per second the hub accepts from one node (burst twice that): a budget of their own, because the ledger reads a dropped creation as minting and a flooding client must not use up the honest players' share.")]
        public double NodeLedgerEventsPerSecond = 10_000;

        [Tunable(TunableKind.Limit, "Nodes the aggregator tracks (the node list is a static allow-list; anything beyond shares one overflow slot).")]
        public int MaxNodes = 256;

        // ====================================================================================== helpers

        private static double D(double v, double lo, double hi, double dflt)
        {
            if (double.IsNaN(v) || double.IsInfinity(v))
                v = dflt;
            return v < lo ? lo : v > hi ? hi : v;
        }

        private static long L(long v, long lo, long hi) => v < lo ? lo : v > hi ? hi : v;

        private static int I(int v, int lo, int hi) => v < lo ? lo : v > hi ? hi : v;

        /// <summary>
        /// A validated, independent copy: every number clamped to a safe range (NaN and infinity replaced by the default), thresholds put in order (flag, kick, ban), arrays and dictionaries copied. The engine
        /// and every detector work on such a copy, so a caller that changes its own object later cannot change a running engine, and garbage configuration cannot switch a bound off.
        /// </summary>
        public AntiCheatSettings Normalized()
        {
            var d = new AntiCheatSettings();
            var s = (AntiCheatSettings)MemberwiseClone();
            s.Mode = Mode == AntiCheatMode.Off || Mode == AntiCheatMode.Shadow || Mode == AntiCheatMode.Enforce ? Mode : AntiCheatMode.Shadow;
            s.TickRate = I(TickRate, 1, 1000);
            s.AddressSalt = AddressSalt ?? "";

            s.ExpectedConcurrentPlayers = I(ExpectedConcurrentPlayers, 0, 1_000_000);
            s.MaxEventAmount = L(MaxEventAmount, 1, long.MaxValue / 4);
            s.MaxSubjects = I(MaxSubjects, 64, 200_000);
            if (s.ExpectedConcurrentPlayers > 0)
                s.MaxSubjects = I(Math.Max(s.MaxSubjects, (int)Math.Min(200_000L, 2L * s.ExpectedConcurrentPlayers)), 64, 200_000);
            s.Shards = I(Shards, 1, 64);
            s.EvidenceRecordsPerSubject = I(EvidenceRecordsPerSubject, 1, 64);
            s.EvidenceBytesPerSubject = I(EvidenceBytesPerSubject, 1024, 262_144);
            s.EvidenceLineMaxChars = I(EvidenceLineMaxChars, 640, 16_384);
            s.EvidenceDetailMaxChars = I(EvidenceDetailMaxChars, 32, 1024);
            s.EvidenceCoalesceMs = L(EvidenceCoalesceMs, 0, 3_600_000);
            s.EvidenceLinesPerSecond = D(EvidenceLinesPerSecond, 0.1, 10_000, d.EvidenceLinesPerSecond);
            s.LogLinesPerMinute = I(LogLinesPerMinute, 1, 100_000);

            const double minHalf = 10, maxHalf = 30 * 86400.0;
            s.InvalidHalfLifeSeconds = D(InvalidHalfLifeSeconds, minHalf, maxHalf, d.InvalidHalfLifeSeconds);
            s.CadenceHalfLifeSeconds = D(CadenceHalfLifeSeconds, minHalf, maxHalf, d.CadenceHalfLifeSeconds);
            s.ViewHalfLifeSeconds = D(ViewHalfLifeSeconds, minHalf, maxHalf, d.ViewHalfLifeSeconds);
            s.AimHalfLifeSeconds = D(AimHalfLifeSeconds, minHalf, maxHalf, d.AimHalfLifeSeconds);
            s.LedgerHalfLifeSeconds = D(LedgerHalfLifeSeconds, minHalf, maxHalf, d.LedgerHalfLifeSeconds);
            s.MuleHalfLifeSeconds = D(MuleHalfLifeSeconds, minHalf, maxHalf, d.MuleHalfLifeSeconds);

            s.ImpossibleWeight = D(ImpossibleWeight, 0.0, 1000, d.ImpossibleWeight);
            s.PossibleWeight = D(PossibleWeight, 0.0, 1000, d.PossibleWeight);
            s.InvalidFlagScore = D(InvalidFlagScore, 0.5, 1_000_000, d.InvalidFlagScore);
            s.InvalidKickScore = D(InvalidKickScore, s.InvalidFlagScore, 1_000_000, d.InvalidKickScore);
            s.InvalidBanScore = D(InvalidBanScore, s.InvalidKickScore, 1_000_000, d.InvalidBanScore);
            // the lag-tolerant tier must never be able to flag alone
            s.PossibleScoreCap = D(PossibleScoreCap, 0.0, s.InvalidFlagScore * 0.9, d.PossibleScoreCap);
            s.InvalidMaxPointsPerMinute = D(InvalidMaxPointsPerMinute, 0.1, 1_000_000, d.InvalidMaxPointsPerMinute);

            s.CadenceBurstAllowanceTicks = I(CadenceBurstAllowanceTicks, 0, 100_000);
            s.CadenceMaxBankTicks = I(CadenceMaxBankTicks, s.CadenceBurstAllowanceTicks, 1_000_000);
            s.CadenceDebtLimitTicks = I(CadenceDebtLimitTicks, 1, 100_000);
            s.CadenceMaxMovesPerTick = I(CadenceMaxMovesPerTick, 1, 100_000);
            s.CadenceRateWindowMs = L(CadenceRateWindowMs, 100, 60_000);
            s.CadenceRateFactor = D(CadenceRateFactor, 1.0, 100, d.CadenceRateFactor);
            s.CadenceRateSustainWindows = I(CadenceRateSustainWindows, 1, 1000);
            s.CadenceTickDriftTolerance = D(CadenceTickDriftTolerance, 0.01, 1.0, d.CadenceTickDriftTolerance);
            s.CadenceQueueDepthLimit = I(CadenceQueueDepthLimit, 1, 1_000_000);
            s.CadenceQueueSustainMs = L(CadenceQueueSustainMs, 100, 3_600_000);
            s.CadenceStaleMs = L(CadenceStaleMs, 500, 3_600_000);
            s.CadenceSurplusWeight = D(CadenceSurplusWeight, 0, 1000, d.CadenceSurplusWeight);
            s.CadenceRateWeight = D(CadenceRateWeight, 0, 1000, d.CadenceRateWeight);
            s.CadenceQueueWeight = D(CadenceQueueWeight, 0, 1000, d.CadenceQueueWeight);
            s.CadenceBurstWeight = D(CadenceBurstWeight, 0, 1000, d.CadenceBurstWeight);
            s.CadenceFlagScore = D(CadenceFlagScore, 0.5, 1_000_000, d.CadenceFlagScore);
            s.CadenceMaxPointsPerMinute = D(CadenceMaxPointsPerMinute, 0.1, 1_000_000, d.CadenceMaxPointsPerMinute);

            s.ViewClaimWindow = I(ViewClaimWindow, 3, 256);
            s.ViewClaimRttFactor = D(ViewClaimRttFactor, 0.0, 10, d.ViewClaimRttFactor);
            s.ViewClaimMarginMs = D(ViewClaimMarginMs, 0.0, 10_000, d.ViewClaimMarginMs);
            s.ViewClaimSustainClaims = I(ViewClaimSustainClaims, 1, 100_000);
            s.ViewClaimAsymmetryFactor = D(ViewClaimAsymmetryFactor, 0.0, 10, d.ViewClaimAsymmetryFactor);
            s.ViewClaimMaxRttMs = D(ViewClaimMaxRttMs, 10, 60_000, d.ViewClaimMaxRttMs);
            s.ViewClaimMaxClaimMs = D(ViewClaimMaxClaimMs, 10, 60_000, d.ViewClaimMaxClaimMs);
            s.ViewClaimWeight = D(ViewClaimWeight, 0, 1000, d.ViewClaimWeight);
            s.ViewClaimReemitMs = L(ViewClaimReemitMs, 1000, 86_400_000);
            s.ViewFlagScore = D(ViewFlagScore, 0.5, 1_000_000, d.ViewFlagScore);
            s.ViewMaxPointsPerMinute = D(ViewMaxPointsPerMinute, 0.1, 1_000_000, d.ViewMaxPointsPerMinute);

            s.AimSnapDegPerSecond = D(AimSnapDegPerSecond, 10, 1_000_000, d.AimSnapDegPerSecond);
            s.AimWindow = I(AimWindow, 4, 64);
            s.AimSnapHitsToFlag = I(AimSnapHitsToFlag, 1, s.AimWindow);
            s.AimDistanceEdgesMeters = NormalizeEdges(AimDistanceEdgesMeters, d.AimDistanceEdgesMeters);
            s.AimMaxPlausibleHitRate = NormalizeRates(AimMaxPlausibleHitRate, s.AimDistanceEdgesMeters.Length + 1, d.AimMaxPlausibleHitRate);
            s.AimMinShotsPerBucket = I(AimMinShotsPerBucket, 10, 100_000);
            s.AimWilsonZ = D(AimWilsonZ, 0.0, 10, d.AimWilsonZ);
            s.AimMinReactionMs = D(AimMinReactionMs, 1, 10_000, d.AimMinReactionMs);
            s.AimFastReactionsToFlag = I(AimFastReactionsToFlag, 1, s.AimWindow);
            s.AimWeight = D(AimWeight, 0, 1000, d.AimWeight);
            s.AimReemitMs = L(AimReemitMs, 1000, 86_400_000);
            s.AimFlagScore = D(AimFlagScore, 0.5, 1_000_000, d.AimFlagScore);
            s.AimMaxPointsPerMinute = D(AimMaxPointsPerMinute, 0.1, 1_000_000, d.AimMaxPointsPerMinute);

            s.DefaultValueKind = NormalizeKind(DefaultValueKind, d.DefaultValueKind);
            s.ValueKinds = new Dictionary<string, ValueKindPolicy>(StringComparer.Ordinal);
            if (ValueKinds != null)
                foreach (KeyValuePair<string, ValueKindPolicy> kv in ValueKinds)
                {
                    if (string.IsNullOrEmpty(kv.Key) || kv.Key.Length > 48 || s.ValueKinds.Count >= 512)
                        continue;
                    s.ValueKinds[kv.Key] = NormalizeKind(kv.Value, s.DefaultValueKind);
                }
            s.ItemValueKind = NormalizeKind(ItemValueKind, d.ItemValueKind);
            var prefixes = new System.Collections.Generic.List<string>();
            if (ItemKindPrefixes != null)
                foreach (string pf in ItemKindPrefixes)
                    if (!string.IsNullOrEmpty(pf) && pf.Length <= 48 && prefixes.Count < 16)
                        prefixes.Add(pf);
            s.ItemKindPrefixes = prefixes.ToArray();
            s.MaxKindsPerSubject = I(MaxKindsPerSubject, 2, 256);
            s.LedgerGraceMs = L(LedgerGraceMs, 0, 3_600_000);
            s.LedgerRecentSentMs = L(LedgerRecentSentMs, 0, 3_600_000);
            s.LedgerDuplicateWindowMs = L(LedgerDuplicateWindowMs, 0, 60_000);
            s.LedgerResidualHalfLifeSeconds = D(LedgerResidualHalfLifeSeconds, 1, maxHalf, d.LedgerResidualHalfLifeSeconds);
            s.LedgerMajorWeight = D(LedgerMajorWeight, 0, 1_000_000, d.LedgerMajorWeight);
            s.LedgerFlagScore = D(LedgerFlagScore, 0.5, 1_000_000, d.LedgerFlagScore);
            s.LedgerKickScore = D(LedgerKickScore, s.LedgerFlagScore, 1_000_000, d.LedgerKickScore);
            s.LedgerBanScore = D(LedgerBanScore, s.LedgerKickScore, 1_000_000, d.LedgerBanScore);

            s.MuleWindowSeconds = L(MuleWindowSeconds, 60, 30L * 86400);
            s.MuleFunnelSources = I(MuleFunnelSources, 2, 1000);
            s.MuleFunnelMinUnits = D(MuleFunnelMinUnits, 0, 1e9, d.MuleFunnelMinUnits);
            s.MuleReciprocityFraction = D(MuleReciprocityFraction, 0.0, 1.0, d.MuleReciprocityFraction);
            s.MuleFunnelRelatedShare = D(MuleFunnelRelatedShare, 0.0, 1.0, d.MuleFunnelRelatedShare);
            s.MuleChainMinUnits = D(MuleChainMinUnits, 0, 1e9, d.MuleChainMinUnits);
            var institutions = new System.Collections.Generic.List<string>();
            if (MuleInstitutionPrefixes != null)
                foreach (string ip in MuleInstitutionPrefixes)
                    if (!string.IsNullOrEmpty(ip) && ip.Length <= 48 && institutions.Count < 64)
                        institutions.Add(ip);
            s.MuleInstitutionPrefixes = institutions.ToArray();
            s.MuleNewAccountSeconds = L(MuleNewAccountSeconds, 0, 3650L * 86400);
            s.MuleOnlyGiveTransfers = I(MuleOnlyGiveTransfers, 1, 1000);
            s.MuleOnlyGiveMinUnits = D(MuleOnlyGiveMinUnits, 0, 1e9, d.MuleOnlyGiveMinUnits);
            s.MuleChainDepth = I(MuleChainDepth, 3, 8);
            s.MuleChainHopSeconds = L(MuleChainHopSeconds, 1, 86400);
            s.MuleChainForwardFraction = D(MuleChainForwardFraction, 0.0, 1.0, d.MuleChainForwardFraction);
            s.MuleSameAddressBonus = D(MuleSameAddressBonus, 0, 1000, d.MuleSameAddressBonus);
            s.MuleFunnelWeight = D(MuleFunnelWeight, 0, 1000, d.MuleFunnelWeight);
            s.MuleOnlyGiveWeight = D(MuleOnlyGiveWeight, 0, 1000, d.MuleOnlyGiveWeight);
            s.MuleChainWeight = D(MuleChainWeight, 0, 1000, d.MuleChainWeight);
            s.MuleReemitSeconds = L(MuleReemitSeconds, 1, 86400);
            s.MuleFlagScore = D(MuleFlagScore, 0.5, 1_000_000, d.MuleFlagScore);
            s.MuleMaxPointsPerMinute = D(MuleMaxPointsPerMinute, 0.1, 1_000_000, d.MuleMaxPointsPerMinute);
            s.MaxPeersPerSubject = I(MaxPeersPerSubject, 2, 64);
            s.MaxMuleNodes = I(MaxMuleNodes, 64, 200_000);
            if (s.ExpectedConcurrentPlayers > 0)
                s.MaxMuleNodes = I(Math.Max(s.MaxMuleNodes, (int)Math.Min(200_000L, 2L * s.ExpectedConcurrentPlayers)), 64, 200_000);

            s.MaxAutomaticAction = MaxAutomaticAction >= AntiCheatAction.None && MaxAutomaticAction <= AntiCheatAction.TempBan ? MaxAutomaticAction : AntiCheatAction.Flag;
            s.TempBanDurationMs = L(TempBanDurationMs, 60_000, 7L * 86_400_000);
            s.EscalationWindowMs = L(EscalationWindowMs, 60_000, 30L * 86_400_000);
            s.FlagCooldownMs = L(FlagCooldownMs, 0, 7L * 86_400_000);
            s.KickCooldownMs = L(KickCooldownMs, 0, 7L * 86_400_000);
            s.BanCooldownMs = L(BanCooldownMs, 0, 30L * 86_400_000);
            s.SubjectActionCooldownMs = L(SubjectActionCooldownMs, 0, 7L * 86_400_000);
            s.MaxAutoBansPerHour = I(MaxAutoBansPerHour, 0, 100_000);
            s.MaxAutoKicksPerHour = I(MaxAutoKicksPerHour, 0, 100_000);
            s.StrongKickFactor = D(StrongKickFactor, 1.0, 100, d.StrongKickFactor);
            s.BreakerCooldownMs = L(BreakerCooldownMs, 1000, 7L * 86_400_000);

            s.NodeMaxAutoBansPerHour = I(NodeMaxAutoBansPerHour, 0, 100_000);
            s.NodeMaxAutoKicksPerHour = I(NodeMaxAutoKicksPerHour, 0, 100_000);
            s.NodeTripCooldownMs = L(NodeTripCooldownMs, 1000, 7L * 86_400_000);
            s.NodeEventsPerSecond = D(NodeEventsPerSecond, 1, 1_000_000, d.NodeEventsPerSecond);
            s.NodeLedgerEventsPerSecond = D(NodeLedgerEventsPerSecond, 1, 1_000_000, d.NodeLedgerEventsPerSecond);
            s.MaxNodes = I(MaxNodes, 4, 10_000);
            return s;
        }

        private static ValueKindPolicy NormalizeKind(ValueKindPolicy p, ValueKindPolicy fallback)
        {
            ValueKindPolicy src = p ?? fallback ?? new ValueKindPolicy();
            var r = new ValueKindPolicy
            {
                Tolerance = L(src.Tolerance, 0, long.MaxValue / 4),
                FlagAmount = L(src.FlagAmount, 1, long.MaxValue / 4),
            };
            r.HighConfidenceAmount = L(src.HighConfidenceAmount, r.FlagAmount, long.MaxValue / 4);
            return r;
        }

        private static double[] NormalizeEdges(double[] edges, double[] fallback)
        {
            if (edges == null || edges.Length == 0 || edges.Length > 8)
                return (double[])fallback.Clone();
            var r = new double[edges.Length];
            double last = 0;
            for (int i = 0; i < edges.Length; i++)
            {
                double v = edges[i];
                if (double.IsNaN(v) || double.IsInfinity(v) || v <= last)
                    return (double[])fallback.Clone(); // edges must ascend: one bad value discards the lot rather than invent a half-right set
                r[i] = v;
                last = v;
            }
            return r;
        }

        private static double[] NormalizeRates(double[] rates, int buckets, double[] fallback)
        {
            var r = new double[buckets];
            for (int i = 0; i < buckets; i++)
            {
                double v = rates != null && i < rates.Length ? rates[i] : (i < fallback.Length ? fallback[i] : 0.9);
                r[i] = D(v, 0.05, 1.0, 0.9);
            }
            return r;
        }

        /// <summary>The policy of one kind of value (the override, or the default).</summary>
        public ValueKindPolicy KindPolicy(string kind)
        {
            if (kind != null && ValueKinds != null && ValueKinds.TryGetValue(kind, out ValueKindPolicy p) && p != null)
                return p;
            if (kind != null && ItemKindPrefixes != null && ItemValueKind != null)
            {
                for (int i = 0; i < ItemKindPrefixes.Length; i++)
                {
                    string prefix = ItemKindPrefixes[i];
                    if (!string.IsNullOrEmpty(prefix) && kind.StartsWith(prefix, StringComparison.Ordinal))
                        return ItemValueKind;
                }
            }
            return DefaultValueKind ?? new ValueKindPolicy();
        }

        /// <summary>Problems a human should look at before trusting this configuration (not an exhaustive validation: <see cref="Normalized"/> repairs the numbers, this reports what it had to repair or what is suspicious).</summary>
        public List<string> Validate()
        {
            var problems = new List<string>();
            AntiCheatSettings n = Normalized();
            foreach (FieldInfo f in typeof(AntiCheatSettings).GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                Type t = f.FieldType;
                if (t != typeof(double) && t != typeof(int) && t != typeof(long))
                    continue;
                object a = f.GetValue(this);
                object b = f.GetValue(n);
                if (!Equals(a, b))
                    problems.Add(f.Name + " = " + Convert.ToString(a, CultureInfo.InvariantCulture) + " is out of range; it would be used as " + Convert.ToString(b, CultureInfo.InvariantCulture));
            }
            if (Mode == AntiCheatMode.Enforce)
                problems.Add("Mode is Enforce: no threshold here has been calibrated (every Placeholder is a guess). Run Shadow first.");
            if (InvalidKickScore < InvalidFlagScore || InvalidBanScore < InvalidKickScore)
                problems.Add("InvalidFlagScore <= InvalidKickScore <= InvalidBanScore is required.");
            return problems;
        }

        /// <summary>Every tunable number with its value, its kind (PLACEHOLDER, DESIGN, LIMIT) and its note: what an operator's doctor printout shows, so nobody mistakes a guess for a measurement.</summary>
        public List<string> Describe()
        {
            var lines = new List<string>();
            try
            {
                AntiCheatSettings n = Normalized();
                foreach (FieldInfo f in typeof(AntiCheatSettings).GetFields(BindingFlags.Public | BindingFlags.Instance))
                {
                    object[] attrs = f.GetCustomAttributes(typeof(TunableAttribute), false);
                    if (attrs.Length == 0)
                        continue;
                    var a = (TunableAttribute)attrs[0];
                    string tag = a.Kind == TunableKind.Placeholder ? "PLACEHOLDER" : a.Kind == TunableKind.FromDesign ? "DESIGN" : "LIMIT";
                    lines.Add(f.Name + " = " + FormatValue(f.GetValue(n)) + "  [" + tag + "] " + a.Note);
                }
                // the per-kind value thresholds live in a nested object: they are the only numbers that can ever ban for a ledger signal, so they must show up in the printout too
                DescribeKind(lines, "DefaultValueKind", n.DefaultValueKind);
                DescribeKind(lines, "ItemValueKind", n.ItemValueKind);
                int listed = 0;
                var names = new List<string>(n.ValueKinds.Keys);
                names.Sort(StringComparer.Ordinal);
                foreach (string kind in names)
                {
                    if (listed++ >= 32)
                    {
                        lines.Add("ValueKinds: " + (names.Count - 32).ToString(CultureInfo.InvariantCulture) + " more kind(s) not listed");
                        break;
                    }
                    DescribeKind(lines, "ValueKinds[" + kind + "]", n.ValueKinds[kind]);
                }
            }
            catch (Exception)
            {
                // reflection can be restricted (stripped IL2CPP builds): the printout is a convenience
            }
            return lines;
        }

        private static void DescribeKind(List<string> lines, string label, ValueKindPolicy p)
        {
            foreach (FieldInfo f in typeof(ValueKindPolicy).GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                object[] attrs = f.GetCustomAttributes(typeof(TunableAttribute), false);
                if (attrs.Length == 0)
                    continue;
                var a = (TunableAttribute)attrs[0];
                string tag = a.Kind == TunableKind.Placeholder ? "PLACEHOLDER" : a.Kind == TunableKind.FromDesign ? "DESIGN" : "LIMIT";
                lines.Add(label + "." + f.Name + " = " + FormatValue(f.GetValue(p)) + "  [" + tag + "] " + a.Note);
            }
        }

        private static string FormatValue(object v)
        {
            var arr = v as double[];
            if (arr != null)
            {
                var sb = new StringBuilder("{");
                for (int i = 0; i < arr.Length; i++)
                {
                    if (i > 0)
                        sb.Append(", ");
                    sb.Append(arr[i].ToString("0.###", CultureInfo.InvariantCulture));
                }
                return sb.Append('}').ToString();
            }
            if (v is double dv)
                return dv.ToString("0.###", CultureInfo.InvariantCulture);
            return Convert.ToString(v, CultureInfo.InvariantCulture) ?? "";
        }
    }
}
