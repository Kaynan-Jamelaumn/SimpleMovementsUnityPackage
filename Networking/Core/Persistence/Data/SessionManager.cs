using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

// The test seam of the session layer (SessionMutations) is INTERNAL: production code cannot reach it (a stray assignment could not switch off parking or adoption), the test assemblies can.
// "Tests" is the container harness's test assembly, "Assembly-CSharp-Editor" the Unity editor's (the package has no assembly definitions).
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Tests")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Assembly-CSharp-Editor")]

namespace GameNet.Persistence
{
    public sealed class PersistenceOptions
    {
        /// <summary>How long a lease lives without being renewed (every save renews it). A host that cannot renew for this long must assume it lost its characters.</summary>
        public long LeaseTtlMs = 45_000;
        /// <summary>How long a hand-off ticket lives (a hand-off between realms of one process).</summary>
        public long TransferTtlMs = 60_000;
        /// <summary>How long the ticket of a REDIRECT (the player leaves this server to reconnect to another) lives: connect + handshake + scene load, not a minute. A lost redirect freezes a player this long.</summary>
        public long RedirectTtlMs = 20_000;
        /// <summary>Idle sessions renew their lease this often.</summary>
        public long RenewIntervalMs = 15_000;
        /// <summary>Pending logouts and trades that could not be stored are tried again this often (the first time; repeated failures back off, see <see cref="BackoffMaxMs"/>).</summary>
        public long RetryIntervalMs = 2_000;
        /// <summary>
        /// A session whose lease was last confirmed longer ago than this (monotonic time, counted from before the request was sent) is DOUBTFUL: another server may already hold the character, so the
        /// game freezes the player. 0 = 80% of <see cref="LeaseTtlMs"/>. Must leave at least <see cref="EffectiveDriftAllowanceMs"/> before the lease runs out.
        /// </summary>
        public long FreezeThresholdMs;
        /// <summary>The margin for two clocks of different rates (a node's monotonic clock against the hub's) between the freeze and the expiry. 0 = 1% of the lease, at least 100 ms.</summary>
        public long DriftAllowanceMs;
        /// <summary>A session parked for a redirect gives up on its own (takes the character back) this long AFTER its ticket's time to live is over: it never aborts earlier, because the destination arbitrates in the database.</summary>
        public long ParkedGraceMs = 5_000;
        /// <summary>The longest a repeated failure is backed off.</summary>
        public long BackoffMaxMs = 30_000;
        /// <summary>A logout that is refused with a version conflict this many times is given up (the session is lost and an alarm is raised): something else writes this character.</summary>
        public int MaxCloseConflicts = 5;
        /// <summary>The hard deadline of a value-moving commit (trade, drop, deposit, sale).</summary>
        public long ValueMoveDeadlineMs = 1_500;
        /// <summary>
        /// A circuit breaker for value moves: after this many value moves in a row whose answer missed the deadline (the database is hanging, not refusing) every further value move is refused AT ONCE for
        /// <see cref="ValueMoveBreakerMs"/>, so a hung database costs the main thread one deadline per breaker period instead of one per request. 0 = no breaker.
        /// </summary>
        public int ValueMoveBreakerMisses = 3;
        /// <summary>How long the circuit breaker of value moves stays open (monotonic time).</summary>
        public long ValueMoveBreakerMs = 5_000;
        /// <summary>How long a caller that waits for a barrier (Settle, BeginTransfer, Close) waits when a pool does the work. Inline execution waits for as long as the work takes.</summary>
        public long BarrierWaitMs = 1_500;
        /// <summary>How long a group job (a trade) waits to take the cells of its characters before it gives up with "busy" (in real time).</summary>
        public long GroupAcquireMs = 1_500;

        public long EffectiveFreezeThresholdMs => FreezeThresholdMs > 0 ? FreezeThresholdMs : LeaseTtlMs * 8 / 10;

        public long EffectiveDriftAllowanceMs => DriftAllowanceMs > 0 ? DriftAllowanceMs : Math.Max(100, LeaseTtlMs / 100);

        /// <summary>
        /// What is wrong with these settings (empty = fine): the timing relations the lease protocol depends on (DESIGN2 4.8). The most important one: the node must stop acting on a character
        /// (the freeze threshold) a drift allowance BEFORE the database lets another node take it (the lease's time to live), or two nodes can play one character.
        /// </summary>
        public List<string> Validate()
        {
            var problems = new List<string>();
            if (LeaseTtlMs <= 0) problems.Add("the lease time to live must be positive");
            if (TransferTtlMs <= 0) problems.Add("the transfer time to live must be positive");
            if (RedirectTtlMs <= 0) problems.Add("the redirect time to live must be positive");
            if (RenewIntervalMs <= 0) problems.Add("the renew interval must be positive");
            if (RetryIntervalMs <= 0) problems.Add("the retry interval must be positive");
            if (ParkedGraceMs < 0) problems.Add("the parked grace must not be negative");
            if (BackoffMaxMs < RetryIntervalMs) problems.Add("the longest back-off must not be shorter than the retry interval");
            if (MaxCloseConflicts < 1) problems.Add("a logout needs at least one conflict to give up on");
            if (problems.Count > 0)
                return problems;
            if (EffectiveFreezeThresholdMs + EffectiveDriftAllowanceMs > LeaseTtlMs)
                problems.Add($"the freeze threshold ({EffectiveFreezeThresholdMs} ms) plus the drift allowance ({EffectiveDriftAllowanceMs} ms) must not exceed the lease time to live ({LeaseTtlMs} ms): the node would keep playing a character the database may already have given to another node");
            if (RenewIntervalMs * 3 > LeaseTtlMs)
                problems.Add($"the lease ({LeaseTtlMs} ms) must be at least three renew intervals ({RenewIntervalMs} ms): one lost renewal must not cost the lease");
            if (RenewIntervalMs >= EffectiveFreezeThresholdMs)
                problems.Add($"the renew interval ({RenewIntervalMs} ms) must be shorter than the freeze threshold ({EffectiveFreezeThresholdMs} ms), or an idle player would freeze between two renewals");
            return problems;
        }
    }

    public enum SessionState
    {
        /// <summary>The host plays the character and may save it.</summary>
        Active,
        /// <summary>Handed off: nothing may be written until the destination took it (or the hand-off is aborted).</summary>
        InTransit,
        /// <summary>The player is gone; the final state is waiting to be stored.</summary>
        Closing,
        Closed,
        /// <summary>Another host has the character now (or the database says this one never should have): stop acting on it.</summary>
        Lost,
        /// <summary>
        /// The player left this server to redeem a REDIRECT ticket at another one (a disconnect IS a redirect). The session keeps its Begin state and waits for the hub to say how the hand-off ended
        /// (<see cref="SessionManager.TransferResolved"/>); on its own it gives up only after the ticket's time to live plus a grace. It is never renewed and never retried.
        /// </summary>
        Parked,
    }

    /// <summary>How the hub says a redirect ended.</summary>
    public enum TransferResolution
    {
        /// <summary>The destination took the character: this server forgets the session without touching the database.</summary>
        Accepted,
        /// <summary>The hub gave the redirect up: this server takes the character back (and releases it when the player is gone).</summary>
        Aborted,
        /// <summary>The ticket ran out unredeemed: as <see cref="Aborted"/>.</summary>
        Expired,
    }

    /// <summary>One character played by this server, with the lease it plays it under.</summary>
    public sealed class LiveCharacter
    {
        public string CharacterId = "";
        public string AccountId = "";
        public string Name = "";
        public HostRef Host;
        public LeaseToken Token;
        public string TransferId = "";
        public string LostReason = "";
        /// <summary>The game's object for this session (the player).</summary>
        public object Tag;

        private long version;
        private int state;
        private long confirmedMs;
        private long lastSaveMs;
        private long lostAtMs;

        public long Version
        {
            get => Interlocked.Read(ref version);
            set => Interlocked.Exchange(ref version, value);
        }

        public SessionState State
        {
            get => (SessionState)Volatile.Read(ref state);
            set => Volatile.Write(ref state, (int)value);
        }

        /// <summary>
        /// MONOTONIC time (the manager's <see cref="IMonotonicClock"/>) of the last answer from the database that proves authority (a save, a renewal, an accept), counted from the moment the
        /// request was SENT, not from when the answer arrived: the database's expiry is at least that time plus the lease, however long the answer took.
        /// </summary>
        public long ConfirmedMs
        {
            get => Interlocked.Read(ref confirmedMs);
            set => Interlocked.Exchange(ref confirmedMs, value);
        }

        /// <summary>Monotonic time of the last stored change (same basis as <see cref="ConfirmedMs"/>).</summary>
        public long LastSaveMs
        {
            get => Interlocked.Read(ref lastSaveMs);
            set => Interlocked.Exchange(ref lastSaveMs, value);
        }

        /// <summary>Monotonic time the session was lost (0 = it was not): what a watchdog measures "lost for more than 2 s" with.</summary>
        public long LostAtMs
        {
            get => Interlocked.Read(ref lostAtMs);
            internal set => Interlocked.Exchange(ref lostAtMs, value);
        }

        internal readonly Dictionary<string, string> LastSaved = new Dictionary<string, string>(StringComparer.Ordinal);
        internal SessionCell Cell;
        internal string PendingNonce;
        internal SaveSet PendingSet;
        internal TransferPending PendingTransfer;
        internal TogetherGroup Group;
        internal Dictionary<string, string> ClosingSections;
        internal long NextRetryMs;
        internal int Refusals;
        internal int CloseConflicts;
        /// <summary>The writes sent whose outcome is not known for sure (at most <see cref="SessionManager.RecentNonces"/>): all based on <see cref="Version"/>, at most one of them can have landed.</summary>
        internal readonly List<SentWrite> Unconfirmed = new List<SentWrite>();
        // a hand-off that is a redirect (the player leaves this server)
        internal bool TransferRedirect;
        internal long TransferTtlMs;
        internal long ParkedDeadlineMs;
        internal long TransferBeganMs;
        // the coalescing save slot (pool mode)
        internal readonly object SlotLock = new object();
        internal Dictionary<string, string> SlotSections;
        internal bool SlotForce;
        internal bool SlotQueued;
        internal int MaintenanceQueued;
        internal bool LostNotified;
        /// <summary>The id of a value move of this character whose end is not known yet: while it is set, no capture of the game may be written (it contains the move's effect, which may have to be reverted).</summary>
        internal volatile string EscrowMoveId;
        /// <summary>
        /// The game was told "unknown" about a value move of this character and has not acted on its end yet. Set and cleared on the game's own thread, where captures are taken: a capture taken meanwhile holds the
        /// move's effect and must never be written, however late the job that would write it runs (<see cref="EscrowMoveId"/> may be cleared by then).
        /// </summary>
        internal bool AnswerOpen;
        /// <summary>An AbortTransfer was sent and its answer lost: it may have happened.</summary>
        internal bool AbortUnknown;

        /// <summary>
        /// Characters whose states changed TOGETHER in memory (a trade) and whose one atomic commit has not been stored yet: none of them
        /// may be saved on its own until it is, or a crash between their saves would leave the traded item with both (or neither).
        /// </summary>
        internal sealed class TogetherGroup
        {
            public List<LiveCharacter> Members;
            public List<SaveSet> Sets;
            /// <summary>The version each member was at when the commit was sent: a member still at it was not written.</summary>
            public List<long> BaseVersions = new List<long>();
            public string Nonce;
            /// <summary>The last attempt may or may not have been stored.</summary>
            public bool Unknown;
            /// <summary>A value move (effect-after-ack): it is never sent again after it was found not stored, the caller reverts instead.</summary>
            public bool IsValueMove;
            public string MoveId = "";
            /// <summary>
            /// The nonce of the FENCE write that makes "this value move was not stored" final (see SessionManager.SettleMoveGroup): an empty write at each member's base version. Kept so that a fence whose
            /// answer was lost is recognised for what it is when the record is read again.
            /// </summary>
            public string FenceNonce;
            public long FenceSentAt;
            public int Retrying;
            /// <summary>Monotonic time captured before the commit was sent (see <see cref="SentWrite.SentAt"/>).</summary>
            public long SentAt;
        }

        /// <summary>A hand-off whose outcome is not known yet.</summary>
        internal sealed class TransferPending
        {
            public string Nonce;
            public SaveSet Set;
            public HostRef Dest;
            public bool Redirect;
            public long TtlMs;
        }

        /// <summary>A write that was sent and may or may not be stored.</summary>
        internal sealed class SentWrite
        {
            public string Nonce;
            public SaveSet Set;
            public long BaseVersion;
            public TransferPending Transfer;
            /// <summary>Monotonic time captured before the request was sent: a late landing write extended the lease at some moment after this, never before.</summary>
            public long SentAt;
        }

        public bool IsUsable => State == SessionState.Active;

        /// <summary>The text of a section as last stored (null when it has none).</summary>
        public string SavedSection(string name)
        {
            if (name == null)
                return null;
            lock (LastSaved)
                return LastSaved.TryGetValue(name, out string text) ? text : null;
        }

        /// <summary>A trade of this character is waiting to be stored (it cannot be saved alone until it is).</summary>
        public bool HasUnsettledTrade => Group != null;

        /// <summary>The session is lost (level-triggered: stays true however the loss event was handled).</summary>
        public bool IsLost => State == SessionState.Lost;

        public override string ToString() => $"{Name} ({CharacterId}) {State} v{Version} {Token}";
    }

    public sealed class OpenResult
    {
        public DbStatus Status;
        public string Message = "";
        public LiveCharacter Session;
        /// <summary>The character as committed (sections as last saved).</summary>
        public CharacterRecord Record;
        /// <summary>The character is held by a session of THIS process (a second login: the caller decides which one to keep).</summary>
        public bool HeldHere;
        /// <summary>The lease that was void and was replaced (the previous holder crashed).</summary>
        public string Voided;

        public bool IsOk => Status == DbStatus.Ok;
    }

    public sealed class SaveOutcome
    {
        public DbStatus Status;
        public string Message = "";
        public long Version;
        /// <summary>Something was written (false: nothing had changed).</summary>
        public bool Wrote;
        public int SectionsWritten;
        /// <summary>
        /// The work was handed to the session's mailbox and has not run (or not finished) yet: <see cref="Status"/> is Ok only in the sense that nothing has failed. The result arrives as
        /// <see cref="SessionManager.SaveCompleted"/>; <see cref="SessionManager.Flush"/> waits for it.
        /// </summary>
        public bool Queued;
        internal bool NeedsGroup;

        public bool IsOk => Status == DbStatus.Ok;

        public static SaveOutcome Fail(DbStatus status, string message) => new SaveOutcome { Status = status, Message = message ?? "" };
    }

    public sealed class TransferOutcome
    {
        public DbStatus Status;
        public string Message = "";
        public TransferTicket Ticket;
        /// <summary>The work started and the caller stopped waiting: whether it happened is known from the session's state later.</summary>
        public bool InProgress;
        internal bool NeedsGroup;
        public bool IsOk => Status == DbStatus.Ok;
    }

    /// <summary>What a reconnecting client or the hub learns about a hand-off this server began.</summary>
    public sealed class TransferStatusInfo
    {
        public bool Known;
        public string TransferId = "";
        public string CharacterId = "";
        public SessionState State;
        public bool Redirect;
        /// <summary>For a parked session: how long (monotonic) until it gives up on its own; 0 when it is not parked.</summary>
        public long RemainingMs;
    }

    /// <summary>The answer to <see cref="SessionManager.TransferResolved"/>.</summary>
    public sealed class TransferResolveResult
    {
        public bool Found;
        public DbStatus Status;
        public string Message = "";
        /// <summary>The session after the call (null when nothing was found).</summary>
        public LiveCharacter Session;
        public bool IsOk => Found && Status == DbStatus.Ok;
    }

    /// <summary>Counters for the monitor and the load tests.</summary>
    public sealed class PersistenceStats
    {
        public long Saves;
        public long SavesSkipped;
        public long SaveFailures;
        public long Fenced;
        public long Conflicts;
        public long Unavailable;
        public long Reconciled;
        public long Transfers;
        public long AtomicSaves;
        public long GroupsFailed;
        public long BytesWritten;
        public double TotalSaveMs;
        public double LastSaveMs;
        public double MaxSaveMs;
        /// <summary>Redirects whose player left while the ticket was out: the session was parked instead of aborting the hand-off.</summary>
        public long Parked;
        public long Detached;
        /// <summary>A conflict that turned out to be one of this session's own unanswered writes landing late: adopted.</summary>
        public long Adopted;
        /// <summary>Alarms raised (two writers on one character, a logout that cannot be stored, a job that threw).</summary>
        public long Alarms;
        public long EventFaults;
        public long QueuedSaves;
        public long CoalescedSaves;
        public long GroupBusy;
        public long ValueMoves;
        public long ValueMovesUnknown;
        /// <summary>Times the circuit breaker of value moves opened (a hung database).</summary>
        public long ValueMoveBreakerTrips;
        public long Faults;
        public double AverageSaveMs => Saves + AtomicSaves > 0 ? TotalSaveMs / (Saves + AtomicSaves) : 0.0;

        public PersistenceStats Copy() => (PersistenceStats)MemberwiseClone();
    }

    /// <summary>The realm names the game uses in leases.</summary>
    public static class RealmIds
    {
        public const string City = "city";
        public const string World = "world";
        public static string Dungeon(string runId) => "dungeon:" + runId;
    }

    /// <summary>
    /// TEST SEAM. Each flag re-introduces ONE known defect into the session layer so that the test suite can prove it would notice it (a mutation test: the mutant must be caught by a named test).
    /// Never set in production.
    /// </summary>
    [Flags]
    internal enum SessionMutations
    {
        None = 0,
        /// <summary>Close() on a parked redirect takes the character back and releases it (the original defect, experiment E1).</summary>
        CloseAbortsParkedRedirect = 1,
        /// <summary>ConfirmedMs is stamped when the answer arrives instead of before the request was sent (experiment E4).</summary>
        ConfirmAfterAnswer = 2,
        /// <summary>A conflict is never explained by the session's own unanswered writes (experiment E5).</summary>
        NoConflictAdoption = 4,
        /// <summary>A parked session gives up at the start of the ticket's life instead of after its end plus the grace.</summary>
        ParkedAbortsEarly = 8,
        /// <summary>A hard-deadline commit that timed out reports "not committed" although it may be stored (the caller would then revert and the effect could be released twice or lost).</summary>
        TimeoutIsNotCommitted = 16,
    }

    /// <summary>
    /// What a game server does with the database, in one place: it opens characters (taking their leases), saves them (only what
    /// changed), hands them over between realms, saves several at once (trades), closes them - and does all of it so that nothing is
    /// lost, repeated or played twice, even when the database does not answer.
    /// <list type="bullet">
    /// <item><b>Unanswered writes are looked up, never guessed.</b> If the database fails while a write is being committed, the
    /// session remembers the write's nonce; before anything else is written it reads the character and finds out whether that write
    /// is there (then it is counted as done) or not (then it is sent again with the next save). A write that was sent and answered with a conflict is looked up the same way:
    /// when it is one of the session's own last eight unanswered writes landing late it is adopted; when the lease is still this session's and the version is unexplained, two writers exist: the
    /// session is lost and an alarm is raised, never a loop.</item>
    /// <item><b>A trade never splits.</b> The characters of a trade are stored in one transaction. While that has not been stored, none of
    /// them is saved on its own. If it can never be stored (one of them was taken by another host), ALL of them are lost to this server -
    /// the game drops their in-memory state and loads them again - because a state that was never stored must not survive for either.</item>
    /// <item><b>Effect after acknowledgement.</b> <see cref="CommitValueMove"/> (see <see cref="ValueMove"/>) is the commit a drop, a deposit, a sale and a trade release their effect after.</item>
    /// <item><b>Only changes are written</b> (section by section), and a save with nothing to say is only a lease renewal.</item>
    /// <item><b>A fenced session is over.</b> When the database says another host has the character, the session is <see cref="SessionState.Lost"/>
    /// and <see cref="SessionLost"/> is raised once: the game must stop the player (never keep playing a character it no longer owns). The state stays readable
    /// (<see cref="LiveCharacter.IsLost"/>), so a check every frame still sees a loss whose event was swallowed.</item>
    /// <item><b>A logout is never dropped.</b> If the final save cannot be stored (the database is down), the session keeps its last state and
    /// <see cref="Pump"/> tries again (backing off) until it is stored.</item>
    /// <item><b>A redirect is never aborted by its own player leaving.</b> Closing a session whose redirect ticket is out PARKS it; the hub resolves the hand-off.</item>
    /// <item><b>Time.</b> Intervals (renewals, retries, the freeze, parked deadlines) are measured on an <see cref="IMonotonicClock"/>, confirmations from before the request was sent. The wall clock only fills the
    /// <c>nowMs</c> parameters of the database calls (providers keep them for virtual-time tests; in a cluster the hub ignores them).</item>
    /// <item><b>One cell per character.</b> Everything that changes a session, and every database call made for it, runs in its serial cell (see <see cref="ISessionExecutor"/>). With the default inline executor
    /// the calling thread runs the cell at once and every call returns its real outcome (Stage 1). With a pool, saves are queued in a coalescing slot (the latest capture wins) and barrier calls wait behind them.
    /// Events are queued and raised from <see cref="Pump"/> (inline: when the call returns), on the caller's thread, never on a thread this class owns.</item>
    /// </list>
    /// </summary>
    public sealed partial class SessionManager
    {
        /// <summary>How many of its latest unanswered writes a session remembers to recognise a late landing.</summary>
        public const int RecentNonces = 8;

        private readonly INodeDatabase db;
        private readonly IClock clock;
        private readonly IMonotonicClock mono;
        private readonly PersistenceOptions options;
        private readonly ISessionExecutor exec;
        private readonly HostIdentity host;
        private readonly object gate = new object();
        private readonly Dictionary<string, LiveCharacter> sessions = new Dictionary<string, LiveCharacter>(StringComparer.Ordinal);
        private readonly Dictionary<string, LiveCharacter> transfers = new Dictionary<string, LiveCharacter>(StringComparer.Ordinal);
        private readonly HashSet<string> opening = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> pendingAcquires = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly PersistenceStats stats = new PersistenceStats();
        private readonly object eventGate = new object();
        private readonly Queue<Action> events = new Queue<Action>();
        [ThreadStatic] private static bool flushing;

        public string ServerId => host.ServerId;
        public long Generation => host.Generation;
        /// <summary>This process: its server id, generation and incarnation.</summary>
        public HostIdentity Host => host;
        public INodeDatabase Database => db;
        public PersistenceOptions Options => options;
        public IMonotonicClock MonotonicClock => mono;
        public ISessionExecutor Executor => exec;

        /// <summary>TEST SEAM (see <see cref="SessionMutations"/>); internal: only the test assemblies can set it.</summary>
        internal SessionMutations Mutations { get; set; }

        /// <summary>A session lost its character to another host (raised once per session, from <see cref="Pump"/> or, inline, when the call returns).</summary>
        public event Action<LiveCharacter> SessionLost;

        /// <summary>A queued save finished (pool mode): the session and how it ended.</summary>
        public event Action<LiveCharacter, SaveOutcome> SaveCompleted;

        /// <summary>The hub's resolution of a redirect was applied to a session (it is detached, or took the character back).</summary>
        public event Action<LiveCharacter, TransferResolution> TransferSettled;

        /// <summary>Something is wrong that a person must look at (two writers on one character, a logout that cannot be stored, a job that threw).</summary>
        public event Action<LiveCharacter, string> Alarm;

        /// <summary>An unknown value move was decided (see <see cref="ValueMoveOutcome"/>): the move id and how it ended.</summary>
        public event Action<string, ValueMoveEnd> ValueMoveSettled;

        /// <summary>Notes for the log (raised like the events: never on a thread this class owns).</summary>
        public Action<string> Log;

        /// <summary>
        /// Single-process mode: this manager registers its own server with the database (a new generation) and plays its characters. <paramref name="monotonic"/> null = the real monotonic clock
        /// (or, when <paramref name="clock"/> is a virtual clock, that same clock: the one virtual clock is the time). <paramref name="executor"/> null = inline.
        /// </summary>
        public SessionManager(ICharacterDatabase db, string serverId, IClock clock = null, PersistenceOptions options = null, IMonotonicClock monotonic = null, ISessionExecutor executor = null)
            : this(db, RegisterSelf(db, serverId, clock), clock, options, monotonic, executor)
        {
        }

        private SessionManager(INodeDatabase db, HostIdentity host, IClock clock, PersistenceOptions options, IMonotonicClock monotonic, ISessionExecutor executor)
        {
            if (db == null) throw new ArgumentNullException(nameof(db));
            if (host == null) throw new ArgumentNullException(nameof(host));
            this.db = db;
            this.host = host;
            this.clock = clock ?? SystemClock.Instance;
            this.mono = monotonic ?? (this.clock is SystemClock ? (IMonotonicClock)StopwatchMonotonicClock.Instance : new ClockAsMonotonic(this.clock));
            this.options = options ?? new PersistenceOptions();
            List<string> problems = this.options.Validate();
            if (problems.Count > 0)
                throw new ArgumentException("The persistence options are not safe: " + string.Join("; ", problems), nameof(options));
            exec = executor ?? InlineSessionExecutor.Instance;
        }

        /// <summary>
        /// Cluster mode: the hub assigned this process its generation inside node authentication and handed it over; this manager does not register anything, it adopts the identity. A node's database
        /// handle is an <see cref="INodeDatabase"/>: it cannot reach accounts or host registration at all.
        /// </summary>
        public static SessionManager Adopt(INodeDatabase db, HostIdentity host, IClock clock = null, PersistenceOptions options = null, IMonotonicClock monotonic = null, ISessionExecutor executor = null)
            => new SessionManager(db, host, clock, options, monotonic, executor);

        private static HostIdentity RegisterSelf(ICharacterDatabase db, string serverId, IClock clock)
        {
            if (db == null) throw new ArgumentNullException(nameof(db));
            if (string.IsNullOrWhiteSpace(serverId)) throw new ArgumentException("A server id is needed.", nameof(serverId));
            long generation = db.RegisterHost(serverId, (clock ?? SystemClock.Instance).NowMs);
            return new HostIdentity(serverId, generation, Ids.New());
        }

        /// <summary>The wall clock: only ever the <c>nowMs</c> argument of a database call (the hub ignores it in a cluster).</summary>
        private long Now => clock.NowMs;

        /// <summary>The monotonic clock: every interval of this class.</summary>
        private long Mono => mono.NowMs;

        private bool Inline => exec.IsInline;

        /// <summary>True on a thread that runs a session's job or holds session cells (the place where session state may change and the database is called).</summary>
        public static bool InsideSessionCell => SessionCell.InsideAnyCell;

        // ================================================================== events and notes
        private void Emit(Action action)
        {
            lock (eventGate)
                events.Enqueue(action);
        }

        private void Note(string text)
        {
            Emit(() =>
            {
                Action<string> log = Log;
                if (log != null)
                    log(text);
            });
        }

        private void Invoke<T>(Action<T> handlers, T arg, string what)
        {
            if (handlers == null)
                return;
            foreach (Delegate d in handlers.GetInvocationList())
            {
                try { ((Action<T>)d)(arg); }
                catch (Exception e) { EventFault(what, e); }
            }
        }

        private void Invoke<T1, T2>(Action<T1, T2> handlers, T1 a, T2 b, string what)
        {
            if (handlers == null)
                return;
            foreach (Delegate d in handlers.GetInvocationList())
            {
                try { ((Action<T1, T2>)d)(a, b); }
                catch (Exception e) { EventFault(what, e); }
            }
        }

        private void EventFault(string what, Exception e)
        {
            Count(c => c.EventFaults++);
            try
            {
                Action<string> log = Log;
                if (log != null)
                    log(what + " handler failed: " + e.Message);
            }
            catch (Exception) { }
        }

        /// <summary>Raises the queued events on the calling thread. Inline mode does it when every call returns; with a pool it is <see cref="Pump"/>'s job.</summary>
        public void RaiseEvents()
        {
            if (flushing)
                return;
            flushing = true;
            try
            {
                for (int guard = 0; guard < 100_000; guard++)
                {
                    Action next;
                    lock (eventGate)
                    {
                        if (events.Count == 0)
                            break;
                        next = events.Dequeue();
                    }
                    try { next(); }
                    catch (Exception e) { EventFault("event", e); }
                }
            }
            finally
            {
                flushing = false;
            }
        }

        private T Done<T>(T result)
        {
            if (Inline)
                RaiseEvents();
            return result;
        }

        public PersistenceStats Stats
        {
            get
            {
                lock (gate)
                    return stats.Copy();
            }
        }

        private void Count(Action<PersistenceStats> change)
        {
            lock (gate)
                change(stats);
        }

        /// <summary>The session of a character that this process plays (or still holds a final save for), or null.</summary>
        public LiveCharacter Find(string characterId)
        {
            lock (gate)
                return characterId != null && sessions.TryGetValue(characterId, out LiveCharacter s) ? s : null;
        }

        public List<LiveCharacter> Sessions()
        {
            lock (gate)
                return new List<LiveCharacter>(sessions.Values);
        }

        /// <summary>Sessions that are lost and still known (level-triggered view for a check made every frame, and for a watchdog).</summary>
        public List<LiveCharacter> LostSessions()
        {
            var list = new List<LiveCharacter>();
            lock (gate)
                foreach (LiveCharacter s in sessions.Values)
                    if (s.State == SessionState.Lost)
                        list.Add(s);
            return list;
        }

        private HostRef HostFor(string realm) => new HostRef(host.ServerId, host.Generation, realm);

        private void Forget(LiveCharacter s)
        {
            lock (gate)
            {
                if (sessions.TryGetValue(s.CharacterId, out LiveCharacter cur) && ReferenceEquals(cur, s))
                    sessions.Remove(s.CharacterId);
                ForgetTransferLocked(s);
            }
        }

        private void ForgetTransferLocked(LiveCharacter s)
        {
            if (!string.IsNullOrEmpty(s.TransferId) && transfers.TryGetValue(s.TransferId, out LiveCharacter t) && ReferenceEquals(t, s))
                transfers.Remove(s.TransferId);
        }

        private void RememberTransfer(LiveCharacter s)
        {
            lock (gate)
                if (!string.IsNullOrEmpty(s.TransferId))
                    transfers[s.TransferId] = s;
        }

        // ================================================================== running jobs in cells
        private void OnCellFault(SessionCell cell, Exception error)
        {
            Count(c => c.Faults++);
            Note("a session job threw: " + error.GetType().Name + ": " + error.Message);
            var s = cell.Tag as LiveCharacter;
            if (s != null)
            {
                MarkLost(s, "an internal error stopped a job of this session (" + error.GetType().Name + ")");
                RaiseAlarm(s, "a job of the session threw: " + error.Message);
            }
        }

        private SessionCell NewCell(string key, LiveCharacter s)
        {
            var cell = new SessionCell(key, exec, OnCellFault) { Tag = s };
            return cell;
        }

        private static void NotInsideACell(string what)
        {
            if (SessionCell.InsideAnyCell)
                throw new InvalidOperationException(what + " must not be called from inside a session job (it waits for the session's cell): call it from the game's own thread.");
        }

        private long WaitMs => Inline ? -1 : options.BarrierWaitMs;

        /// <summary>Runs a job in the cell and waits for its result (up to <paramref name="waitMs"/>; negative = for ever). When the wait ends first, a job that did not start can be cancelled.</summary>
        private bool Execute<T>(SessionCell cell, Func<T> job, long waitMs, bool cancellable, out T result, out bool started)
        {
            var call = new CellCall<T>();
            cell.Post(() => call.Run(job));
            if (call.Wait(waitMs, exec))
            {
                result = call.Result;
                started = true;
                return true;
            }
            if (cancellable && call.TryCancel())
            {
                result = default(T);
                started = false;
                return false;
            }
            result = default(T);
            started = true;
            return false;
        }

        private T Run<T>(SessionCell cell, Func<T> job)
        {
            NotInsideACell("a session call");
            Execute(cell, job, -1, false, out T result, out _);
            return result;
        }

        // ================================================================== opening
        /// <summary>Takes the character for <paramref name="realm"/> of this server and loads what was committed.</summary>
        public OpenResult Open(string accountId, string characterId, string realm)
        {
            NotInsideACell(nameof(Open));
            string cid = characterId ?? "";
            lock (gate)
            {
                if (sessions.TryGetValue(cid, out LiveCharacter existing))
                    return Done(new OpenResult { Status = DbStatus.Held, HeldHere = true, Message = "this server still holds the character (" + existing.State + ")" });
                if (!opening.Add(cid))
                    return Done(new OpenResult { Status = DbStatus.Held, HeldHere = true, Message = "this server is opening the character right now" });
            }
            try
            {
                SessionCell cell = NewCell(cid, null);
                OpenResult r = Run(cell, () => OpenCore(accountId, cid, realm, cell));
                return Done(r);
            }
            finally
            {
                lock (gate)
                    opening.Remove(cid);
            }
        }

        private OpenResult OpenCore(string accountId, string characterId, string realm, SessionCell cell)
        {
            long t0 = Mono;
            DbResult<LeaseGrant> r;
            try
            {
                r = db.AcquireLease(characterId, accountId, HostFor(realm), Now, options.LeaseTtlMs);
            }
            catch (DbUnavailableException e)
            {
                Count(c => c.Unavailable++);
                if (e.OutcomeUnknown)
                    RememberAcquire(characterId, realm);
                return new OpenResult { Status = DbStatus.Unavailable, Message = e.Message };
            }
            if (!r.IsOk && r.Status == DbStatus.Held && TakeBackOwnLease(accountId, characterId, realm, out LeaseGrant own))
                r = DbResult<LeaseGrant>.Ok(own);
            if (!r.IsOk)
                return new OpenResult { Status = r.Status, Message = r.Message };
            ForgetAcquire(characterId);
            LiveCharacter s = NewSession(accountId, r.Value, cell, t0);
            if (r.Value.VoidedLease != null)
                Note($"{s.Name}: the previous lease ({r.Value.VoidedLease}) was void and was replaced.");
            return new OpenResult { Status = DbStatus.Ok, Session = s, Record = r.Value.Record, Voided = r.Value.VoidedLease };
        }

        private void RememberAcquire(string characterId, string realm)
        {
            lock (gate)
            {
                if (pendingAcquires.Count > 1024)
                    pendingAcquires.Clear(); // a marker only helps one retry; a flood of unanswered opens must not grow the table
                pendingAcquires[characterId] = realm;
            }
        }

        private void ForgetAcquire(string characterId)
        {
            lock (gate)
                pendingAcquires.Remove(characterId);
        }

        /// <summary>
        /// The answer to this process's own earlier AcquireLease was lost (the lease exists, and nobody here knows its epoch): the same server, generation and realm asking again is told Held by the
        /// database. A lease whose host is EXACTLY this process and realm, for a character this process has no session for and has an unanswered acquire marker for, can only be that one: its token is
        /// (character, host, the lease's epoch), and one renewal proves it is still valid.
        /// </summary>
        private bool TakeBackOwnLease(string accountId, string characterId, string realm, out LeaseGrant grant)
        {
            grant = null;
            string marked;
            lock (gate)
                if (!pendingAcquires.TryGetValue(characterId, out marked))
                    return false;
            ForgetAcquire(characterId);
            if (marked != realm)
                return false;
            CharacterRecord row;
            try { row = db.GetCharacter(characterId); }
            catch (DbUnavailableException) { RememberAcquire(characterId, realm); return false; }
            HostRef mine = HostFor(realm);
            if (row == null || row.AccountId != accountId || row.Lease == null || row.Lease.State != LeaseState.Active || !row.Lease.Host.Same(mine))
                return false;
            var token = new LeaseToken(characterId, row.Lease.Host.Clone(), row.Lease.Epoch);
            DbStatus st;
            try { st = db.RenewLease(token, Now, options.LeaseTtlMs); }
            catch (DbUnavailableException) { RememberAcquire(characterId, realm); return false; }
            if (st != DbStatus.Ok)
                return false;
            grant = new LeaseGrant { Token = token, Record = row };
            Note($"{row.Name}: an unanswered acquire was found to be this server's own lease (epoch {token.Epoch}) and was taken back.");
            return true;
        }

        private LiveCharacter NewSession(string accountId, LeaseGrant g, SessionCell cell, long confirmedAt)
        {
            var s = new LiveCharacter
            {
                CharacterId = g.Token.CharacterId, AccountId = accountId, Name = g.Record.Name, Host = g.Token.Host, Token = g.Token, Version = g.Record.Version,
                State = SessionState.Active, ConfirmedMs = confirmedAt, LastSaveMs = confirmedAt, Cell = cell,
            };
            cell.Tag = s;
            foreach (KeyValuePair<string, SectionData> kv in g.Record.Sections)
                s.LastSaved[kv.Key] = kv.Value.Data;
            lock (gate)
                sessions[s.CharacterId] = s;
            return s;
        }

        /// <summary>
        /// The destination of a hand-off from ANOTHER server (a dungeon host taking a character from the city server): takes the
        /// character with the ticket's id. Repeating it after an unanswered call returns the same session. <paramref name="presentedHash"/> is the hash of the redirect secret the hub
        /// redeemed (empty for an unprotected hand-off).
        /// </summary>
        public OpenResult Accept(string accountId, string characterId, string transferId, string destRealm, string presentedHash = "")
        {
            NotInsideACell(nameof(Accept));
            string cid = characterId ?? "";
            LiveCharacter existing;
            lock (gate)
            {
                sessions.TryGetValue(cid, out existing);
                if (existing == null && !opening.Add(cid))
                    return Done(new OpenResult { Status = DbStatus.Held, HeldHere = true, Message = "this server is opening the character right now" });
            }
            try
            {
                SessionCell cell = existing != null ? existing.Cell : NewCell(cid, null);
                OpenResult r = Run(cell, () => AcceptCore(accountId, cid, transferId, destRealm, presentedHash ?? "", cell, existing));
                return Done(r);
            }
            finally
            {
                if (existing == null)
                    lock (gate)
                        opening.Remove(cid);
            }
        }

        private OpenResult AcceptCore(string accountId, string characterId, string transferId, string destRealm, string presentedHash, SessionCell cell, LiveCharacter existing)
        {
            long t0 = Mono;
            DbResult<LeaseGrant> r;
            try
            {
                r = db.AcceptTransfer(characterId, transferId, HostFor(destRealm), Now, options.LeaseTtlMs, presentedHash);
            }
            catch (DbUnavailableException e)
            {
                Count(c => c.Unavailable++);
                return new OpenResult { Status = DbStatus.Unavailable, Message = e.Message };
            }
            if (!r.IsOk)
                return new OpenResult { Status = r.Status, Message = r.Message };
            if (existing != null)
            {
                if (existing.Token.Epoch == r.Value.Token.Epoch)
                    return new OpenResult { Status = DbStatus.Ok, Session = existing, Record = r.Value.Record };
                return new OpenResult { Status = DbStatus.Held, HeldHere = true, Message = "this server still holds an older session of the character" };
            }
            LiveCharacter s = NewSession(accountId, r.Value, cell, t0 - options.EffectiveFreezeThresholdMs - 1);   // doubtful until the grant is proven (it may be a replay)
            ProveAuthority(s);
            if (s.State == SessionState.Lost)
            {
                Forget(s);
                return new OpenResult { Status = DbStatus.Fenced, Message = s.LostReason };
            }
            Count(c => c.Transfers++);
            return new OpenResult { Status = DbStatus.Ok, Session = s, Record = r.Value.Record };
        }

        // ================================================================== saving
        /// <summary>
        /// Stores the sections that differ from what was last stored. <paramref name="sections"/> is the character's whole content (every
        /// section the game has); a section the database holds that is missing from it is left alone, a null value deletes it.
        /// <paramref name="force"/>: store every section named, changed or not.
        /// <para>Inline executor: the save is made now and the real outcome returned. With a pool the capture goes into the session's coalescing slot (a newer capture replaces an older one that
        /// has not run yet; sections missing from the newer one keep the older value) and the outcome is <see cref="SaveOutcome.Queued"/>; the result arrives as <see cref="SaveCompleted"/>.</para>
        /// </summary>
        public SaveOutcome Save(LiveCharacter s, IDictionary<string, string> sections, bool force = false)
        {
            NotInsideACell(nameof(Save));
            if (s.AnswerOpen)
                return Done(SaveOutcome.Fail(DbStatus.Unavailable, "a value move of this character is waiting to be settled: nothing captured meanwhile may be written"));
            if (!Inline)
                return QueueSave(s, sections, force);
            return Done(RunSave(s, () => SaveCore(s, sections, force)));
        }

        private SaveOutcome QueueSave(LiveCharacter s, IDictionary<string, string> sections, bool force)
        {
            bool post = false;
            lock (s.SlotLock)
            {
                if (s.SlotSections == null)
                    s.SlotSections = new Dictionary<string, string>(StringComparer.Ordinal);
                else
                    Count(c => c.CoalescedSaves++);
                if (sections != null)
                    foreach (KeyValuePair<string, string> kv in sections)
                        s.SlotSections[kv.Key] = kv.Value; // the latest capture wins, section by section
                s.SlotForce |= force;
                if (!s.SlotQueued)
                {
                    s.SlotQueued = true;
                    post = true;
                }
            }
            if (post)
            {
                Count(c => c.QueuedSaves++);
                s.Cell.Post(() => SlotJob(s));
            }
            return new SaveOutcome { Status = DbStatus.Ok, Version = s.Version, Queued = true };
        }

        /// <summary>Runs in the session's cell: takes whatever the slot holds NOW (so the version read at execution time is the one the write expects) and stores it.</summary>
        private void SlotJob(LiveCharacter s)
        {
            Dictionary<string, string> sections;
            bool force;
            lock (s.SlotLock)
            {
                sections = s.SlotSections;
                force = s.SlotForce;
                s.SlotSections = null;
                s.SlotForce = false;
                s.SlotQueued = false;
            }
            if (sections == null)
                return;
            SaveOutcome r = SaveCore(s, sections, force);
            if (r.NeedsGroup)
            {
                // a trade of this character waits to be stored: settle it (on a thread that may wait), then try again
                lock (s.SlotLock)
                {
                    if (s.SlotSections == null)
                        s.SlotSections = new Dictionary<string, string>(sections, StringComparer.Ordinal);
                    else
                        foreach (KeyValuePair<string, string> kv in sections)
                            if (!s.SlotSections.ContainsKey(kv.Key))
                                s.SlotSections[kv.Key] = kv.Value;
                    s.SlotForce |= force;
                    s.SlotQueued = true;
                }
                exec.ScheduleBlocking(() =>
                {
                    SaveOutcome g = SettleGroupOf(s);
                    if (g != null)
                    {
                        lock (s.SlotLock)
                            s.SlotQueued = false;
                        Emit(() => Invoke(SaveCompleted, s, g, "SaveCompleted"));
                        return;
                    }
                    s.Cell.Post(() => SlotJob(s));
                });
                return;
            }
            SaveOutcome outcome = r;
            Emit(() => Invoke(SaveCompleted, s, outcome, "SaveCompleted"));
        }

        /// <summary>Runs <paramref name="core"/> in the session's cell, settling a trade that waits to be stored (on the caller's thread, with every cell of the trade held) and running it again.</summary>
        private SaveOutcome RunSave(LiveCharacter s, Func<SaveOutcome> core)
        {
            for (int round = 0; round < 3; round++)
            {
                SaveOutcome r = Run(s.Cell, core);
                if (!r.NeedsGroup)
                    return r;
                SaveOutcome g = SettleGroupOf(s);
                if (g != null)
                    return g;
            }
            return SaveOutcome.Fail(DbStatus.Unavailable, "a trade of this character is still waiting to be stored");
        }

        private SaveOutcome SaveCore(LiveCharacter s, IDictionary<string, string> sections, bool force)
        {
            SaveOutcome bad = Prepare(s, false);
            if (bad != null)
                return bad;
            return WriteDiff(s, sections, force, 0);
        }

        private SaveOutcome WriteDiff(LiveCharacter s, IDictionary<string, string> sections, bool force, int attempt)
        {
            SaveSet set = Diff(s, sections, force);
            if (set.IsEmpty)
            {
                Count(c => c.SavesSkipped++);
                return Renew(s);
            }
            set.Nonce = Ids.New();
            long t0 = Mono;
            var watch = Stopwatch.StartNew();
            Remember(s, new LiveCharacter.SentWrite { Nonce = set.Nonce, Set = set, BaseVersion = s.Version, SentAt = t0 });
            DbResult<long> r;
            try
            {
                r = db.Save(s.Token, s.Version, set, Now, options.LeaseTtlMs);
            }
            catch (DbUnavailableException e)
            {
                Count(c => { c.Unavailable++; c.SaveFailures++; });
                if (e.OutcomeUnknown)
                {
                    s.PendingNonce = set.Nonce;
                    s.PendingSet = set;
                }
                else
                    Unremember(s, set.Nonce);
                return SaveOutcome.Fail(DbStatus.Unavailable, e.Message);
            }
            double ms = watch.Elapsed.TotalMilliseconds;
            if (r.IsOk)
            {
                Applied(s, set, r.Value, t0);
                s.Version = r.Value;
                Count(c =>
                {
                    c.Saves++;
                    c.TotalSaveMs += ms;
                    c.LastSaveMs = ms;
                    if (ms > c.MaxSaveMs) c.MaxSaveMs = ms;
                    c.BytesWritten += Size(set);
                });
                return new SaveOutcome { Status = DbStatus.Ok, Version = r.Value, Wrote = true, SectionsWritten = set.Sections.Count };
            }
            if (r.Status == DbStatus.Conflict)
            {
                Count(c => { c.Conflicts++; c.SaveFailures++; });
                Reconciled outcome = Reconcile(s, "a write was refused with a version conflict");
                if (outcome == Reconciled.Adopted && attempt < 1)
                    return WriteDiff(s, sections, force, attempt + 1); // what landed late is in; send what is still different, once
                if (outcome == Reconciled.Adopted)
                    return new SaveOutcome { Status = DbStatus.Conflict, Message = "a conflict that was explained by an earlier write; try again", Version = s.Version };
                if (outcome == Reconciled.Unavailable)
                    return SaveOutcome.Fail(DbStatus.Unavailable, "a conflict could not be looked up: the database cannot be asked");
                if (outcome == Reconciled.Lost)
                    return SaveOutcome.Fail(DbStatus.Fenced, s.LostReason);
                if (outcome == Reconciled.Unexplained)
                    return SaveOutcome.Fail(DbStatus.Conflict, s.LostReason);
                Unremember(s, set.Nonce);
                return SaveOutcome.Fail(DbStatus.Conflict, r.Message);
            }
            Unremember(s, set.Nonce);
            return Refused(s, r.Status, r.Message);
        }

        private static void Remember(LiveCharacter s, LiveCharacter.SentWrite w)
        {
            s.Unconfirmed.Add(w);
            while (s.Unconfirmed.Count > RecentNonces)
                s.Unconfirmed.RemoveAt(0);
        }

        private static void Unremember(LiveCharacter s, string nonce)
        {
            s.Unconfirmed.RemoveAll(x => x.Nonce == nonce);
        }

        /// <summary>Everything that must be settled before a session may write: its state, a trade waiting to be stored, an unanswered write.</summary>
        private SaveOutcome Prepare(LiveCharacter s, bool inGroup)
        {
            SaveOutcome bad = CheckUsable(s);
            if (bad != null)
                return bad;
            if (s.EscrowMoveId != null)
                return SaveOutcome.Fail(DbStatus.Unavailable, "a value move of this character is waiting to be settled: nothing captured meanwhile may be written");
            if (s.Group != null)
            {
                if (!inGroup)
                    return new SaveOutcome { Status = DbStatus.Unavailable, Message = "a trade of this character is waiting to be stored", NeedsGroup = true };
                bad = SettleGroupCore(s.Group);
                if (bad != null)
                    return bad;
            }
            bad = ReconcileOrFail(s);
            if (bad != null)
                return bad;
            return s.State == SessionState.Active ? null : (CheckUsable(s) ?? SaveOutcome.Fail(DbStatus.Invalid, "the session is " + s.State));
        }

        /// <summary>
        /// Settles everything pending for a session (an unanswered write, a trade waiting to be stored). True when the session is clean and
        /// active. A game calls this BEFORE it changes the states of the characters of a trade in memory, and goes through with the trade only
        /// when it is true - so a trade is never made on top of something that could not be settled. With a pool the call waits behind the session's queued saves and gives up (false, "busy")
        /// after <see cref="PersistenceOptions.BarrierWaitMs"/>.
        /// </summary>
        public bool Settle(LiveCharacter s, out string reason)
        {
            NotInsideACell(nameof(Settle));
            for (int round = 0; round < 3; round++)
            {
                bool completed = Execute(s.Cell, () => Prepare(s, false), WaitMs, true, out SaveOutcome bad, out bool started);
                if (!completed)
                {
                    reason = started ? "busy: the character's save is still running" : "busy: the character's queue is not empty";
                    return Done(false);
                }
                if (bad == null)
                {
                    reason = "";
                    return Done(true);
                }
                if (!bad.NeedsGroup)
                {
                    reason = bad.Message;
                    return Done(false);
                }
                SaveOutcome g = SettleGroupOf(s);
                if (g != null)
                {
                    reason = g.Message;
                    return Done(false);
                }
            }
            reason = "a trade of this character is still waiting to be stored";
            return Done(false);
        }

        /// <summary>
        /// Waits until everything queued for the session before this call has been done (pool mode: the saves in its slot), and settles what is pending. Never call it from inside a session job.
        /// Returns the outcome of the settle; a timeout is <see cref="DbStatus.Throttled"/> (nothing failed: try again).
        /// </summary>
        public SaveOutcome Flush(LiveCharacter s, long timeoutMs = -1)
        {
            NotInsideACell(nameof(Flush));
            long wait = timeoutMs != -1 ? timeoutMs : (Inline ? -1 : Math.Max(WaitMs, 1));
            bool completed = Execute(s.Cell, () => Prepare(s, false), wait, false, out SaveOutcome bad, out _);
            if (!completed)
                return Done(new SaveOutcome { Status = DbStatus.Throttled, Message = "the session's queue did not drain in time" });
            if (bad != null && bad.NeedsGroup)
            {
                SaveOutcome g = SettleGroupOf(s);
                if (g != null)
                    return Done(g);
                bad = null;
            }
            return Done(bad ?? new SaveOutcome { Status = DbStatus.Ok, Version = s.Version });
        }

        /// <summary>The refusal of a write: a fenced session is over; a conflict is reported.</summary>
        private SaveOutcome Refused(LiveCharacter s, DbStatus status, string message)
        {
            Count(c => c.SaveFailures++);
            switch (status)
            {
                case DbStatus.Fenced:
                case DbStatus.NotFound:
                    Count(c => c.Fenced++);
                    MarkLost(s, "the database refused the session's token: " + message);
                    return SaveOutcome.Fail(DbStatus.Fenced, message);
                case DbStatus.Frozen:
                    if (HasUnconfirmedTransfer(s) && Reconcile(s, "a write was refused as frozen") == Reconciled.Adopted && s.State == SessionState.InTransit)
                        return SaveOutcome.Fail(DbStatus.Frozen, "the character was handed off (an unanswered hand-off turned out to be stored)");
                    if (s.State == SessionState.Lost)
                        return SaveOutcome.Fail(DbStatus.Fenced, s.LostReason);
                    Count(c => c.Fenced++);
                    MarkLost(s, "the character was handed off: " + message);
                    return SaveOutcome.Fail(DbStatus.Frozen, message);
                case DbStatus.Conflict:
                    Count(c => c.Conflicts++);
                    return SaveOutcome.Fail(DbStatus.Conflict, message);
                default:
                    // Throttled, Denied, Unavailable, TooLarge, PolicyViolation, ...: nothing about the lease is said, so the session is NOT lost
                    return SaveOutcome.Fail(status, message);
            }
        }

        private static bool HasUnconfirmedTransfer(LiveCharacter s) => s.Unconfirmed.Exists(w => w.Transfer != null);

        private static SaveOutcome CheckUsable(LiveCharacter s)
        {
            switch (s.State)
            {
                case SessionState.Lost: return SaveOutcome.Fail(DbStatus.Fenced, s.LostReason);
                case SessionState.Closed: return SaveOutcome.Fail(DbStatus.Invalid, "the session is closed");
                case SessionState.Closing: return SaveOutcome.Fail(DbStatus.Invalid, "the session is closing");
                case SessionState.InTransit: return SaveOutcome.Fail(DbStatus.Frozen, "the character is in transit");
                case SessionState.Parked: return SaveOutcome.Fail(DbStatus.Frozen, "the character is in transit (the player left for another server)");
                default: return null;
            }
        }

        private static SaveSet Diff(LiveCharacter s, IDictionary<string, string> sections, bool force)
        {
            var set = new SaveSet();
            if (sections == null)
                return set;
            foreach (KeyValuePair<string, string> kv in sections)
            {
                s.LastSaved.TryGetValue(kv.Key, out string old);
                if (kv.Value == null)
                {
                    if (s.LastSaved.ContainsKey(kv.Key))
                        set.Sections[kv.Key] = null;
                }
                else if (force || old == null || !string.Equals(old, kv.Value, StringComparison.Ordinal))
                    set.Sections[kv.Key] = kv.Value;
            }
            return set;
        }

        private static long Size(SaveSet set)
        {
            long n = 0;
            foreach (KeyValuePair<string, string> kv in set.Sections)
                n += kv.Value != null ? kv.Value.Length : 0;
            return n;
        }

        /// <summary>
        /// A write is stored at <paramref name="version"/>. <paramref name="sentAt"/> is the monotonic time captured BEFORE the request left: the database's expiry is at least that plus the lease, so
        /// confirming from the moment the answer came back would let a slow answer lengthen the node's belief past the database's.
        /// </summary>
        private void Applied(LiveCharacter s, SaveSet set, long version, long sentAt)
        {
            lock (s.LastSaved)
            {
                foreach (KeyValuePair<string, string> kv in set.Sections)
                {
                    if (kv.Value == null)
                        s.LastSaved.Remove(kv.Key);
                    else
                        s.LastSaved[kv.Key] = kv.Value;
                }
            }
            s.Version = version;
            Confirm(s, sentAt);
            s.LastSaveMs = Math.Max(s.LastSaveMs, sentAt);
            s.PendingNonce = null;
            s.PendingSet = null;
            s.Unconfirmed.Clear();
            s.Refusals = 0;
            // a capture taken before this write is older than it: it must not be written over it
            lock (s.SlotLock)
            {
                s.SlotSections = null;
                s.SlotForce = false;
            }
        }

        private void Confirm(LiveCharacter s, long sentAt)
        {
            long stamp = (Mutations & SessionMutations.ConfirmAfterAnswer) != 0 ? Mono : sentAt;
            if (stamp > s.ConfirmedMs)
                s.ConfirmedMs = stamp;
        }

        /// <summary>
        /// A grant that may be a REPLAY (a repeated accept returns the same grant without extending its lease) proves nothing about how long the lease still lives, so the confirmation comes from a renewal made right
        /// after it, stamped with the time captured before that request was sent. False when the renewal could not be made (the session then stays doubtful until a renewal works).
        /// </summary>
        private bool ProveAuthority(LiveCharacter s)
        {
            long t1 = Mono;
            DbStatus st;
            try
            {
                st = db.RenewLease(s.Token, Now, options.LeaseTtlMs);
            }
            catch (DbUnavailableException)
            {
                Count(c => c.Unavailable++);
                return false;
            }
            if (st == DbStatus.Ok)
            {
                Confirm(s, t1);
                return true;
            }
            if (st == DbStatus.Fenced || st == DbStatus.NotFound)
            {
                Count(c => c.Fenced++);
                MarkLost(s, "the lease was not valid when the grant was proven: " + st);
            }
            return false;
        }

        /// <summary>Renews the lease when it is due (an idle session's heartbeat).</summary>
        private SaveOutcome Renew(LiveCharacter s)
        {
            if (Mono - s.ConfirmedMs < options.RenewIntervalMs)
                return new SaveOutcome { Status = DbStatus.Ok, Version = s.Version, Wrote = false };
            long t0 = Mono;
            try
            {
                DbStatus st = db.RenewLease(s.Token, Now, options.LeaseTtlMs);
                if (st == DbStatus.Ok)
                {
                    Confirm(s, t0);
                    s.Refusals = 0;
                    return new SaveOutcome { Status = DbStatus.Ok, Version = s.Version, Wrote = false };
                }
                return Refused(s, st, "renewing the lease");
            }
            catch (DbUnavailableException e)
            {
                Count(c => c.Unavailable++);
                return SaveOutcome.Fail(DbStatus.Unavailable, e.Message);
            }
        }

        private void BackOff(LiveCharacter s)
        {
            s.Refusals = Math.Min(s.Refusals + 1, 30);
            long delay = options.RetryIntervalMs << Math.Min(s.Refusals - 1, 6);
            if (delay > options.BackoffMaxMs || delay <= 0)
                delay = options.BackoffMaxMs;
            s.NextRetryMs = Mono + delay;
        }

        // ================================================================== unanswered writes and conflicts
        private enum Reconciled { NotStored, Adopted, Lost, Unexplained, Unavailable, Released }

        /// <summary>
        /// If the last write got no answer, finds out whether it is stored. Null when there is nothing (left) to settle; a failing outcome
        /// when the database cannot be asked (the caller must not write anything meanwhile).
        /// </summary>
        private SaveOutcome ReconcileOrFail(LiveCharacter s)
        {
            if (s.PendingNonce == null && s.PendingTransfer == null)
                return null;
            switch (Reconcile(s, "settling an unanswered write"))
            {
                case Reconciled.Unavailable:
                    return SaveOutcome.Fail(DbStatus.Unavailable, "the last write is not settled and the database cannot be asked");
                case Reconciled.Lost:
                    return SaveOutcome.Fail(DbStatus.Fenced, s.LostReason);
                case Reconciled.Unexplained:
                    return SaveOutcome.Fail(DbStatus.Conflict, s.LostReason);
                default:
                    return null;
            }
        }

        /// <summary>
        /// Reads the character and explains its stored version: one of this session's own unanswered writes landed (adopt it: the session's last-stored view and version move to it), nothing of ours is there
        /// (the session is the holder, what it sent is still to be sent), the character is no longer this session's (lost), or the version cannot be explained while the lease is still ours: two writers (lost + alarm).
        /// Never loops: it is one read.
        /// </summary>
        private Reconciled Reconcile(LiveCharacter s, string why)
        {
            CharacterRecord row;
            try
            {
                row = db.GetCharacter(s.CharacterId);
            }
            catch (DbUnavailableException e)
            {
                Count(c => c.Unavailable++);
                Note($"{s.Name}: could not look up the stored version while {why}: {e.Message}");
                return Reconciled.Unavailable;
            }
            Count(c => c.Reconciled++);
            if (s.State == SessionState.Closing && row != null && row.Lease == null && s.PendingNonce != null && (row.LastNonce == s.PendingNonce || row.Version == s.Version))
            {
                // the release whose answer was lost WAS stored (nobody holds the character, and nobody else has written it since): the logout is done
                s.State = SessionState.Closed;
                s.PendingNonce = null;
                s.PendingSet = null;
                Forget(s);
                Note($"{s.Name}: an unanswered logout was found stored.");
                return Reconciled.Released;
            }
            if (row == null || row.Lease == null || row.Lease.Epoch != s.Token.Epoch || !row.Lease.Host.Same(s.Token.Host))
            {
                MarkLost(s, "the character is no longer held by this session (found while " + why + ")");
                return Reconciled.Lost;
            }
            LiveCharacter.SentWrite hit = null;
            if ((Mutations & SessionMutations.NoConflictAdoption) == 0 && !string.IsNullOrEmpty(row.LastNonce) && row.Version == s.Version + 1)
                hit = s.Unconfirmed.Find(w => w.Nonce == row.LastNonce && w.BaseVersion == s.Version);
            if (hit != null)
            {
                if (hit.Transfer != null)
                {
                    if (row.Lease.State != LeaseState.InTransit || row.Transfer == null)
                    {
                        MarkLost(s, $"stored version {row.Version} carries an unanswered hand-off's nonce but the lease is not in transit (found while {why})");
                        RaiseAlarm(s, "an unanswered hand-off is stored but the character is not in transit");
                        return Reconciled.Unexplained;
                    }
                    Applied(s, hit.Set, row.Version, hit.SentAt);   // a read proves nothing about the lease's end; the write that landed extended it no earlier than it was sent
                    AdoptTransfer(s, row, hit.Transfer);
                    Note($"{s.Name}: an unanswered hand-off was found stored (transfer {s.TransferId}).");
                }
                else
                {
                    Applied(s, hit.Set, row.Version, hit.SentAt);
                    Count(c => c.Adopted++);
                    Note($"{s.Name}: an unanswered save was found stored (version {row.Version}).");
                }
                return Reconciled.Adopted;
            }
            if (row.Version == s.Version)
            {
                // none of our writes is there: whatever was pending never landed (yet); the session is still the holder and what it carried still differs, so the next save sends it again
                s.PendingNonce = null;
                s.PendingSet = null;
                s.PendingTransfer = null;
                return Reconciled.NotStored;
            }
            MarkLost(s, $"stored version {row.Version} (last nonce {Short(row.LastNonce)}) is neither this session's ({s.Version}) nor one of its last {RecentNonces} unanswered writes, and the lease is still its own: another writer");
            RaiseAlarm(s, "two writers on one character: " + s.LostReason);
            return Reconciled.Unexplained;
        }

        private static string Short(string text) => string.IsNullOrEmpty(text) ? "-" : (text.Length > 8 ? text.Substring(0, 8) : text);

        private void RaiseAlarm(LiveCharacter s, string text)
        {
            Count(c => c.Alarms++);
            Note("ALARM " + s.Name + ": " + text);
            Emit(() => Invoke(Alarm, s, text, "Alarm"));
        }

        private void MarkLost(LiveCharacter s, string reason)
        {
            if (s.State == SessionState.Lost)
                return;
            s.State = SessionState.Lost;
            s.LostReason = reason;
            s.LostAtMs = Mono;
            s.Group = null;
            lock (gate)
                ForgetTransferLocked(s);
            Note($"{s.Name}: session lost - {reason}");
            if (!s.LostNotified)
            {
                s.LostNotified = true;
                Emit(() => Invoke(SessionLost, s, "SessionLost"));
            }
        }

        // ================================================================== closing
        /// <summary>
        /// The player is gone: the final state is stored and the lease released. If the database cannot be reached the session stays
        /// (<see cref="SessionState.Closing"/>) with its final state in memory, and <see cref="Pump"/> keeps trying: a logout is never dropped.
        /// A session whose REDIRECT ticket is out is PARKED instead (see <see cref="SessionState.Parked"/>): its final state is the one the hand-off stored, <paramref name="finalSections"/> are ignored.
        /// With a pool the work is queued behind the session's saves and the call waits up to <see cref="PersistenceOptions.BarrierWaitMs"/>; a close that did not finish by then is <see cref="SaveOutcome.Queued"/> and is never dropped.
        /// </summary>
        public SaveOutcome Close(LiveCharacter s, IDictionary<string, string> finalSections)
        {
            NotInsideACell(nameof(Close));
            // (Decided now, not when the job runs: by then the move may have been settled, and what it gave taken back.)
            Dictionary<string, string> copy = finalSections != null && !s.AnswerOpen ? new Dictionary<string, string>(finalSections, StringComparer.Ordinal) : new Dictionary<string, string>(StringComparer.Ordinal);
            for (int round = 0; round < 3; round++)
            {
                bool completed = Execute(s.Cell, () => CloseCore(s, copy), WaitMs, false, out SaveOutcome r, out _);
                if (!completed)
                    return Done(new SaveOutcome { Status = DbStatus.Ok, Queued = true, Version = s.Version, Message = "the logout is queued" });
                if (!r.NeedsGroup)
                    return Done(r);
                SaveOutcome g = SettleGroupOf(s);
                if (g != null)
                {
                    if (s.State == SessionState.Lost)
                    {
                        Forget(s);
                        return Done(SaveOutcome.Fail(DbStatus.Fenced, s.LostReason));
                    }
                    Run(s.Cell, () => { BackOff(s); return true; });
                    return Done(g);
                }
            }
            return Done(SaveOutcome.Fail(DbStatus.Unavailable, "a trade of this character is still waiting to be stored"));
        }

        private SaveOutcome CloseCore(LiveCharacter s, Dictionary<string, string> finalSections)
        {
            if (s.EscrowMoveId != null && s.State == SessionState.Active)
            {
                // the final capture contains the effect of a move that may still be reverted: the character is released with what was last stored
                finalSections = new Dictionary<string, string>(StringComparer.Ordinal);
                Note($"{s.Name}: closing with a value move in escrow: the final capture is not written.");
            }
            switch (s.State)
            {
                case SessionState.Closed:
                    return new SaveOutcome { Status = DbStatus.Ok, Version = s.Version };
                case SessionState.Lost:
                    Forget(s);
                    return SaveOutcome.Fail(DbStatus.Fenced, s.LostReason);
                case SessionState.Parked:
                    return new SaveOutcome { Status = DbStatus.Ok, Version = s.Version, Message = "parked: the hub resolves the redirect" };
                case SessionState.InTransit:
                    if (s.TransferRedirect && (Mutations & SessionMutations.CloseAbortsParkedRedirect) == 0)
                        return Park(s);
                    s.State = SessionState.Closing; // (a hand-off still pending is taken back first, see TryClose)
                    s.ClosingSections = finalSections;
                    break;
                case SessionState.Active:
                    s.State = SessionState.Closing;
                    s.ClosingSections = finalSections;
                    break;
            }
            return TryClose(s);
        }

        private SaveOutcome TryClose(LiveCharacter s)
        {
            if (s.Group != null)
                return new SaveOutcome { Status = DbStatus.Unavailable, Message = "a trade of this character is waiting to be stored", NeedsGroup = true };
            SaveOutcome bad = ReconcileOrFail(s);
            if (bad != null)
            {
                if (s.State == SessionState.Lost)
                    Forget(s);
                else
                    BackOff(s);
                return bad;
            }
            if (s.State == SessionState.Closed)
                return new SaveOutcome { Status = DbStatus.Ok, Version = s.Version, Message = "the logout was found stored" };
            if (s.State == SessionState.Parked)
                return new SaveOutcome { Status = DbStatus.Ok, Version = s.Version, Message = "parked: the hub resolves the redirect" };
            if (s.State == SessionState.InTransit && s.TransferRedirect && s.ClosingSections != null && (Mutations & SessionMutations.CloseAbortsParkedRedirect) == 0)
                return Park(s); // an unanswered begin turned out stored while the player was leaving: it is a redirect in flight
            if (!string.IsNullOrEmpty(s.TransferId))
            {
                // the player left while the realms were swapping: this server takes the character back and then closes it
                TransferOutcome back = AbortCore(s, false);
                if (!back.IsOk)
                {
                    if (s.State == SessionState.Lost)
                        Forget(s);
                    else
                        BackOff(s);
                    return SaveOutcome.Fail(back.Status, back.Message);
                }
            }
            SaveSet set = Diff(s, s.ClosingSections, false);
            set.Nonce = Ids.New();
            long releaseSentAt = Mono;
            DbStatus st;
            try
            {
                st = db.Release(s.Token, s.Version, set.IsEmpty ? null : set, Now);
            }
            catch (DbUnavailableException e)
            {
                Count(c => { c.Unavailable++; c.SaveFailures++; });
                if (e.OutcomeUnknown)
                {
                    s.PendingNonce = set.Nonce;
                    s.PendingSet = set;
                    Remember(s, new LiveCharacter.SentWrite { Nonce = set.Nonce, Set = set, BaseVersion = s.Version, SentAt = releaseSentAt });
                }
                BackOff(s);
                return SaveOutcome.Fail(DbStatus.Unavailable, e.Message);
            }
            if (st == DbStatus.Ok)
            {
                s.State = SessionState.Closed;
                Forget(s);
                return new SaveOutcome { Status = DbStatus.Ok, Version = s.Version + (set.IsEmpty ? 0 : 1), Wrote = !set.IsEmpty, SectionsWritten = set.Sections.Count };
            }
            if (st == DbStatus.Conflict)
            {
                Count(c => { c.Conflicts++; c.SaveFailures++; });
                s.CloseConflicts++;
                Reconciled outcome = Reconcile(s, "a logout was refused with a version conflict");
                if (outcome == Reconciled.Lost || outcome == Reconciled.Unexplained)
                {
                    Forget(s);
                    return SaveOutcome.Fail(outcome == Reconciled.Lost ? DbStatus.Fenced : DbStatus.Conflict, s.LostReason);
                }
                if (s.CloseConflicts >= options.MaxCloseConflicts)
                {
                    MarkLost(s, $"the logout was refused with a version conflict {s.CloseConflicts} times: given up");
                    RaiseAlarm(s, "a logout cannot be stored: " + s.LostReason);
                    Forget(s);
                    return SaveOutcome.Fail(DbStatus.Conflict, s.LostReason);
                }
                BackOff(s);
                return SaveOutcome.Fail(DbStatus.Conflict, "the logout was refused with a version conflict; it will be tried again");
            }
            SaveOutcome refused = Refused(s, st, "closing");
            if (s.State == SessionState.Lost)
                Forget(s);
            else
                BackOff(s);
            return refused;
        }

        // ================================================================== maintenance
        /// <summary>
        /// Call every second or so, from the game's own thread: raises the queued events, renews the leases of sessions that have not saved lately, retries the trades and the logouts that could
        /// not be stored (backing off), gives up on parked redirects whose ticket is long over. Returns how many sessions are still waiting to be stored. With a pool the maintenance is queued
        /// into the cells and the count is a snapshot.
        /// </summary>
        public int Pump()
        {
            NotInsideACell(nameof(Pump));
            RaiseEvents();
            long now = Mono;
            foreach (LiveCharacter s in Sessions())
            {
                if (s.Group != null && s.State != SessionState.Lost && now >= s.NextRetryMs)
                {
                    LiveCharacter.TogetherGroup g = s.Group;
                    if (g != null && Interlocked.CompareExchange(ref g.Retrying, 1, 0) == 0)
                    {
                        if (Inline)
                            RetryGroup(s, g);
                        else
                            exec.ScheduleBlocking(() => RetryGroup(s, g));
                    }
                }
                if (!NeedsMaintenance(s, now))
                    continue;
                if (Inline)
                    Run(s.Cell, () => { Maintain(s); return true; });
                else if (Interlocked.CompareExchange(ref s.MaintenanceQueued, 1, 0) == 0)
                    s.Cell.Post(() =>
                    {
                        Volatile.Write(ref s.MaintenanceQueued, 0);
                        Maintain(s);
                    });
            }
            int waiting = 0;
            foreach (LiveCharacter s in Sessions())
                if (s.State == SessionState.Closing || (s.State == SessionState.Active && s.Group != null))
                    waiting++;
            RaiseEvents();
            return waiting;
        }

        private bool NeedsMaintenance(LiveCharacter s, long now)
        {
            switch (s.State)
            {
                case SessionState.Closing:
                    return now >= s.NextRetryMs;
                case SessionState.Active:
                    return s.Group == null && now - s.ConfirmedMs >= options.RenewIntervalMs && s.PendingNonce == null && s.PendingTransfer == null && now >= s.NextRetryMs;
                case SessionState.Parked:
                    return now >= s.ParkedDeadlineMs && now >= s.NextRetryMs;
                default:
                    return false;
            }
        }

        private void Maintain(LiveCharacter s)
        {
            long now = Mono;
            switch (s.State)
            {
                case SessionState.Closing:
                    if (now >= s.NextRetryMs)
                        TryClose(s);
                    break;
                case SessionState.Active:
                    if (s.Group == null && now - s.ConfirmedMs >= options.RenewIntervalMs && s.PendingNonce == null && s.PendingTransfer == null && now >= s.NextRetryMs)
                    {
                        SaveOutcome r = Renew(s);
                        if (!r.IsOk && s.State == SessionState.Active)
                            BackOff(s);
                    }
                    break;
                case SessionState.Parked:
                    if (now >= s.ParkedDeadlineMs && now >= s.NextRetryMs)
                        GiveUpParked(s);
                    break;
            }
        }

        /// <summary>
        /// A session whose lease has not been confirmed for most of its lifetime may already have been taken over (the database was
        /// unreachable): the game should freeze its player until a save or renewal succeeds again. A LOST session is doubtful too (level-triggered: the loss stays visible whatever happened
        /// to the one event that announced it).
        /// </summary>
        public bool IsAuthorityDoubtful(LiveCharacter s)
        {
            if (s == null)
                return false;
            SessionState st = s.State;
            if (st == SessionState.Lost)
                return true;
            // an unanswered hand-off may already be stored: the character may be frozen at the database and the ticket redeemable by the destination, so the player must not go on until it is settled
            return st == SessionState.Active && (s.PendingTransfer != null || Mono - s.ConfirmedMs > options.EffectiveFreezeThresholdMs);
        }

        /// <summary>
        /// Stores and releases every session (the server stops). Returns how many could not be stored. With a pool, waits up to <paramref name="timeoutMs"/> (real time) for the queued closes,
        /// retrying the ones the database refused.
        /// </summary>
        public int CloseAll(Func<LiveCharacter, IDictionary<string, string>> finalSections, long timeoutMs = 10_000)
        {
            NotInsideACell(nameof(CloseAll));
            var started = Stopwatch.StartNew();
            foreach (LiveCharacter s in Sessions())
                Close(s, finalSections != null ? finalSections(s) : null);
            if (!Inline)
            {
                while (started.ElapsedMilliseconds < timeoutMs)
                {
                    bool open = false;
                    foreach (LiveCharacter s in Sessions())
                        if (s.State == SessionState.Closing || (s.Cell != null && s.Cell.Pending > 0))
                            open = true;
                    if (!open)
                        break;
                    Pump();
                    Thread.Sleep(2);
                }
            }
            int failed = 0;
            foreach (LiveCharacter s in Sessions())
                if (s.State != SessionState.Lost && s.State != SessionState.Closed && s.State != SessionState.Parked)
                    failed++;
            // (Nobody decides what is still open now: whoever waits for it is told so, and can say in the log what may be lost.)
            List<string> undecided;
            lock (gate)
                undecided = new List<string>(moveWaiters.Keys);
            foreach (string moveId in undecided)
                SettleMove(moveId, ValueMoveEnd.Unknowable, new LiveCharacter[0]);
            RaiseEvents();
            return failed;
        }
    }
}
