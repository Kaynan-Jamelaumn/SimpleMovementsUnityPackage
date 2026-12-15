using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Threading;

namespace GameNet.Persistence
{
    /// <summary>
    /// What a call is worth when the lanes are busy: lower runs first. Renewals, heartbeats and the redirect saga must never wait behind a flood of logins or an operator's report.
    /// A call that waits long enough moves up one class per <see cref="PoolOptions.AgingStepMs"/>, so nothing starves.
    /// </summary>
    public enum PoolPriority
    {
        /// <summary>Lease renewals, heartbeats, accepting/aborting/redeeming a hand-off, host registration.</summary>
        Control = 0,
        /// <summary>Saves, trades, releases, hand-off commits.</summary>
        Save = 1,
        /// <summary>Logins, character lists, account reads and writes.</summary>
        Login = 2,
        /// <summary>Operator and maintenance work: history, purges, audit, reports.</summary>
        Admin = 3,
    }

    /// <summary>The state of a lane's circuit breaker.</summary>
    public enum BreakerState
    {
        /// <summary>Calls flow.</summary>
        Closed,
        /// <summary>The lane failed several times in a row: calls fail at once (no queueing behind a dead connection) until the cool-down ends.</summary>
        Open,
        /// <summary>The cool-down ended: ONE probe call is let through; its outcome closes or re-opens the breaker.</summary>
        HalfOpen,
    }

    /// <summary>The numbers of a <see cref="PooledCharacterDatabase"/> (every one is a PLACEHOLDER until measured against the real database).</summary>
    public sealed class PoolOptions
    {
        /// <summary>Independent provider instances (each its own connection). K = 8 to 16, below the server's max_connections.</summary>
        public int Lanes = 8;
        /// <summary>
        /// The longest a call may take, queue wait included. It MUST be shorter than the lease renew interval (the caller must learn the outcome before the lease needs renewing again);
        /// <see cref="Validate"/> checks it.
        /// </summary>
        public long OpDeadlineMs = 5_000;
        /// <summary>Calls one CALLER (a node) may have waiting in the whole pool; more are answered <see cref="DbStatus.Throttled"/> at once.</summary>
        public int MaxQueuedPerCaller = 64;
        /// <summary>Calls one lane may have waiting.</summary>
        public int MaxQueuedPerLane = 512;
        /// <summary>Consecutive failures (the provider could not be reached, or the deadline passed) that open a lane's breaker.</summary>
        public int BreakerFailures = 5;
        /// <summary>How long an open breaker fails calls at once before one probe is let through.</summary>
        public long BreakerOpenMs = 2_000;
        /// <summary>Random extra cool-down (0 to this) so lanes do not all probe together.</summary>
        public long BreakerJitterMs = 500;
        /// <summary>A waiting call moves up one priority class per this long.</summary>
        public long AgingStepMs = 2_000;
        /// <summary>The clock for the breaker, the aging and the stats (monotonic milliseconds). Null = a stopwatch. Deadlines are always real time.</summary>
        public Func<long> Clock;
        /// <summary>Seed of the breaker's jitter (tests).</summary>
        public int Seed = 12345;
        public Action<string> Log;
        public string ThreadNamePrefix = "sm-db-lane";
        /// <summary>
        /// Called on the lane's thread after every call it ran, BEFORE the caller is released (so a lane's calls are reported in the order it ran them): feed per-operation latency metrics from it.
        /// It must be quick and must not call the pool; an exception it throws is ignored.
        /// </summary>
        public Action<PoolCallInfo> Observe;

        /// <summary>Throws when the numbers cannot work together; <paramref name="renewIntervalMs"/> (when positive) must be longer than the per-call deadline.</summary>
        public void Validate(long renewIntervalMs = 0)
        {
            if (Lanes < 1 || Lanes > 64)
                throw new ArgumentException("A pool has 1 to 64 lanes.");
            if (OpDeadlineMs < 1)
                throw new ArgumentException("A call needs a deadline.");
            if (renewIntervalMs > 0 && OpDeadlineMs >= renewIntervalMs)
                throw new ArgumentException("The per-call deadline (" + OpDeadlineMs + " ms) must be shorter than the lease renew interval (" + renewIntervalMs + " ms).");
            if (MaxQueuedPerCaller < 1 || MaxQueuedPerLane < 1 || BreakerFailures < 1 || BreakerOpenMs < 0 || BreakerJitterMs < 0 || AgingStepMs < 1)
                throw new ArgumentException("A pool's limits must be positive.");
        }
    }

    /// <summary>What the pool reports about one call it ran (see <see cref="PoolOptions.Observe"/>).</summary>
    public sealed class PoolCallInfo
    {
        /// <summary>The method of <see cref="IHubDatabase"/> that was called (e.g. "RenewLease").</summary>
        public string Operation = "";
        public int Lane;
        /// <summary>The caller the call was accounted to (see <see cref="PooledCharacterDatabase.ForCaller"/>).</summary>
        public string Caller = "";
        public PoolPriority Priority;
        /// <summary>Real milliseconds the call waited in the lane's queue.</summary>
        public long WaitedMs;
        /// <summary>Real milliseconds the provider took.</summary>
        public long RanMs;
        /// <summary>The provider threw (a status such as <see cref="DbStatus.Conflict"/> is an answer, not a failure).</summary>
        public bool Failed;
    }

    /// <summary>A snapshot of what the pool did.</summary>
    public sealed class PoolStats
    {
        public long[] Executed;
        public long[] TimedOut;
        public long[] RejectedByBreaker;
        public long[] RejectedByQueue;
        public long[] BreakerOpens;
        public int[] Queued;
        public int[] MaxQueued;
        public BreakerState[] Breakers;

        public long TotalExecuted()
        {
            long n = 0;
            foreach (long v in Executed) n += v;
            return n;
        }
    }

    /// <summary>
    /// The hub's database layer: K independent provider instances behind one <see cref="IHubDatabase"/>. Each character is routed to ONE instance by a stable hash of its id, so the same character is always on
    /// the same lane (its row locks never convoy across connections; a trade between characters goes to the lane of the smaller id); a slow or dead connection stalls only its own lane.
    /// <list type="bullet">
    /// <item><b>Per-call deadline.</b> A call that has not finished in <see cref="PoolOptions.OpDeadlineMs"/> returns: if it never started it is cancelled and known NOT executed; if it was running the caller gets
    /// <see cref="DbUnavailableException"/> with <see cref="DbUnavailableException.OutcomeUnknown"/> (a running statement cannot be recalled, it may still land: the caller looks before it repeats anything).</item>
    /// <item><b>Circuit breaker per lane.</b> After <see cref="PoolOptions.BreakerFailures"/> failures in a row the lane fails calls at once with <see cref="DbStatus.Unavailable"/> (no queueing behind a dead
    /// connection); after the cool-down ONE probe decides whether it closes again.</item>
    /// <item><b>Bounded fair queues.</b> A caller (see <see cref="ForCaller"/>: a node) may have <see cref="PoolOptions.MaxQueuedPerCaller"/> calls waiting; beyond that, and when a lane's queue is full, calls are
    /// answered <see cref="DbStatus.Throttled"/> without being queued. Within a priority class the callers are served round robin.</item>
    /// <item><b>Priority classes.</b> <see cref="PoolPriority"/>: renew/heartbeat/accept first, then saves, then logins, then operator work; waiting calls age upward.</item>
    /// </list>
    /// Calls that return a status or a <see cref="DbResult{T}"/> get <see cref="DbStatus.Throttled"/> / <see cref="DbStatus.Unavailable"/> as their answer when they are refused before running (cheap: no exception under
    /// an overload); calls that return a record or a list throw <see cref="DbThrottledException"/> / <see cref="DbUnavailableException"/> instead.
    /// </summary>
    public sealed class PooledCharacterDatabase : IHubDatabase
    {
        private readonly PoolCore core;
        private readonly string caller;
        private readonly bool root;

        /// <summary>
        /// Creates the lanes with <paramref name="factory"/> (called with the lane's index; each must return its OWN instance with its own connection) and starts their threads.
        /// Pass the game servers' lease <paramref name="renewIntervalMs"/> (<see cref="PersistenceOptions.RenewIntervalMs"/>) and the pool refuses a per-call deadline that is not shorter than it: a node must
        /// learn the outcome of a call before its lease needs renewing again.
        /// </summary>
        public PooledCharacterDatabase(Func<int, IHubDatabase> factory, PoolOptions options = null, long renewIntervalMs = 0)
        {
            options = options ?? new PoolOptions();
            options.Validate(renewIntervalMs);
            core = new PoolCore(factory ?? throw new ArgumentNullException(nameof(factory)), options);
            caller = "";
            root = true;
        }

        private PooledCharacterDatabase(PoolCore core, string caller)
        {
            this.core = core;
            this.caller = caller;
            root = false;
        }

        /// <summary>A view of the same pool whose calls are accounted to <paramref name="callerId"/> (a node): its queue bound and its fair share are its own. Disposing a view does nothing.</summary>
        public PooledCharacterDatabase ForCaller(string callerId) => new PooledCharacterDatabase(core, callerId ?? "");

        public int LaneCount => core.Lanes.Length;

        /// <summary>The lane a character id is routed to.</summary>
        public int LaneOf(string key) => core.LaneOf(key);

        public BreakerState GetBreakerState(int lane) => core.BreakerOf(lane);

        public PoolStats Stats() => core.Snapshot();

        public string ProviderName => "pooled(" + core.Lanes.Length + "x" + core.Lanes[0].Db.ProviderName + ")";

        public void Dispose()
        {
            if (root)
                core.Close();
        }

        // ------------------------------------------------------------------ plumbing
        private T Run<T>(int lane, PoolPriority priority, bool mutating, Func<IHubDatabase, T> work, Func<DbStatus, string, T> refuse = null, [CallerMemberName] string operation = "")
            => core.Execute(caller, lane, priority, mutating, work, refuse, operation);

        private void RunVoid(int lane, PoolPriority priority, bool mutating, Action<IHubDatabase> work, [CallerMemberName] string operation = "")
            => core.Execute<bool>(caller, lane, priority, mutating, db => { work(db); return true; }, null, operation);

        private int L(string key) => core.LaneOf(key);

        private static Func<DbStatus, string, DbStatus> RefuseStatus => (s, m) => s;
        private static Func<DbStatus, string, DbResult<T>> RefuseResult<T>() => (s, m) => DbResult<T>.Fail(s, m);

        private static string MinId(IReadOnlyList<SaveItem> items)
        {
            string min = null;
            if (items != null)
                foreach (SaveItem i in items)
                {
                    string id = i != null && i.Token != null ? i.Token.CharacterId ?? "" : "";
                    if (min == null || string.CompareOrdinal(id, min) < 0)
                        min = id;
                }
            return min ?? "";
        }

        // ================================================================== INodeDatabase
        public DbResult<LeaseGrant> AcquireLease(string characterId, string accountId, HostRef host, long nowMs, long ttlMs)
            => Run(L(characterId), PoolPriority.Login, true, db => db.AcquireLease(characterId, accountId, host, nowMs, ttlMs), RefuseResult<LeaseGrant>());

        public DbStatus RenewLease(LeaseToken token, long nowMs, long ttlMs)
            => Run(L(token != null ? token.CharacterId : null), PoolPriority.Control, true, db => db.RenewLease(token, nowMs, ttlMs), RefuseStatus);

        public DbResult<long> Save(LeaseToken token, long expectedVersion, SaveSet set, long nowMs, long ttlMs)
            => Run(L(token != null ? token.CharacterId : null), PoolPriority.Save, true, db => db.Save(token, expectedVersion, set, nowMs, ttlMs), RefuseResult<long>());

        public DbStatus Release(LeaseToken token, long expectedVersion, SaveSet finalSet, long nowMs)
            => Run(L(token != null ? token.CharacterId : null), PoolPriority.Save, true, db => db.Release(token, expectedVersion, finalSet, nowMs), RefuseStatus);

        public DbResult<List<long>> SaveMany(IReadOnlyList<SaveItem> items, long nowMs, long ttlMs)
            => Run(L(MinId(items)), PoolPriority.Save, true, db => db.SaveMany(items, nowMs, ttlMs), RefuseResult<List<long>>());

        public DbResult<TransferTicket> BeginTransfer(LeaseToken token, long expectedVersion, SaveSet finalSet, HostRef dest, long nowMs, long ticketTtlMs, TransferProtection protection)
            => Run(L(token != null ? token.CharacterId : null), PoolPriority.Save, true, db => db.BeginTransfer(token, expectedVersion, finalSet, dest, nowMs, ticketTtlMs, protection), RefuseResult<TransferTicket>());

        public DbResult<LeaseGrant> AcceptTransfer(string characterId, string transferId, HostRef destHost, long nowMs, long ttlMs, string presentedHash)
            => Run(L(characterId), PoolPriority.Control, true, db => db.AcceptTransfer(characterId, transferId, destHost, nowMs, ttlMs, presentedHash), RefuseResult<LeaseGrant>());

        public DbResult<LeaseGrant> AbortTransfer(LeaseToken token, string transferId, long nowMs, long ttlMs)
            => Run(L(token != null ? token.CharacterId : null), PoolPriority.Control, true, db => db.AbortTransfer(token, transferId, nowMs, ttlMs), RefuseResult<LeaseGrant>());

        public CharacterRecord GetCharacter(string characterId) => Run(L(characterId), PoolPriority.Login, false, db => db.GetCharacter(characterId));

        public CharacterRecord GetCharacterHeader(string characterId) => Run(L(characterId), PoolPriority.Control, false, db => db.GetCharacterHeader(characterId));

        public void Audit(string kind, string characterId, string accountId, string serverId, string detail, long nowMs)
            => RunVoid(L(characterId ?? serverId), PoolPriority.Admin, true, db => db.Audit(kind, characterId, accountId, serverId, detail, nowMs));

        // ================================================================== IAccountDatabase
        public DbResult<AccountRecord> CreateAccount(string name, string passwordHash, long nowMs)
            => Run(L(NameRules.Key(name)), PoolPriority.Login, true, db => db.CreateAccount(name, passwordHash, nowMs), RefuseResult<AccountRecord>());

        public AccountRecord FindAccountByName(string name) => Run(L(NameRules.Key(name)), PoolPriority.Login, false, db => db.FindAccountByName(name));

        public AccountRecord GetAccount(string accountId) => Run(L(accountId), PoolPriority.Login, false, db => db.GetAccount(accountId));

        public DbStatus UpdateAccount(string accountId, string passwordHash, long? lastLoginMs, bool? banned, string banReason)
            => Run(L(accountId), PoolPriority.Login, true, db => db.UpdateAccount(accountId, passwordHash, lastLoginMs, banned, banReason), RefuseStatus);

        public DbStatus ReplacePasswordHash(string accountId, string expectedHash, string newHash)
            => Run(L(accountId), PoolPriority.Login, true, db => db.ReplacePasswordHash(accountId, expectedHash, newHash), RefuseStatus);

        public List<AccountRecord> ListAccounts(string afterAccountId, int max) => Run(0, PoolPriority.Admin, false, db => db.ListAccounts(afterAccountId, max));

        public DbResult<BanInfo> BanAccount(string accountId, long untilMs, string reason, long nowMs, string operatorId, string banId = null)
            => Run(L(accountId), PoolPriority.Admin, true, db => db.BanAccount(accountId, untilMs, reason, nowMs, operatorId, banId), RefuseResult<BanInfo>());

        public DbStatus UnbanAccount(string accountId, long nowMs, string operatorId)
            => Run(L(accountId), PoolPriority.Admin, true, db => db.UnbanAccount(accountId, nowMs, operatorId), RefuseStatus);

        public DbResult<long> BumpSessionGen(string accountId, long nowMs, string reason)
            => Run(L(accountId), PoolPriority.Login, true, db => db.BumpSessionGen(accountId, nowMs, reason), RefuseResult<long>());

        public DbResult<DeviceTokenInfo> IssueDeviceToken(string accountId, string tokenHash, long nowMs, long ttlMs, string source)
            => Run(L(accountId), PoolPriority.Login, true, db => db.IssueDeviceToken(accountId, tokenHash, nowMs, ttlMs, source), RefuseResult<DeviceTokenInfo>());

        public DeviceTokenUse UseDeviceToken(string tokenHash, long nowMs, long ttlMs, string newTokenHash, long replayGraceMs)
            => Run(L(tokenHash), PoolPriority.Login, true, db => db.UseDeviceToken(tokenHash, nowMs, ttlMs, newTokenHash, replayGraceMs),
                (s, m) => new DeviceTokenUse { Status = s, Message = m });

        public DbStatus RevokeDeviceToken(string tokenHash) => Run(L(tokenHash), PoolPriority.Login, true, db => db.RevokeDeviceToken(tokenHash), RefuseStatus);

        public int RevokeAllDeviceTokens(string accountId) => Run(L(accountId), PoolPriority.Login, true, db => db.RevokeAllDeviceTokens(accountId));

        public List<DeviceTokenInfo> ListDeviceTokens(string accountId, long nowMs) => Run(L(accountId), PoolPriority.Login, false, db => db.ListDeviceTokens(accountId, nowMs));

        public DbResult<CharacterRecord> CreateCharacter(string accountId, string name, IDictionary<string, string> sections, int maxPerAccount, long nowMs)
            => Run(L(accountId), PoolPriority.Login, true, db => db.CreateCharacter(accountId, name, sections, maxPerAccount, nowMs), RefuseResult<CharacterRecord>());

        public List<CharacterSummary> ListCharacters(string accountId, long nowMs) => Run(L(accountId), PoolPriority.Login, false, db => db.ListCharacters(accountId, nowMs));

        public DbStatus DeleteCharacter(string accountId, string characterId, long nowMs)
            => Run(L(characterId), PoolPriority.Login, true, db => db.DeleteCharacter(accountId, characterId, nowMs), RefuseStatus);

        public CharacterRecord FindCharacterByName(string name) => Run(L(NameKeys.ForCharacter(name)), PoolPriority.Login, false, db => db.FindCharacterByName(name));

        public BatchResult PurgeDeletedCharacters(long olderThanMs, long nowMs, int maxBatch)
            => Run(0, PoolPriority.Admin, true, db => db.PurgeDeletedCharacters(olderThanMs, nowMs, maxBatch), (s, m) => new BatchResult());

        public BatchResult PurgeNeverEnteredAccounts(long olderThanMs, long nowMs, int maxBatch)
            => Run(0, PoolPriority.Admin, true, db => db.PurgeNeverEnteredAccounts(olderThanMs, nowMs, maxBatch), (s, m) => new BatchResult());

        public BatchResult PruneAudit(long olderThanMs, long nowMs, int maxBatch)
            => Run(0, PoolPriority.Admin, true, db => db.PruneAudit(olderThanMs, nowMs, maxBatch), (s, m) => new BatchResult());

        public string GetDbInstanceId() => Run(0, PoolPriority.Admin, false, db => db.GetDbInstanceId());

        public PepperCheck GetPepperCheck() => Run(0, PoolPriority.Admin, false, db => db.GetPepperCheck());

        public DbResult<PepperCheck> SetPepperCheck(PepperCheck value, bool allowReplace, long nowMs)
            => Run(0, PoolPriority.Admin, true, db => db.SetPepperCheck(value, allowReplace, nowMs), RefuseResult<PepperCheck>());

        public int GetMinScheme() => Run(0, PoolPriority.Login, false, db => db.GetMinScheme());

        public int RaiseMinScheme(int scheme, long nowMs) => Run(0, PoolPriority.Admin, true, db => db.RaiseMinScheme(scheme, nowMs));

        // ================================================================== ICharacterDatabase
        public long RegisterHost(string serverId, long nowMs) => Run(L(serverId), PoolPriority.Control, true, db => db.RegisterHost(serverId, nowMs));

        public List<AuditEntry> ReadAudit(int max, string characterId) => Run(L(characterId), PoolPriority.Admin, false, db => db.ReadAudit(max, characterId));

        // ================================================================== IHubDatabase
        public int GetSchemaVersion() => Run(0, PoolPriority.Admin, false, db => db.GetSchemaVersion());

        public string ChangeDbInstanceId(string operatorId, long nowMs) => Run(0, PoolPriority.Admin, true, db => db.ChangeDbInstanceId(operatorId, nowMs));

        public long GetLastSeenMs() => Run(0, PoolPriority.Control, false, db => db.GetLastSeenMs());

        public long TouchLastSeen(long nowMs) => Run(0, PoolPriority.Control, true, db => db.TouchLastSeen(nowMs));

        public long GetHubEpoch() => Run(0, PoolPriority.Admin, false, db => db.GetHubEpoch());

        /// <summary>Claims the epoch through lane 0 and binds every other lane to it (each on its own thread), so no lane can grant once another hub claims a later one.</summary>
        public long ClaimHubEpoch(long nowMs)
        {
            long epoch = Run(0, PoolPriority.Control, true, db => db.ClaimHubEpoch(nowMs));
            for (int i = 1; i < core.Lanes.Length; i++)
                RunVoid(i, PoolPriority.Control, true, db => db.BindHubEpoch(epoch));
            return epoch;
        }

        public void BindHubEpoch(long epoch)
        {
            for (int i = 0; i < core.Lanes.Length; i++)
                RunVoid(i, PoolPriority.Control, true, db => db.BindHubEpoch(epoch));
        }

        public DbResult<HostRegistration> RegisterIncarnation(string serverId, string incarnationId, long claimedGeneration, long nowMs)
            => Run(L(serverId), PoolPriority.Control, true, db => db.RegisterIncarnation(serverId, incarnationId, claimedGeneration, nowMs), RefuseResult<HostRegistration>());

        public long FenceHost(string serverId, long nowMs, string operatorId) => Run(L(serverId), PoolPriority.Control, true, db => db.FenceHost(serverId, nowMs, operatorId));

        public HostInfo GetHost(string serverId) => Run(L(serverId), PoolPriority.Control, false, db => db.GetHost(serverId));

        public DbResult<RedeemGrant> RedeemTransfer(string transferId, string presentedHash, HostRef node, string channelBinding, long nowMs, string nodeIncarnation = "", long connSeq = 0)
            => Run(L(transferId), PoolPriority.Control, true, db => db.RedeemTransfer(transferId, presentedHash, node, channelBinding, nowMs, nodeIncarnation, connSeq), RefuseResult<RedeemGrant>());

        public DbStatus MarkTransferDelivered(string transferId, long nowMs) => Run(L(transferId), PoolPriority.Control, true, db => db.MarkTransferDelivered(transferId, nowMs), RefuseStatus);

        public TransferInfo GetTransfer(string transferId) => Run(L(transferId), PoolPriority.Control, false, db => db.GetTransfer(transferId));

        public List<HistoryEntry> ListHistory(string characterId, int max) => Run(L(characterId), PoolPriority.Admin, false, db => db.ListHistory(characterId, max));

        public HistorySnapshot GetHistory(string characterId, long version) => Run(L(characterId), PoolPriority.Admin, false, db => db.GetHistory(characterId, version));

        public DbResult<long> RestoreFromHistory(string characterId, long version, string operatorId, long nowMs)
            => Run(L(characterId), PoolPriority.Admin, true, db => db.RestoreFromHistory(characterId, version, operatorId, nowMs), RefuseResult<long>());

        public BatchResult PruneHistory(long olderThanMs, long nowMs, int maxBatch, int keepNewestPerCharacter)
            => Run(0, PoolPriority.Admin, true, db => db.PruneHistory(olderThanMs, nowMs, maxBatch, keepNewestPerCharacter), (s, m) => new BatchResult());

        public BatchResult SnapshotHistory(long nowMs, long minAgeMs, int maxBatch)
            => Run(0, PoolPriority.Admin, true, db => db.SnapshotHistory(nowMs, minAgeMs, maxBatch), (s, m) => new BatchResult());

        public DbStatus PutNode(NodeRecord node, long nowMs) => Run(L(node != null ? node.NodeId : null), PoolPriority.Control, true, db => db.PutNode(node, nowMs), RefuseStatus);

        public NodeRecord GetNode(string nodeId) => Run(L(nodeId), PoolPriority.Control, false, db => db.GetNode(nodeId));

        public List<NodeRecord> ListNodes() => Run(0, PoolPriority.Control, false, db => db.ListNodes());

        public DbStatus SetNodeRevoked(string nodeId, bool revoked, long nowMs) => Run(L(nodeId), PoolPriority.Control, true, db => db.SetNodeRevoked(nodeId, revoked, nowMs), RefuseStatus);

        public DbStatus PutRun(RunRecord run, long nowMs) => Run(L(run != null ? run.RunId : null), PoolPriority.Control, true, db => db.PutRun(run, nowMs), RefuseStatus);

        public RunRecord GetRun(string runId) => Run(L(runId), PoolPriority.Control, false, db => db.GetRun(runId));

        public List<RunRecord> ListRuns(RunState? state) => Run(0, PoolPriority.Control, false, db => db.ListRuns(state));

        public DbStatus DeleteRun(string runId) => Run(L(runId), PoolPriority.Control, true, db => db.DeleteRun(runId), RefuseStatus);

        public BatchResult PruneRuns(long olderThanMs, long nowMs, int maxBatch)
            => Run(0, PoolPriority.Admin, true, db => db.PruneRuns(olderThanMs, nowMs, maxBatch), (s, m) => new BatchResult());

        public IntegrityReport CheckIntegrity() => Run(0, PoolPriority.Admin, false, db => db.CheckIntegrity());

        // ================================================================== the machinery
        private sealed class Item
        {
            public Func<IHubDatabase, object> Work;
            public string Caller = "";
            public int Priority;
            public long EnqueuedMs;
            public long Seq;
            public bool Mutating;
            public bool Probe;
            public string Operation = "";
            public long EnqueuedWatchMs;
            public int State; // 0 queued, 1 running, 2 done, 3 cancelled
            public object Result;
            public Exception Error;
            public readonly ManualResetEventSlim Done = new ManualResetEventSlim(false);
        }

        private sealed class Lane
        {
            public int Index;
            public IHubDatabase Db;
            public Thread Thread;
            public readonly List<Item> Queue = new List<Item>();
            public BreakerState Breaker = BreakerState.Closed;
            public int ConsecutiveFailures;
            public long OpenUntilMs;
            public bool ProbeInFlight;
            public long Executed, TimedOut, RejectedByBreaker, RejectedByQueue, BreakerOpens;
            public int MaxQueued;
        }

        private sealed class PoolCore
        {
            public readonly Lane[] Lanes;
            private readonly PoolOptions options;
            private readonly object sync = new object();
            private readonly Dictionary<string, int> queuedByCaller = new Dictionary<string, int>(StringComparer.Ordinal);
            private readonly RecencyTable servedAt = new RecencyTable(1024);
            private readonly Random jitter;
            private readonly Stopwatch watch = Stopwatch.StartNew();
            private long seq;
            private long served;
            private bool stopped;

            public PoolCore(Func<int, IHubDatabase> factory, PoolOptions options)
            {
                this.options = options;
                jitter = new Random(options.Seed);
                Lanes = new Lane[options.Lanes];
                // the lanes are ONE provider: what lives in the process (the grace a banned account's character keeps its lease for, "measured from the first renewal or save the provider answers", and the schedule of the
                // sweep of expired device tokens: ProcessMemory) is kept once for the whole pool, not once per lane. A lane that saw the account banned later than another would otherwise accept a save for a minute longer than
                // the pool as a whole, and the pool would not agree with an unpooled database
                var process = new ProcessMemory();
                try
                {
                    for (int i = 0; i < Lanes.Length; i++)
                    {
                        IHubDatabase db = factory(i) ?? throw new InvalidOperationException("The factory returned no database for lane " + i + ".");
                        Lanes[i] = new Lane { Index = i, Db = db };
                        if (db is SqlCharacterDatabase sql)
                            sql.ShareProcessMemory(process);
                    }
                }
                catch
                {
                    foreach (Lane l in Lanes)
                        if (l != null && l.Db != null)
                            try { l.Db.Dispose(); } catch (Exception) { }
                    throw;
                }
                foreach (Lane l in Lanes)
                {
                    Lane lane = l;
                    lane.Thread = new Thread(() => Work(lane)) { IsBackground = true, Name = options.ThreadNamePrefix + "-" + lane.Index };
                    lane.Thread.Start();
                }
            }

            private long Now() => options.Clock != null ? options.Clock() : watch.ElapsedMilliseconds;

            public int LaneOf(string key)
            {
                // FNV-1a over the UTF-8 bytes: stable across processes and runs (string.GetHashCode is not)
                ulong h = 14695981039346656037UL;
                if (key != null)
                    foreach (byte b in Encoding.UTF8.GetBytes(key))
                    {
                        h ^= b;
                        h *= 1099511628211UL;
                    }
                return (int)(h % (ulong)Lanes.Length);
            }

            public BreakerState BreakerOf(int lane)
            {
                lock (sync)
                    return Lanes[lane].Breaker;
            }

            public PoolStats Snapshot()
            {
                lock (sync)
                {
                    int n = Lanes.Length;
                    var s = new PoolStats
                    {
                        Executed = new long[n], TimedOut = new long[n], RejectedByBreaker = new long[n], RejectedByQueue = new long[n], BreakerOpens = new long[n],
                        Queued = new int[n], MaxQueued = new int[n], Breakers = new BreakerState[n],
                    };
                    for (int i = 0; i < n; i++)
                    {
                        Lane l = Lanes[i];
                        s.Executed[i] = l.Executed; s.TimedOut[i] = l.TimedOut; s.RejectedByBreaker[i] = l.RejectedByBreaker; s.RejectedByQueue[i] = l.RejectedByQueue;
                        s.BreakerOpens[i] = l.BreakerOpens; s.Queued[i] = l.Queue.Count; s.MaxQueued[i] = l.MaxQueued; s.Breakers[i] = l.Breaker;
                    }
                    return s;
                }
            }

            public void Close()
            {
                List<Item> orphans = new List<Item>();
                lock (sync)
                {
                    if (stopped)
                        return;
                    stopped = true;
                    foreach (Lane l in Lanes)
                    {
                        orphans.AddRange(l.Queue);
                        l.Queue.Clear();
                    }
                    queuedByCaller.Clear();
                    Monitor.PulseAll(sync);
                }
                foreach (Item it in orphans)
                    if (Interlocked.CompareExchange(ref it.State, 3, 0) == 0)
                    {
                        it.Error = new DbUnavailableException("The database pool was closed.", null, false);
                        it.Done.Set();
                    }
                foreach (Lane l in Lanes)
                    if (l.Thread != null && !l.Thread.Join(3000))
                        Log("The database lane " + l.Index + " did not stop in time (a call is still running).");
                foreach (Lane l in Lanes)
                    try { l.Db.Dispose(); } catch (Exception) { }
            }

            private void Log(string text)
            {
                if (options.Log != null)
                    options.Log(text);
            }

            // ---- the caller's side
            public T Execute<T>(string caller, int laneIndex, PoolPriority priority, bool mutating, Func<IHubDatabase, T> work, Func<DbStatus, string, T> refuse, string operation)
            {
                Lane lane = Lanes[laneIndex];
                Item item = null;
                DbStatus refusal = DbStatus.Ok;
                string refusalMessage = "";
                bool throttled = false;
                lock (sync)
                {
                    if (stopped)
                        throw new ObjectDisposedException(nameof(PooledCharacterDatabase));
                    long now = Now();
                    if (lane.Breaker == BreakerState.Open && now >= lane.OpenUntilMs)
                    {
                        lane.Breaker = BreakerState.HalfOpen;
                        lane.ProbeInFlight = false;
                    }
                    bool probe = false;
                    if (lane.Breaker == BreakerState.Open)
                    {
                        refusal = DbStatus.Unavailable;
                        refusalMessage = "the database connection " + laneIndex + " is failing (circuit open)";
                        lane.RejectedByBreaker++;
                    }
                    else if (lane.Breaker == BreakerState.HalfOpen)
                    {
                        if (lane.ProbeInFlight)
                        {
                            refusal = DbStatus.Unavailable;
                            refusalMessage = "the database connection " + laneIndex + " is being probed";
                            lane.RejectedByBreaker++;
                        }
                        else
                        {
                            probe = true;
                            lane.ProbeInFlight = true;
                        }
                    }
                    if (refusal == DbStatus.Ok)
                    {
                        queuedByCaller.TryGetValue(caller, out int mine);
                        if (lane.Queue.Count >= options.MaxQueuedPerLane || mine >= options.MaxQueuedPerCaller)
                        {
                            refusal = DbStatus.Throttled;
                            throttled = true;
                            refusalMessage = lane.Queue.Count >= options.MaxQueuedPerLane ? "the database queue is full" : "too many calls of this caller are waiting";
                            lane.RejectedByQueue++;
                            if (probe)
                                lane.ProbeInFlight = false;
                        }
                        else
                        {
                            item = new Item
                            {
                                Work = db => work(db), Caller = caller, Priority = (int)priority, EnqueuedMs = now, Seq = ++seq, Mutating = mutating, Probe = probe,
                                Operation = operation ?? "", EnqueuedWatchMs = watch.ElapsedMilliseconds,
                            };
                            lane.Queue.Add(item);
                            queuedByCaller[caller] = mine + 1;
                            if (lane.Queue.Count > lane.MaxQueued)
                                lane.MaxQueued = lane.Queue.Count;
                            Monitor.PulseAll(sync);
                        }
                    }
                }
                if (refusal != DbStatus.Ok)
                {
                    if (refuse != null)
                        return refuse(refusal, refusalMessage);
                    if (throttled)
                        throw new DbThrottledException(refusalMessage);
                    throw new DbUnavailableException(refusalMessage, null, false);
                }

                if (!item.Done.Wait((int)Math.Min(int.MaxValue, options.OpDeadlineMs)))
                {
                    if (Interlocked.CompareExchange(ref item.State, 3, 0) == 0)
                    {
                        // it never started: it will never run
                        lock (sync)
                        {
                            RemoveQueued(lane, item);
                            lane.TimedOut++;
                            NoteFailure(lane, item.Probe);
                        }
                        string text = "the database did not start the call within " + options.OpDeadlineMs + " ms (it was not executed)";
                        if (refuse != null)
                            return refuse(DbStatus.Unavailable, text);
                        throw new DbUnavailableException(text, null, false);
                    }
                    if (!item.Done.Wait(0))
                    {
                        // it is running: nobody can recall it, it may still land
                        lock (sync)
                        {
                            lane.TimedOut++;
                            NoteFailure(lane, item.Probe);
                        }
                        throw new DbUnavailableException("the database did not answer within " + options.OpDeadlineMs + " ms" + (mutating ? " (the change may or may not be stored)" : ""), null, mutating);
                    }
                }
                if (item.Error != null)
                {
                    ExceptionDispatchInfo.Capture(item.Error).Throw();
                    throw item.Error; // unreachable
                }
                return (T)item.Result;
            }

            private void RemoveQueued(Lane lane, Item item)
            {
                if (lane.Queue.Remove(item))
                    ReleaseCallerSlot(item.Caller);
            }

            private void ReleaseCallerSlot(string caller)
            {
                if (queuedByCaller.TryGetValue(caller, out int n))
                {
                    if (n <= 1)
                        queuedByCaller.Remove(caller);
                    else
                        queuedByCaller[caller] = n - 1;
                }
            }

            private void NoteSuccess(Lane lane)
            {
                lane.ConsecutiveFailures = 0;
                if (lane.Breaker == BreakerState.HalfOpen || lane.ProbeInFlight)
                {
                    lane.Breaker = BreakerState.Closed;
                    lane.ProbeInFlight = false;
                }
            }

            private void NoteFailure(Lane lane, bool wasProbe)
            {
                lane.ConsecutiveFailures++;
                if (wasProbe)
                    lane.ProbeInFlight = false;
                if (lane.Breaker == BreakerState.HalfOpen || (lane.Breaker == BreakerState.Closed && lane.ConsecutiveFailures >= options.BreakerFailures))
                {
                    lane.Breaker = BreakerState.Open;
                    lane.OpenUntilMs = Now() + options.BreakerOpenMs + (options.BreakerJitterMs > 0 ? (long)(jitter.NextDouble() * options.BreakerJitterMs) : 0);
                    lane.BreakerOpens++;
                    Log("The database connection " + lane.Index + " is failing: its circuit is open.");
                }
            }

            // ---- the lane's side
            private Item PickLocked(Lane lane)
            {
                Item best = null;
                int bestEff = int.MaxValue;
                long bestServed = long.MaxValue;
                long now = Now();
                foreach (Item it in lane.Queue)
                {
                    if (it.State != 0)
                        continue;
                    int eff = Math.Max(0, it.Priority - (int)Math.Min(100, (now - it.EnqueuedMs) / options.AgingStepMs));
                    servedAt.TryGetValue(it.Caller, out long lastServed);
                    bool better = best == null || eff < bestEff || (eff == bestEff && (lastServed < bestServed || (lastServed == bestServed && it.Seq < best.Seq)));
                    if (better)
                    {
                        best = it;
                        bestEff = eff;
                        bestServed = lastServed;
                    }
                }
                if (best == null)
                    return null;
                lane.Queue.Remove(best);
                ReleaseCallerSlot(best.Caller);
                servedAt.Set(best.Caller, ++served);
                return best;
            }

            private void Work(Lane lane)
            {
                while (true)
                {
                    Item it;
                    lock (sync)
                    {
                        while (true)
                        {
                            if (stopped)
                                return;
                            it = PickLocked(lane);
                            if (it != null)
                                break;
                            Monitor.Wait(sync, 250);
                        }
                    }
                    if (Interlocked.CompareExchange(ref it.State, 1, 0) != 0)
                        continue; // cancelled by its caller between the pick and the start
                    long startedWatch = watch.ElapsedMilliseconds;
                    try
                    {
                        it.Result = it.Work(lane.Db);
                    }
                    catch (Exception e)
                    {
                        it.Error = e;
                    }
                    long endedWatch = watch.ElapsedMilliseconds;
                    lock (sync)
                    {
                        lane.Executed++;
                        if (it.Error is DbUnavailableException && !(it.Error is DbRejectedException))
                            NoteFailure(lane, it.Probe);
                        else
                            NoteSuccess(lane);
                    }
                    Action<PoolCallInfo> observe = options.Observe;
                    if (observe != null)
                        try
                        {
                            observe(new PoolCallInfo
                            {
                                Operation = it.Operation, Lane = lane.Index, Caller = it.Caller, Priority = (PoolPriority)it.Priority,
                                WaitedMs = Math.Max(0, startedWatch - it.EnqueuedWatchMs), RanMs = Math.Max(0, endedWatch - startedWatch), Failed = it.Error != null,
                            });
                        }
                        catch (Exception)
                        {
                            // a metrics hook must never take a lane down
                        }
                    Interlocked.Exchange(ref it.State, 2);
                    it.Done.Set();
                }
            }
        }
    }
    /// <summary>
    /// A bounded key to value table that forgets the LEAST RECENTLY USED key when it is full (never everything at once): the keys come from callers, so the table must
    /// not grow without limit and must not be emptied by a flood of new keys either. Not thread-safe (the pool uses it under its own lock).
    /// </summary>
    public sealed class RecencyTable
    {
        private readonly int capacity;
        private readonly Dictionary<string, LinkedListNode<KeyValuePair<string, long>>> map;
        private readonly LinkedList<KeyValuePair<string, long>> order = new LinkedList<KeyValuePair<string, long>>();

        public RecencyTable(int capacity)
        {
            this.capacity = Math.Max(1, capacity);
            map = new Dictionary<string, LinkedListNode<KeyValuePair<string, long>>>(StringComparer.Ordinal);
        }

        public int Count => map.Count;

        public bool TryGetValue(string key, out long value)
        {
            if (key != null && map.TryGetValue(key, out LinkedListNode<KeyValuePair<string, long>> node))
            {
                value = node.Value.Value;
                return true;
            }
            value = 0;
            return false;
        }

        public void Set(string key, long value)
        {
            if (key == null)
                return;
            if (map.TryGetValue(key, out LinkedListNode<KeyValuePair<string, long>> node))
            {
                order.Remove(node);
                node.Value = new KeyValuePair<string, long>(key, value);
                order.AddFirst(node);
                return;
            }
            while (map.Count >= capacity && order.Last != null)
            {
                map.Remove(order.Last.Value.Key);
                order.RemoveLast();
            }
            map[key] = order.AddFirst(new KeyValuePair<string, long>(key, value));
        }
    }
}
