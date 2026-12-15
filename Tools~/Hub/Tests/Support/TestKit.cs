using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using GameNet.Cluster;
using GameNet.Diagnostics;
using GameNet.Persistence;
using GameNet.Security;

namespace GameNet.Hub.Tests
{
    /// <summary>Small helpers every hub test uses.</summary>
    public static class Wait
    {
        public static bool Until(Func<bool> condition, int timeoutMs = 8000, int stepMs = 5)
        {
            long end = Environment.TickCount64 + timeoutMs;
            while (Environment.TickCount64 < end)
            {
                if (condition())
                    return true;
                Thread.Sleep(stepMs);
            }
            return condition();
        }
    }

    /// <summary>A log sink that keeps every line (thread-safe) so that tests can search them for a canary.</summary>
    public sealed class CapturingSink : ILogSink
    {
        public readonly ConcurrentQueue<string> Lines = new ConcurrentQueue<string>();

        public void Write(LogLevel level, string category, string message, IReadOnlyList<KeyValuePair<string, string>> fields)
        {
            string line = level + " " + category + ": " + message;
            if (fields != null)
                foreach (KeyValuePair<string, string> kv in fields)
                    line += " " + kv.Key + "=" + kv.Value;
            Lines.Enqueue(line);
        }

        public string All() => string.Join("\n", Lines.ToArray());

        public bool Contains(string text) => All().IndexOf(text, StringComparison.Ordinal) >= 0;
    }

    /// <summary>Counters, gauges and histograms by their exact name (labels included), for assertions.</summary>
    public sealed class CapturingMetrics : IMetrics
    {
        private sealed class Series : ICounter, IGauge, IHistogram
        {
            public double Sum;
            public double Last;
            public long Observations;
            private readonly object gate = new object();

            public void Inc(double by = 1.0)
            {
                lock (gate)
                    Sum += by;
            }

            public void Set(double value)
            {
                lock (gate)
                    Last = value;
            }

            public void Add(double delta)
            {
                lock (gate)
                    Last += delta;
            }

            public void Observe(double value)
            {
                lock (gate)
                {
                    Observations++;
                    Sum += value;
                }
            }
        }

        private readonly ConcurrentDictionary<string, Series> series = new ConcurrentDictionary<string, Series>(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<string, string> kinds = new ConcurrentDictionary<string, string>(StringComparer.Ordinal);

        public ICounter Counter(string name, string help = "")
        {
            kinds[name] = "counter";
            return series.GetOrAdd(name, _ => new Series());
        }

        public IGauge Gauge(string name, string help = "")
        {
            kinds[name] = "gauge";
            return series.GetOrAdd(name, _ => new Series());
        }

        public IHistogram Histogram(string name, string help = "", double[] bounds = null)
        {
            kinds[name] = "histogram";
            return series.GetOrAdd(name, _ => new Series());
        }

        public double Counter_(string name) => series.TryGetValue(name, out Series s) ? s.Sum : 0;

        public double GaugeValue(string name) => series.TryGetValue(name, out Series s) ? s.Last : 0;

        public long Observations(string name) => series.TryGetValue(name, out Series s) ? s.Observations : 0;

        /// <summary>The sum of every counter whose name starts with <paramref name="prefix"/>.</summary>
        public double SumOf(string prefix) => series.Where(kv => kv.Key.StartsWith(prefix, StringComparison.Ordinal)).Sum(kv => kv.Value.Sum);

        public IReadOnlyList<string> Names() => series.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();

        public string Dump() => string.Join("\n", series.Select(kv => kv.Key + " = " + kv.Value.Sum + "/" + kv.Value.Last));
    }

    /// <summary>
    /// A database that forwards every call to another and lets a test disturb the calls that matter to the hub: <see cref="Hook"/> runs at the start of each (sleep, block on a gate, throw <see cref="DbUnavailableException"/>), every call is counted and the clock value
    /// the hub passed is remembered (proof that the hub used ITS clock).
    /// </summary>
    public class TestDatabase : IHubDatabase
    {
        public readonly IHubDatabase Inner;
        public volatile Action<string> Hook;
        public readonly ConcurrentDictionary<string, int> Calls = new ConcurrentDictionary<string, int>(StringComparer.Ordinal);
        public readonly ConcurrentQueue<long> NowValues = new ConcurrentQueue<long>();
        private int concurrent;
        private int maxConcurrent;

        public TestDatabase(IHubDatabase inner)
        {
            Inner = inner;
        }

        public int MaxConcurrent => Volatile.Read(ref maxConcurrent);

        public int Count(string method) => Calls.TryGetValue(method, out int n) ? n : 0;

        protected void Enter(string method, long now = -1)
        {
            Calls.AddOrUpdate(method, 1, (k, v) => v + 1);
            if (now >= 0)
                NowValues.Enqueue(now);
            int c = Interlocked.Increment(ref concurrent);
            int m;
            while (c > (m = Volatile.Read(ref maxConcurrent)) && Interlocked.CompareExchange(ref maxConcurrent, c, m) != m)
            {
            }
            try
            {
                Hook?.Invoke(method);
            }
            finally
            {
                Interlocked.Decrement(ref concurrent);
            }
        }

        public string ProviderName => "test(" + Inner.ProviderName + ")";
        public void Dispose() => Inner.Dispose();

        public virtual DbResult<LeaseGrant> AcquireLease(string characterId, string accountId, HostRef host, long nowMs, long ttlMs) { Enter("AcquireLease", nowMs); return Inner.AcquireLease(characterId, accountId, host, nowMs, ttlMs); }
        public virtual DbStatus RenewLease(LeaseToken token, long nowMs, long ttlMs) { Enter("RenewLease", nowMs); return Inner.RenewLease(token, nowMs, ttlMs); }
        public virtual DbResult<long> Save(LeaseToken token, long expectedVersion, SaveSet set, long nowMs, long ttlMs) { Enter("Save", nowMs); return Inner.Save(token, expectedVersion, set, nowMs, ttlMs); }
        public virtual DbStatus Release(LeaseToken token, long expectedVersion, SaveSet finalSet, long nowMs) { Enter("Release", nowMs); return Inner.Release(token, expectedVersion, finalSet, nowMs); }
        public virtual DbResult<List<long>> SaveMany(IReadOnlyList<SaveItem> items, long nowMs, long ttlMs) { Enter("SaveMany", nowMs); return Inner.SaveMany(items, nowMs, ttlMs); }
        public virtual DbResult<TransferTicket> BeginTransfer(LeaseToken token, long expectedVersion, SaveSet finalSet, HostRef dest, long nowMs, long ticketTtlMs, TransferProtection protection) { Enter("BeginTransfer", nowMs); return Inner.BeginTransfer(token, expectedVersion, finalSet, dest, nowMs, ticketTtlMs, protection); }
        public virtual DbResult<LeaseGrant> AcceptTransfer(string characterId, string transferId, HostRef destHost, long nowMs, long ttlMs, string presentedHash) { Enter("AcceptTransfer", nowMs); return Inner.AcceptTransfer(characterId, transferId, destHost, nowMs, ttlMs, presentedHash); }
        public virtual DbResult<LeaseGrant> AbortTransfer(LeaseToken token, string transferId, long nowMs, long ttlMs) { Enter("AbortTransfer", nowMs); return Inner.AbortTransfer(token, transferId, nowMs, ttlMs); }
        public virtual CharacterRecord GetCharacter(string characterId) { Enter("GetCharacter"); return Inner.GetCharacter(characterId); }
        public virtual CharacterRecord GetCharacterHeader(string characterId) { Enter("GetCharacterHeader"); return Inner.GetCharacterHeader(characterId); }
        public virtual void Audit(string kind, string characterId, string accountId, string serverId, string detail, long nowMs) { Enter("Audit", nowMs); Inner.Audit(kind, characterId, accountId, serverId, detail, nowMs); }

        public virtual DbResult<AccountRecord> CreateAccount(string name, string passwordHash, long nowMs) => Inner.CreateAccount(name, passwordHash, nowMs);
        public virtual AccountRecord FindAccountByName(string name) => Inner.FindAccountByName(name);
        public virtual AccountRecord GetAccount(string accountId) => Inner.GetAccount(accountId);
        public virtual DbStatus UpdateAccount(string accountId, string passwordHash, long? lastLoginMs, bool? banned, string banReason) => Inner.UpdateAccount(accountId, passwordHash, lastLoginMs, banned, banReason);
        public virtual DbStatus ReplacePasswordHash(string accountId, string expectedHash, string newHash) => Inner.ReplacePasswordHash(accountId, expectedHash, newHash);
        public virtual System.Collections.Generic.List<AccountRecord> ListAccounts(string afterAccountId, int max) => Inner.ListAccounts(afterAccountId, max);
        public virtual DbResult<BanInfo> BanAccount(string accountId, long untilMs, string reason, long nowMs, string operatorId, string banId = null) => Inner.BanAccount(accountId, untilMs, reason, nowMs, operatorId, banId);
        public virtual DbStatus UnbanAccount(string accountId, long nowMs, string operatorId) => Inner.UnbanAccount(accountId, nowMs, operatorId);
        public virtual DbResult<long> BumpSessionGen(string accountId, long nowMs, string reason) => Inner.BumpSessionGen(accountId, nowMs, reason);
        public virtual DbResult<DeviceTokenInfo> IssueDeviceToken(string accountId, string tokenHash, long nowMs, long ttlMs, string source) => Inner.IssueDeviceToken(accountId, tokenHash, nowMs, ttlMs, source);
        public virtual DeviceTokenUse UseDeviceToken(string tokenHash, long nowMs, long ttlMs, string newTokenHash, long replayGraceMs) => Inner.UseDeviceToken(tokenHash, nowMs, ttlMs, newTokenHash, replayGraceMs);
        public virtual DbStatus RevokeDeviceToken(string tokenHash) => Inner.RevokeDeviceToken(tokenHash);
        public virtual int RevokeAllDeviceTokens(string accountId) => Inner.RevokeAllDeviceTokens(accountId);
        public virtual List<DeviceTokenInfo> ListDeviceTokens(string accountId, long nowMs) => Inner.ListDeviceTokens(accountId, nowMs);
        public virtual DbResult<CharacterRecord> CreateCharacter(string accountId, string name, IDictionary<string, string> sections, int maxPerAccount, long nowMs) => Inner.CreateCharacter(accountId, name, sections, maxPerAccount, nowMs);
        public virtual List<CharacterSummary> ListCharacters(string accountId, long nowMs) => Inner.ListCharacters(accountId, nowMs);
        public virtual DbStatus DeleteCharacter(string accountId, string characterId, long nowMs) => Inner.DeleteCharacter(accountId, characterId, nowMs);
        public virtual CharacterRecord FindCharacterByName(string name) => Inner.FindCharacterByName(name);
        public virtual BatchResult PurgeDeletedCharacters(long olderThanMs, long nowMs, int maxBatch) => Inner.PurgeDeletedCharacters(olderThanMs, nowMs, maxBatch);
        public virtual BatchResult PurgeNeverEnteredAccounts(long olderThanMs, long nowMs, int maxBatch) => Inner.PurgeNeverEnteredAccounts(olderThanMs, nowMs, maxBatch);
        public virtual BatchResult PruneAudit(long olderThanMs, long nowMs, int maxBatch) => Inner.PruneAudit(olderThanMs, nowMs, maxBatch);
        public virtual string GetDbInstanceId() => Inner.GetDbInstanceId();
        public virtual PepperCheck GetPepperCheck() => Inner.GetPepperCheck();
        public virtual DbResult<PepperCheck> SetPepperCheck(PepperCheck value, bool allowReplace, long nowMs) => Inner.SetPepperCheck(value, allowReplace, nowMs);
        public virtual int GetMinScheme() => Inner.GetMinScheme();
        public virtual int RaiseMinScheme(int scheme, long nowMs) => Inner.RaiseMinScheme(scheme, nowMs);
        public virtual long RegisterHost(string serverId, long nowMs) => Inner.RegisterHost(serverId, nowMs);
        public virtual List<AuditEntry> ReadAudit(int max, string characterId) => Inner.ReadAudit(max, characterId);

        public virtual int GetSchemaVersion() => Inner.GetSchemaVersion();
        public virtual string ChangeDbInstanceId(string operatorId, long nowMs) => Inner.ChangeDbInstanceId(operatorId, nowMs);
        public virtual long GetLastSeenMs() { Enter("GetLastSeenMs"); return Inner.GetLastSeenMs(); }
        public virtual long TouchLastSeen(long nowMs) { Enter("TouchLastSeen", nowMs); return Inner.TouchLastSeen(nowMs); }
        public virtual long GetHubEpoch() => Inner.GetHubEpoch();
        public virtual long ClaimHubEpoch(long nowMs) => Inner.ClaimHubEpoch(nowMs);
        public virtual void BindHubEpoch(long epoch) => Inner.BindHubEpoch(epoch);
        public virtual DbResult<HostRegistration> RegisterIncarnation(string serverId, string incarnationId, long claimedGeneration, long nowMs) { Enter("RegisterIncarnation", nowMs); return Inner.RegisterIncarnation(serverId, incarnationId, claimedGeneration, nowMs); }
        public virtual long FenceHost(string serverId, long nowMs, string operatorId) => Inner.FenceHost(serverId, nowMs, operatorId);
        public virtual HostInfo GetHost(string serverId) { Enter("GetHost"); return Inner.GetHost(serverId); }
        public virtual DbResult<RedeemGrant> RedeemTransfer(string transferId, string presentedHash, HostRef node, string channelBinding, long nowMs, string nodeIncarnation = "", long connSeq = 0) => Inner.RedeemTransfer(transferId, presentedHash, node, channelBinding, nowMs, nodeIncarnation, connSeq);
        public virtual DbStatus MarkTransferDelivered(string transferId, long nowMs) => Inner.MarkTransferDelivered(transferId, nowMs);
        public virtual TransferInfo GetTransfer(string transferId) { Enter("GetTransfer"); return Inner.GetTransfer(transferId); }
        public virtual List<HistoryEntry> ListHistory(string characterId, int max) => Inner.ListHistory(characterId, max);
        public virtual HistorySnapshot GetHistory(string characterId, long version) => Inner.GetHistory(characterId, version);
        public virtual DbResult<long> RestoreFromHistory(string characterId, long version, string operatorId, long nowMs) => Inner.RestoreFromHistory(characterId, version, operatorId, nowMs);
        public virtual BatchResult PruneHistory(long olderThanMs, long nowMs, int maxBatch, int keepNewestPerCharacter) => Inner.PruneHistory(olderThanMs, nowMs, maxBatch, keepNewestPerCharacter);
        public virtual BatchResult SnapshotHistory(long nowMs, long minAgeMs, int maxBatch) => Inner.SnapshotHistory(nowMs, minAgeMs, maxBatch);
        public virtual DbStatus PutNode(NodeRecord node, long nowMs) => Inner.PutNode(node, nowMs);
        public virtual NodeRecord GetNode(string nodeId) => Inner.GetNode(nodeId);
        public virtual List<NodeRecord> ListNodes() => Inner.ListNodes();
        public virtual DbStatus SetNodeRevoked(string nodeId, bool revoked, long nowMs) => Inner.SetNodeRevoked(nodeId, revoked, nowMs);
        public virtual DbStatus PutRun(RunRecord run, long nowMs) => Inner.PutRun(run, nowMs);
        public virtual RunRecord GetRun(string runId) { Enter("GetRun"); return Inner.GetRun(runId); }
        public virtual List<RunRecord> ListRuns(RunState? state) => Inner.ListRuns(state);
        public virtual DbStatus DeleteRun(string runId) => Inner.DeleteRun(runId);
        public virtual BatchResult PruneRuns(long olderThanMs, long nowMs, int maxBatch) => Inner.PruneRuns(olderThanMs, nowMs, maxBatch);
        public virtual IntegrityReport CheckIntegrity() => Inner.CheckIntegrity();
    }

    /// <summary>A test database that remembers the hash the hub presented with every AcceptTransfer (a provider that checked nothing itself would accept whatever the hub presented, so what the hub presents is what is asserted).</summary>
    public sealed class HashProbingDatabase : TestDatabase
    {
        public readonly ConcurrentQueue<string> PresentedHashes = new ConcurrentQueue<string>();

        public HashProbingDatabase(IHubDatabase inner) : base(inner)
        {
        }

        public override DbResult<LeaseGrant> AcceptTransfer(string characterId, string transferId, HostRef destHost, long nowMs, long ttlMs, string presentedHash)
        {
            PresentedHashes.Enqueue(presentedHash ?? "");
            return base.AcceptTransfer(characterId, transferId, destHost, nowMs, ttlMs, presentedHash);
        }
    }

    /// <summary>The seams of the hub as one recording test double (it implements all five interfaces). Every call is remembered; the behaviours a test needs to change are delegates.</summary>
    public sealed class RecordingServices : IHubServices, IClientPlane, IRedirectService, IEnterService, IReconciler, IRunService
    {
        public IClientPlane Clients => this;
        public IRedirectService Redirects => this;
        public IEnterService Enters => this;
        public IReconciler Reconciler => this;
        public IRunService Runs => this;

        public readonly ConcurrentQueue<string> Events = new ConcurrentQueue<string>();
        public readonly ConcurrentQueue<TransferBegun> Transfers = new ConcurrentQueue<TransferBegun>();
        public readonly ConcurrentQueue<LinkNodeReport> Reports = new ConcurrentQueue<LinkNodeReport>();
        public readonly ConcurrentQueue<byte[]> Frames = new ConcurrentQueue<byte[]>();
        public readonly ConcurrentQueue<double> Violations = new ConcurrentQueue<double>();
        public Func<NodeSession, string, string, RedirectDecision> OnCanBegin = (n, c, a) => RedirectDecision.Allow();
        public Func<NodeSession, NodeSession, string, string, string, RunEntryDecision> OnAuthorizeEntry = (a, b, r, c, d) => RunEntryDecision.Allow();
        public Func<RunAllocationRequest, RpcAllocateRunResult> OnAllocate = r => RpcAllocateRunResult.NoCapacity();
        public readonly ConcurrentQueue<RunAllocationRequest> Allocations = new ConcurrentQueue<RunAllocationRequest>();
        public Action<NodeSession, long, string> OnClientOpen;
        public Action<NodeSession, long, byte[]> OnClientFrame;
        public Action<string> OnAnyEvent;
        public bool ThrowInSeams;

        private void Note(string e)
        {
            Events.Enqueue(e);
            OnAnyEvent?.Invoke(e);
            if (ThrowInSeams)
                throw new InvalidOperationException("seam fault (test)");
        }

        public int Count(string prefix) => Events.Count(e => e.StartsWith(prefix, StringComparison.Ordinal));

        // IClientPlane
        public void ClientOpen(NodeSession node, long connKey, string claimedIp)
        {
            Note("ClientOpen " + node.NodeId + " " + connKey);
            OnClientOpen?.Invoke(node, connKey, claimedIp);
        }

        public void ClientFrame(NodeSession node, long connKey, byte[] frame)
        {
            Frames.Enqueue(frame);
            Note("ClientFrame " + node.NodeId + " " + connKey + " " + frame.Length);
            OnClientFrame?.Invoke(node, connKey, frame);
        }

        public void ClientClosed(NodeSession node, long connKey) => Note("ClientClosed " + node.NodeId + " " + connKey);

        public void ClientViolation(NodeSession node, long connKey, string reason, double weight)
        {
            Violations.Enqueue(weight);
            Note("ClientViolation " + node.NodeId + " " + connKey);
        }

        public void EnterResult(NodeSession node, long connKey, LinkEnterReason reason) => Note("EnterResult " + node.NodeId + " " + connKey + " " + reason);

        public void WorldLeft(NodeSession node, long connKey) => Note("WorldLeft " + node.NodeId + " " + connKey);

        public void LinkClosed(NodeSession node) => Note("LinkClosed " + node.NodeId);

        // IRedirectService
        public RedirectDecision CanBegin(NodeSession source, string characterId, string accountId) => OnCanBegin(source, characterId, accountId);

        public void TransferBegun(TransferBegun transfer)
        {
            Transfers.Enqueue(transfer);
            Note("TransferBegun " + transfer.Source.NodeId);
        }

        public void TransferAccepted(NodeSession destination, string characterId, string transferId) => Note("TransferAccepted " + destination.NodeId);

        public void TransferAborted(NodeSession source, string characterId, string transferId) => Note("TransferAborted " + source.NodeId);

        // IEnterService
        public void LeaseAcquired(NodeSession node, HubGrant grant, bool repeat) => Note("LeaseAcquired " + node.NodeId + (repeat ? " repeat" : ""));

        public void LeaseRefused(NodeSession node, HubGrant grant, DbStatus status) => Note("LeaseRefused " + node.NodeId + " " + status);

        public void CharacterReleased(NodeSession node, string characterId, DbStatus status) => Note("CharacterReleased " + node.NodeId + " " + status);

        // IReconciler
        public void NodeConnected(NodeSession node) => Note("NodeConnected " + node.NodeId);

        public void Reconcile(NodeSession node, LinkNodeReport report)
        {
            Reports.Enqueue(report);
            Note("Reconcile " + node.NodeId);
        }

        public void NodeDisconnected(NodeSession node, LinkCloseReason reason) => Note("NodeDisconnected " + node.NodeId + " " + reason);

        // IRunService
        public RpcAllocateRunResult Allocate(RunAllocationRequest request)
        {
            Allocations.Enqueue(request);
            Note("Allocate " + request.City.NodeId);
            return OnAllocate(request);
        }

        public RunEntryDecision AuthorizeEntry(NodeSession source, NodeSession destination, string runId, string characterId, string accountId) => OnAuthorizeEntry(source, destination, runId, characterId, accountId);

        public void RunReady(NodeSession host, string runId) => Note("RunReady " + host.NodeId + " " + runId);

        public void RunEnded(NodeSession host, string runId, RunEndKind how) => Note("RunEnded " + host.NodeId + " " + runId + " " + how);
    }
}
